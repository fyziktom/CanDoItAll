using CanDoItAll.Modules.Collaboration;

namespace CanDoItAll.Collaboration.UI;

public enum CollaborationReadState {
    Loading,
    Ready,
    Refreshing,
    Failed,
    Stale
}

public interface ICollaborationWorkspaceView {
    CollaborationWorkspaceModel? Workspace { get; }
    CollaborationSection Section { get; }
    CollaborationReadState ReadState { get; }
    bool UnreadOnly { get; }
    int PageOffset { get; }
    bool IsMissing { get; }
    bool IsReplyRetained { get; }
    string? ReadError { get; }
    bool IsLoadingHistory { get; }
    string? HistoryError { get; }
    Guid? HistoryAnchorMessageId { get; }
    CollaborationDraft<CollaborationThreadEditorModel> NewThread { get; }
    CollaborationDraft<CollaborationReplyEditorModel> Reply { get; }
    CollaborationTarget? Target { get; }
    CollaborationDraftStatus DraftStatus { get; }
    Task RefreshAsync();
    Task SelectAsync(Guid threadId);
    Task SetSectionAsync(CollaborationSection section);
    Task SetUnreadOnlyAsync(bool unreadOnly);
    Task SetPageAsync(int offset);
    Task LoadOlderAsync(CollaborationTarget target);
    Task LoadNewerAsync(CollaborationTarget target);
    Task JumpToLatestAsync(CollaborationTarget target);
    void PrepareThread(CollaborationDraft<CollaborationThreadEditorModel> origin, CollaborationInboxItemKind kind);
    Task CreateAsync(CollaborationDraft<CollaborationThreadEditorModel> origin);
    Task ReplyAsync(CollaborationTarget target, CollaborationDraft<CollaborationReplyEditorModel> origin);
    Task MarkReadAsync(CollaborationTarget target);
    void ClearReply(CollaborationTarget target, CollaborationDraft<CollaborationReplyEditorModel> origin);
    void OpenContext(CollaborationTarget target);
    void OpenScheduler();
}
