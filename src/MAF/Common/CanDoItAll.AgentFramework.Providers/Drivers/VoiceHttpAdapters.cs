using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using CanDoItAll.AgentFramework.Models;

namespace CanDoItAll.AgentFramework.Providers;

internal sealed record VoiceRecording(string Model, string Language, string Prompt, MediaTypeHeaderValue Media, byte[] Bytes);
internal sealed record VoiceSpeech(string Model, string Text, string VoiceId, string ResponseFormat);

internal interface IVoiceHttpAdapter {
    VoiceHttpProtocol Protocol { get; }
}

internal interface IVoiceRecordingAdapter : IVoiceHttpAdapter {
    string TranscriptionPath { get; }
    HttpContent Encode(VoiceRecording request);
    ProviderSpeechToTextResult Decode(string modelId, string? mediaType, ReadOnlyMemory<byte> bytes);
}

internal interface IVoiceSpeechAdapter : IVoiceHttpAdapter {
    string SpeechPath { get; }
    string VoiceCatalogPath { get; }
    IEnumerable<VoiceCatalogModel> ReadVoiceCatalog(JsonElement root);
    HttpContent Encode(VoiceSpeech request);
}

internal sealed class VoiceHttpAdapters {
    public static VoiceHttpAdapters BuiltIn { get; } = new([new OpenAiAudioAdapter(), new WhisperCppAdapter(), new PiperSpeechAdapter()]);

    private readonly IReadOnlyDictionary<VoiceHttpProtocol, IVoiceHttpAdapter> protocols;

    internal VoiceHttpAdapters(IEnumerable<IVoiceHttpAdapter> adapters) {
        protocols = adapters.ToDictionary(adapter => adapter.Protocol);
        foreach (var descriptor in VoiceHttpProtocols.All) {
            if (!protocols.TryGetValue(descriptor.Id, out var adapter) ||
                descriptor.Transcription != (adapter is IVoiceRecordingAdapter) ||
                descriptor.Speech != (adapter is IVoiceSpeechAdapter)) {
                throw new InvalidOperationException($"Voice HTTP driver capabilities do not match {descriptor.Id}.");
            }
        }
        if (protocols.Count != VoiceHttpProtocols.All.Count) {
            throw new InvalidOperationException("Voice HTTP driver has no protocol descriptor.");
        }
    }

    public T Resolve<T>(VoiceHttpProtocol id) where T : class, IVoiceHttpAdapter =>
        protocols.TryGetValue(id, out var adapter) && adapter is T typed
            ? typed
            : throw new InvalidOperationException("No Voice HTTP driver is registered for this operation.");
}

internal sealed class OpenAiAudioAdapter : IVoiceRecordingAdapter, IVoiceSpeechAdapter {
    public VoiceHttpProtocol Protocol => VoiceHttpProtocol.OpenAiAudio;
    public string TranscriptionPath => "audio/transcriptions";
    public string SpeechPath => "audio/speech";
    public string VoiceCatalogPath => "audio/models";

    public IEnumerable<VoiceCatalogModel> ReadVoiceCatalog(JsonElement root) {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("models", out var models) ||
            models.ValueKind != JsonValueKind.Array) {
            throw new JsonException("Expected an audio model catalog.");
        }
        foreach (var model in models.EnumerateArray()) {
            if (model.ValueKind != JsonValueKind.Object || !model.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.String) {
                throw new JsonException("Invalid model in the audio catalog.");
            }
            if (!model.TryGetProperty("voices", out var voices)) {
                continue;
            }
            if (voices.ValueKind != JsonValueKind.Array || voices.GetArrayLength() > 256) {
                throw new JsonException("Invalid speaker list.");
            }
            yield return new(id.GetString()!, voices.EnumerateArray().Select(speaker =>
                speaker.ValueKind == JsonValueKind.Object && speaker.TryGetProperty("id", out var key) && key.ValueKind == JsonValueKind.String
                    ? key.GetString()! : throw new JsonException("Expected a speaker ID.")).ToArray());
        }
    }

    public HttpContent Encode(VoiceRecording request) => RecordingMultipart.Encode(request, "model", request.Model);

    public ProviderSpeechToTextResult Decode(string modelId, string? mediaType, ReadOnlyMemory<byte> bytes) =>
        TranscriptJson.Read(modelId, mediaType, bytes);

    public HttpContent Encode(VoiceSpeech request) {
        var body = new Dictionary<string, string> {
            ["model"] = request.Model,
            ["input"] = request.Text,
            ["response_format"] = request.ResponseFormat
        };
        if (request.VoiceId.Length != 0) {
            body["voice"] = request.VoiceId;
        }
        return JsonContent.Create(body);
    }
}

internal sealed class WhisperCppAdapter : IVoiceRecordingAdapter {
    public VoiceHttpProtocol Protocol => VoiceHttpProtocol.WhisperCpp;
    public string TranscriptionPath => "inference";

    public HttpContent Encode(VoiceRecording request) => RecordingMultipart.Encode(request, "response_format", "json");

    public ProviderSpeechToTextResult Decode(string modelId, string? mediaType, ReadOnlyMemory<byte> bytes) =>
        TranscriptJson.Read(modelId, mediaType, bytes);
}

internal sealed class PiperSpeechAdapter : IVoiceSpeechAdapter {
    public VoiceHttpProtocol Protocol => VoiceHttpProtocol.Piper;
    public string SpeechPath => "synthesize";
    public string VoiceCatalogPath => "voices";

    public IEnumerable<VoiceCatalogModel> ReadVoiceCatalog(JsonElement root) {
        if (root.ValueKind != JsonValueKind.Object) {
            throw new JsonException("Expected a Piper voice catalog.");
        }
        foreach (var voice in root.EnumerateObject()) {
            if (voice.Value.ValueKind != JsonValueKind.Object) {
                throw new JsonException("Invalid Piper voice.");
            }
            if (!voice.Value.TryGetProperty("speaker_id_map", out var speakers)) {
                yield return new(voice.Name, []);
                continue;
            }
            if (speakers.ValueKind != JsonValueKind.Object) {
                throw new JsonException("Invalid Piper speaker map.");
            }
            yield return new(voice.Name, speakers.EnumerateObject().Select(speaker =>
                speaker.Value.ValueKind == JsonValueKind.Number && speaker.Value.TryGetInt32(out var id) && id >= 0
                    ? speaker.Name : throw new JsonException("Invalid Piper speaker.")).Take(257).ToArray());
        }
    }

    public HttpContent Encode(VoiceSpeech request) {
        var body = new Dictionary<string, string> { ["text"] = request.Text, ["voice"] = request.Model };
        if (request.VoiceId.Length != 0) {
            body["speaker"] = request.VoiceId;
        }
        return JsonContent.Create(body);
    }
}

internal static class RecordingMultipart {
    public static MultipartFormDataContent Encode(VoiceRecording request, string field, string value) {
        var extension = request.Media.MediaType?.ToLowerInvariant() switch {
            "audio/webm" => "webm",
            "audio/mp4" or "audio/x-m4a" => "mp4",
            "audio/wav" or "audio/x-wav" or "audio/wave" => "wav",
            "audio/mpeg" or "audio/mp3" => "mp3",
            "audio/ogg" => "ogg",
            "audio/flac" or "audio/x-flac" => "flac",
            _ => throw new InvalidOperationException("Unsupported recording type for Voice HTTP.")
        };
        var form = new MultipartFormDataContent {
            { new StringContent(value), field }
        };
        if (!string.IsNullOrWhiteSpace(request.Language)) {
            form.Add(new StringContent(request.Language), "language");
        }
        if (!string.IsNullOrWhiteSpace(request.Prompt)) {
            form.Add(new StringContent(request.Prompt), "prompt");
        }
        var file = new ByteArrayContent(request.Bytes);
        file.Headers.ContentType = request.Media;
        form.Add(file, "file", $"recording.{extension}");
        return form;
    }
}

internal static class TranscriptJson {
    public static ProviderSpeechToTextResult Read(string modelId, string? mediaType, ReadOnlyMemory<byte> bytes) {
        if (mediaType?.Equals("application/json", StringComparison.OrdinalIgnoreCase) != true) {
            throw new InvalidOperationException("Voice HTTP expected a JSON transcription response.");
        }
        try {
            using var document = JsonDocument.Parse(bytes,
                new JsonDocumentOptions { AllowDuplicateProperties = false });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("text", out var text) || text.ValueKind != JsonValueKind.String ||
                string.IsNullOrWhiteSpace(text.GetString()) ||
                root.TryGetProperty("model", out var model) && (model.ValueKind != JsonValueKind.String || model.GetString() != modelId)) {
                throw new InvalidOperationException("Voice HTTP returned an empty transcription or a different model.");
            }
            var result = new ProviderSpeechToTextResult(modelId, text.GetString()!.Trim());
            return root.TryGetProperty("usage", out var usage) && usage.ValueKind == JsonValueKind.Object
                ? result with { Usage = ProviderObservedUsage.Responses(usage) }
                : result;
        } catch (JsonException) {
            throw new InvalidOperationException("Voice HTTP returned an invalid transcription document.");
        }
    }
}
