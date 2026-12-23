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

    public bool HasValidUsage() => Usage is not null && Usage.CachedInputTokens <= Usage.InputTokens &&
        Cost is not < 0 && (Currency is null || Currency.Length == 3 && Currency.All(char.IsAsciiLetterUpper));

    public bool HasValidAnswers(IReadOnlyList<DecisionQuestion> questions) {
        if (questions is not { Count: > 0 and <= DecisionQuestionPolicy.MaximumQuestions } ||
            Answers is null || Answers.Count != questions.Count) {
            return false;
        }
        for (var index = 0; index < Answers.Count; index++) {
            var question = questions[index];
            var answer = Answers[index];
            if (question is null || answer is null || answer.Id != question.Id || answer.Kind != question.Kind) {
                return false;
            }
            var options = question.Options;
            if (answer.Distribution is { } probabilities && (probabilities.Count != options?.Count ||
                probabilities.Any(value => value is not (>= 0 and <= 1)))) {
                return false;
            }
            var valid = answer.Kind switch {
                DecisionQuestionKind.Predicate => answer is { Probability: >= 0 and <= 1, Choice: null, Score: null },
                DecisionQuestionKind.Choice => answer is { Probability: null, Choice: not null, Score: null } &&
                    options?.Any(option => option.Id == answer.Choice) == true,
                DecisionQuestionKind.Score => answer is { Probability: null, Choice: null, Score: >= 0 } &&
                    answer.Score <= options?.Count - 1,
                _ => false
            };
            if (!valid) {
                return false;
            }
        }
        return true;
    }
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
