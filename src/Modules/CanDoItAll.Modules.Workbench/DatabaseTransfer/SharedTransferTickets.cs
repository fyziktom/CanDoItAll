using System.Data;
using System.Data.Common;
using System.Security.Cryptography;
using System.Text.Json;
using CanDoItAll.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace CanDoItAll.Modules.Workbench;

public sealed class TransferTicketException(string message) : InvalidOperationException(message);
internal sealed record TransferTicketWithdrawal(Guid? AccountId, string UserName, DateTimeOffset WithdrawnUtc);

public sealed class SharedTransferTickets(IDbContextFactory<WorkbenchDbContext> contexts, ISharedTransferSession session, TimeProvider clock, ILogger<SharedTransferTickets> logger) {
    private const string QueueLock = "workbench:shared-transfer-inbox";
    private const int InboxArchiveLimit = 32;
    private const int RecipientArchiveLimit = 8;
    private const int InboxRecordLimit = 64;
    private const int RecipientRecordLimit = 16;

    public async Task<SharedTransferSummary> IssueAsync(string recipientName, SharedSubmissionKind kind, string name, string digest, CancellationToken token) {
        var issuer = await session.CurrentAsync(token);
        if (!issuer.CanIssue) {
            throw new UnauthorizedAccessException();
        }
        if (!Enum.IsDefined(kind) || string.IsNullOrWhiteSpace(name) || name.Length > 200 || name.Any(char.IsControl) ||
                string.IsNullOrWhiteSpace(recipientName) || recipientName.Length > 200 || digest is not { Length: 64 } || !digest.All(char.IsAsciiHexDigit)) {
            throw new ArgumentException("Enter the recipient, archive name, root type and SHA-256 of the agreed ZIP.");
        }
        var recipient = await session.ResolveRecipientAsync(recipientName.Trim(), token);
        if (recipient == issuer.AccountId) {
            throw new TransferTicketException("Choose a different account as the recipient.");
        }
        digest = digest.ToUpperInvariant();
        await using var db = await contexts.CreateDbContextAsync(token);
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, token);
        await SerializableMutationScope.AcquireRelationalScopeLocksAsync(db, [QueueLock], token);
        var now = clock.GetUtcNow();
        var requests = db.Set<SharedTransferRequest>();
        await requests.Where(row => row.ExpiresUtc <= now).ExecuteDeleteAsync(token);
        var usage = await requests
            .Select(row => new { row.SubmitterId, ReservesArchive = row.State != SharedTransferState.Withdrawn || row.Archive.Length != 0 })
            .GroupBy(row => 1)
            .Select(rows => new {
                Records = rows.Count(),
                RecipientRecords = rows.Count(row => row.SubmitterId == recipient),
                Archives = rows.Count(row => row.ReservesArchive),
                RecipientArchives = rows.Count(row => row.SubmitterId == recipient && row.ReservesArchive)
            })
            .SingleOrDefaultAsync(token);
        if (usage is { Records: >= InboxRecordLimit } or { RecipientRecords: >= RecipientRecordLimit }) {
            throw new TransferTicketException("The transfer history is full. Retry after older requests expire.");
        }
        if (usage is { Archives: >= InboxArchiveLimit } or { RecipientArchives: >= RecipientArchiveLimit }) {
            throw new TransferTicketException("The transfer inbox capacity is reserved. Withdraw an unused ticket or wait for a retained submission to expire.");
        }
        if (await requests.AnyAsync(row => row.SubmitterId == recipient && row.Digest == digest &&
                (row.State == SharedTransferState.Invited || row.State == SharedTransferState.Receiving || row.State == SharedTransferState.InReview), token)) {
            throw new TransferTicketException("An active ticket already exists for this recipient and file.");
        }
        var authority = await session.ReadTicketAuthorityAsync(recipient, issuer.AccountId, token);
        if (await session.CurrentAsync(token) != issuer) {
            throw new UnauthorizedAccessException();
        }
        var row = new SharedTransferRequest {
            Id = Guid.NewGuid(), Revision = Guid.NewGuid(), SubmitterId = recipient, IssuerId = issuer.AccountId,
            IssuerName = issuer.UserName, RecipientName = authority.RecipientName,
            RecipientRevision = authority.RecipientRevision, IssuerRevision = authority.IssuerRevision, TicketKind = kind,
            Name = name, Digest = digest, State = SharedTransferState.Invited, IssuedUtc = now, ExpiresUtc = now.AddHours(24)
        };
        requests.Add(row);
        await db.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        return SharedTransferInbox.Summary(row);
    }

    public async Task WithdrawAsync(Guid id, Guid revision, CancellationToken token) {
        var actor = await session.CurrentAsync(token);
        if (!actor.CanIssue) {
            throw new UnauthorizedAccessException();
        }
        await using var db = await contexts.CreateDbContextAsync(token);
        var now = clock.GetUtcNow();
        var evidence = JsonSerializer.Serialize(new TransferTicketWithdrawal(actor.AccountId, actor.UserName, now));
        var updated = await db.Set<SharedTransferRequest>().Where(row => row.Id == id && row.Revision == revision && row.ExpiresUtc > now &&
            row.TicketKind != null && (actor.Administrator || row.IssuerId == actor.AccountId && row.SubmitterId != actor.AccountId) &&
            (row.State == SharedTransferState.Invited || row.State == SharedTransferState.Receiving || row.State == SharedTransferState.InReview))
            .ExecuteUpdateAsync(set => set.SetProperty(row => row.State, SharedTransferState.Withdrawn)
                .SetProperty(row => row.ReviewedUtc, now).SetProperty(row => row.ReviewEvidence, evidence)
                .SetProperty(row => row.Revision, Guid.NewGuid()).SetProperty(row => row.Archive, Array.Empty<byte>()), token);
        if (updated != 1) {
            throw new TransferTicketException("The ticket is no longer available to withdraw.");
        }
    }

    public async Task<SharedTransferSummary> UploadAsync(Guid id, long length, Func<Stream> openStream, CancellationToken token) {
        ArgumentNullException.ThrowIfNull(openStream);
        var actor = await session.CurrentAsync(token);
        if (!actor.MaySubmit || actor.Administrator || actor.AccountId is not { } recipient) {
            throw new UnauthorizedAccessException();
        }
        if (length is <= 0 or > SharedSubmissionArchive.MaximumBytes) {
            throw new InvalidDataException("The archive exceeds the intake limit.");
        }
        await using var db = await contexts.CreateDbContextAsync(token);
        var row = await db.Set<SharedTransferRequest>().SingleOrDefaultAsync(row => row.Id == id && row.SubmitterId == recipient &&
            row.IssuerId != recipient && row.TicketKind != null && row.State == SharedTransferState.Invited && row.ExpiresUtc > clock.GetUtcNow(), token)
            ?? throw new UnauthorizedAccessException();
        await RequireCurrentAuthorityAsync(session, row, token);
        var reservation = Guid.NewGuid();
        var now = clock.GetUtcNow();
        var claimed = await db.Set<SharedTransferRequest>().Where(item => item.Id == id && item.Revision == row.Revision &&
            item.State == SharedTransferState.Invited && item.ExpiresUtc > now)
            .ExecuteUpdateAsync(set => set.SetProperty(item => item.State, SharedTransferState.Receiving).SetProperty(item => item.Revision, reservation), token);
        if (claimed != 1) {
            throw new InvalidOperationException("The ticket has already been claimed or withdrawn.");
        }
        try {
            var bytes = new byte[checked((int)length)];
            await using (var stream = openStream()) {
                await stream.ReadExactlyAsync(bytes, token);
                if (await stream.ReadAsync(new byte[1], token) != 0) {
                    throw new InvalidDataException("The declared archive length does not match the upload.");
                }
            }
            if (Convert.ToHexString(SHA256.HashData(bytes)) != row.Digest) {
                throw new TransferTicketException("The ZIP fingerprint does not match the ticket. Verify the original file and ask the issuer for a new ticket.");
            }
            var inventory = await SharedSubmissionArchive.InspectAsync(bytes, token);
            if (inventory.Manifest.Kind != row.TicketKind || inventory.Manifest.Name != row.Name) {
                throw new TransferTicketException("The proposal type or name differs from the ticket. Check both with the issuer and request a new ticket.");
            }
            if (await session.CurrentAsync(token) != actor) {
                throw new UnauthorizedAccessException();
            }
            await RequireCurrentAuthorityAsync(session, row, token);
            var received = clock.GetUtcNow();
            row.Archive = bytes;
            row.ReceivedUtc = received;
            row.ExpiresUtc = received.AddDays(7);
            row.Revision = Guid.NewGuid();
            row.State = SharedTransferState.InReview;
            var saved = await db.Set<SharedTransferRequest>().Where(item => item.Id == id && item.Revision == reservation &&
                item.State == SharedTransferState.Receiving && item.ExpiresUtc > received)
                .ExecuteUpdateAsync(set => set.SetProperty(item => item.State, row.State).SetProperty(item => item.Archive, bytes)
                    .SetProperty(item => item.ReceivedUtc, received).SetProperty(item => item.ExpiresUtc, row.ExpiresUtc)
                    .SetProperty(item => item.Revision, row.Revision), token);
            if (saved != 1) {
                throw new InvalidOperationException("The ticket expired or was withdrawn during upload.");
            }
            return SharedTransferInbox.Summary(row);
        } catch (Exception failure) {
            logger.LogWarning("Transfer ticket {Ticket} upload was refused ({Reason}).", id, failure.GetType().Name);
            using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            try {
                await db.Set<SharedTransferRequest>().Where(item => item.Id == id && item.Revision == reservation && item.State == SharedTransferState.Receiving)
                    .ExecuteUpdateAsync(set => set.SetProperty(item => item.State, SharedTransferState.UploadFailed)
                        .SetProperty(item => item.Revision, Guid.NewGuid()), cleanup.Token);
            } catch (Exception error) when (error is DbException or OperationCanceledException or TimeoutException) {
                logger.LogWarning("Transfer ticket {Ticket} could not be marked failed ({Reason}). The reservation remains spent.", id, error.GetType().Name);
            }
            throw;
        }
    }

    internal static async Task RequireCurrentAuthorityAsync(ISharedTransferSession session, SharedTransferRequest row, CancellationToken token) {
        var current = await session.ReadTicketAuthorityAsync(row.SubmitterId, row.IssuerId, token);
        if (!row.TicketKind.HasValue || row.RecipientRevision != current.RecipientRevision || row.IssuerRevision != current.IssuerRevision) {
            throw new UnauthorizedAccessException();
        }
    }
}
