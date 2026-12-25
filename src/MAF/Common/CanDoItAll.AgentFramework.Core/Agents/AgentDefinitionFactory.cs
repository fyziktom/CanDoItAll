using CanDoItAll.AgentFramework.Models;

namespace CanDoItAll.AgentFramework.Core;

internal static class AgentDefinitionFactory
{
    public static AgentDefinition Create(
        SandboxWorkspaceCatalog catalog,
        AgentEditorModel model,
        Guid id,
        AgentDefinition? existingAgent,
        DateTimeOffset now,
        IProviderProfileService providerProfileService,
        string operationLabel,
        ProviderProfile? decisionProvider = null,
        IReadOnlyDictionary<Guid, ProviderProfile>? voiceProviders = null)
    {
        var normalizedTemplateKey = WorkspaceCatalogIdentityNormalizer.NormalizeTemplateKey(
            model.TemplateKey,
            model.Name);
        EnsureUniqueTemplateKey(catalog.Agents, id, normalizedTemplateKey, operationLabel);

        var originalConfiguration = AgentDecisionDataPolicyMetadata.Preserve(
            existingAgent?.ConfigurationJson, model.ConfigurationJson);
        var configurationJson = AgentProjectStructureAccessMetadata.Write(
            AgentDecisionDataPolicyMetadata.ProjectOrdinaryConfiguration(originalConfiguration),
            model.ProjectStructureAccess);
        configurationJson = AgentProcessAccessMetadata.Write(configurationJson, model.ProcessAccess);
        configurationJson = AgentWorkspaceToolAccessMetadata.Write(configurationJson, model.WorkspaceToolAccess);
        configurationJson = AgentImageGenerationAccessMetadata.Write(configurationJson, model.ImageGenerationAccess);
        var voiceAccess = AgentVoiceAccessMetadata.Normalize(model.VoiceAccess);
        var previousVoice = existingAgent is null
            ? new AgentVoiceAccessSettings()
            : AgentVoiceAccessMetadata.Read(AgentDecisionDataPolicyMetadata.ProjectOrdinaryConfiguration(existingAgent.ConfigurationJson));
        voiceAccess.Routing ??= previousVoice.Routing;
        if (voiceAccess.Routing is { } routing &&
            (routing != previousVoice.Routing || voiceAccess.CanUseVoiceMode && !previousVoice.CanUseVoiceMode)) {
            foreach (var (route, operation) in routing.Selections()) {
                var profile = voiceProviders is null
                    ? catalog.Providers.FirstOrDefault(item => item.Id == route.ProviderProfileId)
                    : voiceProviders.GetValueOrDefault(route.ProviderProfileId!.Value);
                if (profile is null) {
                    throw new InvalidOperationException("A selected voice provider is unavailable. Review the Voice tab.");
                }
                route.ResolveModel(profile, operation);
            }
        }
        configurationJson = AgentVoiceAccessMetadata.Write(configurationJson, voiceAccess);
        configurationJson = AgentMemoryAccessMetadata.Write(configurationJson, model.MemoryAccess);

        var normalizedProviders = catalog.Providers
            .Select(providerProfileService.NormalizeImportedProfile)
            .ToList();
        configurationJson = AgentDecisionToolMetadata.Write(configurationJson, model.DecisionToolAccess,
            decisionProvider is null ? normalizedProviders : [decisionProvider]);
        var selectedProvider = ResolveSelectedProvider(model.ProviderProfileId, normalizedProviders);
        var normalizedModel = NormalizeAgentModelForSave(model.Model);
        var effectiveModel = ResolveEffectiveModel(normalizedModel, selectedProvider);
        var thinkingEffortOverride = ResolveThinkingEffortOverrideForSave(
            model.ThinkingEffortOverride,
            model.IsThinkingEffortOverrideEdited,
            selectedProvider,
            configurationJson);
        EnsureThinkingEffortConfigurationSupported(
            model.ProviderProfileId,
            thinkingEffortOverride,
            selectedProvider,
            effectiveModel);
        EnsureModelSelectionIsValid(
            model.ProviderProfileId,
            normalizedModel,
            selectedProvider);
        configurationJson = AgentThinkingEffortPolicy.WriteAgentOverride(
            configurationJson,
            thinkingEffortOverride);
        configurationJson = AgentManagedSeedCustomizationMetadata.MarkCustomized(configurationJson);
        configurationJson = AgentDecisionDataPolicyMetadata.Preserve(existingAgent?.ConfigurationJson, configurationJson);

        var selectedCapabilityIds = model.SelectedCapabilityIds.ToHashSet();
        if (selectedCapabilityIds.Except(catalog.Capabilities.Select(item => item.Id)).Any()) {
            throw new InvalidOperationException("A selected capability is no longer available. Refresh and review the assignment before saving.");
        }
        var capabilities = catalog.Capabilities
            .Where(item => selectedCapabilityIds.Contains(item.Id))
            .Select(item =>
            {
                var existingCapability = existingAgent?.Capabilities
                    .FirstOrDefault(capability => capability.CapabilityId == item.Id);

                return new AgentCapabilityAssignment(
                    item.Id,
                    item.Key,
                    item.Kind,
                    existingCapability?.ProofStatus ?? item.ProofStatus,
                    existingCapability?.LastVerifiedAtUtc ?? item.LastVerifiedAtUtc,
                    existingCapability?.ProofNotes ?? item.ProofNotes);
            })
            .ToList();

        return new AgentDefinition(
            Id: id,
            Name: model.Name.Trim(),
            RoleTitle: model.RoleTitle.Trim(),
            Summary: model.Summary.Trim(),
            Instructions: model.Instructions.Trim(),
            Status: model.Status,
            ProviderProfileId: model.ProviderProfileId,
            Model: normalizedModel,
            Workload: model.Workload,
            ChatHistoryMode: model.ChatHistoryMode,
            Temperature: model.Temperature,
            RequirePerServiceCallChatHistoryPersistence: model.RequirePerServiceCallChatHistoryPersistence,
            EnableBackgroundResponses: model.EnableBackgroundResponses,
            ConfigurationJson: configurationJson.Trim(),
            IsTemplate: model.IsTemplate,
            TemplateKey: normalizedTemplateKey,
            Permissions: model.Permissions with
            {
                AllowedSecrets = NormalizeAllowedSecretReferences(model.AllowedSecretReferences)
            },
            Capabilities: capabilities,
            Tags: AgentSpecialTags.NormalizeCustom(model.Tags),
            CreatedAtUtc: existingAgent?.CreatedAtUtc ?? now,
            UpdatedAtUtc: AgentConfigurationVersion.NextRevision(existingAgent?.UpdatedAtUtc, now))
        {
            ApiAvailable = model.ApiAvailable,
            SharedTemplate = model.SharedTemplate ?? existingAgent?.SharesRemoteTemplate ?? false,
            AvatarImageUrl = string.IsNullOrWhiteSpace(model.AvatarImageUrl)
                ? null
                : model.AvatarImageUrl.Trim()
        };
    }

    public static void EnsureUniqueTemplateKey(
        IEnumerable<AgentDefinition> agents,
        Guid currentAgentId,
        string templateKey,
        string operationLabel)
    {
        if (agents.Any(item => item.Id != currentAgentId && string.Equals(
                WorkspaceCatalogIdentityNormalizer.GetAgentTemplateIdentity(item), templateKey, StringComparison.Ordinal))) {
            throw new InvalidOperationException($"{operationLabel} requires a unique template key. Choose another key.");
        }
    }

    private static string NormalizeAgentModelForSave(string? model)
        => string.IsNullOrWhiteSpace(model) ? string.Empty : model.Trim();

    private static ProviderProfile? ResolveSelectedProvider(
        Guid? providerProfileId,
        IReadOnlyList<ProviderProfile> providers) {
        if (providerProfileId is not { } selectedId) {
            return null;
        }

        return providers.FirstOrDefault(item => item.Id == selectedId)
            ?? throw new InvalidOperationException(
                $"Agent references missing provider profile '{selectedId}'. Restore that provider or select an available provider before saving.");
    }

    private static string ResolveEffectiveModel(
        string normalizedAgentModel,
        ProviderProfile? selectedProvider)
    {
        return string.IsNullOrWhiteSpace(normalizedAgentModel)
            ? NormalizeAgentModelForSave(selectedProvider?.DefaultModel)
            : normalizedAgentModel;
    }

    private static AgentReasoningEffortLevel? ResolveThinkingEffortOverrideForSave(
        AgentReasoningEffortLevel? editorOverride,
        bool isEditorOverrideEdited,
        ProviderProfile? selectedProvider,
        string configurationJson)
    {
        if (editorOverride is not null ||
            isEditorOverrideEdited ||
            selectedProvider?.Kind != ProviderKind.Ollama)
        {
            return editorOverride;
        }

        return AgentThinkingEffortPolicy.ReadConfiguredEffort(
            configurationJson,
            "agent");
    }

    private static void EnsureThinkingEffortConfigurationSupported(
        Guid? providerProfileId,
        AgentReasoningEffortLevel? thinkingEffortOverride,
        ProviderProfile? selectedProvider,
        string effectiveModel)
    {
        if (thinkingEffortOverride is not { } configuredThinkingEffortOverride)
        {
            if (selectedProvider is not null && !string.IsNullOrWhiteSpace(effectiveModel))
            {
                _ = AgentThinkingEffortPolicy.ResolveProviderDefault(
                    selectedProvider,
                    effectiveModel);
            }

            return;
        }

        var formattedEffort = AgentThinkingEffortPolicy.FormatEffort(configuredThinkingEffortOverride);
        if (!providerProfileId.HasValue)
        {
            throw new InvalidOperationException(
                $"Agent thinking-effort override '{formattedEffort}' requires a selected provider profile.");
        }

        if (selectedProvider is null)
        {
            throw new InvalidOperationException(
                $"Agent thinking-effort override '{formattedEffort}' references missing provider profile '{providerProfileId.Value}'.");
        }

        if (string.IsNullOrWhiteSpace(effectiveModel))
        {
            throw new InvalidOperationException(
                $"Agent thinking-effort override '{formattedEffort}' requires a selected model for provider '{selectedProvider.Name}'.");
        }

        AgentThinkingEffortPolicy.EnsureOverrideSupported(
            selectedProvider,
            effectiveModel,
            configuredThinkingEffortOverride);
    }

    private static void EnsureModelSelectionIsValid(
        Guid? providerProfileId,
        string normalizedModel,
        ProviderProfile? selectedProvider) {
        if (selectedProvider is { IsSourceManaged: true }) {
            ProviderModelSelectionPolicy.EnsureAllowed(
                selectedProvider,
                ResolveEffectiveModel(normalizedModel, selectedProvider));
            return;
        }

        if (!providerProfileId.HasValue || string.IsNullOrWhiteSpace(normalizedModel))
        {
            return;
        }

        if (selectedProvider is null ||
            ProviderModelSelectionPolicy.CanPinLocalAgentModel(selectedProvider, normalizedModel))
        {
            return;
        }

        throw new InvalidOperationException(
            $"Agent model override '{normalizedModel}' for provider '{selectedProvider.Name}' requires a model price row on the provider profile.");
    }

    private static IReadOnlyList<AgentAllowedSecretReference> NormalizeAllowedSecretReferences(
        IEnumerable<AgentAllowedSecretReference> references)
    {
        return references
            .Where(item => item.SecretId != Guid.Empty)
            .GroupBy(item => item.SecretId)
            .Select(group =>
            {
                var item = group.Last();
                return new AgentAllowedSecretReference(
                    item.SecretId,
                    item.NameSnapshot.Trim(),
                    string.IsNullOrWhiteSpace(item.Purpose)
                        ? AgentSecretPurposes.GeneralAgentRequest
                        : item.Purpose.Trim());
            })
            .OrderBy(item => item.NameSnapshot, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.SecretId)
            .ToList();
    }
}
