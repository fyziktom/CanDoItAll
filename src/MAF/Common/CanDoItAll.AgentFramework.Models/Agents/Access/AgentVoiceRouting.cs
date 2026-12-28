using System.ComponentModel;
using System.Text.Json.Serialization;

namespace CanDoItAll.AgentFramework.Models;

[Description("Per-agent voice selections. Each omitted route inherits its workspace setting. An explicitly disabled route stays off.")]
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AgentVoiceRouting {
    [Description("Agent routing format. The supported version is 1.")]
    public int SchemaVersion { get; init; } = 1;

    [Description("Microphone route. HTTP accepts a completed recording, Realtime streams while recording.")]
    public AgentVoiceRoute? Microphone { get; init; }

    [Description("Send completed microphone transcripts automatically when safe. False keeps a draft for review. Omit or use null to inherit the workspace setting.")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? AutoSendRecording { get; init; }

    [Description("Uploaded recordings. This must use an HTTP transcription service.")]
    public AgentVoiceRoute? Files { get; init; }

    [Description("Speech synthesis route for reading replies aloud.")]
    public AgentVoiceRoute? Speech { get; init; }

    public void Validate() {
        if (SchemaVersion != 1) {
            throw new InvalidOperationException("Unsupported agent voice routing version.");
        }
        Microphone?.Validate(false);
        Files?.Validate(false);
        Speech?.Validate(true);
        if (Files?.DriverKind == AgentVoiceDriverKind.OpenAiRealtime) {
            throw new InvalidOperationException("Uploaded recordings require HTTP transcription.");
        }
    }

    public IEnumerable<(AgentVoiceRoute Route, AgentProviderOperationKind Operation)> Selections() {
        if (Microphone is { IsEnabled: true } microphone) {
            yield return (microphone, microphone.Operation(false));
        }
        if (Files is { IsEnabled: true } files) {
            yield return (files, files.Operation(false));
        }
        if (Speech is { IsEnabled: true } speech) {
            yield return (speech, speech.Operation(true));
        }
    }
}

[Description("One agent voice route. Disabled routes block workspace inheritance. Enabled routes require an allowed service.")]
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AgentVoiceRoute {
    [Description("True to use this service. False disables the operation for this agent.")]
    [JsonRequired]
    public bool IsEnabled { get; init; }

    [Description("Identity of the active provider profile. Required when enabled.")]
    public Guid? ProviderProfileId { get; init; }

    [Description("Protocol used by this provider for this operation.")]
    public AgentVoiceDriverKind DriverKind { get; init; }

    [Description("Exact approved model ID. An empty value tracks the service default.")]
    public string Model { get; init; } = string.Empty;

    [Description("Speaker for synthesis only. Empty when the server chooses the voice.")]
    public string VoiceId { get; init; } = string.Empty;

    [Description("Optional language of the transcription, for example cs. Leave empty for automatic detection.")]
    public string Language { get; init; } = string.Empty;

    public AgentProviderOperationKind Operation(bool speech) => (speech, DriverKind == AgentVoiceDriverKind.OpenAiRealtime) switch {
        (false, false) => AgentProviderOperationKind.TranscribeSpeech,
        (false, true) => AgentProviderOperationKind.TranscribeRealtimeSpeech,
        (true, false) => AgentProviderOperationKind.SynthesizeSpeech,
        (true, true) => AgentProviderOperationKind.SynthesizeRealtimeSpeech
    };

    internal void Validate(bool speech) {
        if (!Enum.IsDefined(DriverKind) || IsEnabled && ProviderProfileId is null || ProviderProfileId == Guid.Empty ||
            !Valid(Model, 256) || !Valid(VoiceId, 120) || !Valid(Language, 32) ||
            Language.Any(character => !char.IsAsciiLetterOrDigit(character) && character != '-') ||
            (speech ? Language.Length != 0 : VoiceId.Length != 0)) {
            throw new InvalidOperationException("Choose a valid voice provider, model, language and speaker in Voice.");
        }

        static bool Valid(string? value, int limit) =>
            value is not null && value.Length <= limit && value == value.Trim() && !value.Any(char.IsControl);
    }

    public string ResolveModel(ProviderProfile provider, AgentProviderOperationKind operation) {
        var model = Model.Length == 0 ? InferenceServices.DefaultModel(provider, operation) : Model;
        if (!IsEnabled || !provider.IsEnabled || provider.Id != ProviderProfileId || model.Length == 0 ||
            !ProviderAudioCapabilityPolicy.IsAvailable(provider, operation) ||
            !InferenceServices.Allows(provider, operation, model) ||
            (DriverKind == AgentVoiceDriverKind.VoiceHttp) != (provider.Kind == ProviderKind.VoiceHttp)) {
            throw new InvalidOperationException("This voice service or model is unavailable. Review the Voice tab.");
        }
        if (operation is AgentProviderOperationKind.SynthesizeSpeech or AgentProviderOperationKind.SynthesizeRealtimeSpeech) {
            var voices = InferenceServices.Voices(provider, operation, model);
            if (voices.Count == 0 ? VoiceId.Length != 0 : !voices.Contains(VoiceId, StringComparer.Ordinal)) {
                throw new InvalidOperationException("Choose a supported speaker in Voice.");
            }
        }
        return model;
    }
}
