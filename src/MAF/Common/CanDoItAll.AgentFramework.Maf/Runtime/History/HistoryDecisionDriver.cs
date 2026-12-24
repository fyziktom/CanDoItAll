using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.ProviderHistory;
using CanDoItAll.AgentFramework.Providers;

namespace CanDoItAll.AgentFramework.Maf;

internal sealed class HistoryDecisionDriver(IProviderDecisionDriver inner, IProviderHistoryRecorder recorder,
    TimeProvider clock) : IProviderDecisionDriver {
    public ProviderKind ProviderKind => inner.ProviderKind;
    public IReadOnlySet<AgentProviderCapabilityKind> Capabilities => inner.Capabilities;
    public ProviderDispatchLimits GetDispatchLimits(ProviderDispatchQuery query) => inner.GetDispatchLimits(query);

    public async Task<ProviderDecisionResult> DecideAsync(ProviderDecisionRequest request, CancellationToken cancellationToken = default) {
        request.SharedLease?.Preparing();
        var observation = await ProviderHistoryObservation.BeginAsync(recorder, clock, request.Provider, request.Target.Model,
            HistoryOperation.Decide, request.History with { CurrentTurn = null }, cancellationToken);
        request = request with { ConfirmUsage = request.ConfirmUsage + observation.ConfirmUsage };
        return await observation.ExecuteAsync(() => {
                cancellationToken.ThrowIfCancellationRequested();
                request.SharedLease?.Started();
                return inner.DecideAsync(request, cancellationToken);
            },
            result => new(new(HistoryUsageState.Complete, result.InputTokens, result.OutputTokens,
                result.CachedInputTokens, result.CacheWriteTokens)), cancellationToken);
    }
}
