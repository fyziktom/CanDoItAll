using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.Workbench.AgentContext;
using CanDoItAll.Modules.Workbench.CanvasAdapters;
using CanDoItAll.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace CanDoItAll.Modules.Workbench;

public sealed record SharedAutomationDependency(ProjectAutomationKind Kind, Guid Definition, Guid? Version);

public sealed record SharedStructureItem(string Id, Guid RecordId, ProjectObjectType Kind, string Title,
    string Notes, SharedAutomationDependency? Definition) {
    public string? ParentId { get; init; }
    public int Priority { get; init; }
    public DateTimeOffset? StartUtc { get; init; }
    public DateTimeOffset? EndUtc { get; init; }
    public string Status { get; init; } = string.Empty;
    internal DateTimeOffset UpdatedAtUtc { get; init; }
    internal string Subtype { get; init; } = string.Empty;
}

public sealed record SharedStructureGraph(ProjectWriteAdmission Project, string Name, string RootId, ProjectWorkspaceFeatures Features,
    IReadOnlyList<SharedStructureItem> Nodes) {
    internal ProjectStructureGanttProjectionResult? Plan { get; init; }
    public bool CanLinkGanttTask(SharedStructureItem item) =>
        Features.HasFlag(ProjectWorkspaceFeatures.Gantt) && item.Kind == ProjectObjectType.WorkItem &&
        item.RecordId != Guid.Empty && Nodes.Contains(item) && Plan is { IsValid: true } &&
        Plan.Tasks.Any(task => task.Id.Value == item.Id);
    public IEnumerable<SharedStructureItem> TextNodes => Nodes.Where(node => SharedProjectStructure.HasProjectText(node.Kind, node.Subtype)).Take(60);
    internal Guid[] AttachmentNodes { get; init; } = [];
}

public sealed class SharedProjectStructure(SharedProjectPortfolio projects,
    IDbContextFactory<WorkbenchDbContext> contexts, ICanonicalRuntimeDatabase database,
    SharedProjectFileAccess files, ProjectWorkbenchService workbench, ProjectStructureGanttProjectionAdapter gantt) {
    internal ValueTask RequireFilesForMutationAsync(ProjectWriteAdmission project, IReadOnlyList<Guid> nodes, CancellationToken token) =>
        files.RequireVisibleForMutationAsync(project.ProjectId, project.LifetimeId, nodes, token);

    internal Task<ProjectAttachmentSource> OpenFileAsync(ProjectWriteAdmission project, Guid node, string? expectedBinding, CancellationToken token) =>
        ProjectAttachmentSource.OpenAsync(files, project.ProjectId, project.LifetimeId, node, expectedBinding, token);

    public async Task<SharedStructureGraph> ReadAsync(Guid id, CancellationToken token) {
        var project = await projects.RequireProjectAsync(id, token);
        var admission = new ProjectWriteAdmission(database.Profile.Profile.Id, id, project.LifetimeId);
        var features = project.EffectiveFeatures;
        var root = ProjectWorkbenchGraphConventions.BuildProjectRootNodeKey(id);
        await using var db = await contexts.CreateDbContextAsync(token);
        var rows = await db.Set<ProjectObjectRecord>().AsNoTracking().Where(row => row.ProjectId == id && !row.IsSystemManaged)
            .OrderBy(row => row.NodeKey).Select(row => new { row.NodeKey, row.Id, row.ObjectType, row.Title, row.Notes, row.MetadataJson, row.UpdatedAtUtc, row.ObjectSubtype, row.ParentNodeKey, row.Priority, row.Status, row.StartUtc, row.EndUtc }).ToArrayAsync(token);
        var bindings = await (from binding in db.Set<ProjectNodeBindingRecord>().AsNoTracking()
                              join node in db.Set<ProjectObjectRecord>().AsNoTracking() on binding.ProjectObjectId equals node.Id
                              where node.ProjectId == id && node.ObjectType == ProjectObjectType.WorkflowDefinition &&
                                  binding.ExternalArtifactKind == "workflow-definition" && binding.ExternalArtifactId.HasValue
                              select new { node.Id, Definition = binding.ExternalArtifactId!.Value }).ToDictionaryAsync(row => row.Id, row => row.Definition, token);
        var fileIds = rows.Where(row => row.ObjectType == ProjectObjectType.File).Select(row => row.Id).ToArray();
        var attachments = fileIds.Length > 0 && features.HasFlag(ProjectWorkspaceFeatures.Files)
            ? await files.ReadNodeNamesAsync(id, project.LifetimeId, fileIds, token) : new Dictionary<Guid, string>();
        var nodes = rows.Where(row => row.ObjectType != ProjectObjectType.File || attachments.ContainsKey(row.Id)).Select(row => {
            var text = HasProjectText(row.ObjectType, row.ObjectSubtype);
            var dated = features.HasFlag(ProjectWorkspaceFeatures.Gantt) && row.ObjectType is ProjectObjectType.Phase or ProjectObjectType.Milestone;
            var automation = row.ObjectType is ProjectObjectType.WorkflowDefinition or ProjectObjectType.ProcessDefinition;
            var definition = row.ObjectType == ProjectObjectType.WorkflowDefinition && bindings.TryGetValue(row.Id, out var workflow)
                ? BoundWorkflow(row.MetadataJson, workflow) : null;
            return new SharedStructureItem(row.NodeKey, row.Id, row.ObjectType,
                text || automation ? row.Title : attachments.GetValueOrDefault(row.Id, string.Empty), text ? row.Notes : string.Empty, definition) {
                    ParentId = row.ParentNodeKey,
                    Priority = row.Priority,
                    StartUtc = dated ? row.StartUtc : null,
                    EndUtc = dated ? row.EndUtc : null,
                    Status = row.Status,
                    UpdatedAtUtc = row.UpdatedAtUtc,
                    Subtype = row.ObjectSubtype
                };
        }).ToList();
        var linkedProcesses = await db.Set<ProjectObjectLinkRecord>().AsNoTracking()
            .Where(row => row.ProjectId == id && row.LinkKind == ProjectObjectLinkKind.Uses &&
                row.TargetNodeKey.StartsWith(ProjectStructureProcessNodeKeys.ProcessDefinitionPrefix))
            .Select(row => row.TargetNodeKey).Distinct().ToArrayAsync(token);
        foreach (var key in linkedProcesses) {
            if (!ProjectStructureProcessNodeKeys.TryParseProcessDefinitionNodeKey(key, out var processId)) { continue; }
            var dependency = new SharedAutomationDependency(ProjectAutomationKind.Process, processId, null);
            var index = nodes.FindIndex(node => node.Id == key);
            if (index >= 0) {
                nodes[index] = nodes[index] with { Definition = dependency };
            } else {
                nodes.Add(new(key, Guid.Empty, ProjectObjectType.ProcessDefinition, "Linked process", string.Empty, dependency));
            }
        }
        var current = await projects.RequireProjectAsync(id, token);
        if (current.LifetimeId != admission.LifetimeId || database.Profile.Profile.Id != admission.DatabaseProfileId || current.EffectiveFeatures != features) {
            throw new UnauthorizedAccessException();
        }
        return new(admission, project.Name, root, features, nodes) { AttachmentNodes = fileIds };
    }

    public async Task<(SharedStructureGraph Graph, string? Schedule)> ReadForAgentAsync(
        ProjectWriteAdmission expected, DateTimeOffset now, CancellationToken token) {
        var graph = await ReadAsync(expected.ProjectId, token);
        if (graph.Project != expected) {
            throw new UnauthorizedAccessException();
        }
        var scheduled = await WithScheduleAsync(graph, now, token);
        return (scheduled, scheduled.Plan is { } plan ? ProjectStructureGanttScheduleSummary.Describe(plan) : null);
    }

    public async Task<SharedStructureGraph> ReadForLinksAsync(Guid id, DateTimeOffset now, CancellationToken token) {
        var graph = await ReadAsync(id, token);
        return graph.Nodes.Any(node => node.Kind == ProjectObjectType.WorkItem)
            ? await WithScheduleAsync(graph, now, token) : graph;
    }

    private async Task<SharedStructureGraph> WithScheduleAsync(SharedStructureGraph graph, DateTimeOffset now, CancellationToken token) {
        if (!graph.Features.HasFlag(ProjectWorkspaceFeatures.Gantt)) {
            return graph;
        }
        var expected = graph.Project;
        var source = await workbench.GetStructureAsync(expected.ProjectId, token);
        var visible = ProjectStructureMemberAccess.ProjectVisibleStructure(source, graph).Surface;
        var state = await workbench.LoadGanttViewStateAsync(expected.ProjectId, token);
        await RequireScheduleAsync(expected, false, token);
        var projection = gantt.Build(visible, [], new ProjectStructureGanttProjectionOptions(
            ProjectStructureGanttProjectionOptions.ResolveOriginUtc(visible, now),
            ProjectStructureGanttProjectionOptions.DefaultBarDuration, state.OrderedTaskNodeIds));
        return graph with { Plan = projection };
    }

    public async Task<IReadOnlySet<SharedAutomationDependency>> DependenciesAsync(ProjectAutomationKind kind, CancellationToken token) {
        var visible = await projects.ReadVisibleLifetimesAsync(token);
        var ids = visible.Keys.ToArray();
        var result = new HashSet<SharedAutomationDependency>();
        if (ids.Length == 0) { return result; }

        await using var db = await contexts.CreateDbContextAsync(token);
        var candidates = new List<(Guid ProjectId, SharedAutomationDependency Dependency)>();
        switch (kind) {
            case ProjectAutomationKind.Workflow:
                var workflows = await (from node in db.Set<ProjectObjectRecord>().AsNoTracking()
                                       join binding in db.Set<ProjectNodeBindingRecord>() on node.Id equals binding.ProjectObjectId
                                       where ids.Contains(node.ProjectId) && node.ObjectType == ProjectObjectType.WorkflowDefinition &&
                                           binding.ExternalArtifactKind == "workflow-definition" && binding.ExternalArtifactId.HasValue
                                       select new { node.ProjectId, node.MetadataJson, Workflow = binding.ExternalArtifactId!.Value }).ToArrayAsync(token);
                foreach (var row in workflows) {
                    if (BoundWorkflow(row.MetadataJson, row.Workflow) is { } bound) { candidates.Add((row.ProjectId, bound)); }
                }
                break;
            case ProjectAutomationKind.Process:
                var links = await db.Set<ProjectObjectLinkRecord>().AsNoTracking().Where(link => ids.Contains(link.ProjectId) &&
                        link.LinkKind == ProjectObjectLinkKind.Uses && link.TargetNodeKey.StartsWith(ProjectStructureProcessNodeKeys.ProcessDefinitionPrefix))
                    .Select(link => new { link.ProjectId, link.TargetNodeKey }).Distinct().ToArrayAsync(token);
                foreach (var link in links) {
                    if (ProjectStructureProcessNodeKeys.TryParseProcessDefinitionNodeKey(link.TargetNodeKey, out var id)) {
                        candidates.Add((link.ProjectId, new(kind, id, null)));
                    }
                }
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(kind));
        }
        if (candidates.Count == 0) { return result; }
        var current = await projects.ReadVisibleLifetimesAsync(token);
        foreach (var (project, dependency) in candidates) {
            if (current.TryGetValue(project, out var lifetime) && visible[project] == lifetime) { result.Add(dependency); }
        }
        return result;
    }

    private static SharedAutomationDependency? BoundWorkflow(string metadataJson, Guid id) {
        var workflow = ProjectObjectMetadataSerializer.Parse(metadataJson).Workflow;
        return workflow?.WorkflowId?.Value == id && workflow.WorkflowVersionId is { } version ? new(ProjectAutomationKind.Workflow, id, version.Value) : null;
    }

    public ValueTask RequireScheduleAsync(ProjectWriteAdmission project, bool write, CancellationToken token) =>
        projects.RequireFeatureAsync(project, write ? ProjectWorkspaceFeatures.Gantt | ProjectWorkspaceFeatures.EditSchedule : ProjectWorkspaceFeatures.Gantt, token);

    public ValueTask RequireSummaryAsync(ProjectWriteAdmission project, CancellationToken token) =>
        projects.RequireFeatureAsync(project, ProjectWorkspaceFeatures.ManagerSummary, token);

    public static bool HasProjectText(ProjectObjectType kind, string? subtype = null) =>
        kind == ProjectObjectType.ProjectBlock && string.IsNullOrEmpty(subtype) ||
        kind is ProjectObjectType.Note or ProjectObjectType.Decision
        or ProjectObjectType.WorkItem or ProjectObjectType.Milestone or ProjectObjectType.Phase
        or ProjectObjectType.TestPlan or ProjectObjectType.TestEvidence;
}
