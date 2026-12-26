using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text.Json;
using CanDoItAll.AgentFramework.Models;

namespace CanDoItAll.AgentFramework.Providers;

public sealed class VoiceHttpProviderDriver(HttpClient client, IProviderDriverCredentialResolver credentials) :
    IProviderSpeechToTextDriver, IProviderTextToSpeechDriver {
    private const int MaximumAudioBytes = 25 * 1024 * 1024;
    private const int MaximumTranscriptBytes = 4 * 1024 * 1024;
    public ProviderKind ProviderKind => ProviderKind.VoiceHttp;
    public IReadOnlySet<AgentProviderCapabilityKind> Capabilities { get; } = new HashSet<AgentProviderCapabilityKind> {
        AgentProviderCapabilityKind.SpeechToText, AgentProviderCapabilityKind.TextToSpeech
    };

    public ProviderDispatchLimits GetDispatchLimits(ProviderDispatchQuery query) {
        ProviderAudioCapabilityPolicy.EnsureAvailable(query.Provider, query.Operation);
        using var settings = JsonDocument.Parse(query.Provider.ConfigurationJson);
        var seconds = settings.RootElement.TryGetProperty("timeoutSeconds", out var timeout)
            ? Math.Clamp(timeout.GetInt32(), 5, 3600)
            : 120;
        return ProviderDispatchLimits.Unbatched(TimeSpan.FromSeconds(seconds));
    }

    public async Task<ProviderSpeechToTextResult> TranscribeSpeechAsync(ProviderSpeechToTextRequest request,
        CancellationToken cancellationToken = default) {
        var profile = VoiceHttpConfiguration.Read(request.Provider);
        if (request.LivePcmFrames is not null || profile.TranscriptionModel is null || request.Model != profile.TranscriptionModel ||
            request.Audio is not [var audio] || audio.Bytes.Length is 0 or > MaximumAudioBytes ||
            !MediaTypeHeaderValue.TryParse(audio.ContentType, out var media)) {
            throw new InvalidOperationException("Voice HTTP requires its configured transcription model and one valid audio recording.");
        }
        var adapter = VoiceHttpAdapters.BuiltIn.Resolve<IVoiceRecordingAdapter>(profile.Protocol);
        using var content = adapter.Encode(new(request.Model, request.Language, request.Prompt, media, audio.Bytes));
        using var response = await SendAsync(request.Provider, profile, adapter.TranscriptionPath, content, request.RevalidateAsync, cancellationToken);
        await response.Content.LoadIntoBufferAsync(MaximumTranscriptBytes, cancellationToken);
        var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken);
        var transcript = adapter.Decode(request.Model, response.Content.Headers.ContentType?.MediaType, bytes);
        if (transcript.Model != request.Model || string.IsNullOrWhiteSpace(transcript.Text)) {
            throw new InvalidOperationException("The transcript has an unexpected model or empty text.");
        }
        return transcript;
    }

    public async Task<ProviderTextToSpeechResult> SynthesizeSpeechAsync(ProviderTextToSpeechRequest request,
        CancellationToken cancellationToken = default) {
        var profile = VoiceHttpConfiguration.Read(request.Provider);
        if (request.IsRealtime || profile.SpeechModel is null || request.Model != profile.SpeechModel ||
            !profile.AllowsVoice(request.VoiceId) || request.ResponseFormat != AgentVoiceDefaults.WaveFormat ||
            !string.IsNullOrEmpty(request.Instructions) || string.IsNullOrWhiteSpace(request.Text)) {
            throw new InvalidOperationException("Voice HTTP requires the configured speech model, a supported voice and WAV output without instructions.");
        }
        var adapter = VoiceHttpAdapters.BuiltIn.Resolve<IVoiceSpeechAdapter>(profile.Protocol);
        using var content = adapter.Encode(new(request.Model, request.Text, request.VoiceId, request.ResponseFormat));
        using var response = await SendAsync(request.Provider, profile, adapter.SpeechPath, content, request.RevalidateAsync, cancellationToken);
        await response.Content.LoadIntoBufferAsync(MaximumAudioBytes, cancellationToken);
        var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken);
        try {
            return SpeechAudio.ForPlayback(request, request.ResponseFormat, response.Content.Headers, bytes);
        } catch (InvalidOperationException) {
            throw new InvalidOperationException("Voice HTTP returned invalid WAV audio.");
        }
    }

    public async Task<IReadOnlyList<VoiceCatalogModel>> ListSpeechModelsAsync(ProviderProfile provider,
        Func<CancellationToken, ValueTask> revalidate, CancellationToken token) {
        var settings = VoiceHttpConfiguration.Read(provider);
        var adapter = VoiceHttpAdapters.BuiltIn.Resolve<IVoiceSpeechAdapter>(settings.Protocol);
        using var response = await SendAsync(provider, settings, adapter.VoiceCatalogPath, null, revalidate, token);
        if (response.Content.Headers.ContentType?.MediaType != "application/json") {
            throw new JsonException("Expected a JSON voice catalog.");
        }
        await response.Content.LoadIntoBufferAsync(MaximumTranscriptBytes, token);
        using var document = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(token),
            new JsonDocumentOptions { AllowDuplicateProperties = false, MaxDepth = 32 });
        var models = adapter.ReadVoiceCatalog(document.RootElement).Take(513).ToArray();
        if (models.Length > 512 || models.DistinctBy(item => item.Id, StringComparer.Ordinal).Count() != models.Length ||
            models.Any(item => !VoiceHttpConfiguration.ValidId(item.Id) || item.Voices.Count > 256 ||
                item.Voices.Any(id => !VoiceHttpConfiguration.ValidId(id) || id.Contains(',')) ||
                item.Voices.Distinct(StringComparer.Ordinal).Count() != item.Voices.Count)) {
            throw new JsonException("Invalid voice catalog entries.");
        }
        await revalidate(token);
        return models;
    }

    private async Task<HttpResponseMessage> SendAsync(ProviderProfile provider, VoiceHttpConfiguration settings,
        string route, HttpContent? content, Func<CancellationToken, ValueTask>? revalidate, CancellationToken token) {
        if (route.Split('/').Any(segment => segment.Length == 0 ||
            segment.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_')))) {
            throw new InvalidOperationException("A voice driver must use a relative API path.");
        }
        if (!provider.IsEnabled || client.DefaultRequestHeaders.Authorization is not null) {
            throw new InvalidOperationException("Voice HTTP requires an enabled profile and a dedicated client.");
        }
        using var request = new HttpRequestMessage(content is null ? HttpMethod.Get : HttpMethod.Post, $"{provider.BaseUrl.TrimEnd('/')}/{route}") { Content = content };
        if (settings.Authentication == VoiceHttpAuthentication.Bearer) {
            var credential = credentials.Resolve(provider);
            if (!credential.IsResolved || string.IsNullOrWhiteSpace(credential.ApiKey) ||
                credential.ApiKey.Any(c => c is < '!' or > '~')) {
                throw new InvalidOperationException("The Voice HTTP secret could not be resolved.");
            }
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", credential.ApiKey);
        }
        if (revalidate is not null) {
            await revalidate(token);
        }
        token.ThrowIfCancellationRequested();
        var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
        if (!response.IsSuccessStatusCode) {
            response.Dispose();
            throw new HttpRequestException($"Voice HTTP returned status {(int)response.StatusCode}.", null, response.StatusCode);
        }
        return response;
    }

    public static HttpClient CreateClient() => new(new SocketsHttpHandler {
        AllowAutoRedirect = false,
        UseCookies = false,
        UseProxy = false,
        ConnectTimeout = TimeSpan.FromSeconds(10),
        PooledConnectionLifetime = TimeSpan.FromMinutes(2),
        ConnectCallback = ConnectAsync
    }) { Timeout = Timeout.InfiniteTimeSpan };

    private static async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken token) {
        var endpoint = context.DnsEndPoint;
        var local = VoiceHttpConfiguration.IsLoopback(endpoint.Host);
        var addresses = await Dns.GetHostAddressesAsync(endpoint.Host, token);
        if (addresses.Length == 0 || addresses.Any(ip => local ? !IPAddress.IsLoopback(ip) : !IsPrivate(ip))) {
            throw new HttpRequestException("Voice HTTP requires a loopback or private network destination.");
        }
        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try {
            await socket.ConnectAsync(addresses, endpoint.Port, token);
            return new NetworkStream(socket, ownsSocket: true);
        } catch {
            socket.Dispose();
            throw;
        }
    }

    private static bool IsPrivate(IPAddress address) {
        var bytes = (address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address).GetAddressBytes();
        return bytes.Length == 4
            ? bytes is [10, ..] or [172, >= 16 and <= 31, ..] or [192, 168, ..]
            : (bytes[0] & 0xfe) == 0xfc;
    }
}
