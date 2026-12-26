using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Op = CanDoItAll.AgentFramework.Models.AgentProviderOperationKind;

namespace CanDoItAll.AgentFramework.Models;

public sealed record InferenceService(Op Operation, string[] Models, string DefaultModel, string[]? Voices = null);

public sealed record InferenceServiceConfiguration(int Version, InferenceService[] Services);

public static class InferenceServices {
    public const string PropertyName = "inferenceServices";
    public const int Version = 1;
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) {
        PropertyNameCaseInsensitive = false,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter<Op>(JsonNamingPolicy.CamelCase, allowIntegerValues: false) }
    };

    public static bool IsSpeech(Op op) => op is Op.SynthesizeSpeech or Op.SynthesizeRealtimeSpeech;
    public static bool IsVoice(Op op) => IsSpeech(op) || op is Op.TranscribeSpeech or Op.TranscribeRealtimeSpeech;
    public static bool IsInference(Op op) => IsVoice(op) || op is Op.CompleteChat or Op.AnalyzeImage or Op.GenerateImage or Op.EditImage or Op.Decide;

    public static InferenceServiceConfiguration? Read(string configurationJson) {
        if (string.IsNullOrWhiteSpace(configurationJson) ||
            !configurationJson.Contains(PropertyName, StringComparison.Ordinal) && !configurationJson.Contains("\\u", StringComparison.Ordinal)) {
            return null;
        }
        using var document = JsonDocument.Parse(configurationJson, new JsonDocumentOptions { AllowDuplicateProperties = false });
        if (document.RootElement.ValueKind != JsonValueKind.Object) {
            throw new JsonException("Provider configuration must be an object.");
        }
        if (!document.RootElement.TryGetProperty(PropertyName, out var section)) {
            return null;
        }
        var config = section.Deserialize<InferenceServiceConfiguration>(Options);
        if (config is not { Version: Version, Services: { Length: <= 16 } } ||
            config.Services.Any(service => service is null || !IsInference(service.Operation) ||
                !ValidNames(service.Models) || service.Models.Length == 0 ||
                !service.Models.Contains(service.DefaultModel, StringComparer.Ordinal) ||
                service.Voices is not null && (!IsSpeech(service.Operation) || !ValidNames(service.Voices))) ||
            config.Services.DistinctBy(service => service.Operation).Count() != config.Services.Length) {
            throw new JsonException("Invalid inference services. Check the version, models, defaults and voices.");
        }
        return config;
    }

    private static bool ValidNames(string[]? names) =>
        names is { Length: <= 512 } && names.All(DecisionModelPolicy.ValidModel) && names.Distinct(StringComparer.Ordinal).Count() == names.Length;

    public static string Write(string configurationJson, InferenceServiceConfiguration configuration) {
        var root = string.IsNullOrWhiteSpace(configurationJson) ? new JsonObject() :
            JsonNode.Parse(configurationJson, documentOptions: new JsonDocumentOptions { AllowDuplicateProperties = false })?.AsObject()
            ?? throw new JsonException("Provider configuration must be an object.");
        root[ProviderProfileMetadataPropertyNames.PreserveModelCatalog] = true;
        root[PropertyName] = JsonSerializer.SerializeToNode(configuration, Options);
        var result = root.ToJsonString();
        Read(result);
        return result;
    }

    public static bool CanConfigure(ProviderKind kind, Op operation, bool publicOpenAi) => kind switch {
        ProviderKind.OpenAi => operation switch {
            Op.TranscribeRealtimeSpeech or Op.SynthesizeRealtimeSpeech => publicOpenAi,
            Op.CompleteChat or Op.AnalyzeImage or Op.GenerateImage or Op.EditImage or Op.TranscribeSpeech or Op.SynthesizeSpeech => true,
            _ => false
        },
        ProviderKind.AzureOpenAi or ProviderKind.Ollama => operation is Op.CompleteChat or Op.AnalyzeImage,
        ProviderKind.ComfyUi => operation == Op.GenerateImage,
        _ => false
    };

    public static void Validate(ProviderProfile provider) {
        var configuration = Read(provider.ConfigurationJson);
        if (configuration is null || provider.IsSourceManaged) {
            return;
        }
        foreach (var service in configuration.Services) {
            if (!CanConfigure(provider.Kind, service.Operation, ProviderLifecycleRules.IsPublicOpenAi(provider))) {
                throw new InvalidOperationException($"This connection does not support {service.Operation}.");
            }
            if (service.Operation is Op.CompleteChat or Op.AnalyzeImage &&
                service.Models.Any(id => !DecisionModelPolicy.SupportsChat(DecisionModelPolicy.Read(provider.ConfigurationJson), id))) {
                throw new InvalidOperationException("A decision-only model cannot be used for chat or vision.");
            }
            if (service.Operation == Op.TranscribeRealtimeSpeech && service.Models.Any(model => model != AgentVoiceDefaults.OpenAiLiveTranscriptionModel) ||
                service.Operation == Op.SynthesizeRealtimeSpeech && service.Models.Any(model => model != AgentVoiceDefaults.OpenAiRealtimeSpeechModel)) {
                throw new InvalidOperationException("Select a model supported by the installed Realtime driver.");
            }
            if (service.Operation == Op.CompleteChat && service.DefaultModel != provider.DefaultModel) {
                throw new InvalidOperationException("Choose the configured chat default in the list of enabled chat models.");
            }
            if (provider.Kind == ProviderKind.ComfyUi && (service.Models.Length != 1 || service.DefaultModel != provider.DefaultModel)) {
                throw new InvalidOperationException("A ComfyUI connection uses the model configured in its workflow.");
            }
        }
    }

    public static bool Supports(ProviderProfile profile, Op operation) {
        if (!profile.IsEnabled || profile.IsSourceManaged && IsVoice(operation) && profile.SharedMedia is null ||
            profile.IsSourceManaged && operation == Op.Decide &&
            profile.SharedMedia?.DecisionProtocol is not (DecisionProtocol.Ollama or DecisionProtocol.OpenAI)) {
            return false;
        }
        var config = Read(profile.ConfigurationJson);
        if (operation == Op.Decide && !profile.IsSourceManaged) {
            return DecisionModelPolicy.Effective(profile).Any();
        }
        if (config is not null) {
            return config.Services.Any(service => service.Operation == operation) &&
                (profile.IsSourceManaged || CanConfigure(profile.Kind, operation, ProviderLifecycleRules.IsPublicOpenAi(profile)));
        }
        if (IsVoice(operation)) {
            return ProviderAudioCapabilityPolicy.LegacyAvailable(profile, operation);
        }
        return operation switch {
            Op.CompleteChat => profile.Purpose == ProviderProfilePurpose.Chat,
            Op.AnalyzeImage => profile.Purpose == ProviderProfilePurpose.Chat && profile.FeatureConstraints?.AllowsVision != false,
            Op.GenerateImage => profile.Purpose == ProviderProfilePurpose.ImageGeneration,
            Op.EditImage => profile.Purpose == ProviderProfilePurpose.ImageGeneration && profile.Kind == ProviderKind.OpenAi && !profile.IsSourceManaged,
            _ => false
        };
    }

    public static string DefaultModel(ProviderProfile profile, Op operation) {
        if (!Supports(profile, operation)) {
            return string.Empty;
        }
        if (Find(profile, operation) is { } service) {
            return service.DefaultModel;
        }
        if (!IsVoice(operation)) {
            return operation == Op.Decide ? string.Empty : profile.DefaultModel;
        }
        if (profile.Kind != ProviderKind.VoiceHttp) {
            return string.Empty;
        }
        var voice = VoiceHttpConfiguration.Read(profile);
        return (IsSpeech(operation) ? voice.SpeechModel : voice.TranscriptionModel) ?? string.Empty;
    }

    public static IReadOnlyList<string> Models(ProviderProfile profile, Op operation) {
        if (!Supports(profile, operation)) {
            return [];
        }
        if (Find(profile, operation) is { } configured) {
            return configured.Models.Where(model => profile.ModelSelectionConstraint?.Allows(model) != false &&
                HasCompatibleVoice(profile, configured, model)).ToArray();
        }
        if (operation == Op.Decide) {
            return DecisionModelPolicy.Effective(profile).Select(x => x.Model).Distinct(StringComparer.Ordinal).ToArray();
        }
        var model = DefaultModel(profile, operation);
        if (IsVoice(operation)) {
            return model.Length == 0 ? [] : [model];
        }
        return new[] { model }.Concat(profile.SuggestedModels).Where(id => !string.IsNullOrWhiteSpace(id) &&
            profile.ModelSelectionConstraint?.Allows(id) != false &&
            (operation is not (Op.CompleteChat or Op.AnalyzeImage) || DecisionModelPolicy.SupportsChat(profile, id)))
            .Distinct(StringComparer.Ordinal).ToArray();
    }

    public static IReadOnlyList<string> Voices(ProviderProfile profile, Op operation, string model) {
        if (!IsSpeech(operation) || !Allows(profile, operation, model)) {
            return [];
        }
        if (profile.Kind == ProviderKind.VoiceHttp) {
            return VoiceHttpConfiguration.Read(profile).Voices;
        }
        var published = Find(profile, operation)?.Voices;
        if (profile.IsSourceManaged || profile.Kind != ProviderKind.OpenAi) {
            return published ?? [];
        }
        return OpenAiVoices(operation, model, published);
    }

    public static IReadOnlyList<string> OpenAiVoices(Op operation, string model, IReadOnlyList<string>? published) {
        if (!IsSpeech(operation)) {
            return [];
        }
        var supported = operation == Op.SynthesizeRealtimeSpeech
            ? AgentVoiceDefaults.OpenAiRealtimeVoiceIds : AgentVoiceDefaults.OpenAiSpeechVoices(model);
        return published is null ? supported : published.Intersect(supported, StringComparer.Ordinal).ToArray();
    }

    public static bool Allows(ProviderProfile profile, Op operation, string model) {
        if (!Supports(profile, operation) || !DecisionModelPolicy.ValidModel(model) ||
            profile.ModelSelectionConstraint?.Allows(model) == false ||
            profile.IsSourceManaged && profile.ModelSelectionConstraint is null) {
            return false;
        }
        if (operation == Op.Decide && !profile.IsSourceManaged) {
            return DecisionModelPolicy.Effective(profile).Any(binding => binding.Model == model);
        }
        if (Find(profile, operation) is { } service) {
            return service.Models.Contains(model, StringComparer.Ordinal) && HasCompatibleVoice(profile, service, model);
        }
        return profile.Kind != ProviderKind.VoiceHttp || model == DefaultModel(profile, operation);
    }

    public static void EnsureAllowed(ProviderProfile profile, Op operation, string model) {
        ProviderModelSelectionPolicy.EnsureAllowed(profile, model);
        if (Read(profile.ConfigurationJson) is not null && IsInference(operation) && !Allows(profile, operation, model)) {
            throw new ProviderModelSelectionException(profile.Id, model);
        }
    }

    private static bool HasCompatibleVoice(ProviderProfile profile, InferenceService service, string model) =>
        profile.Kind != ProviderKind.OpenAi || !IsSpeech(service.Operation) ||
        (profile.IsSourceManaged ? service.Voices is { Length: > 0 } : OpenAiVoices(service.Operation, model, service.Voices).Count > 0);

    private static InferenceService? Find(ProviderProfile profile, Op operation) =>
        Read(profile.ConfigurationJson)?.Services.SingleOrDefault(service => service.Operation == operation);
}
