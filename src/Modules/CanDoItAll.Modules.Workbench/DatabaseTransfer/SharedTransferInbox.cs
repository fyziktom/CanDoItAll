using System.Security.Cryptography;
using System.Text.Json;
using CanDoItAll.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.Extensions.Configuration;

namespace CanDoItAll.Modules.Workbench;

public sealed class SharedTransferOptions {
    public const string SectionName = "WebHost:Collaboration:Transfers";
    public bool Enabled { get; init; }
    public int? LocalClamAvPort { get; init; }
    public bool EnableWorkflowDrafts { get; init; }
    public bool EnableTemplateDrafts { get; init; }
    public Uri? DestinationOrigin { get; init; }

    public const string DedicatedCredentialsSection = SectionName + ":DedicatedProviderCredentials";
    private readonly Dictionary<Guid, Guid> dedicatedAccounts = [];

    public bool HasDedicatedCredential(Guid credential, Guid account)
        => dedicatedAccounts.TryGetValue(credential, out var owner) && owner == account;

    public void BindDedicatedAccounts(IConfiguration configuration) {
        var section = configuration.GetSection(DedicatedCredentialsSection);
        if (section.Value is not null) {
            throw new InvalidOperationException($"{section.Path} must map credential IDs to account IDs.");
        }
        foreach (var entry in section.GetChildren()) {
            if ((!Guid.TryParseExact(entry.Key, "N", out var credential) && !Guid.TryParseExact(entry.Key, "D", out credential)) ||
                    credential == Guid.Empty || !Guid.TryParse(entry.Value, out var owner) || owner == Guid.Empty ||
                    entry.GetChildren().Any() || !dedicatedAccounts.TryAdd(credential, owner)) {
                throw new InvalidOperationException($"{section.Path} requires unique credential IDs and non-empty account IDs.");
            }
        }
    }

    public bool HasValidDestination() => DestinationOrigin is null || DestinationOrigin is { IsAbsoluteUri: true } origin &&
        origin.Scheme == Uri.UriSchemeHttps && origin.Host.Length > 0 && origin.AbsolutePath == "/" &&
        origin.UserInfo.Length == 0 && origin.Query.Length == 0 && origin.Fragment.Length == 0;
}

public enum SharedTransferState { InReview = 1, Approved, Rejected, CreatingDraft, DraftCreated, Invited, Receiving, Withdrawn, UploadFailed, LegacyClosed }
public enum TransferScanVerdict { Unavailable, Clean, Threat }
public sealed record SharedTransferActor(Guid? AccountId, bool MaySubmit, bool MayManage, bool Administrator, string UserName) {
    public bool CanAssignPeople { get; init; } = Administrator;
    public bool CanIssue => Administrator || MayManage && AccountId.HasValue;
    public bool CanReview(Guid? issuer, Guid recipient) => CanIssue && AccountId == issuer && AccountId != recipient;
}
public sealed record TransferTicketAuthority(Guid RecipientId, long RecipientRevision, long? IssuerRevision, string RecipientName);
public interface ISharedTransferSession {
    Task<SharedTransferActor> CurrentAsync(CancellationToken token);
    Task<Guid> ResolveRecipientAsync(string userName, CancellationToken token);
    Task<TransferTicketAuthority> ReadTicketAuthorityAsync(Guid recipientId, Guid? issuerId, CancellationToken token);
}
public interface ISharedTransferScanner {
    Task<TransferScanVerdict> ScanAsync(ReadOnlyMemory<byte> archive, CancellationToken token);
}

public sealed class SharedTransferRequest {
    public Guid Id { get; init; }
    public Guid Revision { get; set; }
    public Guid SubmitterId { get; init; }
    public SharedSubmissionKind? TicketKind { get; init; }
    public Guid? IssuerId { get; init; }
    public string? IssuerName { get; init; }
    public string? RecipientName { get; init; }
    public long? IssuerRevision { get; init; }
    public long? RecipientRevision { get; init; }
    public DateTimeOffset? IssuedUtc { get; init; }
    public DateTimeOffset? ReceivedUtc { get; set; }
    public DateTimeOffset ExpiresUtc { get; set; }
    public string Name { get; init; } = string.Empty;
    public string Digest { get; init; } = string.Empty;
    public byte[] Archive { get; set; } = [];
    public SharedTransferState State { get; set; }
    public DateTimeOffset? ReviewedUtc { get; set; }
    public string? ReviewEvidence { get; set; }
    public TransferScanVerdict Scan { get; set; }
}

internal sealed class SharedTransferRequestConfiguration : IEntityTypeConfiguration<SharedTransferRequest> {
    public void Configure(EntityTypeBuilder<SharedTransferRequest> builder) {
        builder.ToTable("Workbench_SharedTransferInbox");
        builder.HasKey(row => row.Id);
        builder.Property(row => row.Revision).IsConcurrencyToken();
        builder.Property(row => row.Digest).HasMaxLength(64);
        builder.Property(row => row.Name).HasMaxLength(200);
        builder.Property(row => row.IssuerName).HasMaxLength(200);
        builder.Property(row => row.RecipientName).HasMaxLength(200);
        builder.HasIndex(row => new { row.SubmitterId, row.Digest });
        builder.HasIndex(row => row.ExpiresUtc);
    }
}

public sealed record SharedTransferSummary(Guid Id, Guid Revision, string Name, string Digest, SharedTransferState State,
    TransferScanVerdict Scan, DateTimeOffset ExpiresUtc, SharedSubmissionKind? TicketKind, Guid? IssuerId, Guid RecipientId, string? IssuerName, string? RecipientName) {
    public bool CanUpload(SharedTransferActor actor) =>
        State == SharedTransferState.Invited && actor.MaySubmit && actor.AccountId == RecipientId;
    public bool CanReview(SharedTransferActor actor) => TicketKind.HasValue && actor.CanReview(IssuerId, RecipientId) &&
        State is SharedTransferState.InReview or SharedTransferState.Approved or SharedTransferState.Rejected or SharedTransferState.CreatingDraft or SharedTransferState.DraftCreated;
    public bool CanWithdraw(SharedTransferActor actor) => TicketKind.HasValue && (actor.Administrator || actor.CanReview(IssuerId, RecipientId)) &&
        State is SharedTransferState.Invited or SharedTransferState.Receiving or SharedTransferState.InReview;
}
public sealed record SharedTransferPersonMatch(CanDoItAll.Modules.Projects.ProjectTransferPerson Proposed,
    CanDoItAll.Modules.Projects.ProjectTransferPerson Destination, bool DifferentOrganization);
public sealed record SharedTransferCandidate(string Key, string Name, string Revision, string? StoredDefinitionDigest, SharedTransferPersonMatch? Person = null);
public sealed record SharedWorkflowModelBinding(Guid ProviderId, string Model);
public sealed record SharedTransferApproval(Guid PreviousRevision, string ReviewedDigest, string CandidateDigest, bool KeepSeparate,
    string Reviewer, TransferScanVerdict Scan, SharedWorkflowModelBinding[]? DraftBindings = null, Guid? DraftId = null,
    int MatchedRequests = 0, ProjectPersonChoice[]? AssignedPeople = null, int ImportedFiles = 0);
public sealed record SharedApprovedDefinition(Guid RequestId, Guid Revision, SharedTransferState State, SharedSubmissionManifest Manifest,
    byte[] Content, SharedTransferApproval Approval);
public interface ISharedTransferTargetCatalog {
    Task<IReadOnlyList<SharedTransferCandidate>> FindAsync(SharedSubmissionManifest manifest, CancellationToken token);
}
public sealed record SharedTransferReview(SharedTransferSummary Submission, SharedSubmissionInventory Inventory,
    IReadOnlyList<SharedTransferCandidate> Candidates, string CandidateDigest, ReviewedProjectGraph? ProjectGraph, string? ProjectGraphError);

public sealed partial class SharedTransferInbox(IDbContextFactory<WorkbenchDbContext> contexts, ISharedTransferSession session, ISharedTransferScanner scanner,
    ISharedTransferTargetCatalog catalog, TimeProvider clock) {

    public async Task<IReadOnlyList<SharedTransferSummary>> ListAsync(CancellationToken token) {
        var actor = await session.CurrentAsync(token);
        if (!actor.CanIssue && (!actor.MaySubmit || actor.AccountId is null)) {
            throw new UnauthorizedAccessException();
        }
        var now = clock.GetUtcNow();
        await using var db = await contexts.CreateDbContextAsync(token);
        return await db.Set<SharedTransferRequest>().AsNoTracking()
            .Where(row => row.ExpiresUtc > now && (actor.Administrator || actor.MaySubmit && row.SubmitterId == actor.AccountId || actor.MayManage && row.IssuerId == actor.AccountId))
            .OrderByDescending(row => row.IssuedUtc ?? row.ReceivedUtc)
            .Select(row => new SharedTransferSummary(row.Id, row.Revision, row.Name, row.Digest, row.State, row.Scan, row.ExpiresUtc, row.TicketKind, row.IssuerId, row.SubmitterId, row.IssuerName, row.RecipientName))
            .ToListAsync(token);
    }

    public async Task<SharedTransferReview> OpenAsync(Guid id, CancellationToken token) {
        await using var db = await contexts.CreateDbContextAsync(token);
        var row = await FindReviewedAsync(db, id, token);
        var inventory = await SharedSubmissionArchive.InspectAsync(row.Archive, token);
        if (row.Digest != inventory.Digest) {
            throw new InvalidDataException("The quarantined content no longer matches the submission.");
        }
        ReviewedProjectGraph? graph = null;
        string? graphError = null;
        if (inventory.Manifest.Kind == SharedSubmissionKind.Project) {
            try {
                graph = await ProjectSubmissionGraph.InspectAsync(row.Archive, inventory.Manifest, token);
            } catch (InvalidDataException error) {
                graphError = error.Message;
            }
        }
        var candidates = await catalog.FindAsync(inventory.Manifest, token);
        await RequireReviewerAsync(row, token);
        return new(Summary(row), inventory, candidates, CandidateDigest(candidates), graph, graphError);
    }

    public async Task<SharedTransferSummary> DecideAsync(Guid id, Guid revision, string digest, string candidateDigest,
        bool approve, bool keepSeparate, CancellationToken token) {
        await using var db = await contexts.CreateDbContextAsync(token);
        var row = await FindReviewedAsync(db, id, token);
        if (row.Revision != revision || row.Digest != digest || row.State != SharedTransferState.InReview) {
            throw new InvalidOperationException("Refresh the submission before recording a decision.");
        }
        if (Convert.ToHexString(SHA256.HashData(row.Archive)) != row.Digest) {
            throw new InvalidDataException("The quarantined content no longer matches the submission.");
        }
        if (approve) {
            var inventory = await SharedSubmissionArchive.InspectAsync(row.Archive, token);
            var candidates = await catalog.FindAsync(inventory.Manifest, token);
            if (candidates.Count > 100 || CandidateDigest(candidates) != candidateDigest || candidates.Any(candidate => candidate.Person is null) && !keepSeparate) {
                throw new InvalidOperationException("Review the current destination candidates and resolve the name conflict.");
            }
            row.Scan = await scanner.ScanAsync(row.Archive, token);
            if (row.Scan == TransferScanVerdict.Clean && inventory.Manifest.Kind == SharedSubmissionKind.Project) {
                await ProjectSubmissionGraph.InspectAsync(row.Archive, inventory.Manifest, token);
            }
            if (CandidateDigest(await catalog.FindAsync(inventory.Manifest, token)) != candidateDigest) {
                throw new InvalidOperationException("Destination candidates changed during scanning.");
            }
        }
        var reviewer = await RequireReviewerAsync(row, token);
        if (reviewer.AccountId == row.SubmitterId || row.ExpiresUtc <= clock.GetUtcNow()) {
            throw new UnauthorizedAccessException();
        }
        row.Revision = Guid.NewGuid();
        if (!approve || row.Scan != TransferScanVerdict.Unavailable) {
            row.State = approve && row.Scan == TransferScanVerdict.Clean ? SharedTransferState.Approved : SharedTransferState.Rejected;
            row.ReviewedUtc = clock.GetUtcNow();
            row.ReviewEvidence = JsonSerializer.Serialize(new SharedTransferApproval(revision, digest, candidateDigest, keepSeparate,
                reviewer.AccountId?.ToString("D") ?? "workspace-administrator", row.Scan));
        }
        await db.SaveChangesAsync(token);
        return Summary(row);
    }

    public async Task<SharedApprovedDefinition> ReadApprovedDefinitionAsync(Guid id, SharedSubmissionKind kind, string path, CancellationToken token) {
        await using var db = await contexts.CreateDbContextAsync(token);
        var row = await FindReviewedAsync(db, id, token);
        if (row.State is not (SharedTransferState.Approved or SharedTransferState.CreatingDraft or SharedTransferState.DraftCreated)) {
            throw new InvalidOperationException("Approval is required to create a draft.");
        }
        var approval = ReadApproval(row);
        var inventory = await SharedSubmissionArchive.InspectAsync(row.Archive, token);
        if (kind == SharedSubmissionKind.Project || row.TicketKind != kind || inventory.Manifest.Kind != kind || inventory.Files.Count != 1 || inventory.Files[0].Path != path ||
                inventory.Digest != row.Digest || approval.ReviewedDigest != row.Digest || approval.Scan != TransferScanVerdict.Clean) {
            throw new InvalidDataException("This approved archive does not contain one portable workflow definition.");
        }
        var content = await SharedSubmissionArchive.ReadReviewedEntryAsync(row.Archive, path, token);
        await RequireReviewerAsync(row, token);
        return new(id, row.Revision, row.State, inventory.Manifest, content, approval);
    }

    public async Task<Guid> ReserveDefinitionDraftAsync(SharedApprovedDefinition candidate, SharedWorkflowModelBinding[] choices, CancellationToken token) {
        await using var db = await contexts.CreateDbContextAsync(token);
        var row = await FindReviewedAsync(db, candidate.RequestId, token);
        var approval = ReadApproval(row);
        if (row.Revision != candidate.Revision || row.Digest != approval.ReviewedDigest || row.Scan != TransferScanVerdict.Clean ||
                row.TicketKind is null or SharedSubmissionKind.Project || row.TicketKind != candidate.Manifest.Kind) {
            throw new InvalidOperationException("The reviewed proposal changed.");
        }
        if (row.State == SharedTransferState.CreatingDraft && approval.DraftBindings is { } saved && saved.SequenceEqual(choices)) {
            return row.Revision;
        }
        if (row.State != SharedTransferState.Approved ||
                CandidateDigest(await catalog.FindAsync(candidate.Manifest, token)) != approval.CandidateDigest) {
            throw new InvalidOperationException("The destination catalog or approval changed. Review the current candidates.");
        }
        await RequireReviewerAsync(row, token);
        row.State = SharedTransferState.CreatingDraft;
        row.ExpiresUtc = clock.GetUtcNow().AddDays(7);
        row.Revision = Guid.NewGuid();
        row.ReviewEvidence = JsonSerializer.Serialize(approval with { DraftBindings = choices });
        await db.SaveChangesAsync(token);
        return row.Revision;
    }

    public async Task RequireReservedDefinitionAsync(Guid id, Guid revision, CancellationToken token) {
        await using var db = await contexts.CreateDbContextAsync(token);
        var row = await FindReviewedAsync(db, id, token);
        if (row.State != SharedTransferState.CreatingDraft || row.Revision != revision) {
            throw new InvalidOperationException("The workflow draft reservation is no longer current.");
        }
    }

    public async Task CompleteDefinitionDraftAsync(Guid id, Guid reservedRevision, Guid draftId, CancellationToken token) {
        await using var db = await contexts.CreateDbContextAsync(token);
        var row = await FindReviewedAsync(db, id, token);
        var approval = ReadApproval(row);
        if (row.State == SharedTransferState.DraftCreated && approval.DraftId == draftId) {
            return;
        }
        if (row.State != SharedTransferState.CreatingDraft || row.Revision != reservedRevision || draftId == Guid.Empty) {
            throw new InvalidOperationException("The stored draft receipt does not match the reservation.");
        }
        row.State = SharedTransferState.DraftCreated;
        row.Revision = Guid.NewGuid();
        row.ExpiresUtc = clock.GetUtcNow().AddDays(7);
        row.ReviewEvidence = JsonSerializer.Serialize(approval with { DraftId = draftId });
        await db.SaveChangesAsync(token);
    }

    private static SharedTransferApproval ReadApproval(SharedTransferRequest row) =>
        JsonSerializer.Deserialize<SharedTransferApproval>(row.ReviewEvidence ?? throw new InvalidDataException("The transfer approval is missing."))
        ?? throw new InvalidDataException("The transfer approval is invalid.");

    private static string CandidateDigest(IReadOnlyList<SharedTransferCandidate> candidates) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(candidates)));

    private async Task<SharedTransferRequest> FindReviewedAsync(WorkbenchDbContext db, Guid id, CancellationToken token) {
        var actor = await session.CurrentAsync(token);
        if (!actor.CanIssue) {
            throw new UnauthorizedAccessException();
        }
        var row = await db.Set<SharedTransferRequest>().SingleOrDefaultAsync(row => row.Id == id && row.TicketKind != null &&
            row.IssuerId == actor.AccountId && row.SubmitterId != actor.AccountId &&
            row.ExpiresUtc > clock.GetUtcNow(), token);
        if (row is null || !Summary(row).CanReview(actor)) {
            throw new UnauthorizedAccessException();
        }
        await RequireReviewerAsync(row, token);
        return row;
    }

    private async Task<SharedTransferActor> RequireReviewerAsync(SharedTransferRequest row, CancellationToken token) {
        var actor = await session.CurrentAsync(token);
        if (!actor.CanReview(row.IssuerId, row.SubmitterId)) {
            throw new UnauthorizedAccessException();
        }
        await SharedTransferTickets.RequireCurrentAuthorityAsync(session, row, token);
        return actor;
    }

    internal static SharedTransferSummary Summary(SharedTransferRequest row) =>
        new(row.Id, row.Revision, row.Name, row.Digest, row.State, row.Scan, row.ExpiresUtc, row.TicketKind, row.IssuerId, row.SubmitterId, row.IssuerName, row.RecipientName);
}
