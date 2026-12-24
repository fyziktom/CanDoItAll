using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Persistence;
using ProviderMetadata = CanDoItAll.Modules.AgentFramework.ProviderManagement.ProviderMetadata;
using ProviderProfileConcurrencyException = CanDoItAll.Modules.AgentFramework.ProviderManagement.ProviderProfileConcurrencyException;
using CanDoItAll.Modules.CrmHr;
using CanDoItAll.SharedKernel;

namespace CanDoItAll.Modules.AgentFramework;

public interface IAgentFrameworkOrganizationCatalogRepairService
{
    Task ImportLegacyOrganizationCatalogAsync(CancellationToken cancellationToken = default);
    Task EnsureCurrentOrganizationCatalogAsync(CancellationToken cancellationToken = default);
}

internal sealed class AgentFrameworkOrganizationCatalogRepairService(
    IAiTechnicalAgentProjectionStore projections,
    ICanDoItAllAgentWorkspaceFactory workspaceFactory,
    IProviderProfileService providerProfileService,
    IAgentCatalogMutationPolicy catalogMutationPolicy,
    AgentConfigurationChanges configurationChanges) : IAgentFrameworkOrganizationCatalogRepairService
{
    private const string CrmHrRuntimeAgentTemplateKeyPrefix = "crmhr-ai-resource-";

    private static readonly IReadOnlySet<string> ManagedSeedOpenAiProviderNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "OpenAI default",
        "OpenAI chat completions"
    };

    public async Task EnsureCurrentOrganizationCatalogAsync(CancellationToken cancellationToken = default)
    {
        if (!WorkspaceStarterContent.UsesExplicitImports(workspaceFactory.GetWorkspaceRoot())) {
            var workspace = workspaceFactory.GetWorkspaceService(workspaceFactory.GetOrganizationScope());
            await ImportLegacyAsync(workspace, cancellationToken);
            await RepairOpenAiAgentAssignmentsAsync(workspace, cancellationToken);
        }
    }

    public Task ImportLegacyOrganizationCatalogAsync(CancellationToken cancellationToken = default) =>
        WorkspaceStarterContent.UsesExplicitImports(workspaceFactory.GetWorkspaceRoot())
            ? Task.CompletedTask
            : ImportLegacyAsync(workspaceFactory.GetWorkspaceService(workspaceFactory.GetOrganizationScope()), cancellationToken);

    private async Task ImportLegacyAsync(IAgentFrameworkWorkspaceService currentWorkspace, CancellationToken cancellationToken) {
        var currentCatalog = (await currentWorkspace.LoadCatalogSnapshotAsync(cancellationToken)).Snapshot.Catalog;
        var currentAgents = currentCatalog.Agents.Where(agent => !agent.IsTemplate).ToList();
        var repairFacts = await projections.ReadCatalogRepairFactsAsync(cancellationToken);
        var aiPartyIds = repairFacts.AiPartyIds;
        if (aiPartyIds.Length == 0) {
            return;
        }

        var aiPartyIdSet = aiPartyIds.ToHashSet();
        var boundBindings = repairFacts.Bindings;
        if (CurrentWorkspaceAlreadyOwnsProjectedAgents(currentAgents, aiPartyIds, boundBindings))
        {
            return;
        }

        var legacyScopeKeys = GetLegacyOrganizationScopeKeys();
        if (legacyScopeKeys.Count == 0)
        {
            return;
        }

        var boundTechnicalAgentIds = boundBindings
            .Select(item => item.TechnicalAgentId)
            .ToHashSet();
        var currentProviders = currentCatalog.Providers.ToList();
        var currentCapabilities = currentCatalog.Capabilities.ToList();

        foreach (var legacyScopeKey in legacyScopeKeys)
        {
            var legacyWorkspace = workspaceFactory.GetWorkspaceService(WorkspaceScopeDescriptor.Organization(legacyScopeKey));
            var legacyCatalog = (await legacyWorkspace.LoadCatalogSnapshotAsync(cancellationToken)).Snapshot.Catalog;
            var legacyAgents = legacyCatalog.Agents.Where(agent => !agent.IsTemplate);
            var agentsToImport = legacyAgents
                .Where(agent => ShouldImportAgent(agent, aiPartyIdSet, boundTechnicalAgentIds))
                .Where(agent => FindMatchingCurrentAgent(currentAgents, agent) is null)
                .ToList();
            if (agentsToImport.Count == 0)
            {
                continue;
            }

            var legacyProviders = legacyCatalog.Providers;
            var legacyCapabilities = legacyCatalog.Capabilities;
            var providerIdMap = await EnsureProvidersAsync(
                currentWorkspace,
                currentProviders,
                legacyProviders,
                agentsToImport,
                cancellationToken);
            var capabilityIdMap = await EnsureCapabilitiesAsync(
                currentWorkspace,
                currentCapabilities,
                legacyCapabilities,
                agentsToImport,
                cancellationToken);

            foreach (var legacyAgent in agentsToImport)
            {
                var editor = AgentEditorModel.FromDefinition(legacyAgent);
                editor.ExpectedUpdatedAtUtc = null;
                if (editor.ProviderProfileId.HasValue &&
                    providerIdMap.TryGetValue(editor.ProviderProfileId.Value, out var mappedProviderId))
                {
                    editor.ProviderProfileId = mappedProviderId;
                }

                editor.SelectedCapabilityIds = editor.SelectedCapabilityIds
                    .Select(capabilityId => capabilityIdMap.TryGetValue(capabilityId, out var mappedCapabilityId)
                        ? mappedCapabilityId
                        : capabilityId)
                    .Distinct()
                    .ToList();

                var importedAgentId = await currentWorkspace.SaveAgentAsync(editor, cancellationToken);
                currentAgents.Add(legacyAgent with
                {
                    Id = importedAgentId,
                    ProviderProfileId = editor.ProviderProfileId,
                    Capabilities = legacyAgent.Capabilities
                        .Select(capability => capabilityIdMap.TryGetValue(capability.CapabilityId, out var mappedCapabilityId)
                            ? capability with { CapabilityId = mappedCapabilityId }
                            : capability)
                        .ToList()
                });
            }
        }
    }

    private async Task RepairOpenAiAgentAssignmentsAsync(
        IAgentFrameworkWorkspaceService currentWorkspace,
        CancellationToken cancellationToken)
    {
        var providers = (await currentWorkspace.ListProvidersAsync(cancellationToken)).ToList();
        var openAiProvider = SelectManagedSeedOpenAiProvider(providers);
        if (openAiProvider is null)
        {
            return;
        }

        var store = new FileSandboxWorkspaceStore(
            workspaceFactory.GetWorkspaceRoot(),
            workspaceFactory.GetOrganizationScope(),
            catalogMutationPolicy,
            configurationChanges.Publisher(configurationChanges.Scope));
        var repairedOpenAiProviderConfigurationJson = ManagedSeedProviderFallbacks.EnsureDefaultReasoningConfigurationJson(
            openAiProvider.ConfigurationJson,
            "service-managed");
        if (!ProviderMetadata.HasUserModelCatalog(openAiProvider.ConfigurationJson) &&
            (RequiresManagedOpenAiProviderRepair(openAiProvider) ||
            !string.Equals(openAiProvider.Name, ManagedSeedProviderFallbacks.OpenAiDefaultProviderName, StringComparison.Ordinal) ||
            openAiProvider.Transport != ProviderTransportKind.Responses ||
            openAiProvider.PreferFrameworkManagedChatHistory ||
            !openAiProvider.SupportsBackgroundResponses ||
            !string.Equals(openAiProvider.ConfigurationJson, repairedOpenAiProviderConfigurationJson, StringComparison.Ordinal)))
        {
            openAiProvider = await RepairManagedSeedOpenAiProviderDefaultAsync(
                store,
                openAiProvider,
                cancellationToken);
        }

        var providersById = providers.ToDictionary(provider => provider.Id);
        var agents = await currentWorkspace.ListAgentsAsync(includeTemplates: false, cancellationToken);
        if (!agents.Any(agent => RequiresOpenAiAssignmentRepair(agent, providersById) &&
            !AgentManagedSeedCustomizationMetadata.HasCustomization(agent.ConfigurationJson))) {
            return;
        }

        await store.UpdateCatalogAsync(catalog => {
            var currentProvider = SelectManagedSeedOpenAiProvider(catalog.Providers)
                ?? throw new InvalidOperationException("The managed provider changed before assignment repair. Reload the catalog before repairing it.");
            var currentProviders = catalog.Providers.ToDictionary(provider => provider.Id);
            var updatedAtUtc = DateTimeOffset.UtcNow;
            return catalog with {
                Agents = catalog.Agents
                    .Select(agent => RequiresOpenAiAssignmentRepair(agent, currentProviders) &&
                        !AgentManagedSeedCustomizationMetadata.HasCustomization(agent.ConfigurationJson)
                        ? CreateRepairedOpenAiAgent(agent, currentProvider, updatedAtUtc) : agent)
                    .OrderBy(agent => agent.Name, StringComparer.OrdinalIgnoreCase)
                    .ToList()
            };
        }, cancellationToken);
    }

    private static async Task<ProviderProfile> RepairManagedSeedOpenAiProviderDefaultAsync(
        FileSandboxWorkspaceStore store,
        ProviderProfile openAiProvider,
        CancellationToken cancellationToken)
    {
        var saved = await store.UpdateCatalogAsync(catalog => {
            var current = catalog.Providers.SingleOrDefault(provider => provider.Id == openAiProvider.Id);
            if (current is null || !IsManagedSeedOpenAiProvider(current)) {
                throw new ProviderProfileConcurrencyException(openAiProvider.Id);
            }
            if (ProviderMetadata.HasUserModelCatalog(current.ConfigurationJson)) {
                return catalog;
            }
            var updatedProvider = current with {
                Name = ManagedSeedProviderFallbacks.OpenAiDefaultProviderName,
                DefaultModel = ManagedSeedProviderFallbacks.OpenAiDefaultModel,
                Transport = ProviderTransportKind.Responses,
                PreferFrameworkManagedChatHistory = false,
                SupportsBackgroundResponses = true,
                ConfigurationJson = ManagedSeedProviderFallbacks.EnsureDefaultReasoningConfigurationJson(
                    current.ConfigurationJson,
                    "service-managed"),
                SuggestedModels = ManagedSeedProviderFallbacks.OpenAiSuggestedModels
                    .Concat(current.SuggestedModels)
                    .Where(OpenAiModelSuggestions.IsMainModel)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList(),
                ModelPrices = ProviderPricingDefaults.MergeAuthoritativeKnownDefaultPrices(
                    current.Kind,
                    ManagedSeedProviderFallbacks.OpenAiDefaultModel,
                    current.ModelPrices)
            };
            return catalog with {
                Providers = catalog.Providers
                    .Select(provider => provider.Id == current.Id ? updatedProvider : provider)
                    .OrderBy(provider => provider.Name, StringComparer.OrdinalIgnoreCase)
                    .ToList()
            };
        }, cancellationToken);

        return saved.Providers.Single(provider => provider.Id == openAiProvider.Id);
    }

    private static bool RequiresManagedOpenAiProviderRepair(ProviderProfile provider)
    {
        return !string.Equals(
                   provider.DefaultModel,
                   ManagedSeedProviderFallbacks.OpenAiDefaultModel,
                   StringComparison.Ordinal) ||
               ManagedSeedProviderFallbacks.OpenAiSuggestedModels.Any(model =>
                   !provider.SuggestedModels.Contains(model, StringComparer.OrdinalIgnoreCase)) ||
               provider.SuggestedModels.Any(model => !OpenAiModelSuggestions.IsMainModel(model)) ||
               provider.ModelPrices.Any(price => OpenAiModelSuggestions.IsRetiredChatModel(price.Model)) ||
               ManagedSeedProviderFallbacks.OpenAiSuggestedModels.Any(model => !HasCurrentManagedOpenAiPrice(provider, model));
    }

    private static bool HasCurrentManagedOpenAiPrice(ProviderProfile provider, string model)
    {
        var defaultPrices = ProviderPricingDefaults.CreateDefaultPrices(
            provider.Kind,
            ManagedSeedProviderFallbacks.OpenAiDefaultModel);

        return ProviderPricingDefaults.TryFindPrice(provider.ModelPrices, model, out var configuredPrice) &&
               ProviderPricingDefaults.TryFindPrice(defaultPrices, model, out var currentPrice) &&
               configuredPrice == currentPrice;
    }

    private static AgentDefinition CreateRepairedOpenAiAgent(
        AgentDefinition agent,
        ProviderProfile provider,
        DateTimeOffset updatedAtUtc)
    {
        var model = OpenAiModelSuggestions.IsMainModel(agent.Model) &&
            ProviderPricingDefaults.TryFindPrice(provider.ModelPrices, agent.Model, out _)
            ? agent.Model
            : provider.DefaultModel;
        var configurationJson = ManagedSeedProviderFallbacks.EnsureDefaultReasoningConfigurationJson(agent.ConfigurationJson);
        if (agent.ProviderProfileId == provider.Id &&
            string.Equals(agent.Model, model, StringComparison.Ordinal) &&
            string.Equals(agent.ConfigurationJson, configurationJson, StringComparison.Ordinal))
        {
            return agent;
        }

        return agent with
        {
            ProviderProfileId = provider.Id,
            Model = model,
            ConfigurationJson = configurationJson,
            UpdatedAtUtc = AgentConfigurationVersion.NextRevision(agent.UpdatedAtUtc, updatedAtUtc)
        };
    }

    private static ProviderProfile? SelectManagedSeedOpenAiProvider(
        IReadOnlyList<ProviderProfile> providers)
    {
        return providers.FirstOrDefault(provider =>
                   provider.Kind is ProviderKind.OpenAi or ProviderKind.AzureOpenAi &&
                   provider.Transport == ProviderTransportKind.Responses &&
                   string.Equals(provider.Name, ManagedSeedProviderFallbacks.OpenAiDefaultProviderName, StringComparison.OrdinalIgnoreCase)) ??
               providers.FirstOrDefault(provider =>
                   IsManagedSeedOpenAiProvider(provider) &&
                   provider.Transport == ProviderTransportKind.Responses) ??
               providers.FirstOrDefault(IsManagedSeedOpenAiProvider);
    }

    private static bool RequiresOpenAiAssignmentRepair(
        AgentDefinition agent,
        IReadOnlyDictionary<Guid, ProviderProfile> providersById)
    {
        if (ManagedSeedProviderFallbacks.HasProviderRepairFallbackOverride(agent) ||
            !ManagedSeedProviderFallbacks.IsManagedSeedAgent(agent) &&
            !IsCrmHrRuntimeAgent(agent))
        {
            return false;
        }

        if (!agent.ProviderProfileId.HasValue ||
            !providersById.TryGetValue(agent.ProviderProfileId.Value, out var provider))
        {
            return true;
        }

        return IsManagedSeedOpenAiProvider(provider) ||
               ManagedSeedProviderFallbacks.IsGeneratedManagedSeedFallbackProvider(provider);
    }

    private static bool IsCrmHrRuntimeAgent(
        AgentDefinition agent)
    {
        return !agent.IsTemplate &&
               (agent.TemplateKey.StartsWith(CrmHrRuntimeAgentTemplateKeyPrefix, StringComparison.OrdinalIgnoreCase) ||
                AgentFrameworkCrmHrMetadata.ResolvePartyId(agent.ConfigurationJson, agent.Tags).HasValue);
    }

    private static bool IsManagedSeedOpenAiProvider(
        ProviderProfile provider)
    {
        return provider.Kind is ProviderKind.OpenAi or ProviderKind.AzureOpenAi &&
               ManagedSeedOpenAiProviderNames.Contains(provider.Name);
    }

    private IReadOnlyList<string> GetLegacyOrganizationScopeKeys()
    {
        var currentScope = workspaceFactory.GetOrganizationScope();
        var organizationRoot = Path.Combine(
            workspaceFactory.GetWorkspaceRoot(),
            "data",
            "scopes",
            "organization");
        if (!Directory.Exists(organizationRoot))
        {
            return [];
        }

        return Directory.GetDirectories(organizationRoot)
            .Select(Path.GetFileName)
            .Where(scopeKey => !string.IsNullOrWhiteSpace(scopeKey))
            .Where(scopeKey => !string.Equals(scopeKey, currentScope.Key, StringComparison.Ordinal))
            .Where(scopeKey => LegacyOrganizationScopeExists(organizationRoot, scopeKey!))
            .Cast<string>()
            .OrderBy(scopeKey => scopeKey, StringComparer.Ordinal)
            .ToList();
    }

    private static bool LegacyOrganizationScopeExists(
        string organizationRoot,
        string scopeKey)
    {
        var scopeRoot = Path.Combine(organizationRoot, scopeKey);
        return File.Exists(Path.Combine(scopeRoot, "workspace.json")) ||
               File.Exists(Path.Combine(scopeRoot, "workspace.index.json")) ||
               File.Exists(Path.Combine(scopeRoot, "workspace.execution.json")) ||
               Directory.Exists(Path.Combine(scopeRoot, "execution"));
    }

    private async Task<Dictionary<Guid, Guid>> EnsureProvidersAsync(
        IAgentFrameworkWorkspaceService currentWorkspace,
        List<ProviderProfile> currentProviders,
        IReadOnlyList<ProviderProfile> legacyProviders,
        IReadOnlyList<AgentDefinition> agentsToImport,
        CancellationToken cancellationToken)
    {
        var providerIds = agentsToImport
            .Where(agent => agent.ProviderProfileId.HasValue)
            .Select(agent => agent.ProviderProfileId!.Value)
            .Distinct()
            .ToList();
        var providerIdMap = new Dictionary<Guid, Guid>();

        foreach (var providerId in providerIds)
        {
            var legacyProvider = legacyProviders.FirstOrDefault(item => item.Id == providerId);
            if (legacyProvider is null)
            {
                continue;
            }

            var currentProvider = currentProviders.FirstOrDefault(item => item.Id == legacyProvider.Id)
                ?? currentProviders.FirstOrDefault(item =>
                    string.Equals(
                        providerProfileService.GetIdentityKey(item),
                        providerProfileService.GetIdentityKey(legacyProvider),
                        StringComparison.Ordinal));
            if (currentProvider is null)
            {
                var editor = ProviderProfileEditorModel.FromDefinition(legacyProvider);
                editor.Id = null;
                editor.ExpectedConcurrencyToken = null;
                var importedProviderId = await currentWorkspace.SaveProviderAsync(
                    editor,
                    cancellationToken);
                currentProvider = (await currentWorkspace.ListProvidersAsync(cancellationToken))
                    .First(item => item.Id == importedProviderId);
                currentProviders.RemoveAll(item => item.Id == currentProvider.Id);
                currentProviders.Add(currentProvider);
            }

            providerIdMap[providerId] = currentProvider.Id;
        }

        return providerIdMap;
    }

    private async Task<Dictionary<Guid, Guid>> EnsureCapabilitiesAsync(
        IAgentFrameworkWorkspaceService currentWorkspace,
        List<CapabilityCatalogItem> currentCapabilities,
        IReadOnlyList<CapabilityCatalogItem> legacyCapabilities,
        IReadOnlyList<AgentDefinition> agentsToImport,
        CancellationToken cancellationToken)
    {
        var capabilityIds = agentsToImport
            .SelectMany(agent => agent.Capabilities.Select(capability => capability.CapabilityId))
            .Distinct()
            .ToList();
        var capabilityIdMap = new Dictionary<Guid, Guid>();

        foreach (var capabilityId in capabilityIds)
        {
            var legacyCapability = legacyCapabilities.FirstOrDefault(item => item.Id == capabilityId);
            if (legacyCapability is null)
            {
                continue;
            }

            if (LegacyMemoryCapabilityPolicy.IsRetired(legacyCapability.Kind))
            {
                continue;
            }

            var currentCapability = currentCapabilities.FirstOrDefault(item => item.Id == legacyCapability.Id)
                ?? currentCapabilities.FirstOrDefault(item =>
                    string.Equals(
                        BuildCapabilityIdentity(item),
                        BuildCapabilityIdentity(legacyCapability),
                        StringComparison.Ordinal));
            if (currentCapability is null)
            {
                if (legacyCapability.IsBuiltIn) {
                    throw new InvalidOperationException("An installed legacy capability must be provisioned by its current catalog owner before importing its agent.");
                }
                var editor = CapabilityEditorModel.FromDefinition(legacyCapability);
                editor.Id = null;
                editor.ExpectedFingerprint = null;
                var importedCapabilityId = await currentWorkspace.SaveCapabilityAsync(
                    editor,
                    cancellationToken);
                currentCapability = (await currentWorkspace.ListCapabilitiesAsync(cancellationToken))
                    .First(item => item.Id == importedCapabilityId);
                currentCapabilities.RemoveAll(item => item.Id == currentCapability.Id);
                currentCapabilities.Add(currentCapability);
            }

            capabilityIdMap[capabilityId] = currentCapability.Id;
        }

        return capabilityIdMap;
    }

    private static bool CurrentWorkspaceAlreadyOwnsProjectedAgents(
        IReadOnlyList<AgentDefinition> currentAgents,
        IReadOnlyList<Guid> aiPartyIds,
        IReadOnlyList<AiTechnicalBindingReference> boundBindings)
    {
        if (aiPartyIds.Count == 0)
        {
            return true;
        }

        if (currentAgents.Count == 0)
        {
            return false;
        }

        var currentAgentIds = currentAgents
            .Select(item => item.Id)
            .ToHashSet();
        var coveredPartyIds = currentAgents
            .Select(agent => AgentFrameworkCrmHrMetadata.ResolvePartyId(agent.ConfigurationJson, agent.Tags))
            .Where(item => item.HasValue)
            .Select(item => item!.Value)
            .ToHashSet();

        foreach (var binding in boundBindings)
        {
            if (currentAgentIds.Contains(binding.TechnicalAgentId)) {
                coveredPartyIds.Add(binding.PartyId);
            }
        }

        return aiPartyIds.All(coveredPartyIds.Contains);
    }

    private static bool ShouldImportAgent(
        AgentDefinition agent,
        IReadOnlySet<Guid> aiPartyIds,
        IReadOnlySet<Guid> boundTechnicalAgentIds)
    {
        if (boundTechnicalAgentIds.Contains(agent.Id))
        {
            return true;
        }

        var partyId = AgentFrameworkCrmHrMetadata.ResolvePartyId(agent.ConfigurationJson, agent.Tags);
        return partyId.HasValue && aiPartyIds.Contains(partyId.Value);
    }

    private static AgentDefinition? FindMatchingCurrentAgent(
        IReadOnlyList<AgentDefinition> currentAgents,
        AgentDefinition candidate)
    {
        var candidatePartyId = AgentFrameworkCrmHrMetadata.ResolvePartyId(candidate.ConfigurationJson, candidate.Tags);
        return currentAgents.FirstOrDefault(agent =>
        {
            if (agent.Id == candidate.Id)
            {
                return true;
            }

            if (!candidatePartyId.HasValue)
            {
                return false;
            }

            var currentPartyId = AgentFrameworkCrmHrMetadata.ResolvePartyId(agent.ConfigurationJson, agent.Tags);
            return currentPartyId == candidatePartyId.Value;
        });
    }

    private static string BuildCapabilityIdentity(
        CapabilityCatalogItem capability)
    {
        return $"{capability.Kind}:{NormalizeComparableKey(capability.Key)}";
    }

    private static string NormalizeComparableKey(
        string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var builder = new System.Text.StringBuilder(value.Length);
        var pendingSeparator = false;
        foreach (var character in value.Trim())
        {
            if (char.IsLetterOrDigit(character))
            {
                if (pendingSeparator && builder.Length > 0)
                {
                    builder.Append('-');
                }

                builder.Append(char.ToLowerInvariant(character));
                pendingSeparator = false;
                continue;
            }

            if (builder.Length > 0)
            {
                pendingSeparator = true;
            }
        }

        return builder.ToString();
    }
}
