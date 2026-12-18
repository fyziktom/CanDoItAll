using System.Security.Cryptography;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace CanDoItAll.Tests.Integration;

public sealed class SharedTransferTicketTests : IAsyncLifetime {
    private const string Name = "Quarterly review";
    private readonly PostgresTestDatabaseLease lease = PostgresTestDatabaseLease.Create("transfer-tickets");
    private readonly TicketClock clock = new();
    private readonly AccountDirectory accounts = new();
    private TicketFactory factory = null!;
    private byte[] archive = [];

    public async Task InitializeAsync() {
        factory = new(new DbContextOptionsBuilder<WorkbenchDbContext>().UseNpgsql(lease.ConnectionString).Options);
        await using var db = factory.CreateDbContext();
        await db.Database.EnsureCreatedAsync();
        archive = await SharedSubmissionArchive.CreateAsync(SharedSubmissionKind.Workflow, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            Name, [new("definition.json", "{}"u8.ToArray())], default);
    }

    public Task DisposeAsync() => lease.DisposeAsync().AsTask();

    [Fact]
    public async Task Only_named_account_can_claim_a_live_ticket_and_only_its_issuer_can_review() {
        var hash = Convert.ToHexString(SHA256.HashData(archive));
        var authorTickets = Tickets(accounts.Author);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => authorTickets.IssueAsync("author", SharedSubmissionKind.Workflow, Name, hash, default));
        await Assert.ThrowsAsync<TransferTicketException>(() => Tickets(accounts.Manager).IssueAsync("manager", SharedSubmissionKind.Workflow, Name, hash, default));
        var ticket = await IssueAsync();
        await Assert.ThrowsAsync<InvalidDataException>(() => authorTickets.UploadAsync(ticket.Id, SharedSubmissionArchive.MaximumBytes + 1L,
            () => throw new InvalidOperationException("The rejected file stream was opened."), default));
        await Assert.ThrowsAsync<TransferTicketException>(IssueAsync);
        await MustNotOpenAsync(authorTickets, Guid.NewGuid());
        await MustNotOpenAsync(Tickets(accounts.OtherManager), ticket.Id);
        Assert.Empty(await Inbox(accounts.OtherManager).ListAsync(default));
        var adminInbox = Inbox(accounts.Admin);
        Assert.Single(await adminInbox.ListAsync(default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => adminInbox.OpenAsync(ticket.Id, default));

        var received = await authorTickets.UploadAsync(ticket.Id, archive.Length, () => new MemoryStream(archive), default);
        Assert.Equal(SharedTransferState.InReview, received.State);
        await MustNotOpenAsync(authorTickets, ticket.Id);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Inbox(accounts.Author).OpenAsync(ticket.Id, default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Inbox(accounts.Author with { MayManage = true }).OpenAsync(ticket.Id, default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Inbox(accounts.OtherManager).DecideAsync(ticket.Id, received.Revision, hash, "", true, false, default));
        var inbox = Inbox(accounts.Manager);
        var review = await inbox.OpenAsync(ticket.Id, default);
        await Assert.ThrowsAsync<InvalidOperationException>(() => inbox.DecideAsync(ticket.Id, ticket.Revision, hash, review.CandidateDigest, true, false, default));
        var unavailable = await inbox.DecideAsync(ticket.Id, received.Revision, hash, review.CandidateDigest, true, false, default);
        Assert.Equal(SharedTransferState.InReview, unavailable.State);
        Assert.Equal(TransferScanVerdict.Unavailable, unavailable.Scan);
        accounts.ManagerRevision++;
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => inbox.DecideAsync(ticket.Id, unavailable.Revision, hash, review.CandidateDigest, false, false, default));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Expired_or_withdrawn_tickets_leave_the_input_unopened(bool withdraw) {
        var ticket = await IssueAsync();
        if (withdraw) {
            await Tickets(accounts.Admin).WithdrawAsync(ticket.Id, ticket.Revision, default);
        } else {
            clock.Advance(TimeSpan.FromHours(24));
        }
        await MustNotOpenAsync(Tickets(accounts.Author), ticket.Id);
        Assert.Empty((await StoredAsync(ticket.Id)).Archive);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_change_of_issuer_or_recipient_authority_invalidates_an_outstanding_ticket(bool issuer) {
        var ticket = await IssueAsync();
        if (issuer) {
            accounts.ManagerRevision++;
        } else {
            accounts.AuthorRevision++;
        }
        await MustNotOpenAsync(Tickets(accounts.Author), ticket.Id);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_different_file_or_manifest_consumes_the_invitation_without_retaining_bytes(bool wrongFile) {
        var ticket = await IssueAsync(wrongFile ? Name : "Other agenda");
        var bytes = wrongFile ? "ordinary text"u8.ToArray() : archive;
        var tickets = Tickets(accounts.Author);
        var reason = await Assert.ThrowsAsync<TransferTicketException>(() => tickets.UploadAsync(ticket.Id, bytes.Length, () => new MemoryStream(bytes), default));
        Assert.Contains(wrongFile ? "fingerprint" : "type or name", reason.Message, StringComparison.Ordinal);
        Assert.Contains("new ticket", reason.Message, StringComparison.Ordinal);
        await MustNotOpenAsync(tickets, ticket.Id);
        var row = await StoredAsync(ticket.Id);
        Assert.Equal(SharedTransferState.UploadFailed, row.State);
        Assert.Empty(row.Archive);
        Assert.Null(row.ReceivedUtc);
        Assert.NotEqual(ticket.Id, (await IssueAsync()).Id);
    }

    public enum DuringRead { Complete, Withdraw, Expire, RevokeRecipient, Disconnect }

    [Theory]
    [InlineData(DuringRead.Complete)]
    [InlineData(DuringRead.Withdraw)]
    [InlineData(DuringRead.Expire)]
    [InlineData(DuringRead.RevokeRecipient)]
    [InlineData(DuringRead.Disconnect)]
    public async Task Only_one_stream_opens_and_the_reservation_must_still_be_valid_at_commit(DuringRead change) {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        using var upload = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
        var ticket = await IssueAsync();
        var tickets = Tickets(accounts.Author);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reading = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = tickets.UploadAsync(ticket.Id, archive.Length, () => new SuspendedRead(archive, reading, gate.Task), upload.Token);
        try {
            await reading.Task.WaitAsync(timeout.Token);
            await MustNotOpenAsync(tickets, ticket.Id);
            switch (change) {
                case DuringRead.Withdraw:
                    var pending = await StoredAsync(ticket.Id);
                    await Tickets(accounts.Manager).WithdrawAsync(ticket.Id, pending.Revision, timeout.Token);
                    break;
                case DuringRead.Expire:
                    clock.Advance(TimeSpan.FromHours(24));
                    break;
                case DuringRead.RevokeRecipient:
                    accounts.AuthorRevision++;
                    break;
                case DuringRead.Disconnect:
                    await upload.CancelAsync();
                    break;
            }
        } finally {
            gate.TrySetResult();
        }
        if (change == DuringRead.Complete) {
            Assert.Equal(SharedTransferState.InReview, (await first).State);
            Assert.Equal(archive, (await StoredAsync(ticket.Id)).Archive);
            return;
        }
        if (change == DuringRead.RevokeRecipient) {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => first);
        } else if (change == DuringRead.Disconnect) {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        } else {
            await Assert.ThrowsAsync<InvalidOperationException>(() => first);
        }
        var stored = await StoredAsync(ticket.Id);
        Assert.Empty(stored.Archive);
        Assert.Equal(change == DuringRead.Withdraw ? SharedTransferState.Withdrawn : SharedTransferState.UploadFailed, stored.State);
    }

    [Fact]
    public async Task Unused_tickets_count_towards_the_recipient_quota_until_expiry() {
        var issuer = Tickets(accounts.Manager);
        for (byte i = 0; i < 8; i++) {
            var hash = Convert.ToHexString(SHA256.HashData(new[] { i }));
            await issuer.IssueAsync("author", SharedSubmissionKind.Workflow, Name, hash, default);
        }
        await Assert.ThrowsAsync<TransferTicketException>(IssueAsync);
        clock.Advance(TimeSpan.FromHours(24));
        Assert.Equal(SharedTransferState.Invited, (await IssueAsync()).State);
        Assert.Single(await Inbox(accounts.Author).ListAsync(default));
    }

    [Fact]
    public async Task A_withdrawal_releases_one_reservation_and_keeps_the_old_ticket_spent() {
        var issuer = Tickets(accounts.Manager);
        var original = await IssueAsync();
        foreach (var number in Enumerable.Range(1, 7)) {
            var digest = Convert.ToHexString(SHA256.HashData(new[] { (byte)number }));
            await issuer.IssueAsync("author", SharedSubmissionKind.Workflow, Name, digest, default);
        }
        var anotherDigest = Convert.ToHexString(SHA256.HashData("another proposal"u8));
        Task IssueAnotherAsync() => issuer.IssueAsync("author", SharedSubmissionKind.Workflow, Name, anotherDigest, default);
        await Assert.ThrowsAsync<TransferTicketException>(IssueAnotherAsync);

        await issuer.WithdrawAsync(original.Id, original.Revision, default);
        var replacement = await IssueAsync();
        Assert.NotEqual(original.Id, replacement.Id);
        var receipt = await StoredAsync(original.Id);
        Assert.Equal(SharedTransferState.Withdrawn, receipt.State);
        Assert.NotNull(receipt.ReviewEvidence);
        Assert.Empty(receipt.Archive);
        await MustNotOpenAsync(Tickets(accounts.Author), original.Id);
        await Assert.ThrowsAsync<TransferTicketException>(IssueAnotherAsync);

        await issuer.WithdrawAsync(replacement.Id, replacement.Revision, default);
        async Task<bool> TryReserveAsync(string digest) {
            try {
                await issuer.IssueAsync("author", SharedSubmissionKind.Workflow, Name, digest, default);
                return true;
            } catch (TransferTicketException) {
                return false;
            }
        }
        var reserved = await Task.WhenAll(TryReserveAsync(replacement.Digest), TryReserveAsync(anotherDigest));
        Assert.Single(reserved, success => success);
        Assert.Equal(8, (await Inbox(accounts.Author).ListAsync(default)).Count(ticket => ticket.State == SharedTransferState.Invited));
    }

    [Fact]
    public async Task Repeated_withdrawals_are_bounded_until_the_recipients_history_expires() {
        var issuer = Tickets(accounts.Manager);
        for (var i = 0; i < 16; i++) {
            var ticket = await IssueAsync();
            await issuer.WithdrawAsync(ticket.Id, ticket.Revision, default);
        }
        await Assert.ThrowsAsync<TransferTicketException>(IssueAsync);
        Assert.Equal(16, (await Inbox(accounts.Author).ListAsync(default)).Count);
        clock.Advance(TimeSpan.FromHours(24));
        Assert.Equal(SharedTransferState.Invited, (await IssueAsync()).State);
        Assert.Single(await Inbox(accounts.Author).ListAsync(default));
    }

    [Theory]
    [InlineData(SharedTransferState.Approved, true, 32)]
    [InlineData(SharedTransferState.Withdrawn, true, 32)]
    [InlineData(SharedTransferState.Withdrawn, false, 64)]
    public async Task Instance_limits_cover_retained_archives_and_empty_withdrawals(SharedTransferState state, bool holdsBytes, int limit) {
        await using (var db = factory.CreateDbContext()) {
            var now = clock.GetUtcNow();
            var digest = Convert.ToHexString(SHA256.HashData(archive));
            for (var i = 0; i < limit; i++) {
                db.Set<SharedTransferRequest>().Add(new() {
                    Id = Guid.NewGuid(), Revision = Guid.NewGuid(), SubmitterId = Guid.NewGuid(), State = state,
                    Name = Name, Digest = digest, Archive = holdsBytes ? archive : [],
                    IssuedUtc = now, ExpiresUtc = i == 0 ? now.AddMinutes(1) : now.AddHours(1)
                });
            }
            await db.SaveChangesAsync();
        }
        await Assert.ThrowsAsync<TransferTicketException>(IssueAsync);
        clock.Advance(TimeSpan.FromMinutes(2));
        Assert.Equal(SharedTransferState.Invited, (await IssueAsync()).State);
    }

    private Task<SharedTransferSummary> IssueAsync() => IssueAsync(Name);
    private Task<SharedTransferSummary> IssueAsync(string name) => Tickets(accounts.Manager).IssueAsync("author", SharedSubmissionKind.Workflow, name,
        Convert.ToHexString(SHA256.HashData(archive)), default);

    private SharedTransferTickets Tickets(SharedTransferActor actor) => new(factory, new TicketSession(actor, accounts), clock, NullLogger<SharedTransferTickets>.Instance);
    private SharedTransferInbox Inbox(SharedTransferActor actor) => new(factory, new TicketSession(actor, accounts), new UnavailableScanner(), new EmptyCatalog(), clock);

    private static async Task MustNotOpenAsync(SharedTransferTickets tickets, Guid id) {
        var opened = false;
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => tickets.UploadAsync(id, 1, () => {
            opened = true;
            return Stream.Null;
        }, default));
        Assert.False(opened);
    }

    private async Task<SharedTransferRequest> StoredAsync(Guid id) {
        await using var db = factory.CreateDbContext();
        return await db.Set<SharedTransferRequest>().AsNoTracking().SingleAsync(row => row.Id == id);
    }

    private sealed class AccountDirectory {
        public SharedTransferActor Admin { get; } = new(null, false, false, true, "admin");
        public SharedTransferActor Author { get; } = new(Guid.NewGuid(), true, false, false, "author");
        public SharedTransferActor Manager { get; } = new(Guid.NewGuid(), true, true, false, "manager");
        public SharedTransferActor OtherManager { get; } = new(Guid.NewGuid(), true, true, false, "other");
        public long AuthorRevision { get; set; } = 1;
        public long ManagerRevision { get; set; } = 1;
    }

    private sealed class TicketSession(SharedTransferActor actor, AccountDirectory accounts) : ISharedTransferSession {
        public Task<SharedTransferActor> CurrentAsync(CancellationToken token) => Task.FromResult(actor);
        public Task<Guid> ResolveRecipientAsync(string username, CancellationToken token) =>
            Task.FromResult(username == "manager" ? accounts.Manager.AccountId!.Value : accounts.Author.AccountId!.Value);
        public Task<TransferTicketAuthority> ReadTicketAuthorityAsync(Guid recipientId, Guid? issuerId, CancellationToken token) =>
            Task.FromResult(new TransferTicketAuthority(recipientId, accounts.AuthorRevision, issuerId.HasValue ? accounts.ManagerRevision : null, "author"));
    }

    private sealed class TicketClock : TimeProvider {
        private DateTimeOffset now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => now;
        public void Advance(TimeSpan delta) => now += delta;
    }

    private sealed class TicketFactory(DbContextOptions<WorkbenchDbContext> options) : IDbContextFactory<WorkbenchDbContext> {
        public WorkbenchDbContext CreateDbContext() => new(options);
    }

    private sealed class SuspendedRead(byte[] bytes, TaskCompletionSource reading, Task gate) : MemoryStream(bytes) {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) {
            reading.TrySetResult();
            await gate.WaitAsync(cancellationToken);
            return await base.ReadAsync(buffer, cancellationToken);
        }
    }

    private sealed class UnavailableScanner : ISharedTransferScanner {
        public Task<TransferScanVerdict> ScanAsync(ReadOnlyMemory<byte> bytes, CancellationToken token) => Task.FromResult(TransferScanVerdict.Unavailable);
    }

    private sealed class EmptyCatalog : ISharedTransferTargetCatalog {
        public Task<IReadOnlyList<SharedTransferCandidate>> FindAsync(SharedSubmissionManifest manifest, CancellationToken token) =>
            Task.FromResult<IReadOnlyList<SharedTransferCandidate>>([]);
    }
}
