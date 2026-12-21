using System.Text.Json;
using CanDoItAll.AgentFramework.Llm.Abstractions;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Providers;

namespace CanDoItAll.AgentFramework.Llm.ProviderRuntime;

internal sealed class OpenAiBatchDecoder(Guid[] ids, string model, int maximumOutputTokens) {
    private static readonly JsonDocumentOptions Json = new() { AllowDuplicateProperties = false, MaxDepth = 32 };
    private readonly Dictionary<Guid, RemoteBatchOutput> rows = [];
    private readonly HashSet<Guid> expected = [.. ids];

    public static RemoteBatchStatus Status(byte[] data, ProviderTransportKind transport, Guid operationId,
        RemoteBatchUpload upload, string? batchId) {
        try {
            using var document = JsonDocument.Parse(data, Json);
            var body = document.RootElement;
            var id = body.GetProperty("id").GetString();
            if (!OpenAiBatchTransport.ValidBatchId(id) || batchId is not null && id != batchId ||
                body.GetProperty("input_file_id").GetString() != upload.InputFileId ||
                body.GetProperty("metadata").GetProperty(OpenAiBatchTransport.OperationMetadataKey).GetString() != operationId.ToString("N") ||
                body.GetProperty("endpoint").GetString() != OpenAiBatchTransport.Endpoint(transport)) {
                throw new RemoteBatchException(RemoteBatchFailure.BindingChanged);
            }
            var state = body.GetProperty("status").GetString() switch {
                "validating" => RemoteBatchState.Validating,
                "in_progress" => RemoteBatchState.InProgress,
                "finalizing" => RemoteBatchState.Finalizing,
                "cancelling" => RemoteBatchState.Cancelling,
                "completed" => RemoteBatchState.Completed,
                "failed" => RemoteBatchState.Failed,
                "cancelled" => RemoteBatchState.Cancelled,
                "expired" => RemoteBatchState.Expired,
                _ => throw Invalid()
            };
            var completed = 0;
            var failed = 0;
            if (body.TryGetProperty("request_counts", out var counts) && counts.ValueKind != JsonValueKind.Null) {
                completed = counts.GetProperty("completed").GetInt32();
                failed = counts.GetProperty("failed").GetInt32();
                var total = counts.GetProperty("total").GetInt32();
                if (completed < 0 || failed < 0 || (long)completed + failed > total || total > RemoteBatchPolicy.MaximumItems) {
                    throw Invalid();
                }
            }
            var output = FileId(body, "output_file_id");
            var error = FileId(body, "error_file_id");
            if (output == upload.InputFileId || error == upload.InputFileId || output is not null && error == output) {
                throw Invalid();
            }
            return new(new(id!, upload), state, completed, failed, output, error);
        } catch (Exception exception) when (Malformed(exception)) {
            throw Invalid();
        }
    }

    private static string? FileId(JsonElement root, string name) {
        if (!root.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null) {
            return null;
        }
        var id = value.GetString();
        return OpenAiBatchTransport.ValidFileId(id) ? id : throw Invalid();
    }

    public void AddFile(ProviderProfile profile, ReadOnlyMemory<byte> data) {
        while (data.Length > 0) {
            var index = data.Span.IndexOf((byte)'\n');
            var line = index < 0 ? data : data[..index];
            data = index < 0 ? default : data[(index + 1)..];
            if (line.Length is 0 or > 256 * 1024) {
                throw Invalid();
            }
            try {
                using var document = JsonDocument.Parse(line, Json);
                var item = document.RootElement;
                var customId = item.GetProperty("custom_id").GetString();
                if (!Guid.TryParseExact(customId, "N", out var id) || customId != id.ToString("N") ||
                    !expected.Contains(id) || rows.ContainsKey(id)) {
                    throw Invalid();
                }
                rows.Add(id, Decode(profile, id, item));
            } catch (Exception error) when (Malformed(error)) {
                throw Invalid();
            }
        }
    }

    public IReadOnlyList<RemoteBatchOutput> Finish(RemoteBatchState state) {
        var missing = state switch {
            RemoteBatchState.Cancelled => RemoteBatchError.Cancelled,
            RemoteBatchState.Expired => RemoteBatchError.Expired,
            RemoteBatchState.Failed => RemoteBatchError.Failed,
            _ => RemoteBatchError.Missing
        };
        return ids.Select(id => rows.GetValueOrDefault(id) ?? new RemoteBatchOutput(id, null, null, null, missing, null)).ToArray();
    }

    private RemoteBatchOutput Decode(ProviderProfile profile, Guid id, JsonElement item) {
        LlmUsage? usage = null;
        decimal? price = null;
        string? requestId = null;
        RemoteBatchOutput Failure(RemoteBatchError error) => new(id, null, usage, price, error, requestId);
        try {
            var response = item.GetProperty("response");
            if (item.TryGetProperty("error", out var error) && error.ValueKind != JsonValueKind.Null) {
                if (response.ValueKind != JsonValueKind.Null) {
                    return Failure(RemoteBatchError.InvalidResponse);
                }
                return Failure(error.GetProperty("code").GetString() switch {
                    "batch_expired" => RemoteBatchError.Expired,
                    "batch_cancelled" => RemoteBatchError.Cancelled,
                    _ => RemoteBatchError.Failed
                });
            }
            if (response.TryGetProperty("request_id", out var request) && request.GetString() is { } identifier) {
                if (identifier.Length is < 1 or > 160 || !identifier.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-')) {
                    return Failure(RemoteBatchError.InvalidResponse);
                }
                requestId = identifier;
            }
            if (response.GetProperty("status_code").GetInt32() != 200) {
                return Failure(RemoteBatchError.Failed);
            }
            var body = response.GetProperty("body");
            if (!RemoteBatchPolicy.MatchesResponseModel(model, body.GetProperty("model").GetString()!)) {
                return Failure(RemoteBatchError.InvalidResponse);
            }
            var responses = profile.Transport == ProviderTransportKind.Responses;
            if (body.TryGetProperty("usage", out var reported) && reported.ValueKind != JsonValueKind.Null) {
                var input = reported.GetProperty(responses ? "input_tokens" : "prompt_tokens").GetInt32();
                var output = reported.GetProperty(responses ? "output_tokens" : "completion_tokens").GetInt32();
                var cached = reported.TryGetProperty(responses ? "input_tokens_details" : "prompt_tokens_details", out var details) &&
                    details.ValueKind == JsonValueKind.Object && details.TryGetProperty("cached_tokens", out var cachedTokens)
                    ? cachedTokens.GetInt32() : (int?)null;
                if (input < 1 || output < 0 || cached < 0 || cached > input) {
                    return Failure(RemoteBatchError.InvalidResponse);
                }
                usage = new(input, output, cached ?? 0);
                if (cached.HasValue) {
                    price = RemoteBatchPolicy.ActualCostUsd(profile, model, input, cached.Value, output);
                }
                if (output > maximumOutputTokens) {
                    return Failure(RemoteBatchError.InvalidResponse);
                }
            }
            var (text, issue) = responses ? ResponsesText(body) : ChatText(body);
            if (issue.HasValue) {
                return Failure(issue.Value);
            }
            if (string.IsNullOrWhiteSpace(text) || text.Length > RemoteBatchPolicy.MaximumTextLength) {
                return Failure(RemoteBatchError.InvalidResponse);
            }
            return new(id, text, usage, price, null, requestId);
        } catch (Exception error) when (Malformed(error)) {
            return Failure(RemoteBatchError.InvalidResponse);
        }
    }

    private static (string?, RemoteBatchError?) ChatText(JsonElement body) {
        var choices = body.GetProperty("choices");
        if (choices.GetArrayLength() != 1) {
            return (null, RemoteBatchError.InvalidResponse);
        }
        var choice = choices[0];
        var message = choice.GetProperty("message");
        if (message.TryGetProperty("refusal", out var refusal) && refusal.ValueKind != JsonValueKind.Null) {
            return (null, RemoteBatchError.Refused);
        }
        return choice.GetProperty("finish_reason").GetString() switch {
            "stop" => (message.GetProperty("content").GetString(), null),
            "length" => (null, RemoteBatchError.Truncated),
            "content_filter" => (null, RemoteBatchError.Refused),
            _ => (null, RemoteBatchError.InvalidResponse)
        };
    }

    private static (string?, RemoteBatchError?) ResponsesText(JsonElement body) {
        var state = body.GetProperty("status").GetString();
        if (state != "completed") {
            return (null, state == "incomplete" ? RemoteBatchError.Truncated : RemoteBatchError.Failed);
        }
        var output = body.GetProperty("output").EnumerateArray().Where(part => part.GetProperty("type").GetString() != "reasoning").ToArray();
        if (output.Length != 1 || output[0].GetProperty("type").GetString() != "message" ||
            output[0].GetProperty("status").GetString() != "completed") {
            return (null, RemoteBatchError.InvalidResponse);
        }
        var content = output[0].GetProperty("content");
        if (content.GetArrayLength() != 1) {
            return (null, RemoteBatchError.InvalidResponse);
        }
        return content[0].GetProperty("type").GetString() switch {
            "output_text" => (content[0].GetProperty("text").GetString(), null),
            "refusal" => (null, RemoteBatchError.Refused),
            _ => (null, RemoteBatchError.InvalidResponse)
        };
    }

    private static bool Malformed(Exception error) => error is JsonException or InvalidOperationException
        or KeyNotFoundException or FormatException or OverflowException or ArgumentException;

    private static RemoteBatchException Invalid() => new(RemoteBatchFailure.InvalidResponse);
}
