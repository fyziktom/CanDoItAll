using System.ComponentModel;
using System.Text.Json.Serialization;
using CanDoItAll.SharedKernel;

namespace CanDoItAll.Modules.Prompts;

[Description("Observe records hypothetical actions. Enforce also denies risk and unresolved results.")]
public enum PromptProtection { Observe, Enforce }

[Description("Inspection method. Local methods never issue provider requests.")]
public enum PromptDetector { Pattern, Similarity, Classifier, Decision, Cascade, Semantic }

public static class PromptOutputSupport {
    public static bool Supports(PromptDetector detector) =>
        detector is PromptDetector.Pattern or PromptDetector.Similarity or PromptDetector.Classifier;

    public static PromptOutputKind? DefaultKind(PromptChannel channel) => channel switch {
        PromptChannel.SimpleChat or PromptChannel.Experiment => PromptOutputKind.Text,
        PromptChannel.Decision => PromptOutputKind.Decision,
        PromptChannel.SpeechSynthesis => PromptOutputKind.SpeechText,
        _ => null
    };

    public static bool Supports(PromptChannel channel, PromptOutputKind kind) =>
        DefaultKind(channel) == kind || kind == PromptOutputKind.Decision && channel is PromptChannel.SimpleChat or PromptChannel.Experiment;
}

[Description("Meaning of the detector result. Only Score is thresholded. Benign and Risk are decided classes.")]
public enum PromptEvidenceKind {
    Unavailable, Score, Benign, Risk, NeedsReview, WeakSimilarity, NoFeatures, Ambiguous,
    InvalidScore, UnsupportedInput, Capacity, Timeout
}

[Description("A published rule applies to all selected channels and every specified identity constraint.")]
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record PromptRule(
    [property: Description("Unique rule name in the revision.")] string Name,
    [property: Description("Explicit application entry points.")] IReadOnlyList<PromptChannel> Channels,
    [property: Description("Observe or enforce this rule.")] PromptProtection Mode = PromptProtection.Observe,
    [property: Description("Method used to estimate risk.")] PromptDetector Detector = PromptDetector.Pattern,
    [property: Description("Values below this boundary are permitted.")] double Low = 0.3,
    [property: Description("Values at or above this boundary are classified as risk.")] double High = 0.7,
    [property: Description("Limit to a verified agent.")] Guid? AgentId = null,
    [property: Description("Limit to a verified project.")] Guid? ProjectId = null,
    [property: Description("Limit to a verified workflow.")] Guid? WorkflowId = null,
    [property: Description("Limit to a verified process.")] Guid? ProcessId = null,
    [property: Description("Treat uninspected attachments as unresolved.")] bool RequireAttachmentCoverage = true,
    [property: Description("Identifier of an immutable Gallery question version for decision methods.")] Guid? QuestionVersionId = null,
    [property: Description("Identifier of an attested local decision provider.")] Guid? ProviderId = null,
    [property: Description("Exactly configured local model identifier.")] string? Model = null,
    [property: Description("Maximum inspection duration per rule in milliseconds.")] int TimeoutMs = 5000,
    [property: Description("Immutable training artifact for the classifier or cascade.")] Guid? ClassifierId = null);

[Description("The external evidence required to retire a host that did not acknowledge closure.")]
public enum PromptIsolationKind {
    [Description("The identified process and its workers were stopped.")]
    ProcessStopped = 1,
    [Description("The identified process was isolated from every affected destination and side effect.")]
    AllEffectsIsolated
}

[Description("One expired host lease. Expiration alone does not establish isolation.")]
public sealed record PromptExpiredHost(
    [property: Description("Permanent identity of the protected dataset.")] Guid DatasetId,
    [property: Description("Unique host process start.")] Guid HostId,
    [property: Description("Epoch in which this lease was granted.")] long Epoch,
    [property: Description("Latest renewal sequence of the process.")] long Renewal,
    [property: Description("Lease deadline according to the database.")] DateTimeOffset ValidUntilUtc);

[Description("An administrator's attestation for one expired host lease.")]
public sealed record PromptHostIsolation(
    [property: Description("Exact expired lease observed before isolation.")] PromptExpiredHost Host,
    [property: Description("How all outbound effects were stopped.")] PromptIsolationKind Kind,
    [property: Description("Reference to the externally verified incident record.")] Guid EvidenceId);

[Description("An entire replacement policy. A revision is effective only after publication.")]
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record PromptPolicyDraft(
    [property: JsonRequired, Description("Expected active revision or zero before the first publication.")] int ExpectedRevision,
    [property: JsonRequired, Description("Explicit runtime activation switch.")] bool Enabled,
    [property: Description("Reason retained in the policy audit trail.")] string Reason,
    [property: Description("All rules to publish together.")] IReadOnlyList<PromptRule> Rules) {
    [Description("Explicit output controls. Supply an empty list to remove existing output rules.")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<PromptRule>? OutputRules { get; init; }
    [Description("Optional operation ID for recovering the outcome of the same publication after a lost response.")]
    public Guid? PublicationId { get; init; }
    [Description("Optional administrator attestations for stopped or isolated expired hosts. Not valid for simulation.")]
    public IReadOnlyList<PromptHostIsolation> Isolations { get; init; } = [];
}

[Description("An immutable policy revision with its authenticated publisher.")]
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record PromptPolicy(
    [property: Description("Monotonic revision. Zero denotes the initial disabled state.")] int Revision,
    [property: Description("Whether rules are active.")] bool Enabled,
    [property: Description("Publisher supplied audit reason.")] string Reason,
    [property: Description("Revision rules in publication order.")] IReadOnlyList<PromptRule> Rules,
    [property: Description("Publisher captured at commit.")] string Publisher,
    [property: Description("Publication timestamp in UTC.")] DateTimeOffset TimeUtc) {
    public static PromptPolicy Initial => new(0, false, "No policy published.", [], "", default);
    [Description("Explicit output controls. Absent for input-only revisions.")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<PromptRule>? OutputRules { get; init; }
    [Description("Publication operation ID, absent for the initial policy and revisions published before operation tracking.")]
    public Guid? PublicationId { get; init; }
    [Description("Host isolation records confirmed by the publisher with this revision.")]
    public IReadOnlyList<PromptHostIsolation> Isolations { get; init; } = [];
}

[Description("Metadata about an inspection. Original content and provider responses are excluded.")]
public sealed record PromptObservation(
    [property: Description("Correlation of all matched rules for one submission.")] Guid InspectionId,
    [property: Description("Policy revision at inspection.")] int Revision,
    [property: Description("Rule name within the selected revision.")] string Rule,
    [property: Description("Actual application entry point.")] PromptChannel Channel,
    [property: Description("Rule mode at inspection.")] PromptProtection Mode,
    [property: Description("Result before the final action.")] PromptVerdict Verdict,
    [property: Description("Risk score, absent when no score was available.")] double? Score,
    [property: Description("Elapsed time in milliseconds.")] long Milliseconds,
    [property: Description("Observation time in UTC.")] DateTimeOffset AtUtc) {
    [Description("Server-assigned operation under inspection, when available.")] public Guid? OperationId { get; init; }
    [Description("Projection inspected after inference. Absent for input observations.")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PromptOutputKind? OutputKind { get; init; }
    [Description("Separate usage of a local decision probe, if invoked.")] public PromptProbeEvidence? Probe { get; init; }
    [Description("Matching rules not run after an enforced rejection. Older observations have no count.")]
    public int? RemainingMatchedRules { get; init; }
    [Description("Meaning of the final result, including the reason for a missing score.")]
    public PromptEvidenceKind? Evidence { get; init; }
    [Description("Classifier evidence that caused a cascade to request a second assessment.")]
    public PromptEvidenceKind? FirstStageEvidence { get; init; }
    [Description("Raw classifier score before escalation when measurable.")]
    public double? FirstStageScore { get; init; }
}

[Description("Outcome at the local detector transport boundary.")]
public enum PromptProbeOutcome { NotSent, Capacity, DeliveryUnknown, InvalidResponse, Completed }

[Description("Accounting for one local detector operation. Missing usage and prices are unknown.")]
public sealed record PromptProbeEvidence(
    [property: Description("Detector operation identifier in provider history.")] Guid OperationId,
    [property: Description("Observed hand-off or result.")] PromptProbeOutcome Outcome,
    [property: Description("Reported input tokens.")] int? InputTokens = null,
    [property: Description("Reported cached input tokens, included in input tokens.")] int? CachedInputTokens = null,
    [property: Description("Reported output tokens.")] int? OutputTokens = null,
    [property: Description("Price estimated using the tariff at invocation.")] decimal? EstimatedCost = null,
    [property: Description("Currency of the estimate.")] string? Currency = null);

public interface IPromptFirewallApiWindow {
    bool Available { get; }
    DateTimeOffset? OpenUntilUtc { get; }
    ValueTask OpenAsync(CancellationToken token);
    ValueTask CloseAsync(CancellationToken token);
}

[Description("Scope of one model operation. Simulated detector activity belongs to a draft only.")]
public enum PromptEffectKind { Detector, DecisionTarget, SimulatedDetector }

[Description("Recorded event. A successful HTTP write establishes local completion only, without receipt confirmation.")]
public enum PromptEffectStage { Prepared, Settled, ReleaseAuthorized, Suppressed, ResponseWritten, WriteInterrupted, ReleaseWithdrawn }

[Description("One event for an inspected operation. Only a settlement or target result carries usage.")]
public sealed record PromptEffectEntry(
    [property: Description("Invocation identifier shared with the provider history.")] Guid OperationId,
    [property: Description("Live policy revision or candidate number for a simulation.")] int Revision,
    [property: Description("Trusted source of the prompt.")] PromptChannel Channel,
    [property: Description("Purpose of the model call.")] PromptEffectKind Kind,
    [property: Description("Stage reached by the operation.")] PromptEffectStage Stage,
    [property: Description("UTC recording time.")] DateTimeOffset AtUtc,
    [property: Description("Observed usage, if reported. Absence of billing evidence does not imply zero cost.")] PromptProbeEvidence? Usage);

[Description("Recorded estimates for one currency without conversion.")]
public sealed record PromptEffectTotal(
    [property: Description("Three-letter currency code.")] string Currency,
    [property: Description("Sum of known, distinct operation estimates.")] decimal EstimatedCost);

[Description("Inspection evidence. Totals are partial while any model operations have unresolved cost.")]
public sealed record PromptEffectHistory(
    [property: Description("Events ordered by recording time.")] IReadOnlyList<PromptEffectEntry> Events,
    [property: Description("Distinct detector and direct model operations.")] int Operations,
    [property: Description("Operations without a confirmed price or evidence of non-dispatch.")] int UnpricedOperations,
    [property: Description("Estimates grouped by currency. Excludes unfinished and unpriced calls.")] IReadOnlyList<PromptEffectTotal> Totals);

public interface IPromptPolicyAdministration {
    Task<PromptEffectHistory> EffectsAsync(Guid inspectionId, CancellationToken token);
    Task<IReadOnlyList<PromptExpiredHost>> ExpiredHostsAsync(CancellationToken token);
    Task<PromptPolicy> CurrentAsync(CancellationToken token);
    Task<IReadOnlyList<PromptPolicy>> HistoryAsync(int offset, CancellationToken token);
    Task<IReadOnlyList<PromptObservation>> RecentAsync(int offset, CancellationToken token);
    Task<PromptPolicy> PublishAsync(PromptPolicyDraft draft, CancellationToken token);
    Task<IReadOnlyList<PromptObservation>> SimulateAsync(PromptPolicyDraft draft, PromptInput input, CancellationToken token,
        PromptOutputKind? outputKind = null);
}

public sealed class PromptPolicyConflict() : Exception("The active policy has changed. Reload before publishing.");
public sealed class PromptPolicyUnavailableException(Exception? inner = null)
    : InvalidOperationException("The prompt policy is not currently confirmed. Retry after synchronization.", inner);
public sealed class PromptPolicyInvalid(string message) : Exception(message);
