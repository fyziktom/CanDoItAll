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
        await request.RevalidateAsync(token).ConfigureAwait(false);
        using var ticket = await client.SendAsync(open, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        await ticket.Content.LoadIntoBufferAsync(4096, token).ConfigureAwait(false);
        await EnsureSuccessAsync(ticket, "Shared live session", provider, token).ConfigureAwait(false);
        var session = JsonSerializer.Deserialize<LiveSession>(await ticket.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false), MediaResponse);
        if (session is null || session.SessionId == Guid.Empty || session.ExpiresAtUtc == default) {
            throw new InvalidOperationException("Invalid shared live session.");
        }

        using var upload = new HttpRequestMessage(HttpMethod.Post, $"{sessions.AbsoluteUri}/{session.SessionId:D}/audio");
        upload.Headers.Authorization = open.Headers.Authorization;
        upload.Headers.Add(SharedMediaRoute.ModelHeader, request.Model);
        upload.Headers.Add(SharedMediaRoute.RevisionHeader, provider.SharedMedia.Revision);
        if (request.Language.Length != 0) {
            upload.Headers.Add(SharedMediaRoute.LanguageHeader, request.Language);
        }
        upload.Content = new PcmContent(request.LivePcmFrames, request.RevalidateAsync, token);
        upload.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        await request.RevalidateAsync(token).ConfigureAwait(false);
        using var response = await client.SendAsync(upload, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        await response.Content.LoadIntoBufferAsync(4 * 1024 * 1024, token).ConfigureAwait(false);
        await EnsureSuccessAsync(response, "Shared live transcription", provider, token).ConfigureAwait(false);
        var result = JsonSerializer.Deserialize<LiveTranscript>(await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false), MediaResponse);
        if (result is null || result.Model != request.Model || string.IsNullOrWhiteSpace(result.Text)) {
            throw new InvalidOperationException("Invalid shared live transcript.");
        }
        await request.RevalidateAsync(token).ConfigureAwait(false);
        return new(request.Model, result.Text);
    }

    private sealed class PcmContent(IAsyncEnumerable<byte[]> frames, Func<CancellationToken, ValueTask> verify,
        CancellationToken requestToken) : HttpContent {
        private int started;

        protected override bool TryComputeLength(out long length) {
            length = 0;
            return false;
        }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            SerializeToStreamAsync(stream, context, requestToken);

        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken cancellationToken) {
            const int bytesPerSecond = 24000 * sizeof(short);
            if (Interlocked.Exchange(ref started, 1) != 0) {
                throw new InvalidOperationException("Live microphone input cannot be replayed.");
            }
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
