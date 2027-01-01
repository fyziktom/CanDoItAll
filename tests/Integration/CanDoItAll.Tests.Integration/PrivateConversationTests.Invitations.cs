using CanDoItAll.Modules.Collaboration;
using CanDoItAll.Modules.Workbench;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CanDoItAll.Tests.Integration.Runtime;

public sealed partial class PrivateConversationTests {
    [Fact]
    public async Task An_explicit_invitation_covers_older_and_pending_attachments_until_removal_but_does_not_survive_rejoining() {
        await using var app = await TestApplication.CreateAsync();
        var scanner = new FileScanner(TransferScanVerdict.Clean);
        var a = Connect(app, anna, inspect: scanner.InspectAsync);
        var b = Connect(app, ben, inspect: scanner.InspectAsync);
        var c = Connect(app, cara);
        var id = await a.StartAsync(new(Guid.NewGuid(), ConversationKind.Group, "Planning", [ben.UserId]));
        var owner = Assert.Single(await a.ListAsync()).MembershipKey;
        await b.ChangeMembershipAsync(Assert.Single(await b.ListAsync()).MembershipKey, ConversationMembershipChange.Accept);
        var peer = Assert.Single(await b.ListAsync()).MembershipKey;
        var first = new ConversationFile("plan.txt", "Plan A"u8.ToArray());
        var second = first with { Content = "Plan B"u8.ToArray() };
        var early = await a.SendFileAsync(owner, Guid.NewGuid(), first, default);
        await a.TagAsync(id, early, "Planning");
        await Assert.ThrowsAsync<ConversationRejectedException>(() =>
            b.ChangeMembershipAsync(peer, ConversationMembershipChange.InviteWithHistory, cara.UserId));
        await a.ChangeMembershipAsync(owner, ConversationMembershipChange.InviteWithHistory, cara.UserId);
        var invitation = Assert.Single(await c.ListAsync());
        Assert.True(invitation.InvitationIncludesHistory);
        Assert.True((await a.OpenAsync(id))!.Members.Single(member => member.Person == cara).InvitationIncludesHistory);
        var pending = await b.SendFileAsync(peer, Guid.NewGuid(), second, default);
        Assert.Null(await c.ReadFileAsync(invitation.MembershipKey, early, default));
        Assert.Null(await c.OpenAsync(id));
        Assert.Empty(await c.SearchAsync("Planning"));
        await c.ChangeMembershipAsync(invitation.MembershipKey, ConversationMembershipChange.Accept);
        var active = Assert.Single(await c.ListAsync());
        Assert.Equal(2, active.UnreadCount);
        Assert.Equal(early, Assert.Single(await c.SearchAsync("Planning")).MessageId);
        Assert.Equal(first.Content, (await c.ReadFileAsync(active.MembershipKey, early, default))!.Content);
        Assert.Equal(second.Content, (await c.ReadFileAsync(active.MembershipKey, pending, default))!.Content);
        await a.ChangeMembershipAsync(owner, ConversationMembershipChange.Remove, cara.UserId, active.MembershipId);
        await a.ChangeMembershipAsync(owner, ConversationMembershipChange.Invite, cara.UserId);
        var next = Assert.Single(await c.ListAsync());
        Assert.False(next.InvitationIncludesHistory);
        await c.ChangeMembershipAsync(next.MembershipKey, ConversationMembershipChange.Accept);
        var latest = Assert.Single(await c.ListAsync());
        Assert.NotEqual(active.MembershipId, latest.MembershipId);
        Assert.Empty((await c.OpenAsync(id))!.Messages);
        Assert.Empty(await c.SearchAsync("Planning"));
        Assert.Null(await c.ReadFileAsync(latest.MembershipKey, early, default));
        Assert.Null(await c.ReadFileAsync(active.MembershipKey, pending, default));
    }

    [Fact]
    public async Task Joining_supersedes_incoming_reader_links_only_for_that_group_even_after_removal_and_for_pre_upgrade_links() {
        await using var app = await TestApplication.CreateAsync();
        var a = Connect(app, anna);
        var b = Connect(app, ben);
        var c = Connect(app, cara);
        var id = await a.StartAsync(new(Guid.NewGuid(), ConversationKind.Group, "Review", [ben.UserId]));
        var owner = Assert.Single(await a.ListAsync()).MembershipKey;
        await b.ChangeMembershipAsync(Assert.Single(await b.ListAsync()).MembershipKey, ConversationMembershipChange.Accept);
        var peer = Assert.Single(await b.ListAsync()).MembershipKey;
        var other = await a.StartAsync(new(Guid.NewGuid(), ConversationKind.Direct, "", [ben.UserId]));
        var direct = (await a.OpenAsync(other))!.Summary.MembershipKey;
        var unrelated = await a.ShareThreadAsync(direct, cara.UserId, Guid.NewGuid(), 0, true, 7);
        await a.SendAsync(new(id, Guid.NewGuid(), "Before acceptance"));
        var fixedLink = await a.ShareThreadAsync(owner, cara.UserId, Guid.NewGuid(), 1, false, 7);
        var following = await b.ShareThreadAsync(peer, cara.UserId, Guid.NewGuid(), 1, true, 7);
        await a.ChangeMembershipAsync(owner, ConversationMembershipChange.Invite, cara.UserId);
        await c.ChangeMembershipAsync(Assert.Single(await c.ListAsync()).MembershipKey, ConversationMembershipChange.Leave);
        Assert.NotNull(await c.OpenThreadShareAsync(fixedLink));
        await a.ChangeMembershipAsync(owner, ConversationMembershipChange.Invite, cara.UserId);
        await c.ChangeMembershipAsync(Assert.Single(await c.ListAsync()).MembershipKey, ConversationMembershipChange.Accept);
        var active = Assert.Single(await c.ListAsync()).MembershipKey;
        Assert.Empty((await c.OpenAsync(id))!.Messages);
        Assert.Null(await c.OpenThreadShareAsync(fixedLink));
        Assert.Null(await c.OpenThreadShareAsync(following));
        Assert.NotNull(Assert.Single(await a.ThreadSharesAsync(owner)).RevokedAtUtc);
        Assert.NotNull(Assert.Single(await b.ThreadSharesAsync(peer)).RevokedAtUtc);
        await Assert.ThrowsAsync<ConversationRejectedException>(() => a.ShareThreadAsync(owner, cara.UserId, Guid.NewGuid(), 1, true, 7));
        await a.ChangeMembershipAsync(owner, ConversationMembershipChange.Remove, cara.UserId, active.MembershipId);
        await a.SendAsync(new(id, Guid.NewGuid(), "After removal"));
        var factory = app.Services.GetRequiredService<IDbContextFactory<PrivateConversationDbContext>>();
        await using var db = await factory.CreateDbContextAsync();
        Assert.Equal(1, await db.Database.ExecuteSqlAsync(
            $"""UPDATE "Collaboration_ThreadShares" SET "RevokedAtUtc" = NULL WHERE "Id" = {following} AND "RevokedAtUtc" IS NOT NULL"""));
        Assert.Null(await c.OpenThreadShareAsync(following));
        Assert.NotNull(Assert.Single(await b.ThreadSharesAsync(peer)).RevokedAtUtc);
        await Assert.ThrowsAsync<ConversationRejectedException>(() => b.ShareThreadAsync(peer, cara.UserId, following, 1, true, 7));
        Assert.NotNull(await c.OpenThreadShareAsync(unrelated));
        var fresh = await b.ShareThreadAsync(peer, cara.UserId, Guid.NewGuid(), 2, true, 7);
        Assert.Equal(2, (await c.OpenThreadShareAsync(fresh))!.Messages.Length);
    }
}
