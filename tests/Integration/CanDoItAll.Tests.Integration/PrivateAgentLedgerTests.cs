using System.Text.Json;
using CanDoItAll.Modules.AgentFramework;
using CanDoItAll.Modules.Collaboration;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CanDoItAll.Tests.Integration.Runtime;

public sealed class PrivateAgentLedgerTests {
    private readonly ConversationPerson anna = new(Guid.NewGuid(), "Anna");
    private readonly ConversationPerson ben = new(Guid.NewGuid(), "Ben");
    private readonly ConversationPerson cara = new(Guid.NewGuid(), "Cara");

    private (PrivateConversationService Chat, ConversationAgentLedger Ledger) Connect(TestApplication application, ConversationPerson viewer) {
        var db = application.Services.GetRequiredService<IDbContextFactory<PrivateConversationDbContext>>();
        var access = new Access(viewer, [anna, ben, cara]);
        var ledger = new ConversationAgentLedger(db, access, TimeProvider.System);
        return (new(db, access, access, TimeProvider.System, ledger), ledger);
    }

    [Fact]
    public async Task Owner_slice_returns_only_selected_text_and_retains_project_proofs_from_earlier_turns() {
        await using var app = await TestApplication.CreateAsync();
        var history = app.Services.GetRequiredService<AccountAgentConversationStore>();
        var owner = new AgentConversationOwner(Guid.NewGuid(), Guid.NewGuid(), anna.UserId, Guid.NewGuid());
        var context = new AgentThreadContext(Guid.NewGuid(), Guid.NewGuid(), null, null, null);
        var session = Guid.NewGuid();
        var proof = Guid.NewGuid();
        var turns = Enumerable.Range(0, 31).Select(index => new {
            Question = $"Which-{index}?", Answer = $"Answer-{index}.", UsedGantt = index == 0,
            Sources = index == 1 ? [new { NodeId = proof, BindingHash = "binding", ContentHash = "content" }] : Array.Empty<object>()
        }).ToArray();
        var revision = await history.SaveAsync(owner, session, null, context, "Private", JsonSerializer.Serialize(turns),
            turns.Length, DateTimeOffset.UtcNow, default);
        var slice = await history.ReadSliceAsync(owner, session, 14, 2, default);
        Assert.Equal(revision, slice.Revision);
        Assert.Equal(12, slice.Start);
        Assert.True(slice.RequiresGantt);
        Assert.Contains(proof.ToString("D"), slice.SourcesJson);
        using var text = JsonDocument.Parse(slice.TurnsJson);
        Assert.Equal(2, text.RootElement.GetArrayLength());
        Assert.Equal("Which-12?", text.RootElement[0].GetProperty("Question").GetString());
        Assert.Equal("Answer-13.", text.RootElement[1].GetProperty("Answer").GetString());
        Assert.DoesNotContain("Answer-14.", slice.TurnsJson);
        Assert.DoesNotContain("Answer-11.", slice.TurnsJson);
        Assert.Equal(21, (await history.ReadSliceAsync(owner, session, null, 10, default)).Start);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            history.ReadSliceAsync(owner with { AccountId = ben.UserId }, session, null, 10, default));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => history.ReadSliceAsync(owner, session, null, 11, default));
    }

    [Fact]
    public async Task Only_the_named_membership_can_read_a_grant_and_new_membership_does_not_inherit_it() {
        await using var app = await TestApplication.CreateAsync();
        var (a, sender) = Connect(app, anna);
        var (b, reader) = Connect(app, ben);
        var (c, outsider) = Connect(app, cara);
        var chat = await a.StartAsync(new(Guid.NewGuid(), ConversationKind.Group, "Share review", [ben.UserId, cara.UserId]));
        var member = Assert.Single(await a.ListAsync()).MembershipId;
        var scope = new AgentShareScope(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 1, 3);
        var grant = Guid.NewGuid();
        Assert.Empty(await sender.RecipientsAsync(member, default));
        await b.ChangeMembershipAsync(Assert.Single(await b.ListAsync()).MembershipKey, ConversationMembershipChange.Accept);
        await c.ChangeMembershipAsync(Assert.Single(await c.ListAsync()).MembershipKey, ConversationMembershipChange.Accept);
        var benMembership = Assert.Single(await b.ListAsync()).MembershipKey;
        await sender.GrantAsync(member, benMembership.MembershipId, grant, scope, default);
        Assert.Equal(scope, (await reader.FindAsync(grant, default))!.Source);
        Assert.Null(await outsider.FindAsync(grant, default));
        Assert.True(await sender.CanNotifyAsync(chat, member, grant, default));
        Assert.False(await reader.CanNotifyAsync(chat, benMembership.MembershipId, grant, default));
        var post = new SendConversationMessage(chat, grant, "", new(ConversationTargetKind.AgentTranscript, grant), member);
        Assert.Equal(await a.SendAsync(post), await a.SendAsync(post));
        Assert.True(Assert.Single(await sender.GrantsAsync(member, default)).Posted);
        await Assert.ThrowsAsync<ConversationRejectedException>(() => b.SendAsync(post with { MembershipId = benMembership.MembershipId }));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => reader.RevokeAsync(member, grant, default));
        await b.ChangeMembershipAsync(benMembership, ConversationMembershipChange.Leave);
        await a.ChangeMembershipAsync(Assert.Single(await a.ListAsync()).MembershipKey, ConversationMembershipChange.Invite, ben.UserId);
        await b.ChangeMembershipAsync(Assert.Single(await b.ListAsync()).MembershipKey, ConversationMembershipChange.Accept);
        Assert.Null(await reader.FindAsync(grant, default));
        var fresh = Guid.NewGuid();
        await sender.GrantAsync(member, Assert.Single(await b.ListAsync()).MembershipId, fresh, scope, default);
        Assert.NotNull(await reader.FindAsync(fresh, default));
        await sender.RevokeAsync(member, fresh, default);
        Assert.Null(await reader.FindAsync(fresh, default));
        Assert.False(await sender.CanNotifyAsync(chat, member, fresh, default));
    }

    [Fact]
    public async Task Reservations_protect_against_concurrent_dispatch_and_votes_are_private_per_agent_and_purpose() {
        await using var app = await TestApplication.CreateAsync();
        var (chat, ledger) = Connect(app, anna);
        var (otherChat, other) = Connect(app, ben);
        var id = await chat.StartAsync(new(Guid.NewGuid(), ConversationKind.Direct, "", [ben.UserId]));
        var member = Assert.Single(await chat.ListAsync()).MembershipId;
        var peer = Assert.Single(await otherChat.ListAsync()).MembershipId;
        var source = await chat.SendAsync(new(id, Guid.NewGuid(), "Question"));
        var agent = Guid.NewGuid();
        var request = new AgentActivityRequest(Guid.NewGuid(), agent, Guid.NewGuid(), [source], new string('A', 64));
        var reservations = await Task.WhenAll(ledger.ReserveAsync(member, request, default), ledger.ReserveAsync(member, request, default));
        Assert.Single(reservations, row => row is null);
        Assert.Single(reservations, row => row?.Stage == ConversationAgentStage.Pending);
        await ledger.FinishAsync(member, request.Id, "Private result", 20, 0.02m, default);
        Assert.Equal("Private result", (await ledger.ReserveAsync(member, request, default))!.Answer);
        Assert.Empty(await other.RecentAsync(peer, default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => other.RecentAsync(member, default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => other.VoteAsync(peer, request.Id, ConversationAgentVote.Helpful, default));
        var proposal = new AgentActivityRequest(Guid.NewGuid(), agent, source, [source], null);
        await Assert.ThrowsAsync<ConversationRejectedException>(() => ledger.ReserveAsync(member, proposal, default));
        await ledger.SetParticipantAsync(member, agent, true, default);
        Assert.Empty(await other.ParticipantsAsync(peer, default));
        Assert.Equal(proposal.Id, (await ledger.ReserveAsync(member, proposal, default))!.Id);
        await ledger.VoteAsync(member, request.Id, ConversationAgentVote.Helpful, default);
        await ledger.VoteAsync(member, proposal.Id, ConversationAgentVote.Unhelpful, default);
        Assert.Equal(ConversationAgentVote.Helpful, Assert.Single(await ledger.RecentAsync(member, default)).Vote);
        Assert.Equal(ConversationAgentVote.Unhelpful, (await ledger.ReserveAsync(member, proposal, default))!.Vote);
        await ledger.VoteAsync(member, request.Id, null, default);
        Assert.Null(Assert.Single(await ledger.RecentAsync(member, default)).Vote);
    }

    [Fact]
    public async Task Visible_agents_are_sponsored_by_one_membership_and_only_completed_answers_can_be_published() {
        await using var app = await TestApplication.CreateAsync();
        var db = app.Services.GetRequiredService<IDbContextFactory<PrivateConversationDbContext>>();
        var access = new Access(anna, [anna, ben]);
        var ledger = new ConversationAgentLedger(db, access, TimeProvider.System);
        var agent = Guid.NewGuid();
        var otherAgent = Guid.NewGuid();
        var catalog = new Directory(agent, otherAgent);
        var owner = new PrivateConversationService(db, access, access, TimeProvider.System, ledger, catalog);
        var (peer, _) = Connect(app, ben);
        var start = new StartConversation(Guid.NewGuid(), ConversationKind.Group, "Dispatch", [ben.UserId], [agent]);
        var id = await owner.StartAsync(start);
        Assert.Equal(id, await owner.StartAsync(start));
        await Assert.ThrowsAsync<ConversationRejectedException>(() => owner.StartAsync(start with { AgentIds = [otherAgent] }));
        await Assert.ThrowsAsync<ConversationRejectedException>(() => owner.StartAsync(start with { AgentIds = [Guid.NewGuid()] }));
        await peer.ChangeMembershipAsync(Assert.Single(await peer.ListAsync()).MembershipKey, ConversationMembershipChange.Accept);
        var chat = (await owner.OpenAsync(id))!;
        var membership = chat.Summary.MembershipKey;
        var reader = (await peer.OpenAsync(id))!;
        Assert.Equal(new ConversationChatAgent(agent, "Analyst", anna.UserId), Assert.Single(reader.Agents));
        await ledger.SetParticipantAsync(membership.MembershipId, otherAgent, true, default);
        Assert.Single((await peer.OpenAsync(id))!.Agents);
        var operation = Guid.NewGuid();
        var request = new AgentActivityRequest(operation, agent, Guid.NewGuid(), [], new string('A', 64));
        var audience = await owner.ReviewRoundAudienceAsync(membership, [anna.UserId, ben.UserId], [], default);
        Assert.Null(await ledger.ReserveAsync(membership.MembershipId, request, default));
        const string answer = "Ready for dispatch";
        await Assert.ThrowsAsync<ConversationRejectedException>(() => owner.PublishAgentReplyAsync(membership, operation, agent, answer, audience, default));
        await ledger.FinishAsync(membership.MembershipId, operation, answer, 12, null, default);
        await Assert.ThrowsAsync<ConversationRejectedException>(() => peer.PublishAgentReplyAsync(reader.Summary.MembershipKey, operation, agent, answer, audience, default));
        await Assert.ThrowsAsync<ConversationRejectedException>(() => owner.PublishAgentReplyAsync(membership, operation, agent, "Forged", audience, default));
        var posted = await owner.PublishAgentReplyAsync(membership, operation, agent, answer, audience, default);
        Assert.Equal(posted, await owner.PublishAgentReplyAsync(membership, operation, agent, answer, audience, default));
        await Assert.ThrowsAsync<ConversationRejectedException>(() => owner.SendAsync(new(id, operation, answer)));
        await owner.SetAgentsAsync(membership, [], default);
        var after = (await peer.OpenAsync(id))!;
        Assert.Empty(after.Agents);
        Assert.Equal(agent, Assert.Single(after.Messages).AgentId);
        Assert.Equal(1, after.Summary.UnreadCount);
        Assert.Single(await ledger.ParticipantsAsync(membership.MembershipId, default));
        await Assert.ThrowsAsync<ConversationRejectedException>(() => owner.PublishAgentReplyAsync(membership, operation, agent, answer, audience, default));
    }

    [Fact]
    public async Task Group_agent_questions_and_answers_recheck_the_reviewed_memberships_and_transferred_sources_before_posting() {
        await using var app = await TestApplication.CreateAsync();
        var db = app.Services.GetRequiredService<IDbContextFactory<PrivateConversationDbContext>>();
        var access = new Access(anna, [anna, ben, cara]);
        var ledger = new ConversationAgentLedger(db, access, TimeProvider.System);
        var agent = Guid.NewGuid();
        var owner = new PrivateConversationService(db, access, access, TimeProvider.System, ledger, new Directory(agent, Guid.NewGuid()),
            (_, _) => Task.FromResult<byte[]?>(null));
        var (peer, _) = Connect(app, ben);
        var (late, _) = Connect(app, cara);
        var direct = await owner.StartAsync(new(Guid.NewGuid(), ConversationKind.Direct, "", [ben.UserId]));
        var source = (await owner.OpenAsync(direct))!.Summary.MembershipKey;
        var file = await owner.SendFileAsync(source, Guid.NewGuid(), new("report.txt", "42 packages"u8.ToArray()), default);
        var id = await owner.ContinueInGroupAsync(new(source, Guid.NewGuid(), 1, "Dispatch", Agent: agent, FileMessageIds: [file]));
        var chat = (await owner.OpenAsync(id))!;
        var key = chat.Summary.MembershipKey;
        var copy = Assert.Single(chat.Messages).MessageId;
        var beforeJoin = await owner.ReviewRoundAudienceAsync(key, [anna.UserId], [copy], default);
        await AcceptAsync(peer);
        const string question = "How many packages?";
        var batch = Guid.NewGuid();
        await ChangedAsync(() => owner.SendAgentQuestionAsync(key, batch, question, copy, beforeJoin, default));

        Guid[] pair = [anna.UserId, ben.UserId];
        var review = await owner.ReviewRoundAudienceAsync(key, pair, [copy], default);
        var note = await peer.SendAsync(new(id, Guid.NewGuid(), "Please check the report."));
        await ChangedAsync(() => owner.SendAgentQuestionAsync(key, batch, question, copy, review, default));
        await owner.SendAgentQuestionAsync(key, batch, question, note, review, default);
        var request = new AgentActivityRequest(Guid.NewGuid(), agent, batch, [copy], new string('A', 64));
        Assert.Null(await ledger.ReserveAsync(key.MembershipId, request, default));
        const string answer = "42 packages";
        await ledger.FinishAsync(key.MembershipId, request.Id, answer, 12, null, default);
        var otherReview = await owner.ReviewRoundAudienceAsync(key, pair, [note], default);
        await ChangedAsync(() => owner.PublishAgentReplyAsync(key, request.Id, agent, answer, otherReview, default));

        await peer.ChangeMembershipAsync((await peer.OpenAsync(id))!.Summary.MembershipKey, ConversationMembershipChange.Leave);
        await owner.InviteWithHistoryAsync(key, ben.UserId);
        await AcceptAsync(peer);
        await ChangedAsync(() => owner.PublishAgentReplyAsync(key, request.Id, agent, answer, review, default));
        var rejoined = await owner.ReviewRoundAudienceAsync(key, pair, [copy], default);
        await owner.ChangeMembershipAsync(key, ConversationMembershipChange.Invite, cara.UserId);
        await AcceptAsync(late);
        await ChangedAsync(() => owner.PublishAgentReplyAsync(key, request.Id, agent, answer, rejoined, default));
        await ChangedAsync(() => owner.ReviewRoundAudienceAsync(key, [.. pair, cara.UserId], [copy], default));
        var latePage = (await late.OpenAsync(id))!;
        Assert.Empty(latePage.Messages);
        Assert.Equal(3, (await owner.OpenAsync(id))!.Messages.Count);
        await owner.SendAsync(new(id, Guid.NewGuid(), "Welcome to the group."));
        Assert.Equal("Welcome to the group.", Assert.Single((await late.OpenAsync(id))!.Messages).Body);

        async Task AcceptAsync(PrivateConversationService recipient) {
            var invitation = Assert.Single(await recipient.ListAsync(), item => item.ConversationId == id);
            await recipient.ChangeMembershipAsync(invitation.MembershipKey, ConversationMembershipChange.Accept);
        }

        static async Task ChangedAsync(Func<Task> action) {
            var error = await Assert.ThrowsAsync<ConversationRejectedException>(action);
            Assert.Contains("This conversation changed", error.Message);
        }
    }

    private sealed class Directory(Guid first, Guid second) : IConversationAgentDirectory {
        public Task<IReadOnlyList<ConversationAgentCard>> ListAsync(CancellationToken token) =>
            Task.FromResult<IReadOnlyList<ConversationAgentCard>>([new(first, "Analyst", null, ""), new(second, "Planner", null, "")]);
    }

    private sealed class Access(ConversationPerson actor, ConversationPerson[] directory) : IConversationAccounts, IConversationLinks {
        public Task<ConversationPerson> RequireCurrentAsync(CancellationToken token = default) => Task.FromResult(actor);
        public Task<ConversationPerson?> FindAsync(Guid userId, CancellationToken token = default) =>
            Task.FromResult(directory.SingleOrDefault(item => item.UserId == userId));
        public Task<IReadOnlyList<ConversationPerson>> SearchAsync(string query, CancellationToken token = default) =>
            Task.FromResult<IReadOnlyList<ConversationPerson>>(directory);
        public Task<ConversationLink?> ResolveAsync(ConversationReference reference, CancellationToken token = default) =>
            Task.FromResult<ConversationLink?>(new(reference, "Approved link", "/conversations"));
        Task<IReadOnlyList<ConversationLink>> IConversationLinks.SearchAsync(string query, CancellationToken token) =>
            Task.FromResult<IReadOnlyList<ConversationLink>>([]);
    }
}
