using CanDoItAll.AgentFramework.ProviderHistory;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Providers;

namespace CanDoItAll.AgentFramework.Voice;

public readonly record struct VoiceDraft(long Version, bool WasEmpty) {
    public static VoiceDraft Capture(string text, int attachments, long version) =>
        new(version, text.Length == 0 && attachments == 0);

    public bool CanSend(string current, int attachments, long version) =>
        WasEmpty && Version == version && current.Length == 0 && attachments == 0;

    public (string Text, bool Send) Append(string current, int attachments, long version, string transcript) {
        if (string.IsNullOrWhiteSpace(transcript)) {
            return (current, false);
        }
        return (current.Length == 0 ? transcript.Trim() : $"{current.TrimEnd()} {transcript.Trim()}",
            CanSend(current, attachments, version));
    }
}

public static class BrowserVoiceInput {
    private static readonly AgentVoiceInputCapacity Capacity = new();
    private const string Browser = "browser";

    public static async Task<AgentVoiceTranscriptionResult> TranscribeAsync(this BrowserVoiceRecording recording,
        IAgentVoiceService voice, Func<CancellationToken, ValueTask> verify, CancellationToken token, HistoryCaller? caller = null,
        AgentVoiceSettings? preview = null, ProviderRuntimeKey? previewKey = null) {
        token.ThrowIfCancellationRequested();
        if (recording?.Chunks is null or { Count: > AgentVoiceInputCapacity.MaximumChunks } ||
            recording.Base64 is null || recording.Chunks.Any(chunk => string.IsNullOrWhiteSpace(chunk?.Base64))) {
            throw InvalidRecording();
        }
        var characters = recording.Chunks.Count == 0
            ? recording.Base64.Length : recording.Chunks.Sum(chunk => (long)chunk.Base64.Length);
        if (characters <= 0 || characters > ((AgentVoiceInputCapacity.MaximumAudioBytes + 2) / 3 + AgentVoiceInputCapacity.MaximumChunks) * 4L ||
            recording.Chunks.Count > 0 && !string.IsNullOrEmpty(recording.Base64) &&
            (recording.Chunks.Count != 1 || recording.Base64 != recording.Chunks[0].Base64)) {
            throw InvalidRecording();
        }
        if (recording.Chunks.Count == 0
            ? !System.Buffers.Text.Base64.IsValid(recording.Base64)
            : recording.Chunks.Any(chunk => !System.Buffers.Text.Base64.IsValid(chunk.Base64))) {
            throw InvalidRecording();
        }
        var encoded = checked((int)(recording.Chunks.Count == 0 ? characters : characters + recording.Base64.Length) * sizeof(char));
        var bytes = Math.Min((int)characters / 4 * 3, AgentVoiceInputCapacity.MaximumAudioBytes);
        if (bytes <= 0) {
            throw InvalidRecording();
        }
        using var reservation = Capacity.Reserve(Browser, bytes, encoded);
        await verify(token);
        AgentVoiceTranscriptionRequest request;
        try {
            request = recording.ToTranscriptionRequest();
        } catch (FormatException) {
            throw InvalidRecording();
        }
        if (request.AudioBytes.Length + request.AudioChunks.Sum(chunk => (long)chunk.AudioBytes.Length) > bytes ||
            request.AudioChunks.Any(chunk => chunk.AudioBytes.Length == 0)) {
            throw InvalidRecording();
        }
        return await voice.TranscribeAsync(request with {
            RevalidateAsync = verify, Caller = caller, PreviewSettings = preview, PreviewProviderKey = previewKey
        }, token);
    }

    private static AgentVoiceException InvalidRecording() => new(AgentVoiceFailureKind.InvalidInput, "Invalid or oversized browser audio.");
}
