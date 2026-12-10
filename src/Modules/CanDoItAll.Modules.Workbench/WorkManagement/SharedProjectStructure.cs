using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Modules.Projects;
using CanDoItAll.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace CanDoItAll.Modules.Workbench;

public sealed record SharedAutomationDependency(ProjectAutomationKind Kind, Guid Definition, Guid? Version);

public sealed record SharedStructureItem(string Id, Guid RecordId, string? ParentId, ProjectObjectType Kind,
    string Title, string Notes, double X, double Y) {
    public SharedAutomationDependency? Definition { get; init; }
    public ProjectObjectVisualProfile Visual => ProjectNodeKindRegistry.ResolveVisualProfile(Kind, string.Empty, string.Empty);
}
public sealed record SharedStructureGraph(ProjectWriteAdmission Project, string Name, string RootId, bool Editable,
    IReadOnlyList<SharedStructureItem> Nodes, IReadOnlyList<ProjectStructureLink> Links);

public sealed class SharedProjectStructure(SharedProjectPortfolio projects, ISharedProjectSession session,
    IDbContextFactory<WorkbenchDbContext> contexts, ICanonicalRuntimeDatabase database,
    ProjectWorkbenchService workbench, ProjectStructureNodeSnapshotReader snapshots) {

    public async Task<SharedStructureGraph> ReadAsync(Guid id, CancellationToken token) {
        var project = await projects.RequireProjectAsync(id, token);
        var admission = new ProjectWriteAdmission(database.Profile.Profile.Id, id, project.LifetimeId);
        var actor = await session.RequireCurrentAsync(token);
        var editable = project.Role >= ProjectMemberRole.Editor && actor is SharedProjectActor.Administrator or SharedProjectActor.Member { CanEditStructure: true };
        var root = ProjectWorkbenchGraphConventions.BuildProjectRootNodeKey(id);
        await using var db = await contexts.CreateDbContextAsync(token);
        var rows = await db.Set<ProjectObjectRecord>().AsNoTracking().Where(row => row.ProjectId == id && !row.IsSystemManaged)
            .OrderBy(row => row.NodeKey).Select(row => new { row.NodeKey, row.Id, row.ParentNodeKey, row.ObjectType, row.Title, row.Notes,
                row.PositionX, row.PositionY, row.MetadataJson }).ToArrayAsync(token);
        var bindings = await (from binding in db.Set<ProjectNodeBindingRecord>().AsNoTracking()
                              join node in db.Set<ProjectObjectRecord>().AsNoTracking() on binding.ProjectObjectId equals node.Id
                              where node.ProjectId == id && node.ObjectType == ProjectObjectType.WorkflowDefinition &&
                                  binding.ExternalArtifactKind == "workflow-definition" && binding.ExternalArtifactId.HasValue
                              select new { node.Id, Definition = binding.ExternalArtifactId!.Value }).ToDictionaryAsync(row => row.Id, row => row.Definition, token);
        var nodes = rows.Select(row => {
            var text = HasProjectText(row.ObjectType);
            var automation = row.ObjectType is ProjectObjectType.WorkflowDefinition or ProjectObjectType.ProcessDefinition;
            var definition = row.ObjectType == ProjectObjectType.WorkflowDefinition && bindings.TryGetValue(row.Id, out var workflow)
                ? BoundWorkflow(row.MetadataJson, workflow) : null;
            return new SharedStructureItem(row.NodeKey, row.Id, row.ParentNodeKey, row.ObjectType, text || automation ? row.Title : string.Empty,
                text ? row.Notes : string.Empty, row.PositionX, row.PositionY) { Definition = definition };
        }).ToList();
        var edges = await db.Set<ProjectObjectLinkRecord>().AsNoTracking().Where(row => row.ProjectId == id)
            .Select(row => new ProjectStructureLink(row.SourceNodeKey, row.TargetNodeKey, row.LinkKind, !row.IsSystemManaged)).ToArrayAsync(token);
        foreach (var key in edges.Where(edge => edge.Kind == ProjectObjectLinkKind.Uses).Select(edge => edge.TargetId).Distinct()) {
            if (!ProjectStructureProcessNodeKeys.TryParseProcessDefinitionNodeKey(key, out var processId)) { continue; }
            var dependency = new SharedAutomationDependency(ProjectAutomationKind.Process, processId, null);
            var index = nodes.FindIndex(node => node.Id == key);
            if (index >= 0) {
                nodes[index] = nodes[index] with { Definition = dependency };
            } else {
                nodes.Add(new(key, Guid.Empty, root, ProjectObjectType.ProcessDefinition, "Linked process", string.Empty, 0, 0) { Definition = dependency });
            }
        }
        var visible = nodes.Select(row => row.Id).Append(root).ToHashSet(StringComparer.Ordinal);
        var links = edges.Where(edge => visible.Contains(edge.SourceId) && visible.Contains(edge.TargetId)).ToArray();
        await projects.RequireStructureAsync(admission, false, token);
        return new(admission, project.Name, root, editable, nodes, links);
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

    public static bool HasProjectText(ProjectObjectType kind) => kind is ProjectObjectType.Note or ProjectObjectType.Decision
        or ProjectObjectType.WorkItem or ProjectObjectType.Milestone or ProjectObjectType.Phase;

    public async Task<string> CreateAsync(ProjectWriteAdmission project, ProjectObjectType kind, string title, string notes, CancellationToken token) {
        await projects.RequireStructureAsync(project, true, token);
        ValidateText(title, notes);
        if (!HasProjectText(kind)) { throw new ArgumentOutOfRangeException(nameof(kind)); }
        var node = await workbench.CreateObjectAsync(project.ProjectId,
            new(kind, title, string.Empty, notes, null, ObjectSubtype: kind == ProjectObjectType.WorkItem ? ProjectObjectSubtypePolicy.Task : null) { ExpectedProjectAdmission = project },
            token, ct => projects.RequireStructureAsync(project, true, ct));
        return node.Id;
    }

    public async Task UpdateTextAsync(ProjectWriteAdmission project, SharedStructureItem opened, string title, string notes, CancellationToken token) {
        await projects.RequireStructureAsync(project, true, token);
        ValidateText(title, notes);
        var current = await snapshots.ReadAsync(project, opened.Id, token);
        if (!HasProjectText(current.ObjectType) || current.RecordId != opened.RecordId || current.Title != opened.Title || current.Notes != opened.Notes) {
            throw new ProjectStructureEditConflictException();
        }
        var result = await workbench.UpdateObjectAsync(project.ProjectId, current.Id,
            new(title, current.Subtitle, notes, current.StartUtc, current.EndUtc, current.MetadataJson, current.DurationSeconds) {
                ExpectedProjectAdmission = project, ExpectedNode = current
            }, token, ct => projects.RequireStructureAsync(project, true, ct));
        if (result is null) {
            throw new ProjectStructureEditConflictException();
        }
    }

    public async Task MoveAsync(SharedStructureGraph graph, IReadOnlyList<ProjectNodeMoveRequest> positions, CancellationToken token) {
        await projects.RequireStructureAsync(graph.Project, true, token);
        var expected = new List<ProjectStructureNode>(positions.Count);
        foreach (var move in positions) {
            var opened = graph.Nodes.SingleOrDefault(row => row.Id == move.NodeId);
            if (opened is null || !HasProjectText(opened.Kind) || !double.IsFinite(move.X) || !double.IsFinite(move.Y)) {
                throw new UnauthorizedAccessException();
            }
            var node = await snapshots.ReadAsync(graph.Project, move.NodeId, token);
            if (node.RecordId != opened.RecordId || node.X != opened.X || node.Y != opened.Y) {
                throw new ProjectStructureEditConflictException();
            }
            expected.Add(node);
        }
        await workbench.MoveObjectsAsync(graph.Project.ProjectId, positions, token, graph.Project, expectedNodes: expected,
            authorizeCommit: ct => projects.RequireStructureAsync(graph.Project, true, ct));
    }

    private static void ValidateText(string title, string notes) {
        if (string.IsNullOrWhiteSpace(title) || title.Length > 200 || notes.Length > 16000) {
            throw new ArgumentException("A title of up to 200 characters and notes of up to 16,000 characters are required.");
        }
    }
}
