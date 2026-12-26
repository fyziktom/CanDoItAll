using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using CanDoItAll.AgentFramework.ProviderHistory;

namespace CanDoItAll.AgentFramework.Providers;

internal static class ProviderStreamingProtocol
{
    private const int MaximumFrameCharacters = 1_048_576;
    private const int MaximumProviderEvents = 100_000;
    private const int ReadBlockSize = 1024;
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private static readonly Encoding[] DetectedEncodings = [
        Encoding.UTF32, new UTF32Encoding(bigEndian: true, byteOrderMark: true),
        Encoding.Unicode, Encoding.BigEndianUnicode, Encoding.UTF8
    ];

    public static async IAsyncEnumerable<ProviderChatStreamingUpdate> ReadOpenAiChatCompletionsAsync(
        Stream stream,
        ProviderChatCompletionRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var model = request.Model;
        var requireComplete = request.RequireCompleteResponse;
        var finishReason = string.Empty;
        var inputTokens = 0;
        var outputTokens = 0;
        var cachedInputTokens = 0;
        HistoryUsage? observedUsage = null;
        var usageOnLastFrame = false;
        var terminalMarkerReceived = false;
        await foreach (var data in ReadSseDataAsync(stream, requireComplete, cancellationToken).ConfigureAwait(false))
        {
            if (string.Equals(data, "[DONE]", StringComparison.Ordinal))
            {
                terminalMarkerReceived = true;
                break;
            }

            using var document = ParseFrame(data, "OpenAI chat completion");
            var root = document.RootElement;
            ThrowOnError(root, "OpenAI chat completion");
            usageOnLastFrame = false;
            var reportedModel = ProviderDriverJson.ReadString(root, "model");
            if (!string.IsNullOrWhiteSpace(reportedModel))
            {
                model = reportedModel;
            }

            if (root.TryGetProperty("usage", out var usage) && usage.ValueKind == JsonValueKind.Object)
            {
                inputTokens = ProviderDriverJson.ReadInt(usage, "prompt_tokens");
                outputTokens = ProviderDriverJson.ReadInt(usage, "completion_tokens");
                cachedInputTokens = ProviderDriverProtocol.ReadChatCompletionsCachedTokens(usage);
                observedUsage = ProviderObservedUsage.ChatCompletions(usage);
                usageOnLastFrame = true;
                yield return new ProviderChatUsageObserved(observedUsage);
            }

            if (!root.TryGetProperty("choices", out var choices) || choices.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            foreach (var choice in choices.EnumerateArray())
            {
                if (requireComplete && (finishReason.Length != 0 || choices.GetArrayLength() != 1 ||
                    !choice.TryGetProperty("index", out var position) || position.GetInt32() != 0)) {
                    throw new InvalidOperationException("The streamed choice could not be identified.");
                }
                if (choice.TryGetProperty("index", out var index) && index.TryGetInt32(out var indexValue) && indexValue != 0)
                {
                    continue;
                }

                var reportedFinishReason = ProviderDriverJson.ReadString(choice, "finish_reason");
                if (!string.IsNullOrWhiteSpace(reportedFinishReason))
                {
                    finishReason = reportedFinishReason;
                }

                if (!choice.TryGetProperty("delta", out var delta) || delta.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                if (requireComplete) {
                    RequireText(delta);
                }
                var text = ProviderDriverJson.ReadString(delta, "content");
                if (!string.IsNullOrEmpty(text))
                {
                    yield return new ProviderChatTextDelta(text);
                }
            }
        }

        if (terminalMarkerReceived && usageOnLastFrame && ProviderDriverProtocol.IsChatTerminal(finishReason) && observedUsage is not null) {
            request.ConfirmUsage?.Invoke(observedUsage);
        } else if (observedUsage?.State == HistoryUsageState.Complete) {
            observedUsage = observedUsage with { State = HistoryUsageState.Partial };
        }
        if (!terminalMarkerReceived || requireComplete && finishReason != "stop")
        {
            throw new InvalidOperationException("OpenAI chat completion stream ended without its terminal marker.");
        }

        yield return new ProviderChatCompleted(
            model,
            inputTokens,
            outputTokens,
            string.IsNullOrWhiteSpace(finishReason) ? "completed" : finishReason)
        {
            ObservedUsage = observedUsage,
            CachedInputTokens = cachedInputTokens
        };
    }

    public static async IAsyncEnumerable<ProviderChatStreamingUpdate> ReadOpenAiResponsesAsync(
        Stream stream,
        ProviderChatCompletionRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var requireComplete = request.RequireCompleteResponse;
        await foreach (var data in ReadSseDataAsync(stream, requireComplete, cancellationToken).ConfigureAwait(false))
        {
            if (string.Equals(data, "[DONE]", StringComparison.Ordinal))
            {
                break;
            }

            using var document = ParseFrame(data, "OpenAI response");
            var root = document.RootElement;
            ThrowOnError(root, "OpenAI response");
            var type = ProviderDriverJson.ReadString(root, "type");
            if (type is "response.output_text.delta" or "response.refusal.delta")
            {
                var text = ProviderDriverJson.ReadString(root, "delta");
                if (!requireComplete && !string.IsNullOrEmpty(text))
                {
                    yield return new ProviderChatTextDelta(text);
                }

                continue;
            }

            if (type == "error")
            {
                throw new InvalidOperationException("OpenAI response stream reported a terminal failure.");
            }

            if (type is not ("response.completed" or "response.incomplete" or "response.failed"))
            {
                continue;
            }

            var response = root.TryGetProperty("response", out var responseElement) &&
                           responseElement.ValueKind == JsonValueKind.Object
                ? responseElement
                : root;
            var model = ProviderDriverJson.ReadString(response, "model");
            var status = ProviderDriverJson.ReadString(response, "status");
            var usage = response.TryGetProperty("usage", out var usageElement) &&
                        usageElement.ValueKind == JsonValueKind.Object
                ? usageElement
                : default;
            var observed = ProviderObservedUsage.Responses(usage);
            if ((type, status) is ("response.completed", "completed") or ("response.incomplete", "incomplete") or ("response.failed", "failed")) {
                request.ConfirmUsage?.Invoke(observed);
            }
            if (type != "response.completed") {
                throw new InvalidOperationException("OpenAI response stream reported a terminal failure.");
            }
            if (requireComplete) {
                yield return new ProviderChatUsageObserved(observed);
                DecisionTransport.EnsureComplete(response, true);
                var output = response.GetProperty("output").EnumerateArray();
                if (output.Any(item => item.GetProperty("type").GetString() is not ("message" or "reasoning"))) {
                    throw new InvalidOperationException("The protected response contains an unsupported item.");
                }
                var message = output.Single(item => item.GetProperty("type").GetString() == "message");
                var text = message.GetProperty("content")[0].GetProperty("text").GetString();
                if (!string.IsNullOrEmpty(text)) {
                    yield return new ProviderChatTextDelta(text);
                }
            }
            yield return new ProviderChatCompleted(
                string.IsNullOrWhiteSpace(model) ? request.Model : model,
                usage.ValueKind == JsonValueKind.Object ? ProviderDriverJson.ReadInt(usage, "input_tokens") : 0,
                usage.ValueKind == JsonValueKind.Object ? ProviderDriverJson.ReadInt(usage, "output_tokens") : 0,
                string.IsNullOrWhiteSpace(status) ? "completed" : status)
            {
                ObservedUsage = observed,
                CachedInputTokens = ReadResponsesCachedTokens(usage)
            };
            yield break;
        }

        throw new InvalidOperationException("OpenAI response stream ended without a completed event.");
    }

    public static async IAsyncEnumerable<ProviderChatStreamingUpdate> ReadOllamaAsync(
        Stream stream,
        ProviderChatCompletionRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var requireComplete = request.RequireCompleteResponse;
        await foreach (var data in ReadNdjsonAsync(stream, requireComplete, cancellationToken).ConfigureAwait(false))
        {
            using var document = ParseFrame(data, "Ollama chat completion");
            var root = document.RootElement;
            ThrowOnError(root, "Ollama chat completion");
            var completed = root.TryGetProperty("done", out var done) && done.ValueKind == JsonValueKind.True;
            var observed = completed ? ProviderObservedUsage.Ollama(root) : null;
            if (observed is not null) {
                request.ConfirmUsage?.Invoke(observed);
            }
            if (root.TryGetProperty("message", out var message) && message.ValueKind == JsonValueKind.Object)
            {
                if (requireComplete) {
                    RequireText(message);
                }
                var text = ProviderDriverJson.ReadString(message, "content");
                if (!string.IsNullOrEmpty(text))
                {
                    yield return new ProviderChatTextDelta(text);
                }
            }

            if (observed is null)
            {
                continue;
            }

            var model = ProviderDriverJson.ReadString(root, "model");
            var finishReason = ProviderDriverJson.ReadString(root, "done_reason");
            if (requireComplete && finishReason != "stop") {
                yield return new ProviderChatUsageObserved(observed);
                throw new InvalidOperationException("Ollama did not confirm a complete response.");
            }
            yield return new ProviderChatCompleted(
                string.IsNullOrWhiteSpace(model) ? request.Model : model,
                ProviderDriverJson.ReadInt(root, "prompt_eval_count"),
                ProviderDriverJson.ReadInt(root, "eval_count"),
                string.IsNullOrWhiteSpace(finishReason) ? "completed" : finishReason) {
                ObservedUsage = observed
            };
            yield break;
        }

        throw new InvalidOperationException("Ollama chat completion stream ended without a completed frame.");
    }

    private static void RequireText(JsonElement message) {
        if (message.TryGetProperty("tool_calls", out var tools) && tools.ValueKind != JsonValueKind.Null &&
                (tools.ValueKind != JsonValueKind.Array || tools.GetArrayLength() != 0) ||
            message.TryGetProperty("function_call", out var function) && function.ValueKind != JsonValueKind.Null ||
            message.TryGetProperty("refusal", out var refusal) && refusal.ValueKind != JsonValueKind.Null) {
            throw new InvalidOperationException("The protected response contains an unsupported item.");
        }
    }

    private static async IAsyncEnumerable<string> ReadSseDataAsync(
        Stream stream,
        bool requireComplete,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        StringBuilder? data = null;
        var eventCount = 0;
        await foreach (var line in ReadLinesAsync(stream, requireComplete, cancellationToken).ConfigureAwait(false))
        {
            if (line.Length == 0)
            {
                if (data is not null)
                {
                    EnsureEventCount(++eventCount);
                    yield return data.ToString().TrimEnd('\n');
                    data = null;
                }

                continue;
            }

            if (!line.StartsWith("data:", StringComparison.Ordinal))
            {
                continue;
            }

            var value = line.AsSpan(5);
            if (!value.IsEmpty && value[0] == ' ')
            {
                value = value[1..];
            }

            data ??= new StringBuilder();
            EnsureFrameBound(data.Length + (data.Length == 0 ? 0 : 1) + value.Length);
            if (data.Length > 0)
            {
                data.Append('\n');
            }

            data.Append(value);
        }

        if (data is not null)
        {
            EnsureEventCount(++eventCount);
            yield return data.ToString().TrimEnd('\n');
        }
    }

    internal static async IAsyncEnumerable<string> ReadNdjsonAsync(
        Stream stream,
        bool requireComplete,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var eventCount = 0;
        await foreach (var line in ReadLinesAsync(stream, requireComplete, cancellationToken).ConfigureAwait(false))
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            EnsureEventCount(++eventCount);
            yield return line;
        }
    }

    private static async ValueTask<(Decoder Decoder, int Count, int Offset)> DetectEncodingAsync(
        Stream stream, byte[] bytes, int count, CancellationToken cancellationToken) {
        // Match StreamReader's BOM detection on unprotected streams, including fragmented preambles.
        if (count > 0 && bytes[0] is 0x00 or 0xef or 0xfe or 0xff) {
            while (count < 4) {
                var more = await stream.ReadAsync(bytes.AsMemory(count), cancellationToken).ConfigureAwait(false);
                if (more == 0) {
                    break;
                }
                count += more;
            }
            foreach (var encoding in DetectedEncodings) {
                if (bytes.AsSpan(0, count).StartsWith(encoding.Preamble)) {
                    return (encoding.GetDecoder(), count, encoding.Preamble.Length);
                }
            }
        }
        return (Encoding.UTF8.GetDecoder(), count, 0);
    }

    private static async IAsyncEnumerable<string> ReadLinesAsync(Stream stream, bool requireComplete,
        [EnumeratorCancellation] CancellationToken cancellationToken) {
        var bytes = new byte[ReadBlockSize];
        var block = new char[Encoding.UTF8.GetMaxCharCount(ReadBlockSize)];
        var decoder = requireComplete ? StrictUtf8.GetDecoder() : null;
        StringBuilder? partial = null;
        var skipLf = false;
        var ended = false;
        while (!ended) {
            var count = await stream.ReadAsync(bytes.AsMemory(), cancellationToken).ConfigureAwait(false);
            var offset = 0;
            if (decoder is null) {
                (decoder, count, offset) = await DetectEncodingAsync(stream, bytes, count, cancellationToken).ConfigureAwait(false);
            }
            ended = count == 0;
            var read = decoder.GetChars(bytes.AsSpan(offset, count - offset), block, flush: ended);
            if (read == 0) {
                continue;
            }
            var start = skipLf && block[0] == '\n' ? 1 : 0;
            skipLf = false;
            while (start < read) {
                cancellationToken.ThrowIfCancellationRequested();
                var length = block.AsSpan(start, read - start).IndexOfAny('\r', '\n');
                if (length < 0) {
                    EnsureFrameBound((partial?.Length ?? 0) + read - start);
                    (partial ??= new StringBuilder()).Append(block, start, read - start);
                    break;
                }
                EnsureFrameBound((partial?.Length ?? 0) + length);
                var line = partial is null ? new string(block, start, length) : partial.Append(block, start, length).ToString();
                partial = null;
                start += length + 1;
                if (block[start - 1] == '\r') {
                    skipLf = start == read;
                    if (!skipLf && block[start] == '\n') {
                        start++;
                    }
                }
                yield return line;
            }
        }
        if (partial is not null) {
            yield return partial.ToString();
        }
    }

    private static JsonDocument ParseFrame(string data, string protocol)
    {
        try
        {
            return JsonDocument.Parse(data);
        }
        catch (JsonException exception)
        {
            throw new InvalidOperationException($"{protocol} stream contained malformed JSON.", exception);
        }
    }

    private static void ThrowOnError(JsonElement root, string protocol)
    {
        if (root.TryGetProperty("error", out var error) && error.ValueKind is not JsonValueKind.Null and not JsonValueKind.Undefined)
        {
            throw new InvalidOperationException($"{protocol} stream reported a provider error.");
        }
    }

    private static int ReadResponsesCachedTokens(JsonElement usage)
    {
        if (usage.ValueKind != JsonValueKind.Object ||
            !usage.TryGetProperty("input_tokens_details", out var details) ||
            details.ValueKind != JsonValueKind.Object)
        {
            return 0;
        }

        return ProviderDriverJson.ReadInt(details, "cached_tokens");
    }

    private static void EnsureFrameBound(int characterCount)
    {
        if (characterCount > MaximumFrameCharacters)
        {
            throw new InvalidOperationException("Provider stream frame exceeded the configured size limit.");
        }
    }

    private static void EnsureEventCount(int eventCount)
    {
        if (eventCount > MaximumProviderEvents)
        {
            throw new InvalidOperationException("Provider stream exceeded the configured event limit.");
        }
    }
}
