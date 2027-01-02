using CanDoItAll.AppComponents.Navigation;
using CanDoItAll.Collaboration.UI;
using CanDoItAll.Modules.Collaboration;
using CanDoItAll.Modules.Collaboration.Pages;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Logging.Abstractions;

namespace CanDoItAll.Tests.Unit.Collaboration;

public sealed class PrivateConversationSessionTests {
    private sealed class SearchClock : TimeProvider {
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public TimeSpan Elapsed { get; set; }
        public override long GetTimestamp() => Elapsed.Ticks;
    }

    private sealed class Limits : IConversationSearchPolicy {
        public ConversationSearchPolicy Current { get; set; } = new();
    }

    [Fact]
    public async Task Closing_a_restored_search_returns_to_the_original_folder_and_page_without_losing_the_draft() {
        var store = new Owner();
        using var session = store.Session();
        await session.ListAsync(true, CollaborationListWindow.Size);
        await session.SelectAsync(store.First.Summary.ConversationId);
        session.Composer!.Body = "Unsent";
        await session.ShowAsync(ConversationPanel.Search);
        session.Picker.Tags.Add(["Review"]);
        await session.FindAsync(session.Picker);
        var archived = new ConversationLocationCodec().Normalize(store.Published);
        await session.ListAsync(false, 0);
        Assert.False(session.Archived);
        Assert.Null(session.SearchPanel);
        await session.ApplyAsync(archived);
        Assert.Single(session.SearchPanel!.Results.Hits);
        await session.ShowAsync(ConversationPanel.None);
        Assert.True(session.Archived);
        Assert.Equal(CollaborationListWindow.Size, session.Offset);
        Assert.Equal("Unsent", session.Composer!.Body);
        Assert.Equal(1, store.Searches);
    }

    [Fact]
    public async Task Four_pages_survive_previews_modal_close_and_back_without_repeating_search() {
        var store = new Owner();
        using var session = store.Session();
        var id = store.First.Summary.ConversationId;
        await session.SelectAsync(id);
        session.Composer!.Body = "Resume here";
        await session.ShowAsync(ConversationPanel.Search);
        var picker = session.Picker;
        picker.Tags.Add(["přílohy", "review & test"]);
        picker.Match = ConversationTagMatch.Any;
        for (var page = 0; page < 4; page++) {
            await session.FindAsync(picker, page * CollaborationMessageWindow.Size);
        }
        var messages = store.Published;
        var position = picker.ResultPosition;
        picker.ResultTab = ConversationResultTab.Chats;
        await session.FindAsync(picker, 2 * CollaborationMessageWindow.Size);
        var chats = store.Published;
        Assert.Equal(4, chats.Search!.MessagePage);
        Assert.Equal(3, chats.Search.ChatPage);
        await session.SelectAsync(store.Second.Summary.ConversationId);
        Assert.Same(picker, session.Picker);
        await session.ShowAsync(ConversationPanel.Link);
        Assert.Same(picker, session.SearchPanel);
        await session.ShowAsync(ConversationPanel.None);
        Assert.Same(picker, session.Picker);
        await session.ApplyAsync(messages);
        await session.SelectAsync(id, store.First.Messages[0].MessageId);
        await session.PollAsync();
        Assert.Equal("Resume here", session.Composer!.Body);
        Assert.Equal(position, session.Picker.ResultPosition);
        Assert.Equal(3 * CollaborationMessageWindow.Size, session.Picker.HitOffset);
        await session.ShowAsync(ConversationPanel.None);
        Assert.Null(store.Published.Search);
        await session.ApplyAsync(chats);
        Assert.Equal(ConversationResultTab.Chats, session.Picker.ResultTab);
        Assert.Equal(2 * CollaborationMessageWindow.Size, session.Picker.HitOffset);
        Assert.Equal(5, store.Searches);
        Assert.True(store.PageChecks >= 5);
    }

    [Fact]
    public async Task Search_links_are_private_and_restore_the_requested_window_directly_on_reload() {
        var store = new Owner();
        using var session = store.Session();
        await session.ApplyAsync(new());
        await session.ShowAsync(ConversationPanel.Search);
        session.Picker.Tags.Add(["internal", "červen & červenec", "marker:urgent"]);
        session.Picker.Match = ConversationTagMatch.Any;
        await session.FindAsync(session.Picker, 3 * CollaborationMessageWindow.Size);
        var codec = new ConversationLocationCodec();
        var route = codec.Href(PrivateConversationsPage.RoutePath, store.Published);
        Assert.DoesNotContain("internal", route, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("messagePage=4", route);
        Assert.Contains("tagMatch=any", route);
        Assert.Null(codec.Read(route + "&messagePage=2").Search);
        Assert.Null(codec.Read(route + "&chatPage=999999999").Search);
        Assert.Null(codec.Read(route.Replace("tagMatch=any", "tagMatch=invalid", StringComparison.Ordinal)).Search);
        var restored = codec.Read(route);
        using var cold = store.Session();
        await cold.ApplyAsync(restored);
        Assert.Equal(session.Picker.Tags.Selected, cold.Picker.Tags.Selected);
        Assert.Equal(3 * CollaborationMessageWindow.Size, cold.Picker.HitOffset);
        Assert.Equal(2, store.Searches);
        store.Current = new(Guid.NewGuid(), "Different account");
        await cold.PollAsync();
        Assert.Null(cold.SearchPanel);
        Assert.Null(store.Published.Search);
        Assert.NotNull(cold.Error);
        Assert.Equal(2, store.Searches);
    }

    [Fact]
    public async Task Search_cache_compares_the_whole_normalized_set_mode_and_page_with_absolute_expiry() {
        var store = new Owner();
        var timer = new SearchClock();
        var limits = new Limits();
        using var session = store.Session(timer, limits);
        await session.ApplyAsync(new());
        await session.ShowAsync(ConversationPanel.Search);
        var picker = session.Picker;
        picker.Tags.Add(["Release", "Přílohy"]);
        await session.FindAsync(picker);
        picker.Tags.Replace(["Release", "Review"]);
        await session.FindAsync(picker);
        picker.Tags.Replace(["PŘÍLOHY", "release"]);
        await session.FindAsync(picker);
        Assert.Equal(2, store.Searches);
        picker.Match = ConversationTagMatch.Any;
        await session.FindAsync(picker);
        Assert.Equal(3, store.Searches);
        timer.Elapsed = TimeSpan.FromSeconds(limits.Current.LifetimeSeconds - 1);
        await session.PollAsync();
        Assert.Equal(3, store.Searches);
        timer.Elapsed += TimeSpan.FromSeconds(1);
        await session.PollAsync();
        Assert.Equal(4, store.Searches);
        limits.Current = new() { MaxPages = 1 };
        await session.PollAsync();
        await session.FindAsync(picker, CollaborationMessageWindow.Size);
        await session.FindAsync(picker);
        Assert.Equal(7, store.Searches);
        await session.RefreshAsync();
        Assert.Equal(8, store.Searches);
    }

    [Fact]
    public async Task Editing_a_filter_does_not_expose_revoked_matches_or_run_the_uncommitted_filter_on_poll() {
        var store = new Owner();
        using var session = store.Session();
        await session.ApplyAsync(new());
        await session.ShowAsync(ConversationPanel.Search);
        var picker = session.Picker;
        picker.Tags.Add(["Review"]);
        await session.FindAsync(picker);
        picker.Tags.Pending = "unsent";
        store.Revoked = true;
        await session.PollAsync();
        Assert.Equal("unsent", picker.Tags.Pending);
        picker.Tags.Pending = "";
        Assert.True(picker.HasCurrentHits);
        Assert.Empty(picker.Results.Hits);
        Assert.Equal(2, store.Searches);
        Assert.Equal(1, store.PageChecks);
    }

    [Fact]
    public async Task A_late_read_cannot_replace_the_selected_chat_or_retained_reply() {
        var store = new Owner();
        using var session = store.Session();
        await session.ApplyAsync(new(store.First.Summary.ConversationId));
        var draft = session.Composer!;
        draft.Body = "Retained only within A";
        var pending = new TaskCompletionSource<ConversationDetail?>(TaskCreationOptions.RunContinuationsAsynchronously);
        store.Next = pending.Task;
        var delayed = session.PollAsync();
        await session.SelectAsync(store.Second.Summary.ConversationId);
        Assert.NotSame(draft, session.Composer);
        pending.SetResult(store.First);
        await delayed;
        Assert.Same(store.Second, session.Detail);
        await session.SelectAsync(store.First.Summary.ConversationId);
        Assert.Same(draft, session.Composer);
        Assert.Equal("Retained only within A", session.Composer!.Body);
    }

    [Fact]
    public async Task Restore_uses_the_visible_message_and_offset_only_for_the_same_membership() {
        var store = new Owner();
        using var session = store.Session();
        var first = store.First.Summary;
        var visible = Assert.Single(store.First.Messages).MessageId;
        await session.SelectAsync(first.ConversationId);
        session.Remember(first.MembershipId, visible, -42.5);
        await session.SelectAsync(store.Second.Summary.ConversationId);
        session.Remember(first.MembershipId, visible, -99);
        Assert.Null(session.Position);
        await session.SelectAsync(first.ConversationId);
        Assert.Equal(CollaborationMessageWindow.Around(visible), store.Window);
        Assert.Equal(new ConversationPosition(first.MembershipId, visible, -42.5), session.Position);
        session.Remember(first.MembershipId, Guid.NewGuid(), -77);
        Assert.Equal(-42.5, session.Position!.Offset);

        await session.SelectAsync(store.Second.Summary.ConversationId);
        store.First = store.First with { Summary = first with { MembershipId = Guid.NewGuid() } };
        await session.SelectAsync(first.ConversationId);
        Assert.Equal(CollaborationMessageWindow.Latest, store.Window);
        Assert.Null(session.Position);
        session.Remember(store.First.Summary.MembershipId, visible, -9);
        await session.SelectAsync(first.ConversationId, visible);
        Assert.Null(session.Position);
        Assert.Equal(visible, session.Anchor);
    }

    [Fact]
    public async Task A_visible_earlier_attachment_and_a_new_arrival_refresh_together_when_pages_are_merged() {
        var store = new Owner();
        var first = Assert.Single(store.First.Messages);
        var history = Enumerable.Range(1, CollaborationMessageWindow.Size * 2)
            .Select(sequence => first with { Sequence = sequence, MessageId = Guid.NewGuid() }).ToArray();
        store.First = store.First with { Messages = history };
        using var session = store.Session();
        await session.SelectAsync(store.First.Summary.ConversationId);
        session.Remember(store.First.Summary.MembershipId, history[10].MessageId, 0);
        var updated = history[10] with { Attachment = new("report.txt", null) };
        var arrival = first with { Sequence = history.Length + 1, MessageId = Guid.NewGuid() };
        var changed = store.First.Summary with { UpdatedAtUtc = DateTimeOffset.UnixEpoch.AddMinutes(1) };
        store.Next = Task.FromResult<ConversationDetail?>(store.First with {
            Summary = changed, Messages = [updated, .. history.Skip(11).Take(CollaborationMessageWindow.Size - 1)],
            HasOlder = true, HasNewer = true
        });
        store.First = store.First with {
            Summary = changed, Messages = [.. history.TakeLast(CollaborationMessageWindow.Size - 1), arrival], HasOlder = true
        };

        await session.PollAsync();

        Assert.Same(updated, session.Detail!.Messages.Single(item => item.MessageId == updated.MessageId));
        Assert.Same(arrival, session.Detail.Messages[^1]);
        Assert.False(session.Detail.HasNewer);
        Assert.Equal(updated.MessageId, session.Position!.MessageId);
    }

    [Fact]
    public async Task Refresh_of_a_historical_page_updates_recovered_files_without_losing_the_draft_or_anchor() {
        var store = new Owner();
        var first = Assert.Single(store.First.Messages);
        var history = Enumerable.Range(1, CollaborationMessageWindow.Size * 2)
            .Select(sequence => first with { Sequence = sequence, MessageId = Guid.NewGuid() }).ToArray();
        var visible = history[40];
        store.First = store.First with { Messages = history, HasNewer = true };
        using var session = store.Session();
        await session.SelectAsync(store.First.Summary.ConversationId, history[0].MessageId);
        session.Remember(store.First.Summary.MembershipId, visible.MessageId, -12);
        var draft = session.Composer!;
        draft.Body = "Private notes";
        var updated = visible with { Attachment = new("report.txt", null), Tags = ["Reviewed"] };
        store.First = store.First with {
            Messages = [updated, .. history.Skip(41).Take(CollaborationMessageWindow.Size - 1)],
            HasOlder = true
        };
        await session.PollAsync();
        Assert.Equal(CollaborationMessageWindow.Before(visible.Sequence + CollaborationMessageWindow.Size), store.Window);
        Assert.Same(updated, session.Detail!.Messages[40]);
        Assert.True(session.Detail.HasNewer);
        Assert.Equal(history.Length, session.Detail.Messages.Count);
        Assert.Equal(history[0].MessageId, session.Anchor);
        Assert.Equal(visible.MessageId, session.Position!.MessageId);
        Assert.Same(draft, session.Composer);
        Assert.Equal("Private notes", session.Composer!.Body);

        store.First = store.First with { Summary = store.First.Summary with { MembershipId = Guid.NewGuid() }, Messages = [], HasNewer = false };
        await session.PollAsync();
        Assert.Equal(CollaborationMessageWindow.Latest, store.Window);
        Assert.Empty(session.Detail!.Messages);
        Assert.Null(session.Anchor);
        Assert.Null(session.Position);
        Assert.False(session.Dirty);
    }

    [Fact]
    public async Task New_membership_and_lost_access_invalidate_prior_history_draft_picker_and_commands() {
        var store = new Owner();
        using var session = store.Session();
        await session.ApplyAsync(new(store.First.Summary.ConversationId));
        var old = session.Composer!;
        old.Body = "unsent";
        await session.ShowAsync(ConversationPanel.Members);
        store.First = store.First with { Summary = store.First.Summary with { MembershipId = Guid.NewGuid() }, Messages = [] };
        await session.PollAsync();
        Assert.Empty(session.Detail!.Messages);
        Assert.NotSame(old, session.Composer);
        Assert.Equal(ConversationPanel.None, session.Picker.Panel);
        await session.SendAsync(old);
        Assert.Empty(store.Submissions);
        store.Revoked = true;
        await session.PollAsync();
        Assert.Null(session.Detail);
        Assert.Null(session.Composer);
        Assert.DoesNotContain(session.Items, item => item.ConversationId == store.First.Summary.ConversationId);
        store.Denied = true;
        await session.PollAsync();
        Assert.Null(session.Actor);
        Assert.Empty(session.Items);
    }

    [Fact]
    public async Task Identity_change_during_a_read_clears_the_session_before_any_results_are_published() {
        var store = new Owner();
        using var session = store.Session();
        await session.ApplyAsync(new(store.First.Summary.ConversationId));
        session.Composer!.Body = "Private draft";
        var pending = new TaskCompletionSource<ConversationDetail?>(TaskCreationOptions.RunContinuationsAsynchronously);
        store.Next = pending.Task;
        var poll = session.PollAsync();
        store.Current = new(Guid.NewGuid(), "Other member");
        pending.SetResult(store.First);
        await poll;
        Assert.Null(session.Actor);
        Assert.Null(session.Detail);
        Assert.Empty(session.Items);
        Assert.False(session.Dirty);
    }

    [Fact]
    public async Task A_command_cannot_be_submitted_under_a_different_identity_before_the_next_poll() {
        var store = new Owner();
        using var session = store.Session();
        await session.ApplyAsync(new(store.First.Summary.ConversationId));
        var composer = session.Composer!;
        composer.Body = "Private draft";
        store.Current = new(Guid.NewGuid(), "Other member");
        await session.SendAsync(composer);
        Assert.Empty(store.Submissions);
        Assert.Null(session.Actor);
        Assert.Null(session.Detail);
        Assert.Empty(session.Items);
        Assert.False(session.Dirty);
    }

    [Fact]
    public async Task Manual_refresh_after_removal_also_rechecks_visible_search_results() {
        var store = new Owner();
        using var session = store.Session();
        await session.ApplyAsync(new(store.First.Summary.ConversationId));
        await session.ShowAsync(ConversationPanel.Search);
        session.Picker.Tags.Add(["Release"]);
        await session.FindAsync(session.Picker);
        Assert.Single(session.Picker.Results.Hits);
        store.Revoked = true;
        await session.RefreshAsync();
        Assert.Null(session.Detail);
        Assert.Empty(session.Picker.Results.Hits);
    }

    [Fact]
    public async Task A_delayed_message_page_cannot_replace_grouped_chats_or_advance_their_page() {
        var store = new Owner();
        using var session = store.Session();
        await session.SelectAsync(store.First.Summary.ConversationId);
        await session.ShowAsync(ConversationPanel.Search);
        var picker = session.Picker;
        picker.Tags.Add(["Release"]);
        await session.FindAsync(picker);
        var delayed = new TaskCompletionSource<ConversationHitPage>(TaskCreationOptions.RunContinuationsAsynchronously);
        store.NextSearch = delayed.Task;
        var older = session.FindAsync(picker, CollaborationMessageWindow.Size);
        Assert.Null(store.NextSearch);
        picker.ResultTab = ConversationResultTab.Chats;
        await session.FindAsync(picker, picker.HitOffset);
        delayed.SetResult(new([], false));
        await older;

        Assert.True(picker.HasCurrentHits);
        Assert.Equal(ConversationResultTab.Chats, picker.AppliedTab);
        Assert.Equal(store.First.Summary.ConversationId, Assert.Single(picker.ChatResults.Hits).ConversationId);
        Assert.Equal(0, picker.HitOffset);
        Assert.False(session.Loading);
    }

    [Fact]
    public async Task Going_back_in_tag_results_supersedes_a_slow_refresh_of_the_second_page() {
        var store = new Owner();
        using var session = store.Session();
        await session.SelectAsync(store.First.Summary.ConversationId);
        session.Composer!.Body = "Keep this draft";
        await session.ShowAsync(ConversationPanel.Search);
        var picker = session.Picker;
        picker.Tags.Add(["Release"]);
        await session.FindAsync(picker, CollaborationMessageWindow.Size);
        var delayed = new TaskCompletionSource<ConversationHitPage>(TaskCreationOptions.RunContinuationsAsynchronously);
        store.NextSearch = delayed.Task;
        var refresh = session.RefreshAsync();
        Assert.True(session.Loading);
        Assert.Equal(CollaborationMessageWindow.Size, store.SearchOffset);
        Assert.Null(store.NextSearch);
        await session.FindAsync(picker);
        delayed.SetResult(new([], false));
        await refresh;

        Assert.False(session.Loading);
        Assert.Equal(0, store.SearchOffset);
        Assert.Equal(0, session.Picker.HitOffset);
        Assert.Single(session.Picker.Results.Hits);
        Assert.Equal("Keep this draft", session.Composer!.Body);
    }

    [Fact]
    public async Task Send_waits_for_attachment_selection_or_explicit_close() {
        var store = new Owner();
        using var session = store.Session();
        await session.ApplyAsync(new(store.First.Summary.ConversationId));
        var draft = session.Composer!;
        draft.Body = "See project";
        await session.ShowAsync(ConversationPanel.Link);
        await session.SendAsync(draft);
        Assert.Empty(store.Submissions);
        Assert.Same(draft, session.Composer);
        draft.Reference = new(ConversationTargetKind.Project, Guid.NewGuid(), LifetimeId: Guid.NewGuid());
        await session.ShowAsync(ConversationPanel.None);
        await session.SendAsync(draft);
        Assert.Equal(draft.Reference, Assert.Single(store.Submissions).Reference);
    }

    [Fact]
    public async Task Sending_from_old_history_returns_to_the_tail_and_retires_only_the_submitted_draft() {
        var store = new Owner();
        var initial = store.First;
        var visible = Assert.Single(initial.Messages);
        store.First = initial with { HasNewer = true };
        using var session = store.Session();
        await session.SelectAsync(initial.Summary.ConversationId, visible.MessageId);
        session.Remember(initial.Summary.MembershipId, visible.MessageId, -16);
        var draft = session.Composer!;
        draft.Body = "Send this version";
        draft.Reference = visible.Reference;
        var pending = new TaskCompletionSource<Guid>(TaskCreationOptions.RunContinuationsAsynchronously);
        store.PendingSend = pending.Task;
        var send = session.SendAsync(draft);
        Assert.Equal("Send this version", Assert.Single(store.Submissions).Body);
        draft.Body = "Typed before the UI locked";
        var reply = visible with { Sequence = 102, MessageId = Guid.NewGuid(), Body = "Send this version" };
        store.First = initial with { HasOlder = true, Messages = [reply] };
        pending.SetResult(reply.MessageId);
        await send;
        Assert.Equal(CollaborationMessageWindow.Latest, store.Window);
        Assert.Same(reply, Assert.Single(session.Detail!.Messages));
        Assert.Null(session.Anchor);
        Assert.Null(session.Position);
        Assert.Equal(1, session.JumpVersion);
        Assert.Equal("Typed before the UI locked", session.Composer!.Body);
        Assert.NotEqual(draft.SubmissionId, session.Composer.SubmissionId);
        Assert.Null(session.Composer.Reference);
    }

    [Fact]
    public async Task An_accepted_reply_cannot_replace_the_draft_or_scroll_position_in_another_conversation() {
        var store = new Owner();
        using var session = store.Session();
        await session.SelectAsync(store.First.Summary.ConversationId);
        var draft = session.Composer!;
        draft.Body = "First chat";
        var pending = new TaskCompletionSource<Guid>(TaskCreationOptions.RunContinuationsAsynchronously);
        store.PendingSend = pending.Task;
        var send = session.SendAsync(draft);
        draft.Body = "Next draft in the first chat";
        var next = Assert.Single(store.Second.Messages);
        await session.SelectAsync(store.Second.Summary.ConversationId, next.MessageId);
        session.Composer!.Body = "Second chat";
        pending.SetResult(Guid.NewGuid());
        await send;
        Assert.Equal("Second chat", session.Composer.Body);
        Assert.Equal(next.MessageId, session.Anchor);
        Assert.Equal(0, session.JumpVersion);
        await session.SelectAsync(store.First.Summary.ConversationId);
        Assert.Equal("Next draft in the first chat", session.Composer!.Body);
        Assert.NotEqual(draft.SubmissionId, session.Composer.SubmissionId);
    }

    [Fact]
    public async Task Uncertain_send_reuses_identity_and_successful_send_is_retired_before_a_failed_read() {
        var store = new Owner { FailSend = true };
        using var session = store.Session();
        await session.ApplyAsync(new(store.First.Summary.ConversationId));
        var draft = session.Composer!;
        draft.Body = "One human message";
        await session.SendAsync(draft);
        Assert.True(draft.Unconfirmed);
        store.FailSend = false;
        store.FailRead = true;
        await session.SendAsync(draft);
        Assert.NotNull(session.Error);
        store.FailRead = false;
        await session.RefreshAsync();
        Assert.NotSame(draft, session.Composer);
        Assert.False(session.Dirty);
        Assert.Equal(2, store.Submissions.Count);
        Assert.Equal(store.Submissions[0], store.Submissions[1]);
        Assert.Equal(store.First.Summary.MembershipId, store.Submissions[0].MembershipId);
    }

    [Fact]
    public async Task Following_a_tag_requests_its_exact_window_and_attachment_open_rechecks_access() {
        var store = new Owner();
        using var session = store.Session();
        var entry = Assert.Single(store.First.Messages);
        await session.SelectAsync(store.First.Summary.ConversationId, entry.MessageId);
        Assert.Equal(CollaborationMessageWindow.Around(entry.MessageId), store.Window);
        await session.OpenLinkAsync(entry);
        Assert.Null(store.Route);
        store.Link = new(entry.Reference!, "Project", "/projects");
        await session.OpenLinkAsync(entry);
        Assert.Equal("/projects", store.Route);
        store.Route = null;
        store.Revoked = true;
        await session.OpenLinkAsync(entry);
        Assert.Null(store.Route);
    }

    private sealed class Owner : IPrivateConversations, IConversationAccounts, IConversationLinks {
        private static readonly ConversationPerson Account = new(Guid.NewGuid(), "Member");
        public ConversationPerson Current { get; set; } = Account;
        public ConversationDetail First { get; set; } = NewConversation("First");
        public ConversationDetail Second { get; } = NewConversation("Second");
        public List<SendConversationMessage> Submissions { get; } = [];
        public Task<ConversationDetail?>? Next { get; set; }
        public Task<ConversationHitPage>? NextSearch { get; set; }
        public bool CanReadPage { get; set; } = true;
        public int PageChecks { get; private set; }
        public int SearchOffset { get; private set; }
        public Task<Guid>? PendingSend { get; set; }
        public CollaborationMessageWindow Window { get; private set; }
        public bool Revoked { get; set; }
        public bool Denied { get; set; }
        public bool FailRead { get; set; }
        public bool FailSend { get; set; }
        public ConversationLink? Link { get; set; }
        public string? Route { get; set; }

        private readonly EphemeralDataProtectionProvider protection = new();
        public ConversationLocation Published { get; private set; } = new();
        public int Searches { get; private set; }
        public PrivateConversationSession Session(TimeProvider? clock = null, IConversationSearchPolicy? policy = null) =>
            new(this, this, this, NullLogger<PrivateConversationSession>.Instance,
                () => { }, (location, _) => Published = location, route => Route = route, () => Task.CompletedTask,
                protection, policy, clock: clock);

        private static ConversationDetail NewConversation(string title) => new(
            new(Guid.NewGuid(), ConversationKind.Group, title, ConversationMembership.Active, false, false, 0, DateTimeOffset.UnixEpoch, Guid.NewGuid()),
            [new(Account, ConversationMembership.Active, false)],
            [new(Guid.NewGuid(), 1, Account, "Content", DateTimeOffset.UnixEpoch, [], new(ConversationTargetKind.Project, Guid.NewGuid()))],
            false, false);

        public Task<ConversationPerson> RequireCurrentAsync(CancellationToken token = default) =>
            Denied ? throw new UnauthorizedAccessException() : Task.FromResult(Current);

        public Task<IReadOnlyList<ConversationSummary>> ListAsync(bool archived = false, int offset = 0, CancellationToken token = default) =>
            Task.FromResult<IReadOnlyList<ConversationSummary>>(Revoked ? [Second.Summary] : [First.Summary, Second.Summary]);

        public Task<ConversationDetail?> OpenAsync(Guid conversationId, CollaborationMessageWindow window = default, CancellationToken token = default) {
            Window = window;
            if (Next is { } pending) {
                Next = null;
                return pending;
            }
            if (FailRead) {
                throw new InvalidOperationException();
            }
            return Task.FromResult(conversationId == Second.Summary.ConversationId ? Second : Revoked ? null : First);
        }

        public Task<Guid> SendAsync(SendConversationMessage request, CancellationToken token = default) {
            Submissions.Add(request);
            return FailSend ? throw new TimeoutException() : PendingSend ?? Task.FromResult(Guid.NewGuid());
        }

        public Task<ConversationLink?> ResolveAsync(ConversationReference reference, CancellationToken token = default) => Task.FromResult(Link);
        public Task<int> UnreadAsync(CancellationToken token = default) => throw new NotSupportedException();
        public Task<ConversationPerson?> FindAsync(Guid userId, CancellationToken token = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<ConversationPerson>> SearchAsync(string query, CancellationToken token = default) => throw new NotSupportedException();
        Task<IReadOnlyList<ConversationLink>> IConversationLinks.SearchAsync(string query, CancellationToken token) =>
            Task.FromResult<IReadOnlyList<ConversationLink>>([]);
        Task<IReadOnlyList<ConversationHit>> IPrivateConversations.SearchAsync(string tag, CancellationToken token) =>
            Task.FromResult<IReadOnlyList<ConversationHit>>(Revoked ? [] :
                [new(First.Summary.ConversationId, First.Messages[0].MessageId, First.Summary.Title, First.Messages[0].Body)]);
        public async Task<ConversationHitPage> SearchPageAsync(string tag, int offset, CancellationToken token) {
            Searches++;
            SearchOffset = offset;
            if (NextSearch is { } delayed) {
                NextSearch = null;
                return await delayed;
            }
            var hits = await ((IPrivateConversations)this).SearchAsync(tag, token);
            return new(hits, false) { MembershipIds = hits.Count == 0 ? [] : [First.Summary.MembershipId] };
        }
        public Task<Guid> StartAsync(StartConversation request, CancellationToken token = default) => throw new NotSupportedException();
        public Task ChangeMembershipAsync(ConversationMembershipKey expected, ConversationMembershipChange change, Guid? userId = null,
            Guid? targetMembershipId = null, CancellationToken token = default) => throw new NotSupportedException();
        public Task MarkReadAsync(ConversationMembershipKey expected, Guid messageId, CancellationToken token = default) => throw new NotSupportedException();
        public Task ArchiveAsync(ConversationMembershipKey expected, bool archived, CancellationToken token = default) => throw new NotSupportedException();
        public Task TagAsync(Guid conversationId, Guid messageId, string tag, int count = 1, CancellationToken token = default) => throw new NotSupportedException();
        public Task TagManyAsync(Guid conversationId, Guid messageId, IReadOnlyList<string> tags, int count = 1, CancellationToken token = default) => throw new NotSupportedException();
        public Task<ConversationHitPage> SearchTagsPageAsync(IReadOnlyList<string> tags, ConversationTagMatch match, int offset, CancellationToken token) =>
            SearchPageAsync(tags.First(), offset, token);
        public Task<ConversationChatHitPage> SearchTaggedChatsPageAsync(IReadOnlyList<string> tags, ConversationTagMatch match, int offset, CancellationToken token) {
            Searches++;
            SearchOffset = offset;
            var chat = First.Summary;
            return Task.FromResult(new ConversationChatHitPage(Revoked ? [] : [new(chat.ConversationId, chat.Title, 1, chat.Kind)], false) {
                MembershipIds = Revoked ? [] : [chat.MembershipId]
            });
        }
        public Task<bool> CanReadSearchPageAsync(IReadOnlyList<Guid> membershipIds, CancellationToken token) {
            PageChecks++;
            return Task.FromResult(CanReadPage && membershipIds.All(id =>
                id == Second.Summary.MembershipId || !Revoked && id == First.Summary.MembershipId));
        }
        public Task<IReadOnlyList<string>> SuggestTagsAsync(string prefix, CancellationToken token = default) => throw new NotSupportedException();
    }
}
