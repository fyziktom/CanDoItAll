using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Application;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Common;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Providers.UI;
using CanDoItAll.AgentFramework.Workflows.Abstractions;
using CanDoItAll.Editing;
using CanDoItAll.Infrastructure;
using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Modules.AgentFramework.ProviderManagement;
using CanDoItAll.Modules.Prompts;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Logging;
using ProviderKind = CanDoItAll.AgentFramework.Models.ProviderKind;

namespace CanDoItAll.Modules.AgentFramework;

internal sealed record ModelRepairSource(ModelReference Reference, Guid Revision, ProviderInventory Inventory);
internal sealed record ModelReviewSnapshot(ModelReviewReport Report, EditingUiGrant Grant,
    IReadOnlyDictionary<ModelUseKey, ModelRepairSource> Sources) {
    private int attempted;
    public bool TryBegin() => Interlocked.Exchange(ref attempted, 1) == 0;
}

internal sealed partial class ModelReviewService(
    IEditingUiAccess access, IProviderRuntimeProfileSnapshotLoader providers, IProviderModelInspector inspector,
    ISandboxWorkspaceStore store, IWorkflowCatalogService workflows, IWorkflowComponentLibraryService components,
    IWorkflowSettingsService settings, ILlmChatDefinitionApplicationService chats, IProviderLifecycleCatalog lifecycle,
    IAgentEditorCommands commands, AgentConfigurationWriteContext writes, TimeProvider clock, ILogger<ModelReviewService> logger,
    IEnumerable<IProcessModelReviewSource> processSources, IEnumerable<IPromptPolicyAdministration> firewallSources,
    IEnumerable<IScheduledModelReviewSource> scheduledSources, ICanonicalRuntimeDatabase database,
    IControlPlanePathResolver paths, DurableFileWriter writer,
    IDataProtectionProvider protection) {
    private ModelRepairJournal Journal(EditingUiGrant grant) => new(paths.ResolveRootPathForRead(),
        database.Profile.Profile.Id, database.Generation, database.Profile.Profile.Runtime.Fingerprint,
        grant, writer, protection);

    public async Task<EditingUiGrant> OpenAsync(ProviderEditingOpening parent, CancellationToken token) {
        var grant = await access.OpenAsync(new(parent.Scope, EditingOwner.ProviderModelReview), token);
        try {
            await parent.ReadAsync(_ => Task.FromResult(true), token);
            await ValidateAsync(parent, grant, false, token);
            return grant;
        } catch {
            grant.Dispose();
            throw;
        }
    }

    public async Task<ModelReviewSnapshot> ScanAsync(ProviderEditingOpening parent, EditingUiGrant grant,
        ModelReviewQuery query, Func<string, Task> progress, CancellationToken token) {
        await ValidateAsync(parent, grant, query.VerifyCatalogs, token);
        await progress("Reading saved provider profiles…");
        var discovery = await providers.LoadAllAsync(token);
        var profiles = discovery.Where(item => query.ProviderId is null || item.Profile.Id == query.ProviderId)
            .ToDictionary(item => item.Profile.Id);
        var references = new List<ModelReference>();
        var rules = lifecycle.Capture();
        var gaps = new List<string>();
        if (rules.ConfigurationError is { } error) {
            gaps.Add(error);
        }
        if (profiles.Count == 0 && query.ProviderId.HasValue) {
            gaps.Add("The selected profile is unavailable. Reopen the catalog to choose a current profile.");
        }
        foreach (var item in profiles.Values) {
            try {
                references.AddRange(ModelReferences.Profile(item.Profile));
            } catch (Exception failure) when (failure is InvalidOperationException or System.Text.Json.JsonException) {
                gaps.Add("A voice provider has an invalid configuration. Verify its declared models in Providers.");
            }
        }

        async Task Section(EditingOwner owner, string name, Func<CancellationToken, Task<IEnumerable<ModelReference>>> read) {
            token.ThrowIfCancellationRequested();
            await progress($"Checking {name}…");
            await ValidateAsync(parent, grant, false, token);
            try {
                using var section = await access.OpenAsync(new(parent.Scope, owner), token);
                if (section.PrincipalStamp != grant.PrincipalStamp) {
                    throw new UnauthorizedAccessException();
                }
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, section.Lifetime);
                if (owner == EditingOwner.SimpleChatDefinition) {
                    await access.ValidateAsync(section, true, linked.Token);
                }
                var values = (await read(linked.Token)).ToArray();
                await access.ValidateAsync(section, owner == EditingOwner.SimpleChatDefinition, linked.Token);
                references.AddRange(values.Where(value => query.ProviderId is null || value.ProviderId == query.ProviderId));
            } catch (UnauthorizedAccessException) {
                gaps.Add($"Skipped {name}. Additional access is required.");
            } catch (OperationCanceledException) when (token.IsCancellationRequested) {
                throw;
            } catch (Exception failure) {
                logger.LogWarning("Model review could not read {Owner} ({FailureType})", owner, failure.GetType().Name);
                gaps.Add($"Could not read {name}. Open its editor to check the saved configuration.");
            }
            await ValidateAsync(parent, grant, false, token);
        }

        var allProviders = discovery.Select(item => item.Profile).ToArray();
        await Section(EditingOwner.AgentDefinition, "agents", async ct =>
            (await AgentsAsync(parent, ct)).SelectMany(agent => ModelReferences.Agent(agent, allProviders)));
        await Section(EditingOwner.AgentVoiceSettings, "voice routes", async ct =>
            ModelReferences.Voice((await settings.GetSettingsAsync(ct)).VoiceSettings ?? AgentVoiceSettings.Default));
        await Section(EditingOwner.WorkflowComponent, "workflow components", async ct =>
            (await components.ListComponentsAsync(ct)).Select(ModelReferences.Component));
        var agents = references.Where(value => value.Key.Kind == ModelUseKind.AgentChat).ToDictionary(value => value.Key.Owner);
        var previousGaps = gaps.Count;
        await Section(EditingOwner.WorkflowDefinition, "workflow nodes", ct => ReadWorkflowsAsync(agents, ct));
        await Section(EditingOwner.ScheduledModelReview, "scheduled workflows", ct => ReadSchedulesAsync(parent.Scope.Id, agents, ct));
        var workflowImpactsKnown = gaps.Count == previousGaps;
        await Section(EditingOwner.SimpleChatDefinition, "Simple Chat definitions", ReadChatsAsync);
        await Section(EditingOwner.ProcessAuthoring, "global process decisions", async ct =>
            (await processSources.Single().ReadGlobalAsync(parent.Scope.Id, ct)).Select(ModelReferences.Process));
        await Section(EditingOwner.ScheduledModelReview, "scheduled processes", async ct => {
            using var processes = await access.OpenAsync(new(parent.Scope, EditingOwner.ProcessAuthoring), ct);
            if (processes.PrincipalStamp != grant.PrincipalStamp) {
                throw new UnauthorizedAccessException();
            }
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, processes.Lifetime);
            var schedules = await scheduledSources.Single().ReadProcessesAsync(parent.Scope.Id, linked.Token);
            await access.ValidateAsync(processes, false, linked.Token);
            if (schedules.Incomplete) {
                gaps.Add("Some scheduled process decisions require a separate review in the scheduler.");
            }
            return schedules.Uses.Select(ModelReferences.ScheduledProcess).ToArray();
        });
        await Section(EditingOwner.ProviderModelReview, "prompt firewall decisions", async ct =>
            ModelReferences.Firewall(await firewallSources.Single().CurrentAsync(ct)));

        var inventories = new Dictionary<Guid, ProviderInventory>();
        if (query.VerifyCatalogs) {
            foreach (var item in profiles.Values.Where(value => value.ConfigurationRevision.HasValue &&
                value.Profile is { IsEnabled: true, IsSourceManaged: false, Kind: ProviderKind.OpenAi or ProviderKind.Ollama })) {
                await ValidateAsync(parent, grant, true, token);
                await progress($"Checking the catalog for {item.Profile.Name}…");
                inventories[item.Profile.Id] = await inspector.InspectAsync(item.Profile.Id, item.ConfigurationRevision!.Value.Value,
                    ct => ValidateAsync(parent, grant, true, ct), token);
            }
        }

        await progress("Comparing model IDs and lifecycle dates…");
        var staleness = await providers.LoadRevisionsAsync(token);
        var now = clock.GetUtcNow();
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var uses = new List<ModelUse>();
        var sources = new Dictionary<ModelUseKey, ModelRepairSource>();
        var stale = false;
        foreach (var reference in references) {
            token.ThrowIfCancellationRequested();
            var target = reference.ProviderId.GetValueOrDefault();
            var provider = profiles.GetValueOrDefault(target);
            var inventory = inventories.GetValueOrDefault(target);
            if (provider?.ConfigurationRevision is { } revision && staleness.GetValueOrDefault(target) != revision) {
                stale = true;
                continue;
            }
            var row = ModelReviewPolicy.Evaluate(workflowImpactsKnown ? reference : reference with { AgentRevision = null },
                provider?.Profile, inventory, rules, today);
            uses.Add(row);
            if (row.Choices.Count > 0 && inventory is not null && provider?.ConfigurationRevision is { } original) {
                sources.Add(row.Key, new(reference, original.Value, inventory));
            }
        }
        if (stale) {
            gaps.Add("A provider changed during review. Its results were discarded. Run the review again.");
        }
        var history = new List<ModelRepairHistoryItem>();
        if (agents.Count > 0) {
            await ValidateAsync(parent, grant, false, token);
            using var section = await access.OpenAsync(new(parent.Scope, EditingOwner.AgentDefinition), token);
            if (section.PrincipalStamp != grant.PrincipalStamp) {
                throw new UnauthorizedAccessException();
            }
            try {
                var visible = uses.Where(use => use.Key.Kind == ModelUseKind.AgentChat).ToDictionary(use => use.Key);
                foreach (var record in await Journal(grant).ReadAsync(token)) {
                    var change = record.Attempt;
                    var key = new ModelUseKey(ModelUseKind.AgentChat, change.Agent);
                    if (!visible.TryGetValue(key, out var use) || use.ProviderId != change.Provider ||
                        !profiles.TryGetValue(change.Provider, out var provider) || provider.Profile.IsSourceManaged) {
                        continue;
                    }
                    var canRestore = sources.TryGetValue(key, out var source) && record.CanRestore(source, use, rules.Revision);
                    history.Add(new(change.Operation, key, change.StartedAtUtc, change.Previous, change.Requested,
                        record.State ?? ModelRepairState.Unconfirmed, canRestore, change.Reverses.HasValue));
                }
            } catch (OperationCanceledException) when (token.IsCancellationRequested) {
                throw;
            } catch (Exception failure) {
                logger.LogWarning("Could not verify agent model change history ({FailureType})", failure.GetType().Name);
                gaps.Add("Your change history could not be verified. Agent changes are disabled. Check access to the protected application data.");
                history.Clear();
                sources.Clear();
                uses = uses.Select(item => item with { Choices = [] }).ToList();
            }
            await access.ValidateAsync(section, false, token);
        }
        await ValidateAsync(parent, grant, false, token);
        return new(new(rules.Revision, now, uses, gaps) { History = history }, grant, sources);
    }

    private Task<IReadOnlyList<AgentDefinition>> AgentsAsync(ProviderEditingOpening parent, CancellationToken token) =>
        store.ReadStoredAgentsAsync(WorkspaceScopeDescriptor.Organization(parent.Scope.Id.ToString("N")), token);

    private async Task<IEnumerable<ModelReference>> ReadWorkflowsAsync(IReadOnlyDictionary<Guid, ModelReference> agents, CancellationToken token) {
        var results = new List<ModelReference>();
        foreach (var item in await workflows.ListDefinitionsAsync(token)) {
            var current = await workflows.GetDefinitionAsync(item.Id, item.VersionId, token)
                ?? throw new InvalidOperationException("The saved workflow revision was not available.");
            results.AddRange(ModelReferences.Workflow(current.Definition, agents));
            if (item.Status == WorkflowLifecycleStatus.Draft &&
                await workflows.GetLatestDefinitionByStatusAsync(item.Id, WorkflowLifecycleStatus.Active, token) is { } published) {
                results.AddRange(ModelReferences.Workflow(published.Definition, agents));
            }
        }
        return results;
    }

    private async Task<IEnumerable<ModelReference>> ReadSchedulesAsync(Guid profileId,
        IReadOnlyDictionary<Guid, ModelReference> agents, CancellationToken token) {
        var results = new List<ModelReference>();
        var plans = await scheduledSources.Single().ReadAsync(profileId, token);
        foreach (var group in plans.GroupBy(plan => (plan.Workflow, plan.Version))) {
            var (id, version) = group.Key;
            var detail = version is null
                ? await workflows.GetLatestDefinitionByStatusAsync(id, WorkflowLifecycleStatus.Active, token)
                : await workflows.GetDefinitionAsync(id, version, token);
            if (detail is null || detail.Definition.Id != id || version is not null && detail.Definition.VersionId != version) {
                throw new InvalidOperationException("The scheduled workflow version is unavailable.");
            }
            var references = ModelReferences.Workflow(detail.Definition, agents).ToArray();
            foreach (var plan in group) {
                results.AddRange(references.Select(reference => ModelReferences.Schedule(plan, reference)));
            }
        }
        return results;
    }

    private async Task<IEnumerable<ModelReference>> ReadChatsAsync(CancellationToken token) {
        var results = new List<ModelReference>();
        var visited = new HashSet<LlmChatDefinitionCursor>();
        LlmChatDefinitionCursor? cursor = null;
        do {
            var result = await chats.ListPageAsync(new(LlmChatDefinitionQuery.MaximumTake, cursor: cursor), token);
            if (!result.IsSuccess || result.Value is not { } page) {
                throw new InvalidOperationException("The current Simple Chat revision was unavailable.");
            }
            results.AddRange(page.Items.Select(ModelReferences.Chat));
            cursor = page.NextCursor;
        } while (cursor is { } next && visited.Add(next));
        if (cursor.HasValue) {
            throw new InvalidOperationException("The Simple Chat listing changed during review.");
        }
        return results;
    }

    private async ValueTask ValidateAsync(ProviderEditingOpening parent, EditingUiGrant grant, bool write, CancellationToken token) {
        token.ThrowIfCancellationRequested();
        if (grant.Topic != new EditingTopic(parent.Scope, EditingOwner.ProviderModelReview) || grant.PrincipalStamp != parent.PrincipalStamp) {
            throw new UnauthorizedAccessException();
        }
        await access.ValidateAsync(grant, write, token);
        if (write) {
            await parent.RevalidateWriteAsync(token);
        }
        token.ThrowIfCancellationRequested();
    }
}
