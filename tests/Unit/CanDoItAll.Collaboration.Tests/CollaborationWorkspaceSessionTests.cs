using CanDoItAll.AppComponents.Navigation;
using CanDoItAll.Collaboration.UI;
using CanDoItAll.Modules.Collaboration;
using CanDoItAll.Modules.Collaboration.Pages;
using CanDoItAll.SharedKernel;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.AspNetCore.Components.Forms;

namespace CanDoItAll.Tests.Unit.Collaboration;

public sealed class CollaborationWorkspaceSessionTests {
    [Fact]
    public async Task Leaving_a_thread_keeps_its_reply_in_the_workspace_exit_state_until_explicit_discard() {
        using var session = Session(new Owner());
        await session.ApplyRouteAsync(Deep(A));
        var original = session.Reply;
        original.Model.MessageBody = "Unsent response";
        await session.SelectAsync(B);
        Assert.Equal(CollaborationDraftStatus.Unsaved, session.DraftStatus);
        Assert.Equal(string.Empty, session.Reply.Model.MessageBody);
        await session.SelectAsync(A);
        Assert.Same(original, session.Reply);
        Assert.Equal("Unsent response", session.Reply.Model.MessageBody);
        session.ClearReply(session.Target!, original);
        Assert.Equal(CollaborationDraftStatus.Clean, session.DraftStatus);
    }

    private static readonly Guid A = new(1, 0, 0, new byte[8]);
    private static readonly Guid B = new(2, 0, 0, new byte[8]);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Default_selection_restores_the_original_reply_and_its_admission(bool submitting) {
        var pending = Completion<Result>();
        var owner = new Owner { Append = _ => pending.Task };
        using var session = Session(owner);
        await session.ApplyRouteAsync(Deep(A));
        var draft = session.Reply;
        draft.Model.MessageBody = "Reply for A";
        var save = submitting ? session.ReplyAsync(session.Target!, draft) : Task.CompletedTask;
        await session.SelectAsync(B);
        await session.ApplyRouteAsync(Inbox);

        Assert.Equal(A, session.Target!.ThreadId);
        Assert.Same(draft, session.Reply);
        Assert.Equal("Reply for A", session.Reply.Model.MessageBody);
        if (submitting) {
            Assert.True(session.Reply.IsSaving);
            await session.ReplyAsync(session.Target, session.Reply);
            pending.SetResult(Result.Success());
            await save;
            Assert.Single(owner.Replies);
        } else {
            session.ClearReply(session.Target, draft);
            Assert.Empty(owner.Replies);
        }
        Assert.Equal(CollaborationDraftStatus.Clean, session.DraftStatus);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Removing_the_last_unread_item_on_page_two_recovers_page_one_and_respects_the_draft(bool dirty) {
        var owner = new Owner();
        var size = CollaborationListWindow.Size;
        owner.Read = (id, _) => {
            var marked = owner.Marked.Contains(B);
            var firstPage = owner.Windows[^1].Offset == 0;
            var snapshot = Snapshot(id, unread: !marked || id != B);
            var count = marked ? size : size + 1;
            return Task.FromResult(snapshot with {
                InboxItems = firstPage ? [snapshot.InboxItems[0] with { IsUnread = true }] : marked ? [] : [snapshot.InboxItems[1]],
                Totals = snapshot.Totals with { Inbox = size + 1, UnreadInbox = count }
            });
        };
        using var session = Session(owner);
        await session.ApplyRouteAsync(new(CollaborationSection.Inbox, UnreadOnly: true));
        await session.SetPageAsync(size);
        await session.SelectAsync(B);
        var draft = session.Reply;
        if (dirty) {
            draft.Model.MessageBody = "Still editing B";
        }
        await session.MarkReadAsync(session.Target!);

        Assert.Equal([B], owner.Marked);
        Assert.Equal(0, session.PageOffset);
        Assert.Equal(0, owner.Windows[^1].Offset);
        Assert.Equal(A, Assert.Single(session.Workspace!.InboxItems).ThreadId);
        Assert.Equal(dirty ? B : A, session.Workspace.SelectedThread!.ThreadId);
        Assert.Equal(dirty, session.IsReplyRetained);
        if (dirty) {
            Assert.Same(draft, session.Reply);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Only_an_admitted_page_change_retires_create_navigation(bool validPage) {
        var pending = Completion<Result<Guid>>();
        var owner = new Owner { Create = _ => pending.Task };
        var size = CollaborationListWindow.Size;
        owner.Read = (id, _) => {
            var snapshot = Snapshot(id);
            return Task.FromResult(snapshot with {
                InboxItems = owner.Windows[^1].Offset == 0 ? snapshot.InboxItems : [snapshot.InboxItems[1]],
                Totals = snapshot.Totals with { Inbox = size + 1 }
            });
        };
        using var session = Session(owner);
        await session.ApplyRouteAsync(Inbox);
        Fill(session.NewThread.Model);
        var save = session.CreateAsync(session.NewThread);
        await session.SetPageAsync(validPage ? size : size * 2);
        pending.SetResult(Result<Guid>.Success(B));
        await save;

        Assert.Equal(B, session.NewThread.SavedThreadId);
        Assert.Equal(validPage ? A : B, session.Target!.ThreadId);
        Assert.Equal(validPage ? size : 0, session.PageOffset);
    }

    [Fact]
    public async Task Reset_during_validation_retires_the_create_before_dispatch() {
        var owner = new Owner();
        using var session = Session(owner);
        var draft = session.NewThread;
        Fill(draft.Model);
        var validation = Completion<bool>();
        draft.Context.OnValidationRequested += (_, args) => args.AddAsyncValidator(_ => validation.Task);
        var save = session.CreateAsync(draft);
        session.PrepareThread(draft, CollaborationInboxItemKind.Escalation);
        validation.SetResult(true);
        await save;

        Assert.Equal(0, owner.Creates);
        Assert.False(draft.IsLocked);
        Assert.Equal(CollaborationInboxItemKind.Escalation, session.NewThread.Model.ItemKind);
    }

    [Fact]
    public async Task Closing_a_thread_during_validation_blocks_pending_and_repeated_replies_without_losing_the_draft() {
        var owner = new Owner();
        using var session = Session(owner);
        await session.ApplyRouteAsync(Deep(A));
        var draft = session.Reply;
        draft.Model.MessageBody = "Unsent reply";
        var validation = Completion<bool>();
        draft.Context.OnValidationRequested += (_, args) => args.AddAsyncValidator(_ => validation.Task);
        var save = session.ReplyAsync(session.Target!, draft);
        var snapshot = Snapshot(A);
        owner.Read = (_, _) => Task.FromResult(snapshot with {
            SelectedThread = snapshot.SelectedThread! with { State = CollaborationThreadState.Closed }
        });
        await session.RefreshAsync();
        validation.SetResult(true);
        await save;
        await session.ReplyAsync(session.Target!, draft);

        Assert.Empty(owner.Replies);
        Assert.Same(draft, session.Reply);
        Assert.False(draft.IsLocked);
        Assert.Equal("Unsent reply", draft.Model.MessageBody);
    }

    [Fact]
    public async Task Switching_targets_during_validation_keeps_the_reply_without_dispatching_it() {
        var owner = new Owner();
        using var session = Session(owner);
        await session.ApplyRouteAsync(Deep(A));
        var draft = session.Reply;
        draft.Model.MessageBody = "Still a draft";
        var validation = Completion<bool>();
        draft.Context.OnValidationRequested += (_, args) => args.AddAsyncValidator(_ => validation.Task);
        var save = session.ReplyAsync(session.Target!, draft);
        await session.SelectAsync(B);
        validation.SetResult(true);
        await save;

        Assert.Empty(owner.Replies);
        await session.SelectAsync(A);
        Assert.Same(draft, session.Reply);
        Assert.False(draft.IsLocked);
        Assert.Equal("Still a draft", draft.Model.MessageBody);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Reply_reconciliation_retains_unsent_successor_on_its_original_target(bool remainingUnread) {
        var owner = new Owner();
        var routes = new List<(CollaborationUrlState Route, UrlHistoryMode Mode)>();
        using var session = Session(owner, (route, mode) => routes.Add((route, mode)));
        await session.ApplyRouteAsync(Inbox);
        await session.SetUnreadOnlyAsync(true);
        Assert.Equal([(new CollaborationUrlState(CollaborationSection.Inbox, false, A), UrlHistoryMode.Replace),
            (new CollaborationUrlState(CollaborationSection.Inbox, true, A), UrlHistoryMode.Push)], routes);
        var published = routes.Count;
        var target = session.Target!;
        session.Reply.Model.MessageBody = "First accepted reply";
        var pending = Completion<CollaborationWorkspaceModel>();
        owner.Read = (id, _) => id == A ? pending.Task : Task.FromResult(AfterRead(id, remainingUnread));
        var save = session.ReplyAsync(target, session.Reply);
        var successor = session.Reply;
        var context = successor.Context;
        successor.Model.MessageBody = "Unsent successor for A";
        context.NotifyFieldChanged(new(successor.Model, nameof(CollaborationReplyEditorModel.MessageBody)));
        var validation = new ValidationMessageStore(context);
        validation.Add(new FieldIdentifier(successor.Model, nameof(CollaborationReplyEditorModel.MessageBody)), "Unsent validation state");
        pending.SetResult(AfterRead(A, remainingUnread));
        await save;

        Assert.Same(target, session.Target);
        Assert.Equal(A, session.Workspace!.SelectedThread!.ThreadId);
        Assert.Same(successor, session.Reply);
        Assert.Same(context, session.Reply.Context);
        Assert.Equal("Unsent successor for A", session.Reply.Model.MessageBody);
        Assert.Equal(["Unsent validation state"], context.GetValidationMessages());
        Assert.Equal(published, routes.Count);
        var request = Assert.Single(owner.Replies);
        Assert.Equal(A, request.ThreadId);
        Assert.False(request.MarkAsUnread);

        await session.SetSectionAsync(CollaborationSection.Threads);
        await session.SelectAsync(B);
        Assert.NotSame(successor, session.Reply);
        Assert.Empty(session.Reply.Model.MessageBody);
        Assert.Equal([(new CollaborationUrlState(CollaborationSection.Threads, true, A), UrlHistoryMode.Push),
            (new CollaborationUrlState(CollaborationSection.Threads, true, B), UrlHistoryMode.Push)], routes.Skip(published));
        Assert.Single(owner.Replies);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Read_reconciliation_preserves_already_dirty_reply_until_explicit_discard(bool markRead, bool remainingUnread) {
        var owner = new Owner();
        var routes = new List<(CollaborationUrlState Route, UrlHistoryMode Mode)>();
        using var session = Session(owner, (route, mode) => routes.Add((route, mode)));
        await session.ApplyRouteAsync(Inbox);
        await session.SetUnreadOnlyAsync(true);
        var published = routes.Count;
        var target = session.Target!;
        var draft = session.Reply;
        draft.Model.MessageBody = "Keep A's unsent text";
        draft.Context.NotifyFieldChanged(new(draft.Model, nameof(CollaborationReplyEditorModel.MessageBody)));
        owner.Read = (id, _) => Task.FromResult(AfterRead(id, remainingUnread));
        if (markRead) {
            await session.MarkReadAsync(target);
        } else {
            await session.RefreshAsync();
        }

        Assert.Same(target, session.Target);
        Assert.Same(draft, session.Reply);
        Assert.Equal("Keep A's unsent text", draft.Model.MessageBody);
        Assert.True(draft.Context.IsModified());
        Assert.Equal(published, routes.Count);
        Assert.Empty(owner.Replies);
        Assert.Equal(markRead ? new[] { A } : [], owner.Marked);

        session.ClearReply(target, draft);
        await session.RefreshAsync();
        Assert.Equal(remainingUnread ? B : (Guid?)null, session.Target?.ThreadId);
        Assert.Equal(remainingUnread ? B : (Guid?)null, session.Workspace!.SelectedThread?.ThreadId);
        Assert.Empty(session.Reply.Model.MessageBody);
    }

    private static CollaborationWorkspaceModel AfterRead(Guid? id, bool remainingUnread) {
        var snapshot = Snapshot(id, unread: false);
        return snapshot with {
            InboxItems = snapshot.InboxItems.Select(item => item with { IsUnread = remainingUnread && item.ThreadId == B }).ToArray(),
            SelectedThread = snapshot.SelectedThread is { } detail ? detail with { IsUnread = remainingUnread && detail.ThreadId == B } : null
        };
    }

    [Fact]
    public async Task Same_route_refresh_and_section_preserve_both_drafts_and_contexts() {
        var owner = new Owner();
        using var session = Session(owner);
        await session.ApplyRouteAsync(Inbox);
        var draft = session.Reply;
        var create = session.NewThread;
        draft.Model.MessageBody = "Unsent reply";
        create.Model.Subject = "Unsent create";
        await session.ApplyRouteAsync(session.Route);
        Assert.Equal(1, owner.Reads);
        await session.SetSectionAsync(CollaborationSection.Threads);
        await session.RefreshAsync();
        Assert.Same(draft, session.Reply);
        Assert.Same(draft.Context, session.Reply.Context);
        Assert.Same(create, session.NewThread);
        Assert.Equal("Unsent reply", session.Reply.Model.MessageBody);
        Assert.Equal("Unsent create", session.NewThread.Model.Subject);
    }

    [Fact]
    public async Task Unread_filter_keeps_empty_selection_despite_owner_null_fallback_and_does_not_filter_threads() {
        var owner = new Owner { Read = (id, _) => Task.FromResult(Snapshot(id, unread: false)) };
        using var session = Session(owner);
        await session.ApplyRouteAsync(Inbox);
        await session.SetUnreadOnlyAsync(true);
        Assert.Null(session.Target);
        Assert.Null(session.Workspace!.SelectedThread);
        Assert.False(session.IsMissing);
        await session.RefreshAsync();
        Assert.Null(session.Workspace!.SelectedThread);
        await session.SetSectionAsync(CollaborationSection.Threads);
        Assert.Equal(A, session.Workspace!.SelectedThread!.ThreadId);
    }

    [Fact]
    public async Task Explicit_missing_thread_is_distinct_from_successful_empty_workspace() {
        using var missing = Session(new());
        await missing.ApplyRouteAsync(Deep(Guid.NewGuid()));
        Assert.True(missing.IsMissing);
        Assert.NotNull(missing.Target);
        using var empty = Session(new Owner { Read = (_, _) => Task.FromResult(new CollaborationWorkspaceModel([], [], [], null, new(0, 0))) });
        await empty.ApplyRouteAsync(Inbox);
        Assert.False(empty.IsMissing);
        Assert.Equal(CollaborationReadState.Ready, empty.ReadState);
    }

    [Fact]
    public async Task A_B_A_ignores_old_success_error_and_finally_even_when_cancellation_is_ignored() {
        var first = Completion<CollaborationWorkspaceModel>();
        var second = Completion<CollaborationWorkspaceModel>();
        var third = Completion<CollaborationWorkspaceModel>();
        var reads = new Queue<Task<CollaborationWorkspaceModel>>([first.Task, second.Task, third.Task]);
        var tokens = new List<CancellationToken>();
        var owner = new Owner { Read = (_, token) => {
            tokens.Add(token);
            return reads.Dequeue();
        } };
        using var session = Session(owner);
        var loadA = session.ApplyRouteAsync(Deep(A));
        var loadB = session.ApplyRouteAsync(Deep(B));
        var returnA = session.ApplyRouteAsync(Deep(A));
        Assert.True(tokens[0].IsCancellationRequested);
        Assert.True(tokens[1].IsCancellationRequested);
        first.SetResult(Snapshot(A));
        second.SetException(new InvalidOperationException("Old B failure"));
        await Task.WhenAll(loadA, loadB);
        Assert.Equal(CollaborationReadState.Loading, session.ReadState);
        Assert.Null(session.Workspace);
        Assert.Null(session.ReadError);
        third.SetResult(Snapshot(A));
        await returnA;
        Assert.Equal(A, session.Workspace!.SelectedThread!.ThreadId);
        Assert.Equal(CollaborationReadState.Ready, session.ReadState);
    }

    [Fact]
    public async Task Disposal_retires_pending_reads_without_rendering_or_accepting_results() {
        var pending = Completion<CollaborationWorkspaceModel>();
        var renders = 0;
        var session = new CollaborationWorkspaceSession(new Owner { Read = (_, _) => pending.Task }, NullLogger<CollaborationWorkspaceSession>.Instance, () => renders++, (_, _) => { }, _ => { }, (_, _) => { });
        var load = session.ApplyRouteAsync(Deep(A));
        session.Dispose();
        var before = renders;
        pending.SetResult(Snapshot(A));
        await load;
        Assert.Equal(before, renders);
        Assert.Null(session.Workspace);
    }

    [Fact]
    public async Task Failed_refresh_preserves_same_scope_but_failed_new_target_never_shows_old_detail() {
        var owner = new Owner();
        using var session = Session(owner);
        await session.ApplyRouteAsync(Deep(A));
        var accepted = session.Workspace;
        owner.Read = (_, _) => throw new InvalidOperationException("Unavailable");
        await session.RefreshAsync();
        Assert.Same(accepted, session.Workspace);
        Assert.Equal(CollaborationReadState.Stale, session.ReadState);
        await session.ApplyRouteAsync(Deep(B));
        Assert.Null(session.Workspace);
        Assert.Equal(CollaborationReadState.Failed, session.ReadState);
        Assert.Equal(B, session.Target!.ThreadId);
    }

    [Fact]
    public async Task Empty_filter_preserves_the_warning_on_a_stale_snapshot() {
        var owner = new Owner { Read = (id, _) => Task.FromResult(Snapshot(id, unread: false)) };
        using var session = Session(owner);
        await session.ApplyRouteAsync(Inbox);
        owner.Read = (_, _) => throw new InvalidOperationException("Refresh unavailable");
        await session.RefreshAsync();
        var warning = session.ReadError;
        await session.SetUnreadOnlyAsync(true);
        Assert.Null(session.Workspace!.SelectedThread);
        Assert.Equal(CollaborationReadState.Stale, session.ReadState);
        Assert.Equal(warning, session.ReadError);
    }

    [Fact]
    public async Task Superseded_reply_reconciliation_cannot_relabel_a_newer_saved_reply() {
        var owner = new Owner();
        using var session = Session(owner);
        await session.ApplyRouteAsync(Deep(A));
        var firstRead = Completion<CollaborationWorkspaceModel>();
        var secondRead = Completion<CollaborationWorkspaceModel>();
        var reads = new Queue<Task<CollaborationWorkspaceModel>>([firstRead.Task, secondRead.Task]);
        owner.Read = (_, _) => reads.Dequeue();
        session.Reply.Model.MessageBody = "First reply";
        var firstSave = session.ReplyAsync(session.Target!, session.Reply);
        session.Reply.Model.MessageBody = "Second reply";
        var secondSave = session.ReplyAsync(session.Target!, session.Reply);
        secondRead.SetException(new InvalidOperationException("Current refresh unavailable"));
        await secondSave;
        var current = session.Reply;
        current.Message = "Current draft status";
        firstRead.SetException(new InvalidOperationException("Retired refresh unavailable"));
        await firstSave;
        Assert.Same(current, session.Reply);
        Assert.Equal("Current draft status", current.Message);
        Assert.Equal(2, owner.Replies.Count);
    }

    [Fact]
    public async Task Reply_admits_once_captures_values_and_local_unread_semantics() {
        var pending = Completion<Result>();
        var owner = new Owner { Append = _ => pending.Task };
        using var session = Session(owner);
        await session.ApplyRouteAsync(Deep(A));
        var target = session.Target!;
        var draft = session.Reply;
        draft.Model.MessageBody = "Submitted";
        draft.Model.MessageKind = CollaborationMessageKind.System;
        var save = session.ReplyAsync(target, draft);
        await session.ReplyAsync(target, draft);
        Assert.True(draft.IsLocked);
        Assert.Single(owner.Replies);
        Assert.Equal("Submitted", owner.Replies[0].MessageBody);
        Assert.False(owner.Replies[0].MarkAsUnread);
        pending.SetResult(Result.Success());
        await save;
        Assert.Equal(string.Empty, session.Reply.Model.MessageBody);
        Assert.Equal(CollaborationMessageKind.Standard, session.Reply.Model.MessageKind);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Pending_reply_keeps_its_draft_and_admission_after_leaving_and_returning(bool oldFailure) {
        var first = Completion<Result>();
        var owner = new Owner { Append = _ => first.Task };
        using var session = Session(owner);
        await session.ApplyRouteAsync(Deep(A));
        var oldTarget = session.Target!;
        var oldDraft = session.Reply;
        oldDraft.Model.MessageBody = "Old A";
        var oldSave = session.ReplyAsync(oldTarget, oldDraft);
        await session.SelectAsync(B);
        await session.SelectAsync(A);
        Assert.NotSame(oldTarget, session.Target);
        Assert.Same(oldDraft, session.Reply);
        Assert.True(oldDraft.IsSaving);
        await session.ReplyAsync(oldTarget, oldDraft);
        await session.ReplyAsync(session.Target!, oldDraft);
        Assert.Single(owner.Replies);
        if (oldFailure) {
            first.SetException(new InvalidOperationException("Retired command failure"));
        } else {
            first.SetResult(Result.Success());
        }
        await oldSave;
        if (oldFailure) {
            Assert.Same(oldDraft, session.Reply);
            Assert.True(oldDraft.OutcomeUnknown);
            Assert.Equal("Old A", oldDraft.Model.MessageBody);
        } else {
            Assert.NotSame(oldDraft, session.Reply);
            Assert.Equal(string.Empty, session.Reply.Model.MessageBody);
        }
        Assert.False(session.Reply.IsSaving);
    }

    [Fact]
    public async Task Create_completion_preserves_identity_but_does_not_navigate_a_newer_target() {
        var pending = Completion<Result<Guid>>();
        var owner = new Owner { Create = _ => pending.Task };
        var routes = new List<(CollaborationUrlState Route, UrlHistoryMode Mode)>();
        using var session = Session(owner, (route, mode) => routes.Add((route, mode)));
        await session.ApplyRouteAsync(Deep(A));
        Fill(session.NewThread.Model);
        var origin = session.NewThread;
        var save = session.CreateAsync(origin);
        await session.CreateAsync(origin);
        Assert.Equal(1, owner.Creates);
        await session.SelectAsync(B);
        session.Reply.Model.MessageBody = "B remains mine";
        var newId = Guid.NewGuid();
        pending.SetResult(Result<Guid>.Success(newId));
        await save;
        Assert.Equal(newId, session.NewThread.SavedThreadId);
        Assert.Equal(B, session.Target!.ThreadId);
        Assert.Equal("B remains mine", session.Reply.Model.MessageBody);
        Assert.Equal((new CollaborationUrlState(CollaborationSection.Threads, false, B), UrlHistoryMode.Push), routes[^1]);
        Assert.DoesNotContain(routes, item => item.Route.ThreadId == newId);
    }

    [Fact]
    public async Task Committed_create_with_failed_refresh_retains_identity_and_retry_only_reads() {
        var owner = new Owner();
        using var session = Session(owner);
        await session.ApplyRouteAsync(Inbox);
        Fill(session.NewThread.Model);
        owner.Read = (_, _) => throw new InvalidOperationException("Refresh unavailable");
        await session.CreateAsync(session.NewThread);
        Assert.Equal(B, session.Target!.ThreadId);
        Assert.Equal(B, session.NewThread.SavedThreadId);
        Assert.Contains("Saved", session.NewThread.Message);
        owner.Read = (id, _) => Task.FromResult(Snapshot(id));
        await session.RefreshAsync();
        Assert.Equal(1, owner.Creates);
        Assert.Equal(B, session.Workspace!.SelectedThread!.ThreadId);
    }

    [Fact]
    public async Task Committed_reply_with_failed_refresh_keeps_saved_message_and_does_not_replay() {
        var owner = new Owner();
        using var session = Session(owner);
        await session.ApplyRouteAsync(Deep(A));
        var draft = session.Reply;
        draft.Model.MessageBody = "Saved reply";
        owner.Read = (_, _) => throw new InvalidOperationException("Refresh unavailable");
        await session.ReplyAsync(session.Target!, draft);
        Assert.Equal(CollaborationReadState.Stale, session.ReadState);
        Assert.Contains("saved", session.Reply.Message);
        await session.RefreshAsync();
        Assert.Single(owner.Replies);
    }

    [Fact]
    public async Task Unknown_submission_is_preserved_and_locked_until_explicit_new_draft() {
        var owner = new Owner { Create = _ => throw new InvalidOperationException("Lost acknowledgement") };
        using var session = Session(owner);
        Fill(session.NewThread.Model);
        var draft = session.NewThread;
        await session.CreateAsync(draft);
        await session.CreateAsync(draft);
        Assert.Equal(1, owner.Creates);
        Assert.Same(draft, session.NewThread);
        Assert.True(draft.OutcomeUnknown);
        Assert.False(draft.IsSaving);
        await session.RefreshAsync();
        Assert.True(draft.IsLocked);
        session.PrepareThread(draft, CollaborationInboxItemKind.Notification);
        Assert.NotSame(draft, session.NewThread);
        Assert.False(session.NewThread.IsLocked);
    }

    [Fact]
    public async Task Owner_rejection_preserves_draft_context_and_allows_correction() {
        var owner = new Owner { Append = _ => Task.FromResult(Result.Failure(Error.Validation("Reply refused"))) };
        using var session = Session(owner);
        await session.ApplyRouteAsync(Deep(A));
        var draft = session.Reply;
        draft.Model.MessageBody = "Keep this";
        await session.ReplyAsync(session.Target!, draft);
        Assert.Same(draft, session.Reply);
        Assert.Equal("Keep this", draft.Model.MessageBody);
        Assert.Equal("Reply refused", draft.Message);
        Assert.False(draft.IsLocked);
    }

    [Fact]
    public async Task Clear_preserves_kind_but_target_switch_resets_reply_and_leaves_quick_create_alone() {
        using var session = Session(new());
        await session.ApplyRouteAsync(Deep(A));
        var create = session.NewThread;
        create.Model.Subject = "Independent";
        session.Reply.Model.MessageKind = CollaborationMessageKind.Escalation;
        session.Reply.Model.MessageBody = "Clear me";
        session.Reply.Message = "Previous refusal";
        var previous = session.Reply;
        var errors = new ValidationMessageStore(previous.Context);
        errors.Add(previous.Context.Field(nameof(previous.Model.MessageBody)), "Previous validation");
        session.ClearReply(session.Target!, session.Reply);
        Assert.Equal(CollaborationMessageKind.Escalation, session.Reply.Model.MessageKind);
        Assert.Empty(session.Reply.Model.MessageBody);
        Assert.Empty(session.Reply.Context.GetValidationMessages());
        Assert.Null(session.Reply.Message);
        Assert.NotEqual(previous.SubmissionId, session.Reply.SubmissionId);
        await session.SelectAsync(B);
        Assert.Equal(CollaborationMessageKind.Standard, session.Reply.Model.MessageKind);
        Assert.Same(create, session.NewThread);
        Assert.Equal("Independent", create.Model.Subject);
    }

    [Fact]
    public async Task Mark_read_is_admitted_once_and_retired_callback_cannot_target_new_selection() {
        var pending = Completion<Result>();
        var owner = new Owner { Mark = _ => pending.Task };
        using var session = Session(owner);
        await session.ApplyRouteAsync(Deep(A));
        var target = session.Target!;
        var save = session.MarkReadAsync(target);
        await session.MarkReadAsync(target);
        await session.SelectAsync(B);
        await session.MarkReadAsync(target);
        pending.SetResult(Result.Success());
        await save;
        Assert.Equal([A], owner.Marked);
        Assert.Equal(B, session.Target!.ThreadId);
        Assert.Null(session.Target.Message);
    }

    [Theory]
    [InlineData("/scheduler", true)]
    [InlineData("/processes?runId=1#detail", true)]
    [InlineData("https://example.test", false)]
    [InlineData("//example.test", false)]
    [InlineData("/\\example.test", false)]
    [InlineData("javascript:alert(1)", false)]
    public void Context_routes_accept_local_links_and_refuse_external_or_script_navigation(string route, bool safe) {
        Assert.Equal(safe, CollaborationWorkspaceSession.IsSafeContextRoute(route));
    }

    [Fact]
    public async Task Explicit_deep_link_clears_a_previous_unread_filter_without_reloading_route_echoes() {
        var owner = new Owner { Read = (id, _) => Task.FromResult(Snapshot(id, unread: false)) };
        using var session = Session(owner);
        await session.ApplyRouteAsync(Inbox);
        await session.SetUnreadOnlyAsync(true);
        await session.ApplyRouteAsync(Deep(B));
        Assert.False(session.UnreadOnly);
        Assert.Equal(B, session.Workspace!.SelectedThread!.ThreadId);
        var reads = owner.Reads;
        await session.ApplyRouteAsync(session.Route);
        Assert.Equal(reads, owner.Reads);
    }

    [Fact]
    public async Task Route_publications_push_user_intents_and_replace_resolved_or_default_state() {
        var owner = new Owner();
        var routes = new List<(CollaborationUrlState Route, UrlHistoryMode Mode)>();
        using var session = Session(owner, (route, mode) => routes.Add((route, mode)));

        await session.ApplyRouteAsync(new CollaborationUrlState(CollaborationSection.Inbox, true, B));
        await session.SelectAsync(A);
        await session.SetSectionAsync(CollaborationSection.Threads);

        Assert.False(session.UnreadOnly);
        Assert.Equal([
            (new CollaborationUrlState(CollaborationSection.Inbox, false, B), UrlHistoryMode.Replace),
            (new CollaborationUrlState(CollaborationSection.Inbox, false, A), UrlHistoryMode.Push),
            (new CollaborationUrlState(CollaborationSection.Threads, false, A), UrlHistoryMode.Push)], routes);
        Assert.Equal(new CollaborationUrlState(CollaborationSection.Threads, false, A), session.Route);
    }

    [Fact]
    public async Task A_deep_link_without_a_view_publishes_its_resolved_section_once_with_replace() {
        var owner = new Owner();
        var routes = new List<(CollaborationUrlState Route, UrlHistoryMode Mode)>();
        using var session = Session(owner, (route, mode) => routes.Add((route, mode)));

        await session.ApplyRouteAsync(Deep(B));

        Assert.Equal(CollaborationSection.Threads, session.Section);
        Assert.Equal([(new CollaborationUrlState(CollaborationSection.Threads, false, B), UrlHistoryMode.Replace)], routes);
    }

    [Fact]
    public async Task Section_changed_during_initial_read_is_preserved_and_empty_selection_is_explicit() {
        var pending = Completion<CollaborationWorkspaceModel>();
        using var session = Session(new Owner { Read = (_, _) => pending.Task });
        var read = session.ApplyRouteAsync(Inbox);
        await session.SetSectionAsync(CollaborationSection.Escalations);
        pending.SetResult(Snapshot(A));
        await read;
        Assert.Equal(CollaborationSection.Escalations, session.Section);
        Assert.Null(session.Target);
        Assert.Null(session.Workspace!.SelectedThread);
    }

    [Fact]
    public async Task Disposal_during_create_suppresses_completion_effects_without_cancelling_the_owner_write() {
        var pending = Completion<Result<Guid>>();
        var routes = new List<(CollaborationUrlState Route, UrlHistoryMode Mode)>();
        var session = Session(new Owner { Create = _ => pending.Task }, (route, mode) => routes.Add((route, mode)));
        Fill(session.NewThread.Model);
        var draft = session.NewThread;
        var save = session.CreateAsync(draft);
        session.Dispose();
        pending.SetResult(Result<Guid>.Success(B));
        await save;
        Assert.Empty(routes);
        Assert.Same(draft, session.NewThread);
        Assert.Equal("Subject", draft.Model.Subject);
    }

    [Fact]
    public async Task Mark_read_admission_remains_held_until_its_reconciliation_finishes() {
        var owner = new Owner();
        using var session = Session(owner);
        await session.ApplyRouteAsync(Deep(A));
        var pending = Completion<CollaborationWorkspaceModel>();
        owner.Read = (_, _) => pending.Task;
        var target = session.Target!;
        var first = session.MarkReadAsync(target);
        var second = session.MarkReadAsync(target);
        var calls = owner.Marked.Count;
        pending.SetResult(Snapshot(A, unread: false));
        await Task.WhenAll(first, second);
        Assert.Equal(1, calls);
        Assert.False(target.IsMarkingRead);
    }

    [Fact]
    public async Task Unknown_mark_read_recovery_only_reads_before_enabling_a_new_explicit_action() {
        var owner = new Owner { Mark = _ => throw new InvalidOperationException("Missing acknowledgement") };
        using var session = Session(owner);
        await session.ApplyRouteAsync(Deep(A));
        var target = session.Target!;
        await session.MarkReadAsync(target);
        Assert.True(target.OutcomeUnknown);
        await session.MarkReadAsync(target);
        Assert.Single(owner.Marked);
        await session.RefreshAsync();
        Assert.False(target.OutcomeUnknown);
        Assert.Single(owner.Marked);
    }

    private static CollaborationUrlState Inbox { get; } = new(CollaborationSection.Inbox);

    [Fact]
    public async Task Older_pages_reconcile_an_incoming_message_without_gaps_and_keep_a_bounded_window() {
        var latest = 10_000;
        var owner = new Owner {
            Read = (_, _) => Task.FromResult(History(latest - 49, latest)),
            HistoryRead = (_, window, _) => {
                var first = (int)window.Sequence + (window.Direction == CollaborationMessageDirection.Before ? -50 : 1);
                return Task.FromResult<CollaborationMessagePage?>(Page(first, latest));
            }
        };
        using var session = Session(owner);
        await session.ApplyRouteAsync(Deep(A));
        var target = session.Target!;
        var reply = session.Reply;
        reply.Model.MessageBody = "Keep my draft";
        await session.LoadOlderAsync(target);
        Assert.Equal(100, session.Workspace!.SelectedThread!.Messages.Count);
        latest++;
        await session.LoadOlderAsync(target);
        Assert.Equal(Enumerable.Range(9851, 151).Select(i => (long)i), session.Workspace.SelectedThread!.Messages.Select(m => m.Sequence));
        Assert.Equal(2, owner.Reads);
        for (var index = 0; index < 3; ++index) {
            await session.LoadOlderAsync(target);
        }
        Assert.Equal(CollaborationHistory.VisibleHistoryLimit, session.Workspace.SelectedThread!.Messages.Count);
        Assert.True(session.Workspace.SelectedThread.HasNewer);
        await session.MarkReadAsync(target);
        Assert.Empty(owner.Marked);
        await session.LoadNewerAsync(target);
        Assert.Equal(10_000, session.Workspace.SelectedThread.Messages[^1].Sequence);
        await session.RefreshAsync();
        Assert.Equal(9751, session.Workspace.SelectedThread!.Messages[0].Sequence);
        Assert.True(session.Workspace.SelectedThread.HasNewer);
        await session.JumpToLatestAsync(target);
        Assert.Equal(50, session.Workspace.SelectedThread!.Messages.Count);
        Assert.Equal(latest, session.Workspace.SelectedThread.Messages[^1].Sequence);
        Assert.Same(reply, session.Reply);
        Assert.Equal("Keep my draft", session.Reply.Model.MessageBody);
        await session.ReplyAsync(target, reply);
        Assert.Null(Assert.Single(owner.Replies).ReadObservation);
    }

    [Fact]
    public async Task Linked_history_survives_refresh_and_only_an_explicit_jump_replaces_the_link() {
        var around = History(4975, 10_000);
        var anchor = around.SelectedThread!.Messages[25].MessageId;
        var owner = new Owner { Read = (_, _) => Task.FromResult(around) };
        using var session = Session(owner);
        await session.ApplyRouteAsync(Deep(A) with { MessageId = anchor });
        Assert.Equal(anchor, Assert.Single(owner.Windows).MessageId);
        owner.Read = (_, _) => Task.FromResult(History(9951, 10_000));
        await session.RefreshAsync();
        Assert.Equal(anchor, session.Route.MessageId);
        Assert.Equal(4975, session.Workspace!.SelectedThread!.Messages[0].Sequence);
        await session.JumpToLatestAsync(session.Target!);
        Assert.Null(session.Route.MessageId);
        Assert.Null(owner.Windows[^1].MessageId);
        Assert.Equal(9951, session.Workspace.SelectedThread!.Messages[0].Sequence);
    }

    [Fact]
    public async Task Missing_message_is_explicit_and_retries_the_same_link_before_returning_to_latest() {
        var missing = Snapshot(A);
        missing = missing with { SelectedThread = missing.SelectedThread! with { LastSequence = 90, HasNewer = true } };
        var owner = new Owner { Read = (_, _) => Task.FromResult(missing) };
        using var session = Session(owner);
        var anchor = Guid.NewGuid();
        await session.ApplyRouteAsync(Deep(A) with { MessageId = anchor });
        Assert.NotNull(session.HistoryError);
        await session.RefreshAsync();
        Assert.Equal(anchor, owner.Windows[^1].MessageId);
        owner.Read = (_, _) => Task.FromResult(History(41, 90));
        await session.JumpToLatestAsync(session.Target!);
        Assert.Null(session.HistoryError);
        Assert.Null(session.Route.MessageId);
        Assert.Equal(90, session.Workspace!.SelectedThread!.Messages[^1].Sequence);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Late_history_cannot_overwrite_a_refresh_or_a_return_to_the_same_thread(bool switchThreads) {
        var pending = Completion<CollaborationMessagePage?>();
        var historyCalls = 0;
        CancellationToken captured = default;
        var owner = new Owner {
            Read = (id, _) => Task.FromResult(id == A ? History(51, 100) : Snapshot(id)),
            HistoryRead = (_, _, token) => {
                captured = token;
                ++historyCalls;
                return pending.Task;
            }
        };
        using var session = Session(owner);
        await session.ApplyRouteAsync(Deep(A));
        var draft = session.Reply;
        draft.Model.MessageBody = "Before navigation";
        var first = session.LoadOlderAsync(session.Target!);
        Assert.True(session.IsLoadingHistory);
        await session.LoadOlderAsync(session.Target!);
        Assert.Equal(1, historyCalls);
        if (switchThreads) {
            await session.SelectAsync(B);
            await session.SelectAsync(A);
        } else {
            await session.RefreshAsync();
        }
        Assert.True(captured.IsCancellationRequested);
        pending.SetResult(Page(1, 100));
        await first;
        Assert.False(session.IsLoadingHistory);
        Assert.Same(draft, session.Reply);
        Assert.Equal(51, session.Workspace!.SelectedThread!.Messages[0].Sequence);
    }

    [Fact]
    public async Task Failed_history_and_non_adjacent_pages_preserve_the_last_accepted_range_for_retry() {
        var owner = new Owner {
            Read = (_, _) => Task.FromResult(History(101, 150)),
            HistoryRead = (_, _, _) => throw new InvalidOperationException()
        };
        using var session = Session(owner);
        await session.ApplyRouteAsync(Deep(A));
        var accepted = session.Workspace;
        await session.LoadOlderAsync(session.Target!);
        Assert.NotNull(session.HistoryError);
        Assert.Same(accepted, session.Workspace);
        owner.HistoryRead = (_, _, _) => Task.FromResult<CollaborationMessagePage?>(Page(1, 150));
        await session.LoadOlderAsync(session.Target!);
        Assert.NotNull(session.HistoryError);
        Assert.Same(accepted, session.Workspace);
        owner.HistoryRead = (_, _, _) => Task.FromResult<CollaborationMessagePage?>(Page(51, 150));
        await session.LoadOlderAsync(session.Target!);
        Assert.Null(session.HistoryError);
        Assert.Equal(100, session.Workspace!.SelectedThread!.Messages.Count);
    }

    private static CollaborationMessagePage Page(int first, int latest) => new(A,
        Enumerable.Range(first, 50).Select(sequence => new CollaborationMessageSummary(Guid.NewGuid(), CollaborationMessageKind.Standard,
            CollaborationMessageAuthorKind.User, "User", $"Message {sequence}", false, DateTimeOffset.UnixEpoch, sequence)).ToArray(),
        latest, first > 1, first + 49 < latest);

    private static CollaborationWorkspaceModel History(int first, int latest) {
        var snapshot = Snapshot(A);
        var page = Page(first, latest);
        return snapshot with {
            SelectedThread = snapshot.SelectedThread! with {
                Messages = page.Messages, LastSequence = latest, HasOlder = page.HasOlder, HasNewer = page.HasNewer
            }
        };
    }

    private static CollaborationUrlState Deep(Guid threadId) => new(null, false, threadId);
    private static CollaborationWorkspaceSession Session(Owner owner, Action<CollaborationUrlState, UrlHistoryMode>? route = null) => new(owner, NullLogger<CollaborationWorkspaceSession>.Instance, () => { }, route ?? ((_, _) => { }), _ => { }, (_, _) => { });
    private static TaskCompletionSource<T> Completion<T>() => new(TaskCreationOptions.RunContinuationsAsynchronously);
    private static void Fill(CollaborationThreadEditorModel model) {
        model.Subject = "Subject";
        model.MessageBody = "Message";
    }

    private static CollaborationWorkspaceModel Snapshot(Guid? id, bool unread = true) {
        var now = DateTimeOffset.UnixEpoch;
        var inbox = new[] { A, B }.Select(value => new CollaborationInboxItemSummary(value, value, CollaborationInboxItemKind.Notification, value == A ? "A" : "B", "Preview", $"/collaboration?threadId={value:D}", unread, unread ? 1 : 0, now)).ToArray();
        var threads = inbox.Select(item => new CollaborationThreadSummary(item.ThreadId, item.Title, CollaborationContextKind.Manual, "Manual", item.ItemKind, CollaborationThreadState.Open, now, 1)).ToArray();
        var selected = threads.FirstOrDefault(item => item.ThreadId == (id ?? A));
        var detail = selected is null ? null : new CollaborationThreadDetailModel(selected.ThreadId, selected.Subject, selected.ContextKind, null, null, "Manual", "/scheduler", selected.ItemKind, selected.State, unread, unread ? 1 : 0, now, now, [], []);
        return new(inbox, threads, [], detail, new(unread ? 2 : 0, 0));
    }

    private sealed class Owner : ICollaborationWorkspaceOwner {
        public List<CollaborationListWindow> Windows { get; } = [];
        public Func<Guid, CollaborationMessageWindow, CancellationToken, Task<CollaborationMessagePage?>> HistoryRead { get; set; } =
            (_, _, _) => throw new NotSupportedException();

        public Task<CollaborationMessagePage?> ReadMessagesAsync(Guid threadId, CollaborationMessageWindow window,
            CancellationToken cancellationToken = default) => HistoryRead(threadId, window, cancellationToken);
        public int Reads => Windows.Count;
        public int Creates { get; private set; }
        public List<CollaborationMessageWriteRequest> Replies { get; } = [];
        public List<Guid> Marked { get; } = [];
        public Func<Guid?, CancellationToken, Task<CollaborationWorkspaceModel>> Read { get; set; } = (id, _) => Task.FromResult(Snapshot(id));
        public Func<CollaborationThreadCreateRequest, Task<Result<Guid>>> Create { get; set; } = _ => Task.FromResult(Result<Guid>.Success(B));
        public Func<CollaborationMessageWriteRequest, Task<Result>> Append { get; set; } = _ => Task.FromResult(Result.Success());
        public Func<Guid, Task<Result>> Mark { get; set; } = _ => Task.FromResult(Result.Success());

        public Task<CollaborationWorkspaceModel> GetWorkspaceAsync(Guid? selectedThreadId = null, CancellationToken cancellationToken = default,
            CollaborationListWindow window = default) {
            Windows.Add(window);
            return Read(selectedThreadId, cancellationToken);
        }

        public Task<Result<Guid>> CreateThreadAsync(CollaborationThreadCreateRequest request, CancellationToken cancellationToken = default) {
            Creates++;
            return Create(request);
        }

        public Task<Result> AppendMessageAsync(CollaborationMessageWriteRequest request, CancellationToken cancellationToken = default) {
            Replies.Add(request);
            return Append(request);
        }

        public Task<Result> MarkThreadAsReadAsync(CollaborationReadObservation expected, CancellationToken cancellationToken = default) {
            Marked.Add(expected.ThreadId);
            return Mark(expected.ThreadId);
        }
    }
}
