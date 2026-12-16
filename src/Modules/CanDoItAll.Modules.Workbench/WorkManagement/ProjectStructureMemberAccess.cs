using CanDoItAll.FileTools.FileBrowser;
using CanDoItAll.Modules.Projects;
using CanDoItAll.SharedKernel;

namespace CanDoItAll.Modules.Workbench;

public sealed class ProjectStructureMemberAccess(SharedProjectPortfolio portfolio, SharedProjectStructure structure,
    ProjectWriteAdmission project, ProjectWorkspaceFeatures features, bool agents, bool crm, SharedProjectUploads uploads,
    Func<IReadOnlyCollection<Guid>, IReadOnlyCollection<Guid>, CancellationToken, Task<ProjectStructureTargets>> readTargets) {
    public ProjectWriteAdmission Project => project;
    public ProjectWorkspaceFeatures Features => features;
    public bool Agents => agents;
    public bool Crm => crm;
    internal SharedProjectUploads Uploads => uploads;
    public bool Editable => features.HasFlag(ProjectWorkspaceFeatures.EditStructure);
    public bool Active { get; private set; } = true;
    internal sealed record AttachmentScope(Guid[] NodeIds, IReadOnlyDictionary<Guid, string> Names);
    internal sealed record Projection(ProjectStructureSurface Surface, AttachmentScope? Files);
    private AttachmentScope? attachments;
    private SharedAttachment? collectionPreview;
    public Func<IFileBrowserSession>? OpenFiles { get; init; }
    public Func<Guid, string>? AttachmentDownload { get; init; }

    internal Task<ProjectAttachmentSource> OpenAttachmentAsync(Guid id, CancellationToken token) {
        if (attachments?.Names.ContainsKey(id) != true) {
            throw new UnauthorizedAccessException();
        }
        return ReadAttachmentAsync(id, null, token);
    }

    internal Task<ProjectAttachmentSource> OpenAttachmentAsync(FileBrowserItemKey item, CancellationToken token) {
        if (OpenFiles is null || item.SourceId != new FileBrowserSourceId(project.ProjectId.ToString("D")) ||
            !Guid.TryParseExact(item.Value, "D", out var id) || item.Revision is null) {
            throw new UnauthorizedAccessException();
        }
        // The collection may contain authorized uploads newer than the canvas projection.
        return ReadAttachmentAsync(id, item.Revision, token);
    }

    private async Task<ProjectAttachmentSource> ReadAttachmentAsync(Guid id, string? expectedBinding, CancellationToken token) {
        await RequireAsync(false, token);
        var source = await structure.OpenFileAsync(project, id, expectedBinding, token);
        await RequireAsync(false, token);
        return source;
    }

    internal Action ObserveCollectionPreview(SharedAttachment file) {
        collectionPreview = file;
        return () => {
            if (ReferenceEquals(collectionPreview, file)) {
                collectionPreview = null;
            }
        };
    }

    public void Retire() => Active = false;

    public async ValueTask<bool> HasCurrentFilesAsync(SharedProjectFileAccess files, CancellationToken token) {
        if (collectionPreview is { } preview &&
            (await files.FindAsync(project.ProjectId, project.LifetimeId, preview.NodeId, token))?.BindingHash != preview.BindingHash &&
            ReferenceEquals(collectionPreview, preview)) {
            return false;
        }
        if (attachments is not { } previous) {
            return true;
        }
        var names = await files.ReadNodeNamesAsync(project.ProjectId, project.LifetimeId, previous.NodeIds, token);
        return !ReferenceEquals(attachments, previous) ||
            names.Count == previous.Names.Count && names.All(pair => previous.Names.TryGetValue(pair.Key, out var name) && name == pair.Value);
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

    internal bool AllowsSummaryChange(ProjectStructureAuthoringOperation operation, ProjectStructureNode? row = null) {
        if (!Active || !Editable || !features.HasFlag(ProjectWorkspaceFeatures.ManagerSummary)) {
            return false;
        }
        return operation switch {
            ProjectStructureAuthoringOperation.ExportWorkbook => features.HasFlag(ProjectWorkspaceFeatures.Files),
            ProjectStructureAuthoringOperation.SummaryStatus when row is { IsSystemManaged: false } && row.ProjectId == project.ProjectId =>
                row.ObjectType == ProjectObjectType.File
                    ? features.HasFlag(ProjectWorkspaceFeatures.Files) && row.RecordId.HasValue && attachments?.Names.ContainsKey(row.RecordId.Value) == true
                    : OwnsContent(row.ObjectType, row.ObjectSubtype),
            _ => false
        };
    }

    internal async ValueTask RequireSummaryChangeAsync(ProjectWriteAdmission scope, ProjectStructureAuthoringOperation operation,
        ProjectStructureNode? row, CancellationToken token) {
        if (!AllowsSummaryChange(operation, row)) {
            throw new UnauthorizedAccessException();
        }
        await RequireSummaryAsync(scope, token);
    }

    internal static bool Contains(IReadOnlyList<ProjectStructureTaskResourceOption> options, ProjectStructureTaskResourceSelection target) =>
        options.Any(o => o.Kind == target.Kind && o.ResourceId == target.ResourceId && o.VersionId == target.VersionId);

    internal static async ValueTask RequireTargetsAsync(ProjectStructureMemberAccess? member,
        IReadOnlyList<ProjectStructureTaskResourceOption> options, ProjectStructureTaskResourceSelection? assignee,
        ProjectStructureTaskResourceSelection? attachment, CancellationToken token) {
        if (member is null || assignee is null && attachment is null) {
            return;
        }
        var allowed = await member.TargetsAsync(token, options);
        if (assignee is not null && (!Contains(options, assignee) || !allowed.Allows(assignee)) ||
            attachment is not null && (!Contains(options, attachment) || !allowed.Allows(attachment))) {
            throw new UnauthorizedAccessException();
        }
    }

    internal async Task<ProjectStructureTargets> TargetsAsync(CancellationToken token, IReadOnlyList<ProjectStructureTaskResourceOption>? options = null) {
        await RequireAsync(true, token);
        Guid[] Keys(ProjectStructureTaskResourceKind kind) => options?.Where(o => o.Kind == kind && !o.IsSensitive)
            .Select(o => o.ResourceId).Distinct().ToArray() ?? [];
        var targets = await readTargets(Keys(ProjectStructureTaskResourceKind.Person), Keys(ProjectStructureTaskResourceKind.Agent), token);
        await RequireAsync(true, token);
        return targets;
    }

    internal async Task<ProjectCalendarSurface> ProjectCalendarAsync(ProjectCalendarSurface calendar, CancellationToken token) {
        if (!Active || calendar.ExpectedProjectAdmission != project || !features.HasFlag(ProjectWorkspaceFeatures.Gantt)) {
            throw new UnauthorizedAccessException();
        }
        await RequireScheduleAsync(project, false, token);
        var graph = await structure.ReadAsync(project.ProjectId, token);
        if (!Active || graph.Project != project || graph.Features != features) {
            throw new UnauthorizedAccessException();
        }
        var visible = graph.Nodes.Where(node => node.RecordId != Guid.Empty && node.Kind is not
            (ProjectObjectType.File or ProjectObjectType.WorkflowDefinition or ProjectObjectType.ProcessDefinition))
            .Select(node => node.RecordId).ToHashSet();
        var events = calendar.Events.Where(item => visible.Contains(item.Id))
            .Select(item => item with { ArtifactKind = string.Empty, ArtifactId = null,
                Route = Pages.ProjectStructureUrlCodec.Route(project.ProjectId) }).ToArray();
        return calendar with { Events = events, ViewStateJson = null };
    }

    internal async ValueTask RequireAttachmentsAsync(CancellationToken token) {
        if (!Active) {
            throw new UnauthorizedAccessException();
        }
        if (attachments is { Names.Count: > 0 } visible) {
            await structure.RequireFilesForMutationAsync(project, visible.Names.Keys.ToArray(), token);
            if (!Active) {
                throw new UnauthorizedAccessException();
            }
        }
    }

    internal ProjectStructureNode ProjectAttachment(ProjectStructureNode node) {
        if (!Active || node.ProjectId != project.ProjectId || node.RecordId is not { } id ||
            attachments is null || !attachments.Names.TryGetValue(id, out var name)) {
            throw new UnauthorizedAccessException();
        }
        return ProjectAttachment(node, name);
    }

    private static ProjectStructureNode ProjectAttachment(ProjectStructureNode node, string name) => node with {
        SourceFingerprint = ProjectStructureNodeStateGuard.Fingerprint(node),
        MediaOriginalFileName = name, Route = string.Empty, MediaRelativePath = string.Empty,
        StorageObjectReferenceJson = string.Empty, MetadataJson = "{}", NodeReferences = null, ArtifactId = null
    };

    internal void Accept(Projection projection) {
        if (!Active || projection.Surface.ExpectedProjectAdmission != project) {
            throw new UnauthorizedAccessException();
        }
        attachments = projection.Files;
    }

    internal async Task<Projection> ProjectAsync(ProjectStructureSurface source, CancellationToken token) {
        if (!Active || source.ExpectedProjectAdmission != project) {
            throw new UnauthorizedAccessException();
        }
        var graph = await structure.ReadAsync(source.ProjectId, token);
        if (graph.Project != project || graph.Features != features || !Active) {
            throw new UnauthorizedAccessException();
        }
        return ProjectVisibleStructure(source, graph);
    }

    internal static Projection ProjectVisibleStructure(ProjectStructureSurface source, SharedStructureGraph graph) {
        var project = graph.Project;
        if (source.ExpectedProjectAdmission != project || source.ProjectId != project.ProjectId) {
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
            if (node.ObjectType == ProjectObjectType.File) {
                nodes.Add(ProjectAttachment(node, item.Title));
            } else if (node.ObjectType is ProjectObjectType.WorkflowDefinition or ProjectObjectType.ProcessDefinition) {
                nodes.Add(node with { Title = item.Title, Subtitle = string.Empty, Notes = string.Empty, Route = item.Definition switch {
                        { Kind: ProjectAutomationKind.Workflow, Version: { } pin } link => $"/agents/workflows/{link.Definition:D}?version={pin:D}",
                        { Kind: ProjectAutomationKind.Process } link => $"/projects/{source.ProjectId:D}/processes/workspace?definitionId={link.Definition:D}",
                        _ => string.Empty
                    },
                    MediaOriginalFileName = string.Empty,
                    MediaRelativePath = string.Empty, StorageObjectReferenceJson = string.Empty,
                    MetadataJson = "{}", NodeReferences = null, ArtifactId = item.Definition?.Definition,
                    SourceFingerprint = ProjectStructureNodeStateGuard.Fingerprint(node) });
            } else if (OwnsContent(node.ObjectType, node.ObjectSubtype)) {
                // The server-side reference collection is part of the optimistic concurrency fingerprint.
                nodes.Add(node);
            }
        }
        var files = graph.Features.HasFlag(ProjectWorkspaceFeatures.Files) && graph.AttachmentNodes.Length > 0
            ? new AttachmentScope(graph.AttachmentNodes, graph.Nodes.Where(row => row.Kind == ProjectObjectType.File)
                .ToDictionary(row => row.RecordId, row => row.Title))
            : null;
        var ids = nodes.Select(node => node.Id).ToHashSet(StringComparer.Ordinal);
        return new(source with {
            Nodes = nodes.Select(node => node.ParentId is { } id && !ids.Contains(id) ? node with { ParentId = graph.RootId } : node).ToArray(),
            Links = source.Links.Where(link => ids.Contains(link.SourceId) && ids.Contains(link.TargetId)).ToArray(),
            HierarchyAdmissions = new Dictionary<Guid, ProjectWriteAdmission> { [project.ProjectId] = project },
            ViewStateJson = null
        }, files);
    }

    internal static bool OwnsContent(ProjectObjectType kind, string subtype) =>
        kind == ProjectObjectType.Repository && subtype is "remote" or "" ||
        kind is ProjectObjectType.PromptFlow or ProjectObjectType.PromptSession or ProjectObjectType.PromptStep
        or ProjectObjectType.Connector or ProjectObjectType.ProjectBlock or ProjectObjectType.Meeting
        or ProjectObjectType.Link or ProjectObjectType.TestPlan or ProjectObjectType.TestEvidence or ProjectObjectType.Transcript
        or ProjectObjectType.WorkItem or ProjectObjectType.Phase or ProjectObjectType.Milestone or ProjectObjectType.Note or ProjectObjectType.Decision;
}

public sealed record ProjectStructureTargets(IReadOnlySet<Guid> People, IReadOnlySet<Guid> AgentParties,
    IReadOnlySet<Guid> Workflows, IReadOnlySet<Guid> Processes) {
    internal bool Allows(ProjectStructureTaskResourceSelection resource) => resource switch {
        { Kind: ProjectStructureTaskResourceKind.Person, VersionId: null } => People.Contains(resource.ResourceId),
        { Kind: ProjectStructureTaskResourceKind.Agent, VersionId: null } => AgentParties.Contains(resource.ResourceId),
        { Kind: ProjectStructureTaskResourceKind.Workflow, VersionId: { } pin } => pin != Guid.Empty && Workflows.Contains(resource.ResourceId),
        { Kind: ProjectStructureTaskResourceKind.Process, VersionId: null } => Processes.Contains(resource.ResourceId),
        _ => false
    };

    internal IReadOnlyList<ProjectStructureTaskResourceOption> Filter(IEnumerable<ProjectStructureTaskResourceOption> options) =>
        options.Where(o => !o.IsSensitive && Allows(new(o.Kind, o.ResourceId, o.VersionId)))
            .Select(o => o.Kind is ProjectStructureTaskResourceKind.Agent or ProjectStructureTaskResourceKind.Person
                ? o with { Description = string.Empty, TypeLabel = o.Kind.ToString() } : o).ToArray();
}
