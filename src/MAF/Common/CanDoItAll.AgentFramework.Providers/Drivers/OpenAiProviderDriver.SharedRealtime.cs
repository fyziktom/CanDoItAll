using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using CanDoItAll.AgentFramework.Models;

namespace CanDoItAll.AgentFramework.Providers;

public sealed partial class OpenAiProviderDriver {
    private static readonly JsonSerializerOptions MediaResponse = new(JsonSerializerDefaults.Web) {
        PropertyNameCaseInsensitive = false,
        AllowDuplicateProperties = false
    };

    private sealed record LiveSession(Guid SessionId, DateTimeOffset ExpiresAtUtc);
    private sealed record LiveTranscript(string Model, string Text);

    private async Task<ProviderSpeechToTextResult> TranscribeSharedRealtimeAsync(
        ProviderSpeechToTextRequest request, CancellationToken token) {
        var provider = request.Provider;
        if (request.Audio.Count != 0 || request.Prompt.Length != 0 || request.LivePcmFrames is null ||
            request.RevalidateAsync is null || provider.SharedMedia is null ||
            request.Language.Length > 32 || request.Language.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-')) {
            throw new InvalidOperationException("This shared live transcription request is not supported.");
        }
        var client = ResolveHttpClient(provider);
        await request.RevalidateAsync(token).ConfigureAwait(false);
        using var open = new HttpRequestMessage { Method = HttpMethod.Post };
        open.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ResolveCredential(provider).ApiKey);
        await BindSharedMediaAsync(open, provider, request.Model, AgentProviderOperationKind.TranscribeRealtimeSpeech, token)
            .ConfigureAwait(false);
        var sessions = new Uri(open.RequestUri!.AbsoluteUri + "/sessions", UriKind.Absolute);
        open.RequestUri = sessions;
        if (request.PartialTranscript is not null && sessions.Scheme == Uri.UriSchemeHttps) {
            open.Version = HttpVersion.Version20;
            open.VersionPolicy = HttpVersionPolicy.RequestVersionOrLower;
        }
        await request.RevalidateAsync(token).ConfigureAwait(false);
        using var ticket = await client.SendAsync(open, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        await ticket.Content.LoadIntoBufferAsync(4096, token).ConfigureAwait(false);
        await EnsureSuccessAsync(ticket, "Shared live session", provider, token).ConfigureAwait(false);
        var session = JsonSerializer.Deserialize<LiveSession>(await ticket.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false), MediaResponse);
        if (session is null || session.SessionId == Guid.Empty || session.ExpiresAtUtc == default) {
            throw new InvalidOperationException("Invalid shared live session.");
        }

        using var upload = new HttpRequestMessage(HttpMethod.Post, $"{sessions.AbsoluteUri}/{session.SessionId:D}/audio");
        // HTTP/1.1 finishes the upload before exposing the response to HttpClient.
        var duplex = request.PartialTranscript is not null && ticket.Version.Major >= 2;
        if (duplex) {
            upload.Version = ticket.Version;
            upload.VersionPolicy = HttpVersionPolicy.RequestVersionExact;
            upload.Headers.Accept.Add(new(VoiceRealtimeEvent.ContentType));
        }
        upload.Headers.Authorization = open.Headers.Authorization;
        upload.Headers.Add(SharedMediaRoute.ModelHeader, request.Model);
        upload.Headers.Add(SharedMediaRoute.RevisionHeader, provider.SharedMedia.Revision);
        if (request.Language.Length != 0) {
            upload.Headers.Add(SharedMediaRoute.LanguageHeader, request.Language);
        }
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token);
        var content = new PcmContent(request.LivePcmFrames, request.RevalidateAsync, lifetime.Token);
        upload.Content = content;
        content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        await request.RevalidateAsync(token).ConfigureAwait(false);
        try {
            using var response = await client.SendAsync(upload, HttpCompletionOption.ResponseHeadersRead, lifetime.Token).ConfigureAwait(false);
            await EnsureSuccessAsync(response, "Shared live transcription", provider, token).ConfigureAwait(false);
            if (duplex && response.Content.Headers.ContentType?.MediaType == VoiceRealtimeEvent.ContentType) {
                await using var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
                return await ReadSharedTranscriptAsync(stream, request.Model, request.PartialTranscript!, request.RevalidateAsync,
                    () => content.Completed, token).ConfigureAwait(false);
            }
            await response.Content.LoadIntoBufferAsync(4 * 1024 * 1024, token).ConfigureAwait(false);
            var result = JsonSerializer.Deserialize<LiveTranscript>(await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false), MediaResponse);
            if (!content.Completed || result is null || result.Model != request.Model || string.IsNullOrWhiteSpace(result.Text)) {
                throw new InvalidOperationException("Invalid shared live transcript.");
            }
            await request.RevalidateAsync(token).ConfigureAwait(false);
            return new(request.Model, result.Text);
        } finally {
            await lifetime.CancelAsync().ConfigureAwait(false);
            await content.WaitForUploadAsync().ConfigureAwait(false);
        }
    }

    internal static async Task<ProviderSpeechToTextResult> ReadSharedTranscriptAsync(Stream stream, string model, Action<string> preview,
        Func<CancellationToken, ValueTask> verify, Func<bool> uploaded, CancellationToken token) {
        string? transcript = null;
        var remaining = 4 * 1024 * 1024;
        await foreach (var line in ProviderStreamingProtocol.ReadNdjsonAsync(stream, true, token).ConfigureAwait(false)) {
            if (transcript is not null || line.Length > remaining) {
                throw new InvalidOperationException("Unexpected shared transcription event.");
            }
            remaining -= line.Length;
            var update = JsonSerializer.Deserialize<VoiceRealtimeEvent>(line, MediaResponse);
            switch (update) {
                case { Type: VoiceRealtimeEvent.Partial, Text: { Length: > 0 and <= 1024 } text, Model: null, Status: null }:
                    await verify(token).ConfigureAwait(false);
                    preview(text);
                    break;
                case { Type: VoiceRealtimeEvent.Final, Status: null } when uploaded() && update.Model == model && !string.IsNullOrWhiteSpace(update.Text):
                    transcript = update.Text;
                    break;
                case { Type: VoiceRealtimeEvent.Error, Status: >= 400 and <= 599 }:
                    throw new HttpRequestException("Shared live transcription failed.", null, (HttpStatusCode)update.Status.Value);
                default:
                    throw new InvalidOperationException("Invalid shared live transcription event.");
            }
        }
        if (transcript is null) {
            throw new InvalidOperationException("Incomplete shared live transcription.");
        }
        await verify(token).ConfigureAwait(false);
        return new(model, transcript);
    }

    private sealed class PcmContent(IAsyncEnumerable<byte[]> frames, Func<CancellationToken, ValueTask> verify,
        CancellationToken requestToken) : HttpContent {
        private readonly TaskCompletionSource finished = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int started;
        public bool Completed { get; private set; }

        public Task WaitForUploadAsync() => Interlocked.Exchange(ref started, 1) == 0 ? Task.CompletedTask : finished.Task;

        protected override bool TryComputeLength(out long length) {
            length = 0;
            return false;
        }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            SerializeToStreamAsync(stream, context, requestToken);

        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken cancellationToken) {
            if (Interlocked.Exchange(ref started, 1) != 0) {
                throw new InvalidOperationException("Live microphone input cannot be replayed.");
            }
            try {
                await UploadAsync(stream, cancellationToken).ConfigureAwait(false);
                Completed = true;
            } finally {
                finished.TrySetResult();
            }
        }

        private async Task UploadAsync(Stream stream, CancellationToken cancellationToken) {
            const int bytesPerSecond = 24000 * sizeof(short);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, requestToken);
            var token = linked.Token;
            var total = 0;
            await foreach (var frame in frames.WithCancellation(token).ConfigureAwait(false)) {
                if (frame.Length is 0 or > 65536 || frame.Length % 2 != 0 || frame.Length > 120 * bytesPerSecond - total) {
                    throw new InvalidOperationException("Invalid live PCM frame or recording length.");
                }
                total += frame.Length;
                await verify(token).ConfigureAwait(false);
                await stream.WriteAsync(frame, token).ConfigureAwait(false);
                await stream.FlushAsync(token).ConfigureAwait(false);
            }
            if (total < bytesPerSecond / 10) {
                throw new InvalidOperationException("At least 100 ms of audio is required.");
            }
            await verify(token).ConfigureAwait(false);
        }
    }
}
