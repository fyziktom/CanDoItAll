using System.ComponentModel;
using System.Text.Json.Serialization;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.ProviderHistory;

namespace CanDoItAll.AgentFramework.Llm.Abstractions;

public sealed record DecisionRequest(Guid OperationId, DecisionTarget Target, string Input,
    IReadOnlyList<DecisionQuestion> Questions, string? Instructions = null, IReadOnlyList<LlmAttachment>? Attachments = null) {
    [JsonIgnore] public bool RequireLocal { get; init; }
    [JsonIgnore] public DecisionModelBinding? ExpectedBinding { get; init; }
    [JsonIgnore] public Func<CancellationToken, ValueTask>? RevalidateAsync { get; init; }
    [JsonIgnore] public Func<CancellationToken, ValueTask>? AuthorizeProbeAsync { get; init; }
    [JsonIgnore] public Func<CancellationToken, ValueTask>? ConfirmPolicyAsync { get; init; }
    [JsonIgnore] public HistoryInvocationContext? History { get; init; }
    [JsonIgnore] public HistoryCaller? Caller { get; init; }
    [JsonIgnore] public HistoryWorkload Workload { get; init; } = HistoryWorkload.Direct;
}

[Description("A validated result for all submitted questions, in request order.")]
public sealed record DecisionResult(
    [property: Description("Original correlation identifier.")] Guid OperationId,
    [property: Description("Effective dispatch target.")] DecisionTarget Target,
    [property: Description("One validated answer per question.")] IReadOnlyList<DecisionAnswer> Answers,
    [property: Description("Reported token consumption.")] LlmUsage Usage,
    [property: Description("Elapsed time including queueing.")] TimeSpan Duration) {
    [Description("Frozen price estimate when available. Null means unpriced.")] public decimal? Cost { get; init; }
    [Description("Currency of the estimate, if priced.")] public string? Currency { get; init; }
}

public interface IDecisionInvocationPort {
    Task<DecisionResult> InvokeAsync(DecisionRequest request, CancellationToken cancellationToken = default);
}

public enum DecisionFailureKind { InvalidRequest, Unsupported, Busy, InvalidResponse, Refused, ProviderFailure, TimedOut }

public enum DecisionDelivery { DeliveryUnknown, NotSent, ResponseReceived }

public sealed class DecisionInvocationException(DecisionFailureKind kind, DecisionDelivery delivery = DecisionDelivery.DeliveryUnknown)
    : Exception($"Decision invocation failed ({kind}).") {
    public DecisionFailureKind Kind { get; } = kind;
    public DecisionDelivery Delivery { get; } = delivery;
}
