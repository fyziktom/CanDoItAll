using CanDoItAll.Modules.Collaboration;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace CanDoItAll.Tests.Integration.Runtime;

public sealed partial class PrivateConversationTests {
    private readonly ConversationPerson anna = new(Guid.NewGuid(), "Anna");
    private readonly ConversationPerson ben = new(Guid.NewGuid(), "Ben");
    private readonly ConversationPerson cara = new(Guid.NewGuid(), "Cara");
    private readonly ConversationPerson dana = new(Guid.NewGuid(), "Dana");

    private PrivateConversationService Connect(TestApplication app, ConversationPerson actor, Links? links = null,
        InspectConversationFile? inspect = null) =>
        new(app.Services.GetRequiredService<IDbContextFactory<PrivateConversationDbContext>>(),
            new Accounts(actor, [anna, ben, cara, dana]), links ?? new(), TimeProvider.System, inspectFile: inspect);

    [Fact]
    public async Task A_voice_follows_the_speaker_across_threads_only_for_the_listener_who_selected_it() {
        await using var app = await TestApplication.CreateAsync();
        var a = Connect(app, anna);
        var b = Connect(app, ben);
        var c = Connect(app, cara);
        var direct = await a.StartAsync(new(Guid.NewGuid(), ConversationKind.Direct, "", [ben.UserId]));
        var pair = (await a.OpenAsync(direct))!.Summary.MembershipKey;
        Assert.True(await a.CanDictateAsync(pair, default));
        Assert.False(await c.CanDictateAsync(pair, default));
        await a.SetVoicePreferenceAsync(pair, ben.UserId, "echo", default);
        Assert.Empty(await b.VoicePreferencesAsync((await b.OpenAsync(direct))!.Summary.MembershipKey, default));
        await Assert.ThrowsAsync<ConversationRejectedException>(() => c.VoicePreferencesAsync(pair, default));
        await Assert.ThrowsAsync<ConversationRejectedException>(() => a.SetVoicePreferenceAsync(pair, anna.UserId, "echo", default));

        var group = await a.StartAsync(new(Guid.NewGuid(), ConversationKind.Group, "Launch", [ben.UserId, cara.UserId]));
        var team = (await a.OpenAsync(group))!.Summary.MembershipKey;
        Assert.Empty(await a.VoicePreferencesAsync(team, default));
        await Assert.ThrowsAsync<ConversationRejectedException>(() => a.SetVoicePreferenceAsync(team, ben.UserId, "nova", default));
        var invitation = Assert.Single(await b.ListAsync(), row => row.ConversationId == group);
        Assert.False(await b.CanDictateAsync(invitation.MembershipKey, default));
        await b.ChangeMembershipAsync(invitation.MembershipKey, ConversationMembershipChange.Accept);
        Assert.False(await b.CanDictateAsync(invitation.MembershipKey, default));
        Assert.Equal("echo", (await Connect(app, anna).VoicePreferencesAsync(team, default))[ben.UserId]);
        var contacts = await a.VoiceContactsAsync(anna.UserId, ben.DisplayName.ToUpperInvariant(), 0, default);
        Assert.Equal(ben, Assert.Single(contacts.People));
        Assert.False(contacts.HasMore);
        Assert.Equal("echo", contacts.Preferences[ben.UserId]);
        Assert.Empty((await b.VoiceContactsAsync(ben.UserId, "", 0, default)).Preferences);
        Assert.Empty((await a.VoiceContactsAsync(anna.UserId, "", 1, default)).People);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => b.VoiceContactsAsync(anna.UserId, "", 0, default));
        await Assert.ThrowsAsync<ConversationRejectedException>(() => a.SetContactVoiceAsync(anna.UserId, cara.UserId, "nova", default));
        await a.SetContactVoiceAsync(anna.UserId, ben.UserId, "nova", default);
        Assert.Equal("nova", (await a.VoicePreferencesAsync(pair, default))[ben.UserId]);
        await a.SetVoicePreferenceAsync(pair, ben.UserId, null, default);
        Assert.Empty(await a.VoicePreferencesAsync(team, default));
    }

    [Fact]
    public async Task Review_receipts_bind_the_precise_range_actor_version_and_destination_without_repeating_effects() {
        await using var app = await TestApplication.CreateAsync();
        var a = Connect(app, anna);
        var b = Connect(app, ben);
        var id = await a.StartAsync(new(Guid.NewGuid(), ConversationKind.Group, "Team", [ben.UserId, cara.UserId]));
        await b.ChangeMembershipAsync(Assert.Single(await b.ListAsync()).MembershipKey, ConversationMembershipChange.Accept);
        var first = await a.SendAsync(new(id, Guid.NewGuid(), "One"));
        var second = await b.SendAsync(new(id, Guid.NewGuid(), "Two"));
        var last = await a.SendAsync(new(id, Guid.NewGuid(), "Three"));
        var detail = (await b.OpenAsync(id))!;
        var source = ConversationReviewSource.Capture(detail, first, second);
        Assert.Equal("One\n\nTwo", source.Text);
        Assert.Throws<ConversationRejectedException>(() => ConversationReviewSource.Capture(detail, last, first));
        Assert.Throws<ConversationRejectedException>(() => ConversationReviewSource.Capture(detail, Guid.NewGuid(), last));
        var factory = app.Services.GetRequiredService<IDbContextFactory<PrivateConversationDbContext>>();
        var review = new ConversationReviewOperations(factory, new Accounts(ben, [anna, ben, cara]), TimeProvider.System);
        var other = new ConversationReviewOperations(factory, new Accounts(anna, [anna, ben, cara]), TimeProvider.System);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => other.RequireAsync(source, default).AsTask());
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => review.RequireAsync(source with { Text = "Forged" }, default).AsTask());
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            review.RequireAsync(source with { Messages = [first, last], Text = "One\n\nThree" }, default).AsTask());
        var selection = await review.SelectAsync(detail.Summary.MembershipKey, 1, 2, default);
        Assert.Equal(source.Text, Assert.Single(selection.Parts).Text);
        await a.SendAsync(new(id, Guid.NewGuid(), new string('a', 7500)));
        await a.SendAsync(new(id, Guid.NewGuid(), new string('b', 7500)));
        var longReview = await review.SelectAsync(detail.Summary.MembershipKey, 2, 5, default);
        Assert.Equal(2, longReview.Parts.Length);
        Assert.Equal(longReview.Whole.Messages, longReview.Parts.SelectMany(part => part.Messages));
        Assert.Equal(4, longReview.Whole.Messages.Length);
        await a.SendAsync(new(id, Guid.NewGuid(), "Outside the pinned window"));
        await review.RequireAsync(longReview.Whole, default);
        Assert.DoesNotContain("Outside", longReview.Whole.Text);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => review.SelectAsync(detail.Summary.MembershipKey, 2, 7, default));
        await Assert.ThrowsAsync<ConversationRejectedException>(() => review.SelectAsync(detail.Summary.MembershipKey, 2, 1, default));
        await Assert.ThrowsAsync<ConversationRejectedException>(() => review.SelectAsync(detail.Summary.MembershipKey, 1, 8001, default));
        var resultId = Guid.NewGuid();
        var calls = 0;
        Task<Guid> PublishAsync(ConversationPerson actor, CancellationToken token) {
            Assert.Equal(ben.UserId, actor.UserId);
            calls++;
            return Task.FromResult(resultId);
        }
        var command = new ConversationReviewCommand(Guid.NewGuid(), source, ConversationReviewKind.PublishBlock,
            Guid.NewGuid(), Guid.NewGuid(), "Reviewed summary");
        Assert.Equal(resultId, await review.RunOnceAsync(command, PublishAsync, default));
        Assert.Equal(resultId, await review.RunOnceAsync(command, PublishAsync, default));
        await Assert.ThrowsAsync<ConversationRejectedException>(() =>
            review.RunOnceAsync(command with { Payload = "Changed" }, PublishAsync, default));
        await Assert.ThrowsAsync<ConversationRejectedException>(() =>
            review.RunOnceAsync(command with { Lifetime = Guid.NewGuid() }, PublishAsync, default));
        var uncertain = command with { Id = Guid.NewGuid(), Kind = ConversationReviewKind.Summary };
        await Assert.ThrowsAsync<TimeoutException>(() =>
            review.RunOnceAsync(uncertain, (_, _) => throw new TimeoutException(), default));
        await Assert.ThrowsAsync<ConversationRejectedException>(() => review.RunOnceAsync(uncertain, PublishAsync, default));
        await b.ChangeMembershipAsync(detail.Summary.MembershipKey, ConversationMembershipChange.Leave);
        await a.ChangeMembershipAsync(Assert.Single(await a.ListAsync()).MembershipKey, ConversationMembershipChange.Invite, ben.UserId);
        await b.ChangeMembershipAsync(Assert.Single(await b.ListAsync()).MembershipKey, ConversationMembershipChange.Accept);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => review.RunOnceAsync(command, PublishAsync, default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => review.SelectAsync(detail.Summary.MembershipKey, 1, 2, default));
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task Concurrent_direct_starts_and_replays_share_one_chat_but_never_share_personal_state() {
        await using var app = await TestApplication.CreateAsync();
        var a = Connect(app, anna);
        var b = Connect(app, ben);
        var c = Connect(app, cara);
        var request = new StartConversation(Guid.NewGuid(), ConversationKind.Direct, "", [ben.UserId]);
        var reverse = new StartConversation(Guid.NewGuid(), ConversationKind.Direct, "", [anna.UserId]);
        var ids = await Task.WhenAll(a.StartAsync(request), b.StartAsync(reverse), a.StartAsync(request));
        var id = Assert.Single(ids.Distinct());
        var annaSummary = Assert.Single(await a.ListAsync());
        var benSummary = Assert.Single(await b.ListAsync());
        Assert.Equal("Ben", annaSummary.Title);
        Assert.Equal("Anna", benSummary.Title);
        Assert.Empty(await c.ListAsync());
        Assert.Null(await c.OpenAsync(id));
        await Assert.ThrowsAsync<ConversationRejectedException>(() => c.SendAsync(new(id, Guid.NewGuid(), "Forged")));
        await Assert.ThrowsAsync<ConversationRejectedException>(() => a.StartAsync(request with { Recipients = [cara.UserId] }));
        await Assert.ThrowsAsync<ConversationRejectedException>(() => b.StartAsync(reverse with {
            Kind = ConversationKind.Group, Title = "Different intent"
        }));
        await Assert.ThrowsAsync<ConversationRejectedException>(() =>
            a.ChangeMembershipAsync(annaSummary.MembershipKey, ConversationMembershipChange.Invite, cara.UserId));

        var post = new SendConversationMessage(id, Guid.NewGuid(), "One");
        var first = Assert.Single((await Task.WhenAll(a.SendAsync(post), a.SendAsync(post))).Distinct());
        await Assert.ThrowsAsync<ConversationRejectedException>(() => a.SendAsync(post with { Body = "Different" }));
        var second = await a.SendAsync(new(id, Guid.NewGuid(), "Two"));
        await b.MarkReadAsync(benSummary.MembershipKey, first);
        await b.SendAsync(new(id, Guid.NewGuid(), "My answer"));
        Assert.Equal(1, await b.UnreadAsync());
        Assert.Equal(1, await a.UnreadAsync());
        await b.MarkReadAsync(benSummary.MembershipKey, second);
        await b.MarkReadAsync(benSummary.MembershipKey, first);
        Assert.Equal(0, await Connect(app, ben).UnreadAsync());
        Assert.Equal(1, await a.UnreadAsync());
        Assert.Equal(0, await c.UnreadAsync());

        await b.ArchiveAsync(benSummary.MembershipKey, true);
        Assert.Empty(await b.ListAsync());
        Assert.True(Assert.Single(await b.ListAsync(archived: true)).Archived);
        Assert.False(Assert.Single(await a.ListAsync()).Archived);
        Assert.NotNull(await b.OpenAsync(id));
        await Task.WhenAll(a.SendAsync(new(id, Guid.NewGuid(), "Three")), a.SendAsync(new(id, Guid.NewGuid(), "Four")));
        Assert.Equal(2, Assert.Single(await b.ListAsync()).UnreadCount);
        Assert.Empty(await b.ListAsync(archived: true));
        Assert.Equal(new long[] { 1, 2, 3, 4, 5 }, (await b.OpenAsync(id))!.Messages.Select(item => item.Sequence));
        await using var scope = app.Services.CreateAsyncScope();
        var shared = scope.ServiceProvider.GetRequiredService<CollaborationService>();
        Assert.Empty((await shared.GetWorkspaceAsync()).Threads);
        Assert.Equal(0, (await shared.GetShellStateAsync()).UnreadCount);
    }

    [Fact]
    public async Task New_membership_excludes_previous_messages_search_results_tags_and_stale_submissions() {
        await using var app = await TestApplication.CreateAsync();
        var a = Connect(app, anna);
        var b = Connect(app, ben);
        var c = Connect(app, cara);
        var d = Connect(app, dana);
        var start = new StartConversation(Guid.NewGuid(), ConversationKind.Group, "Design", [ben.UserId, cara.UserId]);
        var id = await a.StartAsync(start);
        Assert.Equal(id, await a.StartAsync(start with { Recipients = [cara.UserId, ben.UserId] }));
        await Assert.ThrowsAsync<ConversationRejectedException>(() => a.StartAsync(start with { Title = "Different" }));
        var owner = Assert.Single(await a.ListAsync()).MembershipKey;
        await Assert.ThrowsAsync<ConversationRejectedException>(() => a.ChangeMembershipAsync(owner, ConversationMembershipChange.Leave));
        var before = await a.SendAsync(new(id, Guid.NewGuid(), "Before admission"));
        await a.TagAsync(id, before, "Early");
        var invitation = Assert.Single(await b.ListAsync()).MembershipKey;
        Assert.Equal(ConversationMembership.Invited, invitation.State);
        Assert.Null(await b.OpenAsync(id));
        Assert.Empty(await b.SuggestTagsAsync(""));
        Assert.Empty(await b.SearchAsync("Early"));
        Assert.Equal(0, await b.UnreadAsync());
        Assert.Empty(await d.ListAsync());
        Assert.Null(await d.OpenAsync(id));
        await Assert.ThrowsAsync<ConversationRejectedException>(() => b.SendAsync(new(id, Guid.NewGuid(), "Not admitted")));
        await Assert.ThrowsAsync<ConversationRejectedException>(() => b.MarkReadAsync(invitation, before));
        await b.ChangeMembershipAsync(invitation, ConversationMembershipChange.Accept);
        var otherInvitation = Assert.Single(await c.ListAsync()).MembershipKey;
        await c.ChangeMembershipAsync(otherInvitation, ConversationMembershipChange.Accept);
        var first = (await b.OpenAsync(id))!;
        Assert.Empty(first.Messages);
        Assert.False(first.HasOlder);
        Assert.Null(await b.OpenAsync(id, CollaborationMessageWindow.Around(before)));
        await Assert.ThrowsAsync<ConversationRejectedException>(() =>
            b.ChangeMembershipAsync(first.Summary.MembershipKey, ConversationMembershipChange.Invite, dana.UserId));
        await Assert.ThrowsAsync<ConversationRejectedException>(() =>
            b.ChangeMembershipAsync(first.Summary.MembershipKey, ConversationMembershipChange.Remove, cara.UserId, otherInvitation.MembershipId));
        var post = new SendConversationMessage(id, Guid.NewGuid(), "Ben was here", MembershipId: first.Summary.MembershipId);
        var own = await b.SendAsync(post);
        await b.TagAsync(id, own, "Earlier");
        var earlier = await b.SearchPageAsync("Earlier", 0);
        Assert.Equal(first.Summary.MembershipId, Assert.Single(earlier.MembershipIds));
        await b.ChangeMembershipAsync(first.Summary.MembershipKey, ConversationMembershipChange.Leave);
        Assert.False(await b.CanReadSearchPageAsync(earlier.MembershipIds));
        Assert.Empty(await b.ListAsync());
        Assert.Null(await b.OpenAsync(id));
        var gap = await a.SendAsync(new(id, Guid.NewGuid(), "During absence"));
        await a.TagAsync(id, gap, "Absent");
        await a.ChangeMembershipAsync(owner, ConversationMembershipChange.Invite, ben.UserId);
        Assert.Null(await b.OpenAsync(id));
        await b.ChangeMembershipAsync(Assert.Single(await b.ListAsync()).MembershipKey, ConversationMembershipChange.Accept);
        var current = await c.SendAsync(new(id, Guid.NewGuid(), "Welcome back"));
        var rejoined = (await b.OpenAsync(id))!;
        Assert.NotEqual(first.Summary.MembershipId, rejoined.Summary.MembershipId);
        Assert.False(await b.CanReadSearchPageAsync(earlier.MembershipIds));
        Assert.Equal(current, Assert.Single(rejoined.Messages).MessageId);
        Assert.False(rejoined.HasOlder);
        Assert.Equal(1, rejoined.Summary.UnreadCount);
        Assert.Null(await b.OpenAsync(id, CollaborationMessageWindow.Around(gap)));
        Assert.Null(await b.OpenAsync(id, CollaborationMessageWindow.After(1)));
        Assert.Empty((await b.OpenAsync(id, CollaborationMessageWindow.Before(4)))!.Messages);
        Assert.Empty(await b.SuggestTagsAsync(""));
        Assert.Empty(await b.SearchAsync("Absent"));
        Assert.Empty(await b.SearchAsync("Earlier"));
        Assert.Empty((await b.SearchTagsPageAsync(["Earlier", "Absent"], ConversationTagMatch.Any, 0)).Hits);
        Assert.Empty((await b.SearchTaggedChatsPageAsync(["Earlier", "Absent"], ConversationTagMatch.Any, 0)).Hits);
        await Assert.ThrowsAsync<ConversationRejectedException>(() => b.MarkReadAsync(rejoined.Summary.MembershipKey, gap));
        await Assert.ThrowsAsync<ConversationRejectedException>(() => b.MarkReadAsync(first.Summary.MembershipKey, current));
        Assert.Equal(1, await b.UnreadAsync());
        await Assert.ThrowsAsync<ConversationRejectedException>(() => b.TagAsync(id, current, "Cross boundary", 2));
        await Assert.ThrowsAsync<ConversationRejectedException>(() => b.TagManyAsync(id, current, ["Draft", "Plan"], 2));
        Assert.Empty(Assert.Single((await b.OpenAsync(id))!.Messages).Tags);
        await Assert.ThrowsAsync<ConversationRejectedException>(() => b.SendAsync(post with { SubmissionId = Guid.NewGuid() }));
        await Assert.ThrowsAsync<ConversationRejectedException>(() => b.SendAsync(post with { MembershipId = null }));
        await Assert.ThrowsAsync<ConversationRejectedException>(() => b.ArchiveAsync(first.Summary.MembershipKey, true));
        await Assert.ThrowsAsync<ConversationRejectedException>(() =>
            b.ChangeMembershipAsync(first.Summary.MembershipKey, ConversationMembershipChange.Leave));
        Assert.False(Assert.Single(await b.ListAsync()).Archived);
        await a.ChangeMembershipAsync(owner, ConversationMembershipChange.Remove, ben.UserId, rejoined.Summary.MembershipId);
        Assert.Null(await b.OpenAsync(id));
        Assert.Equal(0, await b.UnreadAsync());
        await Assert.ThrowsAsync<ConversationRejectedException>(() => b.ArchiveAsync(rejoined.Summary.MembershipKey, true));
        Assert.Equal(ben, (await a.OpenAsync(id))!.Messages.Single(item => item.MessageId == own).Author);
    }

    [Fact]
    public async Task Tag_search_pages_require_every_original_reader_membership_even_after_rejoining() {
        await using var app = await TestApplication.CreateAsync();
        var a = Connect(app, anna);
        var b = Connect(app, ben);
        const string tag = "Budget";
        var direct = await a.StartAsync(new(Guid.NewGuid(), ConversationKind.Direct, "", [ben.UserId]));
        var quote = await a.SendAsync(new(direct, Guid.NewGuid(), "Requested quote"));
        await a.TagAsync(direct, quote, tag);
        var peer = Assert.Single(await b.ListAsync()).MembershipKey;
        await b.ArchiveAsync(peer, true);
        var group = await a.StartAsync(new(Guid.NewGuid(), ConversationKind.Group, "Launch", [ben.UserId]));
        var owner = (await a.OpenAsync(group))!.Summary.MembershipKey;
        var invitation = Assert.Single(await b.ListAsync()).MembershipKey;
        Assert.False(await b.CanReadSearchPageAsync([invitation.MembershipId]));
        await b.ChangeMembershipAsync(invitation, ConversationMembershipChange.Accept);

        await a.SendAsync(new(group, Guid.NewGuid(), "First estimate"));
        var update = await a.SendAsync(new(group, Guid.NewGuid(), "Updated estimate"));
        await a.TagAsync(group, update, tag, 2);
        var messages = await b.SearchTagsPageAsync([tag], ConversationTagMatch.All, 0);
        var chats = await b.SearchTaggedChatsPageAsync([tag], ConversationTagMatch.All, 0);
        Assert.Equal(3, messages.Hits.Count);
        Assert.Equal(2, chats.Hits.Count);
        foreach (var page in new[] { messages.MembershipIds, chats.MembershipIds }) {
            Assert.Equal(2, page.Count);
            Assert.Contains(peer.MembershipId, page);
            Assert.Contains(invitation.MembershipId, page);
            Assert.True(await b.CanReadSearchPageAsync(page));
            Assert.False(await a.CanReadSearchPageAsync(page));
        }

        await a.ChangeMembershipAsync(owner, ConversationMembershipChange.Remove, ben.UserId, invitation.MembershipId);
        Assert.False(await b.CanReadSearchPageAsync(messages.MembershipIds));
        Assert.True(await b.CanReadSearchPageAsync([peer.MembershipId]));
        await a.ChangeMembershipAsync(owner, ConversationMembershipChange.Invite, ben.UserId);
        var next = Assert.Single(await b.ListAsync()).MembershipKey;
        await b.ChangeMembershipAsync(next, ConversationMembershipChange.Accept);
        Assert.True(await b.CanReadSearchPageAsync([peer.MembershipId, next.MembershipId]));
        Assert.False(await b.CanReadSearchPageAsync(messages.MembershipIds));
        Assert.False(await b.CanReadSearchPageAsync(chats.MembershipIds));
        var visible = await b.SearchTagsPageAsync([tag], ConversationTagMatch.All, 0);
        Assert.Equal(quote, Assert.Single(visible.Hits).MessageId);
        Assert.Equal(peer.MembershipId, Assert.Single(visible.MembershipIds));
    }

    [Fact]
    public async Task Tag_batches_are_atomic_and_normalized_and_match_only_visible_messages() {
        await using var app = await TestApplication.CreateAsync();
        var a = Connect(app, anna);
        var b = Connect(app, ben);
        var c = Connect(app, cara);
        var id = await a.StartAsync(new(Guid.NewGuid(), ConversationKind.Direct, "", [ben.UserId]));
        var first = await a.SendAsync(new(id, Guid.NewGuid(), "Compare the files."));
        var second = await b.SendAsync(new(id, Guid.NewGuid(), "Review the budget."));
        var third = await b.SendAsync(new(id, Guid.NewGuid(), "Separate follow-up."));
        const string files = "Přílohy";
        const string budget = "Roční plán";
        var decomposed = files.Normalize(System.Text.NormalizationForm.FormD);
        await Assert.ThrowsAsync<ConversationRejectedException>(() => a.TagManyAsync(id, second, [files, " "], 2));
        await Assert.ThrowsAsync<ConversationRejectedException>(() => a.TagManyAsync(id, second, [], 2));
        var oversized = Enumerable.Range(0, ConversationLimits.TagBatch + 1).Select(index => $"tag{index}").ToArray();
        await Assert.ThrowsAsync<ConversationRejectedException>(() => a.TagManyAsync(id, second, oversized, 2));
        await Assert.ThrowsAsync<ConversationRejectedException>(() => c.TagManyAsync(id, second, [files, budget]));
        Assert.Empty(await b.SuggestTagsAsync(""));

        await a.TagManyAsync(id, second, [decomposed, "PŘÍLOHY", " Roční   plán "], 2);
        await b.TagManyAsync(id, second, [budget, "přílohy", "Audit"]);
        await b.TagAsync(id, third, "Audit");
        var detail = (await a.OpenAsync(id))!;
        Assert.Equal(2, detail.Messages[0].Tags.Count);
        Assert.Equal(3, detail.Messages[1].Tags.Count);
        Assert.Contains(files, detail.Messages[1].Tags);
        Assert.Contains(budget, detail.Messages[1].Tags);
        Assert.Equal(files, Assert.Single(await b.SuggestTagsAsync("pří")));
        Assert.Empty(await c.SuggestTagsAsync("pří"));
        Assert.Empty((await c.SearchTagsPageAsync([files, "Audit"], ConversationTagMatch.Any, 0)).Hits);
        Assert.Empty((await c.SearchTaggedChatsPageAsync([files, "Audit"], ConversationTagMatch.Any, 0)).Hits);

        var all = await b.SearchTagsPageAsync([budget, decomposed, files], ConversationTagMatch.All, 0);
        Assert.Equal([second, first], all.Hits.Select(hit => hit.MessageId));
        Assert.False(all.HasMore);
        var audit = await b.SearchTagsPageAsync(["audit", budget], ConversationTagMatch.All, 0);
        Assert.Equal(second, Assert.Single(audit.Hits).MessageId);
        var any = await b.SearchTagsPageAsync(["audit", budget], ConversationTagMatch.Any, 0);
        Assert.Equal([third, second, first], any.Hits.Select(hit => hit.MessageId));
        var allChats = await b.SearchTaggedChatsPageAsync(["audit", budget], ConversationTagMatch.All, 0);
        Assert.Equal(new ConversationChatHit(id, anna.DisplayName, 1, ConversationKind.Direct), Assert.Single(allChats.Hits));
        var anyChats = await a.SearchTaggedChatsPageAsync(["audit", budget], ConversationTagMatch.Any, 0);
        Assert.Equal(new ConversationChatHit(id, ben.DisplayName, 3, ConversationKind.Direct), Assert.Single(anyChats.Hits));
        Assert.Empty((await b.SearchTagsPageAsync(["audit", "Roční"], ConversationTagMatch.All, 0)).Hits);
        await Assert.ThrowsAsync<ConversationRejectedException>(() => b.SearchTagsPageAsync([], ConversationTagMatch.Any, 0));
        await Assert.ThrowsAsync<ConversationRejectedException>(() => b.SearchTagsPageAsync(oversized, ConversationTagMatch.All, 0));
    }

    [Fact]
    public async Task Tagged_chats_page_after_grouping_by_conversation_and_order_by_latest_visible_match() {
        await using var app = await TestApplication.CreateAsync();
        var clock = new ShareClock();
        var a = new PrivateConversationService(app.Services.GetRequiredService<IDbContextFactory<PrivateConversationDbContext>>(),
            new Accounts(anna, [anna, ben]), new Links(), clock);
        var b = Connect(app, ben);
        string[] filters = ["Review", "Design"];
        var split = await a.StartAsync(new(Guid.NewGuid(), ConversationKind.Group, "Separate topics", [ben.UserId]));
        foreach (var tag in filters) {
            var message = await a.SendAsync(new(split, Guid.NewGuid(), tag));
            await a.TagAsync(split, message, tag);
        }
        const int size = CollaborationMessageWindow.Size;
        var ids = new List<Guid>();
        for (var index = 0; index <= size; index++) {
            clock.Now = clock.Now.AddMinutes(1);
            var chat = await a.StartAsync(new(Guid.NewGuid(), ConversationKind.Group, $"Release {index}", [ben.UserId]));
            var message = await a.SendAsync(new(chat, Guid.NewGuid(), "Confirm launch."));
            await a.TagManyAsync(chat, message, filters);
            ids.Add(chat);
        }
        clock.Now = clock.Now.AddMinutes(1);
        await a.SendAsync(new(ids[0], Guid.NewGuid(), "Untagged update"));
        var first = await a.SearchTaggedChatsPageAsync(filters, ConversationTagMatch.All, 0);
        var last = await a.SearchTaggedChatsPageAsync(filters, ConversationTagMatch.All, size);
        Assert.True(first.HasMore);
        Assert.Equal(size, first.Hits.Count);
        Assert.Equal(size, first.MembershipIds.Count);
        Assert.DoesNotContain(Assert.Single(last.MembershipIds), first.MembershipIds);
        Assert.True(await a.CanReadSearchPageAsync(first.MembershipIds));
        Assert.True(await a.CanReadSearchPageAsync(last.MembershipIds));
        Assert.False(last.HasMore);
        Assert.Equal(new ConversationChatHit(ids[0], "Release 0", 1, ConversationKind.Group), Assert.Single(last.Hits));
        Assert.Equal(ids.AsEnumerable().Reverse(), first.Hits.Concat(last.Hits).Select(hit => hit.ConversationId));
        var any = await a.SearchTaggedChatsPageAsync(filters, ConversationTagMatch.Any, size);
        Assert.Equal([ids[0], split], any.Hits.Select(hit => hit.ConversationId));
        Assert.Equal(2, any.Hits[^1].Count);
        Assert.Empty((await b.SearchTaggedChatsPageAsync(filters, ConversationTagMatch.Any, 0)).Hits);
    }

    [Fact]
    public async Task Keyset_pages_and_exact_tag_hits_remain_bounded_across_an_append() {
        await using var app = await TestApplication.CreateAsync();
        var a = Connect(app, anna);
        var b = Connect(app, ben);
        var c = Connect(app, cara);
        var id = await a.StartAsync(new(Guid.NewGuid(), ConversationKind.Direct, "", [ben.UserId]));
        var ids = new List<Guid>();
        for (var index = 1; index <= 102; index++) {
            ids.Add(await a.SendAsync(new(id, Guid.NewGuid(), $"Message {index}")));
        }
        var latest = (await b.OpenAsync(id))!;
        Assert.True(latest.HasOlder);
        Assert.False(latest.HasNewer);
        Assert.Equal(ids.Skip(52), latest.Messages.Select(message => message.MessageId));
        await a.SendAsync(new(id, Guid.NewGuid(), "New tail"));
        var previous = (await b.OpenAsync(id, CollaborationMessageWindow.Before(latest.Messages[0].Sequence)))!;
        Assert.Equal(ids.Skip(2).Take(50), previous.Messages.Select(message => message.MessageId));
        Assert.True(previous.HasOlder);
        Assert.True(previous.HasNewer);
        Assert.Equal(103, await b.UnreadAsync());
        await b.MarkReadAsync(latest.Summary.MembershipKey, latest.Messages[^1].MessageId);
        Assert.Equal(1, await b.UnreadAsync());
        var tag = "  Silový   pohon ";
        await a.TagAsync(id, ids[29], tag, 3);
        await b.TagAsync(id, ids[29], "SILOVÝ POHON", 3);
        Assert.Equal("Silový pohon", Assert.Single(await b.SuggestTagsAsync("silov")));
        var hits = await b.SearchAsync("silový pohon");
        Assert.Equal(ids.Skip(27).Take(3).Reverse(), hits.Select(item => item.MessageId));
        Assert.Empty(await c.SearchAsync(tag));
        Assert.Empty(await c.SuggestTagsAsync(""));
        await Assert.ThrowsAsync<ConversationRejectedException>(() => c.TagAsync(id, ids[29], tag));
        await Assert.ThrowsAsync<ConversationRejectedException>(() => a.TagAsync(id, ids[29], tag, 51));
        var around = (await b.OpenAsync(id, CollaborationMessageWindow.Around(hits[0].MessageId)))!;
        Assert.Equal(50, around.Messages.Count);
        Assert.Equal(hits[0].MessageId, around.Messages[25].MessageId);
        Assert.Equal("Silový pohon", Assert.Single(around.Messages[25].Tags));
        Assert.Null(await b.OpenAsync(id, CollaborationMessageWindow.Around(Guid.NewGuid())));

        string[] filters = ["Review", "Design"];
        await a.TagManyAsync(id, ids[49], filters, 50);
        await a.TagManyAsync(id, ids[51], filters, 2);
        foreach (var match in new[] { ConversationTagMatch.All, ConversationTagMatch.Any }) {
            var first = await b.SearchTagsPageAsync(filters, match, 0);
            Assert.True(first.HasMore);
            Assert.Equal(50, first.Hits.Count);
            var next = await b.SearchTagsPageAsync(filters, match, first.Hits.Count);
            Assert.False(next.HasMore);
            Assert.Equal(ids.Take(52).Reverse(), first.Hits.Concat(next.Hits).Select(hit => hit.MessageId));
            var chats = await b.SearchTaggedChatsPageAsync(filters, match, 0);
            Assert.Equal(52, Assert.Single(chats.Hits).Count);
            Assert.False(chats.HasMore);
        }
    }

    [Fact]
    public async Task Stale_invitation_and_owner_confirmation_cannot_mutate_a_replacement_membership() {
        await using var app = await TestApplication.CreateAsync();
        var a = Connect(app, anna);
        var b = Connect(app, ben);
        var id = await a.StartAsync(new(Guid.NewGuid(), ConversationKind.Group, "Review", [ben.UserId]));
        var group = (await a.OpenAsync(id))!;
        var owner = group.Summary.MembershipKey;
        var old = Assert.Single(await b.ListAsync()).MembershipKey;
        var target = Assert.Single(group.Members, member => member.Person.UserId == ben.UserId);
        Assert.Equal(old.MembershipId, target.MembershipId);
        await a.ChangeMembershipAsync(owner, ConversationMembershipChange.Remove, ben.UserId, target.MembershipId);
        await a.ChangeMembershipAsync(owner, ConversationMembershipChange.Invite, ben.UserId);
        var invitation = Assert.Single(await b.ListAsync()).MembershipKey;
        Assert.NotEqual(old.MembershipId, invitation.MembershipId);
        await Assert.ThrowsAsync<ConversationRejectedException>(() =>
            b.ChangeMembershipAsync(old, ConversationMembershipChange.Accept));
        await Assert.ThrowsAsync<ConversationRejectedException>(() =>
            b.ChangeMembershipAsync(old, ConversationMembershipChange.Leave));
        await Assert.ThrowsAsync<ConversationRejectedException>(() =>
            a.ChangeMembershipAsync(owner, ConversationMembershipChange.Remove, ben.UserId, target.MembershipId));
        await Assert.ThrowsAsync<ConversationRejectedException>(() =>
            a.ChangeMembershipAsync(owner, ConversationMembershipChange.Remove, ben.UserId));
        Assert.Null(await b.OpenAsync(id));
        await b.ChangeMembershipAsync(invitation, ConversationMembershipChange.Accept);
        await Assert.ThrowsAsync<ConversationRejectedException>(() =>
            b.ChangeMembershipAsync(invitation, ConversationMembershipChange.Leave));
        var active = (await b.OpenAsync(id))!;
        Assert.Equal(invitation.MembershipId, active.Summary.MembershipId);
        Assert.All(active.Members, member => Assert.Null(member.MembershipId));
    }

    [Fact]
    public async Task References_are_authorized_on_every_read_and_revocation_during_resolution_discards_the_page() {
        await using var app = await TestApplication.CreateAsync();
        var target = new ConversationReference(ConversationTargetKind.Node, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var author = new Links { Allowed = target };
        var viewer = new Links();
        var a = Connect(app, anna, author);
        var b = Connect(app, ben, viewer);
        var id = await a.StartAsync(new(Guid.NewGuid(), ConversationKind.Group, "Links", [ben.UserId]));
        var owner = Assert.Single(await a.ListAsync()).MembershipKey;
        var invitation = Assert.Single(await b.ListAsync()).MembershipKey;
        await b.ChangeMembershipAsync(invitation, ConversationMembershipChange.Accept);
        var send = new SendConversationMessage(id, Guid.NewGuid(), "Open the node", target);
        var message = await a.SendAsync(send);
        Assert.Equal(message, await a.SendAsync(send));
        Assert.Null(Assert.Single((await b.OpenAsync(id))!.Messages).Reference);
        await Assert.ThrowsAsync<ConversationRejectedException>(() => b.SendAsync(send));
        viewer.Allowed = target;
        Assert.Equal(target, Assert.Single((await b.OpenAsync(id))!.Messages).Reference);
        author.Allowed = null;
        await Assert.ThrowsAsync<ConversationRejectedException>(() => a.SendAsync(send));
        var incomplete = target with { LifetimeId = null };
        author.Allowed = incomplete;
        await Assert.ThrowsAsync<ConversationRejectedException>(() =>
            a.SendAsync(send with { SubmissionId = Guid.NewGuid(), Reference = incomplete }));
        viewer.OnResolve = () => a.ChangeMembershipAsync(owner, ConversationMembershipChange.Remove, ben.UserId, invitation.MembershipId);
        Assert.Null(await b.OpenAsync(id));
        Assert.Empty(await b.ListAsync());
    }

    [Fact]
    public async Task Task_receipt_retries_files_and_link_and_never_reissues_an_uncertain_create() {
        await using var app = await TestApplication.CreateAsync();
        var links = new Links();
        var a = Connect(app, anna, links);
        var id = await a.StartAsync(new(Guid.NewGuid(), ConversationKind.Direct, "", [ben.UserId]));
        var destination = new Destination();
        var request = new ConversationTaskRequest(Guid.NewGuid(), id, (await a.OpenAsync(id))!.Summary.MembershipId,
            Guid.NewGuid(), Guid.NewGuid(), "Confirm delivery", DateTimeOffset.UtcNow, TimeSpan.FromHours(1));
        ConversationTaskOperations Reopen() => new(app.Services.GetRequiredService<IDbContextFactory<PrivateConversationDbContext>>(),
            new Accounts(anna, [anna, ben]), Connect(app, anna, links), NullLogger<ConversationTaskOperations>.Instance);
        destination.FileFailure = true;
        var saved = await Assert.ThrowsAsync<ConversationRejectedException>(() => Reopen().CreateAsync(request, destination));
        Assert.Contains("Task saved", saved.Message);
        Assert.Equal(1, destination.Created);
        Assert.Empty((await a.OpenAsync(id))!.Messages);
        destination.FileFailure = false;
        var pending = await Reopen().CreateAsync(request, destination);
        Assert.Equal(destination.TaskId, pending.TaskId);
        Assert.False(pending.Linked);
        Assert.Empty((await a.OpenAsync(id))!.Messages);
        links.Allowed = new(ConversationTargetKind.Task, pending.TaskId, request.ProjectId, request.LifetimeId);
        Assert.True((await Reopen().CreateAsync(request, destination)).Linked);
        Assert.True((await Reopen().CreateAsync(request, destination)).Linked);
        Assert.Equal(1, destination.Created);
        Assert.Equal(links.Allowed, Assert.Single((await a.OpenAsync(id))!.Messages).Reference);
        await Assert.ThrowsAsync<ConversationRejectedException>(() =>
            Reopen().CreateAsync(request with { Title = "Different" }, destination));
        await Assert.ThrowsAsync<ConversationRejectedException>(() =>
            Reopen().CreateAsync(request with { LifetimeId = Guid.NewGuid() }, destination));
        var uncertain = request with { OperationId = Guid.NewGuid() };
        destination.LoseConfirmation = true;
        await Assert.ThrowsAsync<ConversationRejectedException>(() => Reopen().CreateAsync(uncertain, destination));
        destination.LoseConfirmation = false;
        await Assert.ThrowsAsync<ConversationRejectedException>(() => Reopen().CreateAsync(uncertain, destination));
        Assert.Equal(2, destination.Created);
        destination.RevokeDuringCreate = true;
        await Assert.ThrowsAsync<ConversationRejectedException>(() =>
            Reopen().CreateAsync(request with { OperationId = Guid.NewGuid() }, destination));
        Assert.Equal(2, destination.Created);
    }

    private sealed class Destination : IConversationTaskDestination {
        public Guid TaskId { get; } = Guid.NewGuid();
        public int Created { get; private set; }
        public bool FileFailure { get; set; }
        public bool LoseConfirmation { get; set; }
        public bool RevokeDuringCreate { get; set; }
        private bool denied;

        public ValueTask AuthorizeAsync(Guid userId, CancellationToken token) =>
            denied ? throw new UnauthorizedAccessException() : ValueTask.CompletedTask;

        public async Task<string> CreateAsync(ConversationPerson actor, Func<CancellationToken, ValueTask> authorizeCommit,
            CancellationToken token) {
            denied = RevokeDuringCreate;
            await authorizeCommit(token);
            Created++;
            return LoseConfirmation ? throw new IOException("Lost confirmation") : TaskId.ToString("N");
        }

        public async Task AttachAsync(string node, Guid taskId, Func<CancellationToken, ValueTask> authorize, CancellationToken token) {
            await authorize(token);
            if (FileFailure) {
                throw new IOException("File unavailable");
            }
        }

        public Task<Guid?> ResolveAsync(string taskNodeId, CancellationToken token) =>
            Task.FromResult<Guid?>(taskNodeId == TaskId.ToString("N") ? TaskId : null);
    }

    private sealed class Accounts(ConversationPerson actor, ConversationPerson[] directory) : IConversationAccounts {
        public Task<ConversationPerson> RequireCurrentAsync(CancellationToken token = default) => Task.FromResult(actor);
        public Task<ConversationPerson?> FindAsync(Guid userId, CancellationToken token = default) =>
            Task.FromResult(directory.SingleOrDefault(item => item.UserId == userId));

        public Task<IReadOnlyList<ConversationPerson>> SearchAsync(string query, CancellationToken token = default) =>
            Task.FromResult<IReadOnlyList<ConversationPerson>>(directory);
    }

    private sealed class Links : IConversationLinks {
        public ConversationReference? Allowed { get; set; }
        public Func<Task>? OnResolve { get; set; }

        public async Task<ConversationLink?> ResolveAsync(ConversationReference reference, CancellationToken token = default) {
            if (OnResolve is not null) {
                await OnResolve();
            }
            return Allowed == reference ? new(reference, "Authorized node", "/node") : null;
        }

        public Task<IReadOnlyList<ConversationLink>> SearchAsync(string query, CancellationToken token = default) =>
            Task.FromResult<IReadOnlyList<ConversationLink>>([]);
    }
}
