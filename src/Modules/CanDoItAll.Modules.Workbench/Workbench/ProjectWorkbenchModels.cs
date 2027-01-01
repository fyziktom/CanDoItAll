using System.Text.Json;
using System.Text.Json.Serialization;
using System.ComponentModel.DataAnnotations.Schema;
using CanDoItAll.Infrastructure.Persistence;
using CanDoItAll.Infrastructure.Storage;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.Resources;
using CanDoItAll.Modules.TestLab;
using CanDoItAll.Modules.Workbench.CanvasAdapters;
using CanDoItAll.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CanDoItAll.Modules.Workbench;

/// <summary>
/// Command resolved for a project structure node, as a JSON integer: 0 Open, 1 Wizard, 2 Branch, 3 Test, 4 Skip,
/// 5 MarkUsed. Test returns the project's Test Lab. Open and Wizard return the node's page and, for prompt nodes,
/// first create the node's Prompt Gallery prompt when it has none. Branch, Skip and MarkUsed return the node's page
/// without other effects.
/// </summary>
public enum ProjectStructureCommandKind
{
    Open,
    Wizard,
    Branch,
    Test,
    Skip,
    MarkUsed
}

public enum ProjectObjectPlacementIntent
{
    CallerControlled,
    AutomaticAroundParent
}

public enum ProjectObjectTaskPricingInitialization
{
    ClearAuthoritativePricing,
    PreserveValidatedAuthoritativePricing
}

public static class ProjectObjectSubtypePolicy
{
    public const string Task = "task";

    public static string Normalize(ProjectObjectType objectType, string? value)
    {
        var normalized = value?.Trim() ?? string.Empty;
        return objectType == ProjectObjectType.WorkItem &&
            string.Equals(normalized, Task, StringComparison.OrdinalIgnoreCase)
                ? Task
                : normalized;
    }
}

public sealed partial class ProjectObjectRecord : IProjectObject
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ProjectId { get; set; }
    public string NodeKey { get; set; } = string.Empty;
    public ProjectObjectType ObjectType { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Subtitle { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public string Notes { get; set; } = string.Empty;
    public string ObjectSubtype { get; set; } = string.Empty;
    public string ProgressMode { get; set; } = string.Empty;
    public int ProgressPercent { get; set; } = ProjectProgressPolicy.UntrackedPercent;
    public string MarkersJson { get; set; } = "[]";
    public int Priority { get; set; }
    public string MetadataJson { get; set; } = "{}";
    public string? ParentNodeKey { get; set; }
    public double PositionX { get; set; }
    public double PositionY { get; set; }
    public DateTimeOffset? StartUtc { get; set; }
    public DateTimeOffset? EndUtc { get; set; }
    public int? DurationSeconds { get; set; }
    public bool IsSystemManaged { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }

    [NotMapped]
    internal ProjectNodeBindingState Binding { get; set; } = ProjectNodeBindingState.Empty;

    [NotMapped]
    internal ProjectNodeReferenceCollection NodeReferences { get; set; } = ProjectNodeReferenceCollection.Empty;
}

internal sealed class ProjectObjectRecordConfiguration : IEntityTypeConfiguration<ProjectObjectRecord>
{
    public void Configure(EntityTypeBuilder<ProjectObjectRecord> builder)
    {
        builder.ToTable("Workbench_ProjectObjects");
        builder.HasKey(item => item.Id);
        builder.Property(item => item.NodeKey).HasMaxLength(160).IsRequired();
        builder.Property(item => item.Title).HasMaxLength(200).IsRequired();
        builder.Property(item => item.Subtitle).HasMaxLength(240);
        builder.Property(item => item.Status).HasMaxLength(120);
        builder.Property(item => item.Notes).HasColumnType("TEXT");
        builder.Property(item => item.ObjectSubtype).HasMaxLength(120);
        builder.Property(item => item.ProgressMode).HasMaxLength(32);
        builder.Property(item => item.MarkersJson).HasColumnType("TEXT");
        builder.Property(item => item.MetadataJson).HasColumnType("TEXT");
        builder.Property(item => item.ParentNodeKey).HasMaxLength(160);
        builder.Ignore(item => item.Binding);
        builder.Ignore(item => item.NodeReferences);
        builder.HasIndex(item => new { item.ProjectId, item.NodeKey }).IsUnique();
        builder.HasIndex(item => new { item.ProjectId, item.ObjectType, item.ObjectSubtype, item.IsSystemManaged });
        builder.HasIndex(item => new { item.ProjectId, item.ParentNodeKey, item.ObjectType, item.IsSystemManaged });
    }
}

public sealed class ProjectObjectLinkRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ProjectId { get; set; }
    public string SourceNodeKey { get; set; } = string.Empty;
    public string TargetNodeKey { get; set; } = string.Empty;
    public ProjectObjectLinkKind LinkKind { get; set; }
    public bool IsSystemManaged { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
}

internal sealed class ProjectObjectLinkRecordConfiguration : IEntityTypeConfiguration<ProjectObjectLinkRecord>
{
    public void Configure(EntityTypeBuilder<ProjectObjectLinkRecord> builder)
    {
        builder.ToTable("Workbench_ProjectObjectLinks");
        builder.HasKey(item => item.Id);
        builder.Property(item => item.SourceNodeKey).HasMaxLength(160).IsRequired();
        builder.Property(item => item.TargetNodeKey).HasMaxLength(160).IsRequired();
        builder.HasIndex(item => new { item.ProjectId, item.SourceNodeKey, item.TargetNodeKey, item.LinkKind, item.IsSystemManaged }).IsUnique();
        builder.HasIndex(item => new { item.ProjectId, item.LinkKind, item.IsSystemManaged });
    }
}

public sealed class ProjectWorkbenchViewStateRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ProjectId { get; set; }
    public string SurfaceKind { get; set; } = string.Empty;
    public string StateJson { get; set; } = "{}";
    public DateTimeOffset UpdatedAtUtc { get; set; }
}

internal sealed class ProjectWorkbenchViewStateRecordConfiguration : IEntityTypeConfiguration<ProjectWorkbenchViewStateRecord>
{
    public void Configure(EntityTypeBuilder<ProjectWorkbenchViewStateRecord> builder)
    {
        builder.ToTable("Workbench_ViewStates");
        builder.HasKey(item => item.Id);
        builder.Property(item => item.SurfaceKind).HasMaxLength(80).IsRequired();
        builder.Property(item => item.StateJson).HasColumnType("TEXT");
        builder.HasIndex(item => new { item.ProjectId, item.SurfaceKind }).IsUnique();
    }
}

/// <summary>
/// Role of a node in the project hierarchy shown in a structure, as a JSON integer. 0 None (an ordinary node),
/// 1 ActiveProject (the root node of the project being read, <c>project:{projectId}</c>), 2 Subproject (a child
/// project, <c>project-child:{projectId}</c>), 3 ParentProject (a parent project linked to the root node,
/// <c>project-related-parent:{projectId}</c>), 4 AdditionalParentProject (a parent-project node that is not linked
/// to the root node).
/// </summary>
public enum ProjectStructureProjectRole
{
    None,
    ActiveProject,
    Subproject,
    ParentProject,
    AdditionalParentProject
}

public sealed record ProjectStructureNode(
    string Id,
    string? ParentId,
    ProjectObjectType ObjectType,
    string ObjectSubtype,
    string Title,
    string Subtitle,
    string Status,
    string Notes,
    string Route,
    string ArtifactKind,
    Guid? ArtifactId,
    string MediaRelativePath,
    string MediaContentType,
    string MediaOriginalFileName,
    double X,
    double Y,
    ProjectObjectVisualProfile VisualProfile,
    IReadOnlyList<string> Badges,
    string ProgressMode,
    int ProgressPercent,
    string MarkerIcon,
    string MarkerTone,
    string MarkerLabel,
    IReadOnlyList<ProjectNodeMarker> Markers,
    int Priority,
    DateTimeOffset? StartUtc = null,
    DateTimeOffset? EndUtc = null,
    string MetadataJson = "{}",
    string StorageObjectReferenceJson = "",
    ProjectStructureProjectRole ProjectRole = ProjectStructureProjectRole.None,
    Guid? RelatedProjectId = null,
    int ParentProjectCount = 0,
    int? DurationSeconds = null,
    ProjectNodeReferenceCollection? NodeReferences = null,
    bool IsSystemManaged = false,
    Guid ProjectId = default) {
    [JsonIgnore]
    public Guid? RecordId { get; init; }

    internal ProjectStructureContentFingerprint? SourceFingerprint { get; init; }
}

[System.ComponentModel.Description("Relationship between project structure nodes, with its stored endpoints and occurrence identity when available. RelatesTo works in either direction.")]
public sealed record ProjectStructureLink(
    [property: System.ComponentModel.Description("Source node key of the relationship.")] string SourceId,
    [property: System.ComponentModel.Description("Target node key of the relationship.")] string TargetId,
    [property: System.ComponentModel.Description(ProjectStructureMutationStateDescriptions.LinkKind)] ProjectObjectLinkKind Kind,
    [property: System.ComponentModel.Description("True for a caller-created link; false for a relationship maintained by its owner.")] bool IsUserAuthored,
    [property: System.ComponentModel.Description("Link occurrence identity when available. Projected relationships can have transient identities; only persisted user-authored links provide mutation state.")] Guid? RecordId = null);

public sealed record ProjectStructureSurface(
    Guid ProjectId,
    string ProjectName,
    IReadOnlyList<ProjectStructureNode> Nodes,
    IReadOnlyList<ProjectStructureLink> Links,
    string? ViewStateJson) {
    public ProjectWriteAdmission? ExpectedProjectAdmission { get; init; }
    internal IReadOnlyDictionary<Guid, ProjectWriteAdmission> HierarchyAdmissions { get; init; } = new Dictionary<Guid, ProjectWriteAdmission>();
}

public sealed record ProjectCalendarEvent(
    Guid Id,
    string NodeKey,
    string Title,
    DateTimeOffset StartUtc,
    DateTimeOffset EndUtc,
    string Status,
    string Route,
    string ArtifactKind,
    Guid? ArtifactId,
    ProjectObjectType ObjectType,
    string AccentColor);

public sealed record ProjectCalendarSurface(
    Guid ProjectId,
    string ProjectName,
    IReadOnlyList<ProjectCalendarEvent> Events,
    string PreferredView,
    string? ViewStateJson) {
    public ProjectWriteAdmission? ExpectedProjectAdmission { get; init; }
}

public sealed record ProjectWorkbenchUnavailableState(
    Guid ProjectId,
    string Title,
    string Description,
    string SafeRoute);

public sealed record ProjectStructureLoadResult(
    ProjectStructureSurface? Surface,
    ProjectWorkbenchUnavailableState? UnavailableState)
{
    public bool IsSuccess => Surface is not null;
}

public sealed record ProjectCalendarLoadResult(
    ProjectCalendarSurface? Surface,
    ProjectWorkbenchUnavailableState? UnavailableState)
{
    public bool IsSuccess => Surface is not null;
}

internal sealed record ProjectTaskAssetTarget(string ParentKey, Guid TaskId, Guid AssetId);

public sealed record ProjectObjectCreateRequest(
    ProjectObjectType ObjectType,
    string Title,
    string Subtitle,
    string Notes,
    string? ParentNodeKey,
    double? X = null,
    double? Y = null,
    DateTimeOffset? StartUtc = null,
    DateTimeOffset? EndUtc = null,
    string? ObjectSubtype = null,
    ProjectObjectMediaPayload? Media = null,
    string? MetadataJson = null,
    int? DurationSeconds = null,
    ProjectNodeReferenceCollection? NodeReferences = null,
    ProjectObjectExternalBindingRequest? ExternalBinding = null,
    string? Status = null,
    ProjectObjectPlacementIntent PlacementIntent = ProjectObjectPlacementIntent.CallerControlled,
    ProjectObjectTaskPricingInitialization TaskPricingInitialization =
        ProjectObjectTaskPricingInitialization.ClearAuthoritativePricing) {
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ProjectNodeInitialSignals? InitialSignals { get; init; }

    [JsonIgnore]
    internal ProjectTaskAssetTarget? TaskAsset { get; init; }

    [JsonIgnore]
    public IReadOnlyList<ProjectStructureNode> ExpectedParticipants { get; init; } = [];

    [JsonIgnore]
    public ProjectWriteAdmission? ExpectedProjectAdmission { get; init; }

    [JsonIgnore]
    public ProjectProcessMutationAdmission? ProcessMutationAdmission { get; init; }

    [JsonIgnore]
    public ProjectAgentMutationAdmission? AgentMutationAdmission { get; init; }
    [JsonIgnore]
    internal ProjectWorkflowMutationAdmission? WorkflowMutationAdmission { get; init; }

}

public sealed record ProjectObjectExternalBindingRequest(
    string Route,
    string ArtifactKind,
    Guid? ArtifactId);

public sealed record ProjectObjectEditRequest(
    string Title,
    string Subtitle,
    string Notes,
    DateTimeOffset? StartUtc,
    DateTimeOffset? EndUtc,
    string MetadataJson,
    int? DurationSeconds = null,
    ProjectNodeReferenceCollection? NodeReferences = null) {
    [JsonIgnore]
    public ProjectWriteAdmission? ExpectedProjectAdmission { get; init; }

    [JsonIgnore]
    public ProjectStructureNode? ExpectedNode { get; init; }

    public ProjectStructureNodeState? ExpectedState { get; init; }


    [JsonIgnore]
    public ProjectProcessMutationAdmission? ProcessMutationAdmission { get; init; }

    [JsonIgnore]
    public ProjectAgentMutationAdmission? AgentMutationAdmission { get; init; }
}

public sealed record ProjectObjectReclassificationRequest(
    ProjectObjectType TargetObjectType,
    string TargetObjectSubtype,
    string Title,
    string Subtitle,
    string Notes,
    string MetadataJson = "{}",
    DateTimeOffset? StartUtc = null,
    DateTimeOffset? EndUtc = null,
    int? DurationSeconds = null,
    bool UpdateTiming = false) {
    [JsonIgnore]
    public ProjectStructureNode? ExpectedNode { get; init; }

    public ProjectStructureNodeState? ExpectedState { get; init; }
    [JsonIgnore]
    public ProjectObjectType? ExpectedObjectType { get; init; }

    [JsonIgnore]
    public string? ExpectedObjectSubtype { get; init; }

    [JsonIgnore]
    public ProjectWriteAdmission? ExpectedProjectAdmission { get; init; }

    [JsonIgnore]
    public ProjectProcessMutationAdmission? ProcessMutationAdmission { get; init; }

    [JsonIgnore]
    public ProjectAgentMutationAdmission? AgentMutationAdmission { get; init; }
}

public sealed record ProjectObjectSeedRequest(
    ProjectObjectType ObjectType,
    string Title,
    string Subtitle,
    string Notes,
    DateTimeOffset? StartUtc = null,
    DateTimeOffset? EndUtc = null,
    string? ObjectSubtype = null,
    string? MetadataJson = null,
    int? DurationSeconds = null);

/// <summary>
/// Inline file content sent with a request, for example for an asset, an asset revision, a node with a picture or an
/// imported document. Node creation, asset creation and asset revisions reject decoded content over 25 MiB with HTTP
/// 413 <c>MediaPayloadTooLarge</c>.
/// </summary>
/// <param name="FileName">
/// File name to store, for example <c>diagram.png</c>; required, a blank name is rejected with HTTP 400
/// <c>FileNameRequired</c>.
/// </param>
/// <param name="ContentType">Media type of the content, for example <c>image/png</c>.</param>
/// <param name="Base64Data">
/// The file content, base64-encoded; required. Blank content is rejected with HTTP 400 <c>MediaPayloadRequired</c> and
/// invalid base64 with HTTP 400 <c>InvalidBase64Payload</c>.
/// </param>
public sealed record ProjectObjectMediaPayload(
    string FileName,
    string ContentType,
    string Base64Data) {
    internal Guid? SharedStorageId { get; init; }
}

public static class ProjectStructureAssetUploadLimits
{
    public const long MaximumFileBytes = 25L * 1024L * 1024L;
    public const long MaximumBase64Characters = 4L * ((MaximumFileBytes + 2L) / 3L);
}

public sealed record ProjectCanvasContextActionRequest(
    string? NodeId,
    string Action,
    double X,
    double Y);

public sealed record ProjectNodeMoveRequest(
    string NodeId,
    double X,
    double Y);

/// <summary>
/// Result of a committed transfer of project structure nodes into another project. All lists are empty when there was
/// nothing to move.
/// </summary>
/// <param name="TargetProjectId">Identifier of the project that received the nodes.</param>
/// <param name="MovedNodeIds">
/// Identifiers of every node that moved, sorted ordinally; node identifiers do not change when nodes move.
/// </param>
/// <param name="MovedRootCount">
/// Number of moved nodes whose parent did not move; they are now children of the target project's root.
/// </param>
/// <param name="MovedLinkCount">Number of links between moved nodes; they moved with the nodes.</param>
/// <param name="RemovedBoundaryLinks">Links that were deleted because one end moved and the other stayed.</param>
public sealed record ProjectStructureSubprojectTransferResult(
    Guid TargetProjectId,
    IReadOnlyList<string> MovedNodeIds,
    int MovedRootCount,
    int MovedLinkCount,
    IReadOnlyList<ProjectStructureBoundaryLinkRemoval> RemovedBoundaryLinks)
{
    /// <summary>Number of nodes that moved, equal to the number of <c>movedNodeIds</c>.</summary>
    public int MovedNodeCount => MovedNodeIds.Count;
}

public enum ProjectStructureTransferCommitState
{
    WorkbenchCommitted = 1
}

public enum ProjectStructureTransferReconciliationStatus
{
    Pending = 0,
    WorkbenchCommitted = 1,
    Completed = 2,
    Failed = 4
}

public sealed record ProjectStructureTransferRecovery(
    Guid TargetProjectId,
    Guid DurableMutationId,
    ProjectStructureTransferReconciliationStatus DurableMutationStatus,
    ProjectStructureTransferCommitState CommitState,
    string RetryGuidance);

/// <summary>
/// A link deleted by a transfer because it connected a moved node with a node that stayed in the source project.
/// </summary>
/// <param name="LinkId">Identifier of the deleted link.</param>
/// <param name="SourceNodeId">Identifier of the link's source node.</param>
/// <param name="TargetNodeId">Identifier of the link's target node.</param>
/// <param name="LinkKind">
/// Kind of the deleted link, as a JSON integer: 0 Contains, 1 DependsOn, 2 Uses, 3 Validates, 4 Tests, 5 Blocks,
/// 6 DerivedFrom, 7 BelongsTo, 8 RelatesTo.
/// </param>
/// <param name="IsSystemManaged">True when the application had created the link rather than a user.</param>
public sealed record ProjectStructureBoundaryLinkRemoval(
    Guid LinkId,
    string SourceNodeId,
    string TargetNodeId,
    ProjectObjectLinkKind LinkKind,
    bool IsSystemManaged);

/// <summary>Result of an automatic re-layout of a node's descendants on the structure canvas.</summary>
/// <param name="RootNodeId">Identifier of the node whose descendants were repositioned.</param>
/// <param name="DescendantCount">Number of descendants of the node; 0 means nothing was moved.</param>
/// <param name="RepositionedNodeCount">Number of nodes whose canvas position was updated.</param>
public sealed record ProjectStructureSubtreeRecompositionResult(
    string RootNodeId,
    int DescendantCount,
    int RepositionedNodeCount);

public sealed record ProjectStructureClipboardCopyResult(
    IReadOnlyList<string> RootNodeIds,
    IReadOnlyDictionary<string, string> NodeIdMap,
    IReadOnlyList<ProjectStructureCopyOmittedLink> OmittedBoundaryLinks);

public enum ProjectStructureClipboardCopyTaskPolicy
{
    AllowCanonicalTasks = 0,
    NonTaskStructureOnly = 1
}

/// <summary>
/// Caller-created link that a subtree copy did not copy because one end lies outside the copied set. The original link
/// is unchanged.
/// </summary>
/// <param name="LinkId">Identifier of the original link record.</param>
/// <param name="SourceNodeId">Identifier of the original link's source node.</param>
/// <param name="TargetNodeId">Identifier of the original link's target node.</param>
/// <param name="LinkKind">
/// Meaning of the link, as a JSON integer: 0 Contains, 1 DependsOn, 2 Uses, 3 Validates, 4 Tests, 5 Blocks,
/// 6 DerivedFrom, 7 BelongsTo, 8 RelatesTo.
/// </param>
public sealed record ProjectStructureCopyOmittedLink(
    Guid LinkId,
    string SourceNodeId,
    string TargetNodeId,
    ProjectObjectLinkKind LinkKind);

internal sealed record SavedMediaDescriptor(
    string RelativePath,
    string Route,
    string ContentType,
    string OriginalFileName,
    string ArtifactKind,
    string StorageObjectReferenceJson,
    MermaidDiagramKind MermaidDiagramKind);

/* codex-capsule
kind: service
name: ProjectWorkbenchService
summary: Owns the unified project object graph, workbench projections, calendar view state, and typed structure commands.
owns: project-graph, structure-canvas-projection, calendar-projection, view-state
deps: WorkbenchDbContext, ProjectRecordQueryService, ProjectStructureMutationScopeFactory, ProjectAssetStorageService, ProjectStructureAssemblyService, ProjectWorkbenchRelationService, ProjectWorkbenchLifecycleService, ProjectWorkbenchCommandService, ProjectWorkbenchCrossModuleMutationService, ProjectStructureRuntimeNodeMetadataBoundary
risks: stale-cross-module-sync, graph-drift
tests: integration:ProjectWorkbenchServiceTests
inputs: project id, command requests, graph mutations
outputs: ProjectStructureSurface, ProjectCalendarSurface, ArtifactReference
*/
public sealed partial class ProjectWorkbenchService(
    IDbContextFactory<WorkbenchDbContext> dbContextFactory,
    ProjectStructureMutationScopeFactory mutationScopes,
    ProjectRecordQueryService projects,
    IClock clock,
    ProjectAssetStorageService assetStorageService,
    ProjectStructureAssemblyService projectStructureAssemblyService,
    ProjectWorkbenchRelationService relationService,
    ProjectWorkbenchLifecycleService lifecycleService,
    ProjectWorkbenchCommandService commandService,
    ProjectWorkbenchCrossModuleMutationService crossModuleMutationService,
    ProjectStructureRuntimeNodeMetadataBoundary runtimeMetadataBoundary) : IProjectWorkbenchSeedService, IAdmittedProjectWorkbenchSeedService
{
    public ProjectWorkbenchService(
        IDbContextFactory<WorkbenchDbContext> dbContextFactory,
        ProjectStructureMutationScopeFactory mutationScopes,
        ProjectRecordQueryService projects,
        IClock clock,
        IStoragePlacementService storagePlacementService,
        ProjectManagedStoragePhysicalIdentityPolicy physicalIdentityPolicy,
        ProjectStructureAssemblyService projectStructureAssemblyService,
        ProjectWorkbenchRelationService relationService,
        ProjectWorkbenchLifecycleService lifecycleService,
        ProjectWorkbenchCommandService commandService,
        ProjectWorkbenchCrossModuleMutationService crossModuleMutationService,
        ProjectStructureRuntimeNodeMetadataBoundary runtimeMetadataBoundary)
        : this(
            dbContextFactory,
            mutationScopes,
            projects,
            clock,
            new ProjectAssetStorageService(
                storagePlacementService,
                new ProjectAssetCreationService(),
                physicalIdentityPolicy),
            projectStructureAssemblyService,
            relationService,
            lifecycleService,
            commandService,
            crossModuleMutationService,
            runtimeMetadataBoundary)
    {
    }

    private const string GanttTaskSubtype = "task";
    private const string GanttViewStateSurfaceKind = "gantt";
    private static readonly ProjectStructureInvariantService InvariantService = new();

    public async Task<ProjectStructureSurface> GetStructureAsync(Guid projectId, CancellationToken cancellationToken = default)
    {
        var loadResult = await TryGetStructureAsync(projectId, cancellationToken);
        return loadResult.Surface
            ?? throw new ProjectStructureAgentException(
                404,
                "ProjectNotFound",
                $"Project '{projectId:D}' does not exist in the active database profile.");
    }

    public async Task<ProjectStructureLoadResult> TryGetStructureAsync(Guid projectId, CancellationToken cancellationToken = default)
    {
        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        await ProjectWorkbenchSchemaInitializer.EnsureAsync(dbContext, cancellationToken);
        var project = await projects.GetAsync(projectId, cancellationToken);
        if (project is null)
        {
            return new ProjectStructureLoadResult(
                null,
                new ProjectWorkbenchUnavailableState(
                    projectId,
                    "Project structure unavailable",
                    "This project does not exist in the active database profile anymore. Return to the project list or switch back to the previous database profile.",
                    "/projects"));
        }

        var assembly = await projectStructureAssemblyService.LoadAsync(dbContext, projectId, cancellationToken);
        var viewState = await LoadViewStateAsync(dbContext, projectId, "structure", cancellationToken);
        var mappedNodes = ProjectWorkbenchNodeMapper.MapStructureNodes(assembly.Nodes, assembly.Links);
        var admission = mutationScopes.BindSnapshot(project);
        if (assembly.ProjectLifetimes.TryGetValue(projectId, out var projectedLifetime) && projectedLifetime != admission.LifetimeId) {
            throw new ProjectWriteAdmissionRejectedException(admission);
        }

        return new ProjectStructureLoadResult(
            new ProjectStructureSurface(
                project.Id,
                project.Name,
                mappedNodes,
                assembly.Links.Select(link => new ProjectStructureLink(link.SourceNodeKey, link.TargetNodeKey, link.LinkKind, !link.IsSystemManaged, link.Id)).ToList(),
                viewState) {
                    ExpectedProjectAdmission = admission,
                    HierarchyAdmissions = assembly.ProjectLifetimes.ToDictionary(pair => pair.Key,
                        pair => new ProjectWriteAdmission(admission.DatabaseProfileId, pair.Key, pair.Value))
                },
            null);
    }

    public async Task<ProjectCalendarSurface> GetCalendarAsync(Guid projectId, CancellationToken cancellationToken = default)
    {
        var loadResult = await TryGetCalendarAsync(projectId, cancellationToken);
        return loadResult.Surface
            ?? throw new InvalidOperationException($"Project '{projectId}' was not found in the active database profile.");
    }

    public async Task<ProjectCalendarLoadResult> TryGetCalendarAsync(Guid projectId, CancellationToken cancellationToken = default)
    {
        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        await ProjectWorkbenchSchemaInitializer.EnsureAsync(dbContext, cancellationToken);
        var project = await projects.GetAsync(projectId, cancellationToken);
        if (project is null)
        {
            return new ProjectCalendarLoadResult(
                null,
                new ProjectWorkbenchUnavailableState(
                    projectId,
                    "Project calendar unavailable",
                    "This project does not exist in the active database profile anymore. Return to the project list or switch back to the previous database profile.",
                    "/projects"));
        }

        var assembly = await projectStructureAssemblyService.LoadAsync(dbContext, projectId, cancellationToken);
        var viewState = await LoadViewStateAsync(dbContext, projectId, "calendar", cancellationToken);
        var preferredView = ResolvePreferredCalendarView(viewState);
        var events = assembly.Nodes
            .Where(item => item.StartUtc.HasValue && item.EndUtc.HasValue)
            .OrderBy(item => item.StartUtc)
            .ThenBy(item => item.EndUtc)
            .ThenBy(item => item.Title)
            .Select(item => new ProjectCalendarEvent(
                item.Id,
                item.NodeKey,
                item.Title,
                item.StartUtc!.Value,
                item.EndUtc!.Value,
                item.Status,
                item.Binding.Route,
                item.Binding.ExternalArtifactKind,
                item.Binding.ExternalArtifactId,
                item.ObjectType,
                ProjectNodeKindRegistry.ResolveVisualProfile(item.ObjectType, item.ObjectSubtype, item.Status).AccentColor))
            .ToList();

        return new ProjectCalendarLoadResult(
            new ProjectCalendarSurface(project.Id, project.Name, events, preferredView, viewState) {
                ExpectedProjectAdmission = mutationScopes.BindSnapshot(project)
            },
            null);
    }

    public Task<ProjectStructureNode> CreateObjectAsync(
        Guid projectId,
        ProjectObjectCreateRequest request,
        CancellationToken cancellationToken = default,
        Func<CancellationToken, ValueTask>? authorizeCommit = null)
        => CreateOrdinaryObjectAsync(
            projectId,
            request,
            allowCanonicalTaskResourceChild: false,
            cancellationToken, authorizeCommit);

    internal Task<ProjectStructureNode> CreateCanonicalTaskResourceObjectAsync(
        Guid projectId,
        ProjectObjectCreateRequest request,
        CancellationToken cancellationToken = default,
        Func<CancellationToken, ValueTask>? authorizeCommit = null)
        => CreateOrdinaryObjectAsync(
            projectId,
            request,
            allowCanonicalTaskResourceChild: true,
            cancellationToken, authorizeCommit);

    private async Task<ProjectStructureNode> CreateOrdinaryObjectAsync(
        Guid projectId,
        ProjectObjectCreateRequest request,
        bool allowCanonicalTaskResourceChild,
        CancellationToken cancellationToken,
        Func<CancellationToken, ValueTask>? authorizeCommit = null) {
        var result = await CreateObjectCoreAsync(projectId, request, allowCanonicalTaskResourceChild, cancellationToken, authorizeCommit: authorizeCommit);
        return result.Node;
    }

    private async Task<ProjectWorkflowContributionResult> CreateObjectCoreAsync(
        Guid projectId,
        ProjectObjectCreateRequest request,
        bool allowCanonicalTaskResourceChild,
        CancellationToken cancellationToken,
        CanDoItAll.AgentFramework.Models.WorkflowStructureOutputPlan? contribution = null,
        SavedMediaDescriptor? preparedContributionMedia = null,
        ProjectProcessAssetSnapshot? processAsset = null,
        SavedMediaDescriptor? preparedProcessAssetMedia = null,
        Func<CancellationToken, ValueTask>? authorizeCommit = null)
    {
        if (request.WorkflowMutationAdmission is { } workflowAdmission && workflowAdmission.OutputPlan != contribution ||
                contribution is not null && request.WorkflowMutationAdmission is null) {
            throw new InvalidOperationException("A native Workflow output must retain its exact owner plan and receipt path.");
        }
        SavedMediaDescriptor? preparedSourceMedia = null;
        if (request.ProcessMutationAdmission is not null && request.AgentMutationAdmission is not null) {
            throw new ArgumentException("A native asset cannot mix Process and ordinary Agent authority.", nameof(request));
        }
        var hasSourceAuthority = request.ProcessMutationAdmission is not null || request.AgentMutationAdmission is not null;
        if (contribution is null && processAsset is null && hasSourceAuthority && request.Media is not null) {
            if (request.ProcessMutationAdmission is { } processAdmission) {
                await mutationScopes.RequireProcessMediaPreparationAsync(processAdmission, projectId, cancellationToken);
            } else {
                var preparationAdmission = ProjectAssignmentAdmission.Require(projectId, request.ExpectedProjectAdmission);
                await mutationScopes.RequireAgentMediaPreparationAsync(request.AgentMutationAdmission!, preparationAdmission, cancellationToken);
            }
            var parent = ProjectWorkbenchGraphConventions.NormalizeEditableParentNodeKey(projectId, request.ParentNodeKey);
            var subtype = ProjectObjectSubtypePolicy.Normalize(request.ObjectType, request.ObjectSubtype);
            runtimeMetadataBoundary.ValidateAndCanonicalize(request.ObjectType, subtype, request.Notes, request.MetadataJson);
            await using (var planning = await dbContextFactory.CreateDbContextAsync(cancellationToken)) {
                var nodes = await LoadCreatePlanningNodesAsync(planning, projectId, parent, request, cancellationToken);
                EnsureCanonicalTaskResourceChildAllowed(parent, request.ObjectType, nodes, allowCanonicalTaskResourceChild);
                InvariantService.ValidateParentAssignment(projectId, $"pending:{Guid.NewGuid():N}", parent, nodes);
            }
            preparedSourceMedia = await assetStorageService.SaveAsync(projectId, request.ObjectType, subtype, request.Media, cancellationToken);
        }
        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        await ProjectWorkbenchSchemaInitializer.EnsureAsync(dbContext, cancellationToken);
        await using var mutationScope =
            await mutationScopes.BeginBindingWriteAsync(
                dbContext,
                processAsset is not null
                    ? [ProjectStructureSerializableMutationScope.ForProject(projectId), ProcessAssetScope(processAsset.Plan.Producer.IntentId)]
                    : contribution is null
                    ? [ProjectStructureSerializableMutationScope.ForProject(projectId)]
                    : [ProjectStructureSerializableMutationScope.ForProject(projectId), WorkflowContributionScope(contribution.Identity)],
                cancellationToken, request.ExpectedProjectAdmission is { } expected ? [expected] : null, request.ProcessMutationAdmission, request.AgentMutationAdmission, request.WorkflowMutationAdmission);
        if (contribution is not null && await ReadWorkflowContributionAsync(dbContext, contribution.Identity, cancellationToken) is { } replay) {
            RetainedEvidenceImport.RequireNative(replay.ImportedHistory);
            EnsureContributionMatches(contribution, request, replay.Receipt!);
            return replay;
        }
        if (processAsset is not null) {
            var saved = await ReadProcessAssetAsync(dbContext, processAsset.Plan.Producer.IntentId, cancellationToken)
                ?? throw AssetConflict("The durable asset preparation disappeared before native commit.");
            RetainedEvidenceImport.RequireNative(saved.ImportedHistory);
            if (saved.PlanFingerprint != processAsset.PlanFingerprint || saved.MaterializedFingerprint != processAsset.MaterializedFingerprint ||
                    preparedProcessAssetMedia is null) {
                throw AssetConflict("The native asset no longer matches its prepared target or media.");
            }
            if (saved.Receipt is not null) {
                return new(saved.Node!, null, true, saved.TargetDeleted);
            }
            await RequireProcessAssetTargetAsync(dbContext, processAsset.Plan, cancellationToken);
        }

        var normalizedParentNodeKey = ProjectWorkbenchGraphConventions.NormalizeEditableParentNodeKey(projectId, request.ParentNodeKey);
        await ProjectStructureNodeExpectations.ReadAndEnsureCurrentAsync(dbContext, projectId, request.ExpectedParticipants, cancellationToken);
        var existingNodes = await LoadCreatePlanningNodesAsync(
            dbContext,
            projectId,
            normalizedParentNodeKey,
            request,
            cancellationToken);
        if (contribution is not null) {
            await ValidateWorkflowContributionTargetAsync(dbContext, projectId, normalizedParentNodeKey, contribution, request, cancellationToken);
        }
        if (request.TaskAsset is { } asset) {
            if (request.ObjectType != ProjectObjectType.File || request.Media is null || request.ExpectedProjectAdmission is null ||
                normalizedParentNodeKey != asset.ParentKey || !existingNodes.Any(row => row.Id == asset.TaskId &&
                    row.NodeKey == asset.ParentKey && row.ObjectType == ProjectObjectType.WorkItem && row.ProjectId == projectId)) {
                throw new InvalidOperationException("The task is no longer available for attachments.");
            }
            if (existingNodes.SingleOrDefault(row => row.Id == asset.AssetId) is { } existing) {
                if (existing.ProjectId != projectId || existing.ParentNodeKey != asset.ParentKey ||
                    existing.ObjectType != ProjectObjectType.File || existing.Title != request.Title) {
                    throw new InvalidOperationException("The saved attachment no longer matches the task.");
                }
                if (authorizeCommit is not null) {
                    await authorizeCommit(cancellationToken);
                }
                return new(ProjectWorkbenchNodeMapper.MapStructureNode(existing), null, false, false);
            }
        }
        EnsureCanonicalTaskResourceChildAllowed(
            normalizedParentNodeKey,
            request.ObjectType,
            existingNodes,
            allowCanonicalTaskResourceChild);
        InvariantService.ValidateParentAssignment(projectId, $"pending:{Guid.NewGuid():N}", normalizedParentNodeKey, existingNodes);

        var hasRequestedPosition = request.X.HasValue && request.Y.HasValue;
        var existingCount = existingNodes.Count(item => !item.IsSystemManaged);
        var position = request.PlacementIntent == ProjectObjectPlacementIntent.AutomaticAroundParent
            ? ProjectStructureAutomaticPlacementPolicy.Resolve(
                existingNodes,
                new ProjectStructureAutomaticPlacementRequest(
                    normalizedParentNodeKey,
                    request.ObjectType,
                    request.Title,
                    request.Subtitle,
                    request.Notes,
                    hasRequestedPosition ? (request.X!.Value, request.Y!.Value) : null))
            : hasRequestedPosition
                ? (request.X!.Value, request.Y!.Value)
                : ProjectWorkbenchGraphConventions.GetDefaultPosition(request.ObjectType, existingCount + 1);
        var normalizedObjectSubtype = ProjectObjectSubtypePolicy.Normalize(request.ObjectType, request.ObjectSubtype);
        var runtimeMetadataJson = runtimeMetadataBoundary.ValidateAndCanonicalize(
            request.ObjectType,
            normalizedObjectSubtype,
            request.Notes,
            request.MetadataJson);
        var media = processAsset is not null ? preparedProcessAssetMedia : contribution is not null ? preparedContributionMedia : hasSourceAuthority && request.Media is not null
            ? preparedSourceMedia : await assetStorageService.SaveAsync(
            projectId,
            request.ObjectType,
            normalizedObjectSubtype,
            request.Media,
            cancellationToken);
        var binding = ResolveCreateBinding(projectId, request.ObjectType, media, request.ExternalBinding);
        var metadataJson = ProjectWorkbenchObjectModeling.ResolveMetadataJson(request.ObjectType, normalizedObjectSubtype, runtimeMetadataJson, null, request.Notes, media);
        metadataJson = ProjectStructureCanonicalTaskCreationPolicy.NormalizeMetadataJson(
            request.ObjectType,
            normalizedObjectSubtype,
            metadataJson,
            request.TaskPricingInitialization);
        var resolvedEndUtc = ProjectWorkbenchObjectModeling.ResolveEndUtc(request.StartUtc, request.EndUtc, request.DurationSeconds);
        var normalizedDurationSeconds = ProjectWorkbenchObjectModeling.NormalizeDurationSeconds(request.DurationSeconds, request.StartUtc, resolvedEndUtc);
        var normalizedStatus = string.IsNullOrWhiteSpace(request.Status) ? "Draft" : request.Status.Trim();
        var progress = request.InitialSignals?.Progress ?? ProjectNodeInitialProgress.Zero;

        var record = new ProjectObjectRecord
        {
            Id = processAsset?.Plan.NativeObjectId ?? request.TaskAsset?.AssetId ?? Guid.NewGuid(),
            ProjectId = projectId,
            NodeKey = processAsset is null ? $"custom:{Guid.NewGuid():N}" : ProcessAssetNodeKey(processAsset.Plan.NativeObjectId),
            ObjectType = request.ObjectType,
            Title = string.IsNullOrWhiteSpace(request.Title) ? request.ObjectType.ToString() : request.Title.Trim(),
            Subtitle = request.Subtitle?.Trim() ?? string.Empty,
            Status = normalizedStatus,
            Notes = request.Notes?.Trim() ?? string.Empty,
            ObjectSubtype = normalizedObjectSubtype,
            ProgressMode = progress.Mode,
            ProgressPercent = progress.Percent,
            Priority = request.InitialSignals?.Priority ?? 0,
            MetadataJson = metadataJson,
            ParentNodeKey = normalizedParentNodeKey,
            PositionX = position.Item1,
            PositionY = position.Item2,
            StartUtc = request.StartUtc,
            EndUtc = resolvedEndUtc,
            DurationSeconds = normalizedDurationSeconds,
            CreatedAtUtc = clock.GetUtcNow(),
            UpdatedAtUtc = clock.GetUtcNow(),
            Binding = new ProjectNodeBindingState(
                binding.Route,
                binding.ExternalArtifactKind,
                binding.ExternalArtifactId,
                binding.MediaRelativePath,
                binding.MediaContentType,
                binding.MediaOriginalFileName,
                binding.StorageObjectReferenceJson),
            NodeReferences = request.NodeReferences ?? ProjectNodeReferenceCollection.Empty,
            MarkersJson = ProjectNodeMarkerState.Serialize(request.InitialSignals?.Markers)
        };

        await dbContext.Set<ProjectObjectRecord>().AddAsync(record, cancellationToken);

        ProjectPromptBindingPreparation? promptPreparation = null;
        if (request.ObjectType is ProjectObjectType.PromptFlow or ProjectObjectType.PromptSession or ProjectObjectType.PromptStep) {
            promptPreparation = await commandService.EnsurePromptGalleryArtifactAsync(dbContext, projectId, record, cancellationToken);
        }

        var bindingPlan = await ProjectNodeBindingStorage.PersistAsync(dbContext, record, cancellationToken);
        ProjectWorkflowContributionResult? contributionResult = null;
        if (contribution is not null) {
            ProjectNodeBindingStorage.Apply(record, bindingPlan);
            contributionResult = await StageWorkflowContributionAsync(dbContext, record, contribution, cancellationToken);
        }
        if (processAsset is not null) {
            ProjectNodeBindingStorage.Apply(record, bindingPlan);
            if (processAsset.Plan.CreateRevisionLink) {
                await dbContext.SaveChangesAsync(cancellationToken);
                await relationService.StageUserLinkAsync(dbContext, projectId, record.NodeKey, processAsset.Plan.ParentNodeKey,
                    ProjectObjectLinkKind.DerivedFrom, false, cancellationToken);
            }
            await StageProcessAssetAsync(dbContext, record, processAsset, cancellationToken);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        await mutationScope.CommitAsync(cancellationToken, authorizeCommit);
        await mutationScope.DisposeAsync();
        if (promptPreparation is not null) {
            await commandService.CompletePromptCreationAsync(promptPreparation, cancellationToken);
        }
        ProjectNodeBindingStorage.Apply(record, bindingPlan);
        return contributionResult ?? new(ProjectWorkbenchNodeMapper.MapStructureNode(record), null, false, false);
    }

    private async Task<IReadOnlyList<ProjectObjectRecord>> LoadCreatePlanningNodesAsync(
        WorkbenchDbContext dbContext,
        Guid projectId,
        string parentNodeKey,
        ProjectObjectCreateRequest request,
        CancellationToken cancellationToken)
    {
        var hasCallerControlledPosition =
            request.PlacementIntent == ProjectObjectPlacementIntent.CallerControlled &&
            request.X.HasValue &&
            request.Y.HasValue;
        if (!hasCallerControlledPosition)
        {
            return (await projectStructureAssemblyService.LoadAsync(dbContext, projectId, cancellationToken)).Nodes;
        }

        if (string.Equals(
                parentNodeKey,
                ProjectWorkbenchGraphConventions.BuildProjectRootNodeKey(projectId),
                StringComparison.Ordinal))
        {
            return [];
        }

        if (!ProjectWorkbenchGraphConventions.IsCustomNodeKey(parentNodeKey))
        {
            return (await projectStructureAssemblyService.LoadAsync(dbContext, projectId, cancellationToken)).Nodes;
        }

        var canonicalParent = await dbContext.Set<ProjectObjectRecord>()
            .FirstOrDefaultAsync(
                node =>
                    node.ProjectId == projectId &&
                    node.NodeKey == parentNodeKey &&
                    !node.IsSystemManaged,
                cancellationToken);
        return canonicalParent is null
            ? []
            : [canonicalParent];
    }

    private static void EnsureCanonicalTaskResourceChildAllowed(
        string parentNodeKey,
        ProjectObjectType objectType,
        IReadOnlyCollection<ProjectObjectRecord> existingNodes,
        bool allowCanonicalTaskResourceChild)
    {
        if (!ProjectStructureTaskResourceGraphPolicy.IsResourceChildType(objectType))
        {
            return;
        }

        var parent = existingNodes.FirstOrDefault(node =>
            string.Equals(node.NodeKey, parentNodeKey, StringComparison.Ordinal));
        if (allowCanonicalTaskResourceChild)
        {
            if (parent is null ||
                !ProjectStructureCanonicalTaskMutationPolicy.IsTask(
                    parent.ObjectType,
                    parent.ObjectSubtype))
            {
                throw new ProjectStructureAgentException(
                    400,
                    "CanonicalTaskRequired",
                    $"Parent node '{parentNodeKey}' is not a canonical WorkItem/task node.");
            }

            return;
        }

        if (parent is not null)
        {
            ProjectStructureCanonicalTaskMutationPolicy
                .EnsureGenericResourceAttachmentAllowed(
                    parent.ObjectType,
                    parent.ObjectSubtype);
        }
    }

    public Task SeedProjectObjectsAsync(Guid projectId, IReadOnlyCollection<ProjectObjectSeedRequest> seeds, CancellationToken cancellationToken = default)
        => SeedProjectObjectsCoreAsync(projectId, seeds, null, cancellationToken);

    public Task SeedProjectObjectsAsync(ProjectWriteAdmission project, IReadOnlyCollection<ProjectObjectSeedDraft> seeds,
        CancellationToken cancellationToken = default, Func<CancellationToken, ValueTask>? requireCurrentWrite = null)
        => SeedProjectObjectsCoreAsync(project.ProjectId, seeds.Select(seed => new ProjectObjectSeedRequest(
            seed.ObjectType, seed.Title, seed.Subtitle, seed.Notes, seed.StartUtc, seed.EndUtc, DurationSeconds: seed.DurationSeconds)).ToArray(),
            project, cancellationToken, requireCurrentWrite);

    private async Task SeedProjectObjectsCoreAsync(Guid projectId, IReadOnlyCollection<ProjectObjectSeedRequest> seeds,
        ProjectWriteAdmission? admission, CancellationToken cancellationToken, Func<CancellationToken, ValueTask>? requireCurrentWrite = null) {
        if (seeds.Count == 0)
        {
            return;
        }

        if (requireCurrentWrite is not null) {
            await requireCurrentWrite(cancellationToken);
        }
        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        await ProjectWorkbenchSchemaInitializer.EnsureAsync(dbContext, cancellationToken);
        await using var mutationScope =
            await mutationScopes.BeginBindingWriteAsync(
                dbContext,
                ProjectStructureSerializableMutationScope.ForProject(projectId),
                cancellationToken,
                expectedAdmissions: admission is null ? null : [admission]);
        var existingCount = await dbContext.Set<ProjectObjectRecord>().CountAsync(item => item.ProjectId == projectId && !item.IsSystemManaged, cancellationToken);
        var index = 0;
        var projectRootNodeKey = ProjectWorkbenchGraphConventions.BuildProjectRootNodeKey(projectId);

        foreach (var seed in seeds.Where(seed => !string.IsNullOrWhiteSpace(seed.Title)))
        {
            index++;
            var nodeKey = $"custom:{Guid.NewGuid():N}";
            var normalizedObjectSubtype = ProjectObjectSubtypePolicy.Normalize(seed.ObjectType, seed.ObjectSubtype);
            var position = ProjectWorkbenchGraphConventions.GetDefaultPosition(seed.ObjectType, existingCount + index);
            var resolvedEndUtc = ProjectWorkbenchObjectModeling.ResolveEndUtc(seed.StartUtc, seed.EndUtc, seed.DurationSeconds);
            var normalizedDurationSeconds = ProjectWorkbenchObjectModeling.NormalizeDurationSeconds(seed.DurationSeconds, seed.StartUtc, resolvedEndUtc);
            var runtimeMetadataJson = runtimeMetadataBoundary.ValidateAndCanonicalize(
                seed.ObjectType,
                normalizedObjectSubtype,
                seed.Notes,
                seed.MetadataJson);
            var metadataJson = ProjectWorkbenchObjectModeling.ResolveMetadataJson(
                seed.ObjectType,
                normalizedObjectSubtype,
                runtimeMetadataJson,
                null,
                seed.Notes,
                null);
            metadataJson = ProjectStructureCanonicalTaskCreationPolicy.NormalizeMetadataJson(
                seed.ObjectType,
                normalizedObjectSubtype,
                metadataJson,
                ProjectObjectTaskPricingInitialization.ClearAuthoritativePricing);
            var record = new ProjectObjectRecord
            {
                ProjectId = projectId,
                NodeKey = nodeKey,
                ObjectType = seed.ObjectType,
                Title = seed.Title.Trim(),
                Subtitle = seed.Subtitle?.Trim() ?? string.Empty,
                Status = "Planned",
                Notes = seed.Notes?.Trim() ?? string.Empty,
                ObjectSubtype = normalizedObjectSubtype,
                ProgressMode = "progress",
                ProgressPercent = 0,
                MetadataJson = metadataJson,
                ParentNodeKey = projectRootNodeKey,
                PositionX = position.Item1,
                PositionY = position.Item2,
                StartUtc = seed.StartUtc,
                EndUtc = resolvedEndUtc,
                DurationSeconds = normalizedDurationSeconds,
                CreatedAtUtc = clock.GetUtcNow(),
                UpdatedAtUtc = clock.GetUtcNow(),
                Binding = new ProjectNodeBindingState(
                    $"/projects/{projectId}/structure",
                    seed.ObjectType.ToString(),
                    null,
                    string.Empty,
                    string.Empty,
                    string.Empty,
                    string.Empty),
                MarkersJson = "[]"
            };
            await dbContext.Set<ProjectObjectRecord>().AddAsync(record, cancellationToken);
            await ProjectNodeBindingStorage.PersistAsync(dbContext, record, cancellationToken);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        if (requireCurrentWrite is not null) {
            await requireCurrentWrite(cancellationToken);
        }
        await mutationScope.CommitAsync(cancellationToken);
    }

    async Task IProjectWorkbenchSeedService.SeedProjectObjectsAsync(Guid projectId, IReadOnlyCollection<ProjectObjectSeedDraft> seeds, CancellationToken cancellationToken)
        => await SeedProjectObjectsAsync(
            projectId,
            seeds.Select(seed => new ProjectObjectSeedRequest(seed.ObjectType, seed.Title, seed.Subtitle, seed.Notes, seed.StartUtc, seed.EndUtc, null, null, seed.DurationSeconds)).ToList(),
            cancellationToken);

    public Task<ProjectStructureLink> LinkObjectsAsync(Guid projectId, string sourceNodeKey, string targetNodeKey, ProjectObjectLinkKind linkKind, CancellationToken cancellationToken = default,
        ProjectWriteAdmission? expectedProjectAdmission = null,
        ProjectProcessMutationAdmission? processMutationAdmission = null,
        ProjectAgentMutationAdmission? agentMutationAdmission = null,
        Func<CancellationToken, ValueTask>? authorizeCommit = null)
        => relationService.LinkObjectsAsync(projectId, sourceNodeKey, targetNodeKey, linkKind, cancellationToken, expectedProjectAdmission, processMutationAdmission, agentMutationAdmission, authorizeCommit);

    public Task<ProjectStructureLink> LinkObjectsDetailedAsync(ProjectWriteAdmission admission, string sourceNodeKey, string targetNodeKey,
        ProjectObjectLinkKind linkKind, IReadOnlyCollection<ProjectStructureNode> expectedNodes, CancellationToken cancellationToken = default,
        Func<CancellationToken, ValueTask>? authorizeCommit = null)
        => relationService.LinkObjectsDetailedAsync(admission, sourceNodeKey, targetNodeKey, linkKind, expectedNodes, cancellationToken, authorizeCommit);

    internal Task<ProjectStructureLink> LinkCanonicalTaskResourceAsync(
        Guid projectId,
        string sourceNodeKey,
        string targetNodeKey,
        ProjectObjectLinkKind linkKind,
        CancellationToken cancellationToken = default,
        ProjectWriteAdmission? expectedProjectAdmission = null,
        ProjectProcessMutationAdmission? processMutationAdmission = null,
        ProjectAgentMutationAdmission? agentMutationAdmission = null,
        Func<CancellationToken, ValueTask>? authorizeCommit = null)
        => relationService.LinkCanonicalTaskResourceAsync(
            projectId,
            sourceNodeKey,
            targetNodeKey,
            linkKind,
            cancellationToken, expectedProjectAdmission, processMutationAdmission, agentMutationAdmission, authorizeCommit);

    public async Task<bool> UnlinkObjectsAsync(
        Guid projectId,
        string sourceNodeKey,
        string targetNodeKey,
        ProjectObjectLinkKind linkKind,
        CancellationToken cancellationToken = default,
        ProjectStructureAgentContext? mutationOwner = null,
        ProjectStructureLink? expectedLink = null,
        Func<CancellationToken, ValueTask>? authorizeCommit = null) {
        return await relationService.UnlinkObjectsAsync(projectId, sourceNodeKey, targetNodeKey, linkKind, cancellationToken, mutationOwner, expectedLink, authorizeCommit);
    }

    internal Task<bool> UnlinkCanonicalTaskResourceAsync(
        Guid projectId,
        string sourceNodeKey,
        string targetNodeKey,
        ProjectObjectLinkKind linkKind,
        CancellationToken cancellationToken = default,
        ProjectStructureAgentContext? mutationOwner = null)
        => relationService.UnlinkCanonicalTaskResourceAsync(
            projectId,
            sourceNodeKey,
            targetNodeKey,
            linkKind,
            cancellationToken, mutationOwner);

    public async Task<ProjectStructureNode?> ReparentObjectAsync(
        Guid projectId,
        string nodeKey,
        string? parentNodeKey,
        CancellationToken cancellationToken = default,
        ProjectStructureAgentContext? mutationOwner = null,
        IReadOnlyCollection<ProjectStructureNode>? expectedNodes = null,
        Func<CancellationToken, ValueTask>? authorizeCommit = null) {
        return await relationService.ReparentObjectAsync(projectId, nodeKey, parentNodeKey, cancellationToken, mutationOwner, expectedNodes, authorizeCommit);
    }

    public async Task<IReadOnlyList<ProjectStructureNode>> ReparentSubtreesAsync(
        Guid projectId,
        IReadOnlyCollection<string> sourceRootNodeKeys,
        string targetParentNodeKey,
        CancellationToken cancellationToken = default,
        ProjectStructureAgentContext? mutationOwner = null,
        IReadOnlyCollection<ProjectStructureNode>? expectedNodes = null,
        Func<CancellationToken, ValueTask>? authorizeCommit = null) {
        return await relationService.ReparentSubtreesAsync(
            projectId,
            sourceRootNodeKeys,
            targetParentNodeKey,
            cancellationToken, mutationOwner, expectedNodes, authorizeCommit);
    }

    public async Task<int> DeleteObjectAsync(Guid projectId, string nodeKey, CancellationToken cancellationToken = default,
        ProjectStructureAgentContext? mutationOwner = null)
    {
        return (await DeleteObjectDetailedAsync(projectId, nodeKey, cancellationToken, mutationOwner))
            .DeletedNodeCount;
    }

    public Task<ProjectStructureDeletionResult> DeleteObjectDetailedAsync(
        Guid projectId,
        string nodeKey,
        CancellationToken cancellationToken = default,
        ProjectStructureAgentContext? mutationOwner = null,
        Func<CancellationToken, ValueTask>? authorizeCommit = null)
        => DeleteObjectDetailedAsync(
            projectId,
            nodeKey,
            ProjectStructureManagedStorageDisposition.DeleteOwnedManagedFiles,
            cancellationToken, mutationOwner, authorizeCommit);

    public async Task<ProjectStructureDeletionResult> DeleteObjectDetailedAsync(
        Guid projectId,
        string nodeKey,
        ProjectStructureManagedStorageDisposition managedStorageDisposition,
        CancellationToken cancellationToken = default,
        ProjectStructureAgentContext? mutationOwner = null,
        Func<CancellationToken, ValueTask>? authorizeCommit = null)
    {
        var result = await crossModuleMutationService.DeleteObjectDetailedAsync(
            projectId,
            nodeKey,
            managedStorageDisposition,
            cancellationToken, mutationOwner, authorizeCommit);
        if (result.DeletedNodeCount > 0 ||
            !await relationService.DetachProjectedNodeAsync(
                projectId,
                nodeKey,
                cancellationToken, mutationOwner, authorizeCommit))
        {
            return result;
        }

        return result with { DeletedNodeCount = 1 };
    }

    public async Task<int> RetryDeletionCleanupAsync(
        Guid projectId,
        string rootNodeKey,
        Guid durableMutationId,
        CancellationToken cancellationToken = default)
    {
        var replay = await crossModuleMutationService.ReplayDeletionAsync(
            projectId,
            rootNodeKey,
            durableMutationId,
            cancellationToken);
        return replay?.DeletedNodeKeys.Count ?? 0;
    }

    public async Task<ProjectStructureDeletionResult> RetryDeletionCleanupDetailedAsync(
        Guid projectId,
        string rootNodeKey,
        Guid durableMutationId,
        CancellationToken cancellationToken = default,
        Func<CancellationToken, ValueTask>? authorizeCommit = null)
    {
        var replay = await crossModuleMutationService.ReplayDeletionAsync(
            projectId,
            rootNodeKey,
            durableMutationId,
            cancellationToken, authorizeCommit);
        return replay is null
            ? new ProjectStructureDeletionResult(0, [])
            : new ProjectStructureDeletionResult(
                replay.DeletedNodeKeys.Count,
                replay.Warnings);
    }

    public async Task<ProjectStructureDeletionResult> RetryDeletionCleanupDetailedAsync(
        Guid projectId,
        string rootNodeKey,
        Guid durableMutationId,
        ProjectStructureManagedStorageDisposition expectedDisposition,
        CancellationToken cancellationToken = default,
        Func<CancellationToken, ValueTask>? authorizeCommit = null)
    {
        var replay = await crossModuleMutationService.ReplayDeletionAsync(
            projectId,
            rootNodeKey,
            durableMutationId,
            expectedDisposition,
            cancellationToken, authorizeCommit);
        return replay is null
            ? new ProjectStructureDeletionResult(0, [])
            : new ProjectStructureDeletionResult(
                replay.DeletedNodeKeys.Count,
                replay.Warnings);
    }

    internal Task<ProjectStructureDeletionReplayResult?> ReplayDeletionAsync(
        Guid projectId,
        string rootNodeKey,
        CancellationToken cancellationToken = default)
        => crossModuleMutationService.ReplayDeletionAsync(
            projectId,
            rootNodeKey,
            durableMutationId: null,
            cancellationToken: cancellationToken);

    internal Task<ProjectStructureDeletionReplayResult?> ReplayDeletionAsync(
        Guid projectId,
        string rootNodeKey,
        ProjectStructureManagedStorageDisposition expectedDisposition,
        CancellationToken cancellationToken = default,
        Func<CancellationToken, ValueTask>? authorizeCommit = null)
        => crossModuleMutationService.ReplayDeletionAsync(
            projectId,
            rootNodeKey,
            expectedDisposition,
            cancellationToken, authorizeCommit);

    public Task<IReadOnlyList<ProjectStructureDeletionRecovery>> ListPendingDeletionRecoveriesAsync(
        Guid projectId,
        CancellationToken cancellationToken = default)
        => crossModuleMutationService.ListPendingDeletionRecoveriesAsync(
            projectId,
            cancellationToken);

    public Task<IReadOnlyList<ProjectStructureDeletionCompletionNotice>> ListDeletionCompletionNoticesAsync(
        Guid projectId,
        CancellationToken cancellationToken = default)
        => crossModuleMutationService.ListDeletionCompletionNoticesAsync(
            projectId,
            cancellationToken);

    internal Task<int> DeleteCanonicalTaskResourceObjectAsync(
        Guid projectId,
        string nodeKey,
        CancellationToken cancellationToken = default,
        ProjectStructureAgentContext? mutationOwner = null)
        => crossModuleMutationService.DeleteCanonicalTaskResourceAsync(
            projectId,
            nodeKey,
            cancellationToken, mutationOwner);

    public async Task MoveObjectAsync(Guid projectId, string nodeKey, double x, double y, CancellationToken cancellationToken = default,
        ProjectStructureAgentContext? mutationOwner = null)
    {
        await relationService.MoveObjectAsync(projectId, nodeKey, x, y, cancellationToken, mutationOwner);
    }

    public async Task<IReadOnlyList<string>> MoveObjectsAsync(
        Guid projectId,
        IReadOnlyCollection<ProjectNodeMoveRequest> positions,
        CancellationToken cancellationToken = default,
        ProjectWriteAdmission? expectedProjectAdmission = null,
        ProjectProcessMutationAdmission? processMutationAdmission = null,
        ProjectAgentMutationAdmission? agentMutationAdmission = null,
        IReadOnlyCollection<ProjectStructureNode>? expectedNodes = null,
        Func<CancellationToken, ValueTask>? authorizeCommit = null)
    {
        return await relationService.MoveObjectsAsync(projectId, positions, cancellationToken, expectedProjectAdmission, processMutationAdmission, agentMutationAdmission, expectedNodes, authorizeCommit: authorizeCommit);
    }

    public async Task<ProjectStructureSubtreeRecompositionResult?> RecomposeSubtreeAsync(
        Guid projectId,
        string rootNodeKey,
        CancellationToken cancellationToken = default,
        ProjectStructureAgentContext? mutationOwner = null,
        IReadOnlyCollection<ProjectStructureNode>? expectedNodes = null,
        Func<CancellationToken, ValueTask>? authorizeCommit = null) {
        return await relationService.RecomposeSubtreeAsync(projectId, rootNodeKey, cancellationToken, mutationOwner, expectedNodes, authorizeCommit);
    }

    public Task<ProjectStructureNode?> UpdateObjectAsync(
        Guid projectId,
        string nodeKey,
        ProjectObjectEditRequest request,
        CancellationToken cancellationToken = default,
        Func<CancellationToken, ValueTask>? authorizeCommit = null)
        => UpdateObjectCoreAsync(
            projectId,
            nodeKey,
            request,
            currentMetadataValidation: null,
            cancellationToken, authorizeCommit);

    public Task<ProjectStructureNode?> UpdateObjectIfMetadataAsync(
        Guid projectId,
        string nodeKey,
        ProjectObjectEditRequest request,
        Action<ProjectObjectMetadataEnvelope> currentMetadataValidation,
        CancellationToken cancellationToken = default,
        Func<CancellationToken, ValueTask>? authorizeCommit = null)
    {
        ArgumentNullException.ThrowIfNull(currentMetadataValidation);
        return UpdateObjectCoreAsync(
            projectId,
            nodeKey,
            request,
            currentMetadataValidation,
            cancellationToken, authorizeCommit);
    }

    private async Task<ProjectStructureNode?> UpdateObjectCoreAsync(
        Guid projectId,
        string nodeKey,
        ProjectObjectEditRequest request,
        Action<ProjectObjectMetadataEnvelope>? currentMetadataValidation,
        CancellationToken cancellationToken, Func<CancellationToken, ValueTask>? authorizeCommit)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.ExpectedState is { } originalState) {
            request = request with { ExpectedProjectAdmission = ProjectStructureNodeStateGuard.RequireProject(
                originalState, projectId, nodeKey, request.ExpectedProjectAdmission) };
        }
        if (request.ExpectedProjectAdmission is null || (request.ExpectedNode is null && request.ExpectedState is null)) {
            throw new ProjectStructureEditConflictException();
        }

        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        await ProjectWorkbenchSchemaInitializer.EnsureAsync(dbContext, cancellationToken);
        await using var mutationScope =
            await mutationScopes.BeginBindingWriteAsync(
                dbContext,
                ProjectStructureSerializableMutationScope.ForProject(projectId),
            cancellationToken, request.ExpectedProjectAdmission is { } expected ? [expected] : null, request.ProcessMutationAdmission, request.AgentMutationAdmission);
        var node = await dbContext.Set<ProjectObjectRecord>()
            .FirstOrDefaultAsync(item => item.ProjectId == projectId && item.NodeKey == nodeKey && !item.IsSystemManaged, cancellationToken);
        if (node is null)
        {
            throw new ProjectStructureEditConflictException();
        }
        var resourceParentNodeKey =
            ProjectStructureTaskResourceGraphPolicy.IsResourceChildType(
                node.ObjectType)
                ? node.ParentNodeKey
                : null;
        await ProjectNodeBindingStorage.LoadAsync(dbContext, [node], cancellationToken);
        ProjectStructureNodeStateGuard.EnsureCurrent(request.ExpectedState, node);
        if (request.ExpectedNode is { } expectedNode &&
            !ProjectStructureNodeStateGuard.HasSameEditableContent(expectedNode, ProjectWorkbenchNodeMapper.MapStructureNode(node))) {
            throw new ProjectStructureEditConflictException();
        }
        if (currentMetadataValidation is not null)
        {
            currentMetadataValidation(ProjectObjectMetadataSerializer.Parse(node.MetadataJson));
        }

        node.Title = string.IsNullOrWhiteSpace(request.Title) ? node.Title : request.Title.Trim();
        node.Subtitle = request.Subtitle?.Trim() ?? string.Empty;
        node.Notes = request.Notes?.Trim() ?? string.Empty;
        if (request.ExpectedNode is not { SourceFingerprint: not null, ObjectType: ProjectObjectType.File }) {
            node.StartUtc = request.StartUtc;
            node.EndUtc = ProjectWorkbenchObjectModeling.ResolveEndUtc(request.StartUtc, request.EndUtc, request.DurationSeconds);
            node.DurationSeconds = ProjectWorkbenchObjectModeling.NormalizeDurationSeconds(request.DurationSeconds, node.StartUtc, node.EndUtc);
            var runtimeMetadataInput = ProjectWorkbenchObjectModeling.HasMeaningfulMetadata(request.MetadataJson)
                ? request.MetadataJson
                : node.MetadataJson;
            var runtimeMetadataJson = runtimeMetadataBoundary.ValidateAndCanonicalize(
                node.ObjectType, node.ObjectSubtype, node.Notes, runtimeMetadataInput);
            node.MetadataJson = ProjectWorkbenchObjectModeling.ResolveMetadataJson(
                node.ObjectType, node.ObjectSubtype, runtimeMetadataJson, null, node.Notes, null);
            node.NodeReferences = request.NodeReferences ?? node.NodeReferences;
        }
        node.UpdatedAtUtc = clock.GetUtcNow();
        var bindingPlan = await ProjectNodeBindingStorage.PersistAsync(dbContext, node, cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
        await ProjectStructureTaskResourceGraphPolicy
            .ReconcileAfterStructureMutationAsync(
                dbContext,
                projectId,
                string.IsNullOrWhiteSpace(resourceParentNodeKey)
                    ? []
                    : [resourceParentNodeKey],
                clock.GetUtcNow(),
                cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
        await mutationScope.CommitAsync(cancellationToken, authorizeCommit);

        ProjectNodeBindingStorage.Apply(node, bindingPlan);
        return ProjectWorkbenchNodeMapper.MapStructureNode(node);
    }

    public async Task<ProjectStructureNode?> ReclassifyObjectAsync(
        Guid projectId,
        string nodeKey,
        ProjectObjectReclassificationRequest request,
        CancellationToken cancellationToken = default,
        Func<CancellationToken, ValueTask>? authorizeCommit = null) {
        return await lifecycleService.ReclassifyObjectAsync(projectId, nodeKey, request, cancellationToken, authorizeCommit);
    }

    public async Task<ProjectStructureSubprojectTransferResult?> MoveDescendantsToProjectAsync(
        Guid sourceProjectId,
        string sourceNodeKey,
        Guid targetProjectId,
        CancellationToken cancellationToken = default,
        ProjectStructureAgentContext? mutationOwner = null,
        Func<CancellationToken, ValueTask>? authorizeCommit = null) {
        return await crossModuleMutationService.MoveDescendantsToProjectAsync(
            sourceProjectId,
            sourceNodeKey,
            targetProjectId,
            cancellationToken, mutationOwner, authorizeCommit);
    }

    public async Task<ProjectStructureSubprojectTransferResult?> MoveNodesToProjectAsync(
        Guid sourceProjectId,
        IReadOnlyCollection<string> sourceNodeKeys,
        Guid targetProjectId,
        bool includeDescendants = true,
        CancellationToken cancellationToken = default,
        ProjectStructureAgentContext? mutationOwner = null,
        Func<CancellationToken, ValueTask>? authorizeCommit = null) {
        return await crossModuleMutationService.MoveNodesToProjectAsync(
            sourceProjectId,
            sourceNodeKeys,
            targetProjectId,
            includeDescendants,
            cancellationToken, mutationOwner, authorizeCommit);
    }

    public Task<ProjectStructureNode?> UpdateObjectMetadataAsync(
        Guid projectId,
        string nodeKey,
        string metadataJson,
        string? notes = null,
        string? status = null,
        ProjectNodeReferenceCollection? nodeReferences = null,
        CancellationToken cancellationToken = default,
        ProjectWriteAdmission? expectedProjectAdmission = null,
        ProjectProcessMutationAdmission? processMutationAdmission = null,
        ProjectAgentMutationAdmission? agentMutationAdmission = null,
        ProjectStructureNodeState? expectedState = null)
    {
        ProjectStructureNodeStateGuard.RequireProject(expectedState, projectId, nodeKey, expectedProjectAdmission);
        return UpdateObjectMetadataCoreAsync(
            projectId,
            nodeKey,
            metadataJson: metadataJson,
            metadataMutation: null,
            notes: notes,
            status: status,
            nodeReferences: nodeReferences,
            cancellationToken: cancellationToken,
            expectedProjectAdmission: expectedProjectAdmission, processMutationAdmission: processMutationAdmission, agentMutationAdmission: agentMutationAdmission, expectedState: expectedState);
    }

    internal Task<ProjectStructureNode?> MutateObjectMetadataSerializableAsync(
        Guid projectId,
        string nodeKey,
        Action<ProjectObjectMetadataEnvelope> metadataMutation,
        CancellationToken cancellationToken = default,
        ProjectWriteAdmission? expectedProjectAdmission = null,
        ProjectProcessMutationAdmission? processMutationAdmission = null,
        ProjectAgentMutationAdmission? agentMutationAdmission = null)
    {
        ArgumentNullException.ThrowIfNull(metadataMutation);
        return UpdateObjectMetadataCoreAsync(
            projectId,
            nodeKey,
            metadataJson: null,
            metadataMutation: metadataMutation,
            notes: null,
            status: null,
            nodeReferences: null,
            cancellationToken: cancellationToken,
            expectedProjectAdmission: expectedProjectAdmission, processMutationAdmission: processMutationAdmission, agentMutationAdmission: agentMutationAdmission);
    }

    private async Task<ProjectStructureNode?> UpdateObjectMetadataCoreAsync(
        Guid projectId,
        string nodeKey,
        string? metadataJson,
        Action<ProjectObjectMetadataEnvelope>? metadataMutation,
        string? notes,
        string? status,
        ProjectNodeReferenceCollection? nodeReferences,
        CancellationToken cancellationToken,
        ProjectWriteAdmission? expectedProjectAdmission = null,
        ProjectProcessMutationAdmission? processMutationAdmission = null,
        ProjectAgentMutationAdmission? agentMutationAdmission = null,
        ProjectStructureNode? expectedContent = null,
        ProjectStructureNodeState? expectedState = null,
        Func<CancellationToken, ValueTask>? authorizeCommit = null,
        bool updateProgressFromStatus = true) {
        if (expectedState is not null) {
            expectedProjectAdmission = ProjectStructureNodeStateGuard.RequireProject(expectedState, projectId, nodeKey, expectedProjectAdmission);
        }
        if (authorizeCommit is not null) {
            await authorizeCommit(cancellationToken);
        }
        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        await ProjectWorkbenchSchemaInitializer.EnsureAsync(dbContext, cancellationToken);
        await using var mutationScope =
            await mutationScopes.BeginBindingWriteAsync(
                dbContext,
                ProjectStructureSerializableMutationScope.ForProject(projectId),
            cancellationToken, expectedProjectAdmission is { } expected ? [expected] : null, processMutationAdmission, agentMutationAdmission);
        var node = await dbContext.Set<ProjectObjectRecord>()
            .FirstOrDefaultAsync(item => item.ProjectId == projectId && item.NodeKey == nodeKey && !item.IsSystemManaged, cancellationToken);
        if (node is null) {
            if (expectedContent is not null || expectedState is not null) {
                throw new ProjectStructureEditConflictException();
            }
            return null;
        }
        var resourceParentNodeKey =
            ProjectStructureTaskResourceGraphPolicy.IsResourceChildType(
                node.ObjectType)
                ? node.ParentNodeKey
                : null;
        await ProjectNodeBindingStorage.LoadAsync(dbContext, [node], cancellationToken);
        ProjectStructureNodeStateGuard.EnsureCurrent(expectedState, node);
        ProjectStructureNodeExpectations.EnsureContentCurrent(expectedContent, node, replaceStatus: !string.IsNullOrWhiteSpace(status), replaceProgress: updateProgressFromStatus);

        if (notes is not null)
        {
            node.Notes = notes.Trim();
        }

        if (metadataMutation is not null)
        {
            var metadata = ProjectObjectMetadataSerializer.Parse(node.MetadataJson);
            metadataMutation(metadata);
            metadataJson = ProjectObjectMetadataSerializer.Serialize(metadata);
        }

        var runtimeMetadataInput = ProjectWorkbenchObjectModeling.HasMeaningfulMetadata(metadataJson)
            ? metadataJson
            : node.MetadataJson;
        var runtimeMetadataJson = runtimeMetadataBoundary.ValidateAndCanonicalize(
            node.ObjectType,
            node.ObjectSubtype,
            node.Notes,
            runtimeMetadataInput);
        node.MetadataJson = ProjectWorkbenchObjectModeling.ResolveMetadataJson(
            node.ObjectType,
            node.ObjectSubtype,
            runtimeMetadataJson,
            null,
            node.Notes,
            null);
        node.NodeReferences = nodeReferences ?? node.NodeReferences;

        ApplyContentStatus(node, status, updateProgressFromStatus);

        node.UpdatedAtUtc = clock.GetUtcNow();
        var bindingPlan = await ProjectNodeBindingStorage.PersistAsync(dbContext, node, cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
        await ProjectStructureTaskResourceGraphPolicy
            .ReconcileAfterStructureMutationAsync(
                dbContext,
                projectId,
                string.IsNullOrWhiteSpace(resourceParentNodeKey)
                    ? []
                    : [resourceParentNodeKey],
                clock.GetUtcNow(),
                cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
        await mutationScope.CommitAsync(cancellationToken, authorizeCommit);

        ProjectNodeBindingStorage.Apply(node, bindingPlan);
        return ProjectWorkbenchNodeMapper.MapStructureNode(node);
    }

    public Task<ProjectStructureNode?> ReplaceObjectMediaAsync(
        Guid projectId,
        string nodeKey,
        ProjectObjectMediaPayload media,
        string? metadataJson = null,
        string? notes = null,
        string? status = null,
        CancellationToken cancellationToken = default,
        ProjectWriteAdmission? expectedProjectAdmission = null,
        ProjectStructureNode? expectedNode = null) {
        if (expectedProjectAdmission is null || expectedNode is null || expectedNode.Id != nodeKey) {
            throw new ProjectStructureEditConflictException();
        }
        return ReplaceObjectMediaCoreAsync(projectId, nodeKey, media, metadataJson, notes, status, cancellationToken,
            expectedProjectAdmission, expectedNode);
    }

    private async Task<ProjectStructureNode?> ReplaceObjectMediaCoreAsync(
        Guid projectId,
        string nodeKey,
        ProjectObjectMediaPayload media,
        string? metadataJson = null,
        string? notes = null,
        string? status = null,
        CancellationToken cancellationToken = default,
        ProjectWriteAdmission? expectedProjectAdmission = null, ProjectStructureNode? expectedContent = null,
        Func<CancellationToken, ValueTask>? authorizeCommit = null,
        bool updateProgressFromStatus = true) {
        ArgumentNullException.ThrowIfNull(media);
        if (authorizeCommit is not null) {
            await authorizeCommit(cancellationToken);
        }

        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        await ProjectWorkbenchSchemaInitializer.EnsureAsync(dbContext, cancellationToken);
        await using var mutationScope =
            await mutationScopes.BeginBindingWriteAsync(
                dbContext,
                ProjectStructureSerializableMutationScope.ForProject(projectId),
                cancellationToken, expectedProjectAdmission is { } expected ? [expected] : null);
        var node = await dbContext.Set<ProjectObjectRecord>()
            .FirstOrDefaultAsync(item => item.ProjectId == projectId && item.NodeKey == nodeKey && !item.IsSystemManaged, cancellationToken);
        if (node is null) {
            if (expectedContent is not null) {
                throw new ProjectStructureEditConflictException();
            }
            return null;
        }

        if (node.ObjectType is not (ProjectObjectType.File or ProjectObjectType.ImageAsset or ProjectObjectType.VideoAsset))
        {
            throw new InvalidOperationException($"Project object '{nodeKey}' does not support media replacement.");
        }

        await ProjectNodeBindingStorage.LoadAsync(dbContext, [node], cancellationToken);
        ProjectStructureNodeExpectations.EnsureContentCurrent(expectedContent, node, replaceStatus: !string.IsNullOrWhiteSpace(status), replaceProgress: updateProgressFromStatus);
        if (authorizeCommit is not null) {
            await authorizeCommit(cancellationToken);
        }
        var savedMedia = await assetStorageService.SaveAsync(
                projectId,
                node.ObjectType,
                node.ObjectSubtype,
                media,
                cancellationToken)
            ?? throw new InvalidOperationException($"Replacement media for project object '{nodeKey}' could not be saved.");
        try {
            node.Binding = ResolveCreateBinding(projectId, node.ObjectType, savedMedia, null);

            if (notes is not null)
            {
                node.Notes = notes.Trim();
            }

            node.MetadataJson = ProjectWorkbenchObjectModeling.ResolveMetadataJson(
                node.ObjectType,
                node.ObjectSubtype,
                metadataJson,
                node.MetadataJson,
                node.Notes,
                savedMedia);

            ApplyContentStatus(node, status, updateProgressFromStatus);

            node.UpdatedAtUtc = clock.GetUtcNow();
            var bindingPlan = await ProjectNodeBindingStorage.PersistAsync(dbContext, node, cancellationToken);
            await dbContext.SaveChangesAsync(cancellationToken);
            await mutationScope.CommitAsync(cancellationToken, authorizeCommit);
            ProjectNodeBindingStorage.Apply(node, bindingPlan);
            return ProjectWorkbenchNodeMapper.MapStructureNode(node);
        } catch (Exception failure) when (expectedContent is not null && expectedProjectAdmission is not null) {
            throw new ProjectStructureContentMediaWriteException(new(expectedProjectAdmission, node.NodeKey, node.Id,
                savedMedia.StorageObjectReferenceJson, savedMedia.OriginalFileName, savedMedia.ContentType), failure);
        }
    }

    public Task<IReadOnlyList<ProjectStructureNode>> UpdateObjectStatusesDetailedAsync(
        Guid projectId,
        IReadOnlyCollection<string> nodeKeys,
        string status,
        CancellationToken cancellationToken = default,
        ProjectWriteAdmission? expectedProjectAdmission = null,
        ProjectProcessMutationAdmission? processMutationAdmission = null,
        ProjectAgentMutationAdmission? agentMutationAdmission = null,
        IReadOnlyCollection<ProjectStructureNodeState>? expectedStates = null,
        Func<CancellationToken, ValueTask>? authorizeCommit = null)
        => UpdateObjectStatusesCoreAsync(projectId, nodeKeys, status, cancellationToken, expectedProjectAdmission, processMutationAdmission, agentMutationAdmission, expectedStates: expectedStates, authorizeCommit: authorizeCommit);

    private async Task<IReadOnlyList<ProjectStructureNode>> UpdateObjectStatusesCoreAsync(
        Guid projectId,
        IReadOnlyCollection<string> nodeKeys,
        string status,
        CancellationToken cancellationToken = default,
        ProjectWriteAdmission? expectedProjectAdmission = null,
        ProjectProcessMutationAdmission? processMutationAdmission = null,
        ProjectAgentMutationAdmission? agentMutationAdmission = null,
        IReadOnlyCollection<ProjectStructureNode>? expectedNodes = null,
        IReadOnlyCollection<ProjectStructureNodeState>? expectedStates = null,
        Func<CancellationToken, ValueTask>? authorizeCommit = null)
    {
        if (nodeKeys.Count == 0 || string.IsNullOrWhiteSpace(status))
        {
            return [];
        }

        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        await ProjectWorkbenchSchemaInitializer.EnsureAsync(dbContext, cancellationToken);
        var normalizedKeys = nodeKeys.Where(key => !string.IsNullOrWhiteSpace(key)).Distinct(StringComparer.Ordinal).ToList();
        if (normalizedKeys.Count == 0)
        {
            return [];
        }

        if (expectedStates is null && expectedNodes is not null && expectedProjectAdmission is not null) {
            expectedStates = ProjectStructureNodeStateGuard.CaptureMany(expectedNodes, expectedProjectAdmission);
        }
        expectedProjectAdmission = ProjectStructureNodeStateGuard.RequireProject(expectedStates, projectId, normalizedKeys, expectedProjectAdmission);
        await using var mutationScope = await mutationScopes.BeginAsync(dbContext,
            ProjectStructureSerializableMutationScope.ForProject(projectId), cancellationToken,
            expectedProjectAdmission is { } expected ? [expected] : null, processMutationAdmission, agentMutationAdmission);
        if (authorizeCommit is not null) {
            await authorizeCommit(cancellationToken);
        }
        var nodes = await dbContext.Set<ProjectObjectRecord>()
            .Where(item => item.ProjectId == projectId &&
                !item.IsSystemManaged &&
                normalizedKeys.Contains(item.NodeKey))
            .ToListAsync(cancellationToken);
        await ProjectStructureNodeStateGuard.EnsureCurrentAsync(dbContext, expectedStates, projectId, normalizedKeys, nodes, cancellationToken);
        ProjectStructureNodeExpectations.EnsureCurrent(expectedNodes, nodes);
        var normalizedStatus = status.Trim();
        var updatedAtUtc = clock.GetUtcNow();

        foreach (var node in nodes)
        {
            node.Status = normalizedStatus;
            var progress = ProjectWorkbenchObjectModeling.ResolveStatusBackedProgress(normalizedStatus);
            node.ProgressMode = progress.Mode;
            node.ProgressPercent = progress.Percent;
            node.UpdatedAtUtc = updatedAtUtc;
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        await ProjectNodeBindingStorage.LoadAsync(dbContext, nodes, cancellationToken);
        await mutationScope.CommitAsync(cancellationToken, authorizeCommit);
        return nodes.Select(node => ProjectWorkbenchNodeMapper.MapStructureNode(node)).ToList();
    }

    public async Task<int> UpdateObjectStatusesAsync(
        Guid projectId,
        IReadOnlyCollection<string> nodeKeys,
        string status,
        CancellationToken cancellationToken = default,
        ProjectWriteAdmission? expectedProjectAdmission = null,
        ProjectProcessMutationAdmission? processMutationAdmission = null,
        ProjectAgentMutationAdmission? agentMutationAdmission = null,
        IReadOnlyCollection<ProjectStructureNodeState>? expectedStates = null)
        => (await UpdateObjectStatusesDetailedAsync(projectId, nodeKeys, status, cancellationToken, expectedProjectAdmission, processMutationAdmission, agentMutationAdmission, expectedStates: expectedStates)).Count;

    public async Task<IReadOnlyList<ProjectStructureNode>> UpdateObjectProgressDetailedAsync(
        Guid projectId,
        IReadOnlyCollection<string> nodeKeys,
        string progressMode,
        int progressPercent,
        CancellationToken cancellationToken = default,
        ProjectWriteAdmission? expectedProjectAdmission = null,
        ProjectProcessMutationAdmission? processMutationAdmission = null,
        ProjectAgentMutationAdmission? agentMutationAdmission = null,
        IReadOnlyCollection<ProjectStructureNodeState>? expectedStates = null,
        Func<CancellationToken, ValueTask>? authorizeCommit = null)
    {
        if (nodeKeys.Count == 0)
        {
            return [];
        }

        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        await ProjectWorkbenchSchemaInitializer.EnsureAsync(dbContext, cancellationToken);
        var normalizedKeys = nodeKeys.Where(key => !string.IsNullOrWhiteSpace(key)).Distinct(StringComparer.Ordinal).ToList();
        if (normalizedKeys.Count == 0)
        {
            return [];
        }

        expectedProjectAdmission = ProjectStructureNodeStateGuard.RequireProject(expectedStates, projectId, normalizedKeys, expectedProjectAdmission);
        await using var mutationScope = await mutationScopes.BeginAsync(dbContext,
            ProjectStructureSerializableMutationScope.ForProject(projectId), cancellationToken,
            expectedProjectAdmission is { } expected ? [expected] : null, processMutationAdmission, agentMutationAdmission);
        if (authorizeCommit is not null) {
            await authorizeCommit(cancellationToken);
        }
        var nodes = await dbContext.Set<ProjectObjectRecord>()
            .Where(item => item.ProjectId == projectId && normalizedKeys.Contains(item.NodeKey))
            .ToListAsync(cancellationToken);
        await ProjectStructureNodeStateGuard.EnsureCurrentAsync(dbContext, expectedStates, projectId, normalizedKeys, nodes, cancellationToken);

        var normalizedMode = ProjectWorkbenchObjectModeling.NormalizeProgressMode(progressMode);
        var normalizedPercent = Math.Clamp(progressPercent, 0, 100);
        var updatedAtUtc = clock.GetUtcNow();
        foreach (var node in nodes)
        {
            node.ProgressMode = normalizedMode;
            node.ProgressPercent = normalizedPercent;
            node.UpdatedAtUtc = updatedAtUtc;
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        await ProjectNodeBindingStorage.LoadAsync(dbContext, nodes, cancellationToken);
        await mutationScope.CommitAsync(cancellationToken, authorizeCommit);
        return nodes.Select(node => ProjectWorkbenchNodeMapper.MapStructureNode(node)).ToList();
    }

    public async Task<int> UpdateObjectProgressAsync(
        Guid projectId,
        IReadOnlyCollection<string> nodeKeys,
        string progressMode,
        int progressPercent,
        CancellationToken cancellationToken = default,
        ProjectWriteAdmission? expectedProjectAdmission = null,
        ProjectProcessMutationAdmission? processMutationAdmission = null,
        ProjectAgentMutationAdmission? agentMutationAdmission = null,
        IReadOnlyCollection<ProjectStructureNodeState>? expectedStates = null)
        => (await UpdateObjectProgressDetailedAsync(projectId, nodeKeys, progressMode, progressPercent, cancellationToken, expectedProjectAdmission, processMutationAdmission, agentMutationAdmission, expectedStates: expectedStates)).Count;

    public async Task<IReadOnlyList<ProjectStructureNode>> UpdateObjectMarkerDetailedAsync(
        Guid projectId,
        IReadOnlyCollection<string> nodeKeys,
        string markerIcon,
        string markerTone,
        string markerLabel,
        CancellationToken cancellationToken = default,
        ProjectWriteAdmission? expectedProjectAdmission = null,
        ProjectProcessMutationAdmission? processMutationAdmission = null,
        ProjectAgentMutationAdmission? agentMutationAdmission = null,
        IReadOnlyCollection<ProjectStructureNodeState>? expectedStates = null,
        Func<CancellationToken, ValueTask>? authorizeCommit = null)
        => await UpdateObjectMarkersDetailedAsync(
            projectId,
            nodeKeys,
            markerIcon,
            markerTone,
            markerLabel,
            ProjectMarkerMutationMode.ReplaceAll,
            cancellationToken, expectedProjectAdmission, processMutationAdmission, agentMutationAdmission, expectedStates: expectedStates, authorizeCommit: authorizeCommit);

    public async Task<IReadOnlyList<ProjectStructureNode>> AddObjectMarkerDetailedAsync(
        Guid projectId,
        IReadOnlyCollection<string> nodeKeys,
        string markerIcon,
        string markerTone,
        string markerLabel,
        CancellationToken cancellationToken = default,
        ProjectWriteAdmission? expectedProjectAdmission = null,
        ProjectProcessMutationAdmission? processMutationAdmission = null,
        ProjectAgentMutationAdmission? agentMutationAdmission = null,
        IReadOnlyCollection<ProjectStructureNodeState>? expectedStates = null,
        Func<CancellationToken, ValueTask>? authorizeCommit = null)
        => await UpdateObjectMarkersDetailedAsync(
            projectId,
            nodeKeys,
            markerIcon,
            markerTone,
            markerLabel,
            ProjectMarkerMutationMode.Add,
            cancellationToken, expectedProjectAdmission, processMutationAdmission, agentMutationAdmission, expectedStates: expectedStates, authorizeCommit: authorizeCommit);

    public async Task<IReadOnlyList<ProjectStructureNode>> ToggleObjectMarkerDetailedAsync(
        Guid projectId,
        IReadOnlyCollection<string> nodeKeys,
        string markerIcon,
        string markerTone,
        string markerLabel,
        CancellationToken cancellationToken = default,
        ProjectWriteAdmission? expectedProjectAdmission = null,
        ProjectProcessMutationAdmission? processMutationAdmission = null,
        ProjectAgentMutationAdmission? agentMutationAdmission = null,
        IReadOnlyCollection<ProjectStructureNodeState>? expectedStates = null,
        Func<CancellationToken, ValueTask>? authorizeCommit = null)
        => await UpdateObjectMarkersDetailedAsync(
            projectId,
            nodeKeys,
            markerIcon,
            markerTone,
            markerLabel,
            ProjectMarkerMutationMode.Toggle,
            cancellationToken, expectedProjectAdmission, processMutationAdmission, agentMutationAdmission, expectedStates: expectedStates, authorizeCommit: authorizeCommit);

    public async Task<IReadOnlyList<ProjectStructureNode>> RemoveObjectMarkerDetailedAsync(
        Guid projectId,
        IReadOnlyCollection<string> nodeKeys,
        string markerIcon,
        string markerTone,
        string markerLabel,
        CancellationToken cancellationToken = default,
        ProjectWriteAdmission? expectedProjectAdmission = null,
        ProjectProcessMutationAdmission? processMutationAdmission = null,
        ProjectAgentMutationAdmission? agentMutationAdmission = null,
        IReadOnlyCollection<ProjectStructureNodeState>? expectedStates = null,
        Func<CancellationToken, ValueTask>? authorizeCommit = null)
        => await UpdateObjectMarkersDetailedAsync(
            projectId,
            nodeKeys,
            markerIcon,
            markerTone,
            markerLabel,
            ProjectMarkerMutationMode.Remove,
            cancellationToken, expectedProjectAdmission, processMutationAdmission, agentMutationAdmission, expectedStates: expectedStates, authorizeCommit: authorizeCommit);

    public async Task<IReadOnlyList<ProjectStructureNode>> ClearObjectMarkersDetailedAsync(
        Guid projectId,
        IReadOnlyCollection<string> nodeKeys,
        CancellationToken cancellationToken = default,
        ProjectWriteAdmission? expectedProjectAdmission = null,
        ProjectProcessMutationAdmission? processMutationAdmission = null,
        ProjectAgentMutationAdmission? agentMutationAdmission = null,
        IReadOnlyCollection<ProjectStructureNodeState>? expectedStates = null,
        Func<CancellationToken, ValueTask>? authorizeCommit = null)
        => await UpdateObjectMarkersDetailedAsync(
            projectId,
            nodeKeys,
            string.Empty,
            string.Empty,
            string.Empty,
            ProjectMarkerMutationMode.ClearAll,
            cancellationToken, expectedProjectAdmission, processMutationAdmission, agentMutationAdmission, expectedStates: expectedStates, authorizeCommit: authorizeCommit);

    private async Task<IReadOnlyList<ProjectStructureNode>> UpdateObjectMarkersDetailedAsync(
        Guid projectId,
        IReadOnlyCollection<string> nodeKeys,
        string markerIcon,
        string markerTone,
        string markerLabel,
        ProjectMarkerMutationMode mutationMode,
        CancellationToken cancellationToken = default,
        ProjectWriteAdmission? expectedProjectAdmission = null,
        ProjectProcessMutationAdmission? processMutationAdmission = null,
        ProjectAgentMutationAdmission? agentMutationAdmission = null,
        IReadOnlyCollection<ProjectStructureNodeState>? expectedStates = null,
        Func<CancellationToken, ValueTask>? authorizeCommit = null)
    {
        if (nodeKeys.Count == 0)
        {
            return [];
        }

        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        await ProjectWorkbenchSchemaInitializer.EnsureAsync(dbContext, cancellationToken);
        var normalizedKeys = nodeKeys.Where(key => !string.IsNullOrWhiteSpace(key)).Distinct(StringComparer.Ordinal).ToList();
        if (normalizedKeys.Count == 0)
        {
            return [];
        }

        expectedProjectAdmission = ProjectStructureNodeStateGuard.RequireProject(expectedStates, projectId, normalizedKeys, expectedProjectAdmission);
        await using var mutationScope = await mutationScopes.BeginAsync(dbContext,
            ProjectStructureSerializableMutationScope.ForProject(projectId), cancellationToken,
            expectedProjectAdmission is { } expected ? [expected] : null, processMutationAdmission, agentMutationAdmission);
        if (authorizeCommit is not null) {
            await authorizeCommit(cancellationToken);
        }
        var nodes = await dbContext.Set<ProjectObjectRecord>()
            .Where(item => item.ProjectId == projectId && normalizedKeys.Contains(item.NodeKey))
            .ToListAsync(cancellationToken);
        await ProjectStructureNodeStateGuard.EnsureCurrentAsync(dbContext, expectedStates, projectId, normalizedKeys, nodes, cancellationToken);
        var normalizedMarker = ProjectObjectMetadataSerializer.NormalizeMarker(markerIcon, markerTone, markerLabel);
        var updatedAtUtc = clock.GetUtcNow();

        foreach (var node in nodes)
        {
            var existingMarkers = ProjectNodeMarkerState.Parse(node.MarkersJson);
            var updatedMarkers = mutationMode switch
            {
                ProjectMarkerMutationMode.ReplaceAll => normalizedMarker is null ? [] : [normalizedMarker],
                ProjectMarkerMutationMode.Add => ProjectWorkbenchObjectModeling.AddMarker(existingMarkers, normalizedMarker),
                ProjectMarkerMutationMode.Remove => ProjectWorkbenchObjectModeling.RemoveMarker(existingMarkers, normalizedMarker),
                ProjectMarkerMutationMode.Toggle => ProjectWorkbenchObjectModeling.ToggleMarker(existingMarkers, normalizedMarker),
                ProjectMarkerMutationMode.ClearAll => [],
                _ => existingMarkers
            };
            node.MarkersJson = ProjectNodeMarkerState.Serialize(updatedMarkers);
            node.UpdatedAtUtc = updatedAtUtc;
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        await ProjectNodeBindingStorage.LoadAsync(dbContext, nodes, cancellationToken);
        await mutationScope.CommitAsync(cancellationToken, authorizeCommit);
        return nodes.Select(node => ProjectWorkbenchNodeMapper.MapStructureNode(node)).ToList();
    }

    public async Task<int> UpdateObjectMarkerAsync(
        Guid projectId,
        IReadOnlyCollection<string> nodeKeys,
        string markerIcon,
        string markerTone,
        string markerLabel,
        CancellationToken cancellationToken = default,
        ProjectWriteAdmission? expectedProjectAdmission = null,
        ProjectProcessMutationAdmission? processMutationAdmission = null,
        ProjectAgentMutationAdmission? agentMutationAdmission = null,
        IReadOnlyCollection<ProjectStructureNodeState>? expectedStates = null)
        => (await UpdateObjectMarkerDetailedAsync(projectId, nodeKeys, markerIcon, markerTone, markerLabel, cancellationToken, expectedProjectAdmission, processMutationAdmission, agentMutationAdmission, expectedStates: expectedStates)).Count;

    public async Task<int> AddObjectMarkerAsync(
        Guid projectId,
        IReadOnlyCollection<string> nodeKeys,
        string markerIcon,
        string markerTone,
        string markerLabel,
        CancellationToken cancellationToken = default,
        ProjectWriteAdmission? expectedProjectAdmission = null,
        ProjectProcessMutationAdmission? processMutationAdmission = null,
        ProjectAgentMutationAdmission? agentMutationAdmission = null,
        IReadOnlyCollection<ProjectStructureNodeState>? expectedStates = null)
        => (await AddObjectMarkerDetailedAsync(projectId, nodeKeys, markerIcon, markerTone, markerLabel, cancellationToken, expectedProjectAdmission, processMutationAdmission, agentMutationAdmission, expectedStates: expectedStates)).Count;

    public async Task<int> ToggleObjectMarkerAsync(
        Guid projectId,
        IReadOnlyCollection<string> nodeKeys,
        string markerIcon,
        string markerTone,
        string markerLabel,
        CancellationToken cancellationToken = default,
        ProjectWriteAdmission? expectedProjectAdmission = null,
        ProjectProcessMutationAdmission? processMutationAdmission = null,
        ProjectAgentMutationAdmission? agentMutationAdmission = null,
        IReadOnlyCollection<ProjectStructureNodeState>? expectedStates = null)
        => (await ToggleObjectMarkerDetailedAsync(projectId, nodeKeys, markerIcon, markerTone, markerLabel, cancellationToken, expectedProjectAdmission, processMutationAdmission, agentMutationAdmission, expectedStates: expectedStates)).Count;

    public async Task<int> RemoveObjectMarkerAsync(
        Guid projectId,
        IReadOnlyCollection<string> nodeKeys,
        string markerIcon,
        string markerTone,
        string markerLabel,
        CancellationToken cancellationToken = default,
        ProjectWriteAdmission? expectedProjectAdmission = null,
        ProjectProcessMutationAdmission? processMutationAdmission = null,
        ProjectAgentMutationAdmission? agentMutationAdmission = null,
        IReadOnlyCollection<ProjectStructureNodeState>? expectedStates = null)
        => (await RemoveObjectMarkerDetailedAsync(projectId, nodeKeys, markerIcon, markerTone, markerLabel, cancellationToken, expectedProjectAdmission, processMutationAdmission, agentMutationAdmission, expectedStates: expectedStates)).Count;

    public async Task<int> ClearObjectMarkersAsync(
        Guid projectId,
        IReadOnlyCollection<string> nodeKeys,
        CancellationToken cancellationToken = default,
        ProjectWriteAdmission? expectedProjectAdmission = null,
        ProjectProcessMutationAdmission? processMutationAdmission = null,
        ProjectAgentMutationAdmission? agentMutationAdmission = null,
        IReadOnlyCollection<ProjectStructureNodeState>? expectedStates = null)
        => (await ClearObjectMarkersDetailedAsync(projectId, nodeKeys, cancellationToken, expectedProjectAdmission, processMutationAdmission, agentMutationAdmission, expectedStates: expectedStates)).Count;

    public async Task<IReadOnlyList<ProjectStructureNode>> UpdateObjectPriorityDetailedAsync(
        Guid projectId,
        IReadOnlyCollection<string> nodeKeys,
        int priority,
        CancellationToken cancellationToken = default,
        ProjectWriteAdmission? expectedProjectAdmission = null,
        ProjectProcessMutationAdmission? processMutationAdmission = null,
        ProjectAgentMutationAdmission? agentMutationAdmission = null,
        IReadOnlyCollection<ProjectStructureNodeState>? expectedStates = null,
        Func<CancellationToken, ValueTask>? authorizeCommit = null)
    {
        if (nodeKeys.Count == 0)
        {
            return [];
        }

        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        await ProjectWorkbenchSchemaInitializer.EnsureAsync(dbContext, cancellationToken);
        var normalizedKeys = nodeKeys.Where(key => !string.IsNullOrWhiteSpace(key)).Distinct(StringComparer.Ordinal).ToList();
        if (normalizedKeys.Count == 0)
        {
            return [];
        }

        expectedProjectAdmission = ProjectStructureNodeStateGuard.RequireProject(expectedStates, projectId, normalizedKeys, expectedProjectAdmission);
        await using var mutationScope = await mutationScopes.BeginAsync(dbContext,
            ProjectStructureSerializableMutationScope.ForProject(projectId), cancellationToken,
            expectedProjectAdmission is { } expected ? [expected] : null, processMutationAdmission, agentMutationAdmission);
        if (authorizeCommit is not null) {
            await authorizeCommit(cancellationToken);
        }
        var nodes = await dbContext.Set<ProjectObjectRecord>()
            .Where(item => item.ProjectId == projectId && normalizedKeys.Contains(item.NodeKey))
            .ToListAsync(cancellationToken);
        await ProjectStructureNodeStateGuard.EnsureCurrentAsync(dbContext, expectedStates, projectId, normalizedKeys, nodes, cancellationToken);

        var normalizedPriority = Math.Clamp(priority, 0, 6);
        var updatedAtUtc = clock.GetUtcNow();
        foreach (var node in nodes)
        {
            node.Priority = normalizedPriority;
            node.UpdatedAtUtc = updatedAtUtc;
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        await ProjectNodeBindingStorage.LoadAsync(dbContext, nodes, cancellationToken);
        await mutationScope.CommitAsync(cancellationToken, authorizeCommit);
        return nodes.Select(node => ProjectWorkbenchNodeMapper.MapStructureNode(node)).ToList();
    }

    public async Task<int> UpdateObjectPriorityAsync(
        Guid projectId,
        IReadOnlyCollection<string> nodeKeys,
        int priority,
        CancellationToken cancellationToken = default,
        ProjectWriteAdmission? expectedProjectAdmission = null,
        ProjectProcessMutationAdmission? processMutationAdmission = null,
        ProjectAgentMutationAdmission? agentMutationAdmission = null,
        IReadOnlyCollection<ProjectStructureNodeState>? expectedStates = null)
        => (await UpdateObjectPriorityDetailedAsync(projectId, nodeKeys, priority, cancellationToken, expectedProjectAdmission, processMutationAdmission, agentMutationAdmission, expectedStates: expectedStates)).Count;

    public async Task SaveCalendarViewStateAsync(ProjectWriteAdmission admission, string stateJson, CancellationToken cancellationToken = default,
        Func<CancellationToken, ValueTask>? authorizeCommit = null) {
        ArgumentNullException.ThrowIfNull(admission);
        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        await ProjectWorkbenchSchemaInitializer.EnsureAsync(dbContext, cancellationToken);
        await using var scope = await mutationScopes.BeginAsync(dbContext,
            ProjectStructureSerializableMutationScope.ForProject(admission.ProjectId), cancellationToken, [admission]);
        if (authorizeCommit is not null) {
            await authorizeCommit(cancellationToken);
        }
        await UpsertViewStateAsync(dbContext, admission.ProjectId, "calendar", stateJson, cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
        await scope.CommitAsync(cancellationToken, authorizeCommit);
    }

    public async Task SaveViewStateAsync(ProjectWriteAdmission admission, string surfaceKind, string stateJson, CancellationToken cancellationToken = default,
        Func<CancellationToken, ValueTask>? authorizeCommit = null) {
        ArgumentNullException.ThrowIfNull(admission);
        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        await ProjectWorkbenchSchemaInitializer.EnsureAsync(dbContext, cancellationToken);
        await using var scope = await mutationScopes.BeginAsync(dbContext,
            ProjectStructureSerializableMutationScope.ForProject(admission.ProjectId), cancellationToken, [admission]);
        if (authorizeCommit is not null) {
            await authorizeCommit(cancellationToken);
        }
        await UpsertViewStateAsync(dbContext, admission.ProjectId, surfaceKind, stateJson, cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
        await scope.CommitAsync(cancellationToken, authorizeCommit);
    }

    public async Task SaveViewStateAsync(Guid projectId, string surfaceKind, string stateJson, CancellationToken cancellationToken = default)
    {
        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        await ProjectWorkbenchSchemaInitializer.EnsureAsync(dbContext, cancellationToken);
        await UpsertViewStateAsync(dbContext, projectId, surfaceKind, stateJson, cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task<ProjectStructureGanttViewState> LoadGanttViewStateAsync(
        Guid projectId,
        CancellationToken cancellationToken = default)
    {
        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        await ProjectWorkbenchSchemaInitializer.EnsureAsync(dbContext, cancellationToken);

        var state = ProjectStructureGanttViewState.Parse(await LoadViewStateAsync(
            dbContext,
            projectId,
            GanttViewStateSurfaceKind,
            cancellationToken));
        var taskNodeIds = await LoadCanonicalGanttTaskNodeIdsAsync(dbContext, projectId, cancellationToken);
        return new ProjectStructureGanttViewState(state.ResolveOrderedTaskNodeIds(taskNodeIds));
    }

    internal async Task SaveGanttViewStateAsync(
        Guid projectId,
        ProjectStructureGanttViewState state,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(state);

        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        await ProjectWorkbenchSchemaInitializer.EnsureAsync(dbContext, cancellationToken);

        var taskNodeIds = await LoadCanonicalGanttTaskNodeIdsAsync(dbContext, projectId, cancellationToken);
        var normalizedState = new ProjectStructureGanttViewState(state.ResolveOrderedTaskNodeIds(taskNodeIds));
        await PersistGanttViewStateAsync(dbContext, projectId, normalizedState, cancellationToken);
    }

    internal async Task<ProjectStructureGanttViewState> InsertGanttTaskIntoRowOrderAsync(
        Guid projectId,
        string taskNodeId,
        string? afterTaskNodeId,
        CancellationToken cancellationToken = default,
        ProjectStructureAgentContext? mutationOwner = null,
        Func<CancellationToken, ValueTask>? authorizeCommit = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(taskNodeId);
        if (string.Equals(taskNodeId, afterTaskNodeId, StringComparison.Ordinal))
        {
            throw new ArgumentException("A Gantt task cannot be inserted after itself.", nameof(afterTaskNodeId));
        }

        var expected = ProjectAssignmentAdmission.Require(projectId, mutationOwner?.ExpectedProjectAdmission);
        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        await ProjectWorkbenchSchemaInitializer.EnsureAsync(dbContext, cancellationToken);

        await using var mutationScope = await mutationScopes.BeginAsync(dbContext,
            ProjectStructureSerializableMutationScope.ForProject(projectId), cancellationToken, [expected], mutationOwner?.ProcessMutationAdmission, mutationOwner?.AgentMutationAdmission);
        var taskNodeIds = await LoadCanonicalGanttTaskNodeIdsAsync(dbContext, projectId, cancellationToken);
        EnsureCanonicalGanttTask(taskNodeIds, taskNodeId);
        var state = await LoadNormalizedGanttViewStateAsync(dbContext, projectId, taskNodeIds, cancellationToken);
        var orderedTaskNodeIds = state.OrderedTaskNodeIds.ToList();
        orderedTaskNodeIds.Remove(taskNodeId);

        if (string.IsNullOrWhiteSpace(afterTaskNodeId))
        {
            orderedTaskNodeIds.Add(taskNodeId);
        }
        else
        {
            var anchorIndex = orderedTaskNodeIds.IndexOf(afterTaskNodeId);
            if (anchorIndex < 0)
            {
                throw new InvalidOperationException($"Gantt row anchor '{afterTaskNodeId}' is not a canonical task in project '{projectId}'.");
            }

            orderedTaskNodeIds.Insert(anchorIndex + 1, taskNodeId);
        }

        var updatedState = new ProjectStructureGanttViewState(orderedTaskNodeIds);
        await PersistGanttViewStateAsync(dbContext, projectId, updatedState, cancellationToken);
        await mutationScope.CommitAsync(cancellationToken, authorizeCommit);
        return updatedState;
    }

    internal async Task<ProjectStructureGanttViewState> MoveGanttTaskInRowOrderAsync(
        Guid projectId,
        ProjectStructureGanttRowMoveRequest request,
        CancellationToken cancellationToken = default,
        ProjectStructureAgentContext? mutationOwner = null,
        Func<CancellationToken, ValueTask>? authorizeCommit = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        var expected = ProjectAssignmentAdmission.Require(projectId, mutationOwner?.ExpectedProjectAdmission);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.TaskNodeId);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.AnchorTaskNodeId);
        if (string.Equals(request.TaskNodeId, request.AnchorTaskNodeId, StringComparison.Ordinal))
        {
            throw new ArgumentException("A Gantt task cannot be moved relative to itself.", nameof(request));
        }

        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        await ProjectWorkbenchSchemaInitializer.EnsureAsync(dbContext, cancellationToken);

        await using var mutationScope = await mutationScopes.BeginAsync(dbContext,
            ProjectStructureSerializableMutationScope.ForProject(projectId), cancellationToken, [expected],
            mutationOwner?.ProcessMutationAdmission, mutationOwner?.AgentMutationAdmission);
        if (authorizeCommit is not null) {
            await authorizeCommit(cancellationToken);
        }
        var taskNodeIds = await LoadCanonicalGanttTaskNodeIdsAsync(dbContext, projectId, cancellationToken);
        EnsureCanonicalGanttTask(taskNodeIds, request.TaskNodeId);
        EnsureCanonicalGanttTask(taskNodeIds, request.AnchorTaskNodeId);
        var state = await LoadNormalizedGanttViewStateAsync(dbContext, projectId, taskNodeIds, cancellationToken);
        var orderedTaskNodeIds = state.OrderedTaskNodeIds.ToList();
        var taskIndex = orderedTaskNodeIds.IndexOf(request.TaskNodeId);
        var anchorIndex = orderedTaskNodeIds.IndexOf(request.AnchorTaskNodeId);
        var hasExpectedAdjacency = request.Placement switch
        {
            ProjectStructureGanttRowPlacement.Before => anchorIndex == taskIndex - 1,
            ProjectStructureGanttRowPlacement.After => anchorIndex == taskIndex + 1,
            _ => throw new ArgumentOutOfRangeException(nameof(request), request.Placement, "Unsupported Gantt row placement.")
        };
        if (!hasExpectedAdjacency)
        {
            throw new ProjectStructureGanttRowOrderConflictException(
                request.TaskNodeId,
                request.AnchorTaskNodeId,
                request.Placement);
        }

        (orderedTaskNodeIds[taskIndex], orderedTaskNodeIds[anchorIndex]) =
            (orderedTaskNodeIds[anchorIndex], orderedTaskNodeIds[taskIndex]);

        var updatedState = new ProjectStructureGanttViewState(orderedTaskNodeIds);
        await PersistGanttViewStateAsync(dbContext, projectId, updatedState, cancellationToken);
        await mutationScope.CommitAsync(cancellationToken, authorizeCommit);
        return updatedState;
    }

    public async Task<ArtifactReference?> ExecuteNodeCommandAsync(Guid projectId, string nodeKey, ProjectStructureCommandKind commandKind, CancellationToken cancellationToken = default,
        ProjectStructureAgentContext? mutationOwner = null, ProjectStructureNodeState? expectedState = null,
        Func<CancellationToken, ValueTask>? authorizeRead = null, Func<CancellationToken, ValueTask>? authorizeCommit = null,
        Action<ArtifactReference?>? onCommitted = null)
    {
        return await commandService.ExecuteNodeCommandAsync(projectId, nodeKey, commandKind, cancellationToken, mutationOwner,
            expectedState, authorizeRead, authorizeCommit, onCommitted);
    }

    private static ProjectNodeBindingState ResolveCreateBinding(
        Guid projectId,
        ProjectObjectType objectType,
        SavedMediaDescriptor? media,
        ProjectObjectExternalBindingRequest? externalBinding)
    {
        if (media is not null && externalBinding is not null)
        {
            throw new InvalidOperationException("A project object cannot use both uploaded media and an explicit external binding.");
        }

        if (media is not null)
        {
            return new ProjectNodeBindingState(
                media.Route,
                media.ArtifactKind,
                null,
                media.RelativePath,
                media.ContentType,
                media.OriginalFileName,
                media.StorageObjectReferenceJson);
        }

        if (externalBinding is not null)
        {
            if (string.IsNullOrWhiteSpace(externalBinding.Route))
            {
                throw new InvalidOperationException("External binding route is required.");
            }

            if (string.IsNullOrWhiteSpace(externalBinding.ArtifactKind))
            {
                throw new InvalidOperationException("External binding artifact kind is required.");
            }

            return new ProjectNodeBindingState(
                externalBinding.Route.Trim(),
                externalBinding.ArtifactKind.Trim(),
                externalBinding.ArtifactId,
                string.Empty,
                string.Empty,
                string.Empty,
                string.Empty);
        }

        return new ProjectNodeBindingState(
            $"/projects/{projectId}/structure",
            objectType.ToString(),
            null,
            string.Empty,
            string.Empty,
            string.Empty,
            string.Empty);
    }

    private static async Task<IReadOnlyList<string>> LoadCanonicalGanttTaskNodeIdsAsync(
        WorkbenchDbContext dbContext,
        Guid projectId,
        CancellationToken cancellationToken)
    {
        var workItems = await dbContext.Set<ProjectObjectRecord>()
            .Where(item =>
                item.ProjectId == projectId &&
                item.ObjectType == ProjectObjectType.WorkItem &&
                !item.IsSystemManaged)
            .OrderBy(item => item.PositionY)
            .ThenBy(item => item.PositionX)
            .ThenBy(item => item.NodeKey)
            .Select(item => new { item.NodeKey, item.ObjectSubtype })
            .ToListAsync(cancellationToken);

        return workItems
            .Where(item => string.Equals(item.ObjectSubtype, GanttTaskSubtype, StringComparison.OrdinalIgnoreCase))
            .Select(item => item.NodeKey)
            .ToArray();
    }

    private static void EnsureCanonicalGanttTask(IReadOnlyList<string> taskNodeIds, string taskNodeId)
    {
        if (!taskNodeIds.Contains(taskNodeId, StringComparer.Ordinal))
        {
            throw new InvalidOperationException($"Project structure node '{taskNodeId}' is not a canonical Gantt task.");
        }
    }

    private static async Task<ProjectStructureGanttViewState> LoadNormalizedGanttViewStateAsync(
        WorkbenchDbContext dbContext,
        Guid projectId,
        IReadOnlyList<string> taskNodeIds,
        CancellationToken cancellationToken)
    {
        var state = ProjectStructureGanttViewState.Parse(await LoadViewStateAsync(
            dbContext,
            projectId,
            GanttViewStateSurfaceKind,
            cancellationToken));
        return new ProjectStructureGanttViewState(state.ResolveOrderedTaskNodeIds(taskNodeIds));
    }

    private async Task PersistGanttViewStateAsync(
        WorkbenchDbContext dbContext,
        Guid projectId,
        ProjectStructureGanttViewState state,
        CancellationToken cancellationToken)
    {
        await UpsertViewStateAsync(
            dbContext,
            projectId,
            GanttViewStateSurfaceKind,
            state.ToJson(),
            cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    private async Task UpsertViewStateAsync(
        WorkbenchDbContext dbContext,
        Guid projectId,
        string surfaceKind,
        string stateJson,
        CancellationToken cancellationToken)
    {
        var record = await dbContext.Set<ProjectWorkbenchViewStateRecord>()
            .FirstOrDefaultAsync(item => item.ProjectId == projectId && item.SurfaceKind == surfaceKind, cancellationToken);
        if (record is null)
        {
            record = new ProjectWorkbenchViewStateRecord
            {
                ProjectId = projectId,
                SurfaceKind = surfaceKind
            };

            await dbContext.Set<ProjectWorkbenchViewStateRecord>().AddAsync(record, cancellationToken);
        }

        record.StateJson = string.IsNullOrWhiteSpace(stateJson) ? "{}" : stateJson;
        record.UpdatedAtUtc = clock.GetUtcNow();
    }

    private static async Task<string?> LoadViewStateAsync(WorkbenchDbContext dbContext, Guid projectId, string surfaceKind, CancellationToken cancellationToken)
        => await dbContext.Set<ProjectWorkbenchViewStateRecord>()
            .Where(item => item.ProjectId == projectId && item.SurfaceKind == surfaceKind)
            .Select(item => item.StateJson)
            .FirstOrDefaultAsync(cancellationToken);

    private static string ResolvePreferredCalendarView(string? viewStateJson)
    {
        if (string.IsNullOrWhiteSpace(viewStateJson))
        {
            return "month";
        }

        var marker = "\"preferredView\":\"";
        var start = viewStateJson.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (start < 0)
        {
            return "month";
        }

        start += marker.Length;
        var end = viewStateJson.IndexOf('"', start);
        return end > start ? viewStateJson[start..end] : "month";
    }

}
