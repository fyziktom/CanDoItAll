namespace CanDoItAll.Processes.Application;

public sealed record ProcessStaffingCandidate(Guid AgentId, string DisplayName, bool IsReady, int MatchScore,
    string MatchSummary, IReadOnlyList<ProcessLaunchReadinessFinding> Findings) {
    public IReadOnlyList<string> Tools { get; init; } = [];
    public IReadOnlyList<string> Skills { get; init; } = [];
    public ProcessStaffingFolderAccess FolderAccess { get; init; }
}

public enum ProcessStaffingFolderAccess { NotRequested, Read, Write, Unavailable }

public sealed record ProcessStaffingHrRecommendation(string StepKey, Guid? AgentId, string Rationale);

public sealed record ProcessStaffingHrReview(Guid ReviewerAgentId, Guid ExecutionRunId,
    IReadOnlyList<ProcessStaffingHrRecommendation> Recommendations);

public interface IProcessStaffingHrReviewer {
    Task<ProcessStaffingHrReview> ReviewAsync(ProcessLaunchPlanView plan, CancellationToken cancellationToken = default);
}

public interface IProcessStaffingReviewStore {
    Task<ProcessStaffingHrReview> GetOrReviewAsync(Runtime.ProcessLaunchIntentId intent, string fingerprint,
        Func<CancellationToken, Task<ProcessStaffingHrReview>> review, CancellationToken cancellationToken);
}

public sealed class ProcessStaffingReviewPendingException() : InvalidOperationException(
    "HR review is in progress or its outcome is unconfirmed. Retry the same launch intent to check the result.");

public sealed class ProcessStaffingReviewFailedException(Exception? cause = null) : InvalidOperationException(
    "The HR assessment failed. A new assessment requires a new launch intent.", cause);

public sealed class ProcessLaunchStaffingReview(IProcessStaffingReviewStore store, Func<IProcessStaffingHrReviewer> reviewer) {
    internal Task<ProcessStaffingHrReview> ReviewAsync(Runtime.ProcessLaunchIntentId intent, string requestFingerprint,
        ProcessLaunchPlanView plan, CancellationToken token) {
        var fingerprint = ProcessLaunchIntentFingerprint.Hash($"{requestFingerprint}\n{plan.DefinitionId.Value:D}\n{plan.DefinitionVersionId.Value:D}");
        return store.GetOrReviewAsync(intent, fingerprint, ct => reviewer().ReviewAsync(plan, ct), token);
    }
}
