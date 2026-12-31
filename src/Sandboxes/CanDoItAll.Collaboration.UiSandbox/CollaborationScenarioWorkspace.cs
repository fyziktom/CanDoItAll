using CanDoItAll.Collaboration.UI;
using CanDoItAll.Modules.Collaboration;

namespace CanDoItAll.Collaboration.UiSandbox;

public enum CollaborationScenario {
    Representative,
    Loading,
    Empty,
    MissingThread,
    LongTranscript,
    InvalidDraft,
    DirtyDraft,
    AdmittedSave,
    OwnerRefusal,
    FailedLoad,
    StaleRefresh,
    SavedWithRefreshWarning,
    DelayedTarget,
    DelayedReconciliation,
    DelayedHistory,
    ClosedThread,
    ProcessApproval
}

public sealed class CollaborationScenarioWorkspace : ICollaborationWorkspaceView, IDisposable {
    private const int LongHistorySize = CollaborationHistory.VisibleHistoryLimit + CollaborationMessageWindow.Size;
    private static readonly DateTimeOffset Epoch = new(2026, 9, 28, 10, 0, 0, TimeSpan.Zero);
    private readonly CollaborationScenario scenario;
    private readonly Action changed;
    private readonly List<CollaborationThreadDetailModel> threads = [];
    private readonly Queue<TaskCompletionSource> pending = [];
    private bool disposed;
    private bool historyFailureShown;
    private int nextId = LongHistorySize + 1;
    private int selectionGeneration;
    private int readGeneration;

    public CollaborationWorkspaceModel? Workspace { get; private set; }
    public CollaborationSection Section { get; private set; }
    public CollaborationReadState ReadState { get; private set; }
    public bool UnreadOnly { get; private set; }
    public int PageOffset { get; private set; }
    public bool IsMissing => Target is not null && Workspace is { SelectedThread: null };
    public bool IsReplyRetained => this.HasRetainedReplyOutsideList();
    public string? ReadError { get; private set; }
    public bool IsLoadingHistory { get; private set; }
    public string? HistoryError { get; private set; }
    public Guid? HistoryAnchorMessageId => null;
    public CollaborationDraft<CollaborationThreadEditorModel> NewThread { get; private set; } = new(new());
    public CollaborationDraft<CollaborationReplyEditorModel> Reply { get; private set; } = new(new());
    public CollaborationTarget? Target { get; private set; }
    public CollaborationDraftStatus DraftStatus => CollaborationDraftLifetime.Status(NewThread, Reply, [], Target);
    public string? NavigationMessage { get; private set; }

    public CollaborationScenarioWorkspace(CollaborationScenario scenario, Action changed) {
        this.scenario = scenario;
        this.changed = changed;
        if (scenario == CollaborationScenario.ProcessApproval) {
            threads.AddRange(Enumerable.Range(1, 46).Select(ProcessApproval));
        } else if (scenario != CollaborationScenario.Empty) {
            threads.Add(Thread(1, "Release readiness", CollaborationInboxItemKind.Notification, true));
            threads.Add(Thread(2, "Approval needed", CollaborationInboxItemKind.Escalation, true));
            threads.Add(Thread(3, "System checkpoint", CollaborationInboxItemKind.Notification, false));
        }

        if (scenario == CollaborationScenario.Representative) {
            threads[0] = ReleaseDiscussion(threads[0]);
            threads[1] = threads[1] with {
                Messages = [threads[1].Messages[0] with { Body = "Please approve the revised maintenance window." }]
            };
            threads[2] = threads[2] with {
                Messages = [threads[2].Messages[0] with { Body = "Staging backup completed successfully." }]
            };
        }
        if (scenario == CollaborationScenario.ClosedThread) {
            threads[0] = threads[0] with { State = CollaborationThreadState.Closed };
            Reply.Model.MessageBody = "Unsent reply";
        }
        if (scenario is CollaborationScenario.LongTranscript or CollaborationScenario.DelayedHistory) {
            var paragraph = string.Join(" ", Enumerable.Repeat("Transcript text with escaped <script> markup.", 12));
            threads[0] = threads[0] with {
                Subject = string.Join(" ", Enumerable.Repeat("A long but readable collaboration subject", 5)),
                Messages = Enumerable.Range(1, LongHistorySize).Select(index =>
                    Message(index, $"Message {index} · Příspěvek do diskuse\n\n{paragraph}", index)).ToArray(),
                LastSequence = LongHistorySize
            };
        }

        Target = scenario == CollaborationScenario.MissingThread ? new(Id(999)) : threads.FirstOrDefault() is { } first ? new(first.ThreadId) : null;
        ReadState = CollaborationReadState.Ready;
        Rebuild();
        if (scenario is CollaborationScenario.Loading or CollaborationScenario.FailedLoad) {
            Workspace = null;
            ReadState = scenario == CollaborationScenario.Loading ? CollaborationReadState.Loading : CollaborationReadState.Failed;
            ReadError = scenario == CollaborationScenario.FailedLoad ? "Scenario load failed. Refresh to recover." : null;
        }
        if (scenario == CollaborationScenario.StaleRefresh) {
            ReadState = CollaborationReadState.Stale;
            ReadError = "Refresh failed. Showing the last accepted snapshot. Retry the read.";
        }
        if (scenario is CollaborationScenario.DirtyDraft or CollaborationScenario.AdmittedSave or CollaborationScenario.OwnerRefusal or CollaborationScenario.SavedWithRefreshWarning) {
            NewThread.Model.Subject = "Draft collaboration item";
            NewThread.Model.MessageBody = "Unsent scenario text.";
            Reply.Model.MessageBody = "Scenario reply.";
        }
    }

    public Task RefreshAsync() => ReadAsync(scenario == CollaborationScenario.DelayedReconciliation);

    public Task LoadOlderAsync(CollaborationTarget target) => LoadHistoryAsync(target, CollaborationMessageDirection.Before);
    public Task LoadNewerAsync(CollaborationTarget target) => LoadHistoryAsync(target, CollaborationMessageDirection.After);
    public Task JumpToLatestAsync(CollaborationTarget target) => LoadHistoryAsync(target, CollaborationMessageDirection.Latest);

    private async Task LoadHistoryAsync(CollaborationTarget target, CollaborationMessageDirection direction) {
        if (!Current(target) || IsLoadingHistory || ReadState != CollaborationReadState.Ready || Workspace?.SelectedThread is not { } current) {
            return;
        }
        HistoryError = null;
        if (scenario == CollaborationScenario.DelayedHistory && direction != CollaborationMessageDirection.Latest) {
            var generation = readGeneration;
            IsLoadingHistory = true;
            changed();
            await WaitAsync();
            if (!Current(target) || generation != readGeneration) {
                return;
            }
            IsLoadingHistory = false;
            if (!historyFailureShown) {
                historyFailureShown = true;
                HistoryError = "Scenario page load failed. Try loading the messages again.";
                changed();
                return;
            }
        }
        var thread = threads.Single(item => item.ThreadId == target.ThreadId);
        var selected = direction switch {
            CollaborationMessageDirection.Before when current.HasOlder => Merge(thread.Messages.Where(item => item.Sequence < current.Messages[0].Sequence).TakeLast(CollaborationMessageWindow.Size)),
            CollaborationMessageDirection.After when current.HasNewer => Merge(thread.Messages.Where(item => item.Sequence > current.Messages[^1].Sequence).Take(CollaborationMessageWindow.Size)),
            CollaborationMessageDirection.Latest => Latest(thread),
            _ => current
        };
        Workspace = Workspace with { SelectedThread = selected };
        changed();

        CollaborationThreadDetailModel Merge(IEnumerable<CollaborationMessageSummary> messages) {
            var page = messages.ToArray();
            return CollaborationHistory.Merge(current, new(thread.ThreadId, page, thread.LastSequence, page[0].Sequence > 1, page[^1].Sequence < thread.LastSequence), direction);
        }
    }

    private static CollaborationThreadDetailModel Latest(CollaborationThreadDetailModel thread) => thread with {
        Messages = thread.Messages.TakeLast(CollaborationMessageWindow.Size).ToArray(),
        HasOlder = thread.Messages.Count > CollaborationMessageWindow.Size
    };

    private async Task ReadAsync(bool delayed, bool realign = true) {
        if (disposed) {
            return;
        }
        var generation = ++readGeneration;
        IsLoadingHistory = false;
        HistoryError = null;
        ReadState = Workspace is null ? CollaborationReadState.Loading : CollaborationReadState.Refreshing;
        ReadError = null;
        changed();
        if (delayed) {
            await WaitAsync();
        }
        if (disposed || generation != readGeneration) {
            return;
        }
        ReadState = CollaborationReadState.Ready;
        Rebuild();
        if (realign && !IsMissing) {
            await AlignAsync();
        }
        if (!disposed && generation == readGeneration) {
            changed();
        }
    }

    public async Task SelectAsync(Guid threadId) {
        if (disposed || Target?.ThreadId == threadId) {
            return;
        }
        ++selectionGeneration;
        Target = new(threadId);
        Reply = new(new());
        Workspace = null;
        await ReadAsync(scenario == CollaborationScenario.DelayedTarget);
    }

    public async Task SetSectionAsync(CollaborationSection section) {
        if (disposed || Section == section) {
            return;
        }
        Section = section;
        PageOffset = 0;
        if (Workspace is not null) {
            Rebuild();
        }
        ++selectionGeneration;
        await AlignAsync();
    }

    public async Task SetUnreadOnlyAsync(bool unreadOnly) {
        if (disposed || UnreadOnly == unreadOnly) {
            return;
        }
        UnreadOnly = unreadOnly;
        PageOffset = 0;
        if (Workspace is not null) {
            Rebuild();
        }
        ++selectionGeneration;
        await AlignAsync();
    }

    public Task SetPageAsync(int offset) {
        if (disposed || !this.CanSetPage(offset)) {
            return Task.CompletedTask;
        }
        ++selectionGeneration;
        PageOffset = offset;
        return ReadAsync(delayed: false, realign: UnreadOnly && Section != CollaborationSection.Threads);
    }

    private async Task AlignAsync() {
        if (Workspace is null || IsReplyRetained) {
            changed();
            return;
        }
        var visible = this.VisibleThreadIds(Workspace).ToArray();
        if (Target is null || !visible.Contains(Target.ThreadId)) {
            if (visible.Length > 0) {
                await SelectAsync(visible[0]);
            } else {
                ++selectionGeneration;
                ++readGeneration;
                IsLoadingHistory = false;
                HistoryError = null;
                Target = null;
                Reply = new(new());
                Workspace = Workspace with { SelectedThread = null };
            }
        }
        if (!disposed) {
            changed();
        }
    }

    public void PrepareThread(CollaborationDraft<CollaborationThreadEditorModel> origin, CollaborationInboxItemKind kind) {
        if (!disposed && ReferenceEquals(origin, NewThread) && !origin.IsSaving) {
            NewThread = new(new() { ItemKind = kind });
            changed();
        }
    }

    public async Task CreateAsync(CollaborationDraft<CollaborationThreadEditorModel> origin) {
        var generation = selectionGeneration;
        if (!await origin.TryBeginAsync(() => !disposed && ReferenceEquals(origin, NewThread))) {
            return;
        }
        var submission = new { origin.Model.Subject, origin.Model.MessageBody, origin.Model.ContextLabel, origin.Model.ContextRoute, origin.Model.ContextKind, origin.Model.ItemKind };
        changed();
        if (scenario == CollaborationScenario.AdmittedSave) {
            await WaitAsync();
        }
        origin.Complete();
        if (disposed) {
            return;
        }
        if (scenario == CollaborationScenario.OwnerRefusal) {
            origin.Message = "Scenario owner refused the submission. Your draft is preserved.";
            changed();
            return;
        }
        var thread = Thread(nextId++, submission.Subject, submission.ItemKind, true) with {
            ContextKind = submission.ContextKind,
            ContextLabel = submission.ContextLabel,
            ContextRoute = submission.ContextRoute,
            Messages = [Message(nextId++, submission.MessageBody)]
        };
        threads.Insert(0, thread);
        NewThread = new(new() { ItemKind = submission.ItemKind }) { SavedThreadId = thread.ThreadId, Message = "Collaboration thread created." };
        if (generation == selectionGeneration) {
            ++selectionGeneration;
            Target = new(thread.ThreadId);
            Reply = new(new());
            Workspace = null;
            Section = submission.ItemKind == CollaborationInboxItemKind.Escalation ? CollaborationSection.Escalations : CollaborationSection.Inbox;
            PageOffset = 0;
            await CompleteWriteAsync();
        } else {
            changed();
        }
    }

    public async Task ReplyAsync(CollaborationTarget target, CollaborationDraft<CollaborationReplyEditorModel> origin) {
        if (!await origin.TryBeginAsync(() => Current(target) && this.CanEditReply(origin))) {
            return;
        }
        var body = origin.Model.MessageBody;
        var kind = origin.Model.MessageKind;
        var partialHistory = Workspace?.SelectedThread is { HasOlder: true } or { HasNewer: true };
        changed();
        if (scenario == CollaborationScenario.AdmittedSave) {
            await WaitAsync();
        }
        origin.Complete();
        if (disposed) {
            return;
        }
        if (scenario == CollaborationScenario.OwnerRefusal) {
            if (Current(target) && ReferenceEquals(origin, Reply)) {
                origin.Message = "Scenario owner refused the reply. Your draft is preserved.";
                changed();
            }
            return;
        }
        var index = threads.FindIndex(item => item.ThreadId == target.ThreadId);
        var sequence = threads[index].LastSequence + 1;
        threads[index] = threads[index] with {
            Messages = [..threads[index].Messages, Message(nextId++, body, sequence) with { MessageKind = kind, RaisesEscalation = kind == CollaborationMessageKind.Escalation }],
            LastSequence = sequence,
            IsUnread = partialHistory && threads[index].IsUnread,
            UnreadCount = partialHistory ? threads[index].UnreadCount : 0,
            ItemKind = kind == CollaborationMessageKind.Escalation ? CollaborationInboxItemKind.Escalation : threads[index].ItemKind
        };
        if (!Current(target) || !ReferenceEquals(origin, Reply)) {
            return;
        }
        Reply = new(new()) { Message = "Reply recorded on the selected thread." };
        await CompleteWriteAsync();
    }

    public async Task MarkReadAsync(CollaborationTarget target) {
        if (!Current(target) || target.IsMarkingRead || Workspace?.SelectedThread is not { IsUnread: true, HasNewer: false }) {
            return;
        }
        var index = threads.FindIndex(item => item.ThreadId == target.ThreadId);
        if (index < 0) {
            return;
        }
        target.IsMarkingRead = true;
        threads[index] = threads[index] with { IsUnread = false, UnreadCount = 0 };
        try {
            await CompleteWriteAsync();
        } finally {
            target.IsMarkingRead = false;
            if (Current(target)) {
                changed();
            }
        }
    }

    private async Task CompleteWriteAsync() {
        if (scenario == CollaborationScenario.SavedWithRefreshWarning) {
            if (Workspace?.SelectedThread?.ThreadId != Target?.ThreadId) {
                Workspace = null;
            }
            ReadState = Workspace is null ? CollaborationReadState.Failed : CollaborationReadState.Stale;
            ReadError = "Saved successfully. Refresh failed; retry the read, not the write.";
            changed();
        } else {
            await RefreshAsync();
        }
    }

    public void ClearReply(CollaborationTarget target, CollaborationDraft<CollaborationReplyEditorModel> origin) {
        if (Current(target) && ReferenceEquals(origin, Reply) && !origin.IsLocked) {
            Reply = new(new() { MessageKind = origin.Model.MessageKind });
            changed();
        }
    }

    public void OpenContext(CollaborationTarget target) {
        if (Current(target)) {
            NavigationMessage = $"Linked context: {Workspace?.SelectedThread?.ContextRoute}";
            changed();
        }
    }

    public void OpenScheduler() {
        if (!disposed) {
            NavigationMessage = "Scheduler navigation intent received.";
            changed();
        }
    }

    public void CompletePending() {
        if (pending.TryDequeue(out var completion)) {
            completion.TrySetResult();
        }
    }

    private Task WaitAsync() {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        pending.Enqueue(completion);
        return completion.Task;
    }

    private bool Current(CollaborationTarget target) => !disposed && ReferenceEquals(Target, target);

    private void Rebuild() {
        var selected = threads.Find(item => item.ThreadId == Target?.ThreadId);
        if (selected is not null) {
            var latest = Latest(selected);
            selected = Workspace?.SelectedThread is { } current ? CollaborationHistory.Refresh(current, latest) : latest;
        }
        var inbox = threads.Select(item => new CollaborationInboxItemSummary(item.ThreadId, item.ThreadId, item.ItemKind, item.Subject, item.Messages.LastOrDefault()?.Body ?? string.Empty, $"/collaboration?threadId={item.ThreadId:D}", item.IsUnread, item.UnreadCount, item.LastActivityAtUtc)).ToArray();
        Workspace = new(inbox, threads.Select(item => new CollaborationThreadSummary(item.ThreadId, item.Subject, item.ContextKind, item.ContextLabel, item.ItemKind, item.State, item.LastActivityAtUtc, item.Messages.Count)).ToArray(),
            inbox.Where(item => item.ItemKind == CollaborationInboxItemKind.Escalation).ToArray(), selected,
            new(inbox.Sum(item => item.UnreadCount), inbox.Count(item => item.IsUnread && item.ItemKind == CollaborationInboxItemKind.Escalation)));
        PageOffset = Math.Min(PageOffset, this.LastPageOffset(Workspace.Totals));
        var window = new CollaborationListWindow(Section, UnreadOnly, PageOffset);
        Workspace = Workspace with {
            InboxItems = Page(Workspace.InboxItems.Where(item => !UnreadOnly || item.IsUnread), CollaborationSection.Inbox),
            Escalations = Page(Workspace.Escalations.Where(item => !UnreadOnly || item.IsUnread), CollaborationSection.Escalations),
            Threads = Page(Workspace.Threads, CollaborationSection.Threads)
        };
        T[] Page<T>(IEnumerable<T> items, CollaborationSection section) => items.Skip(window.OffsetFor(section)).Take(CollaborationListWindow.Size).ToArray();
    }

    private static CollaborationThreadDetailModel ProcessApproval(int id) {
        var title = id == 1 ? "Main app" : $"Service {id}";
        var thread = Thread(id, $"Launch approval / {title}", CollaborationInboxItemKind.Escalation, true);
        var body = $"Launch plan '{title}' is waiting for approval.\nProject structure context JSON: {{\"NodeTitle\":\"{title}\",\"Note\":\"<script>example</script>\"}}\nApprover: Release lead";
        var request = thread.Messages[0] with { AuthorName = "Process launch", AuthorKind = CollaborationMessageAuthorKind.System, Body = body };
        var reply = Message(100 + id, "Please check the launch window before approving.", 2);
        return thread with {
            ContextKind = CollaborationContextKind.ProcessLaunch,
            ContextLabel = title,
            ContextRoute = null,
            UnreadCount = id <= 44 ? 2 : 1,
            Participants = [new(Id(200 + id), "process", request.AuthorName, CollaborationParticipantKind.System, "Requester"), thread.Participants[0]],
            Messages = [request, reply],
            LastActivityAtUtc = reply.CreatedAtUtc,
            LastSequence = reply.Sequence
        };
    }

    private static CollaborationThreadDetailModel ReleaseDiscussion(CollaborationThreadDetailModel thread) {
        var lead = new CollaborationParticipantSummary(Id(20), "lead", "Alex Morgan", CollaborationParticipantKind.User, "Release lead");
        var tester = new CollaborationParticipantSummary(Id(21), "tester", "Eva Nováková", CollaborationParticipantKind.User, "QA");
        var local = thread.Participants[0];
        CollaborationMessageSummary[] messages = [
            Post(1, lead, "Can we move the release to Thursday? That gives us one more day to test the upgrade."),
            Post(2, tester, "Thursday works. Both test databases are ready."),
            Post(3, local, "I moved the maintenance window to 14:00. The updated schedule is linked here."),
            Post(4, tester, "I’ll run the upgrade and check that we can restore the backup.\nI can share the results by noon."),
            Post(5, lead, "Thanks, Eva. Who can check the release notes?"),
            Post(6, local, "I’ll review the notes this morning."),
            Post(7, tester, "Upgrade and restore passed. Both databases are back online."),
            Post(8, lead, "Ready for Thursday. Please confirm the new window in Scheduler.")
        ];
        return thread with {
            Participants = [local, lead, tester],
            Messages = messages,
            LastSequence = messages.Length,
            LastActivityAtUtc = messages[^1].CreatedAtUtc
        };

        static CollaborationMessageSummary Post(int sequence, CollaborationParticipantSummary author, string body) =>
            Message(10 + sequence, body, sequence) with { AuthorName = author.DisplayName };
    }

    private static Guid Id(int value) => new(value, 0, 0, new byte[8]);
    private static CollaborationMessageSummary Message(int id, string body, long sequence = 1) => new(Id(id), CollaborationMessageKind.Standard, CollaborationMessageAuthorKind.User, "Local operator", body, false, Epoch.AddMinutes(id), sequence);
    private static CollaborationThreadDetailModel Thread(int id, string subject, CollaborationInboxItemKind kind, bool unread) => new(Id(id), subject, CollaborationContextKind.Manual, null, null, "Release planning", "/scheduler", kind, CollaborationThreadState.Open, unread, unread ? 1 : 0, Epoch, Epoch.AddMinutes(id),
        [new(Id(id), "local-user", "Local operator", CollaborationParticipantKind.User, "")],
        [Message(id, $"Deterministic message for {subject}.") with { MessageKind = id == 3 ? CollaborationMessageKind.System : kind == CollaborationInboxItemKind.Escalation ? CollaborationMessageKind.Escalation : CollaborationMessageKind.Standard, RaisesEscalation = kind == CollaborationInboxItemKind.Escalation }], LastSequence: 1);

    public void Dispose() {
        disposed = true;
        ++readGeneration;
        while (pending.TryDequeue(out var completion)) {
            completion.TrySetResult();
        }
    }
}
