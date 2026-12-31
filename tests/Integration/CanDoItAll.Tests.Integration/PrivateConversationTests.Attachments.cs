using CanDoItAll.Modules.Collaboration;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.Web.Collaboration;

namespace CanDoItAll.Tests.Integration.Runtime;

public sealed partial class PrivateConversationTests {
    [Fact]
    public async Task Private_attachment_retries_compare_bytes_and_membership_controls_each_preview_and_read() {
        await using var app = await TestApplication.CreateAsync();
        var scanner = new FileScanner(TransferScanVerdict.Clean);
        var a = Connect(app, anna, inspect: scanner.InspectAsync);
        var b = Connect(app, ben, inspect: scanner.InspectAsync);
        var c = Connect(app, cara);
        var id = await a.StartAsync(new(Guid.NewGuid(), ConversationKind.Group, "Inspection", [ben.UserId, cara.UserId]));
        var owner = (await a.OpenAsync(id))!.Summary.MembershipKey;
        await b.ChangeMembershipAsync(Assert.Single(await b.ListAsync()).MembershipKey, ConversationMembershipChange.Accept);
        var reader = (await b.OpenAsync(id))!.Summary.MembershipKey;
        var invitation = Assert.Single(await c.ListAsync()).MembershipKey;
        var submission = Guid.NewGuid();
        var original = new ConversationFile("Checklist.txt", "SHELF-30"u8.ToArray());
        var message = await a.SendFileAsync(owner, submission, original, default);
        Assert.Equal(message, await a.SendFileAsync(owner, submission, original with { Content = original.Content.ToArray() }, default));
        var changed = original with { Content = "SHELF-31"u8.ToArray() };
        var conflict = await Assert.ThrowsAsync<ConversationRejectedException>(() => a.SendFileAsync(owner, submission, changed, default));
        Assert.Equal(ConversationFailure.SubmissionConflict, conflict.Failure);
        await Assert.ThrowsAsync<ConversationRejectedException>(() =>
            a.SendFileAsync(owner, submission, original with { Name = "Other.txt" }, default));
        await Assert.ThrowsAsync<ConversationRejectedException>(() =>
            a.SendAsync(new(id, submission, original.Name, MembershipId: owner.MembershipId)));
        var only = Assert.Single((await b.OpenAsync(id))!.Messages);
        Assert.Equal(message, only.MessageId);
        Assert.Null(only.Reference);
        Assert.Equal(new ConversationFileInfo(original.Name, null), only.Attachment);
        var saved = Assert.IsType<ConversationFile>(await b.ReadFileAsync(reader, message, default));
        Assert.Equal(original.Content, saved.Content);
        Assert.Equal(original.Name, saved.Name);
        Assert.Null(await b.ReadFileAsync(owner, message, default));
        Assert.Null(await c.ReadFileAsync(invitation, message, default));
        Assert.Null(await c.ReadFileAsync(reader, message, default));
        await Assert.ThrowsAsync<ConversationRejectedException>(() => b.SendFileAsync(owner, Guid.NewGuid(), original, default));

        await c.ChangeMembershipAsync(invitation, ConversationMembershipChange.Accept);
        var newcomer = (await c.OpenAsync(id))!.Summary.MembershipKey;
        Assert.Null(await c.ReadFileAsync(newcomer, message, default));
        var current = await a.SendFileAsync(owner, Guid.NewGuid(), changed, default);
        var lateView = Assert.Single((await c.OpenAsync(id))!.Messages);
        Assert.Equal(current, lateView.MessageId);
        Assert.Equal(changed.Content, (await c.ReadFileAsync(newcomer, current, default))!.Content);
        var source = new ConversationAttachmentSource(b, reader, message, saved);
        await using (var lease = await source.OpenReadAsync(new(source.Request.File, 6, 2))) {
            var tail = new byte[2];
            await lease.Stream.ReadExactlyAsync(tail);
            Assert.Equal("30"u8.ToArray(), tail);
            Assert.Equal(-1, lease.Stream.ReadByte());
        }
        await a.ChangeMembershipAsync(owner, ConversationMembershipChange.Remove, ben.UserId, reader.MembershipId);
        Assert.Null(await b.ReadFileAsync(reader, message, default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => source.OpenReadAsync(new(source.Request.File)).AsTask());
        await a.ChangeMembershipAsync(owner, ConversationMembershipChange.Invite, ben.UserId);
        await b.ChangeMembershipAsync(Assert.Single(await b.ListAsync()).MembershipKey, ConversationMembershipChange.Accept);
        var rejoined = (await b.OpenAsync(id))!.Summary.MembershipKey;
        Assert.NotEqual(reader.MembershipId, rejoined.MembershipId);
        Assert.Null(await b.ReadFileAsync(rejoined, current, default));
        Assert.Null(await b.ReadFileAsync(reader, message, default));
    }

    [Fact]
    public async Task Private_attachment_requires_a_clean_scan_and_rechecks_the_sender_after_scanning() {
        await using var app = await TestApplication.CreateAsync();
        var a = Connect(app, anna);
        var scan = new FileScanner(TransferScanVerdict.Unavailable);
        var b = Connect(app, ben, inspect: scan.InspectAsync);
        var id = await a.StartAsync(new(Guid.NewGuid(), ConversationKind.Group, "Checks", [ben.UserId, cara.UserId]));
        var owner = (await a.OpenAsync(id))!.Summary.MembershipKey;
        await b.ChangeMembershipAsync(Assert.Single(await b.ListAsync()).MembershipKey, ConversationMembershipChange.Accept);
        var sender = (await b.OpenAsync(id))!.Summary.MembershipKey;
        var file = new ConversationFile("Archive.txt", "Report"u8.ToArray());
        await Assert.ThrowsAsync<ConversationRejectedException>(() => a.SendFileAsync(owner, Guid.NewGuid(), file, default));
        await Assert.ThrowsAsync<ConversationRejectedException>(() => b.SendFileAsync(sender, Guid.NewGuid(), file with { Name = "../Archive.txt" }, default));
        await Assert.ThrowsAsync<ConversationRejectedException>(() => b.SendFileAsync(sender, Guid.NewGuid(), file with { Content = [] }, default));
        Assert.Equal(0, scan.Calls);
        foreach (var verdict in new[] { TransferScanVerdict.Unavailable, TransferScanVerdict.Threat }) {
            scan.Verdict = verdict;
            await Assert.ThrowsAsync<SharedProjectUploads.RejectedException>(() => b.SendFileAsync(sender, Guid.NewGuid(), file, default));
        }
        Assert.Equal(2, scan.Calls);
        scan.Verdict = TransferScanVerdict.Clean;
        scan.BeforeVerdict = () => a.ChangeMembershipAsync(owner, ConversationMembershipChange.Remove, ben.UserId, sender.MembershipId);
        await Assert.ThrowsAsync<ConversationRejectedException>(() => b.SendFileAsync(sender, Guid.NewGuid(), file, default));
        Assert.Equal(3, scan.Calls);
        Assert.Empty((await a.OpenAsync(id))!.Messages);
    }

    private sealed class FileScanner(TransferScanVerdict verdict) : ISharedTransferScanner {
        public TransferScanVerdict Verdict { get; set; } = verdict;
        public Func<Task>? BeforeVerdict { get; set; }
        public int Calls { get; private set; }

        public Task<byte[]?> InspectAsync(ConversationFile file, CancellationToken token) =>
            ConversationAttachmentSource.InspectAsync(this, file, token);

        public async Task<TransferScanVerdict> ScanAsync(ReadOnlyMemory<byte> archive, CancellationToken token) {
            Calls++;
            if (BeforeVerdict is not null) {
                await BeforeVerdict();
            }
            return Verdict;
        }
    }
}
