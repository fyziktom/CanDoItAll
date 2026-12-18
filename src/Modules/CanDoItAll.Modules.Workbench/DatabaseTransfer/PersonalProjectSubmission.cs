using System.Data;
using System.Text.Json;
using CanDoItAll.Infrastructure.Persistence;
using CanDoItAll.Infrastructure.Storage;
using CanDoItAll.Modules.Projects;
using CanDoItAll.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace CanDoItAll.Modules.Workbench;

public sealed record PersonalSubmissionProject(Guid Id, string Name);
public sealed record ProjectSubmissionNode(string Key, ProjectObjectType Type, string Subtype, string Title, string Subtitle, string Notes,
    string Status, string? Parent, string ProgressMode, int Progress, int Priority, double X, double Y, DateTimeOffset? Start, DateTimeOffset? End, int? Duration,
    string? TaskDescription = null);
public sealed record ProjectSubmissionCostWindow(DateTimeOffset Created, DateTimeOffset Through);
public sealed record ProjectSubmissionLink(string Source, string Target, ProjectObjectLinkKind Kind);
public sealed record ProjectSubmissionAttachment(string NodeKey, string Path);
public sealed record ProjectSubmissionAssignment(string NodeKey, Guid PersonId, bool IsPrimary, string Phase, decimal? Allocation,
    DateTimeOffset? Starts, DateTimeOffset? Ends);
public sealed record ProjectSubmissionDefinition(Guid SourceLifetime, ProjectDefinitionScalars Scalars, IReadOnlyList<ProjectDefinitionPhase> Phases,
    IReadOnlyList<ProjectDefinitionOption> Options, IReadOnlyList<ProjectSubmissionNode> Nodes, IReadOnlyList<ProjectSubmissionLink> Links,
    IReadOnlyList<ProjectSubmissionAttachment>? Attachments = null, IReadOnlyList<ProjectSubmissionAssignment>? Assignments = null,
    ProjectSubmissionCostWindow? RequestedCosts = null);

public sealed class PersonalProjectSubmission(IDbContextFactory<WorkbenchDbContext> workbench, IDbContextFactory<ProjectsDbContext> projects,
    ProjectWriteAdmissionService admissions, ProjectDefinitionReader definitions, CoordinatedDatabaseTransaction transactions,
    IProjectPartyDeletionStateQuery crm, ISharedProjectAttachments attachments, IProjectTransferPeople directory, TimeProvider clock) {
    public const string DefinitionPath = "project.json";
    internal const int MaximumNodes = 128;
    internal const int MaximumLinks = 512;
    internal static readonly ProjectObjectType[] BasicTypes =
        [ProjectObjectType.ProjectRoot, ProjectObjectType.Phase, ProjectObjectType.Milestone, ProjectObjectType.ProjectBlock, ProjectObjectType.WorkItem,
            ProjectObjectType.File, ProjectObjectType.ImageAsset, ProjectObjectType.VideoAsset, ProjectObjectType.Note, ProjectObjectType.Decision];

    public async Task<IReadOnlyList<PersonalSubmissionProject>> ListAsync(CancellationToken token) {
        await using var db = await projects.CreateDbContextAsync(token);
        return await db.Set<Project>().AsNoTracking().OrderBy(row => row.Name).ThenBy(row => row.Id)
            .Select(row => new PersonalSubmissionProject(row.Id, row.Name)).ToListAsync(token);
    }

    public async Task<ReviewedProjectGraph> PreviewAsync(Guid id, bool includeAssignees, bool requestCosts, CancellationToken token) {
        var archive = await CreateAsync(id, token, includeAssignees, requestCosts);
        var inventory = await SharedSubmissionArchive.InspectAsync(archive, token);
        return await ProjectSubmissionGraph.InspectAsync(archive, inventory.Manifest, token);
    }

    public async Task<byte[]> CreateAsync(Guid id, CancellationToken token, bool includeAssignees = false, bool requestCosts = false) {
        await using var db = await workbench.CreateDbContextAsync(token);
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, token);
        await SerializableMutationScope.AcquireRelationalScopeLocksAsync(db, [ProjectMutationScopeKeys.ForProject(id)], token);
        var admission = await admissions.CaptureAsync(id, token) ?? throw new KeyNotFoundException("The project is unavailable.");
        using (transactions.Enter(db)) {
            if (await crm.HasProjectDeletionStateForMutationAsync(admission, token)) {
                throw new TransferTicketException("The project has CRM participation or company links outside the basic submission.");
            }
        }
        var target = await definitions.ReadAsync(id, token);
        if (target.IsFailure || target.Value!.Expectation.Project != admission) {
            throw new TransferTicketException("The project changed while preparing the submission.");
        }
        var definition = target.Value;
        await using var portfolio = await projects.CreateDbContextAsync(token);
        if (await portfolio.Set<ProjectHierarchyLink>().AnyAsync(row => row.ParentProjectId == id || row.ChildProjectId == id, token) ||
                await db.Set<ProjectWorkflowContributionRecord>().AnyAsync(row => row.ProjectId == id, token) ||
                await db.Set<ProjectProcessAssetContributionRecord>().AnyAsync(row => row.ProjectId == id, token)) {
            throw new TransferTicketException("A linked project, workflow or process contribution needs separate review. Export a standalone project.");
        }
        var assigned = db.Set<ProjectWorkAssignmentRecord>().AsNoTracking().Where(row => row.ProjectId == id);
        if (await assigned.AnyAsync(row => !includeAssignees || row.ProjectLifetimeId != admission.LifetimeId ||
                row.PartyOrganizationAffiliationId != null || row.OpportunityId != null || row.Notes != "", token)) {
            throw new TransferTicketException("Choose to include assignees. Linked CRM records and private assignment metadata require separate review.");
        }
        var assignments = await assigned.OrderBy(row => row.NodeKey).ThenBy(row => row.Id)
            .Select(row => new ProjectSubmissionAssignment(row.NodeKey, row.PartyId, row.IsPrimary, row.PhaseName, row.AllocationPercent, row.StartsAtUtc, row.EndsAtUtc))
            .Take(MaximumNodes + 1).ToArrayAsync(token);
        var partyIds = assignments.Select(row => row.PersonId).Distinct().ToArray();
        if (assignments.Length > MaximumNodes || partyIds.Length > 16) {
            throw new TransferTicketException("The assignees exceed the project submission limit.");
        }
        var people = partyIds.Length == 0 ? null : (await directory.DescribeAsync(partyIds, token)).ToArray();
        var objects = db.Set<ProjectObjectRecord>().AsNoTracking().Where(row => row.ProjectId == id);
        var ids = objects.Select(row => row.Id);
        var unsupported = await objects.Where(row => !BasicTypes.Contains(row.ObjectType)).Select(row => row.ObjectType)
            .Distinct().OrderBy(kind => kind).ToListAsync(token);
        if (unsupported.Count > 0) {
            throw new TransferTicketException($"Unsupported project node types · {string.Join(", ", unsupported)}. No nodes were omitted.");
        }
        var rows = await objects.OrderBy(row => row.NodeKey).Take(MaximumNodes + 1).ToListAsync(token);
        if (rows.Count > MaximumNodes) {
            throw new TransferTicketException("The graph exceeds the basic project submission limit.");
        }
        if (await db.Set<ProjectNodeReferenceRecord>().AnyAsync(row => ids.Contains(row.ProjectObjectId), token) ||
                rows.Any(row => row.MarkersJson != "[]" || row.IsSystemManaged)) {
            throw new TransferTicketException("System-managed nodes, markers or links to other modules require separate review.");
        }
        var bindings = await db.Set<ProjectNodeBindingRecord>().AsNoTracking().Where(row => ids.Contains(row.ProjectObjectId))
            .ToDictionaryAsync(row => row.ProjectObjectId, token);
        var bound = new List<ProjectObjectRecord>();
        foreach (var row in rows) {
            if (!bindings.TryGetValue(row.Id, out var binding)) {
                continue;
            }
            if (!IsLocalBinding(row, binding)) {
                throw new TransferTicketException("A link outside the selected project requires separate review.");
            }
            if (binding.StorageObjectReferenceJson != "") {
                bound.Add(row);
            } else if (binding.MediaRelativePath != "" || binding.MediaContentType != "" || binding.MediaOriginalFileName != "") {
                throw new TransferTicketException("A file is missing its managed storage reference.");
            }
        }
        var nodes = rows.Select(row => new ProjectSubmissionNode(row.NodeKey, row.ObjectType, row.ObjectSubtype, row.Title, row.Subtitle, row.Notes,
            row.Status, row.ParentNodeKey, row.ProgressMode, row.ProgressPercent, row.Priority, row.PositionX, row.PositionY,
            row.StartUtc, row.EndUtc, row.DurationSeconds, ReadDescription(row))).ToList();
        var links = await db.Set<ProjectObjectLinkRecord>().AsNoTracking().Where(row => row.ProjectId == id)
            .OrderBy(row => row.SourceNodeKey).ThenBy(row => row.TargetNodeKey).ThenBy(row => row.LinkKind)
            .Select(row => new ProjectSubmissionLink(row.SourceNodeKey, row.TargetNodeKey, row.LinkKind)).Take(MaximumLinks + 1).ToListAsync(token);
        if (links.Count > MaximumLinks) {
            throw new TransferTicketException("The graph exceeds the basic project submission limit.");
        }
        if (bound.Count > 32 || nodes.Any(node => node.Type is ProjectObjectType.File or ProjectObjectType.ImageAsset or ProjectObjectType.VideoAsset &&
                bound.All(file => file.NodeKey != node.Key))) {
            throw new TransferTicketException("The project contains unsupported or missing file bindings.");
        }
        var files = new List<SharedSubmissionContent>();
        var references = new List<ProjectSubmissionAttachment>();
        var remaining = SharedSubmissionArchive.MaximumBytes;
        foreach (var node in bound) {
            var file = await attachments.ReadAsync(id, node.Id, token);
            if (file.Content.Length > remaining) {
                throw new TransferTicketException("The project attachments exceed the submission limit.");
            }
            remaining -= file.Content.Length;
            var path = $"assets/{node.Id:N}/{file.File.Name}";
            files.Add(new(path, file.Content));
            references.Add(new(node.NodeKey, path));
        }
        if (assignments.Any(assignment => !nodes.Any(node => node.Key == assignment.NodeKey && node.Type == ProjectObjectType.WorkItem &&
                node.Subtype == ProjectObjectSubtypePolicy.Task))) {
            throw new TransferTicketException("An assignment has no supported task in the selected project.");
        }
        ProjectSubmissionCostWindow? costs = null;
        if (requestCosts) {
            var created = await portfolio.Set<Project>().Where(project => project.Id == id && project.LifetimeId == admission.LifetimeId)
                .Select(project => project.CreatedAtUtc).SingleAsync(token);
            costs = new(created, clock.GetUtcNow());
        }
        var snapshot = new ProjectSubmissionDefinition(admission.LifetimeId, definition.Scalars, definition.Phases, definition.Options, nodes, links, references, assignments, costs);
        var content = JsonSerializer.SerializeToUtf8Bytes(snapshot, JsonSerializerOptions.Web);
        files.Add(new(DefinitionPath, content));
        await transaction.CommitAsync(token);
        return await SharedSubmissionArchive.CreateAsync(SharedSubmissionKind.Project, admission.DatabaseProfileId, id, definition.Expectation.Revision,
            definition.Scalars.Name, files, token, people);
    }

    internal static bool IsLocalBinding(ProjectObjectRecord node, ProjectNodeBindingRecord binding) {
        var canonical = ProjectNodeBindingStorage.ResolveForRuntime(node);
        if (binding.ExternalArtifactId.HasValue || binding.ExternalArtifactKind != "" && binding.ExternalArtifactKind != canonical.ExternalArtifactKind) {
            return false;
        }
        if (binding.Route == "" || binding.Route == canonical.Route) {
            return true;
        }
        if (node.ObjectType is not (ProjectObjectType.File or ProjectObjectType.ImageAsset) || !StorageJson.TryParseReference(binding.StorageObjectReferenceJson, out var reference) ||
                reference is null) {
            return false;
        }
        if (binding.Route == StorageJson.BuildPreviewUrl(reference)) {
            return true;
        }
        return ProjectManagedStorageProvenancePolicy.HasManagedMarker(reference) &&
            ProjectManagedStorageProvenancePolicy.TryValidate(reference, binding.MediaRelativePath, out _, out var original) &&
            original is not null && binding.Route == StorageJson.BuildPreviewUrl(reference with { MetadataJson = original });
    }

    internal static string TaskMetadata(string description) =>
        ProjectObjectMetadataSerializer.Serialize(new() { WorkItem = new() {
            WorkItemKind = ProjectWorkItemKind.Task,
            ExecutionState = ProjectTaskExecutionState.NotStarted,
            ExpectedEffortUnit = ProjectWorkItemEffortUnit.Hours,
            Description = description
        } });

    internal static string? ReadDescription(ProjectObjectRecord row) {
        if (row.MetadataJson == "{}") {
            return null;
        }
        var description = row.ObjectType == ProjectObjectType.WorkItem && row.ObjectSubtype == ProjectObjectSubtypePolicy.Task
            ? ProjectObjectMetadataSerializer.Parse(row.MetadataJson).WorkItem?.Description : null;
        var allowed = row.ObjectType switch {
            ProjectObjectType.WorkItem when description is not null => TaskMetadata(description),
            ProjectObjectType.ProjectBlock => ProjectObjectMetadataSerializer.Serialize(new() { ProjectBlock = new() }),
            ProjectObjectType.File => ProjectObjectMetadataSerializer.Serialize(new() { File = new() }),
            _ => null
        };
        if (allowed is null || !System.Text.Json.Nodes.JsonNode.DeepEquals(
                System.Text.Json.Nodes.JsonNode.Parse(allowed), System.Text.Json.Nodes.JsonNode.Parse(row.MetadataJson))) {
            throw new TransferTicketException($"A {row.ObjectType} node contains settings outside the portable format. Review its bindings and metadata.");
        }
        return description;
    }
}
