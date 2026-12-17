using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Modules.Projects;
using CanDoItAll.SharedKernel;

namespace CanDoItAll.Modules.Workbench;

public enum ProjectEditKind {
    AddTask, EditTask, AddDependency, RemoveDependency, AddNote, AddDecision, AddPhase, AddMilestone, EditNode,
    AddTestPlan, AddTestEvidence, MoveBranch, SetPriority, SetStatus
}

public enum ReviewedNodeStatus { Draft, Active, Blocked, Review, Done }

public sealed record ProjectEdit(ProjectEditKind Kind, int? Row, int? After, string? Title, string? Notes,
    DateTimeOffset? StartUtc, int? Minutes, int? Progress, int? Parent = null,
    int? Priority = null, ReviewedNodeStatus? Status = null);

public enum ProjectEditBlock {
    None, UserStructure, UserGantt, UserSchedule, AgentTasks, AgentStructure, NoPlan, Invalid, Stale, Mixed, TooMany,
    HierarchyCycle, RestrictedBranch, SameParent, InvalidDuration, MissingTaskTitle, MissingStart, PredecessorOverlap
}

public sealed class ProjectEditRefusedException(ProjectEditBlock reason) : InvalidOperationException(reason.ToString()) {
    public ProjectEditBlock Reason => reason;
}

public sealed class ReviewedProjectEdit {
    internal ReviewedProjectEdit(string description, Func<CancellationToken, Task> apply) {
        Description = description;
        Apply = apply;
    }

    public string Description { get; }
    internal Func<CancellationToken, Task> Apply { get; }
}

public sealed partial class SharedProjectEdits(ProjectStructureGanttMutationService gantt, ProjectStructureAgentService nodes,
    ProjectStructureLeaseService leases, ProjectWorkbenchService workbench, SharedProjectPortfolio projects,
    ProjectStructureChangeSession changes) {

    internal static bool ChangesSchedule(IEnumerable<ProjectEdit> edits) =>
        edits.Any(item => item.Kind != ProjectEditKind.EditTask || item.StartUtc.HasValue || item.Minutes.HasValue);

    public static ProjectEditBlock Check(ProjectWorkspaceFeatures features, AgentProjectStructureAccessSettings policy,
        bool tasks, bool schedule) {
        if (!features.HasFlag(ProjectWorkspaceFeatures.EditStructure)) {
            return ProjectEditBlock.UserStructure;
        }
        if (tasks && !features.HasFlag(ProjectWorkspaceFeatures.Gantt)) {
            return ProjectEditBlock.UserGantt;
        }
        if (schedule && !features.HasFlag(ProjectWorkspaceFeatures.EditSchedule)) {
            return ProjectEditBlock.UserSchedule;
        }
        if (!policy.CanRead || !(policy.CanWrite || (tasks ? policy.CanWriteTasks : policy.CanWriteNonTaskStructure))) {
            return tasks ? ProjectEditBlock.AgentTasks : ProjectEditBlock.AgentStructure;
        }
        return ProjectEditBlock.None;
    }

    public async Task<ReviewedProjectEdit> ReviewAsync(AgentDefinition agent, Guid thread, SharedStructureGraph graph,
        IReadOnlyList<ProjectEdit> edits, Func<CancellationToken, ValueTask> authorize, CancellationToken token) {
        if (thread == Guid.Empty || !agent.Permissions.CanUseTools || agent.IsTemplate || agent.Status != AgentLifecycleStatus.Active) {
            throw new UnauthorizedAccessException();
        }
        if (edits.Count == 0) {
            throw new ProjectEditRefusedException(ProjectEditBlock.Invalid);
        }
        if (edits.Count > 12) {
            throw new ProjectEditRefusedException(ProjectEditBlock.TooMany);
        }
        if (edits.Any(item => item is null || !Enum.IsDefined(item.Kind) || item.Title is { Length: > 200 } ||
            item.Priority is < 0 or > 6 || item.Status is { } status && !Enum.IsDefined(status) ||
            item.Status.HasValue && item.Progress.HasValue ||
            item.Kind != ProjectEditKind.MoveBranch && item.Parent.HasValue ||
            item.Kind is not (ProjectEditKind.SetPriority or ProjectEditKind.EditTask) && item.Priority.HasValue ||
            item.Kind is not (ProjectEditKind.SetStatus or ProjectEditKind.EditTask) && item.Status.HasValue ||
            item.Title is not null && (string.IsNullOrWhiteSpace(item.Title) || item.Title.Any(char.IsControl)) ||
            item.Notes is { Length: > 2000 } || item.Notes?.Contains('\0') == true)) {
            throw new ProjectEditRefusedException(ProjectEditBlock.Invalid);
        }
        var tasks = edits.Any(edit => IsTask(edit.Kind));
        if (edits.Any(edit => tasks != IsTask(edit.Kind)) || !tasks && edits.Count != 1) {
            throw new ProjectEditRefusedException(ProjectEditBlock.Mixed);
        }
        var project = graph.Project;
        var policy = AgentProjectStructureAccessMetadata.Read(agent.ConfigurationJson);
        var schedule = tasks && ChangesSchedule(edits);
        var block = Check(graph.Features, policy, tasks, schedule);
        if (block != ProjectEditBlock.None) {
            throw new ProjectEditRefusedException(block);
        }
        var owner = new ProjectStructureAgentContext(agent.Id.ToString("N"), agent.Name, string.Empty, string.Empty,
            string.Empty, thread.ToString("N")) {
            ExpectedProjectAdmission = project,
            RestrictResourcePricing = true,
            AgentMutationAdmission = new(agent.Id, project.DatabaseProfileId, policy, null,
                tasks ? ProjectAgentMutationDomain.Tasks : ProjectAgentMutationDomain.NonTaskStructure, null, project)
        };
        async ValueTask GuardAsync(CancellationToken current) {
            await authorize(current);
            await projects.RequireStructureAsync(project, true, current);
            if (tasks) {
                await projects.RequireFeatureAsync(project, schedule
                    ? ProjectWorkspaceFeatures.Gantt | ProjectWorkspaceFeatures.EditSchedule : ProjectWorkspaceFeatures.Gantt, current);
            }
        }
        await GuardAsync(token);
        var review = tasks
            ? await gantt.ReviewAsync(graph, edits.ToArray(), owner, leases, GuardAsync, token)
            : await ReviewNodeAsync(graph, edits[0], owner, GuardAsync, token);
        return new(review.Description, current => changes.PublishForChatAsync(project.ProjectId, thread, () => review.Apply(current)));
    }

    public static Task ApplyAsync(ReviewedProjectEdit review, CancellationToken token) => review.Apply(token);

    private static bool IsTask(ProjectEditKind kind) => kind is ProjectEditKind.AddTask or ProjectEditKind.EditTask
        or ProjectEditKind.AddDependency or ProjectEditKind.RemoveDependency;

    private async Task<ReviewedProjectEdit> ReviewNodeAsync(SharedStructureGraph graph, ProjectEdit edit,
        ProjectStructureAgentContext owner, Func<CancellationToken, ValueTask> authorize, CancellationToken token) {
        var project = graph.Project.ProjectId;
        if (edit.After.HasValue || edit.StartUtc.HasValue || edit.Minutes.HasValue || edit.Progress.HasValue) {
            throw new ProjectEditRefusedException(ProjectEditBlock.Invalid);
        }
        if (edit.Kind is ProjectEditKind.MoveBranch or ProjectEditKind.SetPriority or ProjectEditKind.SetStatus) {
            return await ReviewStructureAsync(graph, edit, owner, authorize, token);
        }
        if (edit.Kind == ProjectEditKind.EditNode) {
            var original = edit.Row is > 0 ? graph.TextNodes.ElementAtOrDefault(edit.Row.Value - 1) : null;
            if (original is null || original.Kind == ProjectObjectType.WorkItem || edit.Title is null && edit.Notes is null) {
                throw new ProjectEditRefusedException(ProjectEditBlock.Invalid);
            }
            var surface = await workbench.GetStructureAsync(project, token);
            var node = surface.Nodes.SingleOrDefault(item => item.Id == original.Id && item.RecordId == original.RecordId && !item.IsSystemManaged);
            if (node is null || node.ObjectType != original.Kind || node.Title != original.Title || node.Notes != original.Notes ||
                surface.ExpectedProjectAdmission != graph.Project) {
                throw new ProjectEditRefusedException(ProjectEditBlock.Stale);
            }
            var input = new ProjectStructureNodeEditInput(edit.Title ?? original.Title, node.Subtitle, edit.Notes ?? original.Notes) {
                ExpectedState = ProjectStructureNodeStateGuard.Capture(node, graph.Project)
            };
            return new($"{original.Kind} · {original.Title} → {input.Title}\n{input.Notes}",
                current => nodes.UpdateNodeAsync(project, original.Id, input, owner, current, authorize));
        }
        var kind = edit.Kind switch {
            ProjectEditKind.AddNote => ProjectObjectType.Note,
            ProjectEditKind.AddDecision => ProjectObjectType.Decision,
            ProjectEditKind.AddPhase => ProjectObjectType.Phase,
            ProjectEditKind.AddMilestone => ProjectObjectType.Milestone,
            ProjectEditKind.AddTestPlan => ProjectObjectType.TestPlan,
            ProjectEditKind.AddTestEvidence => ProjectObjectType.TestEvidence,
            _ => throw new ProjectEditRefusedException(ProjectEditBlock.Invalid)
        };
        if (edit.Row.HasValue || edit.Title is null) {
            throw new ProjectEditRefusedException(ProjectEditBlock.Invalid);
        }
        var create = new ProjectStructureNodeCreateInput(kind, edit.Title, string.Empty, edit.Notes ?? string.Empty, graph.RootId);
        return new($"+ {kind} · {create.Title}\n{create.Notes}", current => nodes.CreateNodeAsync(project, create, owner, current, authorize));
    }
}
