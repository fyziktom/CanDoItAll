using System.Data;
using System.Text.Json;
using CanDoItAll.Infrastructure.Persistence;
using CanDoItAll.Modules.Projects;
using CanDoItAll.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace CanDoItAll.Modules.Workbench;

public sealed record PersonalSubmissionProject(Guid Id, string Name);
public sealed record ProjectSubmissionNode(string Key, ProjectObjectType Type, string Subtype, string Title, string Subtitle, string Notes,
    string Status, string? Parent, string ProgressMode, int Progress, int Priority, double X, double Y, DateTimeOffset? Start, DateTimeOffset? End, int? Duration);
public sealed record ProjectSubmissionLink(string Source, string Target, ProjectObjectLinkKind Kind);
public sealed record ProjectSubmissionAttachment(string NodeKey, string Path);
public sealed record ProjectSubmissionAssignment(string NodeKey, Guid PersonId, bool IsPrimary, string Phase, decimal? Allocation,
    DateTimeOffset? Starts, DateTimeOffset? Ends);
public sealed record ProjectSubmissionDefinition(Guid SourceLifetime, ProjectDefinitionScalars Scalars, IReadOnlyList<ProjectDefinitionPhase> Phases,
    IReadOnlyList<ProjectDefinitionOption> Options, IReadOnlyList<ProjectSubmissionNode> Nodes, IReadOnlyList<ProjectSubmissionLink> Links,
    IReadOnlyList<ProjectSubmissionAttachment>? Attachments = null, IReadOnlyList<ProjectSubmissionAssignment>? Assignments = null);

public sealed class PersonalProjectSubmission(IDbContextFactory<WorkbenchDbContext> workbench, IDbContextFactory<ProjectsDbContext> projects,
    ProjectWriteAdmissionService admissions, ProjectDefinitionReader definitions, CoordinatedDatabaseTransaction transactions,
    IProjectPartyDeletionStateQuery crm, ISharedProjectAttachments attachments, IProjectTransferPeople directory) {
    public const string DefinitionPath = "project.json";
    internal const int MaximumNodes = 128;
    internal const int MaximumLinks = 512;
    internal static readonly ProjectObjectType[] BasicTypes =
        [ProjectObjectType.ProjectRoot, ProjectObjectType.Phase, ProjectObjectType.Milestone, ProjectObjectType.ProjectBlock, ProjectObjectType.WorkItem,
            ProjectObjectType.File, ProjectObjectType.ImageAsset, ProjectObjectType.VideoAsset];

    public async Task<IReadOnlyList<PersonalSubmissionProject>> ListAsync(CancellationToken token) {
        await using var db = await projects.CreateDbContextAsync(token);
        return await db.Set<Project>().AsNoTracking().OrderBy(row => row.Name).ThenBy(row => row.Id)
            .Select(row => new PersonalSubmissionProject(row.Id, row.Name)).ToListAsync(token);
    }

    public async Task<byte[]> CreateAsync(Guid id, CancellationToken token, bool includeAssignees = false) {
        await using var db = await workbench.CreateDbContextAsync(token);
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, token);
        await SerializableMutationScope.AcquireRelationalScopeLocksAsync(db, [ProjectMutationScopeKeys.ForProject(id)], token);
        var admission = await admissions.CaptureAsync(id, token) ?? throw new KeyNotFoundException("The project is unavailable.");
        using (transactions.Enter(db)) {
            if (await crm.HasProjectDeletionStateForMutationAsync(admission, token)) {
                throw new InvalidOperationException("The project has CRM participation or company links outside the basic submission.");
            }
        }
        var target = await definitions.ReadAsync(id, token);
        if (target.IsFailure || target.Value!.Expectation.Project != admission) {
            throw new InvalidOperationException("The project changed while preparing the submission.");
        }
        var definition = target.Value;
        await using var portfolio = await projects.CreateDbContextAsync(token);
        if (await portfolio.Set<ProjectHierarchyLink>().AnyAsync(row => row.ParentProjectId == id || row.ChildProjectId == id, token) ||
                await db.Set<ProjectWorkflowContributionRecord>().AnyAsync(row => row.ProjectId == id, token) ||
                await db.Set<ProjectProcessAssetContributionRecord>().AnyAsync(row => row.ProjectId == id, token)) {
            throw new InvalidOperationException("This project has dependencies that the basic project submission cannot represent.");
        }
        var assigned = db.Set<ProjectWorkAssignmentRecord>().AsNoTracking().Where(row => row.ProjectId == id);
        if (await assigned.AnyAsync(row => !includeAssignees || row.ProjectLifetimeId != admission.LifetimeId ||
                row.PartyOrganizationAffiliationId != null || row.OpportunityId != null || row.Notes != "" || row.Source != "", token)) {
            throw new InvalidOperationException("Choose to include assignees. Linked CRM records and private assignment metadata require separate review.");
        }
        var assignments = await assigned.OrderBy(row => row.NodeKey).ThenBy(row => row.Id)
            .Select(row => new ProjectSubmissionAssignment(row.NodeKey, row.PartyId, row.IsPrimary, row.PhaseName, row.AllocationPercent, row.StartsAtUtc, row.EndsAtUtc))
            .Take(MaximumNodes + 1).ToArrayAsync(token);
        var partyIds = assignments.Select(row => row.PersonId).Distinct().ToArray();
        if (assignments.Length > MaximumNodes || partyIds.Length > 16) {
            throw new InvalidOperationException("The assignees exceed the project submission limit.");
        }
        var people = partyIds.Length == 0 ? null : (await directory.DescribeAsync(partyIds, token)).ToArray();
        var objects = db.Set<ProjectObjectRecord>().AsNoTracking().Where(row => row.ProjectId == id);
        var ids = objects.Select(row => row.Id);
        if (await db.Set<ProjectNodeReferenceRecord>().AnyAsync(row => ids.Contains(row.ProjectObjectId), token) ||
                await db.Set<ProjectNodeBindingRecord>().AnyAsync(row => ids.Contains(row.ProjectObjectId) &&
                    (row.ExternalArtifactId != null || row.ExternalArtifactKind != "" || row.Route != "" ||
                    row.StorageObjectReferenceJson == "" && row.MediaRelativePath != ""), token) ||
                await objects.AnyAsync(row => !BasicTypes.Contains(row.ObjectType) || row.MetadataJson != "{}" || row.MarkersJson != "[]", token)) {
            throw new InvalidOperationException("The graph contains a node, file or module binding outside the basic project submission.");
        }
        var nodes = await objects.OrderBy(row => row.NodeKey)
            .Select(row => new ProjectSubmissionNode(row.NodeKey, row.ObjectType, row.ObjectSubtype, row.Title, row.Subtitle, row.Notes,
                row.Status, row.ParentNodeKey, row.ProgressMode, row.ProgressPercent, row.Priority, row.PositionX, row.PositionY,
                row.StartUtc, row.EndUtc, row.DurationSeconds)).Take(MaximumNodes + 1).ToListAsync(token);
        var links = await db.Set<ProjectObjectLinkRecord>().AsNoTracking().Where(row => row.ProjectId == id)
            .OrderBy(row => row.SourceNodeKey).ThenBy(row => row.TargetNodeKey).ThenBy(row => row.LinkKind)
            .Select(row => new ProjectSubmissionLink(row.SourceNodeKey, row.TargetNodeKey, row.LinkKind)).Take(MaximumLinks + 1).ToListAsync(token);
        if (nodes.Count > MaximumNodes || links.Count > MaximumLinks) {
            throw new InvalidOperationException("The graph exceeds the basic project submission limit.");
        }
        var bound = await (from node in objects join binding in db.Set<ProjectNodeBindingRecord>() on node.Id equals binding.ProjectObjectId
            where binding.StorageObjectReferenceJson != "" orderby node.NodeKey select new { node.Id, node.NodeKey }).ToListAsync(token);
        if (bound.Count > 32 || nodes.Any(node => node.Type is ProjectObjectType.File or ProjectObjectType.ImageAsset or ProjectObjectType.VideoAsset &&
                bound.All(file => file.NodeKey != node.Key))) {
            throw new InvalidOperationException("The project contains unsupported or missing file bindings.");
        }
        var files = new List<SharedSubmissionContent>();
        var references = new List<ProjectSubmissionAttachment>();
        var remaining = SharedSubmissionArchive.MaximumBytes;
        foreach (var node in bound) {
            var file = await attachments.ReadAsync(id, node.Id, token);
            if (file.Content.Length > remaining) {
                throw new InvalidOperationException("The project attachments exceed the submission limit.");
            }
            remaining -= file.Content.Length;
            var path = $"assets/{node.Id:N}/{file.File.Name}";
            files.Add(new(path, file.Content));
            references.Add(new(node.NodeKey, path));
        }
        if (assignments.Any(assignment => !nodes.Any(node => node.Key == assignment.NodeKey && node.Type == ProjectObjectType.WorkItem &&
                node.Subtype == ProjectObjectSubtypePolicy.Task))) {
            throw new InvalidOperationException("An assignment has no supported task in the selected project.");
        }
        var snapshot = new ProjectSubmissionDefinition(admission.LifetimeId, definition.Scalars, definition.Phases, definition.Options, nodes, links, references, assignments);
        var content = JsonSerializer.SerializeToUtf8Bytes(snapshot, JsonSerializerOptions.Web);
        files.Add(new(DefinitionPath, content));
        await transaction.CommitAsync(token);
        return await SharedSubmissionArchive.CreateAsync(SharedSubmissionKind.Project, admission.DatabaseProfileId, id, definition.Expectation.Revision,
            definition.Scalars.Name, files, token, people);
    }
}
