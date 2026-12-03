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
