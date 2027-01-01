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
    public async Task Continuing_a_direct_conversation_preserves_the_pair_and_copies_only_reviewed_text_once() {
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
        await Assert.ThrowsAsync<ConversationRejectedException>(() => a.ContinueInGroupAsync(request with { Through = 2 }));
        await Assert.ThrowsAsync<ConversationRejectedException>(() => b.ContinueInGroupAsync(request));
        var next = await a.ContinueInGroupAsync(request);
        Assert.NotEqual(id, next);
        Assert.Equal(next, await a.ContinueInGroupAsync(request));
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
        Assert.All(view.Messages, message => Assert.Null(message.Attachment));
        Assert.Null(await c.ReadFileAsync(view.Summary.MembershipKey, file, default));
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
        await assistant.AddAgentAsync(withAgent.Summary.MembershipKey, planner);
        await assistant.AddAgentAsync(withAgent.Summary.MembershipKey, planner);
        var team = (await assistant.OpenAsync(agentGroup))!;
        Assert.Equal(2, team.Agents.Count);
        Assert.Equal(4, team.Messages.Count);
        await Assert.ThrowsAsync<ConversationRejectedException>(() => assistant.AddAgentAsync(owner, planner));
        await Assert.ThrowsAsync<ConversationRejectedException>(() => assistant.AddAgentAsync(team.Summary.MembershipKey, Guid.NewGuid()));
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
