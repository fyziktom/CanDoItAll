using System.Text.Json;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.SharedProviders.Abstractions;

namespace CanDoItAll.Modules.AgentFramework.ProviderManagement;

using AgentFrameworkProviderProfile = CanDoItAll.AgentFramework.Models.ProviderProfile;

internal sealed class SharedProviderProfileMapper
{
    public AgentFrameworkProviderProfile Map(
        SharedProviderRuntimeProfileMaterializationResult materialization,
        ProviderInitializationOptions? settings = null)
    {
        ArgumentNullException.ThrowIfNull(materialization);
        var provider = materialization.Profile
            ?? throw new InvalidOperationException(
                "A shared-provider runtime profile cannot be projected from an invalid source graph.");
        var timeoutSeconds = settings?.ImportedInferenceTimeoutSeconds ?? Math.Max(5, provider.TimeoutSeconds);
        var configurationJson = provider.Media is { } approval
            ? JsonSerializer.Serialize(new { timeoutSeconds, sharedMediaRevision = approval.Publication.Revision })
            : JsonSerializer.Serialize(new { timeoutSeconds });
        var models = provider.Media is { } media && !provider.MediaOnly
            ? provider.Models.Concat(media.Models()).ToArray() : provider.Models;
        var allowedModels = models.Select(model => model.Id.Value).ToArray();
        var legacyModels = provider.Models.Select(model => model.Id.Value).ToArray();
        var visionModels = provider.Models.Where(model => model.Capabilities.Contains(SharedProviderCapability.VisionInput))
            .Select(model => model.Id.Value).ToArray();
        if (provider.Media is not null || visionModels.Length > 0) {
            var defaultModel = provider.DefaultModelId.Value;
            var services = provider.Media?.Enabled.Select(service => new InferenceService(
                service.Operation.ToOperation(), service.Models, service.DefaultModel,
                InferenceServices.IsSpeech(service.Operation.ToOperation()) ? service.Voices : null)).ToList() ?? [];
            if (!provider.MediaOnly && provider.Purpose == ProviderProfilePurpose.Chat) {
                services.Add(new(AgentProviderOperationKind.CompleteChat, legacyModels, defaultModel));
                if (visionModels.Length > 0) {
                    var visionDefault = visionModels.Contains(defaultModel, StringComparer.Ordinal) ? defaultModel : visionModels[0];
                    services.Add(new(AgentProviderOperationKind.AnalyzeImage, visionModels, visionDefault));
                }
            }
            if (!provider.MediaOnly && provider.Purpose == ProviderProfilePurpose.ImageGeneration &&
                services.All(service => service.Operation != AgentProviderOperationKind.GenerateImage)) {
                services.Add(new(AgentProviderOperationKind.GenerateImage, legacyModels, defaultModel));
            }
            configurationJson = InferenceServices.Write(configurationJson, new(InferenceServices.Version, [.. services]));
        }
        return new AgentFrameworkProviderProfile(
            provider.ProviderProfileId,
            provider.Name,
            provider.Kind,
            provider.BaseUri.AbsoluteUri,
            ProviderMetadata.CreateSecretReference(
                provider.SourceTokenSecretReferenceId),
            provider.DefaultModelId.Value,
            provider.Transport,
            materialization.IsAvailable,
            provider.SupportsStreaming,
            provider.SupportsTools,
            provider.PreferFrameworkManagedChatHistory,
            provider.SupportsBackgroundResponses,
            configurationJson,
            "Source-managed CanDoItAll shared provider.",
            materialization.Availability.ToString(),
            null,
            provider.Models.Where(model => model.IsSuggested).Select(model => model.Id.Value).ToArray(),
            provider.Purpose)
        {
            ConnectorPluginKey = provider.ConnectorPluginKey,
            SharedMedia = provider.Media is { } binding ? new(binding.Publication.Revision,
                binding.Enabled.SelectMany(service => service.Models).ToArray(),
                !provider.MediaOnly && provider.Purpose == ProviderProfilePurpose.ImageGeneration) {
                    DecisionProtocol = binding.Enabled.Any(service => service.Operation == SharedMediaOperation.Decide)
                        ? binding.Publication.DecisionProtocol : null
                } : null,
            CredentialBinding = new ProviderCredentialBinding(
                provider.SourceTokenSecretReferenceId,
                ProviderCredentialPurpose.SourceAccessToken,
                ProviderCredentialConsumerKind.Source,
                provider.SourceId),
            NetworkAccessPolicy = provider.NetworkPolicy switch
            {
                SharedProviderSourceNetworkPolicy.PublicOnly =>
                    ProviderNetworkAccessPolicy.PublicOnly,
                SharedProviderSourceNetworkPolicy.AllowPrivateNetwork =>
                    ProviderNetworkAccessPolicy.AllowPrivateNetwork,
                _ => throw new InvalidOperationException(
                    "The shared-provider source network policy is invalid.")
            },
            FeatureConstraints = new ProviderFeatureConstraints(
                provider.SupportsStructuredOutput,
                provider.SupportsVision,
                AllowsNativeTools: false,
                AllowsHostedMcp: false,
                AllowsServiceManagedHistory: false,
                AllowsCompaction: false,
                AllowsParallelFunctionTools: provider.SupportsParallelTools),
            ModelSelectionConstraint =
                new ProviderModelSelectionConstraint(allowedModels),
            IsPrivateProvider = provider.IsPrivateProvider,
            ModelThinkingEffortCapabilities = Array.AsReadOnly(provider.Models
                .Where(model => model.Thinking is not null)
                .Select(model => SharedProviderThinkingCapabilityMapper.ToRuntime(model.Id.Value, model.Thinking!)).ToArray()),
            ModelCatalog = Array.AsReadOnly(models
                .Select(model => new ProviderModelDisplayMetadata(model.Id.Value, model.DisplayName)).ToArray()),
            ModelPrices = Array.AsReadOnly(provider.Models
                .Where(model => model.Price is not null)
                .Select(model => SharedProviderPriceMapper.ToRuntime(model.Id.Value, model.Price!)).ToArray()),
            Tags = provider.Tags
        };
    }
}
