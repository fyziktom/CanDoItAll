using System.Text;
using CanDoItAll.AgentFramework.Llm.Abstractions;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Common;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Ports;
using CanDoItAll.SharedKernel;
using Microsoft.Extensions.Logging;

namespace CanDoItAll.AgentFramework.Llm.SimpleChats.Application;

public sealed class LlmChatStreamingPipeline(
    LlmChatOperationEventJournal eventJournal,
    LlmChatStreamingOptions options,
    TimeProvider timeProvider,
    LlmChatStreamingConsumerState consumerState,
    ILogger<LlmChatStreamingPipeline>? logger = null)
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    public async Task<LlmInvocationResult> ConsumeGuardedAsync(LlmChatOperationId operationId,
        IAsyncEnumerable<LlmStreamingUpdate> updates, PromptOutputMode mode,
        Func<string, bool, CancellationToken, ValueTask<PromptAuthorization>> inspectOutput,
        Func<CancellationToken, ValueTask> confirmPolicy, CancellationToken cancellationToken) {
        if (mode is not (PromptOutputMode.Enforce or PromptOutputMode.Observe)) {
            throw new ArgumentOutOfRangeException(nameof(mode));
        }
        options.Validate();
        var enforce = mode == PromptOutputMode.Enforce;
        using var reservation = enforce ? PromptOutputReservation.TryAcquire() : null;
        if (enforce && reservation is null) {
            throw new LlmChatConversationEngineException(LlmChatErrorCodes.OutputCapacity,
                "Output inspection capacity is exhausted.");
        }

        LlmInvocationResult result;
        var incomplete = false;
        try {
            result = enforce
                ? await CollectAsync(updates, cancellationToken)
                : await ConsumeCoreAsync(operationId, updates, completed => incomplete = !IsComplete(completed),
                    confirmPolicy, cancellationToken);
        } catch {
            try {
                using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(3), timeProvider);
                await inspectOutput(string.Empty, true, cleanup.Token);
            } catch (Exception error) {
                logger?.LogWarning("Incomplete Simple Chat output audit could not be confirmed for {OperationId} ({FailureType}).",
                    operationId.Value, error.GetType().Name);
            }
            throw;
        }
        incomplete |= result.ResponseText.Length > PromptOutputReservation.MaximumCharacters;
        var authorization = await inspectOutput(incomplete ? string.Empty : result.ResponseText, incomplete, cancellationToken);
        if (!authorization.Inspection.Allowed || authorization.OutputMode != mode ||
            authorization.Inspection.Verdict == PromptVerdict.Bypassed) {
            throw Withheld();
        }
        if (enforce) {
            var chunks = LlmChatTextDeltaCoalescer.SplitUtf8Bounded(result.ResponseText, options.MaximumChunkBytes);
            EnsureDeltaEventsWithinBounds(0, chunks.Count);
            foreach (var chunk in chunks) {
                await authorization.RequireCurrentAsync(cancellationToken);
                await eventJournal.AppendTextDeltaAsync(operationId, 1, chunk, timeProvider.GetUtcNow(),
                    cancellationToken, confirmPolicy);
            }
        }
        await authorization.RequireCurrentAsync(cancellationToken);
        return result;
    }

    private async Task<LlmInvocationResult> CollectAsync(IAsyncEnumerable<LlmStreamingUpdate> updates, CancellationToken token) {
        var response = new StringBuilder();
        var limit = Math.Min(Math.Min(PromptOutputReservation.MaximumCharacters, options.MaximumResponseCharacters),
            options.MaximumResponseBytes);
        LlmStreamingCompleted? terminal = null;
        LlmStreamingAttemptStarted? attempt = null;
        await foreach (var update in updates.WithCancellation(token).ConfigureAwait(false)) {
            token.ThrowIfCancellationRequested();
            if (terminal is not null || update.AttemptOrdinal != 1) {
                throw Withheld();
            }
            switch (update) {
                case LlmStreamingAttemptStarted started when attempt is null:
                    attempt = started;
                    break;
                case LlmStreamingTextDelta delta when attempt is not null:
                    if (response.Length > limit - delta.Delta.Length) {
                        ThrowStreamLimit("The protected response exceeded its size limit.");
                    }
                    response.Append(delta.Delta);
                    break;
                case LlmStreamingCompleted completed when attempt is not null && completed.DeliveryMode == attempt.DeliveryMode &&
                    IsComplete(completed):
                    terminal = completed;
                    break;
                case LlmStreamingFailed failed:
                    throw new LlmChatConversationEngineException(MapFailureCode(failed.FailureKind),
                        "The protected stream did not complete.");
                default:
                    throw Withheld();
            }
        }
        if (terminal is null || response.Length == 0) {
            throw Withheld();
        }
        var text = response.ToString();
        try {
            EnsureResponseWithinBounds(text.Length, StrictUtf8.GetByteCount(text));
        } catch (EncoderFallbackException) {
            throw Withheld();
        }
        return new(terminal.Model, text, terminal.Usage);
    }

    private static bool IsComplete(LlmStreamingCompleted value) => value.FinishReason is "stop" or "completed";

    private static LlmChatConversationEngineException Withheld() =>
        new(LlmChatErrorCodes.OutputWithheld, "The model response could not be released.");

    public Task<LlmInvocationResult> ConsumeAsync(
        LlmChatOperationId operationId,
        IAsyncEnumerable<LlmStreamingUpdate> updates,
        CancellationToken cancellationToken = default, Func<CancellationToken, ValueTask>? confirmPolicy = null) =>
        ConsumeCoreAsync(operationId, updates, null, confirmPolicy, cancellationToken);

    private async Task<LlmInvocationResult> ConsumeCoreAsync(
        LlmChatOperationId operationId,
        IAsyncEnumerable<LlmStreamingUpdate> updates,
        Action<LlmStreamingCompleted>? observeCompletion,
        Func<CancellationToken, ValueTask>? confirmPolicy,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(updates);
        options.Validate();
        var response = new StringBuilder();
        var responseBytes = 0;
        var deltaEventCount = 0;
        var coalescer = new LlmChatTextDeltaCoalescer(options);
        var bufferedAttemptOrdinal = 0;
        LlmStreamingFailed? terminalFailure = null;
        await using var enumerator = updates.GetAsyncEnumerator(cancellationToken);
        Task<bool>? moveNextTask = null;
        try
        {
            while (true)
            {
                moveNextTask ??= enumerator.MoveNextAsync().AsTask();
                if (coalescer.HasBufferedContent)
                {
                    var delay = Task.Delay(
                        coalescer.GetRemainingDelay(timeProvider.GetUtcNow()),
                        timeProvider,
                        cancellationToken);
                    if (await Task.WhenAny(moveNextTask, delay).ConfigureAwait(false) == delay)
                    {
                        foreach (var chunk in coalescer.Flush(timeProvider.GetUtcNow()))
                        {
                            await AppendChunkAsync(bufferedAttemptOrdinal, chunk).ConfigureAwait(false);
                        }

                        continue;
                    }
                }

                if (!await moveNextTask.ConfigureAwait(false))
                {
                    break;
                }

                var update = enumerator.Current;
                moveNextTask = null;
                switch (update)
                {
                    case LlmStreamingAttemptStarted:
                        break;
                    case LlmStreamingTextDelta delta:
                        response.Append(delta.Delta);
                        responseBytes = checked(responseBytes + Encoding.UTF8.GetByteCount(delta.Delta));
                        EnsureResponseWithinBounds(response.Length, responseBytes);
                        bufferedAttemptOrdinal = delta.AttemptOrdinal;
                        foreach (var chunk in coalescer.Append(delta.Delta, timeProvider.GetUtcNow()))
                        {
                            await AppendChunkAsync(delta.AttemptOrdinal, chunk).ConfigureAwait(false);
                        }

                        EnsureDeltaEventsWithinBounds(deltaEventCount, coalescer.BufferedChunkCount);

                        break;
                    case LlmStreamingFailed failed:
                        terminalFailure = failed.RetryScheduled ? null : failed;
                        break;
                    case LlmStreamingCompleted completed:
                        observeCompletion?.Invoke(completed);
                        foreach (var chunk in coalescer.Flush(timeProvider.GetUtcNow()))
                        {
                            await AppendChunkAsync(bufferedAttemptOrdinal, chunk).ConfigureAwait(false);
                        }

                        return new LlmInvocationResult(completed.Model, response.ToString(), completed.Usage);
                    default:
                        throw new InvalidOperationException("The streaming provider returned an unknown update.");
                }
            }

            foreach (var chunk in coalescer.Flush(timeProvider.GetUtcNow()))
            {
                await AppendChunkAsync(bufferedAttemptOrdinal, chunk).ConfigureAwait(false);
            }

            throw new LlmChatConversationEngineException(
                terminalFailure is null
                    ? LlmChatErrorCodes.ProviderUnavailable
                    : MapFailureCode(terminalFailure.FailureKind),
                "The streaming LLM invocation did not complete successfully.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            if (moveNextTask is { IsCompleted: false })
            {
                try
                {
                    await moveNextTask.ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                }
            }

            throw;
        }

        async Task AppendChunkAsync(int attemptOrdinal, string chunk)
        {
            if (attemptOrdinal < 1)
            {
                throw new InvalidOperationException("A durable text chunk has no provider attempt.");
            }

            deltaEventCount = checked(deltaEventCount + 1);
            if (deltaEventCount > options.MaximumDeltaEvents)
            {
                ThrowStreamLimit("The streaming response exceeded its durable event limit.");
            }

            await eventJournal.AppendTextDeltaAsync(
                operationId,
                attemptOrdinal,
                chunk,
                timeProvider.GetUtcNow(),
                cancellationToken, confirmPolicy).ConfigureAwait(false);
        }
    }

    private void EnsureDeltaEventsWithinBounds(int durableEvents, int bufferedEvents)
    {
        if (checked(durableEvents + bufferedEvents) > options.MaximumDeltaEvents)
        {
            ThrowStreamLimit("The streaming response exceeded its durable event limit.");
        }
    }

    private void EnsureResponseWithinBounds(int characters, int bytes)
    {
        if (characters > options.MaximumResponseCharacters || bytes > options.MaximumResponseBytes)
        {
            ThrowStreamLimit("The streaming response exceeded its aggregate size limit.");
        }
    }

    private void ThrowStreamLimit(string message)
    {
        consumerState.Abort(LlmChatStreamingConsumerAbortReason.StreamLimitExceeded);
        throw new LlmChatConversationEngineException(LlmChatErrorCodes.StreamLimitExceeded, message);
    }

    private static string MapFailureCode(LlmInvocationFailureKind kind)
        => kind switch
        {
            LlmInvocationFailureKind.InvalidRequest => LlmChatErrorCodes.ModelSettingsInvalid,
            LlmInvocationFailureKind.DeadlineExceeded => LlmChatErrorCodes.DeadlineExceeded,
            _ => LlmChatErrorCodes.ProviderUnavailable
        };
}
