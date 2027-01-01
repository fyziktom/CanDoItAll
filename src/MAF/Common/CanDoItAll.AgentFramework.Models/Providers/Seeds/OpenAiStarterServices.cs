using Op = CanDoItAll.AgentFramework.Models.AgentProviderOperationKind;

namespace CanDoItAll.AgentFramework.Models;

public static class OpenAiStarterServices {
    public static string? RecommendChat(IReadOnlyList<string> listed) =>
        ManagedSeedProviderFallbacks.OpenAiSuggestedModels.FirstOrDefault(id =>
            listed.Contains(id, StringComparer.Ordinal) &&
            OpenAiModelIds.SupportsChatTransport(id, ProviderTransportKind.Responses) &&
            ProviderLifecycleRules.FindPublic(Op.CompleteChat, id) is null);

    public static string Configure(string configuration, string endpoint, string chatModel,
        IReadOnlyCollection<string>? accountModels = null) {
        if (!ProviderLifecycleRules.IsPublicEndpoint(endpoint) || string.IsNullOrWhiteSpace(endpoint)) {
            return configuration;
        }
        var listed = accountModels?.ToHashSet(StringComparer.Ordinal);
        bool Available(Op op, string id) => (listed is null || listed.Contains(id)) &&
            ProviderLifecycleRules.FindPublic(op, id) is null;

        var chat = ManagedSeedProviderFallbacks.OpenAiSuggestedModels
            .Where(id => Available(Op.CompleteChat, id))
            .Prepend(chatModel).Distinct(StringComparer.Ordinal).ToArray();
        var services = new List<InferenceService> {
            new(Op.CompleteChat, chat, chatModel),
            new(Op.AnalyzeImage, chat, chatModel)
        };
        Add(Op.GenerateImage, OpenAiModelIds.ImageModels);
        Add(Op.EditImage, OpenAiModelIds.ImageModels);
        Add(Op.TranscribeSpeech, [AgentVoiceDefaults.OpenAiTranscriptionModel]);
        Add(Op.TranscribeRealtimeSpeech, [AgentVoiceDefaults.OpenAiLiveTranscriptionModel]);
        Add(Op.SynthesizeRealtimeSpeech, [AgentVoiceDefaults.OpenAiRealtimeSpeechModel]);
        if (Available(Op.Decide, OpenAiModelIds.Gpt6Luna)) {
            configuration = DecisionModelPolicy.Write(configuration,
                [new(OpenAiModelIds.Gpt6Luna, DecisionProtocol.OpenAI, endpoint.TrimEnd('/'))]);
        }
        return InferenceServices.Write(configuration, new(InferenceServices.Version, [.. services]));

        void Add(Op operation, IReadOnlyList<string> candidates) {
            var models = candidates.Where(id => Available(operation, id)).ToArray();
            if (models.Length > 0) {
                services.Add(new(operation, models, models[0]));
            }
        }
    }

    public static AgentVoiceSettings? CreateVoiceDefaults(Guid providerId, string configuration) {
        var services = InferenceServices.Read(configuration)?.Services;
        if (services is null || !services.Any(service => InferenceServices.IsVoice(service.Operation))) {
            return null;
        }
        var settings = AgentVoiceSettings.Default;
        ConfigureInput(Op.TranscribeSpeech, settings.SpeechToText);
        ConfigureInput(Op.TranscribeRealtimeSpeech, settings.LiveSpeechToText);
        if (settings.LiveSpeechToText.IsEnabled) {
            settings.MicrophoneMode = AgentVoiceMicrophoneMode.Live;
        }
        if (services.SingleOrDefault(service => service.Operation == Op.SynthesizeRealtimeSpeech) is { } output &&
            InferenceServices.OpenAiVoices(output.Operation, output.DefaultModel, output.Voices).FirstOrDefault() is { } voice) {
            settings.TextToSpeech = new() {
                ProviderProfileId = providerId,
                IsEnabled = true,
                DriverKind = AgentVoiceDriverKind.OpenAiRealtime,
                Model = output.DefaultModel,
                VoiceId = voice,
                ResponseFormat = AgentVoiceDefaults.WaveFormat
            };
        }
        return settings.SpeechToText.IsEnabled || settings.LiveSpeechToText.IsEnabled || settings.TextToSpeech.IsEnabled
            ? settings : null;

        void ConfigureInput(Op operation, AgentSpeechToTextSettings input) {
            if (services.SingleOrDefault(service => service.Operation == operation) is { } route) {
                input.IsEnabled = true;
                input.ProviderProfileId = providerId;
                input.Model = route.DefaultModel;
            }
        }
    }
}
