using System.ComponentModel;
using CanDoItAll.SharedKernel;

namespace CanDoItAll.Modules.Prompts;

[Description("Observe records hypothetical actions. Enforce also denies risk and unresolved results.")]
public enum PromptProtection { Observe, Enforce }

[Description("Inspection method. Local methods never issue provider requests.")]
public enum PromptDetector { Pattern, Similarity, Classifier, Decision, Cascade, Semantic }

[Description("A published rule applies to all selected channels and every specified identity constraint.")]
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

[Description("An entire replacement policy. A revision is effective only after publication.")]
public sealed record PromptPolicyDraft(
    [property: Description("Expected active revision or zero before the first publication.")] int ExpectedRevision,
    [property: Description("Explicit runtime activation switch.")] bool Enabled,
    [property: Description("Reason retained in the policy audit trail.")] string Reason,
    [property: Description("All rules to publish together.")] IReadOnlyList<PromptRule> Rules);

[Description("An immutable policy revision with its authenticated publisher.")]
public sealed record PromptPolicy(
    [property: Description("Monotonic revision. Zero denotes the initial disabled state.")] int Revision,
    [property: Description("Whether rules are active.")] bool Enabled,
    [property: Description("Publisher supplied audit reason.")] string Reason,
    [property: Description("Revision rules in publication order.")] IReadOnlyList<PromptRule> Rules,
    [property: Description("Publisher captured at commit.")] string Publisher,
    [property: Description("Publication timestamp in UTC.")] DateTimeOffset TimeUtc) {
    public static PromptPolicy Initial => new(0, false, "No policy published.", [], "", default);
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
    [property: Description("Observation time in UTC.")] DateTimeOffset AtUtc);

public interface IPromptFirewallApiWindow {
    bool Available { get; }
    DateTimeOffset? OpenUntilUtc { get; }
    ValueTask OpenAsync(CancellationToken token);
    ValueTask CloseAsync(CancellationToken token);
}

public interface IPromptPolicyAdministration {
    Task<PromptPolicy> CurrentAsync(CancellationToken token);
    Task<IReadOnlyList<PromptPolicy>> HistoryAsync(int offset, CancellationToken token);
    Task<IReadOnlyList<PromptObservation>> RecentAsync(int offset, CancellationToken token);
    Task<PromptPolicy> PublishAsync(PromptPolicyDraft draft, CancellationToken token);
    Task<IReadOnlyList<PromptObservation>> SimulateAsync(PromptPolicyDraft draft, PromptInput input, CancellationToken token);
}

public sealed class PromptPolicyConflict() : Exception("The active policy has changed. Reload before publishing.");
public sealed class PromptPolicyInvalid(string message) : Exception(message);
