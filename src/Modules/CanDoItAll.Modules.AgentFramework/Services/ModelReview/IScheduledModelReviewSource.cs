using CanDoItAll.AgentFramework.Models;

namespace CanDoItAll.Modules.AgentFramework;

public sealed record ScheduledWorkflowTarget(Guid Id, Guid Revision, string Name, string Href, bool Enabled,
    WorkflowId Workflow, WorkflowVersionId? Version);

public sealed record ScheduledProcessUse(Guid Id, Guid Revision, string Name, bool Enabled, ProcessModelUse Process);

public sealed record ScheduledProcessReview(IReadOnlyList<ScheduledProcessUse> Uses, bool Incomplete);

public interface IScheduledModelReviewSource {
    Task<ScheduledProcessReview> ReadProcessesAsync(Guid databaseProfileId, CancellationToken token);
    Task<IReadOnlyList<ScheduledWorkflowTarget>> ReadAsync(Guid databaseProfileId, CancellationToken token);
}
