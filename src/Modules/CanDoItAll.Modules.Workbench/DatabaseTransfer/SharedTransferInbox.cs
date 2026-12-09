using System.Data;
using System.Security.Cryptography;
using System.Text.Json;
using CanDoItAll.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CanDoItAll.Modules.Workbench;

public sealed class SharedTransferOptions {
    public const string SectionName = "WebHost:Collaboration:Transfers";
    public bool Enabled { get; init; }
    public int? LocalClamAvPort { get; init; }
    public bool EnableWorkflowDrafts { get; init; }
}

public enum SharedTransferState { InReview = 1, Approved, Rejected, CreatingDraft, DraftCreated }
public enum TransferScanVerdict { Unavailable, Clean, Threat }
public sealed record SharedTransferActor(Guid? AccountId, bool MaySubmit, bool Administrator);
public interface ISharedTransferSession {
    Task<SharedTransferActor> CurrentAsync(CancellationToken token);
}
public interface ISharedTransferScanner {
    Task<TransferScanVerdict> ScanAsync(ReadOnlyMemory<byte> archive, CancellationToken token);
}

public sealed class SharedTransferRequest {
    public Guid Id { get; init; }
    public Guid Revision { get; set; }
    public Guid SubmitterId { get; init; }
    public DateTimeOffset ReceivedUtc { get; init; }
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
        builder.HasIndex(row => new { row.SubmitterId, row.Digest }).IsUnique();
        builder.HasIndex(row => row.ExpiresUtc);
    }
}

public sealed record SharedTransferSummary(Guid Id, Guid Revision, string Name, string Digest, SharedTransferState State,
    TransferScanVerdict Scan, DateTimeOffset ExpiresUtc);
public sealed record SharedTransferPersonMatch(CanDoItAll.Modules.Projects.ProjectTransferPerson Proposed,
    CanDoItAll.Modules.Projects.ProjectTransferPerson Destination, bool DifferentOrganization);
public sealed record SharedTransferCandidate(string Key, string Name, string Revision, string? StoredDefinitionDigest, SharedTransferPersonMatch? Person = null);
public sealed record SharedWorkflowModelBinding(Guid ProviderId, string Model);
public sealed record SharedTransferApproval(Guid PreviousRevision, string ReviewedDigest, string CandidateDigest, bool KeepSeparate,
    string Reviewer, TransferScanVerdict Scan, SharedWorkflowModelBinding[]? DraftBindings = null, Guid? DraftId = null);
public sealed record SharedApprovedDefinition(Guid RequestId, Guid Revision, SharedTransferState State, SharedSubmissionManifest Manifest,
    byte[] Content, SharedTransferApproval Approval);
public interface ISharedTransferTargetCatalog {
    Task<IReadOnlyList<SharedTransferCandidate>> FindAsync(SharedSubmissionManifest manifest, CancellationToken token);
}
public sealed record SharedTransferReview(SharedTransferSummary Submission, SharedSubmissionInventory Inventory,
    IReadOnlyList<SharedTransferCandidate> Candidates, string CandidateDigest, ReviewedProjectGraph? ProjectGraph, string? ProjectGraphError);

public sealed class SharedTransferInbox(IDbContextFactory<WorkbenchDbContext> contexts, ISharedTransferSession session, ISharedTransferScanner scanner,
    ISharedTransferTargetCatalog catalog, TimeProvider clock) {
    private const string QueueLock = "workbench:shared-transfer-inbox";
    private const int MaximumRequests = 32;

    public async Task<IReadOnlyList<SharedTransferSummary>> ListAsync(CancellationToken token) {
        var actor = await session.CurrentAsync(token);
        if (!actor.Administrator && (!actor.MaySubmit || actor.AccountId is null)) {
            throw new UnauthorizedAccessException();
        }
        var now = clock.GetUtcNow();
        await using var db = await contexts.CreateDbContextAsync(token);
        return await db.Set<SharedTransferRequest>().AsNoTracking()
            .Where(row => (row.ExpiresUtc > now || row.State == SharedTransferState.CreatingDraft) && (actor.Administrator || row.SubmitterId == actor.AccountId))
            .OrderByDescending(row => row.ReceivedUtc)
            .Select(row => new SharedTransferSummary(row.Id, row.Revision, row.Name, row.Digest, row.State, row.Scan, row.ExpiresUtc))
            .ToListAsync(token);
    }

    public async Task<SharedTransferSummary> SubmitAsync(byte[] archive, CancellationToken token) {
        var actor = await session.CurrentAsync(token);
        if (!actor.MaySubmit || actor.AccountId is not { } submitter || actor.Administrator) {
            throw new UnauthorizedAccessException();
        }
        var inventory = await SharedSubmissionArchive.InspectAsync(archive, token);
        var now = clock.GetUtcNow();
        await using var db = await contexts.CreateDbContextAsync(token);
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, token);
        await SerializableMutationScope.AcquireRelationalScopeLocksAsync(db, [QueueLock], token);
        if (actor != await session.CurrentAsync(token)) {
            throw new UnauthorizedAccessException();
        }
        var requests = db.Set<SharedTransferRequest>();
        await requests.Where(row => row.ExpiresUtc <= now && row.State != SharedTransferState.CreatingDraft).ExecuteDeleteAsync(token);
        var previous = await requests.AsNoTracking().Where(row => row.SubmitterId == submitter && row.Digest == inventory.Digest)
            .Select(row => new SharedTransferSummary(row.Id, row.Revision, row.Name, row.Digest, row.State, row.Scan, row.ExpiresUtc))
            .SingleOrDefaultAsync(token);
        if (previous is not null) {
            await transaction.CommitAsync(token);
            return previous;
        }
        if (await requests.CountAsync(token) >= MaximumRequests || await requests.CountAsync(row => row.SubmitterId == submitter, token) >= 8) {
            throw new InvalidOperationException("The transfer inbox quota has been reached.");
        }
        var row = new SharedTransferRequest { Id = Guid.NewGuid(), Revision = Guid.NewGuid(), Name = inventory.Manifest.Name,
            Digest = inventory.Digest, Archive = archive, SubmitterId = submitter, State = SharedTransferState.InReview,
            ReceivedUtc = now, ExpiresUtc = now.AddDays(7) };
        requests.Add(row);
        await db.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        return Summary(row);
    }

    public async Task<SharedTransferReview> OpenAsync(Guid id, CancellationToken token) {
        await RequireReviewerAsync(token);
        await using var db = await contexts.CreateDbContextAsync(token);
        var row = await FindAsync(db, id, token);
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
        await RequireReviewerAsync(token);
        return new(Summary(row), inventory, candidates, CandidateDigest(candidates), graph, graphError);
    }

    public async Task<SharedTransferSummary> DecideAsync(Guid id, Guid revision, string digest, string candidateDigest,
        bool approve, bool keepSeparate, CancellationToken token) {
        await RequireReviewerAsync(token);
        await using var db = await contexts.CreateDbContextAsync(token);
        var row = await FindAsync(db, id, token);
        if (row.Revision != revision || row.Digest != digest || row.State != SharedTransferState.InReview) {
            throw new InvalidOperationException("Refresh the submission before recording a decision.");
        }
        if (Convert.ToHexString(SHA256.HashData(row.Archive)) != row.Digest) {
            throw new InvalidDataException("The quarantined content no longer matches the submission.");
        }
        if (approve) {
            var inventory = await SharedSubmissionArchive.InspectAsync(row.Archive, token);
            var candidates = await catalog.FindAsync(inventory.Manifest, token);
            if (candidates.Count > 100 || CandidateDigest(candidates) != candidateDigest || candidates.Count > 0 && !keepSeparate) {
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
        var reviewer = await RequireReviewerAsync(token);
        if (reviewer.AccountId == row.SubmitterId || row.ExpiresUtc <= clock.GetUtcNow()) {
            throw new UnauthorizedAccessException();
        }
        row.Revision = Guid.NewGuid();
        if (!approve || row.Scan != TransferScanVerdict.Unavailable) {
            row.State = approve && row.Scan == TransferScanVerdict.Clean ? SharedTransferState.Approved : SharedTransferState.Rejected;
            row.ReviewedUtc = clock.GetUtcNow();
            row.ReviewEvidence = JsonSerializer.Serialize(new SharedTransferApproval(revision, digest, candidateDigest, keepSeparate,
                "workspace-administrator", row.Scan));
        }
        await db.SaveChangesAsync(token);
        return Summary(row);
    }

    public async Task<SharedApprovedDefinition> ReadApprovedWorkflowAsync(Guid id, string path, CancellationToken token) {
        await RequireReviewerAsync(token);
        await using var db = await contexts.CreateDbContextAsync(token);
        var row = await FindAsync(db, id, token);
        if (row.State is not (SharedTransferState.Approved or SharedTransferState.CreatingDraft or SharedTransferState.DraftCreated)) {
            throw new InvalidOperationException("Approval is required to create a draft.");
        }
        var approval = ReadApproval(row);
        var inventory = await SharedSubmissionArchive.InspectAsync(row.Archive, token);
        if (inventory.Manifest.Kind != SharedSubmissionKind.Workflow || inventory.Files.Count != 1 || inventory.Files[0].Path != path ||
                inventory.Digest != row.Digest || approval.ReviewedDigest != row.Digest || approval.Scan != TransferScanVerdict.Clean) {
            throw new InvalidDataException("This approved archive does not contain one portable workflow definition.");
        }
        var content = await SharedSubmissionArchive.ReadReviewedEntryAsync(row.Archive, path, token);
        await RequireReviewerAsync(token);
        return new(id, row.Revision, row.State, inventory.Manifest, content, approval);
    }

    public async Task<Guid> ReserveWorkflowDraftAsync(SharedApprovedDefinition candidate, SharedWorkflowModelBinding[] choices, CancellationToken token) {
        await RequireReviewerAsync(token);
        await using var db = await contexts.CreateDbContextAsync(token);
        var row = await FindAsync(db, candidate.RequestId, token);
        var approval = ReadApproval(row);
        if (row.Revision != candidate.Revision || row.Digest != approval.ReviewedDigest || row.Scan != TransferScanVerdict.Clean) {
            throw new InvalidOperationException("The reviewed proposal changed.");
        }
        if (row.State == SharedTransferState.CreatingDraft && approval.DraftBindings is { } saved && saved.SequenceEqual(choices)) {
            return row.Revision;
        }
        if (row.State != SharedTransferState.Approved ||
                CandidateDigest(await catalog.FindAsync(candidate.Manifest, token)) != approval.CandidateDigest) {
            throw new InvalidOperationException("The destination catalog or approval changed. Review the current candidates.");
        }
        row.State = SharedTransferState.CreatingDraft;
        row.Revision = Guid.NewGuid();
        row.ReviewEvidence = JsonSerializer.Serialize(approval with { DraftBindings = choices });
        await db.SaveChangesAsync(token);
        return row.Revision;
    }

    public async Task RequireReservedWorkflowAsync(Guid id, Guid revision, CancellationToken token) {
        await RequireReviewerAsync(token);
        await using var db = await contexts.CreateDbContextAsync(token);
        if (!await db.Set<SharedTransferRequest>().AnyAsync(row => row.Id == id && row.State == SharedTransferState.CreatingDraft && row.Revision == revision, token)) {
            throw new InvalidOperationException("The workflow draft reservation is no longer current.");
        }
    }

    public async Task CompleteWorkflowDraftAsync(Guid id, Guid reservedRevision, Guid draftId, CancellationToken token) {
        await RequireReviewerAsync(token);
        await using var db = await contexts.CreateDbContextAsync(token);
        var row = await FindAsync(db, id, token);
        var approval = ReadApproval(row);
        if (row.State == SharedTransferState.DraftCreated && approval.DraftId == draftId) {
            return;
        }
        if (row.State != SharedTransferState.CreatingDraft || row.Revision != reservedRevision || draftId == Guid.Empty) {
            throw new InvalidOperationException("The stored workflow draft receipt does not match the reservation.");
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

    private async Task<SharedTransferRequest> FindAsync(WorkbenchDbContext db, Guid id, CancellationToken token) =>
        await db.Set<SharedTransferRequest>().SingleOrDefaultAsync(row => row.Id == id && (row.ExpiresUtc > clock.GetUtcNow() || row.State == SharedTransferState.CreatingDraft), token)
        ?? throw new KeyNotFoundException("The transfer request is unavailable.");

    private async Task<SharedTransferActor> RequireReviewerAsync(CancellationToken token) {
        var actor = await session.CurrentAsync(token);
        return actor.Administrator ? actor : throw new UnauthorizedAccessException();
    }

    private static SharedTransferSummary Summary(SharedTransferRequest row) =>
        new(row.Id, row.Revision, row.Name, row.Digest, row.State, row.Scan, row.ExpiresUtc);
}
