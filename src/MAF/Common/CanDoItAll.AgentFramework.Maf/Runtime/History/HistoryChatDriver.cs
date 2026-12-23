using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.ProviderHistory;
using CanDoItAll.AgentFramework.Providers;

namespace CanDoItAll.AgentFramework.Maf;

internal sealed class HistoryChatDriver(IProviderChatCompletionDriver inner, IProviderHistoryRecorder recorder, TimeProvider clock) : IProviderChatCompletionDriver {
    public ProviderKind ProviderKind => inner.ProviderKind;
    public bool RevalidatesBeforeSend => true;
    public IReadOnlySet<AgentProviderCapabilityKind> Capabilities => inner.Capabilities;
    public ProviderDispatchLimits GetDispatchLimits(ProviderDispatchQuery query) => inner.GetDispatchLimits(query);

    public async Task<ProviderChatCompletionResult> CompleteChatAsync(ProviderChatCompletionRequest request, CancellationToken cancellationToken = default) {
        request.SharedLease?.Preparing();
        var observation = await ProviderHistoryObservation.BeginAsync(recorder, clock, request.Provider, request.Model,
            request.Attachments is { Count: > 0 } ? HistoryOperation.AnalyzeImage : HistoryOperation.CompleteChat,
            request.MetadataOnly ? request.History with { CurrentTurn = null } : request.History, cancellationToken);
        return await observation.ExecuteAsync(async () => {
                var authorized = await request.PrepareDispatchAsync(inner, cancellationToken);
                authorized = authorized with { ConfirmUsage = request.ConfirmUsage + observation.ConfirmUsage };
                cancellationToken.ThrowIfCancellationRequested();
                request.SharedLease?.Started();
                return await inner.CompleteChatAsync(authorized, cancellationToken);
            },
            result => new(result.ObservedUsage ?? new(HistoryUsageState.Unavailable),
                request.MetadataOnly ? null : result.ResponseText, RemoteRequest: result.RemoteRequest), cancellationToken);
    }
}
