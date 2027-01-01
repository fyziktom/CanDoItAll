using System.Collections.Immutable;
using CanDoItAll.AgentFramework.Models;

namespace CanDoItAll.AgentFramework.UI.Settings;

public sealed record VoiceSettingsValues {
    public DateTimeOffset? UpdatedAtUtc { get; init; }
    public AgentVoiceMicrophoneMode MicrophoneMode { get; init; }
    public bool AutoSendRecording { get; init; }
    public bool LiveEnabled { get; init; }
    public Guid? LiveProviderId { get; init; }
    public string LiveModel { get; init; } = AgentVoiceDefaults.OpenAiLiveTranscriptionModel;
    public string LiveLanguage { get; init; } = "";
    public bool SpeechEnabled { get; init; }
    public AgentVoiceDriverKind SpeechDriver { get; init; }
    public Guid? SpeechProviderId { get; init; }
    public string SpeechModel { get; init; } = AgentVoiceDefaults.OpenAiTranscriptionModel;
    public string Language { get; init; } = "";
    public string Prompt { get; init; } = "";
    public bool SynthesisEnabled { get; init; }
    public AgentVoiceDriverKind SynthesisDriver { get; init; } = AgentVoiceDriverKind.OpenAiRealtime;
    public Guid? SynthesisProviderId { get; init; }
    public string SynthesisModel { get; init; } = AgentVoiceDefaults.OpenAiRealtimeSpeechModel;
    public string VoiceId { get; init; } = AgentVoiceDefaults.OpenAiVoiceId;
    public string ResponseFormat { get; init; } = AgentVoiceDefaults.WaveFormat;
    public string Instructions { get; init; } = "";
    public string SampleText { get; init; } = AgentVoiceDefaults.SampleText;
    public string DisclosureText { get; init; } = AgentVoiceDefaults.DisclosureText;
}
public sealed record VoiceSettingsProvider(Guid Id, string Name, string DefaultModel) {
    public bool IsPublicOpenAi { get; init; }
    public bool SupportsRealtime { get; init; }
    public string Recipient { get; init; } = "";
    public VoiceHttpConfiguration? Audio { get; init; }
    public bool IsShared { get; init; }
    public IReadOnlyList<InferenceService>? Services { get; init; }
    public InferenceService? Service(AgentProviderOperationKind operation) => Services?.FirstOrDefault(service => service.Operation == operation);
    public bool CanTranscribe(AgentVoiceDriverKind driver) => driver switch {
        AgentVoiceDriverKind.OpenAi => Audio is null && (Services is null || Service(AgentProviderOperationKind.TranscribeSpeech) is not null),
        AgentVoiceDriverKind.OpenAiRealtime => SupportsRealtime,
        AgentVoiceDriverKind.VoiceHttp => Audio?.TranscriptionModel is not null,
        _ => false
    };
    public bool CanSpeak(AgentVoiceDriverKind driver) => driver switch {
        AgentVoiceDriverKind.OpenAi => Audio is null && (Services is null || Service(AgentProviderOperationKind.SynthesizeSpeech) is not null),
        AgentVoiceDriverKind.OpenAiRealtime => Services is null ? SupportsRealtime : Service(AgentProviderOperationKind.SynthesizeRealtimeSpeech) is not null,
        AgentVoiceDriverKind.VoiceHttp => Audio?.SpeechModel is not null,
        _ => false
    };
}
public enum VoiceSettingsStatus { Loading, Ready, LoadFailed, Saving, Saved, GeneratingSample, PlayingSample, SamplePlayed, SaveFailed, SavedSynthesisFailed, SavedPlaybackFailed, Conflict, Unknown, AccessChanged, SavedWithWarning, Previewing, PreviewReady, PreviewFailed, PreviewCancelled }
public enum VoiceSettingsAction { Save, PlaySample, Reload, Compare, PreviewFile, PreviewLive, PreviewSpeech, CancelPreview }
public sealed record VoiceSettingsIntent(long Generation, VoiceSettingsAction Action, VoiceSettingsValues? Submission = null);
public sealed record VoiceSettingsPresentation(long Generation = 0, VoiceSettingsValues? Source = null,
    ImmutableArray<VoiceSettingsProvider> Providers = default, VoiceSettingsStatus Status = VoiceSettingsStatus.Loading, bool ProvidersUnavailable = false) {
    public SettingsDraftState<VoiceSettingsValues> Editor { get; init; } = VoiceSettingsFields.CreateEditor();
    public string? PreviewTranscript { get; init; }
    public ProviderLifecycleSnapshot? Lifecycle { get; init; }
    public bool IsBusy => Status is VoiceSettingsStatus.Loading or VoiceSettingsStatus.Saving or VoiceSettingsStatus.GeneratingSample or VoiceSettingsStatus.PlayingSample or VoiceSettingsStatus.Previewing;
    public bool IsPlaying => Status is VoiceSettingsStatus.GeneratingSample or VoiceSettingsStatus.PlayingSample;
    public string ProviderError => ProvidersUnavailable ? "Voice settings loaded, but the provider catalog is unavailable. Existing provider selections are retained." : "";
    public string ConflictMessage => "Settings changed after this form was loaded. Your draft is retained. Reload saved settings before submitting another change.";
    public string StatusText => Status switch {
        VoiceSettingsStatus.Loading => "Loading",
        VoiceSettingsStatus.Ready => "Ready",
        VoiceSettingsStatus.LoadFailed => "Voice settings could not be loaded.",
        VoiceSettingsStatus.Saving => "Saving",
        VoiceSettingsStatus.Saved => "Saved",
        VoiceSettingsStatus.GeneratingSample => "Saved. Generating sample",
        VoiceSettingsStatus.PlayingSample => "Saved. Playing sample",
        VoiceSettingsStatus.SamplePlayed => "Saved. Sample played",
        VoiceSettingsStatus.Previewing => "Testing draft. Settings unchanged.",
        VoiceSettingsStatus.PreviewReady => "Test complete. Settings unchanged.",
        VoiceSettingsStatus.PreviewFailed => "Test failed. Check permissions, provider and model. Settings unchanged.",
        VoiceSettingsStatus.PreviewCancelled => "Test cancelled. Settings unchanged.",
        VoiceSettingsStatus.SaveFailed => "Voice settings could not be saved. Review the values and try again.",
        VoiceSettingsStatus.Conflict => "Settings changed. Draft retained.",
        VoiceSettingsStatus.SavedSynthesisFailed => "Saved. Sample generation failed.",
        VoiceSettingsStatus.SavedPlaybackFailed => "Saved. Sample playback failed.",
        VoiceSettingsStatus.Unknown => "The save outcome is unconfirmed. Compare current settings and review before starting a new save.",
        VoiceSettingsStatus.AccessChanged => "Original editing access changed. Your draft is retained; reopen with current access.",
        VoiceSettingsStatus.SavedWithWarning => "Saved. Change notification needs an explicit refresh.",
        _ => throw new ArgumentOutOfRangeException(nameof(Status))
    };
    public string StatusTone => Status switch {
        VoiceSettingsStatus.LoadFailed or VoiceSettingsStatus.SaveFailed or VoiceSettingsStatus.PreviewFailed => "danger",
        VoiceSettingsStatus.SavedSynthesisFailed or VoiceSettingsStatus.SavedPlaybackFailed or VoiceSettingsStatus.Conflict or VoiceSettingsStatus.Unknown or VoiceSettingsStatus.AccessChanged or VoiceSettingsStatus.SavedWithWarning => "warning",
        VoiceSettingsStatus.Ready or VoiceSettingsStatus.Saved or VoiceSettingsStatus.SamplePlayed or VoiceSettingsStatus.PreviewReady => "success",
        _ => "neutral"
    };
}
