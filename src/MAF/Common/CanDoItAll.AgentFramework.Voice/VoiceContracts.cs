using System.Text.Json.Serialization;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.ProviderHistory;
using CanDoItAll.AgentFramework.Providers;

namespace CanDoItAll.AgentFramework.Voice;

public sealed record AgentVoiceTranscriptionRequest(
    byte[] AudioBytes,
    string FileName,
    string ContentType)
{
    public IReadOnlyList<AgentVoiceAudioChunk> AudioChunks { get; init; } = [];
    [JsonIgnore] public AgentVoiceAccessSettings? AgentVoiceAccess { get; init; }
    [JsonIgnore] public Func<ProviderProfile, CancellationToken, ValueTask>? AuthorizeProviderAsync { get; init; }
    [JsonIgnore] public AgentVoiceSettings? PreviewSettings { get; init; }
    [JsonIgnore] public ProviderRuntimeKey? PreviewProviderKey { get; init; }
    [JsonIgnore] public HistoryCaller? Caller { get; init; }
    [JsonIgnore] public Func<CancellationToken, Task<IReadOnlyList<AgentVoiceAudioChunk>>>? ReadAudioAsync { get; init; }
    [JsonIgnore] public Func<CancellationToken, ValueTask>? RevalidateAsync { get; init; }
}

public sealed record AgentVoiceAudioChunk(
    byte[] AudioBytes,
    string FileName,
    string ContentType);

public sealed class BrowserVoiceRecording
{
    public string Base64 { get; set; } = string.Empty;

    public string ContentType { get; set; } = "audio/webm";

    public string FileName { get; set; } = "voice-input.webm";

    public List<BrowserVoiceRecordingChunk> Chunks { get; set; } = [];

    public AgentVoiceTranscriptionRequest ToTranscriptionRequest()
    {
        var audioBytes = Chunks.Count == 0
            ? DecodeBase64(Base64)
            : [];

        return new AgentVoiceTranscriptionRequest(audioBytes, FileName, ContentType)
        {
            AudioChunks = Chunks
                .Select(chunk => new AgentVoiceAudioChunk(
                    DecodeBase64(chunk.Base64),
                    chunk.FileName,
                    chunk.ContentType))
                .ToList()
        };
    }

    private static byte[] DecodeBase64(string value)
    {
        return string.IsNullOrWhiteSpace(value)
            ? []
            : Convert.FromBase64String(value);
    }
}

public sealed class BrowserVoiceRecordingChunk
{
    public string Base64 { get; set; } = string.Empty;

    public string ContentType { get; set; } = "audio/webm";

    public string FileName { get; set; } = "voice-input.webm";
}

public sealed record AgentVoiceTranscriptionResult(
    string Text,
    string Model) {
    [JsonIgnore] public bool RequiresReview { get; init; }
    [JsonIgnore] public bool AutoSendRecording { get; init; }
}

public sealed record AgentVoiceSynthesisRequest(
    string Text,
    AgentVoiceAccessSettings? AgentVoiceAccess = null,
    string? VoiceIdOverride = null,
    bool SuppressIdentifierOmissionNotice = false) {
    [JsonIgnore] public Func<ProviderProfile, CancellationToken, ValueTask>? AuthorizeProviderAsync { get; init; }
    [JsonIgnore] public AgentVoiceSettings? PreviewSettings { get; init; }
    [JsonIgnore] public ProviderRuntimeKey? PreviewProviderKey { get; init; }
    [JsonIgnore] public HistoryCaller? Caller { get; init; }
    [JsonIgnore] public Func<CancellationToken, ValueTask>? RevalidateAsync { get; init; }
}

public sealed record AgentVoiceSynthesisResult(
    byte[] AudioBytes,
    string ContentType,
    string Model,
    string VoiceId,
    string ResponseFormat)
{
    public string SpokenText { get; init; } = string.Empty;

    public bool IdentifiersOmitted { get; init; }

    public bool IdentifierOmissionNoticeIncluded { get; init; }

    public int ChunkIndex { get; init; }

    public int ChunkCount { get; init; } = 1;
}

public sealed record AgentVoiceSpeechTextPreparationResult(
    string SpokenText,
    bool IdentifiersOmitted,
    bool IdentifierOmissionNoticeIncluded,
    int RemovedIdentifierCount);

public sealed record SpeechToTextDriverRequest(
    ProviderProfile Provider,
    AgentSpeechToTextSettings Settings,
    byte[] AudioBytes,
    string FileName,
    string ContentType,
    [property: JsonIgnore] Func<CancellationToken, ValueTask>? RevalidateAsync = null,
    [property: JsonIgnore] HistoryCaller? Caller = null);

public sealed record TextToSpeechDriverRequest(
    ProviderProfile Provider,
    AgentTextToSpeechSettings Settings,
    string Text,
    string VoiceId,
    [property: JsonIgnore] Func<CancellationToken, ValueTask>? RevalidateAsync = null,
    [property: JsonIgnore] HistoryCaller? Caller = null);

public interface ISpeechToTextVoiceDriver
{
    AgentVoiceDriverKind DriverKind { get; }

    Task<AgentVoiceTranscriptionResult> TranscribeAsync(
        SpeechToTextDriverRequest request,
        CancellationToken cancellationToken = default);
}

public interface ITextToSpeechVoiceDriver
{
    AgentVoiceDriverKind DriverKind { get; }

    Task<AgentVoiceSynthesisResult> SynthesizeAsync(
        TextToSpeechDriverRequest request,
        CancellationToken cancellationToken = default);
}

public interface IAgentVoiceDriverFactory
{
    ISpeechToTextVoiceDriver CreateSpeechToTextDriver(AgentVoiceDriverKind driverKind);

    ITextToSpeechVoiceDriver CreateTextToSpeechDriver(AgentVoiceDriverKind driverKind);
}

public interface IAgentVoiceSpeechTextPreprocessor
{
    AgentVoiceSpeechTextPreparationResult Prepare(
        string text,
        bool suppressIdentifierOmissionNotice);
}

public sealed record AgentMicrophoneTarget(AgentVoiceSettings Settings, ProviderRuntimeKey? Key, string ProviderName,
    bool RequiresReview = false);

public interface IAgentVoiceService
{
    Task<AgentVoiceSettings> GetSettingsAsync(CancellationToken cancellationToken = default);

    async Task<AgentMicrophoneTarget> PrepareMicrophoneAsync(AgentVoiceAccessSettings? access,
        Guid? chatProviderId, CancellationToken token) {
        if (access is { CanUseVoiceMode: false } || access?.Routing?.Microphone is not null) {
            throw new AgentVoiceException(AgentVoiceFailureKind.CapabilityUnavailable, "The selected microphone route is unavailable.");
        }
        return new(await GetSettingsAsync(token), null, string.Empty);
    }

    Task<AgentVoiceSettings> SaveSettingsAsync(
        AgentVoiceSettings settings,
        CancellationToken cancellationToken = default);

    Task<AgentVoiceTranscriptionResult> TranscribeAsync(
        AgentVoiceTranscriptionRequest request,
        CancellationToken cancellationToken = default);

    Task<AgentVoiceSynthesisResult> SynthesizeAsync(
        AgentVoiceSynthesisRequest request,
        CancellationToken cancellationToken = default);

    IAsyncEnumerable<AgentVoiceSynthesisResult> SynthesizeChunksAsync(
        AgentVoiceSynthesisRequest request,
        CancellationToken cancellationToken = default);

    Task<AgentVoiceSynthesisResult> SynthesizeSampleAsync(
        string? sampleText = null,
        CancellationToken cancellationToken = default);
}
