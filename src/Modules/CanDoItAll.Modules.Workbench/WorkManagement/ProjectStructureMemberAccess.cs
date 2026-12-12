using CanDoItAll.Modules.Projects;
using CanDoItAll.SharedKernel;

namespace CanDoItAll.Modules.Workbench;

public sealed class ProjectStructureMemberAccess(SharedProjectPortfolio portfolio, SharedProjectStructure structure,
    ProjectWriteAdmission project, ProjectWorkspaceFeatures features, bool agents, bool crm) {
    public ProjectWriteAdmission Project => project;
    public ProjectWorkspaceFeatures Features => features;
    public bool Agents => agents;
    public bool Crm => crm;
    public bool Editable => features.HasFlag(ProjectWorkspaceFeatures.EditStructure);
    public bool Active { get; private set; } = true;
    private sealed record AttachmentScope(Guid[] NodeIds, IReadOnlyDictionary<Guid, string> Names);
    private AttachmentScope? attachments;
    public void Retire() => Active = false;

    public async ValueTask<bool> HasCurrentFilesAsync(SharedProjectFileAccess files, CancellationToken token) {
        if (attachments is not { } previous) {
            return true;
        }
        var names = await files.ReadNodeNamesAsync(project.ProjectId, project.LifetimeId, previous.NodeIds, token);
        return names.Count == previous.Names.Count && names.All(pair => previous.Names.TryGetValue(pair.Key, out var name) && name == pair.Value);
    }

    public async ValueTask RequireAsync(bool write, CancellationToken token) {
        if (!Active || write && !Editable) {
            throw new UnauthorizedAccessException();
        }
        var current = await portfolio.RequireProjectAsync(project.ProjectId, token);
        if (!Active || current.LifetimeId != project.LifetimeId || current.EffectiveFeatures != features) {
            throw new UnauthorizedAccessException();
        }
    }

    public async ValueTask RequireScheduleAsync(ProjectWriteAdmission scope, bool write, CancellationToken token) {
        if (!Active || scope != project) {
            throw new UnauthorizedAccessException();
        }
        await structure.RequireScheduleAsync(scope, write, token);
    }

    public async ValueTask RequireSummaryAsync(ProjectWriteAdmission scope, CancellationToken token) {
        if (!Active || scope != project) {
            throw new UnauthorizedAccessException();
        }
        await structure.RequireSummaryAsync(scope, token);
    }

    internal async Task<ProjectStructureSurface> ProjectAsync(ProjectStructureSurface source, CancellationToken token) {
        if (!Active || source.ExpectedProjectAdmission != project) {
            throw new UnauthorizedAccessException();
        }
        var graph = await structure.ReadAsync(source.ProjectId, token);
        if (graph.Project != project || graph.Features != features || !Active) {
            throw new UnauthorizedAccessException();
        }
        var visible = graph.Nodes.ToDictionary(x => x.Id, StringComparer.Ordinal);
        var nodes = new List<ProjectStructureNode>();
        foreach (var node in source.Nodes) {
            if (node.Id == graph.RootId) {
                nodes.Add(node with { ParentProjectCount = 0, NodeReferences = null });
                continue;
            }
            if (!visible.TryGetValue(node.Id, out var item) || item.RecordId != Guid.Empty && item.RecordId != node.RecordId) {
                continue;
            }
            if (node.ObjectType is ProjectObjectType.File or ProjectObjectType.WorkflowDefinition or ProjectObjectType.ProcessDefinition) {
                nodes.Add(node with { Title = item.Title, Subtitle = string.Empty, Notes = string.Empty, Route = string.Empty,
                    MediaOriginalFileName = string.Empty, MediaRelativePath = string.Empty, StorageObjectReferenceJson = string.Empty,
                    MetadataJson = "{}", NodeReferences = null, ArtifactId = item.Definition?.Definition, IsSystemManaged = true });
            } else if (OwnsContent(node.ObjectType, node.ObjectSubtype)) {
                // The server-side reference collection is part of the optimistic concurrency fingerprint.
                nodes.Add(node);
            }
        }
        if (features.HasFlag(ProjectWorkspaceFeatures.Files)) {
            attachments = graph.AttachmentNodes.Length == 0 ? null : new(graph.AttachmentNodes, graph.Nodes.Where(row => row.Kind == ProjectObjectType.File)
                .ToDictionary(row => row.RecordId, row => row.Title));
        }
        var ids = nodes.Select(node => node.Id).ToHashSet(StringComparer.Ordinal);
        return source with {
            Nodes = nodes.Select(node => node.ParentId is { } id && !ids.Contains(id) ? node with { ParentId = graph.RootId } : node).ToArray(),
            Links = source.Links.Where(link => ids.Contains(link.SourceId) && ids.Contains(link.TargetId)).ToArray(),
            HierarchyAdmissions = new Dictionary<Guid, ProjectWriteAdmission> { [project.ProjectId] = project },
            ViewStateJson = null
        };
    }

    internal static bool OwnsContent(ProjectObjectType kind, string subtype) =>
        kind == ProjectObjectType.Repository && subtype is "remote" or "" ||
        kind is ProjectObjectType.PromptFlow or ProjectObjectType.PromptSession or ProjectObjectType.PromptStep
        or ProjectObjectType.Connector or ProjectObjectType.ProjectBlock or ProjectObjectType.Meeting
        or ProjectObjectType.Link or ProjectObjectType.TestPlan or ProjectObjectType.TestEvidence or ProjectObjectType.Transcript
        or ProjectObjectType.WorkItem or ProjectObjectType.Phase or ProjectObjectType.Milestone or ProjectObjectType.Note or ProjectObjectType.Decision;
}
