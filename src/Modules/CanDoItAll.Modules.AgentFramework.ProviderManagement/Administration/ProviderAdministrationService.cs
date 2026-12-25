using CanDoItAll.Infrastructure.Persistence;
using CanDoItAll.Infrastructure.Configuration;
using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.AgentFramework.Core;
using CanDoItAll.SharedKernel;
using CanDoItAll.Modules.Security;
using CanDoItAll.Security.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace CanDoItAll.Modules.AgentFramework.ProviderManagement;

using AgentFrameworkProviderKind = CanDoItAll.AgentFramework.Models.ProviderKind;
using DecisionModelPolicy = CanDoItAll.AgentFramework.Models.DecisionModelPolicy;
using ProviderModelTokenPriceEditorModel = CanDoItAll.AgentFramework.Models.ProviderModelTokenPriceEditorModel;
using ProviderProfilePurpose = CanDoItAll.AgentFramework.Models.ProviderProfilePurpose;
using ProviderPricingDefaults = CanDoItAll.AgentFramework.Models.ProviderPricingDefaults;
using ProviderPricingMetadata = CanDoItAll.AgentFramework.Models.ProviderPricingMetadata;
using ProviderTransportKind = CanDoItAll.AgentFramework.Models.ProviderTransportKind;

public sealed record ProviderProfileSummary(
    Guid Id,
    string Name,
    ProviderKind? LegacyProviderKind,
    string ConnectorPluginKey,
    string ConnectorDisplayName,
    string BaseUrl,
    string DefaultModel,
    bool IsEnabled,
    bool IsPrivateProvider,
    string? LastHealthStatus,
    DateTimeOffset? LastHealthCheckAtUtc);

public sealed class ProviderProfileEditorModel : CanDoItAll.AgentFramework.Models.IProviderModelPricingEditorModel
{
    public Guid? Id { get; set; }
    public Guid? ExpectedConcurrencyToken { get; set; }

    public string Name { get; set; } = string.Empty;

    public string ConnectorPluginKey { get; set; } = string.Empty;

    public string ConfigSchemaVersion { get; set; } = string.Empty;

    public Guid? ApiKeySecretId { get; set; }

    public bool IsEnabled { get; set; } = true;

    public bool SupportsStreaming { get; set; }

    public bool SupportsToolCalling { get; set; }

    public bool SupportsStructuredOutput { get; set; }

    public bool SupportsVision { get; set; }

    public ConnectorConfigState Configuration { get; set; } = new();

    public bool IsPrivateProvider { get; set; }

    public List<ProviderModelTokenPriceEditorModel> ModelPrices { get; set; } = [];
}

public sealed record ProviderModelPricingRefreshResult(
    List<ProviderModelTokenPriceEditorModel> ModelPrices,
    int DiscoveredModelCount,
    int ExplicitPriceCount,
    int ModelNameOnlyCount,
    string Message) {
    public IReadOnlyList<string> Models { get; init; } = [];
    public IReadOnlyList<string> AllModels { get; init; } = [];
    public IReadOnlyList<string> DecisionModels { get; init; } = [];
}

internal sealed class ProviderAdministrationService(
    IDbContextFactory<ProvidersDbContext> dbContextFactory,
    SecretReferenceQuery secretReferences,
    CoordinatedDatabaseTransaction transactions,
    SecretService secretService,
    ISecretRuntimeResolver secretRuntimeResolver,
    ProviderAdministrationConnectorCatalog providerConnectorCatalog,
    IProviderHealthCheckService providerHealthCheckService,
    IActivityStream activityStream,
    IEnumerable<IProviderProfileDeletionGuard> providerProfileDeletionGuards,
    IEnumerable<IProviderProfileCommitObserver>
        providerProfileCommitObservers,
    ProviderMutationWitness witnesses,
    ProviderEditingWrites editing,
    ICanonicalRuntimeDatabase database) :
    IProviderAdministrationService
{
    public IReadOnlyList<ConnectorPluginManifest> ListProviderManifests()
    {
        return providerConnectorCatalog.ListManifests();
    }

    public async Task<IReadOnlyList<ProviderProfileSummary>> ListProviderProfilesAsync(CancellationToken cancellationToken = default)
    {
        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var profiles = await dbContext.Set<ProviderProfile>()
            .AsNoTracking()
            .OrderBy(profile => profile.Name)
            .ToListAsync(cancellationToken);
        return profiles
            .Select(profile =>
            {
                var providerConnector = providerConnectorCatalog.Resolve(profile);
                var connectorPluginKey = providerConnector?.Manifest.PluginKey ?? profile.ConnectorPluginKey;
                var pricingMetadata = ProviderPricingMetadata.Read(profile.ExtraSettingsJson);
                var isKnownPricingKind = TryResolveAgentFrameworkProviderKind(connectorPluginKey, out var pricingKind);
                return new ProviderProfileSummary(
                profile.Id,
                profile.Name,
                profile.ProviderKind,
                connectorPluginKey,
                providerConnector?.Manifest.DisplayName ?? profile.ConnectorPluginKey,
                profile.BaseUrl,
                profile.DefaultModel,
                profile.IsEnabled,
                isKnownPricingKind
                    ? ProviderPricingDefaults.ResolveIsPrivateProvider(pricingKind, pricingMetadata.IsPrivateProvider)
                    : pricingMetadata.IsPrivateProvider ?? false,
                profile.LastHealthStatus,
                profile.LastHealthCheckAtUtc);
            })
            .ToList();
    }

    public async Task<ProviderProfileEditorModel> GetProviderAsync(Guid? id, CancellationToken cancellationToken = default)
    {
        if (!id.HasValue)
        {
            return NewProvider();
        }

        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var provider = await dbContext.Set<ProviderProfile>()
            .AsNoTracking()
            .FirstOrDefaultAsync(item => item.Id == id.Value, cancellationToken);
        if (provider is null)
        {
            throw new KeyNotFoundException("The provider profile is no longer available.");
        }

        var connectorPluginKey = providerConnectorCatalog.Resolve(provider)?.Manifest.PluginKey ?? provider.ConnectorPluginKey;
        var isKnownPricingKind = TryResolveAgentFrameworkProviderKind(connectorPluginKey, out var pricingKind);
        var pricingMetadata = ProviderPricingMetadata.Read(provider.ExtraSettingsJson);
        var modelPrices = isKnownPricingKind
            ? ProviderPricingDefaults.NormalizeModelPrices(
                pricingKind,
                provider.DefaultModel,
                pricingMetadata.ModelPrices)
            : pricingMetadata.ModelPrices;

        return new ProviderProfileEditorModel
        {
            Id = provider.Id,
            ExpectedConcurrencyToken = provider.ConcurrencyToken,
            Name = provider.Name,
            ConnectorPluginKey = connectorPluginKey,
            ConfigSchemaVersion = provider.ConfigSchemaVersion,
            ApiKeySecretId = provider.ApiKeySecretId,
            IsEnabled = provider.IsEnabled,
            SupportsStreaming = provider.SupportsStreaming,
            SupportsToolCalling = provider.SupportsToolCalling,
            SupportsStructuredOutput = provider.SupportsStructuredOutput,
            SupportsVision = provider.SupportsVision,
            Configuration = BuildProviderConfiguration(provider),
            IsPrivateProvider = isKnownPricingKind
                ? ProviderPricingDefaults.ResolveIsPrivateProvider(
                    pricingKind,
                    pricingMetadata.IsPrivateProvider)
                : pricingMetadata.IsPrivateProvider ?? false,
            ModelPrices = ProviderPricingDefaults.ToEditorModels(modelPrices)
        };
    }

    public async Task<Result<Guid>> SaveProviderAsync(ProviderProfileEditorModel model, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(model);
        model = new() {
            Id = model.Id, ExpectedConcurrencyToken = model.ExpectedConcurrencyToken, Name = model.Name,
            ConnectorPluginKey = model.ConnectorPluginKey, ConfigSchemaVersion = model.ConfigSchemaVersion,
            ApiKeySecretId = model.ApiKeySecretId, IsEnabled = model.IsEnabled,
            SupportsStreaming = model.SupportsStreaming, SupportsToolCalling = model.SupportsToolCalling,
            SupportsStructuredOutput = model.SupportsStructuredOutput, SupportsVision = model.SupportsVision,
            Configuration = ConnectorConfigState.FromJson(model.Configuration.ToJson()), IsPrivateProvider = model.IsPrivateProvider,
            ModelPrices = ProviderPricingDefaults.ToEditorModels(ProviderPricingDefaults.FromEditorModels(model.ModelPrices))
        };
        await editing.RequireAsync(database.Profile.Profile.Id, model.Id, cancellationToken);
        if (model.Id == Guid.Empty) {
            return Result<Guid>.Failure(Error.Validation("The provider identity cannot be empty."));
        }

        if (SharedProviderProfileOwnershipPolicy.IsSourceManagedConnector(
                model.ConnectorPluginKey))
        {
            return Result<Guid>.Failure(Error.Validation(
                SharedProviderProfileOwnershipPolicy.GenericSaveRejectionMessage));
        }

        if (string.IsNullOrWhiteSpace(model.Name))
        {
            return Result<Guid>.Failure(Error.Validation("Provider profile name is required."));
        }

        var configuredBaseUrl = model.Configuration.GetText(ProviderConnectorFieldKeys.BaseUrl);
        if (string.IsNullOrWhiteSpace(configuredBaseUrl))
        {
            return Result<Guid>.Failure(Error.Validation("Provider base URL is required."));
        }

        var connectorResolutionError = TryResolveProviderConnector(
            model,
            out var providerConnector,
            out var providerManifest,
            out var configSchemaVersion);
        if (connectorResolutionError is not null)
        {
            return Result<Guid>.Failure(connectorResolutionError);
        }

        if (providerManifest.PluginKey == ProviderConnectorKeys.VoiceHttp) {
            return Result<Guid>.Failure(Error.Validation("Configure Voice HTTP models and authentication in the Agents provider editor."));
        }
        var secretRecordId = model.ApiKeySecretId;
        var requiresSecret = providerManifest.SecretRequirements.Any(requirement => requirement.IsRequired);
        if (requiresSecret &&
            (!secretRecordId.HasValue ||
                secretRecordId.Value == Guid.Empty))
        {
            return Result<Guid>.Failure(Error.Validation(
                $"{providerManifest.DisplayName} requires a secret reference."));
        }

        var configuredTimeoutSeconds = model.Configuration.GetNumber(ProviderConnectorFieldKeys.TimeoutSeconds) ?? 45;
        if (configuredTimeoutSeconds < 5)
        {
            return Result<Guid>.Failure(Error.Validation("Provider timeout must be at least five seconds."));
        }

        var defaultModel = ResolveDefaultModel(model, providerConnector.Manifest.PluginKey);
        var hasPricingKind = TryResolveAgentFrameworkProviderKind(providerConnector.Manifest.PluginKey, out var pricingKind);
        var editorModelPrices = ProviderPricingDefaults.FromEditorModels(model.ModelPrices);
        var modelPrices = hasPricingKind
            ? ProviderPricingDefaults.NormalizeModelPrices(
                pricingKind,
                defaultModel,
                editorModelPrices)
            : editorModelPrices;
        if (!ProviderPricingDefaults.TryValidateModelPrices(modelPrices, out var pricingValidationMessage))
        {
            return Result<Guid>.Failure(Error.Validation(pricingValidationMessage));
        }

        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        await using var secretMutationScope =
            await ProviderProfileSecretMutationScope.BeginAsync(
                dbContext,
                model.Id,
                secretRecordId,
                cancellationToken, requireTransaction: editing.IsActive);
        using var coordination = secretMutationScope.HasMutationScope ? transactions.Enter(dbContext) : null;
        var entity = secretMutationScope.Profile;
        var isNewProfile = entity is null;
        if (entity is not null && model.ExpectedConcurrencyToken != entity.ConcurrencyToken ||
            entity is null && (model.Id.HasValue && model.ExpectedConcurrencyToken != Guid.Empty ||
                model.ExpectedConcurrencyToken is { } expected && expected != Guid.Empty)) {
            throw new ProviderProfileConcurrencyException(model.Id ?? Guid.Empty);
        }
        if (SharedProviderProfileOwnershipPolicy.IsSourceManagedConnector(
                entity?.ConnectorPluginKey))
        {
            return Result<Guid>.Failure(Error.Validation(
                SharedProviderProfileOwnershipPolicy.GenericSaveRejectionMessage));
        }

        if (secretRecordId is { } targetSecretRecordId)
        {
            var secretExists = targetSecretRecordId != Guid.Empty &&
                await secretReferences.ExistsForMutationAsync(targetSecretRecordId, cancellationToken);
            if (!secretExists)
            {
                return Result<Guid>.Failure(Error.Validation(
                    "The selected provider secret reference does not exist."));
            }
        }

        if (entity is null)
        {
            entity = new ProviderProfile { Id = model.Id ?? Guid.NewGuid() };
            await dbContext.Set<ProviderProfile>().AddAsync(entity, cancellationToken);
        }

        if (!TryResolveSharedProviderPublicationMetadata(
                entity,
                providerConnector,
                out var publicationMetadata))
        {
            return Result<Guid>.Failure(Error.Validation(
                $"Provider connector '{providerConnector.Manifest.PluginKey}' does not define a supported publication classification."));
        }

        string extraSettingsJson;
        try
        {
            // The connector editor only carries scalar fields. Model bindings belong to the runtime editor.
            var bindings = DecisionModelPolicy.Read(entity.ExtraSettingsJson);
            var pricedConfiguration = ProviderPricingMetadata.Write(
                DecisionModelPolicy.Write(model.Configuration.ToJson(), bindings),
                hasPricingKind
                    ? ProviderPricingDefaults.ResolveIsPrivateProvider(
                        pricingKind,
                        model.IsPrivateProvider)
                    : model.IsPrivateProvider,
                modelPrices);
            extraSettingsJson =
                SharedProviderProfilePublicationMetadataWriter.Write(
                    pricedConfiguration,
                    publicationMetadata.ProviderKind,
                    publicationMetadata.Transport,
                    publicationMetadata.Purpose,
                    defaultModel,
                    publicationMetadata.Models);
        } catch (System.Text.Json.JsonException) {
            return Result<Guid>.Failure(Error.Validation("Invalid provider configuration or decision model bindings."));
        }
        catch (Exception exception) when (
            exception is ArgumentException or InvalidOperationException)
        {
            return Result<Guid>.Failure(Error.Validation(exception.Message));
        }

        entity.Name = model.Name.Trim();
        entity.ConnectorPluginKey = providerConnector.Manifest.PluginKey;
        entity.ProviderKind = providerConnector.LegacyProviderKind;
        entity.ConfigSchemaVersion = configSchemaVersion;
        entity.BaseUrl = configuredBaseUrl.Trim().TrimEnd('/');
        entity.ApiKeySecretId = secretRecordId;
        entity.DefaultModel = defaultModel;
        entity.TimeoutSeconds = Math.Max(5, configuredTimeoutSeconds);
        entity.IsEnabled = model.IsEnabled;
        var capabilityDefaults = ProviderCapabilityDefaults.Resolve(providerConnector.Manifest.PluginKey);
        entity.SupportsStreaming = capabilityDefaults.SupportsStreaming || model.SupportsStreaming;
        entity.SupportsToolCalling = capabilityDefaults.SupportsToolCalling || model.SupportsToolCalling;
        entity.SupportsStructuredOutput =
            capabilityDefaults.SupportsStructuredOutput &&
            (isNewProfile || model.SupportsStructuredOutput);
        entity.SupportsVision = string.Equals(providerConnector.Manifest.PluginKey, OpenAiProviderAdministrationConnector.PluginKey, StringComparison.OrdinalIgnoreCase) &&
                                model.SupportsVision;
        entity.ExtraSettingsJson = extraSettingsJson;

        var originalToken = isNewProfile ? (Guid?)null : entity.ConcurrencyToken;
        var committed = false;
        try {
            await editing.RequireAsync(database.Profile.Profile.Id, model.Id, cancellationToken);
            await dbContext.SaveChangesAsync(cancellationToken);
            committed = dbContext.Database.CurrentTransaction is null;
            await editing.RequireAsync(database.Profile.Profile.Id, model.Id, cancellationToken);
            await secretMutationScope.CommitAsync(cancellationToken);
            committed = true;
            coordination?.Dispose();
            await secretMutationScope.DisposeAsync();
            await ProviderCommitEffects.RunAsync(providerProfileCommitObservers
                .Select(observer => (Func<Task>)(() => observer.ProviderSavedAsync(entity.Id, CancellationToken.None)))
                .Append(() => activityStream.RecordAsync(new ActivityWriteRequest(
                    "providers", isNewProfile ? "create" : "update",
                    $"{(isNewProfile ? "Created" : "Updated")} provider profile",
                    $"{entity.Name} ({providerConnector.Manifest.DisplayName})",
                    ArtifactKind: "provider-profile", ArtifactId: entity.Id, Route: "/agents?tab=providers"), CancellationToken.None)));
            return Result<Guid>.Success(entity.Id);
        } catch (Exception exception) when (committed) {
            throw new ProviderMutationCommittedException(new(entity.Id, ProviderCatalogProjectionOperationKind.Upsert, entity.ConcurrencyToken),
                "The provider is saved, but a secondary update needs reconciliation.", exception);
        } catch (Exception exception) when (exception is DbUpdateConcurrencyException || SerializableMutationScope.IsConflict(exception)) {
            throw new ProviderProfileConcurrencyException(entity.Id, exception);
        } catch (UnauthorizedAccessException) {
            throw;
        } catch (Exception exception) {
            throw new ProviderMutationUnconfirmedException(witnesses.Sign(new(Guid.NewGuid(), entity.Id,
                isNewProfile ? ProviderMutationKind.Create : ProviderMutationKind.Update, originalToken, entity.ConcurrencyToken)), exception);
        }
    }

    public async Task<Result<ProviderModelPricingRefreshResult>> RefreshProviderModelPricesAsync(
        ProviderProfileEditorModel model,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(model);
        cancellationToken.ThrowIfCancellationRequested();

        await using var ownershipContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var persistedConnector = model.Id is { } providerId
            ? await ownershipContext.Set<ProviderProfile>().AsNoTracking()
                .Where(provider => provider.Id == providerId)
                .Select(provider => provider.ConnectorPluginKey)
                .SingleOrDefaultAsync(cancellationToken)
            : null;
        if (SharedProviderProfileOwnershipPolicy.IsSourceManagedConnector(model.ConnectorPluginKey)
            || SharedProviderProfileOwnershipPolicy.IsSourceManagedConnector(persistedConnector)) {
            return Result<ProviderModelPricingRefreshResult>.Failure(Error.Validation(
                "Source-managed provider models must be refreshed through their shared source."));
        }

        var configuredBaseUrl = model.Configuration.GetText(ProviderConnectorFieldKeys.BaseUrl);
        if (string.IsNullOrWhiteSpace(configuredBaseUrl))
        {
            return Result<ProviderModelPricingRefreshResult>.Failure(
                Error.Validation("Provider base URL is required before model pricing can be loaded."));
        }

        var connectorResolutionError = TryResolveProviderConnector(
            model,
            out var providerConnector,
            out var providerManifest,
            out var configSchemaVersion);
        if (connectorResolutionError is not null)
        {
            return Result<ProviderModelPricingRefreshResult>.Failure(connectorResolutionError);
        }

        if (providerConnector is not IProviderModelPricingSource pricingSource)
        {
            return Result<ProviderModelPricingRefreshResult>.Failure(Error.Validation(
                $"{providerManifest.DisplayName} does not support provider API pricing refresh. Add model prices manually."));
        }

        var configuredTimeoutSeconds = model.Configuration.GetNumber(ProviderConnectorFieldKeys.TimeoutSeconds) ?? 45;
        if (configuredTimeoutSeconds < 5)
        {
            return Result<ProviderModelPricingRefreshResult>.Failure(
                Error.Validation("Provider timeout must be at least five seconds."));
        }

        var defaultModel = ResolveDefaultModel(model, providerConnector.Manifest.PluginKey);
        var profile = new ProviderProfile
        {
            Id = model.Id ?? Guid.NewGuid(),
            Name = string.IsNullOrWhiteSpace(model.Name) ? providerManifest.DisplayName : model.Name.Trim(),
            ConnectorPluginKey = providerConnector.Manifest.PluginKey,
            ProviderKind = providerConnector.LegacyProviderKind,
            ConfigSchemaVersion = configSchemaVersion,
            BaseUrl = configuredBaseUrl.Trim().TrimEnd('/'),
            ApiKeySecretId = model.ApiKeySecretId,
            DefaultModel = defaultModel,
            TimeoutSeconds = Math.Max(5, configuredTimeoutSeconds),
            IsEnabled = model.IsEnabled,
            ExtraSettingsJson = model.Configuration.ToJson()
        };

        var secretValue = await ResolveProviderSecretValueAsync(profile, cancellationToken);
        var discoveryResult = await pricingSource.DiscoverModelPricingAsync(profile, secretValue, cancellationToken);
        if (!discoveryResult.IsSuccess)
        {
            return Result<ProviderModelPricingRefreshResult>.Failure(discoveryResult.Errors);
        }

        var pricingKind = ResolveAgentFrameworkProviderKind(providerConnector.Manifest.PluginKey);
        var models = discoveryResult.Value!.Models
            .Select(item => item.Model.Trim())
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (models.Length == 0 && discoveryResult.Value.AllModels.Count == 0) {
            return Result<ProviderModelPricingRefreshResult>.Failure(Error.Validation(
                "The provider returned no model names. Existing catalog and prices were not changed."));
        }
        var mergeResult = ProviderPricingDefaults.MergeDiscoveredModelPrices(
            pricingKind,
            defaultModel,
            ProviderPricingDefaults.FromEditorModels(model.ModelPrices),
            discoveryResult.Value!.Models);
        var refreshResult = new ProviderModelPricingRefreshResult(
            ProviderPricingDefaults.ToEditorModels(mergeResult.ModelPrices),
            mergeResult.DiscoveredModelCount,
            mergeResult.ExplicitPriceCount,
            mergeResult.ModelNameOnlyCount,
            BuildProviderPricingRefreshMessage(providerManifest.DisplayName, discoveryResult.Value.Message, mergeResult)) {
            Models = models,
            AllModels = discoveryResult.Value.AllModels.Count > 0 ? discoveryResult.Value.AllModels : models,
            DecisionModels = discoveryResult.Value.DecisionModels
        };

        return Result<ProviderModelPricingRefreshResult>.Success(refreshResult);
    }

    public Task DeleteProviderAsync(Guid id, CancellationToken cancellationToken = default)
        => DeleteProviderCoreAsync(id, null, cancellationToken);

    public Task DeleteProviderAsync(Guid id, Guid expectedConcurrencyToken, CancellationToken cancellationToken = default)
        => DeleteProviderCoreAsync(id, expectedConcurrencyToken, cancellationToken);

    private async Task DeleteProviderCoreAsync(Guid id, Guid? expectedConcurrencyToken, CancellationToken cancellationToken) {
        await editing.RequireAsync(database.Profile.Profile.Id, id, cancellationToken);
        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        await using var mutation = await ProviderProfileSecretMutationScope.BeginAsync(dbContext, id, null, cancellationToken,
            requireTransaction: editing.IsActive);
        using var coordination = mutation.HasMutationScope ? transactions.Enter(dbContext) : null;
        var entity = mutation.Profile;
        if (entity is null)
        {
            return;
        }

        foreach (var deletionGuard in providerProfileDeletionGuards)
        {
            await deletionGuard.EnsureCanDeleteAsync(
                dbContext,
                entity.Id,
                cancellationToken);
        }
        if (expectedConcurrencyToken != entity.ConcurrencyToken) {
            throw new ProviderProfileConcurrencyException(id);
        }
        dbContext.Remove(entity);
        try {
            await editing.RequireAsync(database.Profile.Profile.Id, id, cancellationToken);
            await dbContext.SaveChangesAsync(cancellationToken);
            await editing.RequireAsync(database.Profile.Profile.Id, id, cancellationToken);
            await mutation.CommitAsync(cancellationToken);
        } catch (Exception failure) when (failure is DbUpdateConcurrencyException || SerializableMutationScope.IsConflict(failure)) {
            throw new ProviderProfileConcurrencyException(id, failure);
        } catch (UnauthorizedAccessException) {
            throw;
        } catch (Exception failure) {
            throw new ProviderMutationUnconfirmedException(witnesses.Sign(new(Guid.NewGuid(), id, ProviderMutationKind.Delete, expectedConcurrencyToken)), failure);
        }
        try {
            coordination?.Dispose();
            await mutation.DisposeAsync();
            await ProviderCommitEffects.RunAsync(providerProfileCommitObservers
                .Select(observer => (Func<Task>)(() => observer.ProviderDeletedAsync(entity.Id, CancellationToken.None)))
                .Append(() => activityStream.RecordAsync(new ActivityWriteRequest(
                    "providers", "delete", "Deleted provider profile", entity.Name,
                    ArtifactKind: "provider-profile", ArtifactId: entity.Id, Route: "/agents?tab=providers"), CancellationToken.None)));
        } catch (Exception failure) {
            throw new ProviderMutationCommittedException(new(id, ProviderCatalogProjectionOperationKind.Delete),
                "The provider is deleted, but a secondary update needs reconciliation.", failure);
        }
    }

    public Task<ProviderHealthCheckResult> TestProviderAsync(Guid id, CancellationToken cancellationToken = default)
        => providerHealthCheckService.CheckHealthAsync(id, cancellationToken);

    public Task<IReadOnlyList<SecretListItem>> ListSecretsAsync(CancellationToken cancellationToken = default)
        => secretService.ListForPickerAsync(cancellationToken);

    private async Task<string?> ResolveProviderSecretValueAsync(
        ProviderProfile profile,
        CancellationToken cancellationToken)
    {
        if (profile.ApiKeySecretId is not { } secretId)
        {
            return null;
        }

        return await secretRuntimeResolver.ResolveValueAsync(
            new SecretRuntimeRequest(
                secretId,
                SecretRuntimePurposes.AgentProviderApiKey,
                [secretId],
                ConsumerType: SecretRuntimeConsumerTypes.ProviderProfile,
                ConsumerId: SecretRuntimeConsumerIds.ProviderProfile(profile.Id)),
            cancellationToken);
    }

    private static ProviderProfileEditorModel NewProvider() => new()
    {
        ConnectorPluginKey = OpenAiProviderAdministrationConnector.PluginKey,
        ConfigSchemaVersion = "1.0",
        Configuration = new ConnectorConfigState(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [ProviderConnectorFieldKeys.BaseUrl] = "https://api.openai.com/v1/models",
            [ProviderConnectorFieldKeys.DefaultModel] = OpenAiProviderAdministrationConnector.DefaultModel,
            [ProviderConnectorFieldKeys.TimeoutSeconds] = "45"
        }),
        IsEnabled = true,
        SupportsStreaming = true,
        SupportsToolCalling = true,
        SupportsStructuredOutput = true,
        IsPrivateProvider = false,
        ModelPrices = ProviderPricingDefaults.CreateDefaultEditorModels(
            AgentFrameworkProviderKind.OpenAi,
            OpenAiProviderAdministrationConnector.DefaultModel)
    };

    private static string ResolveDefaultModel(ProviderProfileEditorModel model, string pluginKey)
    {
        var configuredModel = model.Configuration.GetText(ProviderConnectorFieldKeys.DefaultModel);
        if (!string.IsNullOrWhiteSpace(configuredModel))
        {
            return configuredModel.Trim();
        }

        return pluginKey.Trim() switch
        {
            ScenarioHarnessProviderAdministrationConnector.PluginKey => ScenarioHarnessProviderAdministrationConnector.DefaultModel,
            ProcessMockProviderAdministrationConnector.PluginKey => ProcessMockProviderAdministrationConnector.DefaultModel,
            OpenAiProviderAdministrationConnector.PluginKey => OpenAiProviderAdministrationConnector.DefaultModel,
            ComfyUiProviderAdministrationConnector.PluginKey => ComfyUiProviderAdministrationConnector.DefaultModel,
            OllamaProviderAdministrationConnector.PluginKey or OllamaRemoteProviderAdministrationConnector.PluginKey => "llama3.1",
            _ => "unknown"
        };
    }

    private Error? TryResolveProviderConnector(
        ProviderProfileEditorModel model,
        out IProviderAdministrationConnector providerConnector,
        out ConnectorPluginManifest manifest,
        out string configSchemaVersion)
    {
        ArgumentNullException.ThrowIfNull(model);

        providerConnector = default!;
        manifest = default!;
        configSchemaVersion = string.Empty;

        var requestedPluginKey = model.ConnectorPluginKey?.Trim();
        if (!providerConnectorCatalog.TryResolve(requestedPluginKey, out providerConnector))
        {
            return Error.Validation(
                string.IsNullOrWhiteSpace(requestedPluginKey)
                    ? "Select a connector plugin for the provider profile."
                    : $"No provider administration connector is registered for plugin '{requestedPluginKey}'.");
        }

        manifest = providerConnector.Manifest;
        configSchemaVersion = string.IsNullOrWhiteSpace(model.ConfigSchemaVersion)
            ? manifest.ConfigurationSchema.Version
            : model.ConfigSchemaVersion.Trim();
        if (!string.Equals(configSchemaVersion, manifest.ConfigurationSchema.Version, StringComparison.Ordinal))
        {
            return Error.Validation(
                $"Provider plugin '{manifest.PluginKey}' requires config schema version '{manifest.ConfigurationSchema.Version}', but '{configSchemaVersion}' was supplied.");
        }

        return null;
    }

    private static ConnectorConfigState BuildProviderConfiguration(ProviderProfile provider)
    {
        var configuration = ConnectorConfigState.FromJson(provider.ExtraSettingsJson);

        configuration.SetText(ProviderConnectorFieldKeys.BaseUrl, provider.BaseUrl);
        configuration.SetText(ProviderConnectorFieldKeys.DefaultModel, provider.DefaultModel);
        configuration.SetNumber(ProviderConnectorFieldKeys.TimeoutSeconds, provider.TimeoutSeconds);

        return configuration;
    }

    private static AgentFrameworkProviderKind ResolveAgentFrameworkProviderKind(string? connectorPluginKey)
    {
        return TryResolveAgentFrameworkProviderKind(connectorPluginKey, out var kind)
            ? kind
            : throw new InvalidOperationException($"No AgentFramework provider kind mapping exists for connector plugin '{connectorPluginKey}'.");
    }

    private static bool TryResolveAgentFrameworkProviderKind(string? connectorPluginKey, out AgentFrameworkProviderKind kind)
    {
        switch (connectorPluginKey?.Trim())
        {
            case ScenarioHarnessProviderAdministrationConnector.PluginKey:
            case ProcessMockProviderAdministrationConnector.PluginKey:
            case OpenAiProviderAdministrationConnector.PluginKey:
                kind = AgentFrameworkProviderKind.OpenAi;
                return true;
            case ProviderConnectorKeys.VoiceHttp:
                kind = AgentFrameworkProviderKind.VoiceHttp;
                return true;
            case ComfyUiProviderAdministrationConnector.PluginKey:
                kind = AgentFrameworkProviderKind.ComfyUi;
                return true;
            case OllamaProviderAdministrationConnector.PluginKey:
            case OllamaRemoteProviderAdministrationConnector.PluginKey:
                kind = AgentFrameworkProviderKind.Ollama;
                return true;
            default:
                kind = default;
                return false;
        }
    }

    private static bool TryResolveSharedProviderPublicationMetadata(
        ProviderProfile current,
        IProviderAdministrationConnector providerConnector,
        out SharedProviderProfilePublicationMetadata metadata)
    {
        var connectorPluginKey = providerConnector.Manifest.PluginKey;
        if (string.Equals(
                current.ConnectorPluginKey,
                connectorPluginKey,
                StringComparison.Ordinal) &&
            SharedProviderProfilePublicationMetadataReader.TryRead(
                current,
                out var currentMetadata,
                out _) &&
            IsCompatiblePublicationMetadata(
                providerConnector,
                currentMetadata))
        {
            metadata = currentMetadata;
            return true;
        }

        var resolved = providerConnector.DefaultPublicationMetadata;
        if (resolved is null)
        {
            metadata = null!;
            return false;
        }

        metadata = resolved;
        return true;
    }

    private static bool IsCompatiblePublicationMetadata(
        IProviderAdministrationConnector providerConnector,
        SharedProviderProfilePublicationMetadata metadata)
        => providerConnector.Manifest.PluginKey switch
        {
            OpenAiProviderAdministrationConnector.PluginKey =>
                metadata.ProviderKind is
                    AgentFrameworkProviderKind.OpenAi or
                    AgentFrameworkProviderKind.AzureOpenAi &&
                metadata.Purpose switch
                {
                    ProviderProfilePurpose.Chat =>
                        metadata.Transport is
                            ProviderTransportKind.Responses or
                            ProviderTransportKind.ChatCompletions,
                    ProviderProfilePurpose.ImageGeneration =>
                        metadata.Transport == ProviderTransportKind.Responses,
                    _ => false
                },
            OllamaProviderAdministrationConnector.PluginKey or
                OllamaRemoteProviderAdministrationConnector.PluginKey =>
                    metadata.ProviderKind == AgentFrameworkProviderKind.Ollama &&
                    metadata.Transport == ProviderTransportKind.ChatCompletions &&
                    metadata.Purpose == ProviderProfilePurpose.Chat,
            ComfyUiProviderAdministrationConnector.PluginKey =>
                metadata.ProviderKind == AgentFrameworkProviderKind.ComfyUi &&
                metadata.Transport == ProviderTransportKind.ChatCompletions &&
                metadata.Purpose == ProviderProfilePurpose.ImageGeneration,
            ScenarioHarnessProviderAdministrationConnector.PluginKey or
                ProcessMockProviderAdministrationConnector.PluginKey =>
                    metadata.ProviderKind == AgentFrameworkProviderKind.OpenAi &&
                    metadata.Transport == ProviderTransportKind.Responses &&
                    metadata.Purpose == ProviderProfilePurpose.Chat,
            _ => providerConnector.DefaultPublicationMetadata is { } supported &&
                metadata.ProviderKind == supported.ProviderKind &&
                metadata.Transport == supported.Transport &&
                metadata.Purpose == supported.Purpose
        };

    private static string BuildProviderPricingRefreshMessage(
        string providerDisplayName,
        string discoveryMessage,
        CanDoItAll.AgentFramework.Models.ProviderModelPricingMergeResult mergeResult)
    {
        var exactPart = mergeResult.ExplicitPriceCount > 0
            ? $"{mergeResult.ExplicitPriceCount} exact price row(s)"
            : "no exact price rows";
        var modelOnlyPart = mergeResult.ModelNameOnlyCount > 0
            ? $"{mergeResult.ModelNameOnlyCount} model-name-only row(s)"
            : "no model-name-only rows";

        return $"{providerDisplayName}: {discoveryMessage} Replaced the catalog with {mergeResult.DiscoveredModelCount} model(s); applied {exactPart} and {modelOnlyPart}. Prices for removed models were discarded. Known published prices or existing operator prices apply only to returned models; otherwise usage remains unpriced.";
    }
}
