using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CanDoItAll.AgentFramework.Models;

[Description("Voice protocol. 0 uses OpenAI HTTP, 1 a dedicated audio HTTP profile, 2 OpenAI Realtime.")]
public enum AgentVoiceDriverKind {
    OpenAi = 0,
    VoiceHttp = 1,
    OpenAiRealtime = 2
}

[Description("Browser microphone behavior. 0 submits a completed recording, 1 streams to the live transcription profile.")]
public enum AgentVoiceMicrophoneMode {
    AfterStop = 0,
    Live = 1
}

public enum AgentVoiceConfirmationIntent
{
    Unknown = 0,
    Affirm = 1,
    Reject = 2
}

/// <summary>
/// Speech-to-text (voice input) settings: whether spoken input is transcribed and which provider profile and model
/// transcribe it.
/// </summary>
public sealed class AgentSpeechToTextSettings
{
    /// <summary>
    /// Whether voice input is transcribed. False by default; while false, every transcription request is rejected.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public bool IsEnabled {
        get => enabled ?? false;
        set => enabled = value;
    }

    [Description("Protocol of the selected transcription route. File and live transcription are configured independently.")]
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public AgentVoiceDriverKind DriverKind {
        get => driver ?? AgentVoiceDriverKind.OpenAi;
        set => driver = value;
    }

    /// <summary>
    /// Identifier (GUID) of the provider profile that transcribes the audio, as listed by
    /// <c>GET /api/agents/providers</c>. Null by default, and an empty GUID counts as null. Transcription fails until
    /// the setting names an existing, enabled profile.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public Guid? ProviderProfileId {
        get;
        set {
            field = value;
            hasProfile = true;
        }
    }

    private bool? enabled;
    private AgentVoiceDriverKind? driver;
    private bool hasProfile;
    internal bool HasExplicitRoute => enabled.HasValue && driver.HasValue && hasProfile;

    [Description("Transcription model for this route. The legacy OpenAI HTTP default is gpt-transcribe. Other protocols require their own model.")]
    public string Model {
        get => field ?? (DriverKind == AgentVoiceDriverKind.OpenAi ? AgentVoiceDefaults.OpenAiTranscriptionModel : string.Empty);
        set;
    }

    /// <summary>
    /// Optional language hint sent with the audio, for example <c>en</c>. Empty by default, which sends no hint.
    /// </summary>
    public string Language { get; set; } = string.Empty;

    /// <summary>
    /// Optional text sent with the audio to guide the transcription, such as names or terms to expect. Empty by
    /// default, which sends none.
    /// </summary>
    public string Prompt { get; set; } = string.Empty;
}

/// <summary>
/// Text-to-speech (voice output) settings: whether replies can be spoken and which provider profile, model, voice and
/// audio format produce the speech.
/// </summary>
public sealed class AgentTextToSpeechSettings
{
    /// <summary>
    /// Whether text can be turned into speech. False by default; while false, every speech request is rejected.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public bool IsEnabled {
        get => enabled ?? false;
        set => enabled = value;
    }

    [Description("Speech protocol selected independently from the microphone mode.")]
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public AgentVoiceDriverKind DriverKind {
        get => driver ?? AgentVoiceDriverKind.OpenAi;
        set => driver = value;
    }

    /// <summary>
    /// Identifier (GUID) of the provider profile that produces the speech, as listed by
    /// <c>GET /api/agents/providers</c>. Null by default, and an empty GUID counts as null. Speech output fails until
    /// the setting names an existing, enabled profile.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public Guid? ProviderProfileId {
        get;
        set {
            field = value;
            hasProfile = true;
        }
    }

    private bool? enabled;
    private AgentVoiceDriverKind? driver;
    private bool hasProfile;
    internal bool HasExplicitRoute => enabled.HasValue && driver.HasValue && hasProfile;

    [Description("Speech model for this route. The legacy OpenAI HTTP default is gpt-4o-mini-tts. Other protocols require their own model.")]
    public string Model {
        get => field ?? (DriverKind == AgentVoiceDriverKind.OpenAi ? AgentVoiceDefaults.OpenAiSpeechModel : string.Empty);
        set;
    }

    [Description("Workspace voice supported by the selected speech profile and model. Leave empty only when the provider chooses the voice.")]
    public string VoiceId {
        get => field ?? (DriverKind == AgentVoiceDriverKind.OpenAi ? AgentVoiceDefaults.OpenAiVoiceId : string.Empty);
        set;
    }

    [Description("Requested audio format. Voice HTTP and Realtime use wav. Legacy OpenAI HTTP supports mp3, wav, opus, aac, flac and pcm.")]
    public string ResponseFormat {
        get => field ?? (DriverKind == AgentVoiceDriverKind.OpenAi ? AgentVoiceDefaults.ResponseFormat : string.Empty);
        set;
    }

    /// <summary>
    /// Optional speaking-style instructions sent to the provider, such as tone or pace. Empty by default, which sends
    /// none.
    /// </summary>
    public string Instructions { get; set; } = string.Empty;
}

/// <summary>
/// Voice routes for file transcription, live input and speech synthesis, stored with the workflow settings.
/// Legacy HTTP routes retain their model and voice defaults. Dedicated profiles require explicit values.
/// </summary>
public sealed class AgentVoiceSettings : IJsonOnDeserializing, IJsonOnDeserialized {
    public const int CurrentSchemaVersion = 2;

    [Description("Voice document format. Omitted on legacy HTTP-only documents. Version 2 includes the live route and browser microphone mode.")]
    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    [Description("The input route used by the browser microphone. File uploads always use speechToText.")]
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public AgentVoiceMicrophoneMode MicrophoneMode { get; set; }

    [Description("Send a completed microphone transcript automatically in an unchanged, empty chat composer when no review is required. Defaults to review before sending.")]
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public bool AutoSendRecording { get; set; }

    [Description("Live microphone profile and model. Disabled until explicitly configured and selected.")]
    public AgentSpeechToTextSettings LiveSpeechToText { get; set; } = AgentVoiceDefaults.CreateLiveSpeechToTextSettings();

    void IJsonOnDeserializing.OnDeserializing() {
        SchemaVersion = 1;
        MicrophoneMode = (AgentVoiceMicrophoneMode)(-1);
        LiveSpeechToText = null!;
        SpeechToText = null!;
        TextToSpeech = null!;
    }

    void IJsonOnDeserialized.OnDeserialized() {
        if (SchemaVersion == 1) {
            if (MicrophoneMode == (AgentVoiceMicrophoneMode)(-1)) {
                MicrophoneMode = AgentVoiceMicrophoneMode.AfterStop;
            }
            LiveSpeechToText ??= AgentVoiceDefaults.CreateLiveSpeechToTextSettings();
            SpeechToText ??= AgentVoiceDefaults.CreateSpeechToTextSettings();
            TextToSpeech ??= AgentVoiceDefaults.CreateTextToSpeechSettings();
        }
        if (!IsCompatible() || SchemaVersion == CurrentSchemaVersion &&
            (!SpeechToText.HasExplicitRoute || !TextToSpeech.HasExplicitRoute || !LiveSpeechToText.HasExplicitRoute)) {
            throw new JsonException("The voice settings version or protocol is unsupported or incomplete.");
        }
    }

    public bool IsCompatible() =>
        SchemaVersion is 1 or CurrentSchemaVersion && Enum.IsDefined(MicrophoneMode) &&
        SpeechToText?.DriverKind is AgentVoiceDriverKind.OpenAi or AgentVoiceDriverKind.VoiceHttp &&
        TextToSpeech is not null && Enum.IsDefined(TextToSpeech.DriverKind) &&
        LiveSpeechToText?.DriverKind == AgentVoiceDriverKind.OpenAiRealtime &&
        (SchemaVersion == CurrentSchemaVersion ||
         MicrophoneMode == AgentVoiceMicrophoneMode.AfterStop && !LiveSpeechToText.IsEnabled &&
         SpeechToText.DriverKind == AgentVoiceDriverKind.OpenAi && TextToSpeech.DriverKind == AgentVoiceDriverKind.OpenAi);

    [Description("Original shared workflow settings revision returned by the read. Required when replacing existing voice settings; null is create-only.")]
    public DateTimeOffset? UpdatedAtUtc { get; set; }

    /// <summary>
    /// Speech-to-text settings. Transcription is disabled by default.
    /// </summary>
    public AgentSpeechToTextSettings SpeechToText { get; set; } = AgentVoiceDefaults.CreateSpeechToTextSettings();

    /// <summary>
    /// Text-to-speech settings. Speech output is disabled by default.
    /// </summary>
    public AgentTextToSpeechSettings TextToSpeech { get; set; } = AgentVoiceDefaults.CreateTextToSpeechSettings();

    /// <summary>
    /// Text spoken when a user previews the selected voice. A blank value falls back to the built-in sample sentence
    /// when the settings are applied.
    /// </summary>
    public string SampleText { get; set; } = AgentVoiceDefaults.SampleText;

    /// <summary>
    /// Notice shown in the voice settings screen that tells users the audio is AI-generated. Defaults to
    /// <c>Voice output is AI-generated.</c>; a blank value falls back to that default when the settings are applied.
    /// </summary>
    public string DisclosureText { get; set; } = AgentVoiceDefaults.DisclosureText;

    public static AgentVoiceSettings Default => new()
    {
        SpeechToText = AgentVoiceDefaults.CreateSpeechToTextSettings(),
        TextToSpeech = AgentVoiceDefaults.CreateTextToSpeechSettings(),
        SampleText = AgentVoiceDefaults.SampleText,
        DisclosureText = AgentVoiceDefaults.DisclosureText
    };
}

public static class AgentVoiceDefaults
{
    public const string OpenAiTranscriptionModel = "gpt-transcribe";
    public const string OpenAiSpeechModel = "gpt-4o-mini-tts";
    public const string OpenAiLiveTranscriptionModel = "gpt-live-transcribe";
    public const string OpenAiRealtimeSpeechModel = "gpt-realtime-2.1-mini";
    public const string WaveFormat = "wav";
    public const decimal OpenAiTranscriptionUsdPerMinute = 0.0045m;
    public const decimal OpenAiSpeechUsdPerMillionTextInputTokens = 0.60m;
    public const decimal OpenAiSpeechUsdPerMillionAudioOutputTokens = 12m;

    public static bool UsesLanguageList(string model) =>
        OpenAiThinkingEffortModelRegistry.MatchesModelOrSnapshot(model, OpenAiTranscriptionModel);

    public static bool UsesDefaultSpeechPricing(string model) =>
        OpenAiThinkingEffortModelRegistry.MatchesModelOrSnapshot(model, OpenAiSpeechModel);

    public const string OpenAiVoiceId = "marin";
    public const string ResponseFormat = "mp3";
    public const string SampleText = "This is the selected voice for CanDoItAll agent audio mode.";
    public const string DisclosureText = "Voice output is AI-generated.";

    public static IReadOnlyList<string> OpenAiRealtimeVoiceIds { get; } =
        [OpenAiVoiceId, "cedar", "alloy", "ash", "ballad", "coral", "echo", "sage", "shimmer", "verse"];

    private static readonly IReadOnlyList<string> LegacySpeechVoices =
        ["alloy", "ash", "coral", "echo", "fable", "onyx", "nova", "sage", "shimmer"];

    public static IReadOnlyList<string> OpenAiSpeechVoices(string model) =>
        OpenAiThinkingEffortModelRegistry.MatchesModelOrSnapshot(model, "tts-1") ||
        OpenAiThinkingEffortModelRegistry.MatchesModelOrSnapshot(model, "tts-1-hd") ? LegacySpeechVoices : OpenAiVoiceIds;

    public static IReadOnlyList<string> OpenAiVoiceIds { get; } =
    [
        "alloy",
        "ash",
        "ballad",
        "coral",
        "echo",
        "fable",
        "nova",
        "onyx",
        "sage",
        "shimmer",
        "verse",
        "marin",
        "cedar"
    ];

    public static IReadOnlyList<string> ResponseFormats { get; } =
    [
        "mp3",
        "wav",
        "opus",
        "aac",
        "flac",
        "pcm"
    ];

    public static AgentSpeechToTextSettings CreateLiveSpeechToTextSettings() => new() {
        DriverKind = AgentVoiceDriverKind.OpenAiRealtime,
        Model = OpenAiLiveTranscriptionModel
    };

    public static AgentSpeechToTextSettings CreateSpeechToTextSettings()
    {
        return new AgentSpeechToTextSettings
        {
            IsEnabled = false,
            DriverKind = AgentVoiceDriverKind.OpenAi,
            ProviderProfileId = null,
            Model = OpenAiTranscriptionModel,
            Language = string.Empty,
            Prompt = string.Empty
        };
    }

    public static AgentTextToSpeechSettings CreateTextToSpeechSettings()
    {
        return new AgentTextToSpeechSettings
        {
            IsEnabled = false,
            DriverKind = AgentVoiceDriverKind.OpenAi,
            ProviderProfileId = null,
            Model = OpenAiSpeechModel,
            VoiceId = OpenAiVoiceId,
            ResponseFormat = ResponseFormat,
            Instructions = string.Empty
        };
    }
}

public static class AgentVoiceSettingsNormalizer
{
    public static AgentVoiceSettings Normalize(AgentVoiceSettings? settings)
    {
        settings ??= AgentVoiceSettings.Default;
        if (!settings.IsCompatible()) {
            throw new ArgumentException("Unsupported voice settings version or protocol.", nameof(settings));
        }

        return new AgentVoiceSettings
        {
            UpdatedAtUtc = settings.UpdatedAtUtc,
            MicrophoneMode = settings.MicrophoneMode,
            AutoSendRecording = settings.AutoSendRecording,
            LiveSpeechToText = NormalizeSpeechToText(settings.LiveSpeechToText),
            SpeechToText = NormalizeSpeechToText(settings.SpeechToText),
            TextToSpeech = NormalizeTextToSpeech(settings.TextToSpeech),
            SampleText = NormalizeText(settings.SampleText, AgentVoiceDefaults.SampleText),
            DisclosureText = NormalizeText(settings.DisclosureText, AgentVoiceDefaults.DisclosureText)
        };
    }

    public static AgentSpeechToTextSettings NormalizeSpeechToText(AgentSpeechToTextSettings? settings)
    {
        settings ??= AgentVoiceDefaults.CreateSpeechToTextSettings();

        return new AgentSpeechToTextSettings
        {
            IsEnabled = settings.IsEnabled,
            DriverKind = settings.DriverKind,
            ProviderProfileId = NormalizeProviderId(settings.ProviderProfileId),
            Model = settings.DriverKind == AgentVoiceDriverKind.OpenAi
                ? NormalizeText(settings.Model, AgentVoiceDefaults.OpenAiTranscriptionModel)
                : NormalizeOptionalText(settings.Model),
            Language = NormalizeOptionalText(settings.Language),
            Prompt = NormalizeOptionalText(settings.Prompt)
        };
    }

    public static AgentTextToSpeechSettings NormalizeTextToSpeech(AgentTextToSpeechSettings? settings)
    {
        settings ??= AgentVoiceDefaults.CreateTextToSpeechSettings();
        var responseFormat = NormalizeOptionalText(settings.ResponseFormat);
        var legacy = settings.DriverKind == AgentVoiceDriverKind.OpenAi;
        if (legacy && !AgentVoiceDefaults.ResponseFormats.Contains(responseFormat, StringComparer.OrdinalIgnoreCase))
        {
            responseFormat = AgentVoiceDefaults.ResponseFormat;
        }

        return new AgentTextToSpeechSettings
        {
            IsEnabled = settings.IsEnabled,
            DriverKind = settings.DriverKind,
            ProviderProfileId = NormalizeProviderId(settings.ProviderProfileId),
            Model = legacy ? NormalizeText(settings.Model, AgentVoiceDefaults.OpenAiSpeechModel) : NormalizeOptionalText(settings.Model),
            VoiceId = legacy ? NormalizeText(settings.VoiceId, AgentVoiceDefaults.OpenAiVoiceId) : NormalizeOptionalText(settings.VoiceId),
            ResponseFormat = responseFormat.ToLowerInvariant(),
            Instructions = NormalizeOptionalText(settings.Instructions)
        };
    }

    public static string ResolveEffectiveVoiceId(
        AgentTextToSpeechSettings textToSpeechSettings,
        AgentVoiceAccessSettings? agentVoiceAccess)
    {
        ArgumentNullException.ThrowIfNull(textToSpeechSettings);

        var normalizedAccess = agentVoiceAccess is null
            ? null
            : AgentVoiceAccessMetadata.Normalize(agentVoiceAccess);
        if (normalizedAccess is { CanUseVoiceMode: true } &&
            !string.IsNullOrWhiteSpace(normalizedAccess.PreferredVoiceId))
        {
            return normalizedAccess.PreferredVoiceId;
        }

        return NormalizeTextToSpeech(textToSpeechSettings).VoiceId;
    }

    private static Guid? NormalizeProviderId(Guid? providerProfileId)
    {
        return providerProfileId is { } value && value != Guid.Empty
            ? value
            : null;
    }

    private static string NormalizeText(string? value, string fallback)
    {
        var normalized = NormalizeOptionalText(value);
        return string.IsNullOrWhiteSpace(normalized) ? fallback : normalized;
    }

    private static string NormalizeOptionalText(string? value)
    {
        return string.IsNullOrWhiteSpace(value)
            ? string.Empty
            : value.Trim();
    }
}
