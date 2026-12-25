using System.Data;
using System.Text.Json;
using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Providers;
using CanDoItAll.AgentFramework.Workflows.Abstractions;
using CanDoItAll.Infrastructure.Persistence;
using CanDoItAll.Editing;
using CanDoItAll.Modules.Prompts;
using CanDoItAll.RemoteInstances;
using CanDoItAll.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Npgsql;

namespace CanDoItAll.Modules.AgentFramework;

public sealed partial class PersistentWorkflowCatalogService(
    WorkflowChanges changes,
    IDbContextFactory<WorkflowDbContext> dbContextFactory,
    IWorkflowDefinitionValidator validator,
    IPromptGalleryService promptGallery,
    IPromptGalleryMutationService promptMutations,
    CoordinatedDatabaseTransaction transactions,
    IProviderProfileRegistry? providerRegistry = null,
    IProviderProfileService? providerProfileService = null,
    IWorkflowRuntimeBackendCatalog? runtimeBackendCatalog = null,
    PromptGalleryCompatibilityEvaluator? promptCompatibilityEvaluator = null,
    IProviderRuntimeProfileSource? providerSource = null) :
    IWorkflowCatalogService,
    IWorkflowCatalogSearchService,
    IWorkflowCatalogLookupService,
    IWorkflowComponentLibraryService,
    IWorkflowSettingsService
{
    private const string WorkflowPromptSourceCatalog = "agent-framework-workflow-components";

    private const string DefaultSettingsId = "default";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static IQueryable<WorkflowCatalogItem> ProjectCatalog(WorkflowDbContext db, IQueryable<WorkflowDefinitionRecord> definitions) {
        var overrides = WorkflowSharingOverrides(db);
        return definitions.Select(item => new WorkflowCatalogItem(new WorkflowId(item.WorkflowId), new WorkflowVersionId(item.VersionId),
            item.Name, item.Description, item.Status, item.PreferredBackend, item.UpdatedAtUtc) {
            TemplateKey = item.TemplateKey, TemplatePackKey = item.TemplatePackKey, TemplatePackVersion = item.TemplatePackVersion,
            SourceHash = item.SourceHash, ExternalNamespace = item.ExternalNamespace, ExternalKey = item.ExternalKey,
            Tags = ProjectTags(item.CreatedAtUtc, overrides.Where(row => row.DefinitionId == item.WorkflowId).ToList())
        });
    }

    private static IQueryable<RemoteTemplatePublication> WorkflowSharingOverrides(WorkflowDbContext db)
        => db.Set<RemoteTemplatePublication>().AsNoTracking().Where(row => row.Kind == RemoteTemplateKind.Workflow);

    private static IReadOnlyList<string> ProjectTags(DateTimeOffset createdAt, List<RemoteTemplatePublication> overrides) {
        var sharing = overrides.SingleOrDefault(row => row.CreatedUtcTicks == createdAt.UtcTicks);
        return DefinitionSharingTags.Project(null, sharing?.ApiAvailable ?? true, sharing?.SharedTemplate ?? false);
    }
    private readonly IProviderRuntimeProfileSource? runtimeProviderSource =
        providerSource ?? providerRegistry as IProviderRuntimeProfileSource;
    private readonly IWorkflowRuntimeBackendCatalog runtimeBackendCatalog = runtimeBackendCatalog ?? new WorkflowRuntimeBackendCatalog();
    private readonly PromptGalleryCompatibilityEvaluator promptCompatibilityEvaluator =
        promptCompatibilityEvaluator ?? new PromptGalleryCompatibilityEvaluator();

    public async Task<IReadOnlyList<WorkflowCatalogItem>> ListDefinitionsAsync(
        CancellationToken cancellationToken = default)
    {
        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var definitions = LatestDefinitionQuery(dbContext)
            .OrderByDescending(item => item.UpdatedAtUtc)
            .ThenBy(item => item.WorkflowId);
        return await ProjectCatalog(dbContext, definitions).ToListAsync(cancellationToken);
    }

    public async Task<WorkflowCatalogSearchPage> SearchDefinitionsAsync(
        WorkflowCatalogSearchQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var filtered = LatestDefinitionQuery(dbContext);
        if (query.Audience is { } audience) {
            var directlyAssigned = audience.DirectIds.ToArray();
            var linkedVersions = audience.LinkedVersions.ToArray();
            var policies = await RemoteTemplatePublicationStore.ReadCurrentWorkflowOverridesAsync(dbContext, cancellationToken);
            var hidden = policies.Where(item => !item.Value.ApiAvailable).Select(item => item.Key).ToArray();
            var published = audience.IncludePublished;
            var heads = filtered.Where(item => directlyAssigned.Contains(item.WorkflowId) ||
                item.Status == WorkflowLifecycleStatus.Active && !hidden.Contains(item.WorkflowId) && (published || linkedVersions.Contains(item.VersionId)));
            if (linkedVersions.Length == 0) {
                filtered = heads;
            } else {
                var pins = dbContext.Set<WorkflowDefinitionRecord>().AsNoTracking().Where(row => linkedVersions.Contains(row.VersionId) &&
                    row.Status == WorkflowLifecycleStatus.Active && !hidden.Contains(row.WorkflowId));
                filtered = heads.Concat(pins.Where(row => !heads.Any(head => head.WorkflowId == row.WorkflowId) &&
                    !pins.Any(other => other.WorkflowId == row.WorkflowId && other.Revision > row.Revision)));
            }
        }
        if (query.ApiVisibleOnly) {
            var sharing = await RemoteTemplatePublicationStore.ReadCurrentWorkflowOverridesAsync(dbContext, cancellationToken);
            var hidden = sharing.Where(entry => !entry.Value.ApiAvailable).Select(entry => entry.Key).ToArray();
            filtered = filtered.Where(item => !hidden.Contains(item.WorkflowId));
        }
        if (query.Status.HasValue)
        {
            filtered = filtered.Where(item => item.Status == query.Status.Value);
        }
        if (query.PreferredBackend.HasValue) {
            filtered = filtered.Where(item => item.PreferredBackend == query.PreferredBackend.Value);
        }

        if (query.Text is not null)
        {
            var normalizedText = query.Text.ToUpperInvariant();
            if (DefinitionSharingTags.IsManaged(query.Text)) {
                var overrides = await RemoteTemplatePublicationStore.ReadCurrentWorkflowOverridesAsync(dbContext, cancellationToken);
                var api = string.Equals(query.Text, DefinitionSharingTags.Api, StringComparison.OrdinalIgnoreCase);
                var ids = overrides.Where(row => api ? !row.Value.ApiAvailable : row.Value.SharedTemplate).Select(row => row.Key).ToArray();
                filtered = filtered.Where(item => item.Name.ToUpper().Contains(normalizedText) || item.Description.ToUpper().Contains(normalizedText) ||
                    (api ? !ids.Contains(item.WorkflowId) : ids.Contains(item.WorkflowId)));
            } else {
                filtered = filtered.Where(item => item.Name.ToUpper().Contains(normalizedText) || item.Description.ToUpper().Contains(normalizedText));
            }
        }

        var totalCount = await filtered.CountAsync(cancellationToken);
        var page = filtered
            .OrderByDescending(item => item.UpdatedAtUtc)
            .ThenBy(item => item.Name.ToUpper())
            .ThenBy(item => item.Name)
            .ThenBy(item => item.WorkflowId)
            .Skip(query.Offset)
            .Take(query.PageSize);
        var records = await ProjectCatalog(dbContext, page).ToArrayAsync(cancellationToken);

        return new WorkflowCatalogSearchPage(
            records,
            query.PageIndex,
            query.PageSize,
            totalCount);
    }

    public async Task<IReadOnlyList<WorkflowCatalogItem>> LookupDefinitionsAsync(
        WorkflowCatalogLookupQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (query.WorkflowIds.Count == 0)
        {
            return [];
        }

        var workflowIds = query.WorkflowIds
            .Select(workflowId => workflowId.Value)
            .ToArray();
        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var definitions = LatestDefinitionQuery(dbContext).Where(item => workflowIds.Contains(item.WorkflowId));
        return await ProjectCatalog(dbContext, definitions).ToArrayAsync(cancellationToken);
    }

    public async Task<WorkflowDefinitionDetail?> GetDefinitionAsync(
        WorkflowId workflowId,
        WorkflowVersionId? versionId = null,
        CancellationToken cancellationToken = default)
    {
        await using var db = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var records = versionId is { } version
            ? db.Set<WorkflowDefinitionRecord>().AsNoTracking().Where(row => row.WorkflowId == workflowId.Value && row.VersionId == version.Value)
            : LatestDefinitionQuery(db).Where(row => row.WorkflowId == workflowId.Value);
        return await ReadDetailAsync(db, records, cancellationToken);
    }

    public async Task<WorkflowDefinitionDetail?> GetLatestDefinitionByStatusAsync(
        WorkflowId workflowId,
        WorkflowLifecycleStatus status,
        CancellationToken cancellationToken = default)
    {
        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var definitions = dbContext.Set<WorkflowDefinitionRecord>().AsNoTracking();
        var records = (
                from head in dbContext.Set<WorkflowDefinitionHeadRecord>().AsNoTracking()
                join current in definitions
                    on new { head.WorkflowId, head.VersionId }
                    equals new { current.WorkflowId, current.VersionId }
                join candidate in definitions
                    on head.WorkflowId equals candidate.WorkflowId
                where head.WorkflowId == workflowId.Value &&
                      candidate.Status == status &&
                      (status != WorkflowLifecycleStatus.Active ||
                       current.Status == WorkflowLifecycleStatus.Draft ||
                       current.Status == WorkflowLifecycleStatus.Active)
                select candidate)
            .OrderByDescending(item => item.Revision);
        return await ReadDetailAsync(dbContext, records, cancellationToken);
    }

    public async Task<WorkflowDefinition> SaveDefinitionAsync(
        WorkflowDefinitionSaveRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Name);
        ArgumentNullException.ThrowIfNull(request.Graph);
        ArgumentNullException.ThrowIfNull(request.RuntimePolicy);

        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var workflowId = request.Id ?? WorkflowId.New();
        var definitions = dbContext.Set<WorkflowDefinitionRecord>();
        var heads = dbContext.Set<WorkflowDefinitionHeadRecord>();
        var head = await heads.SingleOrDefaultAsync(
            item => item.WorkflowId == workflowId.Value,
            cancellationToken);
        var current = head is null
            ? null
            : await definitions
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    item => item.WorkflowId == workflowId.Value && item.VersionId == head.VersionId,
                    cancellationToken);
        if (head is not null && current is null)
        {
            throw new InvalidOperationException(
                $"Workflow definition '{workflowId}' has a head that references missing version '{head.VersionId:D}'.");
        }

        if (head is null && await definitions
            .AsNoTracking()
            .AnyAsync(item => item.WorkflowId == workflowId.Value, cancellationToken))
        {
            throw new InvalidOperationException(
                $"Workflow definition '{workflowId}' has persisted versions but no current head.");
        }

        if (head?.VersionId != request.ExpectedVersionId?.Value) {
            throw CreateDefinitionConcurrencyException(workflowId);
        }

        var currentDefinition = current is null
            ? null
            : Deserialize<WorkflowDefinition>(current.DefinitionJson);
        var stableIdentity = WorkflowStableIdentityPolicy.Resolve(
            request,
            currentDefinition);
        if (stableIdentity.ExternalNamespace.Length > 0)
        {
            var identityConflict = await heads
                .AsNoTracking()
                .AnyAsync(
                    item =>
                        item.WorkflowId != workflowId.Value &&
                        item.ExternalNamespace == stableIdentity.ExternalNamespace &&
                        item.ExternalKey == stableIdentity.ExternalKey,
                    cancellationToken);
            if (identityConflict)
            {
                throw CreateExternalIdentityConflictException(
                    stableIdentity.ExternalNamespace,
                    stableIdentity.ExternalKey);
            }
        }

        var now = DateTimeOffset.UtcNow;
        var graphSnapshot = await SnapshotGraphAsync(dbContext, request.Graph, cancellationToken);
        var definition = new WorkflowDefinition(
            workflowId,
            WorkflowVersionId.New(),
            request.Name.Trim(),
            request.Description.Trim(),
            request.Status,
            graphSnapshot,
            request.RuntimePolicy,
            current?.CreatedAtUtc ?? now,
            now)
        {
            InputParameters = SnapshotInputParameters(request.InputParameters),
            TemplateKey = stableIdentity.TemplateKey,
            TemplatePackKey = stableIdentity.TemplatePackKey,
            TemplatePackVersion = stableIdentity.TemplatePackVersion,
            SourceHash = stableIdentity.SourceHash,
            ExternalNamespace = stableIdentity.ExternalNamespace,
            ExternalKey = stableIdentity.ExternalKey
        };

        ThrowIfValidationFailed(
            await ValidateDefinitionAsync(definition, cancellationToken),
            "Workflow definition save failed validation");

        definitions.Add(WorkflowDefinitionRecord.FromDefinition(
            definition,
            revision: (current?.Revision ?? 0) + 1));
        if (head is null)
        {
            heads.Add(new WorkflowDefinitionHeadRecord
            {
                WorkflowId = workflowId.Value,
                VersionId = definition.VersionId.Value,
                ExternalNamespace = definition.ExternalNamespace,
                ExternalKey = definition.ExternalKey
            });
        }
        else
        {
            head.VersionId = definition.VersionId.Value;
            head.ExternalNamespace = definition.ExternalNamespace;
            head.ExternalKey = definition.ExternalKey;
        }

        try
        {
            await CommitAuthoringAsync(dbContext, cancellationToken);
        }
        catch (DbUpdateConcurrencyException exception)
        {
            throw CreateDefinitionConcurrencyException(workflowId, exception);
        }
        catch (DbUpdateException exception) when (IsWorkflowExternalIdentityCollision(exception))
        {
            throw CreateExternalIdentityConflictException(
                definition.ExternalNamespace,
                definition.ExternalKey,
                exception);
        }
        catch (DbUpdateException exception) when (IsWorkflowDefinitionWriteCollision(exception))
        {
            throw CreateDefinitionConcurrencyException(workflowId, exception);
        }

        changes.Publish(definition.Id, current is null ? EditingChangeKind.Created
            : current.Status != definition.Status ? EditingChangeKind.LifecycleChanged : EditingChangeKind.EditableContentChanged);
        return definition;
    }

    public async Task<WorkflowDefinition> ChangeDefinitionStatusAsync(
        WorkflowDefinitionStatusChangeRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.ExpectedVersionId is null) {
            throw new WorkflowDefinitionConcurrencyException(
                $"Workflow definition '{request.WorkflowId}' requires its original version for a status change.");
        }

        var detail = await GetDefinitionAsync(request.WorkflowId, versionId: null, cancellationToken)
            ?? throw new KeyNotFoundException($"Workflow definition '{request.WorkflowId}' was not found.");
        if (request.Status == WorkflowLifecycleStatus.Active)
        {
            ThrowIfValidationFailed(await ValidateDefinitionAsync(detail.Definition, cancellationToken), "Workflow definition cannot be published");
        }

        return await SaveDefinitionAsync(
            new WorkflowDefinitionSaveRequest(
                detail.Definition.Id,
                request.ExpectedVersionId,
                detail.Definition.Name,
                detail.Definition.Description,
                request.Status,
                detail.Definition.Graph,
                detail.Definition.RuntimePolicy)
            {
                InputParameters = detail.Definition.InputParameters
            },
            cancellationToken);
    }

    public async Task<WorkflowDefinitionExportEnvelope?> ExportDefinitionAsync(
        WorkflowId workflowId,
        WorkflowVersionId? versionId = null,
        CancellationToken cancellationToken = default)
    {
        var detail = await GetDefinitionAsync(workflowId, versionId, cancellationToken);
        return detail is null
            ? null
            : new WorkflowDefinitionExportEnvelope(
                WorkflowDefinitionExchangeFormats.Current,
                detail.Definition,
                detail.Validation,
                DateTimeOffset.UtcNow);
    }

    public async Task<WorkflowDefinition> ImportDefinitionAsync(
        WorkflowDefinitionImportRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Envelope);
        ArgumentNullException.ThrowIfNull(request.Envelope.Definition);
        if (!request.PreserveWorkflowId && request.ExpectedVersionId.HasValue) {
            throw new InvalidOperationException("A workflow import original version requires preserving the target workflow identifier.");
        }
        if (!string.Equals(
            request.Envelope.SourceFormat,
            WorkflowDefinitionExchangeFormats.Current,
            StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Workflow definition import format '{request.Envelope.SourceFormat}' is not supported.");
        }

        var source = request.Envelope.Definition;
        var workflowId = request.PreserveWorkflowId ? source.Id : (WorkflowId?)null;
        var importedName = string.IsNullOrWhiteSpace(request.Name) ? source.Name : request.Name.Trim();
        var importedStatus = request.Status ?? WorkflowLifecycleStatus.Draft;

        return await SaveDefinitionAsync(
            new WorkflowDefinitionSaveRequest(
                workflowId,
                request.ExpectedVersionId,
                importedName,
                source.Description,
                importedStatus,
                source.Graph,
                source.RuntimePolicy)
            {
                InputParameters = source.InputParameters,
                TemplateProvenance = request.PreserveWorkflowId &&
                                     source.TemplateKey.Length > 0
                    ? new WorkflowTemplateProvenance(
                        source.TemplateKey,
                        source.TemplatePackKey,
                        source.TemplatePackVersion,
                        source.SourceHash)
                    : null,
                ExternalNamespace = request.PreserveWorkflowId
                    ? source.ExternalNamespace
                    : string.Empty,
                ExternalKey = request.PreserveWorkflowId
                    ? source.ExternalKey
                    : string.Empty
            },
            cancellationToken);
    }

    public async Task DeleteDefinitionAsync(
        WorkflowDefinitionDeleteRequest request,
        CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(request);
        var workflowId = request.Id;
        if (request.ExpectedVersionId.Value == Guid.Empty) {
            throw CreateDefinitionConcurrencyException(workflowId);
        }
        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var head = await dbContext.Set<WorkflowDefinitionHeadRecord>()
            .SingleOrDefaultAsync(item => item.WorkflowId == workflowId.Value, cancellationToken);
        if (head is null || head.VersionId != request.ExpectedVersionId.Value) {
            throw CreateDefinitionConcurrencyException(workflowId);
        }
        var records = await dbContext.Set<WorkflowDefinitionRecord>()
            .Where(item => item.WorkflowId == workflowId.Value)
            .ToListAsync(cancellationToken);
        var publications = await dbContext.Set<RemoteTemplatePublication>()
            .Where(item => item.Kind == RemoteTemplateKind.Workflow && item.DefinitionId == workflowId.Value)
            .ToListAsync(cancellationToken);
        dbContext.Remove(head);
        dbContext.RemoveRange(records);
        dbContext.RemoveRange(publications);
        try {
            await CommitAuthoringAsync(dbContext, cancellationToken);
        } catch (DbUpdateConcurrencyException error) {
            throw new WorkflowDefinitionConcurrencyException($"Workflow definition '{workflowId}' changed before deletion.", error);
        }
        changes.Publish(workflowId, EditingChangeKind.Deleted);
    }

    public async Task<WorkflowValidationResult> ValidateDefinitionAsync(
        WorkflowDefinition definition,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(definition);

        var componentSnapshot = await ListReferencedComponentsAsync(definition, cancellationToken);
        return await ValidateWithComponentsAsync(definition, componentSnapshot, creatingLocalPrompts: false, cancellationToken);
    }

    private async Task<WorkflowValidationResult> ValidateWithComponentsAsync(WorkflowDefinition definition,
        IReadOnlyList<LlmCallComponent> componentSnapshot, bool creatingLocalPrompts, CancellationToken cancellationToken) {
        var result = validator.Validate(definition, componentSnapshot);
        var issues = result.Issues.ToList();
        var calls = ResolveEffectiveNodeComponents(definition, componentSnapshot);
        var effectiveNodeComponents = calls.Select(call => call.Component).ToArray();

        if (definition.RuntimePolicy.RequireDurableProductionRuns &&
            definition.RuntimePolicy.PreferredBackend == WorkflowRuntimeBackendKind.InProcess)
        {
            issues.Add(new WorkflowValidationIssue(
                WorkflowValidationIssueCode.InvalidWorkflowSettings,
                "Durable production workflows cannot prefer the in-process runtime backend."));
        }

        issues.AddRange(WorkflowRuntimePolicyValidator.ValidateRegisteredBackendAvailability(
            definition.RuntimePolicy,
            runtimeBackendCatalog));

        var currentSettings = await GetSettingsAsync(cancellationToken);
        if (!currentSettings.HumanInLoopPolicy.AllowHumanInputNodes &&
            definition.Graph.Nodes.Any(node => node.Kind == WorkflowNodeKind.HumanInput))
        {
            issues.Add(new WorkflowValidationIssue(
                WorkflowValidationIssueCode.InvalidWorkflowSettings,
                "Human-in-loop nodes are disabled by workflow settings."));
        }

        IReadOnlyDictionary<Guid, PromptGalleryCompatibilitySnapshot>? compatibilitySnapshots = null;
        if (!creatingLocalPrompts) {
            var promptArtifactIds = effectiveNodeComponents.Select(component => component.PromptArtifactId).OfType<Guid>().Distinct().ToArray();
            var read = await promptGallery.GetCompatibilitySnapshotsAsync(promptArtifactIds, cancellationToken);
            if (read.IsSuccess && read.Value is { } snapshots) {
                compatibilitySnapshots = snapshots;
            } else {
                var detail = read.Errors.Count == 0 ? "The operation did not return compatibility metadata."
                    : string.Join(" ", read.Errors.Select(error => error.Message));
                issues.Add(new(WorkflowValidationIssueCode.InvalidComponentReference, $"Prompt Gallery execution validation failed closed. {detail}"));
            }
        }

        var providerSnapshot = await LoadProviderSnapshotAsync(effectiveNodeComponents, cancellationToken);

        foreach (var (component, decision) in calls)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var providerResolution = ResolveProvider(component, providerSnapshot);
            if (decision is null && component.ModelSettings.DecisionOnly.HasValue) {
                issues.Add(new(WorkflowValidationIssueCode.InvalidProviderModel, $"Component '{component.Id}' requires a decision node."));
            } else {
                issues.AddRange(ValidateProviderCompatibility(component, providerResolution, decision?.Protocol));
            }
            if (compatibilitySnapshots is not null)
            {
                issues.AddRange(ValidatePromptGalleryExecutionCompatibility(
                    component,
                    providerResolution.Provider,
                    compatibilitySnapshots));
            }
        }

        return new WorkflowValidationResult(issues);
    }

    private IReadOnlyList<WorkflowValidationIssue> ValidatePromptGalleryExecutionCompatibility(
        LlmCallComponent component,
        ProviderProfile? provider,
        IReadOnlyDictionary<Guid, PromptGalleryCompatibilitySnapshot> compatibilitySnapshots)
    {
        if (component.PromptArtifactId is not { } promptArtifactId)
        {
            return
            [
                new WorkflowValidationIssue(
                    WorkflowValidationIssueCode.InvalidComponentReference,
                    $"LLM Call Component '{component.Id}' has no canonical Prompt Gallery binding.")
            ];
        }

        if (!compatibilitySnapshots.TryGetValue(promptArtifactId, out var snapshot))
        {
            return
            [
                new WorkflowValidationIssue(
                    WorkflowValidationIssueCode.InvalidComponentReference,
                    $"LLM Call Component '{component.Id}' references unavailable Prompt Gallery item '{promptArtifactId:D}'.")
            ];
        }

        var compatibility = promptCompatibilityEvaluator.Evaluate(
            snapshot,
            new PromptGalleryConsumerContext(
                PromptGalleryConsumer.Workflow,
                PromptGalleryCompatibilityPurpose.Execution,
                Provider: provider?.Kind.ToString(),
                Model: component.Model,
                RequiresFinalVersion: true));
        return compatibility.Issues
            .Where(issue => issue.Severity == PromptCompatibilitySeverity.Error)
            .Select(issue => new WorkflowValidationIssue(
                WorkflowValidationIssueCode.InvalidComponentReference,
                $"LLM Call Component '{component.Id}' cannot execute with Prompt Gallery item '{promptArtifactId:D}': {issue.Message}"))
            .ToArray();
    }

    public async Task<IReadOnlyList<WorkflowProviderOption>> ListImageProviderOptionsAsync(CancellationToken cancellationToken = default) {
        cancellationToken.ThrowIfCancellationRequested();
        if (providerRegistry is null) {
            return [];
        }
        var profiles = await providerRegistry.ListProvidersAsync(cancellationToken);
        return WorkflowProviderOption.ImageOptions(profiles.Select(NormalizeProvider)).ToArray();
    }

    public async Task<IReadOnlyList<WorkflowProviderOption>> ListProviderOptionsAsync(
        CancellationToken cancellationToken = default)
    {
        if (providerRegistry is null)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return [];
        }

        var providers = await providerRegistry.ListProvidersAsync(cancellationToken);
        return providers
            .Select(NormalizeProvider)
            .Where(provider => provider.Purpose == ProviderProfilePurpose.Chat &&
                (InferenceServices.Read(provider.ConfigurationJson) is null ||
                 InferenceServices.Supports(provider, AgentProviderOperationKind.CompleteChat) ||
                 InferenceServices.Supports(provider, AgentProviderOperationKind.Decide)))
            .OrderByDescending(provider => provider.IsEnabled)
            .ThenBy(provider => provider.Name, StringComparer.OrdinalIgnoreCase)
            .Select(CreateProviderOption)
            .ToArray();
    }

    public async Task<IReadOnlyList<LlmCallComponent>> ListComponentsAsync(
        CancellationToken cancellationToken = default)
    {
        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var records = await dbContext.Set<WorkflowComponentRecord>()
            .AsNoTracking()
            .OrderBy(item => item.Name)
            .ToListAsync(cancellationToken);

        return (await HydrateComponentsAsync(records, cancellationToken))
            .OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public async Task<LlmCallComponent?> GetComponentAsync(
        WorkflowComponentId componentId,
        CancellationToken cancellationToken = default)
    {
        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var record = await dbContext.Set<WorkflowComponentRecord>()
            .AsNoTracking()
            .SingleOrDefaultAsync(item => item.Id == componentId.Value, cancellationToken);

        return record is null
            ? null
            : (await HydrateComponentsAsync([record], cancellationToken)).Single();
    }

    public async Task<LlmCallComponent> SaveComponentAsync(
        LlmCallComponentSaveRequest request,
        CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(request);
        request = Deserialize<LlmCallComponentSaveRequest>(Serialize(request));
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Name);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Model);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Instructions);
        ArgumentNullException.ThrowIfNull(request.ModelSettings);
        ArgumentNullException.ThrowIfNull(request.InputShape);
        ArgumentNullException.ThrowIfNull(request.ResultShape);

        var now = DateTimeOffset.UtcNow;
        var componentId = request.Id ?? WorkflowComponentId.New();
        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        await using var mutation = await SerializableMutationScope.BeginAsync(dbContext, $"workflow-component:{componentId.Value:D}", cancellationToken);
        using var participation = transactions.Enter(dbContext);
        await changes.DemandCommitAsync(cancellationToken);
        var current = request.Id.HasValue
            ? await dbContext.Set<WorkflowComponentRecord>()
                .SingleOrDefaultAsync(item => item.Id == request.Id.Value.Value, cancellationToken)
            : null;
        if (request.ExpectedRevision == Guid.Empty || current?.Revision != request.ExpectedRevision) {
            throw new WorkflowComponentConcurrencyException(request.Id ?? default);
        }
        var currentComponent = current is null
            ? null
            : (await HydrateComponentsAsync([current], cancellationToken)).Single();
        var revision = Guid.NewGuid();
        var componentCandidate = new LlmCallComponent(
            componentId,
            request.Name.Trim(),
            request.ProviderProfileId,
            request.Model.Trim(),
            request.Modality,
            request.ModelSettings,
            request.Instructions.Trim(),
            request.InputShape,
            request.ResultShape,
            request.Permissions,
            current?.CreatedAtUtc ?? now,
            now) {
            Revision = revision,
            LifetimeId = currentComponent?.LifetimeId ?? revision
        };

        var providerResolution = await ResolveProviderAsync(componentCandidate, cancellationToken);
        var validation = validator.Validate(WorkflowDefinitionValidator.CreateComponentValidationDefinition(componentCandidate), [componentCandidate]);
        var providerIssues = ValidateProviderCompatibility(componentCandidate, providerResolution, componentCandidate.ModelSettings.DecisionOnly);
        var issues = validation.Issues.Concat(providerIssues).ToArray();
        if (issues.Length > 0) {
            throw new WorkflowComponentValidationException(issues);
        }

        var existingPromptArtifactId = request.PromptArtifactId ?? currentComponent?.PromptArtifactId;
        PromptGalleryItemDetails? promptItem = null;
        var updateOwnedPromptModel = false;
        if (existingPromptArtifactId.HasValue) {
            promptItem = RequirePromptValue(
                await promptGallery.GetItemAsync(existingPromptArtifactId.Value, cancellationToken),
                "Prompt Gallery item");
            updateOwnedPromptModel = currentComponent is not null &&
                request.PromptArtifactId is null && request.PromptVersionId is null &&
                providerResolution.Provider is not null &&
                IsOwnedComponentPrompt(promptItem, currentComponent) &&
                string.Equals(promptItem.DraftContent.Trim(), currentComponent.Instructions.Trim(), StringComparison.Ordinal) &&
                promptItem.SupportedModels.Count > 0 &&
                !promptItem.SupportedModels.Any(model =>
                    string.Equals(model.Provider, providerResolution.Provider.Kind.ToString(), StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(model.Model, componentCandidate.Model, StringComparison.OrdinalIgnoreCase)) &&
                (currentComponent.ProviderProfileId != componentCandidate.ProviderProfileId || currentComponent.Model != componentCandidate.Model);
            if (updateOwnedPromptModel) {
                promptItem = promptItem with { SupportedModels = [
                    .. promptItem.SupportedModels.Select(model => model with { IsPreferred = false }),
                    new PromptProviderModel(providerResolution.Provider!.Kind.ToString(), componentCandidate.Model, IsPreferred: true)
                ] };
            }
            EnsurePromptCompatibility(
                promptItem,
                componentCandidate,
                PromptGalleryCompatibilityPurpose.Selection,
                providerResolution.Provider?.Kind.ToString());
        }

        PromptResolution resolution;
        try {
            resolution = await ResolvePromptSnapshotAsync(request, currentComponent, componentCandidate.Id,
                componentCandidate.LifetimeId, promptItem, providerResolution.Provider, updateOwnedPromptModel, cancellationToken);
        } catch (Exception error) when (IsComponentWriteConflict(error)) {
            throw new WorkflowComponentConcurrencyException(componentId, error);
        }
        var promptSnapshot = resolution.Snapshot;
        promptItem = resolution.Item ?? promptItem;
        var executionItem = promptItem?.Id == promptSnapshot.PromptArtifactId
            ? promptItem with {
                Status = PromptArtifactStatus.Final,
                CurrentVersionNumber = Math.Max(promptItem.CurrentVersionNumber, promptSnapshot.VersionNumber)
            }
            : RequirePromptValue(
                await promptGallery.GetItemAsync(promptSnapshot.PromptArtifactId, cancellationToken),
                "Prompt Gallery item");
        EnsurePromptCompatibility(
            executionItem,
            componentCandidate,
            PromptGalleryCompatibilityPurpose.Execution,
            providerResolution.Provider?.Kind.ToString());
        var component = componentCandidate with {
            Instructions = promptSnapshot.Content,
            PromptArtifactId = promptSnapshot.PromptArtifactId,
            PromptVersionId = promptSnapshot.PromptVersionId,
            PromptUpdatedAtUtc = resolution.Preparation?.Item.UpdatedAtUtc ??
                (request.PromptVersionId.HasValue ? executionItem.UpdatedAtUtc : currentComponent?.PromptUpdatedAtUtc)
        };

        if (current is null) {
            dbContext.Set<WorkflowComponentRecord>().Add(WorkflowComponentRecord.FromComponent(component));
        } else {
            current.Apply(component);
        }

        try {
            await changes.DemandCommitAsync(cancellationToken);
            await dbContext.SaveChangesAsync(cancellationToken);
            await changes.DemandCommitAsync(cancellationToken);
            await mutation.CommitAsync(cancellationToken);
        } catch (Exception exception) when (IsComponentWriteConflict(exception)) {
            throw new WorkflowComponentConcurrencyException(component.Id, exception);
        }
        participation.Dispose();
        await mutation.DisposeAsync();
        try {
            changes.PublishComponent(component.Id, current is null ? EditingChangeKind.Created : EditingChangeKind.EditableContentChanged);
            if (resolution.Preparation is { } preparation) {
                await promptMutations.CompleteVersionAsync(preparation, cancellationToken);
            }
        } catch (Exception error) {
            changes.ReportComponentFollowUpFailure(component.Id, component.Revision, error);
            return component with { RefreshRequired = true };
        }
        return component;
    }

    private void EnsurePromptCompatibility(
        PromptGalleryItemDetails item,
        LlmCallComponent component,
        PromptGalleryCompatibilityPurpose purpose,
        string? providerKind) {
        var suppressed = item.WarningSuppressions
            .Where(preference => preference.Consumer == PromptGalleryConsumer.Workflow)
            .Select(preference => preference.IssueCode)
            .ToHashSet();
        var compatibility = promptCompatibilityEvaluator.Evaluate(
            item,
            new PromptGalleryConsumerContext(
                PromptGalleryConsumer.Workflow,
                purpose,
                Provider: providerKind,
                Model: component.Model,
                RequiresFinalVersion: purpose == PromptGalleryCompatibilityPurpose.Execution),
            suppressed);
        var blockingIssues = purpose == PromptGalleryCompatibilityPurpose.Execution
            ? compatibility.Issues.Where(issue => issue.Severity == PromptCompatibilitySeverity.Error).ToArray()
            : compatibility.Issues.Where(issue =>
                issue.Severity == PromptCompatibilitySeverity.Error ||
                issue.Code == PromptCompatibilityIssueCode.ProviderModelNotSupported).ToArray();
        if (blockingIssues.Length > 0) {
            throw new InvalidOperationException(
                string.Join(" ", blockingIssues.Select(issue => issue.Message)));
        }
    }

    private async Task<PromptResolution> ResolvePromptSnapshotAsync(
        LlmCallComponentSaveRequest request,
        LlmCallComponent? currentComponent,
        WorkflowComponentId componentId,
        Guid lifetimeId,
        PromptGalleryItemDetails? loadedItem,
        ProviderProfile? provider,
        bool updateOwnedPromptModel,
        CancellationToken cancellationToken) {
        if (request.PromptVersionId is { } requestedVersionId) {
            var requestedSnapshot = RequirePromptValue(
                await promptGallery.GetVersionSnapshotAsync(requestedVersionId, cancellationToken),
                "Prompt Gallery version");
            if (request.PromptArtifactId is { } requestedArtifactId &&
                requestedSnapshot.PromptArtifactId != requestedArtifactId) {
                throw new InvalidOperationException(
                    $"Prompt Gallery version '{requestedVersionId:D}' does not belong to item '{requestedArtifactId:D}'.");
            }

            var selectedItem = loadedItem?.Id == requestedSnapshot.PromptArtifactId ? loadedItem : RequirePromptValue(
                await promptGallery.GetItemAsync(requestedSnapshot.PromptArtifactId, cancellationToken), "Prompt Gallery item");
            return new(requestedSnapshot, selectedItem, null);
        }

        if (request.PromptArtifactId.HasValue) {
            throw new InvalidOperationException("Selecting a Prompt Gallery item requires its explicit immutable version.");
        }
        var promptArtifactId = currentComponent?.PromptArtifactId;
        if (promptArtifactId is null) {
            var provenance = currentComponent is null
                ? PromptArtifactProvenance.WorkflowCreated
                : PromptArtifactProvenance.WorkflowMigration;
            var created = await CreateWorkflowPromptAsync(request, componentId, lifetimeId, provider, provenance, cancellationToken);
            return new(created.Snapshot, created.Item, created);
        }

        if (!updateOwnedPromptModel && currentComponent?.PromptArtifactId == promptArtifactId &&
            currentComponent.PromptVersionId is { } currentVersionId &&
            string.Equals(currentComponent.Instructions.Trim(), request.Instructions.Trim(), StringComparison.Ordinal)) {
            var unchanged = RequirePromptValue(
                await promptGallery.GetVersionSnapshotAsync(currentVersionId, cancellationToken), "Prompt Gallery version");
            return new(unchanged, loadedItem, null);
        }

        var item = loadedItem?.Id == promptArtifactId.Value
            ? loadedItem
            : RequirePromptValue(
                await promptGallery.GetItemAsync(promptArtifactId.Value, cancellationToken),
                "Prompt Gallery item");
        if (currentComponent is null || currentComponent.PromptUpdatedAtUtc is null ||
            currentComponent.PromptUpdatedAtUtc != item.UpdatedAtUtc ||
            item.Status != PromptArtifactStatus.Final ||
            !IsOwnedComponentPrompt(item, currentComponent) ||
            !string.Equals(item.DraftContent.Trim(), currentComponent.Instructions.Trim(), StringComparison.Ordinal)) {
            throw new WorkflowComponentConcurrencyException(componentId);
        }
        var originalSnapshot = RequirePromptValue(await promptGallery.GetVersionSnapshotAsync(
            currentComponent.PromptVersionId ?? throw new WorkflowComponentConcurrencyException(componentId), cancellationToken), "Prompt Gallery version");
        if (originalSnapshot.VersionNumber != item.CurrentVersionNumber) {
            throw new WorkflowComponentConcurrencyException(componentId);
        }
        var saveResult = await promptMutations.StageUpdateAndVersionAsync(
            new PromptGalleryDraft(
                item.Id,
                item.ProjectId,
                item.CollectionId,
                item.Title,
                item.Summary,
                item.Kind,
                item.Phase,
                request.Instructions,
                item.Tags,
                item.SupportedModels,
                item.SupportedConsumers,
                new PromptModelRecommendations(
                    request.ModelSettings.Temperature,
                    request.ModelSettings.MaxOutputTokens,
                    item.Recommendations.TopP),
                currentComponent.PromptUpdatedAtUtc),
            new PromptImportVersionRequest($"Updated by workflow component '{request.Name.Trim()}'"),
            cancellationToken);
        var updated = RequireComponentPromptPreparation(saveResult, componentId);
        return new(updated.Snapshot, updated.Item, updated);
    }

    private async Task<PromptVersionPreparation> CreateWorkflowPromptAsync(
        LlmCallComponentSaveRequest request,
        WorkflowComponentId componentId,
        Guid lifetimeId,
        ProviderProfile? provider,
        PromptArtifactProvenance provenance,
        CancellationToken cancellationToken) {
        IReadOnlyList<PromptProviderModel> supportedModels = provider is null
            ? []
            : [new PromptProviderModel(provider.Kind.ToString(), request.Model.Trim(), IsPreferred: true)];
        return RequireComponentPromptPreparation(
            await promptMutations.StageCreateImportedVersionAsync(
                new PromptGalleryImportRequest(
                    provenance,
                    ComponentPromptSourceKey(componentId, lifetimeId),
                    WorkflowPromptSourceCatalog,
                    new PromptGalleryDraft(
                    Id: null,
                    ProjectId: null,
                    CollectionId: null,
                    request.Name,
                    provenance == PromptArtifactProvenance.WorkflowMigration
                        ? $"Reusable instructions migrated from workflow component '{request.Name.Trim()}'."
                        : $"Reusable instructions created for workflow component '{request.Name.Trim()}'.",
                    PromptGalleryItemKind.FullPrompt,
                    Phase: "workflow",
                    request.Instructions,
                    Tags: ["workflow", "llm-call"],
                    SupportedModels: supportedModels,
                    SupportedConsumers: [PromptGalleryConsumer.Workflow],
                    Recommendations: new PromptModelRecommendations(
                        request.ModelSettings.Temperature,
                        request.ModelSettings.MaxOutputTokens)),
                    new PromptImportVersionRequest(
                        provenance == PromptArtifactProvenance.WorkflowMigration
                            ? $"Migrated from workflow component '{request.Name.Trim()}'"
                            : $"Created for workflow component '{request.Name.Trim()}'")),
                cancellationToken),
            componentId);
    }

    private sealed record PromptResolution(PromptVersionSnapshot Snapshot, PromptGalleryItemDetails? Item, PromptVersionPreparation? Preparation);

    private static bool IsComponentWriteConflict(Exception error) => error is DbUpdateConcurrencyException ||
        error.GetBaseException() is DbUpdateConcurrencyException or
            PostgresException { SqlState: PostgresErrorCodes.SerializationFailure or PostgresErrorCodes.UniqueViolation };

    private static bool IsOwnedComponentPrompt(PromptGalleryItemDetails item, LlmCallComponent component)
        => item.Source.Provenance is PromptArtifactProvenance.WorkflowCreated or PromptArtifactProvenance.WorkflowMigration &&
            item.Source.Catalog == WorkflowPromptSourceCatalog &&
            item.Source.Key == ComponentPromptSourceKey(component.Id, component.LifetimeId);

    private static string ComponentPromptSourceKey(WorkflowComponentId id, Guid lifetimeId)
        => lifetimeId == Guid.Empty ? $"workflow-component:{id.Value:D}" : $"workflow-component:{id.Value:D}:{lifetimeId:D}";

    private static PromptVersionPreparation RequireComponentPromptPreparation(Result<PromptVersionPreparation> result, WorkflowComponentId id) {
        if (result.Errors.Any(error => error.Code is PromptGalleryErrorCodes.ConcurrencyConflict or PromptGalleryErrorCodes.ImportExpectationRequired)) {
            throw new WorkflowComponentConcurrencyException(id);
        }
        return RequirePromptValue(result, "Prompt Gallery component mutation");
    }

    private static T RequirePromptValue<T>(Result<T> result, string resourceName) {
        if (result.IsSuccess && result.Value is not null) {
            return result.Value;
        }

        var detail = result.Errors.Count == 0
            ? "The operation did not return a value."
            : string.Join(" ", result.Errors.Select(error => $"{error.Code}: {error.Message}"));
        throw new InvalidOperationException($"{resourceName} operation failed. {detail}");
    }

    public async Task DeleteComponentAsync(
        WorkflowComponentDeleteRequest request,
        CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(request);
        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var record = await dbContext.Set<WorkflowComponentRecord>()
            .SingleOrDefaultAsync(item => item.Id == request.Id.Value, cancellationToken);
        if (record is null || request.ExpectedRevision == Guid.Empty || record.Revision != request.ExpectedRevision) {
            throw new WorkflowComponentConcurrencyException(request.Id);
        }

        dbContext.Remove(record);
        try {
            await CommitAuthoringAsync(dbContext, cancellationToken);
        } catch (DbUpdateConcurrencyException exception) {
            throw new WorkflowComponentConcurrencyException(request.Id, exception);
        }
        changes.PublishComponent(request.Id, EditingChangeKind.Deleted);
    }

    public async Task<WorkflowSettings> GetSettingsAsync(CancellationToken cancellationToken = default) {
        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var record = await dbContext.Set<WorkflowSettingsRecord>()
            .AsNoTracking()
            .SingleOrDefaultAsync(item => item.Id == DefaultSettingsId, cancellationToken);

        return record is null
            ? Deserialize<WorkflowSettings>(Serialize(WorkflowSettings.Default))
            : Deserialize<WorkflowSettings>(record.SettingsJson) with { UpdatedAtUtc = record.UpdatedAtUtc };
    }

    public async Task<WorkflowSettings> SaveSettingsAsync(
        WorkflowSettings settings,
        CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(settings);
        settings = Deserialize<WorkflowSettings>(Serialize(settings));
        if (settings.ArtifactPolicy.MaxInlinePayloadCharacters <= 0) {
            throw new InvalidOperationException("Workflow artifact inline payload limit must be positive.");
        }

        if (settings.HumanInLoopPolicy.DefaultRequestTimeoutMinutes <= 0) {
            throw new InvalidOperationException("Workflow human-in-loop timeout must be positive.");
        }

        var runtimeIssues = WorkflowRuntimePolicyValidator.ValidateRegisteredBackendAvailability(
            settings.DefaultRuntimePolicy,
            runtimeBackendCatalog);
        if (runtimeIssues.Count > 0) {
            throw new InvalidOperationException(
                $"Workflow default runtime policy is invalid: {string.Join(" ", runtimeIssues.Select(issue => issue.Message))}");
        }

        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var record = await dbContext.Set<WorkflowSettingsRecord>()
            .SingleOrDefaultAsync(item => item.Id == DefaultSettingsId, cancellationToken);
        if (settings.UpdatedAtUtc != record?.UpdatedAtUtc) {
            throw new WorkflowSettingsConcurrencyException();
        }
        var previousVoice = record is null
            ? WorkflowSettings.Default.VoiceSettings
            : Deserialize<WorkflowSettings>(record.SettingsJson).VoiceSettings;
        if (settings.VoiceSettings is null) {
            settings = settings with { VoiceSettings = previousVoice };
        } else if (record is not null && previousVoice is { } savedVoice &&
                   settings.VoiceSettings.SchemaVersion < savedVoice.SchemaVersion) {
            throw new ArgumentException("This client cannot preserve the saved voice routes. Read the current settings with a compatible client.");
        }
        var accepted = settings with { UpdatedAtUtc = WorkflowEditRevision.Next(record?.UpdatedAtUtc) };
        var content = Serialize(settings with { UpdatedAtUtc = null });
        if (record is null) {
            dbContext.Set<WorkflowSettingsRecord>().Add(new WorkflowSettingsRecord {
                Id = DefaultSettingsId,
                SettingsJson = content,
                UpdatedAtUtc = accepted.UpdatedAtUtc.Value
            });
        } else {
            record.SettingsJson = content;
            record.UpdatedAtUtc = accepted.UpdatedAtUtc.Value;
        }

        try {
            await CommitAuthoringAsync(dbContext, cancellationToken);
        } catch (DbUpdateConcurrencyException exception) {
            throw new WorkflowSettingsConcurrencyException(exception);
        } catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation }) {
            throw new WorkflowSettingsConcurrencyException(exception);
        }
        changes.PublishSettings(EditingOwner.AgentVoiceSettings, accepted);
        return accepted;
    }

    private async Task CommitAuthoringAsync(WorkflowDbContext context, CancellationToken cancellationToken) {
        await changes.DemandCommitAsync(cancellationToken);
        await using var transaction = context.Database.IsRelational()
            ? await context.Database.BeginTransactionAsync(cancellationToken)
            : null;
        await context.SaveChangesAsync(cancellationToken);
        await changes.DemandCommitAsync(cancellationToken);
        if (transaction is not null) {
            await transaction.CommitAsync(cancellationToken);
        }
    }

    private async Task<WorkflowDefinitionDetail?> ReadDetailAsync(WorkflowDbContext db, IQueryable<WorkflowDefinitionRecord> records,
        CancellationToken token) {
        var overrides = WorkflowSharingOverrides(db);
        var snapshot = await records.Select(item => new {
            item.DefinitionJson, Tags = ProjectTags(item.CreatedAtUtc, overrides.Where(row => row.DefinitionId == item.WorkflowId).ToList())
        }).FirstOrDefaultAsync(token);
        if (snapshot is null) {
            return null;
        }
        var definition = Deserialize<WorkflowDefinition>(snapshot.DefinitionJson);
        return new WorkflowDefinitionDetail(definition, await ValidateDefinitionAsync(definition, token)) { Tags = snapshot.Tags };
    }

    private async Task<ProviderResolution> ResolveProviderAsync(
        LlmCallComponent component,
        CancellationToken cancellationToken)
    {
        if (!component.ProviderProfileId.HasValue || runtimeProviderSource is null)
        {
            return new ProviderResolution(ShouldValidate: false, Provider: null);
        }

        var provider = await runtimeProviderSource.GetProviderAsync(component.ProviderProfileId.Value, cancellationToken);
        return new ProviderResolution(
            ShouldValidate: true,
            provider is null ? null : NormalizeProvider(provider));
    }

    private async Task<IReadOnlyDictionary<Guid, ProviderProfile>> LoadProviderSnapshotAsync(
        IReadOnlyCollection<LlmCallComponent> components,
        CancellationToken cancellationToken)
    {
        if (runtimeProviderSource is null)
        {
            return new Dictionary<Guid, ProviderProfile>();
        }

        var providerIds = components
            .Select(component => component.ProviderProfileId)
            .OfType<Guid>()
            .ToHashSet();
        if (providerIds.Count == 0)
        {
            return new Dictionary<Guid, ProviderProfile>();
        }

        var providers = await runtimeProviderSource.ListProvidersAsync(cancellationToken);
        return providers
            .Where(provider => providerIds.Contains(provider.Id))
            .Select(NormalizeProvider)
            .ToDictionary(provider => provider.Id);
    }

    private ProviderResolution ResolveProvider(
        LlmCallComponent component,
        IReadOnlyDictionary<Guid, ProviderProfile> providerSnapshot)
    {
        if (!component.ProviderProfileId.HasValue || runtimeProviderSource is null)
        {
            return new ProviderResolution(ShouldValidate: false, Provider: null);
        }

        return new ProviderResolution(
            ShouldValidate: true,
            providerSnapshot.GetValueOrDefault(component.ProviderProfileId.Value));
    }

    private IReadOnlyList<WorkflowValidationIssue> ValidateProviderCompatibility(
        LlmCallComponent component,
        ProviderResolution resolution,
        DecisionProtocol? decision)
    {
        if (decision is { } operation) {
            return resolution.Provider is { IsEnabled: true } profile &&
                DecisionModelPolicy.Supports(profile, new(profile.Id, component.Model, operation))
                ? [] : [new(WorkflowValidationIssueCode.InvalidProviderModel, "The decision model or operation is unavailable.")];
        }
        if (!resolution.ShouldValidate)
        {
            return [];
        }

        if (resolution.Provider is not { } provider)
        {
            return
            [
                new WorkflowValidationIssue(
                    WorkflowValidationIssueCode.InvalidProviderModel,
                    $"LLM Call Component '{component.Id}' references provider '{component.ProviderProfileId.GetValueOrDefault():D}', which does not exist.")
            ];
        }

        if (!provider.IsEnabled)
        {
            return
            [
                new WorkflowValidationIssue(
                    WorkflowValidationIssueCode.InvalidProviderModel,
                    $"LLM Call Component '{component.Id}' references disabled provider '{provider.Name}'.")
            ];
        }

        if (provider.Purpose != ProviderProfilePurpose.Chat)
        {
            return
            [
                new WorkflowValidationIssue(
                    WorkflowValidationIssueCode.InvalidProviderModel,
                    $"LLM Call Component '{component.Id}' references provider '{provider.Name}', which is not a chat provider.")
            ];
        }

        if (!DecisionModelPolicy.SupportsChat(provider, component.Model)) {
            return [new(WorkflowValidationIssueCode.InvalidProviderModel, "The selected model only supports decision calls.")];
        }
        var featureMatrix = ResolveProviderFeatureMatrix(provider);
        var providerSupportsVision = featureMatrix?.SupportsVision ?? true;
        if (component.Modality is (WorkflowModality.Vision or WorkflowModality.Multimodal) && !providerSupportsVision)
        {
            return
            [
                new WorkflowValidationIssue(
                    WorkflowValidationIssueCode.UnsupportedModality,
                    $"LLM Call Component '{component.Id}' requires vision support but provider '{provider.Name}' does not support vision.")
            ];
        }

        var providerSupportsStructuredOutput = featureMatrix?.SupportsStructuredOutput ?? true;
        if (component.ModelSettings.RequireJsonOutput && !providerSupportsStructuredOutput)
        {
            return
            [
                new WorkflowValidationIssue(
                    WorkflowValidationIssueCode.InvalidProviderModel,
                    $"LLM Call Component '{component.Id}' requires structured JSON output but provider '{provider.Name}' does not support structured output.")
            ];
        }

        var effectiveModel = string.IsNullOrWhiteSpace(component.Model)
            ? provider.DefaultModel
            : component.Model.Trim();
        if (!ProviderPricingDefaults.TryFindPrice(provider.ModelPrices, effectiveModel, out _))
        {
            return
            [
                new WorkflowValidationIssue(
                    WorkflowValidationIssueCode.InvalidProviderModel,
                    $"LLM Call Component '{component.Id}' model '{effectiveModel}' requires a model price row on provider '{provider.Name}'.")
            ];
        }

        return [];
    }

    private sealed record ProviderResolution(bool ShouldValidate, ProviderProfile? Provider);

    private ProviderProfile NormalizeProvider(ProviderProfile provider)
    {
        return providerProfileService?.NormalizeImportedProfile(provider) ?? provider;
    }

    private ProviderFeatureMatrix? ResolveProviderFeatureMatrix(ProviderProfile provider)
    {
        return providerProfileService?.ResolveFeatureMatrix(provider);
    }

    private WorkflowProviderOption CreateProviderOption(ProviderProfile provider) =>
        WorkflowProviderOption.FromProfile(provider, ResolveProviderFeatureMatrix(provider));

    private async Task<IReadOnlyList<LlmCallComponent>> ListReferencedComponentsAsync(
        WorkflowDefinition definition,
        CancellationToken cancellationToken)
    {
        var referencedComponentIds = definition.Graph.Nodes
            .Where(node => node.Kind == WorkflowNodeKind.LlmCall && node.Settings.ComponentId.HasValue)
            .Select(node => node.Settings.ComponentId!.Value.Value)
            .ToHashSet();
        if (referencedComponentIds.Count == 0)
        {
            return [];
        }

        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var records = await dbContext.Set<WorkflowComponentRecord>()
            .AsNoTracking()
            .Where(item => referencedComponentIds.Contains(item.Id))
            .OrderBy(item => item.Name)
            .ToListAsync(cancellationToken);

        return (await HydrateComponentsAsync(records, cancellationToken))
            .Where(component => referencedComponentIds.Contains(component.Id.Value))
            .ToArray();
    }


    private async Task<WorkflowGraph> SnapshotGraphAsync(
        WorkflowDbContext dbContext,
        WorkflowGraph graph,
        CancellationToken cancellationToken)
    {
        var referencedComponentIds = graph.Nodes
            .Where(node => node.Kind == WorkflowNodeKind.LlmCall)
            .Select(node => node.Settings.ComponentId?.Value)
            .OfType<Guid>()
            .Distinct()
            .ToArray();
        var records = referencedComponentIds.Length == 0
            ? []
            : await dbContext.Set<WorkflowComponentRecord>()
                .AsNoTracking()
                .Where(record => referencedComponentIds.Contains(record.Id))
                .ToListAsync(cancellationToken);
        var components = (await HydrateComponentsAsync(records, cancellationToken))
            .ToDictionary(component => component.Id.Value);

        return new WorkflowGraph(
            graph.StartNodeId,
            graph.Nodes
                .Select(node => SnapshotNode(node, components))
                .ToArray(),
            graph.Edges.ToArray());
    }

    private async Task<IReadOnlyList<LlmCallComponent>> HydrateComponentsAsync(
        IReadOnlyList<WorkflowComponentRecord> records,
        CancellationToken cancellationToken)
    {
        if (records.Count == 0)
        {
            return [];
        }

        var currentRecords = records
            .Where(record => record.PromptGalleryBindingSchemaVersion == WorkflowPersistenceSchemaVersions.PromptGalleryBinding)
            .ToArray();
        var unsupported = records.FirstOrDefault(record =>
            record.PromptGalleryBindingSchemaVersion > WorkflowPersistenceSchemaVersions.PromptGalleryBinding);
        if (unsupported is not null)
        {
            throw new InvalidOperationException(
                $"Workflow component '{unsupported.Id}' uses unsupported Prompt Gallery binding schema version '{unsupported.PromptGalleryBindingSchemaVersion}'.");
        }

        var versionIds = currentRecords
            .Select(record => record.PromptVersionId ?? throw new InvalidOperationException(
                $"Workflow component '{record.Id}' has no Prompt Gallery version binding."))
            .Distinct()
            .ToArray();
        var snapshots = versionIds.Length == 0
            ? []
            : RequirePromptValue(
                await promptGallery.GetVersionSnapshotsAsync(versionIds, cancellationToken),
                "Prompt Gallery versions");
        var snapshotsById = snapshots.ToDictionary(snapshot => snapshot.PromptVersionId);

        return records
            .Select(record => record.PromptGalleryBindingSchemaVersion == WorkflowPersistenceSchemaVersions.PromptGalleryBinding
                ? record.Hydrate(snapshotsById.GetValueOrDefault(record.PromptVersionId!.Value)
                    ?? throw new InvalidOperationException(
                        $"Workflow component '{record.Id}' references missing Prompt Gallery version '{record.PromptVersionId}'."))
                : Deserialize<LlmCallComponent>(record.ComponentJson) with { Revision = record.Revision })
            .ToArray();
    }

    private static WorkflowNode SnapshotNode(
        WorkflowNode node,
        IReadOnlyDictionary<Guid, LlmCallComponent> components)
    {
        if (node.Settings.Decision is not null || node.Kind != WorkflowNodeKind.LlmCall ||
            node.Settings.ComponentId is not { } componentId ||
            !components.TryGetValue(componentId.Value, out var component))
        {
            return node with { Ports = node.Ports.ToArray() };
        }

        return node with
        {
            Ports = node.Ports.ToArray(),
            Settings = node.Settings with
            {
                ProviderProfileId = node.Settings.ProviderProfileId ?? component.ProviderProfileId,
                Model = string.IsNullOrWhiteSpace(node.Settings.Model)
                    ? component.Model
                    : node.Settings.Model.Trim(),
                Instructions = string.IsNullOrWhiteSpace(node.Settings.Instructions)
                    ? component.Instructions
                    : node.Settings.Instructions
            }
        };
    }

    private static IReadOnlyList<(LlmCallComponent Component, WorkflowDecisionBinding? Decision)> ResolveEffectiveNodeComponents(
        WorkflowDefinition definition,
        IReadOnlyList<LlmCallComponent> components)
    {
        var componentsById = components.ToDictionary(component => component.Id);
        return definition.Graph.Nodes
            .Where(node => node.Kind == WorkflowNodeKind.LlmCall && node.Settings.ComponentId.HasValue)
            .Select(node => (Node: node, Component: componentsById.GetValueOrDefault(node.Settings.ComponentId!.Value)))
            .Where(item => item.Component is not null)
            .Select(item => (item.Component! with
            {
                ProviderProfileId = item.Node.Settings.ProviderProfileId ?? item.Component.ProviderProfileId,
                Model = string.IsNullOrWhiteSpace(item.Node.Settings.Model)
                    ? item.Component.Model
                    : item.Node.Settings.Model.Trim()
            }, item.Node.Settings.Decision))
            .ToArray();
    }

    private static IReadOnlyList<WorkflowInputParameterDescriptor> SnapshotInputParameters(
        IReadOnlyList<WorkflowInputParameterDescriptor> inputParameters)
        => inputParameters
            .Select(parameter => parameter with
            {
                OptionSource = parameter.OptionSource with
                {
                    StaticOptions = parameter.OptionSource.StaticOptions.ToArray()
                }
            })
            .ToArray();

    private static void ThrowIfValidationFailed(
        WorkflowValidationResult validation,
        string messagePrefix)
    {
        if (validation.Succeeded)
        {
            return;
        }

        throw new WorkflowDefinitionValidationException(
            $"{messagePrefix}: {string.Join(" ", validation.Issues.Select(issue => issue.Message))}");
    }

    private static InvalidOperationException CreateDefinitionConcurrencyException(
        WorkflowId workflowId,
        Exception? innerException = null)
        => new WorkflowDefinitionConcurrencyException(
            $"Workflow definition '{workflowId}' was updated by another request.",
            innerException);

    private static InvalidOperationException CreateExternalIdentityConflictException(
        string externalNamespace,
        string externalKey,
        Exception? innerException = null)
    {
        var message =
            $"Workflow external identity '{externalNamespace}/{externalKey}' is already bound to another workflow.";
        return innerException is null
            ? new InvalidOperationException(message)
            : new InvalidOperationException(message, innerException);
    }

    private static bool IsWorkflowExternalIdentityCollision(DbUpdateException exception)
        => DbUpdateExceptionClassifier.IsUniqueConstraintViolation(exception) &&
           DbUpdateExceptionClassifier.GetConstraintName(exception) ==
           WorkflowDefinitionPersistenceConstraints.ExternalIdentityUniqueIndex;

    internal static bool IsWorkflowDefinitionWriteCollision(DbUpdateException exception)
    {
        if (!DbUpdateExceptionClassifier.IsUniqueConstraintViolation(exception))
        {
            return false;
        }

        return DbUpdateExceptionClassifier.GetConstraintName(exception) is
            WorkflowDefinitionPersistenceConstraints.HeadPrimaryKey or
            WorkflowDefinitionPersistenceConstraints.RevisionUniqueIndex;
    }

    private static IQueryable<WorkflowDefinitionRecord> LatestDefinitionQuery(WorkflowDbContext dbContext)
        => from head in dbContext.Set<WorkflowDefinitionHeadRecord>().AsNoTracking()
           join record in dbContext.Set<WorkflowDefinitionRecord>().AsNoTracking()
               on new { head.WorkflowId, head.VersionId }
               equals new { record.WorkflowId, record.VersionId }
           select record;

    private static string Serialize<T>(T value) => JsonSerializer.Serialize(value, JsonOptions);

    private static T Deserialize<T>(string json)
    {
        return JsonSerializer.Deserialize<T>(json, JsonOptions)
            ?? throw new InvalidOperationException($"Stored workflow JSON could not be deserialized as '{typeof(T).Name}'.");
    }

}

public sealed partial class PersistentWorkflowRunStore(IDbContextFactory<WorkflowDbContext> dbContextFactory,
    IWorkflowScheduledSourceAuthorityPolicy? scheduledSourceAuthority = null,
    CoordinatedDatabaseTransaction? coordinatedTransactions = null,
    IWorkflowStructureSourceAuthorityPolicy? structureSourceAuthority = null,
    WorkflowProcessToolAdmission? processToolAdmission = null,
    IWorkflowMappedProcessSourceAuthority? mappedProcessSource = null) :
    IWorkflowRunStore,
    IWorkflowArtifactStore,
    IWorkflowExternalRequestStore,
    IWorkflowOverviewStore,
    IWorkflowDashboardActivityStore,
    IWorkflowProjectStructureReportStore
{
    private const int MaximumOverviewRecentTake = 12;
    private const int MaximumOverviewTopWorkflowTake = 10;
    private const int MaximumTransactionAttempts = 5;
    private const int InitialTransactionRetryDelayMilliseconds = 100;

    public Task CreateRunWithStartedEventAsync(WorkflowRunSnapshot run, WorkflowEventRecord startedEvent,
        CancellationToken cancellationToken = default) => RetryAbortedTransactionAsync(async () => {
            await CreateRunWithStartedEventAttemptAsync(run, startedEvent, cancellationToken);
            return true;
        }, cancellationToken);

    private async Task CreateRunWithStartedEventAttemptAsync(
        WorkflowRunSnapshot run,
        WorkflowEventRecord startedEvent,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(startedEvent);
        if (run.RunId != startedEvent.RunId)
        {
            throw new InvalidOperationException("Workflow run and started event must use the same run id.");
        }

        if (startedEvent.Kind != WorkflowEventKind.Started)
        {
            throw new InvalidOperationException("Initial workflow persistence requires a Started event.");
        }

        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        await using var source = await AcquireStructureSourceAsync(dbContext, run, cancellationToken);
        if (WorkflowPersistenceProvider.IsInMemory(dbContext))
        {
            using var participation = source is not null ? coordinatedTransactions!.Enter(dbContext) : null;
            if (source is not null) {
                await source.RequireForMutationAsync(cancellationToken);
            }
            await CreateRunWithStartedEventInMemoryAsync(
                dbContext,
                run,
                startedEvent,
                cancellationToken);
            return;
        }

        WorkflowPersistenceProvider.EnsureRelational(dbContext);
        await using var transaction = await dbContext.Database.BeginTransactionAsync(
            source is null && dbContext.Database.IsNpgsql() ? IsolationLevel.ReadCommitted : IsolationLevel.Serializable,
            cancellationToken);
        using var coordination = source is not null ? coordinatedTransactions!.Enter(dbContext) : null;
        if (source is not null) {
            await source.RequireForMutationAsync(cancellationToken);
        }
        if (run.Origin is WorkflowLaunchOrigin.ProcessDispatchAssignment mapped) {
            await PersistentWorkflowProcessAssignmentRunQuery.RequireVacantAsync(dbContext, mapped, cancellationToken);
        }
        if (await dbContext.Set<WorkflowRunRecordEntity>().AnyAsync(row => row.RunId == run.RunId.Value, cancellationToken)) {
            throw new WorkflowRunAlreadyExistsException(run.RunId);
        }
        dbContext.Set<WorkflowRunRecordEntity>().Add(WorkflowRunRecordEntity.FromSnapshot(run));
        StageStartedEvent(dbContext, run, startedEvent);
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
            if (source is not null) {
                await source.RequireForMutationAsync(cancellationToken);
            }
            await transaction.CommitAsync(cancellationToken);
            coordination?.Dispose();
        }
        catch (DbUpdateException exception) when (IsWorkflowRunPrimaryKeyViolation(exception) || IsWorkflowEventPrimaryKeyViolation(exception)) {
            await transaction.RollbackAsync(CancellationToken.None);
            if (!IsWorkflowRunPrimaryKeyViolation(exception)) {
                await using var verify = await dbContextFactory.CreateDbContextAsync(cancellationToken);
                if (!await verify.Set<WorkflowRunRecordEntity>().AnyAsync(row => row.RunId == run.RunId.Value, cancellationToken)) {
                    throw;
                }
            }
            throw new WorkflowRunAlreadyExistsException(run.RunId);
        }
    }

    private async Task<IWorkflowStructureSourceAuthorityLease?> AcquireStructureSourceAsync(WorkflowDbContext database,
        WorkflowRunSnapshot run, CancellationToken cancellationToken) {
        if (run.Origin is WorkflowLaunchOrigin.ProcessAssignment) {
            throw new InvalidOperationException("Legacy mapped Process origin remains observable but cannot admit a new Workflow without its actual dispatch claim.");
        }
        if (run.Origin is WorkflowLaunchOrigin.ProcessDispatchAssignment mapped) {
            if (await database.Set<WorkflowRunRecordEntity>().AsNoTracking().AnyAsync(row => row.RunId == run.RunId.Value, cancellationToken)) {
                throw new WorkflowRunAlreadyExistsException(run.RunId);
            }
            if (coordinatedTransactions is null || mappedProcessSource is null || run.WorkflowId != mapped.Dispatch.WorkflowId ||
                    mapped.Dispatch.RequestedVersionId is { } version && run.VersionId != version) {
                throw new InvalidOperationException("Mapped Workflow admission requires its exact selected executor, Process source policy and actual transaction coordinator.");
            }
            return await mappedProcessSource.AcquireForMutationAsync(mapped, cancellationToken);
        }
        if (run.Origin is WorkflowLaunchOrigin.ProcessToolInvocation tool) {
            if (await database.Set<WorkflowRunRecordEntity>().AsNoTracking().AnyAsync(row => row.RunId == run.RunId.Value, cancellationToken)) {
                throw new WorkflowRunAlreadyExistsException(run.RunId);
            }
            if (tool.Invocation.PreparedRunId != run.RunId || tool.Invocation.ToolName != WorkflowToolPolicy.WorkflowsRunStart ||
                    coordinatedTransactions is null || processToolAdmission is null) {
                throw new InvalidOperationException("Process tool Workflow admission requires its exact proposal, source policy and actual transaction coordinator.");
            }
            return await processToolAdmission.AcquireForMutationAsync(run, cancellationToken);
        }
        if (run.Origin?.StructureAuthority is not { ProjectScope: not null } authority) {
            var scheduled = await AcquireScheduledSourceAsync(database, run, cancellationToken);
            return scheduled is null ? null : new LegacyScheduledSource(scheduled);
        }
        if (await database.Set<WorkflowRunRecordEntity>().AsNoTracking().AnyAsync(row => row.RunId == run.RunId.Value, cancellationToken)) {
            throw new WorkflowRunAlreadyExistsException(run.RunId);
        }
        if (run.Origin is WorkflowLaunchOrigin.AgentRuntimeInvocation && authority.ProjectScope.WorkflowStartCapabilityId is null) {
            throw new InvalidOperationException("The Workflow tool admission has no original launch capability binding.");
        }
        if (run.Origin is WorkflowLaunchOrigin.AgentRuntimeInvocation && authority.AgentGovernance is { } governance &&
                governance.AllowedOperations.Count > 0 && !governance.AllowedOperations.Contains(WorkflowToolPolicy.WorkflowsRunStart)) {
            throw new InvalidOperationException("The original Agent execution ceiling does not allow the Workflow launch tool.");
        }
        if (run.Origin is WorkflowLaunchOrigin.SchedulerPlanRun scheduledOrigin &&
                (authority.SchedulerAuthority is not { } schedule || schedule.PlanId != scheduledOrigin.PlanId ||
                    schedule.FireAdmissionId != scheduledOrigin.PlanRunId || scheduledOrigin.PreparedRunId != run.RunId)) {
            throw new WorkflowScheduledSourceAuthorityException("The Workflow source does not match its exact saved Scheduler fire.");
        }
        if (coordinatedTransactions is null || structureSourceAuthority is null) {
            throw new InvalidOperationException("Scoped Workflow admission requires its source policy and actual transaction coordinator.");
        }
        return await structureSourceAuthority.AcquireAsync(authority, WorkflowStructureAuthorityUse.Admission,
            cancellationToken: cancellationToken);
    }

    private sealed class LegacyScheduledSource(IWorkflowScheduledSourceAuthorityLease inner) : IWorkflowStructureSourceAuthorityLease {
        public Task RequireForMutationAsync(CancellationToken cancellationToken = default) => inner.RequireForMutationAsync(cancellationToken);
        public ValueTask DisposeAsync() => inner.DisposeAsync();
    }

    private async Task<IWorkflowScheduledSourceAuthorityLease?> AcquireScheduledSourceAsync(WorkflowDbContext database,
        WorkflowRunSnapshot run, CancellationToken cancellationToken) {
        if (run.Origin is not WorkflowLaunchOrigin.SchedulerPlanRun scheduled) {
            return null;
        }
        if (await database.Set<WorkflowRunRecordEntity>().AsNoTracking().AnyAsync(row => row.RunId == run.RunId.Value, cancellationToken)) {
            throw new WorkflowRunAlreadyExistsException(run.RunId);
        }
        if (scheduled.StructureAuthority is not { SchedulerAuthority: { } binding } authority ||
                binding.PlanId != scheduled.PlanId || binding.FireAdmissionId != scheduled.PlanRunId ||
                scheduled.PreparedRunId != run.RunId) {
            throw new WorkflowScheduledSourceAuthorityException("The scheduled Workflow requires its exact saved fire and source authority before a new admission; reconcile legacy source evidence first.");
        }
        if (scheduledSourceAuthority is null || coordinatedTransactions is null) {
            throw new InvalidOperationException("Scheduled Workflow admission requires configured source authority and transaction coordination.");
        }
        return await scheduledSourceAuthority.AcquireAsync(authority, cancellationToken);
    }

    public Task<WorkflowRunTransitionResult> TryTransitionRunAsync(WorkflowRunId runId,
        IReadOnlyCollection<WorkflowRunState> expectedStates, WorkflowRunSnapshot updatedRun,
        WorkflowEventRecord? transitionEvent = null, CancellationToken cancellationToken = default) =>
        RetryAbortedTransactionAsync(() => TryTransitionRunAttemptAsync(runId, expectedStates, updatedRun, transitionEvent, cancellationToken), cancellationToken);

    private async Task<WorkflowRunTransitionResult> TryTransitionRunAttemptAsync(
        WorkflowRunId runId,
        IReadOnlyCollection<WorkflowRunState> expectedStates,
        WorkflowRunSnapshot updatedRun,
        WorkflowEventRecord? transitionEvent = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(expectedStates);
        ArgumentNullException.ThrowIfNull(updatedRun);
        if (updatedRun.RunId != runId || transitionEvent is not null && transitionEvent.RunId != runId)
        {
            throw new InvalidOperationException("Workflow transition records must use the requested run id.");
        }

        var states = expectedStates.Distinct().ToArray();
        if (states.Length == 0)
        {
            return new WorkflowRunTransitionResult(false, await GetRunAsync(runId, cancellationToken));
        }

        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        if (WorkflowPersistenceProvider.IsInMemory(dbContext))
        {
            return await TryTransitionRunInMemoryAsync(
                dbContext,
                runId,
                states,
                updatedRun,
                transitionEvent,
                cancellationToken);
        }

        WorkflowPersistenceProvider.EnsureRelational(dbContext);
        var isPostgres = dbContext.Database.IsNpgsql();
        await using var transaction = await dbContext.Database.BeginTransactionAsync(
            isPostgres ? IsolationLevel.ReadCommitted : IsolationLevel.Serializable,
            cancellationToken);
        var currentQuery = isPostgres ? dbContext.Set<WorkflowRunRecordEntity>().FromSql(
            $"SELECT * FROM \"AgentFramework_WorkflowRuns\" WHERE \"RunId\" = {runId.Value} FOR UPDATE")
            : dbContext.Set<WorkflowRunRecordEntity>();
        var current = await currentQuery.AsNoTracking().SingleOrDefaultAsync(row => row.RunId == runId.Value, cancellationToken);
        if (current is null) {
            return new(false, null);
        }
        RequireFrozenAuthority(current, updatedRun);
        var originJson = WorkflowRunRecordEntity.SerializeOrigin(updatedRun.Origin);
        var originKind = updatedRun.Origin?.Kind;
        var originProjectId = WorkflowRunRecordEntity.ResolveOriginProjectId(updatedRun.Origin);
        var originProcessRunId = WorkflowRunRecordEntity.ResolveOriginProcessRunId(updatedRun.Origin);
        var originProcessAssignmentId = WorkflowRunRecordEntity.ResolveOriginProcessAssignmentId(updatedRun.Origin);
        var reportingActivityAtUtc = WorkflowRunRecordEntity.ResolveReportingActivityAtUtc(updatedRun);
        var affected = await dbContext.Set<WorkflowRunRecordEntity>()
            .Where(record => record.RunId == runId.Value && states.Contains(record.State))
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(record => record.WorkflowId, updatedRun.WorkflowId.Value)
                .SetProperty(record => record.VersionId, updatedRun.VersionId.Value)
                .SetProperty(record => record.State, updatedRun.State)
                .SetProperty(record => record.Backend, updatedRun.Backend)
                .SetProperty(record => record.BackendRunId, updatedRun.BackendRunId)
                .SetProperty(record => record.Summary, updatedRun.Summary)
                .SetProperty(record => record.CreatedAtUtc, updatedRun.CreatedAtUtc)
                .SetProperty(record => record.UpdatedAtUtc, updatedRun.UpdatedAtUtc)
                .SetProperty(record => record.TerminalAtUtc, updatedRun.TerminalAtUtc)
                .SetProperty(record => record.ReportingActivityAtUtc, reportingActivityAtUtc)
                .SetProperty(record => record.OriginJson, originJson)
                .SetProperty(record => record.OriginKind, originKind)
                .SetProperty(record => record.OriginProjectId, originProjectId)
                .SetProperty(record => record.OriginProcessRunId, originProcessRunId)
                .SetProperty(record => record.OriginProcessAssignmentId, originProcessAssignmentId),
                cancellationToken);
        if (affected == 0)
        {
            var currentRecord = await dbContext.Set<WorkflowRunRecordEntity>()
                .AsNoTracking()
                .SingleOrDefaultAsync(record => record.RunId == runId.Value, cancellationToken);
            await transaction.RollbackAsync(cancellationToken);
            return new WorkflowRunTransitionResult(false, currentRecord?.ToSnapshot());
        }

        if (transitionEvent is not null)
        {
            dbContext.Set<WorkflowEventRecordEntity>().Add(WorkflowEventRecordEntity.FromEvent(transitionEvent));
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return new WorkflowRunTransitionResult(true, updatedRun);
    }

    public Task<WorkflowExternalResponseAcceptanceResult> TryAcceptExternalResponseAsync(WorkflowExternalRequestId requestId,
        string responseJson, DateTimeOffset respondedAtUtc, CancellationToken cancellationToken = default) =>
        RetryAbortedTransactionAsync(() => TryAcceptExternalResponseAttemptAsync(requestId, responseJson, respondedAtUtc, cancellationToken), cancellationToken);

    private async Task<WorkflowExternalResponseAcceptanceResult> TryAcceptExternalResponseAttemptAsync(
        WorkflowExternalRequestId requestId,
        string responseJson,
        DateTimeOffset respondedAtUtc,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(responseJson);
        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        if (WorkflowPersistenceProvider.IsInMemory(dbContext))
        {
            return await TryAcceptExternalResponseInMemoryAsync(
                dbContext,
                requestId,
                responseJson,
                respondedAtUtc,
                cancellationToken);
        }

        WorkflowPersistenceProvider.EnsureRelational(dbContext);
        await using var transaction = await dbContext.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);
        var affected = await dbContext.Set<WorkflowExternalRequestRecordEntity>()
            .Where(record => record.Id == requestId.Value && record.RespondedAtUtc == null)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(record => record.ResponseJson, responseJson)
                .SetProperty(record => record.RespondedAtUtc, respondedAtUtc),
                cancellationToken);
        var record = await dbContext.Set<WorkflowExternalRequestRecordEntity>()
            .AsNoTracking()
            .SingleOrDefaultAsync(item => item.Id == requestId.Value, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        if (record is null)
        {
            return new WorkflowExternalResponseAcceptanceResult(
                WorkflowExternalResponseAcceptanceOutcome.NotFound,
                Request: null);
        }

        return new WorkflowExternalResponseAcceptanceResult(
            affected == 1
                ? WorkflowExternalResponseAcceptanceOutcome.Accepted
                : WorkflowExternalResponseAcceptanceOutcome.AlreadyResponded,
            await HydrateExternalRequestAsync(dbContext, record, cancellationToken));
    }

    private static async Task<T> RetryAbortedTransactionAsync<T>(Func<Task<T>> operation, CancellationToken cancellationToken) {
        for (var attempt = 1; ; attempt++) {
            cancellationToken.ThrowIfCancellationRequested();
            try {
                return await operation();
            } catch (Exception error) when (attempt < MaximumTransactionAttempts && IsPostgresTransactionAbort(error)) {
                var delayCeiling = InitialTransactionRetryDelayMilliseconds << (attempt - 1);
                var delay = Random.Shared.Next(delayCeiling / 2, delayCeiling + 1);
                await Task.Delay(TimeSpan.FromMilliseconds(delay), cancellationToken);
            }
        }
    }

    private static bool IsPostgresTransactionAbort(Exception error) {
        for (Exception? current = error; current is not null; current = current.InnerException) {
            if (current is PostgresException { SqlState: PostgresErrorCodes.SerializationFailure or PostgresErrorCodes.DeadlockDetected }) {
                return true;
            }
        }
        return false;
    }

    private static async Task CreateRunWithStartedEventInMemoryAsync(
        WorkflowDbContext dbContext,
        WorkflowRunSnapshot run,
        WorkflowEventRecord startedEvent,
        CancellationToken cancellationToken)
    {
        using var mutationLease = await WorkflowPersistenceProvider.EnterInMemoryMutationAsync(
            dbContext,
            cancellationToken);
        if (await dbContext.Set<WorkflowRunRecordEntity>()
            .AnyAsync(record => record.RunId == run.RunId.Value, cancellationToken))
        {
            throw new WorkflowRunAlreadyExistsException(run.RunId);
        }

        if (run.Origin is WorkflowLaunchOrigin.ProcessDispatchAssignment mapped) {
            await PersistentWorkflowProcessAssignmentRunQuery.RequireVacantAsync(dbContext, mapped, cancellationToken);
        }
        dbContext.Set<WorkflowRunRecordEntity>().Add(WorkflowRunRecordEntity.FromSnapshot(run));
        StageStartedEvent(dbContext, run, startedEvent);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    private static async Task<WorkflowRunTransitionResult> TryTransitionRunInMemoryAsync(
        WorkflowDbContext dbContext,
        WorkflowRunId runId,
        IReadOnlyCollection<WorkflowRunState> expectedStates,
        WorkflowRunSnapshot updatedRun,
        WorkflowEventRecord? transitionEvent,
        CancellationToken cancellationToken)
    {
        using var mutationLease = await WorkflowPersistenceProvider.EnterInMemoryMutationAsync(
            dbContext,
            cancellationToken);
        var record = await dbContext.Set<WorkflowRunRecordEntity>()
            .SingleOrDefaultAsync(item => item.RunId == runId.Value, cancellationToken);
        if (record is null || !expectedStates.Contains(record.State))
        {
            return new WorkflowRunTransitionResult(false, record?.ToSnapshot());
        }

        ApplySnapshot(record, updatedRun);
        if (transitionEvent is not null)
        {
            dbContext.Set<WorkflowEventRecordEntity>().Add(WorkflowEventRecordEntity.FromEvent(transitionEvent));
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return new WorkflowRunTransitionResult(true, updatedRun);
    }

    private static async Task<WorkflowExternalResponseAcceptanceResult> TryAcceptExternalResponseInMemoryAsync(
        WorkflowDbContext dbContext,
        WorkflowExternalRequestId requestId,
        string responseJson,
        DateTimeOffset respondedAtUtc,
        CancellationToken cancellationToken)
    {
        using var mutationLease = await WorkflowPersistenceProvider.EnterInMemoryMutationAsync(
            dbContext,
            cancellationToken);
        var record = await dbContext.Set<WorkflowExternalRequestRecordEntity>()
            .SingleOrDefaultAsync(item => item.Id == requestId.Value, cancellationToken);
        if (record is null)
        {
            return new WorkflowExternalResponseAcceptanceResult(
                WorkflowExternalResponseAcceptanceOutcome.NotFound,
                Request: null);
        }

        if (record.RespondedAtUtc.HasValue)
        {
            return new WorkflowExternalResponseAcceptanceResult(
                WorkflowExternalResponseAcceptanceOutcome.AlreadyResponded,
                await HydrateExternalRequestAsync(dbContext, record, cancellationToken));
        }

        record.ResponseJson = responseJson;
        record.RespondedAtUtc = respondedAtUtc;
        await dbContext.SaveChangesAsync(cancellationToken);
        return new WorkflowExternalResponseAcceptanceResult(
            WorkflowExternalResponseAcceptanceOutcome.Accepted,
            await HydrateExternalRequestAsync(dbContext, record, cancellationToken));
    }

    private static void ApplySnapshot(
        WorkflowRunRecordEntity record,
        WorkflowRunSnapshot snapshot)
    {
        RequireFrozenAuthority(record, snapshot);
        record.WorkflowId = snapshot.WorkflowId.Value;
        record.VersionId = snapshot.VersionId.Value;
        record.State = snapshot.State;
        record.Backend = snapshot.Backend;
        record.BackendRunId = snapshot.BackendRunId;
        record.Summary = snapshot.Summary;
        record.CreatedAtUtc = snapshot.CreatedAtUtc;
        record.UpdatedAtUtc = snapshot.UpdatedAtUtc;
        record.TerminalAtUtc = snapshot.TerminalAtUtc;
        record.OriginJson = WorkflowRunRecordEntity.SerializeOrigin(snapshot.Origin);
        record.SetOriginProjection(snapshot.Origin);
    }

    public async Task SaveRunAsync(WorkflowRunSnapshot run, CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(run);
        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var original = await dbContext.Set<WorkflowRunRecordEntity>().AsNoTracking()
            .SingleOrDefaultAsync(item => item.RunId == run.RunId.Value, cancellationToken);
        if (original is not null) {
            RequireFrozenAuthority(original, run);
        }
        if (original is null && run.Origin is WorkflowLaunchOrigin.ProcessDispatchAssignment) {
            throw new InvalidOperationException("Mapped Workflow admission must atomically persist its run and Started event.");
        }
        await using var source = original is null ? await AcquireStructureSourceAsync(dbContext, run, cancellationToken) : null;
        var guarded = source is not null || run.Origin?.StructureAuthority?.ProjectScope is not null ||
            original?.ToSnapshot().Origin?.StructureAuthority?.ProjectScope is not null ||
            run.Origin is WorkflowLaunchOrigin.ProcessAssignment or WorkflowLaunchOrigin.ProcessToolInvocation or WorkflowLaunchOrigin.ProcessDispatchAssignment ||
            original?.ToSnapshot().Origin is WorkflowLaunchOrigin.ProcessAssignment or WorkflowLaunchOrigin.ProcessToolInvocation or WorkflowLaunchOrigin.ProcessDispatchAssignment;
        var inMemory = WorkflowPersistenceProvider.IsInMemory(dbContext);
        using var memoryMutation = guarded && inMemory ? await WorkflowPersistenceProvider.EnterInMemoryMutationAsync(dbContext, cancellationToken) : null;
        await using var transaction = guarded && !inMemory
            ? await dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken) : null;
        using var coordination = source is not null ? coordinatedTransactions!.Enter(dbContext) : null;
        if (source is not null) {
            await source.RequireForMutationAsync(cancellationToken);
        }
        var query = guarded && dbContext.Database.IsNpgsql() ? dbContext.Set<WorkflowRunRecordEntity>().FromSql(
            $"SELECT * FROM \"AgentFramework_WorkflowRuns\" WHERE \"RunId\" = {run.RunId.Value} FOR UPDATE")
            : dbContext.Set<WorkflowRunRecordEntity>();
        var record = await query.SingleOrDefaultAsync(item => item.RunId == run.RunId.Value, cancellationToken);
        if (record is null) {
            if (original is not null && guarded) {
                throw new InvalidOperationException("The original Workflow receipt disappeared during its update; it cannot be recreated as a new admission.");
            }
            dbContext.Add(WorkflowRunRecordEntity.FromSnapshot(run));
        } else {
            ApplySnapshot(record, run);
        }
        await dbContext.SaveChangesAsync(cancellationToken);
        if (source is not null && !inMemory) {
            await source.RequireForMutationAsync(cancellationToken);
        }
        if (transaction is not null) {
            await transaction.CommitAsync(cancellationToken);
        }
        coordination?.Dispose();
    }

    internal static void RequireFrozenAuthority(WorkflowRunRecordEntity record, WorkflowRunSnapshot updated) {
        var original = record.ToSnapshot();
        if (original.Origin?.StructureAuthority?.ProjectScope is null && updated.Origin?.StructureAuthority?.ProjectScope is null &&
                original.Origin is not (WorkflowLaunchOrigin.ProcessAssignment or WorkflowLaunchOrigin.ProcessToolInvocation or WorkflowLaunchOrigin.ProcessDispatchAssignment) &&
                updated.Origin is not (WorkflowLaunchOrigin.ProcessAssignment or WorkflowLaunchOrigin.ProcessToolInvocation or WorkflowLaunchOrigin.ProcessDispatchAssignment)) {
            return;
        }
        if (original.WorkflowId != updated.WorkflowId || original.VersionId != updated.VersionId ||
                WorkflowRunRecordEntity.SerializeOrigin(original.Origin) != WorkflowRunRecordEntity.SerializeOrigin(updated.Origin)) {
            throw new InvalidOperationException("A Workflow run's admitted source, project lifetimes and definition identity are immutable; legacy authority requires explicit reconciliation.");
        }
    }

    public async Task<WorkflowRunSnapshot?> GetRunAsync(
        WorkflowRunId runId,
        CancellationToken cancellationToken = default)
    {
        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var record = await dbContext.Set<WorkflowRunRecordEntity>()
            .AsNoTracking()
            .SingleOrDefaultAsync(item => item.RunId == runId.Value, cancellationToken);

        return record?.ToSnapshot();
    }

    public async Task<IReadOnlyList<WorkflowRunSnapshot>> ListRunsAsync(
        WorkflowId? workflowId = null,
        CancellationToken cancellationToken = default)
    {
        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var query = dbContext.Set<WorkflowRunRecordEntity>()
            .AsNoTracking();
        if (workflowId.HasValue)
        {
            query = query.Where(item => item.WorkflowId == workflowId.Value.Value);
        }

        var records = await query
            .OrderByDescending(item => item.UpdatedAtUtc)
            .ToListAsync(cancellationToken);

        return records
            .Select(item => item.ToSnapshot())
            .ToArray();
    }

    public async Task<WorkflowListPage<WorkflowRunSnapshot>> ListRunPageAsync(
        WorkflowRunPageRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateRunPageRequest(request);

        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var pageIndex = NormalizePageIndex(request.PageIndex);
        var pageSize = NormalizePageSize(request.PageSize);
        var query = dbContext.Set<WorkflowRunRecordEntity>()
            .AsNoTracking();
        if (request.WorkflowId.HasValue)
        {
            query = query.Where(item => item.WorkflowId == request.WorkflowId.Value.Value);
        }

        if (request.VersionId.HasValue)
        {
            query = query.Where(item => item.VersionId == request.VersionId.Value.Value);
        }

        if (request.State.HasValue)
        {
            query = query.Where(item => item.State == request.State.Value);
        }

        if (request.States.Count > 0)
        {
            var states = request.States.Distinct().ToArray();
            query = query.Where(item => states.Contains(item.State));
        }

        if (request.Backend.HasValue)
        {
            query = query.Where(item => item.Backend == request.Backend.Value);
        }

        if (request.ProjectIds.Count > 0)
        {
            var projectIds = request.ProjectIds.Distinct().ToArray();
            query = query.Where(item =>
                item.OriginProjectId.HasValue &&
                projectIds.Contains(item.OriginProjectId.Value));
        }

        if (request.UpdatedFromUtc.HasValue)
        {
            query = query.Where(item => item.UpdatedAtUtc >= request.UpdatedFromUtc.Value);
        }

        if (request.UpdatedToUtc.HasValue)
        {
            query = query.Where(item => item.UpdatedAtUtc <= request.UpdatedToUtc.Value);
        }

        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var search = request.Search.Trim();
            query = query.Where(item => item.Summary.Contains(search) || item.BackendRunId.Contains(search));
        }

        var orderedQuery = query.OrderByDescending(item => item.UpdatedAtUtc).ThenByDescending(item => item.RunId);
        var records = await orderedQuery
            .Skip(pageIndex * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);
        var totalCount = request.IncludeTotalCount
            ? await query.CountAsync(cancellationToken)
            : records.Count;

        return new WorkflowListPage<WorkflowRunSnapshot>(
            records.Select(item => item.ToSnapshot()).ToArray(),
            pageIndex,
            pageSize,
            totalCount);
    }

    public async Task<WorkflowProjectStructureReport> QueryProjectStructureReportAsync(
        WorkflowProjectStructureReportQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var filteredRuns = ApplyProjectStructureReportFilter(
            dbContext.Set<WorkflowRunRecordEntity>().AsNoTracking(),
            query);
        var reportRuns = filteredRuns.Select(run => new
        {
            run.RunId,
            run.WorkflowId,
            run.State,
            run.Backend,
            run.Summary,
            run.CreatedAtUtc,
            ActivityAtUtc = run.ReportingActivityAtUtc
        });
        var offset = checked(query.PageIndex * query.PageSize);
        var pageRuns = reportRuns
            .OrderByDescending(run => run.ActivityAtUtc)
            .ThenByDescending(run => run.RunId)
            .Skip(offset)
            .Take(query.PageSize);
        var pageRunIds = pageRuns.Select(run => run.RunId);
        var pageUsageByRun = dbContext.Set<WorkflowUsageObservationRecordEntity>()
            .AsNoTracking()
            .Where(observation => pageRunIds.Contains(observation.RunId))
            .GroupBy(observation => observation.RunId)
            .Select(group => new
            {
                RunId = group.Key,
                ObservationCount = group.Count(),
                PricingUnknownObservationCount = group.Count(
                    observation => observation.PricingStatus == WorkflowPricingStatus.Unknown),
                KnownCostUsd = group.Sum(observation =>
                    observation.PricingStatus == WorkflowPricingStatus.Known
                        ? observation.CostUsd ?? 0m
                        : 0m)
            });
        var pageReportRows =
            from run in pageRuns
            join usage in pageUsageByRun on run.RunId equals usage.RunId into usageMatches
            from usage in usageMatches.DefaultIfEmpty()
            select new
            {
                run.RunId,
                run.WorkflowId,
                run.State,
                run.Backend,
                run.Summary,
                run.CreatedAtUtc,
                run.ActivityAtUtc,
                ObservationCount = usage == null ? null : (int?)usage.ObservationCount,
                PricingUnknownObservationCount = usage == null
                    ? null
                    : (int?)usage.PricingUnknownObservationCount,
                KnownCostUsd = usage == null ? null : (decimal?)usage.KnownCostUsd
            };

        var pageRows = await pageReportRows
            .OrderByDescending(row => row.ActivityAtUtc)
            .ThenByDescending(row => row.RunId)
            .ToArrayAsync(cancellationToken);

        var totalCount = 0;
        var knownCostUsd = 0m;
        var unknownCostRunCount = 0;
        var totalDurationMilliseconds = 0L;
        WorkflowProjectStructureDailyCost[] dailyCost = [];
        if (query.IncludeAggregate)
        {
            var aggregateRunIds = reportRuns.Select(run => run.RunId);
            var aggregateUsageByRun = dbContext.Set<WorkflowUsageObservationRecordEntity>()
                .AsNoTracking()
                .Where(observation => aggregateRunIds.Contains(observation.RunId))
                .GroupBy(observation => observation.RunId)
                .Select(group => new
                {
                    RunId = group.Key,
                    ObservationCount = group.Count(),
                    PricingUnknownObservationCount = group.Count(
                        observation => observation.PricingStatus == WorkflowPricingStatus.Unknown),
                    KnownCostUsd = group.Sum(observation =>
                        observation.PricingStatus == WorkflowPricingStatus.Known
                            ? observation.CostUsd ?? 0m
                            : 0m)
                });
            var aggregateRows =
                from run in reportRuns
                join usage in aggregateUsageByRun on run.RunId equals usage.RunId into usageMatches
                from usage in usageMatches.DefaultIfEmpty()
                select new
                {
                    run.CreatedAtUtc,
                    run.ActivityAtUtc,
                    ObservationCount = usage == null ? null : (int?)usage.ObservationCount,
                    PricingUnknownObservationCount = usage == null
                        ? null
                        : (int?)usage.PricingUnknownObservationCount,
                    KnownCostUsd = usage == null ? null : (decimal?)usage.KnownCostUsd
                };
            var totals = await aggregateRows
                .GroupBy(_ => 1)
                .Select(group => new
                {
                    TotalCount = group.Count(),
                    KnownCostUsd = group.Sum(row => row.KnownCostUsd ?? 0m),
                    UnknownCostRunCount = group.Count(row =>
                        !row.ObservationCount.HasValue ||
                        row.PricingUnknownObservationCount > 0),
                    DurationMilliseconds = group.Sum(row =>
                        row.ActivityAtUtc > row.CreatedAtUtc
                            ? (row.ActivityAtUtc - row.CreatedAtUtc).TotalMilliseconds
                            : 0d)
                })
                .SingleOrDefaultAsync(cancellationToken);
            totalCount = totals?.TotalCount ?? 0;
            knownCostUsd = NormalizeKnownCost(totals?.KnownCostUsd ?? 0m);
            unknownCostRunCount = totals?.UnknownCostRunCount ?? 0;
            totalDurationMilliseconds = NormalizeDurationMilliseconds(
                totals?.DurationMilliseconds ?? 0d);
            var dailyCostRows = await aggregateRows
                .Where(row =>
                    row.ActivityAtUtc >= query.ChartFromUtc &&
                    row.ActivityAtUtc <= query.ActivityToUtc)
                .GroupBy(row => row.ActivityAtUtc.Date)
                .Select(group => new
                {
                    Date = group.Key,
                    KnownCostUsd = group.Sum(row => row.KnownCostUsd ?? 0m)
                })
                .OrderBy(row => row.Date)
                .ToArrayAsync(cancellationToken);
            dailyCost = dailyCostRows
                .Select(row => new WorkflowProjectStructureDailyCost(
                    DateOnly.FromDateTime(row.Date),
                    NormalizeKnownCost(row.KnownCostUsd)))
                .ToArray();
        }

        return new WorkflowProjectStructureReport(
            pageRows
                .Select(row => new WorkflowProjectStructureReportRun(
                    new WorkflowRunId(row.RunId),
                    new WorkflowId(row.WorkflowId),
                    row.State,
                    row.Backend,
                    row.Summary,
                    row.ActivityAtUtc,
                    NormalizeDurationMilliseconds(
                        row.ActivityAtUtc > row.CreatedAtUtc
                            ? (row.ActivityAtUtc - row.CreatedAtUtc).TotalMilliseconds
                            : 0d),
                    NormalizeKnownCost(row.KnownCostUsd ?? 0m),
                    !row.ObservationCount.HasValue ||
                    row.PricingUnknownObservationCount > 0))
                .ToArray(),
            query.PageIndex,
            query.PageSize,
            totalCount,
            knownCostUsd,
            unknownCostRunCount,
            totalDurationMilliseconds,
            dailyCost);
    }

    public async Task<WorkflowOverviewStoreSnapshot> QueryOverviewAsync(
        WorkflowOverviewStoreQuery request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateOverviewTake(request.RecentTake, MaximumOverviewRecentTake, nameof(request.RecentTake));
        ValidateOverviewTake(
            request.TopWorkflowTake,
            MaximumOverviewTopWorkflowTake,
            nameof(request.TopWorkflowTake));

        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var runs = dbContext.Set<WorkflowRunRecordEntity>().AsNoTracking();
        var stateBackendRows = await runs
            .GroupBy(run => new { run.State, run.Backend })
            .Select(group => new
            {
                group.Key.State,
                group.Key.Backend,
                Count = group.Count()
            })
            .ToArrayAsync(cancellationToken);
        var topWorkflowRows = await runs
            .GroupBy(run => run.WorkflowId)
            .Select(group => new
            {
                WorkflowId = group.Key,
                RunCount = group.Count(),
                FailedRunCount = group.Count(run => run.State == WorkflowRunState.Failed),
                LastRunAtUtc = group.Max(run => run.UpdatedAtUtc)
            })
            .OrderByDescending(row => row.RunCount)
            .ThenByDescending(row => row.LastRunAtUtc)
            .ThenBy(row => row.WorkflowId)
            .Take(request.TopWorkflowTake)
            .ToArrayAsync(cancellationToken);
        var recentRecords = await runs
            .OrderByDescending(run => run.UpdatedAtUtc)
            .ThenByDescending(run => run.RunId)
            .Take(request.RecentTake)
            .ToArrayAsync(cancellationToken);

        return new WorkflowOverviewStoreSnapshot(
            stateBackendRows
                .GroupBy(row => row.State)
                .ToDictionary(group => group.Key, group => group.Sum(row => row.Count)),
            stateBackendRows
                .GroupBy(row => row.Backend)
                .ToDictionary(group => group.Key, group => group.Sum(row => row.Count)),
            topWorkflowRows
                .Select(row => new WorkflowOverviewStoreWorkflowRow(
                    new WorkflowId(row.WorkflowId),
                    row.RunCount,
                    row.FailedRunCount,
                    row.LastRunAtUtc))
                .ToArray(),
            recentRecords.Select(record => record.ToSnapshot()).ToArray());
    }

    public async Task<WorkflowDashboardActivityStoreResult> QueryActivityAsync(
        WorkflowDashboardActivityQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var runs = dbContext.Set<WorkflowRunRecordEntity>()
            .AsNoTracking();
        var activeRuns = runs.Where(run =>
            run.State == WorkflowRunActivityPolicy.RunningState ||
            run.State == WorkflowRunActivityPolicy.WaitingForInputState);
        var activeCandidates = OrderActivity(activeRuns)
            .Take(query.Take);
        var fallbackCandidates = OrderActivity(runs.Where(_ => !activeRuns.Any()))
            .Take(query.Take);
        var selectableRuns = activeCandidates.Concat(fallbackCandidates);
        var selectedRecords = await OrderActivity(selectableRuns)
            .Select(run => new
            {
                run.RunId,
                run.WorkflowId,
                run.State,
                run.Summary,
                run.UpdatedAtUtc
            })
            .Take(query.Take)
            .ToArrayAsync(cancellationToken);
        var selectedRuns = selectedRecords
            .Select(record => new WorkflowDashboardActivityRun(
                new WorkflowRunId(record.RunId),
                new WorkflowId(record.WorkflowId),
                record.State,
                record.Summary,
                record.UpdatedAtUtc))
            .ToArray();
        var mode = selectedRuns.Any(run => WorkflowRunActivityPolicy.IsActive(run.State))
            ? WorkflowDashboardActivityMode.Active
            : WorkflowDashboardActivityMode.RecentFallback;
        return new WorkflowDashboardActivityStoreResult(
            mode,
            selectedRuns);
    }

    private static IOrderedQueryable<WorkflowRunRecordEntity> OrderActivity(
        IQueryable<WorkflowRunRecordEntity> runs)
        => runs
            .OrderByDescending(run => run.UpdatedAtUtc)
            .ThenByDescending(run => run.RunId);

    public Task SaveEventAsync(WorkflowEventRecord workflowEvent, CancellationToken cancellationToken = default) =>
        SaveEventWithDisclosureAsync(workflowEvent, cancellationToken);

    private static void ValidateOverviewTake(int value, int maximum, string parameterName)
    {
        if (value is < 1 || value > maximum)
        {
            throw new ArgumentOutOfRangeException(
                parameterName,
                value,
                $"Workflow overview take must be between 1 and {maximum}.");
        }
    }

    public async Task<IReadOnlyList<WorkflowEventRecord>> ListEventsAsync(
        WorkflowRunId runId,
        CancellationToken cancellationToken = default)
    {
        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var query = dbContext.Set<WorkflowEventRecordEntity>()
            .AsNoTracking()
            .Where(item => item.RunId == runId.Value && item.Kind != WorkflowEventKind.ProviderReadEvidence);
        var records = await query
            .OrderBy(item => item.CreatedAtUtc)
            .ToListAsync(cancellationToken);

        return records
            .Select(item => item.ToEvent())
            .ToArray();
    }

    public async Task<WorkflowListPage<WorkflowEventRecord>> ListEventPageAsync(
        WorkflowEventPageRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var pageIndex = NormalizePageIndex(request.PageIndex);
        var pageSize = NormalizePageSize(request.PageSize);
        var query = dbContext.Set<WorkflowEventRecordEntity>()
            .AsNoTracking()
            .Where(item => item.RunId == request.RunId.Value && item.Kind != WorkflowEventKind.ProviderReadEvidence);
        var totalCount = await query.CountAsync(cancellationToken);
        var orderedQuery = query.OrderBy(item => item.CreatedAtUtc).ThenBy(item => item.Id);
        var records = await orderedQuery
            .Skip(pageIndex * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return new WorkflowListPage<WorkflowEventRecord>(
            records.Select(item => item.ToEvent()).ToArray(),
            pageIndex,
            pageSize,
            totalCount);
    }

    public async Task<WorkflowCheckpointRecord> SaveCheckpointAsync(
        WorkflowCheckpointRecord checkpoint,
        CancellationToken cancellationToken = default)
    {
        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var record = await dbContext.Set<WorkflowCheckpointRecordEntity>()
            .SingleOrDefaultAsync(item => item.Id == checkpoint.Id.Value, cancellationToken);
        if (record is null)
        {
            dbContext.Set<WorkflowCheckpointRecordEntity>().Add(WorkflowCheckpointRecordEntity.FromCheckpoint(checkpoint));
        }
        else
        {
            record.RunId = checkpoint.RunId.Value;
            record.WorkflowId = checkpoint.WorkflowId.Value;
            record.VersionId = checkpoint.VersionId.Value;
            record.Backend = checkpoint.Backend;
            record.Kind = checkpoint.Kind;
            record.TrustBoundary = checkpoint.TrustBoundary;
            record.ResumeAvailability = checkpoint.ResumeAvailability;
            record.NodeId = checkpoint.NodeId?.Value;
            record.ExternalRequestId = checkpoint.ExternalRequestId?.Value;
            record.BackendCheckpointId = checkpoint.BackendCheckpointId;
            record.PayloadReference = checkpoint.PayloadReference;
            record.PayloadHash = checkpoint.PayloadHash;
            record.Summary = checkpoint.Summary;
            record.ResumeUnavailableReason = checkpoint.ResumeUnavailableReason;
            record.CreatedAtUtc = checkpoint.CreatedAtUtc;
            record.ResumedAtUtc = checkpoint.ResumedAtUtc;
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return checkpoint;
    }

    public async Task<WorkflowCheckpointRecord?> GetCheckpointAsync(
        WorkflowCheckpointId checkpointId,
        CancellationToken cancellationToken = default)
    {
        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var record = await dbContext.Set<WorkflowCheckpointRecordEntity>()
            .AsNoTracking()
            .SingleOrDefaultAsync(item => item.Id == checkpointId.Value, cancellationToken);

        return record?.ToCheckpoint();
    }

    public async Task<IReadOnlyList<WorkflowCheckpointRecord>> ListCheckpointsAsync(
        WorkflowRunId runId,
        CancellationToken cancellationToken = default)
    {
        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var query = dbContext.Set<WorkflowCheckpointRecordEntity>()
            .AsNoTracking()
            .Where(item => item.RunId == runId.Value);
        var records = await query
            .OrderBy(item => item.CreatedAtUtc)
            .ThenBy(item => item.Id)
            .ToListAsync(cancellationToken);

        return records
            .Select(item => item.ToCheckpoint())
            .ToArray();
    }

    public async Task<WorkflowCheckpointRecord> MarkCheckpointResumedAsync(
        WorkflowCheckpointId checkpointId,
        DateTimeOffset resumedAtUtc,
        CancellationToken cancellationToken = default)
    {
        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var record = await dbContext.Set<WorkflowCheckpointRecordEntity>()
            .SingleOrDefaultAsync(item => item.Id == checkpointId.Value, cancellationToken)
            ?? throw new KeyNotFoundException($"Workflow checkpoint '{checkpointId}' was not found.");

        record.ResumedAtUtc = resumedAtUtc;
        await dbContext.SaveChangesAsync(cancellationToken);
        return record.ToCheckpoint();
    }

    public async Task SaveExternalRequestAsync(
        WorkflowExternalRequestRecord request,
        CancellationToken cancellationToken = default)
    {
        await SaveExternalRequestCoreAsync(request, cancellationToken);
    }

    public async Task<WorkflowExternalRequestRecord?> GetExternalRequestAsync(
        WorkflowExternalRequestId requestId,
        CancellationToken cancellationToken = default)
    {
        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var record = await dbContext.Set<WorkflowExternalRequestRecordEntity>()
            .AsNoTracking()
            .SingleOrDefaultAsync(item => item.Id == requestId.Value, cancellationToken);
        if (record is null)
        {
            return null;
        }

        return await HydrateExternalRequestAsync(dbContext, record, cancellationToken);
    }

    public async Task<IReadOnlyList<WorkflowExternalRequestRecord>> ListPendingExternalRequestsAsync(
        WorkflowRunId runId,
        CancellationToken cancellationToken = default)
    {
        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var query = dbContext.Set<WorkflowExternalRequestRecordEntity>()
            .AsNoTracking()
            .Where(item => item.RunId == runId.Value && item.RespondedAtUtc == null);
        var records = await query
            .OrderBy(item => item.CreatedAtUtc)
            .ToListAsync(cancellationToken);
        var requestIds = records.Select(item => item.Id).ToArray();
        var boundaries = await dbContext.Set<WorkflowExternalRequestBoundaryEntity>()
            .AsNoTracking()
            .Where(item => requestIds.Contains(item.RequestId))
            .ToDictionaryAsync(item => item.RequestId, cancellationToken);

        return records
            .Select(item => PersistentWorkflowExternalRequestBoundaryStore.HydrateRequest(
                item,
                boundaries.GetValueOrDefault(item.Id)))
            .ToArray();
    }

    Task<IReadOnlyList<WorkflowExternalRequestRecord>> IWorkflowExternalRequestStore.ListPendingRequestsAsync(
        WorkflowRunId runId,
        CancellationToken cancellationToken)
    {
        return ListPendingExternalRequestsAsync(runId, cancellationToken);
    }

    public Task<WorkflowExternalRequestRecord> SaveRequestAsync(
        WorkflowExternalRequestRecord request,
        CancellationToken cancellationToken = default)
    {
        return SaveExternalRequestCoreAsync(request, cancellationToken);
    }

    public async Task<WorkflowExternalRequestRecord> MarkRespondedAsync(
        WorkflowExternalRequestId requestId,
        string responseJson,
        DateTimeOffset respondedAtUtc,
        CancellationToken cancellationToken = default)
    {
        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var record = await dbContext.Set<WorkflowExternalRequestRecordEntity>()
            .SingleOrDefaultAsync(item => item.Id == requestId.Value, cancellationToken)
            ?? throw new KeyNotFoundException($"Workflow external request '{requestId}' was not found.");

        record.ResponseJson = responseJson;
        record.RespondedAtUtc = respondedAtUtc;
        await dbContext.SaveChangesAsync(cancellationToken);
        return await HydrateExternalRequestAsync(dbContext, record, cancellationToken);
    }

    public async Task SaveArtifactAsync(
        WorkflowArtifactRecord artifact,
        CancellationToken cancellationToken = default)
    {
        await SaveArtifactCoreAsync(artifact, cancellationToken);
    }

    async Task<WorkflowArtifactRecord> IWorkflowArtifactStore.SaveArtifactAsync(
        WorkflowArtifactRecord artifact,
        CancellationToken cancellationToken)
    {
        return await SaveArtifactCoreAsync(artifact, cancellationToken);
    }

    public async Task<IReadOnlyList<WorkflowArtifactRecord>> ListArtifactsAsync(
        WorkflowRunId runId,
        CancellationToken cancellationToken = default)
    {
        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var query = dbContext.Set<WorkflowArtifactRecordEntity>()
            .AsNoTracking()
            .Where(item => item.RunId == runId.Value);
        var records = await query
            .OrderBy(item => item.CreatedAtUtc)
            .ToListAsync(cancellationToken);

        return records
            .Select(item => item.ToArtifact())
            .ToArray();
    }

    private async Task<WorkflowExternalRequestRecord> SaveExternalRequestCoreAsync(
        WorkflowExternalRequestRecord request,
        CancellationToken cancellationToken)
    {
        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var record = await dbContext.Set<WorkflowExternalRequestRecordEntity>()
            .SingleOrDefaultAsync(item => item.Id == request.Id.Value, cancellationToken);
        if (record is null)
        {
            dbContext.Set<WorkflowExternalRequestRecordEntity>().Add(WorkflowExternalRequestRecordEntity.FromRequest(request));
        }
        else
        {
            record.RunId = request.RunId.Value;
            record.Kind = request.Kind;
            record.NodeId = request.NodeId.Value;
            record.EventName = request.EventName;
            record.RequestJson = request.RequestJson;
            record.ResponseJson = request.ResponseJson;
            record.CreatedAtUtc = request.CreatedAtUtc;
            record.RespondedAtUtc = request.RespondedAtUtc;
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return request;
    }

    private static async Task<WorkflowExternalRequestRecord> HydrateExternalRequestAsync(
        WorkflowDbContext dbContext,
        WorkflowExternalRequestRecordEntity request,
        CancellationToken cancellationToken)
    {
        var boundary = await dbContext.Set<WorkflowExternalRequestBoundaryEntity>()
            .AsNoTracking()
            .SingleOrDefaultAsync(item => item.RequestId == request.Id, cancellationToken);
        return PersistentWorkflowExternalRequestBoundaryStore.HydrateRequest(request, boundary);
    }

    private async Task<WorkflowArtifactRecord> SaveArtifactCoreAsync(
        WorkflowArtifactRecord artifact,
        CancellationToken cancellationToken)
    {
        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var record = await dbContext.Set<WorkflowArtifactRecordEntity>()
            .SingleOrDefaultAsync(item => item.Id == artifact.Id.Value, cancellationToken);
        if (record is null)
        {
            dbContext.Set<WorkflowArtifactRecordEntity>().Add(WorkflowArtifactRecordEntity.FromArtifact(artifact));
        }
        else
        {
            record.RunId = artifact.RunId.Value;
            record.Kind = artifact.Kind;
            record.NodeId = artifact.NodeId?.Value;
            record.Name = artifact.Name;
            record.ContentType = artifact.ContentType;
            record.StoragePath = artifact.StoragePath;
            record.Summary = artifact.Summary;
            record.CreatedAtUtc = artifact.CreatedAtUtc;
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return artifact;
    }

    private static int NormalizePageIndex(int pageIndex)
        => Math.Max(0, pageIndex);

    private static IQueryable<WorkflowRunRecordEntity> ApplyProjectStructureReportFilter(
        IQueryable<WorkflowRunRecordEntity> source,
        WorkflowProjectStructureReportQuery query)
    {
        var projectIds = query.ProjectIds.ToArray();
        source = source.Where(run =>
            run.OriginKind == WorkflowLaunchOriginKind.ProjectStructureNode &&
            run.OriginProjectId.HasValue &&
            projectIds.Contains(run.OriginProjectId.Value) &&
            run.ReportingActivityAtUtc <= query.ActivityToUtc);
        if (query.ActivityFromUtc.HasValue)
        {
            source = source.Where(run => run.ReportingActivityAtUtc >= query.ActivityFromUtc.Value);
        }

        if (query.States.Count > 0)
        {
            var states = query.States.ToArray();
            source = source.Where(run => states.Contains(run.State));
        }

        return source;
    }

    private static decimal NormalizeKnownCost(decimal value)
        => decimal.Round(value, 6, MidpointRounding.AwayFromZero);

    private static long NormalizeDurationMilliseconds(double value)
    {
        if (value <= 0d || double.IsNaN(value))
        {
            return 0L;
        }

        return value >= long.MaxValue
            ? long.MaxValue
            : (long)value;
    }

    private static void ValidateRunPageRequest(WorkflowRunPageRequest request)
    {
        if (request.State.HasValue && !Enum.IsDefined(request.State.Value))
        {
            throw new ArgumentOutOfRangeException(
                nameof(request),
                request.State,
                "The workflow run state filter is not supported.");
        }

        if (request.States.Any(static state => !Enum.IsDefined(state)))
        {
            throw new ArgumentOutOfRangeException(
                nameof(request),
                request.States,
                "The plural workflow run state filter contains an unsupported value.");
        }

        if (request.ProjectIds.Any(static projectId => projectId == Guid.Empty))
        {
            throw new ArgumentException(
                "Workflow run project filters cannot contain an empty identifier.",
                nameof(request));
        }

        if (request.State.HasValue && request.States.Count > 0)
        {
            throw new ArgumentException(
                "Use either the single workflow state filter or the plural state filter, not both.",
                nameof(request));
        }

        if (request.UpdatedFromUtc.HasValue &&
            request.UpdatedToUtc.HasValue &&
            request.UpdatedFromUtc.Value > request.UpdatedToUtc.Value)
        {
            throw new ArgumentException(
                "Workflow run updated-from timestamp cannot be later than updated-to.",
                nameof(request));
        }
    }

    private static bool IsWorkflowRunPrimaryKeyViolation(DbUpdateException exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is PostgresException
                {
                    SqlState: PostgresErrorCodes.UniqueViolation,
                    ConstraintName: "PK_AgentFramework_WorkflowRuns"
                })
            {
                return true;
            }
        }

        return false;
    }

    private static int NormalizePageSize(int pageSize)
        => Math.Clamp(pageSize, 1, 100);
}

internal static class WorkflowDefinitionPersistenceConstraints
{
    public const int NameLength = 240;
    public const int DescriptionLength = 2000;
    public const int ComponentModelLength = 240;
    public const string HeadPrimaryKey = "PK_AgentFramework_WorkflowDefinitionHeads";
    public const string RevisionUniqueIndex = "IX_WorkflowDefinitions_WorkflowId_Revision";
    public const string ExternalIdentityUniqueIndex = "IX_WorkflowDefinitionHeads_ExternalIdentity";
}

public sealed class WorkflowDefinitionHeadRecord
{
    public Guid WorkflowId { get; set; }

    public Guid VersionId { get; set; }

    public string ExternalNamespace { get; set; } = string.Empty;

    public string ExternalKey { get; set; } = string.Empty;
}

public sealed class WorkflowDefinitionRecord
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public Guid WorkflowId { get; set; }

    public Guid VersionId { get; set; }

    public long Revision { get; set; }

    public string Name { get; set; } = string.Empty;

    public string Description { get; set; } = string.Empty;

    public WorkflowLifecycleStatus Status { get; set; }

    public WorkflowRuntimeBackendKind PreferredBackend { get; set; }

    public string TemplateKey { get; set; } = string.Empty;

    public string TemplatePackKey { get; set; } = string.Empty;

    public string TemplatePackVersion { get; set; } = string.Empty;

    public string SourceHash { get; set; } = string.Empty;

    public string ExternalNamespace { get; set; } = string.Empty;

    public string ExternalKey { get; set; } = string.Empty;

    public string DefinitionJson { get; set; } = "{}";

    public int InstructionSnapshotSchemaVersion { get; set; }

    public DateTimeOffset CreatedAtUtc { get; set; }

    public DateTimeOffset UpdatedAtUtc { get; set; }

    public static WorkflowDefinitionRecord FromDefinition(
        WorkflowDefinition definition,
        long revision) => new()
    {
        WorkflowId = definition.Id.Value,
        VersionId = definition.VersionId.Value,
        Revision = revision,
        Name = definition.Name,
        Description = definition.Description,
        Status = definition.Status,
        PreferredBackend = definition.RuntimePolicy.PreferredBackend,
        TemplateKey = definition.TemplateKey,
        TemplatePackKey = definition.TemplatePackKey,
        TemplatePackVersion = definition.TemplatePackVersion,
        SourceHash = definition.SourceHash,
        ExternalNamespace = definition.ExternalNamespace,
        ExternalKey = definition.ExternalKey,
        DefinitionJson = JsonSerializer.Serialize(definition, JsonOptions),
        InstructionSnapshotSchemaVersion = WorkflowPersistenceSchemaVersions.InstructionSnapshot,
        CreatedAtUtc = definition.CreatedAtUtc,
        UpdatedAtUtc = definition.UpdatedAtUtc
    };
}

public sealed class WorkflowComponentRecord
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public Guid Id { get; set; }
    public Guid Revision { get; set; }

    public string Name { get; set; } = string.Empty;

    public Guid? ProviderProfileId { get; set; }

    public string Model { get; set; } = string.Empty;

    public WorkflowModality Modality { get; set; }

    public Guid? PromptArtifactId { get; set; }

    public Guid? PromptVersionId { get; set; }

    public int PromptGalleryBindingSchemaVersion { get; set; }

    public string ComponentJson { get; set; } = "{}";

    public DateTimeOffset CreatedAtUtc { get; set; }

    public DateTimeOffset UpdatedAtUtc { get; set; }

    public static WorkflowComponentRecord FromComponent(LlmCallComponent component)
    {
        var record = new WorkflowComponentRecord();
        record.Apply(component);
        return record;
    }

    public void Apply(LlmCallComponent component)
    {
        ArgumentNullException.ThrowIfNull(component);
        if (component.PromptArtifactId is not { } promptArtifactId ||
            component.PromptVersionId is not { } promptVersionId)
        {
            throw new InvalidOperationException(
                $"Workflow component '{component.Id}' must bind an immutable Prompt Gallery version before persistence.");
        }

        Id = component.Id.Value;
        Revision = component.Revision;
        Name = component.Name;
        ProviderProfileId = component.ProviderProfileId;
        Model = component.Model;
        Modality = component.Modality;
        PromptArtifactId = promptArtifactId;
        PromptVersionId = promptVersionId;
        PromptGalleryBindingSchemaVersion = WorkflowPersistenceSchemaVersions.PromptGalleryBinding;
        ComponentJson = JsonSerializer.Serialize(WorkflowComponentBinding.FromComponent(component), JsonOptions);
        CreatedAtUtc = component.CreatedAtUtc;
        UpdatedAtUtc = component.UpdatedAtUtc;
    }

    public LlmCallComponent Hydrate(PromptVersionSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (PromptArtifactId != snapshot.PromptArtifactId || PromptVersionId != snapshot.PromptVersionId)
        {
            throw new InvalidOperationException(
                $"Workflow component '{Id}' has an inconsistent Prompt Gallery artifact/version binding.");
        }

        var binding = JsonSerializer.Deserialize<WorkflowComponentBinding>(ComponentJson, JsonOptions)
            ?? throw new InvalidOperationException($"Workflow component '{Id}' binding JSON deserialized to null.");
        return binding.ToComponent(snapshot) with { Revision = Revision };
    }

    private sealed record WorkflowComponentBinding(
        WorkflowComponentId Id,
        string Name,
        Guid? ProviderProfileId,
        string Model,
        WorkflowModality Modality,
        WorkflowModelSettings ModelSettings,
        WorkflowValueShape InputShape,
        WorkflowValueShape ResultShape,
        AgentPermissionsPolicy Permissions,
        DateTimeOffset CreatedAtUtc,
        DateTimeOffset UpdatedAtUtc)
    {
        public DateTimeOffset? PromptUpdatedAtUtc { get; init; }
        public Guid LifetimeId { get; init; }
        public static WorkflowComponentBinding FromComponent(LlmCallComponent component)
            => new(
                component.Id,
                component.Name,
                component.ProviderProfileId,
                component.Model,
                component.Modality,
                component.ModelSettings,
                component.InputShape,
                component.ResultShape,
                component.Permissions,
                component.CreatedAtUtc,
                component.UpdatedAtUtc) {
                PromptUpdatedAtUtc = component.PromptUpdatedAtUtc,
                LifetimeId = component.LifetimeId
            };

        public LlmCallComponent ToComponent(PromptVersionSnapshot snapshot)
            => new(
                Id,
                Name,
                ProviderProfileId,
                Model,
                Modality,
                ModelSettings,
                snapshot.Content,
                InputShape,
                ResultShape,
                Permissions,
                CreatedAtUtc,
                UpdatedAtUtc)
            {
                PromptArtifactId = snapshot.PromptArtifactId,
                PromptVersionId = snapshot.PromptVersionId,
                PromptUpdatedAtUtc = PromptUpdatedAtUtc,
                LifetimeId = LifetimeId
            };
    }
}

internal static class WorkflowPersistenceSchemaVersions
{
    public const int PromptGalleryBinding = 1;

    public const int InstructionSnapshot = 3;
}

public sealed class WorkflowSettingsRecord
{
    public string Id { get; set; } = string.Empty;

    public string SettingsJson { get; set; } = "{}";

    public DateTimeOffset UpdatedAtUtc { get; set; }
}

public sealed class WorkflowRunRecordEntity
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private DateTimeOffset updatedAtUtc;
    private DateTimeOffset? terminalAtUtc;

    public Guid RunId { get; set; }

    public Guid WorkflowId { get; set; }

    public Guid VersionId { get; set; }

    public WorkflowRunState State { get; set; }

    public WorkflowRuntimeBackendKind Backend { get; set; }

    public string BackendRunId { get; set; } = string.Empty;

    public string Summary { get; set; } = string.Empty;

    public DateTimeOffset CreatedAtUtc { get; set; }

    public DateTimeOffset UpdatedAtUtc
    {
        get => updatedAtUtc;
        set
        {
            updatedAtUtc = value;
            ReportingActivityAtUtc = terminalAtUtc ?? value;
        }
    }

    public DateTimeOffset? TerminalAtUtc
    {
        get => terminalAtUtc;
        set
        {
            terminalAtUtc = value;
            ReportingActivityAtUtc = value ?? updatedAtUtc;
        }
    }

    public DateTimeOffset ReportingActivityAtUtc { get; private set; }

    public string OriginJson { get; set; } = string.Empty;

    public WorkflowLaunchOriginKind? OriginKind { get; set; }

    public Guid? OriginProjectId { get; set; }

    public Guid? OriginProcessRunId { get; set; }

    public Guid? OriginProcessAssignmentId { get; set; }

    public static WorkflowRunRecordEntity FromSnapshot(WorkflowRunSnapshot run)
    {
        var record = new WorkflowRunRecordEntity
        {
            RunId = run.RunId.Value,
            WorkflowId = run.WorkflowId.Value,
            VersionId = run.VersionId.Value,
            State = run.State,
            Backend = run.Backend,
            BackendRunId = run.BackendRunId,
            Summary = run.Summary,
            CreatedAtUtc = run.CreatedAtUtc,
            UpdatedAtUtc = run.UpdatedAtUtc,
            TerminalAtUtc = run.TerminalAtUtc,
            ReportingActivityAtUtc = ResolveReportingActivityAtUtc(run),
            OriginJson = SerializeOrigin(run.Origin)
        };
        record.SetOriginProjection(run.Origin);
        return record;
    }

    public WorkflowRunSnapshot ToSnapshot() => new(
        new WorkflowRunId(RunId),
        new WorkflowId(WorkflowId),
        new WorkflowVersionId(VersionId),
        State,
        Backend,
        BackendRunId,
        Summary,
        CreatedAtUtc,
        UpdatedAtUtc)
    {
        TerminalAtUtc = this.TerminalAtUtc,
        Origin = ReadOrigin(OriginJson)
    };

    internal static WorkflowLaunchOrigin? ReadOrigin(string json) => string.IsNullOrWhiteSpace(json)
        ? null : JsonSerializer.Deserialize<WorkflowLaunchOrigin>(json, JsonOptions);

    public static string SerializeOrigin(WorkflowLaunchOrigin? origin)
        => origin is null ? string.Empty : JsonSerializer.Serialize(origin, JsonOptions);

    public static DateTimeOffset ResolveReportingActivityAtUtc(WorkflowRunSnapshot run)
        => run.TerminalAtUtc ?? run.UpdatedAtUtc;

    public void SetOriginProjection(WorkflowLaunchOrigin? origin)
    {
        OriginKind = origin?.Kind;
        OriginProjectId = ResolveOriginProjectId(origin);
        OriginProcessRunId = ResolveOriginProcessRunId(origin);
        OriginProcessAssignmentId = ResolveOriginProcessAssignmentId(origin);
    }

    public static Guid? ResolveOriginProjectId(WorkflowLaunchOrigin? origin)
        => origin is WorkflowLaunchOrigin.ProjectStructureNode projectOrigin
            ? projectOrigin.ProjectId
            : null;

    public static Guid? ResolveOriginProcessAssignmentId(WorkflowLaunchOrigin? origin)
        => origin switch {
            WorkflowLaunchOrigin.ProcessAssignment process => process.AssignmentId,
            WorkflowLaunchOrigin.ProcessDispatchAssignment mapped => mapped.Dispatch.Assignment.Value,
            _ => null
        };

    public static Guid? ResolveOriginProcessRunId(WorkflowLaunchOrigin? origin)
        => origin switch {
            WorkflowLaunchOrigin.ProcessAssignment process => process.ProcessRunId,
            WorkflowLaunchOrigin.ProcessToolInvocation tool => tool.Invocation.ProcessRun.Value,
            WorkflowLaunchOrigin.ProcessDispatchAssignment mapped => mapped.Dispatch.ProcessRun.Value,
            _ => null
        };
}

public sealed class WorkflowEventRecordEntity
{
    public Guid Id { get; set; }

    public Guid RunId { get; set; }

    public WorkflowEventKind Kind { get; set; }

    public string? NodeId { get; set; }

    public string Message { get; set; } = string.Empty;

    public string PayloadJson { get; set; } = string.Empty;

    public DateTimeOffset CreatedAtUtc { get; set; }

    public static WorkflowEventRecordEntity FromEvent(WorkflowEventRecord workflowEvent) {
        WorkflowProviderDisclosureJournal.RequireOrdinaryEvent(workflowEvent);
        return new() {
            Id = workflowEvent.Id,
            RunId = workflowEvent.RunId.Value,
            Kind = workflowEvent.Kind,
            NodeId = workflowEvent.NodeId?.Value,
            Message = workflowEvent.Message,
            PayloadJson = workflowEvent.PayloadJson,
            CreatedAtUtc = workflowEvent.CreatedAtUtc
        };
    }

    public WorkflowEventRecord ToEvent() => new(
        Id,
        new WorkflowRunId(RunId),
        Kind,
        string.IsNullOrWhiteSpace(NodeId) ? null : new WorkflowNodeId(NodeId),
        Message,
        PayloadJson,
        CreatedAtUtc);
}

public sealed class WorkflowExternalRequestRecordEntity
{
    public Guid Id { get; set; }

    public Guid RunId { get; set; }

    public WorkflowExternalRequestKind Kind { get; set; }

    public string NodeId { get; set; } = string.Empty;

    public string EventName { get; set; } = string.Empty;

    public string RequestJson { get; set; } = string.Empty;

    public string ResponseJson { get; set; } = string.Empty;

    public DateTimeOffset CreatedAtUtc { get; set; }

    public DateTimeOffset? RespondedAtUtc { get; set; }

    public static WorkflowExternalRequestRecordEntity FromRequest(WorkflowExternalRequestRecord request) => new()
    {
        Id = request.Id.Value,
        RunId = request.RunId.Value,
        Kind = request.Kind,
        NodeId = request.NodeId.Value,
        EventName = request.EventName,
        RequestJson = request.RequestJson,
        ResponseJson = request.ResponseJson,
        CreatedAtUtc = request.CreatedAtUtc,
        RespondedAtUtc = request.RespondedAtUtc
    };

    public WorkflowExternalRequestRecord ToRequest() => new(
        new WorkflowExternalRequestId(Id),
        new WorkflowRunId(RunId),
        Kind,
        new WorkflowNodeId(NodeId),
        EventName,
        RequestJson,
        ResponseJson,
        CreatedAtUtc,
        RespondedAtUtc);
}

public sealed class WorkflowCheckpointRecordEntity
{
    public Guid Id { get; set; }

    public Guid RunId { get; set; }

    public Guid WorkflowId { get; set; }

    public Guid VersionId { get; set; }

    public WorkflowRuntimeBackendKind Backend { get; set; }

    public WorkflowCheckpointKind Kind { get; set; }

    public WorkflowCheckpointTrustBoundary TrustBoundary { get; set; }

    public WorkflowResumeAvailability ResumeAvailability { get; set; }

    public string? NodeId { get; set; }

    public Guid? ExternalRequestId { get; set; }

    public string BackendCheckpointId { get; set; } = string.Empty;

    public string PayloadReference { get; set; } = string.Empty;

    public string PayloadHash { get; set; } = string.Empty;

    public string Summary { get; set; } = string.Empty;

    public string ResumeUnavailableReason { get; set; } = string.Empty;

    public DateTimeOffset CreatedAtUtc { get; set; }

    public DateTimeOffset? ResumedAtUtc { get; set; }

    public static WorkflowCheckpointRecordEntity FromCheckpoint(WorkflowCheckpointRecord checkpoint) => new()
    {
        Id = checkpoint.Id.Value,
        RunId = checkpoint.RunId.Value,
        WorkflowId = checkpoint.WorkflowId.Value,
        VersionId = checkpoint.VersionId.Value,
        Backend = checkpoint.Backend,
        Kind = checkpoint.Kind,
        TrustBoundary = checkpoint.TrustBoundary,
        ResumeAvailability = checkpoint.ResumeAvailability,
        NodeId = checkpoint.NodeId?.Value,
        ExternalRequestId = checkpoint.ExternalRequestId?.Value,
        BackendCheckpointId = checkpoint.BackendCheckpointId,
        PayloadReference = checkpoint.PayloadReference,
        PayloadHash = checkpoint.PayloadHash,
        Summary = checkpoint.Summary,
        ResumeUnavailableReason = checkpoint.ResumeUnavailableReason,
        CreatedAtUtc = checkpoint.CreatedAtUtc,
        ResumedAtUtc = checkpoint.ResumedAtUtc
    };

    public WorkflowCheckpointRecord ToCheckpoint() => new(
        new WorkflowCheckpointId(Id),
        new WorkflowRunId(RunId),
        new WorkflowId(WorkflowId),
        new WorkflowVersionId(VersionId),
        Backend,
        Kind,
        TrustBoundary,
        ResumeAvailability,
        string.IsNullOrWhiteSpace(NodeId) ? null : new WorkflowNodeId(NodeId),
        ExternalRequestId.HasValue ? new WorkflowExternalRequestId(ExternalRequestId.Value) : null,
        BackendCheckpointId,
        PayloadReference,
        PayloadHash,
        Summary,
        ResumeUnavailableReason,
        CreatedAtUtc,
        ResumedAtUtc);
}

public sealed class WorkflowArtifactRecordEntity
{
    public Guid Id { get; set; }

    public Guid RunId { get; set; }

    public WorkflowArtifactKind Kind { get; set; }

    public string? NodeId { get; set; }

    public string Name { get; set; } = string.Empty;

    public string ContentType { get; set; } = string.Empty;

    public string StoragePath { get; set; } = string.Empty;

    public string Summary { get; set; } = string.Empty;

    public DateTimeOffset CreatedAtUtc { get; set; }

    public static WorkflowArtifactRecordEntity FromArtifact(WorkflowArtifactRecord artifact) => new()
    {
        Id = artifact.Id.Value,
        RunId = artifact.RunId.Value,
        Kind = artifact.Kind,
        NodeId = artifact.NodeId?.Value,
        Name = artifact.Name,
        ContentType = artifact.ContentType,
        StoragePath = artifact.StoragePath,
        Summary = artifact.Summary,
        CreatedAtUtc = artifact.CreatedAtUtc
    };

    public WorkflowArtifactRecord ToArtifact() => new(
        new WorkflowArtifactId(Id),
        new WorkflowRunId(RunId),
        Kind,
        string.IsNullOrWhiteSpace(NodeId) ? null : new WorkflowNodeId(NodeId),
        Name,
        ContentType,
        StoragePath,
        Summary,
        CreatedAtUtc);
}

internal sealed class WorkflowDefinitionRecordConfiguration : IEntityTypeConfiguration<WorkflowDefinitionRecord>
{
    public void Configure(EntityTypeBuilder<WorkflowDefinitionRecord> builder)
    {
        builder.ToTable("AgentFramework_WorkflowDefinitions");
        builder.HasKey(item => item.VersionId);
        builder.Property(item => item.Name).HasMaxLength(WorkflowDefinitionPersistenceConstraints.NameLength).IsRequired();
        builder.Property(item => item.Description).HasMaxLength(WorkflowDefinitionPersistenceConstraints.DescriptionLength);
        builder.Property(item => item.Status).HasConversion<int>();
        builder.Property(item => item.PreferredBackend).HasConversion<int>();
        builder.Property(item => item.DefinitionJson).HasColumnType("TEXT");
        builder.Property(item => item.InstructionSnapshotSchemaVersion).IsConcurrencyToken();
        builder.HasIndex(item => item.WorkflowId);
        builder.HasIndex(item => new { item.WorkflowId, item.Revision })
            .IsUnique()
            .HasDatabaseName(WorkflowDefinitionPersistenceConstraints.RevisionUniqueIndex);
        builder.HasIndex(item => new { item.WorkflowId, item.UpdatedAtUtc });
        builder.HasIndex(item => new { item.InstructionSnapshotSchemaVersion, item.VersionId })
            .HasDatabaseName("IX_WorkflowDefinitions_InstructionSnapshotSchema_Id");
    }
}

internal sealed class WorkflowDefinitionHeadRecordConfiguration : IEntityTypeConfiguration<WorkflowDefinitionHeadRecord>
{
    public void Configure(EntityTypeBuilder<WorkflowDefinitionHeadRecord> builder)
    {
        builder.ToTable("AgentFramework_WorkflowDefinitionHeads");
        builder.HasKey(item => item.WorkflowId)
            .HasName(WorkflowDefinitionPersistenceConstraints.HeadPrimaryKey);
        builder.Property(item => item.VersionId).IsConcurrencyToken();
        builder.Property(item => item.ExternalNamespace).HasMaxLength(100);
        builder.Property(item => item.ExternalKey).HasMaxLength(200);
        builder.HasIndex(item => new { item.ExternalNamespace, item.ExternalKey })
            .IsUnique()
            .HasFilter("\"ExternalNamespace\" <> ''")
            .HasDatabaseName(WorkflowDefinitionPersistenceConstraints.ExternalIdentityUniqueIndex);
        builder.HasOne<WorkflowDefinitionRecord>()
            .WithMany()
            .HasForeignKey(item => item.VersionId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class WorkflowComponentRecordConfiguration : IEntityTypeConfiguration<WorkflowComponentRecord>
{
    public void Configure(EntityTypeBuilder<WorkflowComponentRecord> builder)
    {
        builder.ToTable("AgentFramework_WorkflowComponents");
        builder.HasKey(item => item.Id);
        builder.Property(item => item.Revision).HasDefaultValueSql("gen_random_uuid()").IsConcurrencyToken();
        builder.Property(item => item.Name).HasMaxLength(WorkflowDefinitionPersistenceConstraints.NameLength).IsRequired();
        builder.Property(item => item.Model).HasMaxLength(WorkflowDefinitionPersistenceConstraints.ComponentModelLength).IsRequired();
        builder.Property(item => item.Modality).HasConversion<int>();
        builder.Property(item => item.ComponentJson).HasColumnType("TEXT");
        builder.HasIndex(item => item.Name);
        builder.HasIndex(item => item.ProviderProfileId);
        builder.HasIndex(item => new { item.PromptGalleryBindingSchemaVersion, item.Id })
            .HasDatabaseName("IX_WorkflowComponents_PromptGalleryBindingSchema_Id");
        builder.HasIndex(item => new { item.PromptArtifactId, item.PromptVersionId })
            .HasDatabaseName("IX_WorkflowComponents_PromptBinding");
        builder.HasOne<PromptArtifact>()
            .WithMany()
            .HasForeignKey(item => item.PromptArtifactId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<PromptVersion>()
            .WithMany()
            .HasForeignKey(item => item.PromptVersionId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class WorkflowSettingsRecordConfiguration : IEntityTypeConfiguration<WorkflowSettingsRecord>
{
    public void Configure(EntityTypeBuilder<WorkflowSettingsRecord> builder)
    {
        builder.ToTable("AgentFramework_WorkflowSettings");
        builder.HasKey(item => item.Id);
        builder.Property(item => item.Id).HasMaxLength(64);
        builder.Property(item => item.SettingsJson).HasColumnType("TEXT");
        builder.Property(item => item.UpdatedAtUtc).IsConcurrencyToken();
    }
}

internal sealed class WorkflowRunRecordEntityConfiguration : IEntityTypeConfiguration<WorkflowRunRecordEntity>
{
    public void Configure(EntityTypeBuilder<WorkflowRunRecordEntity> builder)
    {
        builder.ToTable("AgentFramework_WorkflowRuns");
        builder.HasKey(item => item.RunId);
        builder.Property(item => item.State).HasConversion<int>();
        builder.Property(item => item.Backend).HasConversion<int>();
        builder.Property(item => item.OriginKind).HasConversion<int?>();
        builder.HasIndex(item => new { item.OriginProcessRunId, item.OriginProcessAssignmentId })
            .HasDatabaseName("IX_WorkflowRuns_ProcessAssignment");
        builder.HasIndex(item => new { item.OriginProcessRunId, item.RunId })
            .HasDatabaseName("IX_WorkflowRuns_ProcessRecovery");
        builder.Property(item => item.BackendRunId).HasMaxLength(300);
        builder.Property(item => item.Summary).HasColumnType("TEXT");
        builder.Property(item => item.OriginJson).HasColumnType("TEXT");
        builder.HasIndex(item => item.WorkflowId);
        builder.HasIndex(item => item.UpdatedAtUtc);
        builder.HasIndex(item => new { item.State, item.UpdatedAtUtc, item.RunId })
            .IsDescending(false, true, true);
        builder.HasIndex(item => new
            {
                item.OriginProjectId,
                item.OriginKind,
                item.ReportingActivityAtUtc,
                item.RunId
            })
            .IsDescending(false, false, true, true)
            .HasDatabaseName("IX_WorkflowRuns_ProjectReportingActivity");
    }
}

internal sealed class WorkflowEventRecordEntityConfiguration : IEntityTypeConfiguration<WorkflowEventRecordEntity>
{
    public void Configure(EntityTypeBuilder<WorkflowEventRecordEntity> builder)
    {
        builder.ToTable("AgentFramework_WorkflowEvents");
        builder.HasKey(item => item.Id);
        builder.Property(item => item.Kind).HasConversion<int>();
        builder.Property(item => item.NodeId).HasMaxLength(200);
        builder.Property(item => item.Message).HasColumnType("TEXT");
        builder.Property(item => item.PayloadJson).HasColumnType("TEXT");
        builder.HasIndex(item => new { item.RunId, item.CreatedAtUtc });
    }
}

internal sealed class WorkflowExternalRequestRecordEntityConfiguration : IEntityTypeConfiguration<WorkflowExternalRequestRecordEntity>
{
    public void Configure(EntityTypeBuilder<WorkflowExternalRequestRecordEntity> builder)
    {
        builder.ToTable("AgentFramework_WorkflowExternalRequests");
        builder.HasKey(item => item.Id);
        builder.Property(item => item.Kind).HasConversion<int>();
        builder.Property(item => item.NodeId).HasMaxLength(200).IsRequired();
        builder.Property(item => item.EventName).HasMaxLength(240).IsRequired();
        builder.Property(item => item.RequestJson).HasColumnType("TEXT");
        builder.Property(item => item.ResponseJson).HasColumnType("TEXT");
        builder.HasIndex(item => new { item.RunId, item.RespondedAtUtc });
        builder.HasIndex(item => new { item.RunId, item.Id })
            .HasFilter("\"RespondedAtUtc\" IS NULL").HasDatabaseName("IX_WorkflowRequests_ProcessRecovery");
    }
}

internal sealed class WorkflowCheckpointRecordEntityConfiguration : IEntityTypeConfiguration<WorkflowCheckpointRecordEntity>
{
    public void Configure(EntityTypeBuilder<WorkflowCheckpointRecordEntity> builder)
    {
        builder.ToTable("AgentFramework_WorkflowCheckpoints");
        builder.HasKey(item => item.Id);
        builder.Property(item => item.Backend).HasConversion<int>();
        builder.Property(item => item.Kind).HasConversion<int>();
        builder.Property(item => item.TrustBoundary).HasConversion<int>();
        builder.Property(item => item.ResumeAvailability).HasConversion<int>();
        builder.Property(item => item.NodeId).HasMaxLength(200);
        builder.Property(item => item.BackendCheckpointId).HasMaxLength(300);
        builder.Property(item => item.PayloadReference).HasMaxLength(1200);
        builder.Property(item => item.PayloadHash).HasMaxLength(128);
        builder.Property(item => item.Summary).HasColumnType("TEXT");
        builder.Property(item => item.ResumeUnavailableReason).HasColumnType("TEXT");
        builder.HasIndex(item => new { item.RunId, item.CreatedAtUtc });
        builder.HasIndex(item => new { item.RunId, item.Kind });
        builder.HasIndex(item => item.ExternalRequestId);
    }
}

internal sealed class WorkflowArtifactRecordEntityConfiguration : IEntityTypeConfiguration<WorkflowArtifactRecordEntity>
{
    public void Configure(EntityTypeBuilder<WorkflowArtifactRecordEntity> builder)
    {
        builder.ToTable("AgentFramework_WorkflowArtifacts");
        builder.HasKey(item => item.Id);
        builder.Property(item => item.Kind).HasConversion<int>();
        builder.Property(item => item.NodeId).HasMaxLength(200);
        builder.Property(item => item.Name).HasMaxLength(300).IsRequired();
        builder.Property(item => item.ContentType).HasMaxLength(200);
        builder.Property(item => item.StoragePath).HasMaxLength(1200);
        builder.Property(item => item.Summary).HasColumnType("TEXT");
        builder.HasIndex(item => new { item.RunId, item.CreatedAtUtc });
    }
}

/// <summary>A workflow definition the store rejected because it failed validation; nothing was saved.</summary>
public sealed class WorkflowDefinitionValidationException(string message) : InvalidOperationException(message);

internal sealed class WorkflowComponentValidationException(IReadOnlyList<WorkflowValidationIssue> issues)
    : InvalidOperationException(string.Join(" ", issues.Select(issue => issue.Message))) {
    public IReadOnlyList<WorkflowValidationIssueCode> Reasons { get; } = issues.Select(issue => issue.Code).Distinct().ToArray();
}
