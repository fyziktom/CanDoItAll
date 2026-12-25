using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.ProviderHistory;

namespace CanDoItAll.AgentFramework.Providers;

public interface IProviderDecisionDriver : IAgentProviderDriver {
    Task<ProviderDecisionResult> DecideAsync(ProviderDecisionRequest request, CancellationToken cancellationToken = default);
}

public sealed record ProviderDecisionRequest(ProviderProfile Provider, DecisionTarget Target, string Input,
    IReadOnlyList<DecisionQuestion> Questions, string? Instructions, IReadOnlyList<ProviderChatAttachment> Images,
    HistoryInvocationContext History, Func<CancellationToken, ValueTask>? RevalidateAsync = null) {
    [System.Text.Json.Serialization.JsonIgnore] internal ProviderSharedDispatchLease? SharedLease { get; init; }
    [System.Text.Json.Serialization.JsonIgnore] internal Action<HistoryUsage>? ConfirmUsage { get; init; }
    [System.Text.Json.Serialization.JsonIgnore] public Guid OperationId { get; init; }
    [System.Text.Json.Serialization.JsonIgnore] public Action? ResponseReceived { get; init; }
    [System.Text.Json.Serialization.JsonIgnore] public Func<CancellationToken, ValueTask>? AuthorizeProbeAsync { get; init; }
}

public sealed record ProviderDecisionResult(IReadOnlyList<DecisionAnswer> Answers,
    int InputTokens, int OutputTokens, int CachedInputTokens, int CacheWriteTokens);

public sealed class ProviderDecisionResponseException(bool refused = false) :
    Exception(refused ? "The provider declined a question." : "Invalid decision response.") {
    public bool Refused { get; } = refused;
}
