using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Modules.Projects;
using CanDoItAll.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace CanDoItAll.Modules.Workbench;

public sealed record SharedAutomationDependency(ProjectAutomationKind Kind, Guid Definition, Guid? Version);

public sealed record SharedStructureSignals(string ProgressMode, int ProgressPercent, int Priority, string MarkersJson) {
    public IReadOnlyList<ProjectNodeMarker> Markers => ProjectNodeMarkerState.Parse(MarkersJson);
}

public sealed record SharedStructureItem(string Id, Guid RecordId, string? ParentId, ProjectObjectType Kind,
    string Title, string Notes, double X, double Y) {
    public SharedStructureSignals? Signals { get; init; }
    public DateTimeOffset? ScheduleRevision { get; init; }
    public SharedAutomationDependency? Definition { get; init; }
    public ProjectObjectVisualProfile Visual => ProjectNodeKindRegistry.ResolveVisualProfile(Kind, string.Empty, string.Empty);
}
public sealed record SharedStructureGraph(ProjectWriteAdmission Project, string Name, string RootId, bool Editable,
    IReadOnlyList<SharedStructureItem> Nodes, IReadOnlyList<ProjectStructureLink> Links) {
    public ProjectWorkspaceFeatures Features { get; init; }
}

public sealed class SharedProjectStructure(SharedProjectPortfolio projects,
    IDbContextFactory<WorkbenchDbContext> contexts, ICanonicalRuntimeDatabase database,
    ProjectWorkbenchService workbench, ProjectStructureNodeSnapshotReader snapshots, SharedProjectFileAccess files) {

    public async Task<SharedStructureGraph> ReadAsync(Guid id, CancellationToken token) {
        var project = await projects.RequireProjectAsync(id, token);
        var admission = new ProjectWriteAdmission(database.Profile.Profile.Id, id, project.LifetimeId);
        var features = project.EffectiveFeatures;
        var editable = features.HasFlag(ProjectWorkspaceFeatures.EditStructure);
        var root = ProjectWorkbenchGraphConventions.BuildProjectRootNodeKey(id);
        await using var db = await contexts.CreateDbContextAsync(token);
        var rows = await db.Set<ProjectObjectRecord>().AsNoTracking().Where(row => row.ProjectId == id && !row.IsSystemManaged)
            .OrderBy(row => row.NodeKey).Select(row => new { row.NodeKey, row.Id, row.ParentNodeKey, row.ObjectType, row.Title, row.Notes,
                row.PositionX, row.PositionY, row.MetadataJson, row.UpdatedAtUtc, row.ObjectSubtype, row.ProgressMode, row.ProgressPercent, row.Priority, row.MarkersJson }).ToArrayAsync(token);
        var bindings = await (from binding in db.Set<ProjectNodeBindingRecord>().AsNoTracking()
                              join node in db.Set<ProjectObjectRecord>().AsNoTracking() on binding.ProjectObjectId equals node.Id
                              where node.ProjectId == id && node.ObjectType == ProjectObjectType.WorkflowDefinition &&
                                  binding.ExternalArtifactKind == "workflow-definition" && binding.ExternalArtifactId.HasValue
                              select new { node.Id, Definition = binding.ExternalArtifactId!.Value }).ToDictionaryAsync(row => row.Id, row => row.Definition, token);
        var fileIds = rows.Where(row => row.ObjectType == ProjectObjectType.File).Select(row => row.Id).ToArray();
        var attachments = fileIds.Length > 0 && features.HasFlag(ProjectWorkspaceFeatures.Files)
            ? await files.ReadNodeNamesAsync(id, project.LifetimeId, fileIds, token) : new Dictionary<Guid, string>();
        var nodes = rows.Where(row => row.ObjectType != ProjectObjectType.File || attachments.ContainsKey(row.Id)).Select(row => {
            var text = HasProjectText(row.ObjectType);
            var automation = row.ObjectType is ProjectObjectType.WorkflowDefinition or ProjectObjectType.ProcessDefinition;
            var definition = row.ObjectType == ProjectObjectType.WorkflowDefinition && bindings.TryGetValue(row.Id, out var workflow)
                ? BoundWorkflow(row.MetadataJson, workflow) : null;
            return new SharedStructureItem(row.NodeKey, row.Id, row.ParentNodeKey, row.ObjectType, text || automation ? row.Title : attachments.GetValueOrDefault(row.Id, string.Empty),
                text ? row.Notes : string.Empty, row.PositionX, row.PositionY) {
                    Definition = definition,
                    Signals = text ? new(row.ProgressMode, row.ProgressPercent, row.Priority, row.MarkersJson) : null,
                    ScheduleRevision = features.HasFlag(ProjectWorkspaceFeatures.Gantt) && row.ObjectType == ProjectObjectType.WorkItem &&
                        row.ObjectSubtype == ProjectObjectSubtypePolicy.Task ? row.UpdatedAtUtc : null
                };
        }).ToList();
        var edges = await db.Set<ProjectObjectLinkRecord>().AsNoTracking().Where(row => row.ProjectId == id)
            .Select(row => new ProjectStructureLink(row.SourceNodeKey, row.TargetNodeKey, row.LinkKind, !row.IsSystemManaged, row.Id)).ToArrayAsync(token);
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
        var current = await projects.RequireProjectAsync(id, token);
        if (current.LifetimeId != admission.LifetimeId || database.Profile.Profile.Id != admission.DatabaseProfileId || current.EffectiveFeatures != features) {
            throw new UnauthorizedAccessException();
        }
        return new(admission, project.Name, root, editable, nodes, links) { Features = features };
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

    public async Task<ProjectStructureSurface> ReadScheduleAsync(ProjectWriteAdmission project, CancellationToken token) {
        await RequireScheduleAsync(project, false, token);
        var summary = await projects.RequireProjectAsync(project.ProjectId, token);
        await using var db = await contexts.CreateDbContextAsync(token);
        var rows = await db.Set<ProjectObjectRecord>().AsNoTracking().Where(row => row.ProjectId == project.ProjectId &&
            !row.IsSystemManaged && row.ObjectType == ProjectObjectType.WorkItem && row.ObjectSubtype == ProjectObjectSubtypePolicy.Task)
            .Select(row => new { row.Id, row.NodeKey, row.Title, row.StartUtc, row.EndUtc, row.DurationSeconds, row.ProgressPercent, row.ProgressMode, row.Status }).ToArrayAsync(token);
        var nodes = rows.Select(row => new ProjectStructureNode(row.NodeKey, null, ProjectObjectType.WorkItem, ProjectObjectSubtypePolicy.Task,
            row.Title, string.Empty, row.Status, string.Empty, string.Empty, string.Empty, null, string.Empty, string.Empty, string.Empty, 0, 0,
            ProjectNodeKindRegistry.ResolveVisualProfile(ProjectObjectType.WorkItem, ProjectObjectSubtypePolicy.Task, row.Status), [], row.ProgressMode, row.ProgressPercent,
            string.Empty, string.Empty, string.Empty, [], 0, row.StartUtc, row.EndUtc, DurationSeconds: row.DurationSeconds, ProjectId: project.ProjectId) { RecordId = row.Id }).ToArray();
        var ids = rows.Select(row => row.NodeKey).ToArray();
        var links = await db.Set<ProjectObjectLinkRecord>().AsNoTracking().Where(row => row.ProjectId == project.ProjectId &&
            ids.Contains(row.SourceNodeKey) && ids.Contains(row.TargetNodeKey))
            .Select(row => new ProjectStructureLink(row.SourceNodeKey, row.TargetNodeKey, row.LinkKind, !row.IsSystemManaged)).ToArrayAsync(token);
        await RequireScheduleAsync(project, false, token);
        return new(project.ProjectId, summary.Name, nodes, links, null) { ExpectedProjectAdmission = project };
    }

    public ValueTask RequireScheduleAsync(ProjectWriteAdmission project, bool write, CancellationToken token) =>
        projects.RequireFeatureAsync(project, write ? ProjectWorkspaceFeatures.Gantt | ProjectWorkspaceFeatures.EditSchedule : ProjectWorkspaceFeatures.Gantt, token);

    public ValueTask RequireSummaryAsync(ProjectWriteAdmission project, CancellationToken token) =>
        projects.RequireFeatureAsync(project, ProjectWorkspaceFeatures.ManagerSummary, token);

    public static bool HasProjectText(ProjectObjectType kind) => kind is ProjectObjectType.Note or ProjectObjectType.Decision
        or ProjectObjectType.WorkItem or ProjectObjectType.Milestone or ProjectObjectType.Phase;

    public async Task<string> CreateAsync(ProjectWriteAdmission project, ProjectObjectType kind, string title, string notes, CancellationToken token,
        SharedStructureItem? parent = null, double? x = null, double? y = null) {
        await projects.RequireStructureAsync(project, true, token);
        ValidateText(title, notes);
        ProjectStructureNode? expectedParent = null;
        if (parent is not null) {
            expectedParent = await snapshots.ReadAsync(project, parent.Id, token);
            if (!HasProjectText(expectedParent.ObjectType) || expectedParent.RecordId != parent.RecordId) {
                throw new ProjectStructureEditConflictException();
            }
        }
        if (x is { } left && !double.IsFinite(left) || y is { } top && !double.IsFinite(top)) {
            throw new ArgumentOutOfRangeException(nameof(x));
        }
        if (!HasProjectText(kind)) { throw new ArgumentOutOfRangeException(nameof(kind)); }
        var node = await workbench.CreateObjectAsync(project.ProjectId,
            new(kind, title, string.Empty, notes, expectedParent?.Id, x, y, ObjectSubtype: kind == ProjectObjectType.WorkItem ? ProjectObjectSubtypePolicy.Task : null) {
                ExpectedProjectAdmission = project, ExpectedParticipants = expectedParent is null ? [] : [expectedParent]
            },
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

    public async Task SetVisualLinkAsync(SharedStructureGraph graph, SharedStructureItem source, SharedStructureItem target, bool add, CancellationToken token) {
        var project = graph.Project;
        ValueTask Authorize(CancellationToken ct) => projects.RequireStructureAsync(project, true, ct);
        await Authorize(token);
        if (source.Id == target.Id || !HasProjectText(source.Kind) || !HasProjectText(target.Kind)) { throw new UnauthorizedAccessException(); }
        var from = await snapshots.ReadAsync(project, source.Id, token);
        var to = await snapshots.ReadAsync(project, target.Id, token);
        if (from.RecordId != source.RecordId || to.RecordId != target.RecordId || from.ObjectType != source.Kind || to.ObjectType != target.Kind) {
            throw new ProjectStructureEditConflictException();
        }
        const ProjectObjectLinkKind kind = ProjectObjectLinkKind.RelatesTo;
        if (add) {
            await workbench.LinkObjectsDetailedAsync(project, from.Id, to.Id, kind, [from, to], token, Authorize);
        } else {
            var existing = graph.Links.SingleOrDefault(link => link.IsUserAuthored && link.Kind == kind && link.SourceId == from.Id && link.TargetId == to.Id)
                ?? throw new ProjectStructureEditConflictException();
            if (!await workbench.UnlinkObjectsAsync(project.ProjectId, from.Id, to.Id, kind, token, expectedLink: existing, authorizeCommit: Authorize)) {
                throw new ProjectStructureEditConflictException();
            }
        }
    }

    public async Task ApplySignalAsync(SharedStructureGraph graph, IReadOnlyList<SharedStructureItem> targets, string actionId, CancellationToken token) {
        if (targets.Count == 0) { return; }
        await projects.RequireStructureAsync(graph.Project, true, token);
        var expected = new List<ProjectStructureNodeState>(targets.Count);
        foreach (var target in targets) {
            var current = await snapshots.ReadAsync(graph.Project, target.Id, token);
            if (!HasProjectText(current.ObjectType) || current.RecordId != target.RecordId || target.Signals is not { } signals ||
                current.ProgressMode != signals.ProgressMode || current.ProgressPercent != signals.ProgressPercent ||
                current.Priority != signals.Priority || !current.Markers.SequenceEqual(signals.Markers)) {
                throw new ProjectStructureEditConflictException();
            }
            expected.Add(ProjectStructureNodeStateGuard.Capture(current, graph.Project) ?? throw new ProjectStructureEditConflictException());
        }
        var keys = expected.Select(node => node.NodeId).ToArray();
        var catalog = new CanvasAdapters.ProjectStructureActionCatalogAdapter();
        ValueTask Authorize(CancellationToken ct) => projects.RequireStructureAsync(graph.Project, true, ct);
        if (catalog.TryResolveProgressAction(actionId, out var mode, out var percent) && percent is >= 0 and <= 100) {
            await workbench.UpdateObjectProgressDetailedAsync(graph.Project.ProjectId, keys, mode, percent, token, graph.Project, expectedStates: expected, authorizeCommit: Authorize);
        } else if (catalog.TryResolvePriorityAction(actionId, out var priority) && priority is >= 0 and <= 6) {
            await workbench.UpdateObjectPriorityDetailedAsync(graph.Project.ProjectId, keys, priority, token, graph.Project, expectedStates: expected, authorizeCommit: Authorize);
        } else if (catalog.TryResolveMarkerAction(actionId, out var icon, out var tone, out var label)) {
            if (icon.Length == 0) {
                await workbench.ClearObjectMarkersDetailedAsync(graph.Project.ProjectId, keys, token, graph.Project, expectedStates: expected, authorizeCommit: Authorize);
            } else {
                await workbench.AddObjectMarkerDetailedAsync(graph.Project.ProjectId, keys, icon, tone, label, token, graph.Project, expectedStates: expected, authorizeCommit: Authorize);
            }
        } else {
            throw new ArgumentOutOfRangeException(nameof(actionId));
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
