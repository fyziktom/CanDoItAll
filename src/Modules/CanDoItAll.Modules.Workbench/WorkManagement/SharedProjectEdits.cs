using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Modules.Projects;
using CanDoItAll.SharedKernel;

namespace CanDoItAll.Modules.Workbench;

public enum ProjectEditKind {
    AddTask, EditTask, AddDependency, RemoveDependency, AddNote, AddDecision, AddPhase, AddMilestone, EditNode,
    AddTestPlan, AddTestEvidence, MoveBranch, SetPriority, SetStatus, AddGroup
}

public enum ReviewedNodeStatus { Draft, Active, Blocked, Review, Done }

public sealed record ProjectEdit(ProjectEditKind Kind, int? Row, int? After, string? Title, string? Notes,
    DateTimeOffset? StartUtc, int? Minutes, int? Progress, int? Parent = null,
    int? Priority = null, ReviewedNodeStatus? Status = null);

public enum ProjectEditBlock {
    None, UserStructure, UserGantt, UserSchedule, AgentTasks, AgentStructure, NoPlan, Invalid, Stale, Mixed, TooMany,
    HierarchyCycle, RestrictedBranch, SameParent, InvalidDuration, MissingTaskTitle, MissingStart, PredecessorOverlap,
    MissingNodeTitle, MissingTarget, MissingChange, MissingDependency, InvalidProgress, InvalidPriority, ConflictingProgress, InvalidTiming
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
        if ((tasks || schedule) && !features.HasFlag(ProjectWorkspaceFeatures.Gantt)) {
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
            item.Status is { } status && !Enum.IsDefined(status) ||
            item.Kind != ProjectEditKind.MoveBranch && !CreatesTextNode(item.Kind) && item.Parent.HasValue ||
            item.Kind is not (ProjectEditKind.SetPriority or ProjectEditKind.EditTask or ProjectEditKind.AddTask) && item.Priority.HasValue ||
            item.Kind is not (ProjectEditKind.SetStatus or ProjectEditKind.EditTask or ProjectEditKind.AddTask) && item.Status.HasValue ||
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
        var schedule = tasks ? ChangesSchedule(edits) : edits[0].StartUtc.HasValue;
        var block = Check(graph.Features, policy, tasks, schedule);
        if (block != ProjectEditBlock.None) {
            throw new ProjectEditRefusedException(block);
        }
        foreach (var edit in edits) {
            if (edit.Priority is < 0 or > 6 || edit.Kind == ProjectEditKind.SetPriority && !edit.Priority.HasValue) {
                throw new ProjectEditRefusedException(ProjectEditBlock.InvalidPriority);
            }
            if (edit.Progress is < 0 or > 100) {
                throw new ProjectEditRefusedException(ProjectEditBlock.InvalidProgress);
            }
            if (edit.Status.HasValue && edit.Progress.HasValue) {
                throw new ProjectEditRefusedException(ProjectEditBlock.ConflictingProgress);
            }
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
            if (tasks || schedule) {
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

    private static bool CreatesTextNode(ProjectEditKind kind) => kind is ProjectEditKind.AddNote or ProjectEditKind.AddDecision
        or ProjectEditKind.AddPhase or ProjectEditKind.AddMilestone or ProjectEditKind.AddTestPlan or ProjectEditKind.AddTestEvidence
        or ProjectEditKind.AddGroup;

    private async Task<ReviewedProjectEdit> ReviewNodeAsync(SharedStructureGraph graph, ProjectEdit edit,
        ProjectStructureAgentContext owner, Func<CancellationToken, ValueTask> authorize, CancellationToken token) {
        var project = graph.Project.ProjectId;
        if (edit.After.HasValue || edit.Progress.HasValue) {
            throw new ProjectEditRefusedException(ProjectEditBlock.Invalid);
        }
        if ((edit.StartUtc.HasValue && edit.Kind is not (ProjectEditKind.AddMilestone or ProjectEditKind.AddPhase)) ||
            edit.StartUtc is { Offset.Ticks: not 0 } ||
            edit.Minutes.HasValue && (edit.StartUtc is null || edit is not
                ({ Kind: ProjectEditKind.AddPhase, Minutes: >= 1 and <= 525600 } or { Kind: ProjectEditKind.AddMilestone, Minutes: 0 }))) {
            throw new ProjectEditRefusedException(ProjectEditBlock.InvalidTiming);
        }
        if (!CreatesTextNode(edit.Kind) && edit.Row is not > 0) {
            throw new ProjectEditRefusedException(ProjectEditBlock.MissingTarget);
        }
        if (edit.Kind is ProjectEditKind.MoveBranch or ProjectEditKind.SetPriority or ProjectEditKind.SetStatus) {
            return await ReviewStructureAsync(graph, edit, owner, authorize, token);
        }
        if (edit.Kind == ProjectEditKind.EditNode) {
            var original = edit.Row is > 0 ? graph.TextNodes.ElementAtOrDefault(edit.Row.Value - 1) : null;
            if (original is null || original.Kind == ProjectObjectType.WorkItem) {
                throw new ProjectEditRefusedException(ProjectEditBlock.MissingTarget);
            }
            if (edit.Title is null && edit.Notes is null) {
                throw new ProjectEditRefusedException(ProjectEditBlock.MissingChange);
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
            ProjectEditKind.AddGroup => ProjectObjectType.ProjectBlock,
            ProjectEditKind.AddMilestone => ProjectObjectType.Milestone,
            ProjectEditKind.AddTestPlan => ProjectObjectType.TestPlan,
            ProjectEditKind.AddTestEvidence => ProjectObjectType.TestEvidence,
            _ => throw new ProjectEditRefusedException(ProjectEditBlock.Invalid)
        };
        if (edit.Row.HasValue) {
            throw new ProjectEditRefusedException(ProjectEditBlock.Invalid);
        }
        var title = edit.Title?.Trim() ?? ProjectAgentInput.TitleFromNotes(kind, edit.Notes)
            ?? throw new ProjectEditRefusedException(ProjectEditBlock.MissingNodeTitle);
        SharedStructureItem? parent = null;
        if (edit.Parent is not (null or 0)) {
            parent = edit.Parent > 0 ? graph.TextNodes.ElementAtOrDefault(edit.Parent.Value - 1) : null;
            if (parent is null || parent.Kind == ProjectObjectType.WorkItem) {
                throw new ProjectEditRefusedException(ProjectEditBlock.MissingTarget);
            }
        }
        var end = kind == ProjectObjectType.Phase
            ? ProjectWorkbenchObjectModeling.ResolveEndUtc(edit.StartUtc, null, edit.Minutes * 60)
            : null;
        var create = ProjectAgentInput.WithMilestoneTime(new(kind, title, string.Empty, edit.Notes ?? string.Empty,
            parent?.Id ?? graph.RootId, StartUtc: edit.StartUtc, EndUtc: end));
        var description = $"+ {kind} · {title}";
        if (parent is not null) {
            description += $"\n{parent.Title} → {title}";
        }
        if (edit.StartUtc is { } start) {
            description += kind == ProjectObjectType.Milestone
                ? $"\n{start:yyyy-MM-dd HH:mm} UTC"
                : $"\n{start:yyyy-MM-dd HH:mm} – {end:yyyy-MM-dd HH:mm} UTC";
        }
        return new($"{description}\n{create.Notes}", async current => {
            if (parent is not null) {
                var snapshot = await workbench.GetStructureAsync(project, current);
                if (snapshot.ExpectedProjectAdmission != graph.Project || !snapshot.Nodes.Any(node => !node.IsSystemManaged &&
                    node.Id == parent.Id && node.RecordId == parent.RecordId && node.ObjectType == parent.Kind && node.Title == parent.Title &&
                    (node.ParentId ?? graph.RootId) == (parent.ParentId ?? graph.RootId))) {
                    throw new ProjectEditRefusedException(ProjectEditBlock.Stale);
                }
            }
            await nodes.CreateNodeAsync(project, create, owner, current, authorize);
        });
    }
}
