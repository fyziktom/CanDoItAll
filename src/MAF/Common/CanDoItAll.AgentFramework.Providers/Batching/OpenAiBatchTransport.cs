using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CanDoItAll.AgentFramework.Models;
using ActionKind = CanDoItAll.AgentFramework.Providers.ProviderRemoteBatchAction;
using Failure = CanDoItAll.AgentFramework.Providers.ProviderRemoteBatchFailure;

namespace CanDoItAll.AgentFramework.Providers;

public static class OpenAiBatchTransport {
    private const string Root = "https://api.openai.com/v1";
    private const int RetentionSeconds = 48 * 60 * 60;
    private const int MaximumStatusBytes = 1024 * 1024;
    private const int MaximumFileBytes = 16 * 1024 * 1024;
    public const string OperationMetadataKey = "operation_id";

    public static string Endpoint(ProviderTransportKind transport) => transport switch {
        ProviderTransportKind.Responses => "/v1/responses",
        ProviderTransportKind.ChatCompletions => "/v1/chat/completions",
        _ => throw new ProviderRemoteBatchException(Failure.InvalidRequest)
    };

    public static bool ValidFileId(string? id) => ValidId(id, "file-") || ValidId(id, "file_");
    public static bool ValidBatchId(string? id) => ValidId(id, "batch_");

    private static bool ValidId(string? id, string prefix) => id is { Length: <= 160 } && id.Length > prefix.Length &&
        id.StartsWith(prefix, StringComparison.Ordinal) && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-');

    internal static async Task<ProviderRemoteBatchReply> ExecuteAsync(HttpClient client, IProviderDriverCredentialResolver resolver,
        ProviderRemoteBatchRequest request, CancellationToken token) {
        token.ThrowIfCancellationRequested();
        if (!RemoteBatchPolicy.Supports(request.Provider, request.Model) || request.OperationId == Guid.Empty ||
            request.MaxOutputTokens is < RemoteBatchPolicy.MinimumOutputTokens or > RemoteBatchPolicy.MaximumOutputTokens) {
            throw new ProviderRemoteBatchException(Failure.InvalidRequest);
        }
        var credential = resolver.Resolve(request.Provider);
        if (!credential.IsResolved || string.IsNullOrWhiteSpace(credential.ApiKey)) {
            throw new ProviderRemoteBatchException(Failure.MissingCredential);
        }
        if (request.Action != ActionKind.Upload && (!ValidFileId(request.InputFileId) ||
            !MatchesBinding(request, credential.ApiKey))) {
            throw new ProviderRemoteBatchException(Failure.BindingChanged);
        }
        using var message = CreateMessage(request);
        message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", credential.ApiKey);
        message.Headers.Add("X-Client-Request-Id", $"{request.OperationId:N}-{Guid.NewGuid():N}");
        var mayHaveBeenAccepted = request.Action is ActionKind.Submit or ActionKind.Upload;
        token.ThrowIfCancellationRequested();
        try {
            using var response = await client.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NotFound && request.Action == ActionKind.DeleteFile) {
                return new([]);
            }
            if (!response.IsSuccessStatusCode) {
                var rejected = (int)response.StatusCode is >= 400 and < 500 && response.StatusCode != HttpStatusCode.RequestTimeout;
                throw new ProviderRemoteBatchException(rejected ? Failure.Rejected : mayHaveBeenAccepted ? Failure.Uncertain : Failure.Unavailable);
            }
            await response.Content.LoadIntoBufferAsync(request.Action == ActionKind.ReadFile ? MaximumFileBytes : MaximumStatusBytes, token)
                .ConfigureAwait(false);
            var data = await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false);
            if (request.Action is ActionKind.Upload or ActionKind.DeleteFile) {
                using var doc = JsonDocument.Parse(data, new() { AllowDuplicateProperties = false, MaxDepth = 16 });
                var root = doc.RootElement;
                var fileId = root.GetProperty("id").GetString();
                if (request.Action == ActionKind.Upload) {
                    if (!ValidFileId(fileId) || root.GetProperty("purpose").GetString() != "batch" ||
                        root.GetProperty("filename").GetString() != FileName(request)) {
                        throw new ProviderRemoteBatchException(Failure.Uncertain);
                    }
                    return new([], fileId, Convert.ToHexStringLower(Binding(request, credential.ApiKey, fileId!)));
                }
                if (fileId != request.FileId || !root.GetProperty("deleted").GetBoolean()) {
                    throw new ProviderRemoteBatchException(Failure.InvalidResponse);
                }
                return new([]);
            }
            return new(data);
        } catch (OperationCanceledException) when (!mayHaveBeenAccepted && token.IsCancellationRequested) {
            throw;
        } catch (ProviderRemoteBatchException) {
            throw;
        } catch (Exception error) when (error is HttpRequestException or IOException or OperationCanceledException or
            JsonException or InvalidOperationException or KeyNotFoundException) {
            throw new ProviderRemoteBatchException(mayHaveBeenAccepted ? Failure.Uncertain : Failure.Unavailable);
        }
    }

    private static HttpRequestMessage CreateMessage(ProviderRemoteBatchRequest request) => request.Action switch {
        ActionKind.Upload => new(HttpMethod.Post, $"{Root}/files") { Content = UploadContent(request) },
        ActionKind.Submit => new(HttpMethod.Post, $"{Root}/batches") {
            Content = JsonContent.Create(new {
                input_file_id = request.InputFileId,
                endpoint = Endpoint(request.Provider.Transport),
                completion_window = "24h",
                output_expires_after = new { anchor = "created_at", seconds = RetentionSeconds },
                metadata = new Dictionary<string, string> { [OperationMetadataKey] = request.OperationId.ToString("N") }
            })
        },
        ActionKind.Poll when ValidBatchId(request.BatchId) => new(HttpMethod.Get, $"{Root}/batches/{request.BatchId}"),
        ActionKind.Cancel when ValidBatchId(request.BatchId) => new(HttpMethod.Post, $"{Root}/batches/{request.BatchId}/cancel"),
        ActionKind.ReadFile when ValidFileId(request.FileId) => new(HttpMethod.Get, $"{Root}/files/{request.FileId}/content"),
        ActionKind.DeleteFile when ValidFileId(request.FileId) => new(HttpMethod.Delete, $"{Root}/files/{request.FileId}"),
        _ => throw new ProviderRemoteBatchException(Failure.InvalidRequest)
    };

    private static string FileName(ProviderRemoteBatchRequest request) => $"{request.OperationId:N}.jsonl";

    private static MultipartFormDataContent UploadContent(ProviderRemoteBatchRequest request) {
        if (request.Items is not { Count: > 0 and <= RemoteBatchPolicy.MaximumItems } inputs) {
            throw new ProviderRemoteBatchException(Failure.InvalidRequest);
        }
        var ids = new HashSet<Guid>();
        using var stream = new MemoryStream();
        var endpoint = Endpoint(request.Provider.Transport);
        foreach (var item in inputs) {
            if (item is null || item.Id == Guid.Empty || !ids.Add(item.Id)) {
                throw new ProviderRemoteBatchException(Failure.InvalidRequest);
            }
            RemoteBatchPolicy.MaximumInputTokens(request.Model, item.Text, item.Instruction);
            var body = Body(request, item);
            JsonSerializer.Serialize(stream, new { custom_id = item.Id.ToString("N"), method = "POST", url = endpoint, body });
            stream.WriteByte((byte)'\n');
            if (stream.Length > RemoteBatchPolicy.MaximumInputBytes) {
                throw new ProviderRemoteBatchException(Failure.InvalidRequest);
            }
        }
        var file = new ByteArrayContent(stream.GetBuffer(), 0, checked((int)stream.Length));
        file.Headers.ContentType = new("application/jsonl");
        return new MultipartFormDataContent {
            { new StringContent("batch"), "purpose" },
            { new StringContent("created_at"), "expires_after[anchor]" },
            { new StringContent(RetentionSeconds.ToString(CultureInfo.InvariantCulture)), "expires_after[seconds]" },
            { file, "file", FileName(request) }
        };
    }

    private static object Body(ProviderRemoteBatchRequest request, ProviderRemoteBatchInput item) {
        if (request.Provider.Transport == ProviderTransportKind.Responses) {
            var body = new Dictionary<string, object> {
                ["model"] = request.Model, ["input"] = item.Text, ["max_output_tokens"] = request.MaxOutputTokens, ["store"] = false
            };
            if (!string.IsNullOrWhiteSpace(item.Instruction)) {
                body["instructions"] = item.Instruction;
            }
            return body;
        }
        var messages = new List<object>();
        if (!string.IsNullOrWhiteSpace(item.Instruction)) {
            messages.Add(new { role = "system", content = item.Instruction });
        }
        messages.Add(new { role = "user", content = item.Text });
        return new { model = request.Model, messages, max_completion_tokens = request.MaxOutputTokens, store = false };
    }

    private static bool MatchesBinding(ProviderRemoteBatchRequest request, string apiKey) {
        Span<byte> supplied = stackalloc byte[32];
        return request.Binding is { Length: 64 } &&
            Convert.FromHexString(request.Binding.AsSpan(), supplied, out _, out var written) == System.Buffers.OperationStatus.Done &&
            written == supplied.Length &&
            CryptographicOperations.FixedTimeEquals(supplied, Binding(request, apiKey, request.InputFileId!));
    }

    private static byte[] Binding(ProviderRemoteBatchRequest request, string apiKey, string fileId) {
        var data = JsonSerializer.SerializeToUtf8Bytes(new {
            purpose = "OpenAI.Batch.Upload.v1", request.OperationId, request.Provider.Id, request.Provider.Transport,
            request.Model, request.MaxOutputTokens, fileId
        });
        var key = Encoding.UTF8.GetBytes(apiKey);
        try {
            return HMACSHA256.HashData(key, data);
        } finally {
            CryptographicOperations.ZeroMemory(key);
        }
    }
}
