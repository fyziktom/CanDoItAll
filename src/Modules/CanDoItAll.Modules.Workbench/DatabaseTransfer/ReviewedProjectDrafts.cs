using System.Security.Cryptography;
using System.Text.Json;
using CanDoItAll.Infrastructure.Persistence;
using CanDoItAll.Modules.Projects;
using CanDoItAll.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace CanDoItAll.Modules.Workbench;

public sealed record ReviewedProjectDraftPlan(Guid? DraftId, string? Block,
    int Requests, long Tokens, decimal KnownUsd, int Unpriced, int AlreadyAssigned, string? CostDigest,
    ProjectSubmissionCostWindow? Window, string? MatchingIssue, int MatchedRequests) {
    public int ImportedFiles { get; init; }
    public int AssignedPeople { get; init; }
}

internal sealed record ApprovedProject(SharedTransferRequest Ticket, SharedTransferApproval Approval, SharedSubmissionManifest Manifest,
    ProjectSubmissionDefinition Graph, IReadOnlyList<TransferProviderCharge> Charges, ReviewedProjectDraftPlan Plan,
    IReadOnlyList<SharedTransferPersonMatch> Matches);

public sealed partial class SharedTransferInbox {
    internal async Task<(SharedTransferRequest Ticket, SharedTransferApproval Approval, SharedSubmissionManifest Manifest, SharedTransferPersonMatch[] Matches, bool CanAssign)>
        RequireApprovedProjectAsync(WorkbenchDbContext db, Guid id, Guid revision, CancellationToken token) {
        var row = await FindReviewedAsync(db, id, token);
        if (row.TicketKind != SharedSubmissionKind.Project || row.State is not (SharedTransferState.Approved or SharedTransferState.DraftCreated) ||
            row.Revision != revision || row.Scan != TransferScanVerdict.Clean) {
            throw new TransferTicketException("Reopen the current approved project before creating a draft.");
        }
        var approval = ReadApproval(row);
        var inventory = await SharedSubmissionArchive.InspectAsync(row.Archive, token);
        if (approval.Scan != TransferScanVerdict.Clean || row.Digest != inventory.Digest || approval.ReviewedDigest != row.Digest ||
            inventory.Manifest.Kind != SharedSubmissionKind.Project || inventory.Manifest.Name != row.Name ||
            (row.State == SharedTransferState.DraftCreated) != approval.DraftId.HasValue) {
            throw new InvalidDataException("The approved project changed.");
        }
        var candidates = row.State == SharedTransferState.Approved ? await catalog.FindAsync(inventory.Manifest, token) : [];
        if (row.State == SharedTransferState.Approved && CandidateDigest(candidates) != approval.CandidateDigest) {
            throw new TransferTicketException("Destination matches changed since approval. A new reviewed submission is required.");
        }
        var reviewer = await RequireReviewerAsync(row, token);
        return (row, approval, inventory.Manifest, candidates.Select(item => item.Person).OfType<SharedTransferPersonMatch>().ToArray(),
            reviewer.CanAssignPeople);
    }
}

public sealed class ReviewedProjectDrafts(SharedTransferInbox inbox, SharedProjectPortfolio portfolio,
    ISharedProjectSession accounts, ITransferProviderHistory history, DbContextOptions<WorkbenchDbContext> options,
    IDbContextFactory<WorkbenchDbContext> contexts, CoordinatedDatabaseTransaction transactions, TimeProvider clock,
    ReviewedProjectResources resources, IProjectWorkAssignmentCommands assignments) {
    public async Task<ReviewedProjectDraftPlan> PreviewAsync(Guid ticket, Guid revision, CancellationToken token) {
        await using var db = await contexts.CreateDbContextAsync(token);
        return (await LoadAsync(db, ticket, revision, true, token)).Plan;
    }

    private async Task<ApprovedProject> LoadAsync(WorkbenchDbContext db, Guid ticket, Guid revision, bool matchCosts, CancellationToken token) {
        var (row, approval, manifest, matches, canAssign) = await inbox.RequireApprovedProjectAsync(db, ticket, revision, token);
        var graph = await ProjectSubmissionGraph.ReadAsync(row.Archive, token);
        var summary = ProjectSubmissionGraph.Validate(manifest, graph);
        var actor = await accounts.RequireCurrentAsync(token);
        var features = actor is SharedProjectActor.Member member
            ? await accounts.GetAccountFeaturesAsync(member.AccountId, token) : ProjectWorkspaceAccess.All;
        var block = !SharedProjectPortfolio.CanCreateProject(actor) ? "Creating a project requires the Create projects permission." :
            summary.DraftBlock ?? MissingPermission(graph, features);
        if (block is null && summary.Assignments > 0 && !approval.DraftId.HasValue) {
            if (!canAssign) {
                block = "Mapping assignees requires workspace operation and CRM / HR read and write permissions.";
            } else if (manifest.People!.Any(person => !matches.Any(match => match.Proposed.Id == person.Id))) {
                block = "An assignee has no active CRM match. Add or correct the destination person and request a new review.";
            }
        }
        var requested = graph.RequestedCosts;
        var assigned = 0;
        TransferProviderCharge[] available = [];
        string? issue = null;
        if (matchCosts && requested is not null && block is null && !approval.DraftId.HasValue) {
            var cutoff = row.IssuedUtc ?? throw new InvalidDataException("Missing ticket time.");
            var end = requested.Through < cutoff ? requested.Through : cutoff;
            if (requested.Created > end || requested.Created == default) {
                throw new InvalidDataException("Invalid matching window.");
            }
            requested = requested with { Through = end };
            IReadOnlyList<TransferProviderCharge> charges = [];
            if (!features.HasFlag(ProjectWorkspaceFeatures.ManagerSummary)) {
                issue = "Reviewing earlier charges requires Manager Summary access. Ask the administrator to review your permissions.";
            } else {
                try {
                    charges = await history.ReadAsync(row.SubmitterId, manifest.SourceId, requested, token);
                } catch (TransferTicketException error) {
                    issue = error.Message;
                }
            }
            var ids = charges.Select(item => item.InvocationId).ToArray();
            var existing = await db.Set<TransferredProjectCharge>().Where(item => ids.Contains(item.InvocationId))
                .Select(item => item.InvocationId).ToHashSetAsync(token);
            assigned = existing.Count;
            available = charges.Where(item => !existing.Contains(item.InvocationId)).OrderBy(item => item.InvocationId).ToArray();
        }
        if (actor != await accounts.RequireCurrentAsync(token)) {
            throw new UnauthorizedAccessException();
        }
        var digest = available.Length == 0 ? null : Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(available)));
        return new(row, approval, manifest, graph, available, new(approval.DraftId, block, available.Length,
            available.Sum(item => item.Tokens), available.Sum(item => item.Usd ?? 0), available.Count(item => item.Usd is null), assigned, digest,
            requested, issue, approval.MatchedRequests) {
                ImportedFiles = approval.ImportedFiles, AssignedPeople = approval.AssignedPeople?.Length ?? 0
            }, matches);
    }

    public async Task<Guid> CreateAsync(Guid ticket, Guid revision, string? confirmedDigest, CancellationToken token,
        bool copyFiles = false, IReadOnlyList<ProjectPersonChoice>? choices = null) {
        var people = choices?.ToArray() ?? [];
        await using var db = await contexts.CreateDbContextAsync(token);
        var proposal = await LoadAsync(db, ticket, revision, confirmedDigest is not null, token);
        if (proposal.Plan.DraftId is { } existing) {
            return existing;
        }
        RequirePlan(proposal, confirmedDigest, copyFiles, people);
        var prepared = await resources.PrepareAsync(proposal, token);
        await using var staged = resources.Start(ticket);
        var outcome = await portfolio.CreateAsync(ToEditor(proposal.Graph), ticket, InitializeAsync, token);
        if (outcome is ProjectDefinitionOutcome<ProjectEditorAcknowledgement>.Accepted accepted) {
            staged.Accept();
            db.ChangeTracker.Clear();
            var saved = await db.Set<SharedTransferRequest>().AsNoTracking().SingleAsync(item => item.Id == ticket, token);
            var projectId = accepted.Result.Acknowledgement.Project.ProjectId;
            if (saved.State != SharedTransferState.DraftCreated || saved.ReviewEvidence is null ||
                    JsonSerializer.Deserialize<SharedTransferApproval>(saved.ReviewEvidence)?.DraftId != projectId) {
                throw new TransferTicketException("No matching project receipt was found. Reopen the ticket to verify the result.");
            }
            return projectId;
        }
        throw new TransferTicketException(outcome is ProjectDefinitionOutcome<ProjectEditorAcknowledgement>.Rejected
            ? "The project was refused. Review the ticket, project details and permissions."
            : "The result is uncertain. Reopen the ticket to check the saved draft before retrying.");

        async Task InitializeAsync(ProjectWriteAdmission destination, CancellationToken cancellation) {
            await using var enlisted = await transactions.CreateEnlistedAsync(options, static settings => new WorkbenchDbContext(settings), cancellation);
            var latest = await LoadAsync(enlisted, ticket, revision, confirmedDigest is not null, cancellation);
            RequirePlan(latest, confirmedDigest, copyFiles, people);
            var files = await staged.WriteAsync(destination.ProjectId, prepared, cancellation);
            var keys = ProjectSubmissionGraph.Insert(enlisted, latest.Graph, destination.ProjectId, clock.GetUtcNow(), files);
            if (people.Length > 0) {
                await enlisted.SaveChangesAsync(cancellation);
                await BindPeopleAsync(destination, latest.Graph, keys, people, cancellation);
            }
            if (confirmedDigest is not null) {
                foreach (var charge in latest.Charges) {
                    enlisted.Add(new TransferredProjectCharge {
                        InvocationId = charge.InvocationId, TicketId = ticket, ProjectId = destination.ProjectId,
                        LifetimeId = destination.LifetimeId, SubmitterId = latest.Ticket.SubmitterId, ReviewerId = latest.Ticket.IssuerId,
                        SourceProfileId = latest.Manifest.SourceProfileId, SourceProjectId = latest.Manifest.SourceId,
                        SourceLifetimeId = latest.Graph.SourceLifetime, CompletedUtc = charge.CompletedUtc,
                        Tokens = charge.Tokens, Usd = charge.Usd
                    });
                }
            }
            latest.Ticket.State = SharedTransferState.DraftCreated;
            latest.Ticket.Revision = Guid.NewGuid();
            latest.Ticket.ReviewEvidence = JsonSerializer.Serialize(latest.Approval with {
                DraftId = destination.ProjectId, MatchedRequests = latest.Charges.Count,
                AssignedPeople = people, ImportedFiles = files.Count
            });
            await enlisted.SaveChangesAsync(cancellation);
        }
    }

    internal static string? MissingPermission(ProjectSubmissionDefinition graph, ProjectWorkspaceFeatures features) {
        if (graph.Nodes.Count > 0 && !features.HasFlag(ProjectWorkspaceFeatures.EditStructure)) {
            return "Importing project nodes requires Edit structure. Ask an administrator to review your permissions.";
        }
        if (graph.Attachments is { Count: > 0 } && !features.HasFlag(SharedProjectUploads.Required)) {
            return "Copying project attachments requires Files and Edit structure. Ask an administrator to review your permissions.";
        }
        if (!features.HasFlag(ProjectWorkspaceFeatures.Gantt | ProjectWorkspaceFeatures.EditSchedule) &&
                (graph.Nodes.Any(node => node.Start.HasValue || node.End.HasValue || node.Duration.HasValue) ||
                 graph.Links.Any(link => link.Kind == ProjectObjectLinkKind.DependsOn))) {
            return "Importing dates or dependencies requires Gantt and Edit schedule. Ask an administrator to review your permissions.";
        }
        return null;
    }

    internal static void RequirePlan(ApprovedProject project, string? digest, bool copyFiles, ProjectPersonChoice[] people) {
        if (project.Plan.Block is { } reason) {
            throw new TransferTicketException(reason);
        }
        if (project.Graph.Attachments is { Count: > 0 } && !copyFiles) {
            throw new TransferTicketException("Confirm the copy of all reviewed files before creating the project.");
        }
        var expected = project.Manifest.People ?? [];
        if (people.Length != expected.Length || people.DistinctBy(item => item.Source).Count() != people.Length ||
            people.DistinctBy(item => item.Target).Count() != people.Length ||
            expected.Any(person => !people.Any(item => item.Source == person.Id &&
                project.Matches.Any(match => match.Proposed.Id == person.Id && match.Destination.Id == item.Target)))) {
            throw new TransferTicketException("Choose a different reviewed destination person for each proposed assignee.");
        }
        if (digest is not null && digest != project.Plan.CostDigest) {
            throw new TransferTicketException("The matched charges changed. Reopen the ticket and review the current totals.");
        }
    }

    private async Task BindPeopleAsync(ProjectWriteAdmission destination, ProjectSubmissionDefinition graph,
        IReadOnlyDictionary<string, string> keys, ProjectPersonChoice[] people, CancellationToken token) {
        var mapping = people.ToDictionary(item => item.Source, item => item.Target);
        foreach (var task in (graph.Assignments ?? []).GroupBy(item => item.NodeKey)) {
            var key = keys[task.Key];
            var desired = task.Select(item => new ProjectPartyAssignmentUpsertRequest {
                ExpectedProjectAdmission = destination, ProjectId = destination.ProjectId, NodeKey = key,
                Role = ProjectPartyAssignmentRole.WorkItemAssignee, PartyId = mapping[item.PersonId],
                AllocationPercent = item.Allocation, IsPrimary = item.IsPrimary, Source = nameof(ReviewedProjectDrafts),
                StartsOn = item.Starts is { } start ? DateOnly.FromDateTime(start.UtcDateTime) : null,
                EndsOn = item.Ends is { } end ? DateOnly.FromDateTime(end.UtcDateTime) : null
            }).ToArray();
            var result = await assignments.StageReplaceAsync(destination.ProjectId, new ProjectNodeReference(key), desired,
                desired.Select(_ => Guid.NewGuid()).ToArray(), cancellationToken: token, expectedProjectAdmission: destination);
            if (result.IsFailure) {
                throw new TransferTicketException("The selected CRM persons or their assignment details changed. Review the assignments again.");
            }
        }
    }

    private static ProjectEditorModel ToEditor(ProjectSubmissionDefinition graph) => new() {
        Name = graph.Scalars.Name, Description = graph.Scalars.Description, Objective = graph.Scalars.Objective,
        Status = ProjectStatus.Draft, CurrentPhase = graph.Scalars.CurrentPhase, TargetDateUtc = graph.Scalars.TargetDateUtc,
        Phases = graph.Phases.Select(item => new ProjectPhaseEditorModel {
            Name = item.Name, Goal = item.Goal, Status = item.Status, StartDateUtc = item.StartDateUtc, EndDateUtc = item.EndDateUtc
        }).ToList(),
        Options = graph.Options.Select(item => new ProjectOptionEditorModel {
            Category = item.Category, OptionName = item.OptionName, Notes = item.Notes
        }).ToList()
    };
}
