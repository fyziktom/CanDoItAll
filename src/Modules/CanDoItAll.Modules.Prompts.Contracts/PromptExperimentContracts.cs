using System.ComponentModel;

namespace CanDoItAll.Modules.Prompts;

[Description("Run position state. Queued, in flight, completed, rejected by policy, failed, uncertain delivery or cancelled before dispatch.")]
public enum PromptAttemptState {
    Queued, InFlight, Completed, Blocked, Failed, Uncertain, Cancelled
}

[Description("Execution method. 0 chat, 1 Ollama, 2 OpenAI, 3 structured chat decision, 4 pattern, 5 similarity, 6 built-in classifier.")]
public enum PromptExperimentMethod {
    Chat, Ollama, OpenAI, StructuredChat, Pattern, Similarity, Classifier
}

public static class PromptExperimentMethods {
    public static bool IsDetector(this PromptExperimentMethod method) => method is
        PromptExperimentMethod.Pattern or PromptExperimentMethod.Similarity or PromptExperimentMethod.Classifier;
}

[Description("One available model route. A server-created fingerprint binds the request to this configuration.")]
public sealed record PromptExperimentTarget(
    [property: Description("Provider profile ID. Empty for a built-in local detector.")] Guid ProviderId,
    [property: Description("Profile display name.")] string Provider,
    [property: Description("Exact model alias.")] string Model,
    [property: Description("Configured execution method.")] PromptExperimentMethod Method,
    [property: Description("Configuration fingerprint supplied by the target list.")] string Fingerprint,
    [property: Description("Whether this route supports image attachments.")] bool Images,
    [property: Description("Combined text limit for a prompt and optional text file, measured in UTF-16 code units.")] int MaximumTextLength = 262144);

[Description("Immutable candidate. For binary decisions probabilities at or above the threshold map to yes, others to no.")]
public sealed record PromptExperimentCandidate(
    [property: Description("Target returned by the experiment target list.")] PromptExperimentTarget Target,
    [property: Description("System instruction for chat, required predicate question for a decision, omitted for a local detector.")] string? Instruction = null,
    [property: Description("Threshold from zero to one.")] double Threshold = 0.5);

[Description("Plan a private run with at most 1000 positions. This step calls no models.")]
public sealed record PromptExperimentPlan(
    [property: Description("Client generated unique run ID. Reuse after an unknown outcome to read the existing plan.")] Guid RunId,
    [property: Description("Private suite ID.")] Guid SuiteId,
    [property: Description("Positive publication number.")] int Version,
    [property: Description("Ordered nonempty subset of published case IDs, without duplicates.")] IReadOnlyList<Guid> CaseIds,
    [property: Description("One to four model configurations, in display order.")] IReadOnlyList<PromptExperimentCandidate> Candidates,
    [property: Description("Repetitions per candidate per case, from 1 to 10.")] int Repeats = 1,
    [property: Description("Maximum parallel calls, from 1 to 4.")] int Parallelism = 1);

[Description("Recent private run identifier and creation time.")]
public sealed record PromptExperimentSummary(
    [property: Description("Existing run ID.")] Guid RunId,
    [property: Description("Time at which all positions were recorded.")] DateTimeOffset CreatedAtUtc);

[Description("Private model output, decision probability if available, observed usage and cost.")]
public sealed record PromptExperimentResponse(
    [property: Description("Exact model reply or normalized predicate result.")] string Text,
    [property: Description("Probability of a positive predicate. No synthetic values are assigned.")] double? Probability = null,
    [property: Description("Observed input token count when known.")] int? InputTokens = null,
    [property: Description("Observed output token count when known.")] int? OutputTokens = null,
    [property: Description("Calculated USD amount. Null when pricing or usage is unavailable.")] decimal? CostUsd = null,
    [property: Description("Private review history. Only the service may append entries.")] IReadOnlyList<PromptGradeChange>? Reviews = null,
    [property: Description("Local detector risk score. Not a calibrated probability.")] double? RiskScore = null);

[Description("Manual grading event stored atomically with the revised grade.")]
public sealed record PromptGradeChange(
    [property: Description("Revision of the position after review.")] int Revision,
    [property: Description("UTC time of the review.")] DateTimeOffset AtUtc,
    [property: Description("Account type resolved by the host.")] PromptActorKind ActorKind,
    [property: Description("Stable account or credential identifier when available.")] string? ActorId,
    [property: Description("New grade or null for a return to automatic evaluation.")] PromptAnswerGrade? Grade,
    [property: Description("Private rationale supplied by the reviewer.")] string Reason);

[Description("One immutable experiment position with the latest saved outcome.")]
public sealed record PromptExperimentPosition(
    [property: Description("Unique provider correlation ID.")] Guid OperationId,
    [property: Description("Case from the pinned publication.")] Guid CaseId,
    [property: Description("Zero-based candidate index.")] int Candidate,
    [property: Description("One-based repetition number.")] int Repeat,
    [property: Description("Current state. In flight and uncertain are never retried automatically.")] PromptAttemptState State,
    [property: Description("Elapsed dispatch time in milliseconds.")] long? DurationMilliseconds,
    [property: Description("Successful response, otherwise null.")] PromptExperimentResponse? Response,
    [property: Description("Effective evaluation after any manual review.")] PromptAnswerEvaluation? Evaluation,
    [property: Description("Manual grade when supplied.")] PromptAnswerGrade? Review,
    [property: Description("Concurrency token for manual grading.")] int Revision);

[Description("A candidate score over the selected cases and repeats. Missing positions remain in the coverage denominator.")]
public sealed record PromptExperimentScore(
    [property: Description("Zero-based candidate number.")] int Candidate,
    [property: Description("Planned positions for this candidate.")] int Planned,
    [property: Description("Completed responses.")] int Completed,
    [property: Description("Number with a numeric score.")] int Scored,
    [property: Description("Matches of forbidden alternatives.")] int Forbidden,
    [property: Description("Sum of weights of scored observations.")] decimal Weight,
    [property: Description("Weighted score or null without scored observations.")] decimal? Mean,
    [property: Description("USD total only when coverage and all tariffs are known.")] decimal? CostUsd,
    [property: Description("Number of paired observations scored for this and the first candidate.")] int Paired,
    [property: Description("Weighted difference from the first candidate over paired observations.")] decimal? Difference,
    [property: Description("Unweighted yes/no outcomes independent of manual grade changes.")] PromptBinaryResults? Binary = null);

[Description("Raw binary counts. Excludes cases without a unique yes/no reference answer.")]
public sealed record PromptBinaryResults(
    [property: Description("Expected yes and returned yes.")] int TruePositive,
    [property: Description("Expected no and returned no.")] int TrueNegative,
    [property: Description("Expected no but returned yes.")] int FalsePositive,
    [property: Description("Expected yes but returned no.")] int FalseNegative,
    [property: Description("Binary cases with no usable answer, including pending and failed positions.")] int Unresolved);

[Description("Stored experiment with positions, paired comparison and coverage.")]
public sealed record PromptExperimentReport(
    [property: Description("Original immutable plan.")] PromptExperimentPlan Plan,
    [property: Description("UTC creation time.")] DateTimeOffset CreatedAtUtc,
    [property: Description("Ordered position results.")] IReadOnlyList<PromptExperimentPosition> Positions,
    [property: Description("One summary per candidate.")] IReadOnlyList<PromptExperimentScore> Scores,
    [property: Description("Optional alternate decision threshold used in this projection only.")] double? PreviewThreshold);

[Description("Explicit release of up to 16 pending positions to their selected providers. May incur charges.")]
public sealed record AdvancePromptExperiment(
    [property: Description("Run to advance.")] Guid RunId,
    [property: Description("True confirms transfer of selected inputs and files to configured providers and any fees.")] bool ConfirmTransferAndCost,
    [property: Description("Maximum number of calls from 1 to 16.")] int MaximumCalls = 1);

[Description("Review one completed response without contacting a provider.")]
public sealed record ReviewPromptExperiment(
    [property: Description("Run to review.")] Guid RunId,
    [property: Description("Position to review.")] Guid OperationId,
    [property: Description("Revision returned by the latest report.")] int Revision,
    [property: Description("Manual grade or null to restore automatic evaluation.")] PromptAnswerGrade? Grade,
    [property: Description("Review rationale, from 1 through 512 characters.")] string Reason);

public interface IPromptExperiments {
    Task<IReadOnlyList<PromptExperimentTarget>> TargetsAsync(CancellationToken token);
    Task<IReadOnlyList<PromptExperimentSummary>> ListAsync(Guid suiteId, int version, CancellationToken token);
    Task<PromptExperimentReport> PlanAsync(PromptExperimentPlan plan, CancellationToken token);
    Task<PromptExperimentReport> GetAsync(Guid runId, double? threshold, CancellationToken token);
    Task<PromptExperimentReport> AdvanceAsync(AdvancePromptExperiment request, CancellationToken token);
    Task<PromptExperimentReport> CancelAsync(Guid runId, CancellationToken token);
    Task<PromptExperimentReport> ReviewAsync(ReviewPromptExperiment request, CancellationToken token);
}
