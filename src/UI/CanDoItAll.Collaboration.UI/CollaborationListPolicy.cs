using CanDoItAll.Modules.Collaboration;

namespace CanDoItAll.Collaboration.UI;

public static class CollaborationListPolicy {
    public static int LastPageOffset(this ICollaborationWorkspaceView view, CollaborationListTotals totals) {
        var count = totals.Visible(view.Section, view.UnreadOnly);
        return Math.Max(0, count - 1) / CollaborationListWindow.Size * CollaborationListWindow.Size;
    }

    public static bool CanSetPage(this ICollaborationWorkspaceView view, int offset) =>
        offset >= 0 && offset != view.PageOffset && offset % CollaborationListWindow.Size == 0 &&
        view.Workspace is { } workspace && offset <= view.LastPageOffset(workspace.Totals);

    public static bool HasRetainedReplyOutsideList(this ICollaborationWorkspaceView view) =>
        CollaborationReplyPolicy.MustRetain(view.Reply) && view.Workspace is { SelectedThread: { } selected } workspace &&
        view.Target?.ThreadId == selected.ThreadId && !view.VisibleThreadIds(workspace).Contains(selected.ThreadId);

    internal static IReadOnlyList<CollaborationInboxItemSummary> VisibleItems(this ICollaborationWorkspaceView view, CollaborationWorkspaceModel workspace) {
        IReadOnlyList<CollaborationInboxItemSummary> items = view.Section switch {
            CollaborationSection.Inbox => workspace.InboxItems,
            CollaborationSection.Escalations => workspace.Escalations,
            CollaborationSection.Threads => [],
            _ => throw new ArgumentOutOfRangeException(nameof(view.Section))
        };
        return view.UnreadOnly && items.Count > 0 ? items.Where(item => item.IsUnread).ToArray() : items;
    }

    public static IEnumerable<Guid> VisibleThreadIds(this ICollaborationWorkspaceView view, CollaborationWorkspaceModel workspace) =>
        view.Section == CollaborationSection.Threads
            ? workspace.Threads.Select(item => item.ThreadId)
            : view.VisibleItems(workspace).Select(item => item.ThreadId);
}
