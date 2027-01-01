using CanDoItAll.Modules.Collaboration;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.Web.Collaboration;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CanDoItAll.Tests.Integration.Runtime;

public sealed partial class PrivateConversationTests {
    [Fact]
    public async Task Private_links_bind_one_reader_to_a_cutoff_without_adding_membership_or_posting_anything() {
        await using var app = await TestApplication.CreateAsync();
        var a = Connect(app, anna);
        var b = Connect(app, ben);
        var c = Connect(app, cara);
        var id = await a.StartAsync(new(Guid.NewGuid(), ConversationKind.Direct, "", [ben.UserId]));
        var owner = (await a.OpenAsync(id))!.Summary.MembershipKey;
        var peer = (await b.OpenAsync(id))!.Summary.MembershipKey;
        await a.SendAsync(new(id, Guid.NewGuid(), "Please review the schedule."));
        await b.SendAsync(new(id, Guid.NewGuid(), "Internal follow-up"));
        var link = await a.ShareThreadAsync(owner, cara.UserId, Guid.NewGuid(), 1, false, 7);
        Assert.Equal(link, await a.ShareThreadAsync(owner, cara.UserId, link, 1, false, 7));
        await Assert.ThrowsAsync<ConversationRejectedException>(() => a.ShareThreadAsync(owner, cara.UserId, link, 2, false, 7));
        await Assert.ThrowsAsync<ConversationRejectedException>(() => a.ShareThreadAsync(owner, ben.UserId, Guid.NewGuid(), 1, true, 7));
        await Assert.ThrowsAsync<ConversationRejectedException>(() => b.ShareThreadAsync(owner, dana.UserId, Guid.NewGuid(), 1, true, 7));
        Assert.Null(await b.OpenThreadShareAsync(link));
        Assert.Null(await Connect(app, dana).OpenThreadShareAsync(link));
        Assert.Empty(await b.ThreadSharesAsync(owner));
        Assert.Null(Assert.Single(await a.ThreadSharesAsync(owner)).FirstOpenedAtUtc);
        var read = Assert.IsType<SharedConversation>(await c.OpenThreadShareAsync(link));
        Assert.Equal("Please review the schedule.", Assert.Single(read.Messages).Body);
        Assert.NotNull(Assert.Single(await a.ThreadSharesAsync(owner)).FirstOpenedAtUtc);
        Assert.Empty(await c.ListAsync());
        Assert.Null(await c.OpenAsync(id));
        await Assert.ThrowsAsync<ConversationRejectedException>(() => c.SendAsync(new(id, Guid.NewGuid(), "Reply")));
        await Assert.ThrowsAsync<ConversationRejectedException>(() => b.RevokeThreadShareAsync(peer, link));
        await a.RevokeThreadShareAsync(owner, link);
        Assert.Null(await c.OpenThreadShareAsync(link));
        await Assert.ThrowsAsync<ConversationRejectedException>(() => a.ShareThreadAsync(owner, cara.UserId, link, 1, false, 7));
        Assert.NotNull(Assert.Single(await a.ThreadSharesAsync(owner)).RevokedAtUtc);
        Assert.Equal(2, (await b.OpenAsync(id))!.Messages.Count);
    }

    [Fact]
    public async Task A_following_reader_can_page_only_within_the_senders_current_membership() {
        await using var app = await TestApplication.CreateAsync();
        var a = Connect(app, anna);
        var b = Connect(app, ben);
        var c = Connect(app, cara);
        var id = await a.StartAsync(new(Guid.NewGuid(), ConversationKind.Group, "Launch", [ben.UserId]));
        var owner = Assert.Single(await a.ListAsync()).MembershipKey;
        await a.SendAsync(new(id, Guid.NewGuid(), "Before Ben joined"));
        await b.ChangeMembershipAsync(Assert.Single(await b.ListAsync()).MembershipKey, ConversationMembershipChange.Accept);
        var member = (await b.OpenAsync(id))!.Summary.MembershipKey;
        var link = await b.ShareThreadAsync(member, cara.UserId, Guid.NewGuid(), 1, true, 1);
        Assert.Empty((await c.OpenThreadShareAsync(link))!.Messages);
        for (var i = 0; i <= CollaborationMessageWindow.Size; i++) {
            await a.SendAsync(new(id, Guid.NewGuid(), $"After joining {i}"));
        }
        var latest = (await c.OpenThreadShareAsync(link))!;
        Assert.True(latest.HasOlder);
        Assert.Equal(CollaborationMessageWindow.Size, latest.Messages.Length);
        var older = (await c.OpenThreadShareAsync(link, latest.Messages[0].Sequence))!;
        Assert.False(older.HasOlder);
        Assert.Equal("After joining 0", Assert.Single(older.Messages).Body);
        await b.ChangeMembershipAsync(member, ConversationMembershipChange.Leave);
        Assert.Null(await c.OpenThreadShareAsync(link));
        await a.ChangeMembershipAsync(owner, ConversationMembershipChange.Invite, ben.UserId);
        await b.ChangeMembershipAsync(Assert.Single(await b.ListAsync()).MembershipKey, ConversationMembershipChange.Accept);
        Assert.Null(await c.OpenThreadShareAsync(link));
    }

    [Fact]
    public async Task Private_links_expire_and_an_unavailable_sender_cannot_delegate_access() {
        await using var app = await TestApplication.CreateAsync();
        var factory = app.Services.GetRequiredService<IDbContextFactory<PrivateConversationDbContext>>();
        var clock = new ShareClock();
        var a = new PrivateConversationService(factory, new Accounts(anna, [anna, ben, cara]), new Links(), clock);
        var c = new PrivateConversationService(factory, new Accounts(cara, [anna, ben, cara]), new Links(), clock);
        var withoutSender = new PrivateConversationService(factory, new Accounts(cara, [ben, cara]), new Links(), clock);
        var id = await a.StartAsync(new(Guid.NewGuid(), ConversationKind.Direct, "", [ben.UserId]));
        var owner = (await a.OpenAsync(id))!.Summary.MembershipKey;
        await a.SendAsync(new(id, Guid.NewGuid(), "Status"));
        await Assert.ThrowsAsync<ConversationRejectedException>(() => a.ShareThreadAsync(owner, cara.UserId, Guid.NewGuid(), 2, false, 1));
        await Assert.ThrowsAsync<ConversationRejectedException>(() => a.ShareThreadAsync(owner, cara.UserId, Guid.NewGuid(), 1, false, 365));
        var link = await a.ShareThreadAsync(owner, cara.UserId, Guid.NewGuid(), 1, true, 1);
        Assert.Null(await withoutSender.OpenThreadShareAsync(link));
        Assert.NotNull(await c.OpenThreadShareAsync(link));
        clock.Now = clock.Now.AddDays(1);
        Assert.Null(await c.OpenThreadShareAsync(link));
    }

    [Fact]
    public async Task Only_the_group_owner_can_explicitly_offer_previous_messages_to_an_invitee_on_acceptance() {
        await using var app = await TestApplication.CreateAsync();
        var a = Connect(app, anna);
        var b = Connect(app, ben);
        var c = Connect(app, cara);
        var id = await a.StartAsync(new(Guid.NewGuid(), ConversationKind.Group, "Launch", [ben.UserId]));
        var early = await a.SendAsync(new(id, Guid.NewGuid(), "Project decisions"));
        await b.ChangeMembershipAsync(Assert.Single(await b.ListAsync()).MembershipKey, ConversationMembershipChange.Accept);
        var ordinary = (await b.OpenAsync(id))!;
        Assert.Empty(ordinary.Messages);
        await Assert.ThrowsAsync<ConversationRejectedException>(() => b.InviteWithHistoryAsync(ordinary.Summary.MembershipKey, cara.UserId));
        await a.InviteWithHistoryAsync(Assert.Single(await a.ListAsync()).MembershipKey, cara.UserId);
        Assert.Null(await c.OpenAsync(id));
        var later = await b.SendAsync(new(id, Guid.NewGuid(), "Updated decisions"));
        await c.ChangeMembershipAsync(Assert.Single(await c.ListAsync()).MembershipKey, ConversationMembershipChange.Accept);
        Assert.Equal(new[] { early, later }, (await c.OpenAsync(id))!.Messages.Select(message => message.MessageId));
        await c.SendAsync(new(id, Guid.NewGuid(), "Confirmed"));
        Assert.Equal(3, (await a.OpenAsync(id))!.Messages.Count);
    }

    [Fact]
    public async Task Continuing_a_direct_conversation_preserves_the_pair_and_copies_selected_files_once() {
        await using var app = await TestApplication.CreateAsync();
        var scanner = new FileScanner(TransferScanVerdict.Clean);
        var a = Connect(app, anna, inspect: scanner.InspectAsync);
        var b = Connect(app, ben);
        var c = Connect(app, cara);
        var id = await a.StartAsync(new(Guid.NewGuid(), ConversationKind.Direct, "", [ben.UserId]));
        var owner = (await a.OpenAsync(id))!.Summary.MembershipKey;
        await a.SendAsync(new(id, Guid.NewGuid(), "Request"));
        await b.SendAsync(new(id, Guid.NewGuid(), "Response"));
        var file = await a.SendFileAsync(owner, Guid.NewGuid(), new("Notes.txt", "Confidential"u8.ToArray()), default);
        var messages = (await a.OpenAsync(id))!;
        var first = messages.Messages[0].MessageId;
        var last = messages.Messages[1].MessageId;
        var review = SharedThreadAgentReview.Capture(messages, first, last, "What did they agree?");
        Assert.Equal(new[] { first, last }, review.Source.Messages);
        Assert.Contains(ben.DisplayName, review.Prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("Notes.txt", review.Prompt, StringComparison.Ordinal);
        Assert.Throws<ConversationRejectedException>(() => SharedThreadAgentReview.Capture(messages, last, first, ""));
        var request = new ContinueDirectChat(owner, Guid.NewGuid(), 3, "Decision", cara.UserId);
        Assert.Equal(file, Assert.Single(await a.ReviewDirectFilesAsync(owner, 3)).MessageId);
        await Assert.ThrowsAsync<ConversationRejectedException>(() => a.ContinueInGroupAsync(request with { FileMessageIds = [last] }));
        await Assert.ThrowsAsync<ConversationRejectedException>(() => a.ContinueInGroupAsync(request with { Through = 2 }));
        await Assert.ThrowsAsync<ConversationRejectedException>(() => b.ContinueInGroupAsync(request));
        var next = await a.ContinueInGroupAsync(request);
        Assert.NotEqual(id, next);
        Assert.Equal(next, await a.ContinueInGroupAsync(request));
        await Assert.ThrowsAsync<ConversationRejectedException>(() => a.ContinueInGroupAsync(request with { FileMessageIds = [] }));
        await Assert.ThrowsAsync<ConversationRejectedException>(() => a.ContinueInGroupAsync(request with { Person = dana.UserId }));
        await Assert.ThrowsAsync<ConversationRejectedException>(() => a.StartAsync(new(request.RequestId, ConversationKind.Group,
            request.Title, [ben.UserId, cara.UserId])));
        await a.SendAsync(new(id, Guid.NewGuid(), "Still private"));
        Assert.Null(await c.OpenAsync(id));
        Assert.Null(await c.OpenAsync(next));
        await c.ChangeMembershipAsync(Assert.Single(await c.ListAsync()).MembershipKey, ConversationMembershipChange.Accept);
        var view = (await c.OpenAsync(next))!;
        Assert.Equal(3, view.Messages.Count);
        Assert.Equal(ben, view.Messages[1].Author);
        var attachment = Assert.Single(view.Messages, message => message.Attachment is not null);
        Assert.Equal("Notes.txt", attachment.Attachment!.Name);
        Assert.NotEqual(file, attachment.MessageId);
        Assert.Equal("Confidential"u8.ToArray(), (await c.ReadFileAsync(view.Summary.MembershipKey, attachment.MessageId, default))!.Content);
        Assert.Null(await c.ReadFileAsync(view.Summary.MembershipKey, file, default));
        Assert.Null(await c.ReadFileAsync(owner, file, default));
        Assert.Null(await a.MissingGroupFilesAsync((await a.OpenAsync(next))!.Summary.MembershipKey));
        await c.SendAsync(new(next, Guid.NewGuid(), "Feedback"));
        Assert.Equal(4, (await a.OpenAsync(next))!.Messages.Count);
        Assert.Equal(id, await a.StartAsync(new(Guid.NewGuid(), ConversationKind.Direct, "", [ben.UserId])));

        var analyst = Guid.NewGuid();
        var planner = Guid.NewGuid();
        var assistant = new PrivateConversationService(app.Services.GetRequiredService<IDbContextFactory<PrivateConversationDbContext>>(),
            new Accounts(anna, [anna, ben, cara]), new Links(), TimeProvider.System, directory: new SharingDirectory(analyst, planner));
        var agentGroup = await assistant.ContinueInGroupAsync(new(owner, Guid.NewGuid(), 4, "Review with AI", Agent: analyst));
        var withAgent = (await assistant.OpenAsync(agentGroup))!;
        Assert.Equal(analyst, Assert.Single(withAgent.Agents).Id);
        Assert.Equal("Notes.txt", Assert.Single(withAgent.Messages, message => message.Attachment is not null).Attachment!.Name);
        await assistant.AddAgentAsync(withAgent.Summary.MembershipKey, planner);
        await assistant.AddAgentAsync(withAgent.Summary.MembershipKey, planner);
        var team = (await assistant.OpenAsync(agentGroup))!;
        Assert.Equal(2, team.Agents.Count);
        Assert.Equal(4, team.Messages.Count);
        await Assert.ThrowsAsync<ConversationRejectedException>(() => assistant.AddAgentAsync(owner, planner));
        await Assert.ThrowsAsync<ConversationRejectedException>(() => assistant.AddAgentAsync(team.Summary.MembershipKey, Guid.NewGuid()));
    }

    [Fact]
    public async Task Recovery_requires_the_original_owner_and_a_current_audience_and_uses_the_saved_cutoff() {
        await using var app = await TestApplication.CreateAsync();
        var scanner = new FileScanner(TransferScanVerdict.Clean);
        var a = Connect(app, anna, inspect: scanner.InspectAsync);
        var b = Connect(app, ben, inspect: scanner.InspectAsync);
        var c = Connect(app, cara);
        var direct = await a.StartAsync(new(Guid.NewGuid(), ConversationKind.Direct, "", [ben.UserId]));
        var owner = (await a.OpenAsync(direct))!.Summary.MembershipKey;
        var peer = (await b.OpenAsync(direct))!.Summary.MembershipKey;
        var original = new ConversationFile("Record.txt", "before"u8.ToArray());
        var first = await a.SendFileAsync(owner, Guid.NewGuid(), original, default);
        var second = await b.SendFileAsync(peer, Guid.NewGuid(), original with { Content = "revision"u8.ToArray() }, default);
        var request = new ContinueDirectChat(owner, Guid.NewGuid(), 2, "Records", cara.UserId, FileMessageIds: [second]);
        var id = await a.ContinueInGroupAsync(request);
        var groupKey = (await a.OpenAsync(id))!.Summary.MembershipKey;
        await c.ChangeMembershipAsync(Assert.Single(await c.ListAsync()).MembershipKey, ConversationMembershipChange.Accept);
        var reader = (await c.OpenAsync(id))!;
        var key = reader.Summary.MembershipKey;
        Assert.Null(await c.MissingGroupFilesAsync(key));
        var omitted = reader.Messages[0];
        Assert.Null(omitted.Attachment);
        Assert.DoesNotContain(original.Name, omitted.Body);
        Assert.Equal("revision"u8.ToArray(), (await c.ReadFileAsync(key, reader.Messages[1].MessageId, default))!.Content);
        var factory = app.Services.GetRequiredService<IDbContextFactory<PrivateConversationDbContext>>();
        var reviews = new ConversationReviewOperations(factory, new Accounts(cara, [anna, ben, cara]), TimeProvider.System);
        var initial = await reviews.SelectAsync(key, 1, 2, default);
        var revision = new ConversationFileChoice(reader.Messages[1].MessageId, 2, ben.DisplayName, original.Name);
        Assert.Equal(revision, Assert.Single(initial.Files));
        Assert.DoesNotContain(original.Name, initial.Transcript, StringComparison.Ordinal);
        var later = await a.SendFileAsync(owner, Guid.NewGuid(), original, default);
        var review = (await a.MissingGroupFilesAsync(groupKey))!;
        Assert.Equal(first, Assert.Single(review.Files).MessageId);
        await Assert.ThrowsAsync<ConversationRejectedException>(() => c.RestoreGroupFilesAsync(review, [first]));
        await Assert.ThrowsAsync<ConversationRejectedException>(() => a.RestoreGroupFilesAsync(review, [first, later]));
        await a.InviteWithHistoryAsync(groupKey, dana.UserId);
        await Assert.ThrowsAsync<ConversationRejectedException>(() => a.RestoreGroupFilesAsync(review, [first]));
        Assert.Null(await c.ReadFileAsync(key, omitted.MessageId, default));
        var current = (await a.MissingGroupFilesAsync(groupKey))!;
        await a.RestoreGroupFilesAsync(current, [first]);
        Assert.Null(await a.MissingGroupFilesAsync(groupKey));
        Assert.Equal(id, await a.ContinueInGroupAsync(request));
        var restored = (await c.OpenAsync(id))!;
        Assert.Equal(original.Name, restored.Messages[0].Body);
        Assert.Equal(original.Content, (await c.ReadFileAsync(key, omitted.MessageId, default))!.Content);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => reviews.RequireAsync(initial.Whole, default).AsTask());
        await reviews.RequireAsync(ConversationReviewSource.Capture(restored, omitted.MessageId, omitted.MessageId), default);
        var uploads = await reviews.SelectAsync(key, 1, 2, default);
        var recovered = new ConversationFileChoice(omitted.MessageId, 1, anna.DisplayName, original.Name);
        Assert.Equal(new[] { recovered, revision }, uploads.Files);
        Assert.Empty(uploads.Transcript);
        Assert.DoesNotContain(original.Name, uploads.Whole.Text, StringComparison.Ordinal);
        var plainText = await c.SendAsync(new(id, Guid.NewGuid(), original.Name));
        var mixed = await reviews.SelectAsync(key, 1, 3, default);
        Assert.Equal(uploads.Files, mixed.Files);
        Assert.Equal(new[] { recovered.MessageId, revision.MessageId, plainText }, mixed.Whole.Messages);
        Assert.Equal($"#3 {cara.DisplayName} · {original.Name}", mixed.Transcript.TrimEnd());
        await c.TagAsync(id, omitted.MessageId, "evidence");
        Assert.Equal(omitted.MessageId, Assert.Single(await c.SearchAsync("evidence")).MessageId);
    }

    [Fact]
    public async Task Legacy_filename_only_history_recovers_the_exact_message_without_matching_text_or_newer_files() {
        await using var app = await TestApplication.CreateAsync();
        var scanner = new FileScanner(TransferScanVerdict.Clean);
        var a = Connect(app, anna, inspect: scanner.InspectAsync);
        var direct = await a.StartAsync(new(Guid.NewGuid(), ConversationKind.Direct, "", [ben.UserId]));
        var owner = (await a.OpenAsync(direct))!.Summary.MembershipKey;
        var file = new ConversationFile("Note.txt", "checked"u8.ToArray());
        var original = await a.SendFileAsync(owner, Guid.NewGuid(), file, default);
        await a.SendAsync(new(direct, Guid.NewGuid(), file.Name));
        var groupId = await a.ContinueInGroupAsync(new(owner, Guid.NewGuid(), 2, "Earlier group", cara.UserId));
        var groupChat = (await a.OpenAsync(groupId))!;
        var key = groupChat.Summary.MembershipKey;
        var copied = groupChat.Messages[0].MessageId;
        var factory = app.Services.GetRequiredService<IDbContextFactory<PrivateConversationDbContext>>();
        await using var db = await factory.CreateDbContextAsync();
        Assert.Equal(1, await db.Database.ExecuteSqlAsync(
            $"DELETE FROM \"Collaboration_Attachments\" WHERE \"MessageId\" = {copied}"));
        await a.SendFileAsync(owner, Guid.NewGuid(), file, default);
        await a.SendAsync(new(groupId, Guid.NewGuid(), "Later discussion"));
        var review = (await a.MissingGroupFilesAsync(key))!;
        Assert.Equal(original, Assert.Single(review.Files).MessageId);
        await a.RestoreGroupFilesAsync(review, [original]);
        var restored = (await a.OpenAsync(groupId))!;
        Assert.Equal(copied, Assert.Single(restored.Messages, row => row.Attachment is not null).MessageId);
        Assert.Equal(file.Content, (await a.ReadFileAsync(key, copied, default))!.Content);
        Assert.Equal(3, restored.Messages.Count);
    }

    private sealed class SharingDirectory(Guid analyst, Guid planner) : IConversationAgentDirectory {
        public Task<IReadOnlyList<ConversationAgentCard>> ListAsync(CancellationToken token) =>
            Task.FromResult<IReadOnlyList<ConversationAgentCard>>([new(analyst, "Analyst", null, ""), new(planner, "Planner", null, "")]);
    }

    private sealed class ShareClock : TimeProvider {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UnixEpoch;
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
