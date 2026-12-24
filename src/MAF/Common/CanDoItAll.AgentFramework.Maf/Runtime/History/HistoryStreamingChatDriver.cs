using System.Runtime.CompilerServices;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.ProviderHistory;
using CanDoItAll.AgentFramework.Providers;

namespace CanDoItAll.AgentFramework.Maf;

internal sealed class HistoryStreamingChatDriver(IProviderStreamingChatCompletionDriver inner,
    IProviderHistoryRecorder recorder, TimeProvider clock) : IProviderStreamingChatCompletionDriver {
    public ProviderKind ProviderKind => inner.ProviderKind;
    public bool RevalidatesBeforeSend => true;
    public IReadOnlySet<AgentProviderCapabilityKind> Capabilities => inner.Capabilities;
    public ProviderDispatchLimits GetDispatchLimits(ProviderDispatchQuery query) => inner.GetDispatchLimits(query);
    public ProviderChatStreamingMode ResolveStreamingMode(ProviderChatCompletionRequest request) => inner.ResolveStreamingMode(request);

    public async IAsyncEnumerable<ProviderChatStreamingUpdate> StreamChatAsync(ProviderChatCompletionRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken = default) {
        request.SharedLease?.Preparing();
        var observation = await ProviderHistoryObservation.BeginAsync(recorder, clock, request.Provider, request.Model,
            request.Attachments is { Count: > 0 } ? HistoryOperation.AnalyzeImage : HistoryOperation.CompleteChat,
            request.MetadataOnly ? request.History with { CurrentTurn = null } : request.History, cancellationToken);
        var response = request.MetadataOnly ? null : new HistoryResponseBuffer(observation.Start);
        var usage = new HistoryUsage(HistoryUsageState.Unavailable);
        var outcome = HistoryOutcome.Cancelled;
        var terminalObserved = false;
        RemoteRequestReference? remote = null;
        try {
            IAsyncEnumerator<ProviderChatStreamingUpdate> enumerator;
            try {
                var authorized = await request.PrepareDispatchAsync(inner, cancellationToken);
                authorized = authorized with { ConfirmUsage = request.ConfirmUsage + observation.ConfirmUsage };
                cancellationToken.ThrowIfCancellationRequested();
                request.SharedLease?.Started();
                enumerator = inner.StreamChatAsync(authorized, cancellationToken).GetAsyncEnumerator(cancellationToken);
            } catch (Exception exception) {
                outcome = ProviderHistoryFailureOutcome.Classify(exception, cancellationToken);
                throw;
            }
            await using var stream = enumerator;
            while (true) {
                bool moved;
                try {
                    moved = await stream.MoveNextAsync();
                } catch (Exception exception) {
                    outcome = terminalObserved ? HistoryOutcome.Succeeded
                        : ProviderHistoryFailureOutcome.Classify(exception, cancellationToken);
                    throw;
                }
                if (!moved) {
                    outcome = terminalObserved ? HistoryOutcome.Succeeded : HistoryOutcome.Failed;
                    break;
                }
                switch (stream.Current) {
                    case ProviderChatCorrelationObserved correlation:
                        remote = correlation.Reference;
                        continue;
                    case ProviderChatUsageObserved observed:
                        usage = observed.Usage;
                        continue;
                    case ProviderChatTextDelta delta when !terminalObserved:
                        response?.Append(delta.Text);
                        break;
                    case ProviderChatCompleted completed:
                        usage = completed.ObservedUsage ?? usage;
                        terminalObserved = true;
                        outcome = HistoryOutcome.Succeeded;
                        break;
                }
                yield return stream.Current;
            }
        } finally {
            if (!terminalObserved && usage.State == HistoryUsageState.Complete) {
                usage = usage with { State = HistoryUsageState.Partial };
            }
            await observation.CompleteAsync(outcome, new(usage, response?.GetText(), RemoteRequest: remote, ResponseOriginalBytes: response?.OriginalBytes));
        }
    }
}
