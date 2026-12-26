using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace CanDoItAll.AgentFramework.Models;

public enum VoiceHttpAuthentication {
    Unspecified,
    None,
    Bearer
}

public enum VoiceHttpProtocol {
    OpenAiAudio,
    WhisperCpp,
    Piper
}

public sealed record VoiceHttpProtocolDescriptor(VoiceHttpProtocol Id, string Name, string Description,
    bool Transcription, bool Speech);

public static class VoiceHttpProtocols {
    public static IReadOnlyList<VoiceHttpProtocolDescriptor> All { get; } = Array.AsReadOnly<VoiceHttpProtocolDescriptor>([
        new(VoiceHttpProtocol.OpenAiAudio, "OpenAI-compatible Audio",
            "Use the API root including its prefix, for example /v1. Enter the exact model IDs. Leave an operation blank to disable it.",
            Transcription: true, Speech: true),
        new(VoiceHttpProtocol.WhisperCpp, "whisper.cpp server",
            "Use the server root without /inference. Enter the ID of the model already loaded on the server. Browser recordings require server support for their audio format.",
            Transcription: true, Speech: false),
        new(VoiceHttpProtocol.Piper, "Piper HTTP",
            "Use the server root without /synthesize. The speech model is a voice name from /voices. Speaker names are optional for multi-speaker voices.",
            Transcription: false, Speech: true)
    ]);

    public static VoiceHttpProtocolDescriptor Get(VoiceHttpProtocol id) =>
        All.SingleOrDefault(item => item.Id == id) ?? throw new InvalidOperationException("Unknown Voice HTTP protocol.");
}

public sealed record VoiceCatalogModel(string Id, IReadOnlyList<string> Voices);

public sealed record VoiceHttpConfiguration {
    public const string ConnectorKey = "provider.voice.http";
    public const string PropertyName = "voiceHttp";
    private const string SecretPrefix = "secret:";
    private static readonly JsonSerializerOptions Options = new() {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        Converters = {
            new JsonStringEnumConverter<VoiceHttpAuthentication>(allowIntegerValues: false),
            new JsonStringEnumConverter<VoiceHttpProtocol>(allowIntegerValues: false)
        }
    };

    public VoiceHttpProtocol Protocol { get; init; } = VoiceHttpProtocol.OpenAiAudio;
    public VoiceHttpAuthentication Authentication { get; init; }
    public string? TranscriptionModel { get; init; }
    public string? SpeechModel { get; init; }
    public string[] Voices { get; init; } = [];

    public static VoiceHttpConfiguration ReadDraft(string configurationJson) {
        using var document = JsonDocument.Parse(configurationJson, new JsonDocumentOptions { AllowDuplicateProperties = false });
        if (document.RootElement.ValueKind != JsonValueKind.Object ||
            !document.RootElement.TryGetProperty(PropertyName, out var element) ||
            element.Deserialize<VoiceHttpConfiguration>(Options) is not { Voices: not null } settings) {
            throw new JsonException("Voice HTTP settings are required.");
        }
        return settings;
    }

    public string Write(string configurationJson) {
        var json = JsonNode.Parse(configurationJson)!.AsObject();
        json[PropertyName] = JsonSerializer.SerializeToNode(this, Options);
        return json.ToJsonString();
    }

    public static VoiceHttpConfiguration Read(ProviderProfile provider) {
        if (provider.Kind != ProviderKind.VoiceHttp || provider.Purpose != ProviderProfilePurpose.Voice ||
            provider.Transport != ProviderTransportKind.Audio || provider.CredentialBinding is not null ||
            provider.NetworkAccessPolicy != ProviderNetworkAccessPolicy.Default ||
            provider.ConnectorPluginKey is not ("" or ConnectorKey)) {
            throw new InvalidOperationException("Voice HTTP requires a local, dedicated audio profile.");
        }
        VoiceHttpConfiguration settings;
        try {
            settings = ReadDraft(provider.ConfigurationJson);
        } catch (JsonException) {
            throw new InvalidOperationException("Voice HTTP settings are missing or invalid.");
        }
        settings.Validate(provider.BaseUrl, provider.ApiKeyEnvironmentVariable);
        return settings;
    }

    public void Validate(string baseUrl, string secretReference) {
        var protocol = VoiceHttpProtocols.Get(Protocol);
        if (TranscriptionModel is not null && !protocol.Transcription || SpeechModel is not null && !protocol.Speech) {
            throw new InvalidOperationException("The selected Voice HTTP protocol does not support this operation.");
        }
        if (TranscriptionModel is null && SpeechModel is null ||
            TranscriptionModel is not null && !ValidId(TranscriptionModel) ||
            SpeechModel is not null && !ValidId(SpeechModel)) {
            throw new InvalidOperationException("Specify an exact model ID for transcription, speech, or both.");
        }
        if (Voices.Length > 256 || Voices.Any(voice => !ValidId(voice)) ||
            Voices.Distinct(StringComparer.Ordinal).Count() != Voices.Length ||
            SpeechModel is null && Voices.Length != 0) {
            throw new InvalidOperationException("Specify distinct voice IDs only for a configured speech model.");
        }
        if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri) || baseUrl.Length > 500 || uri.Port is < 1 or > 65535 ||
            uri.UserInfo.Length != 0 || uri.Fragment.Length != 0 || uri.Query.Length != 0 ||
            uri.Scheme is not ("https" or "http") || baseUrl.Contains('\\') ||
            baseUrl.Contains('%') || baseUrl.Split('/').Any(part => part is "." or "..")) {
            throw new InvalidOperationException("Enter a full HTTP or HTTPS audio API root without credentials, query or fragment.");
        }
        var loopback = IsLoopback(uri.IdnHost);
        if (Authentication == VoiceHttpAuthentication.None) {
            if (!loopback || secretReference.Length != 0) {
                throw new InvalidOperationException("No authentication requires a loopback endpoint and no secret.");
            }
        } else if (Authentication == VoiceHttpAuthentication.Bearer) {
            if (uri.Scheme != Uri.UriSchemeHttps || !secretReference.StartsWith(SecretPrefix, StringComparison.Ordinal) ||
                !Guid.TryParseExact(secretReference.AsSpan(SecretPrefix.Length), "D", out var id) || id == Guid.Empty) {
                throw new InvalidOperationException("Bearer authentication requires HTTPS and a stored secret.");
            }
        } else {
            throw new InvalidOperationException("Select an authentication method for Voice HTTP.");
        }
    }

    public bool AllowsVoice(string voiceId) => Voices.Length == 0
        ? voiceId.Length == 0
        : Voices.Contains(voiceId, StringComparer.Ordinal);

    public static bool IsLoopback(string host) =>
        host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
        IPAddress.TryParse(host, out var address) && IPAddress.IsLoopback(address);

    public static bool ValidId(string? value) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= 120 &&
        !value.Any(char.IsControl) && value == value.Trim();
}
