using CanDoItAll.Modules.Collaboration;
using Microsoft.AspNetCore.Components;

namespace CanDoItAll.Collaboration.UI;

public partial class CollaborationWorkspaceSurface {
    [Parameter, EditorRequired]
    public ICollaborationWorkspaceView View { get; set; } = default!;

    [Parameter]
    public bool Interactive { get; set; }

    [Parameter]
    public Func<string, bool>? KeepsEditor { get; set; }

    private static readonly CollaborationWorkspaceModel EmptyWorkspace = new([], [], [], null, new(0, 0));
    private int SelectedIndex => View.Section switch {
        CollaborationSection.Inbox => 0,
        CollaborationSection.Threads => 1,
        CollaborationSection.Escalations => 2,
        _ => throw new ArgumentOutOfRangeException(nameof(View.Section))
    };

    private Task HandleSelectedViewChangedAsync(int index) => View.SetSectionAsync(index switch {
        0 => CollaborationSection.Inbox,
        1 => CollaborationSection.Threads,
        2 => CollaborationSection.Escalations,
        _ => throw new ArgumentOutOfRangeException(nameof(index))
    });

    private void HandleReplyInput(CollaborationDraft<CollaborationReplyEditorModel> origin, ChangeEventArgs args) {
        if (View.CanEditReply(origin)) {
            origin.Model.MessageBody = args.Value?.ToString() ?? string.Empty;
            origin.Context.NotifyFieldChanged(new(origin.Model, nameof(CollaborationReplyEditorModel.MessageBody)));
        }
    }

    private void CaptureThreadInput(CollaborationDraft<CollaborationThreadEditorModel> origin, ChangeEventArgs args, string field, Action<string> assign) {
        if (ReferenceEquals(View.NewThread, origin) && !origin.IsLocked) {
            assign(args.Value?.ToString() ?? string.Empty);
            origin.Context.NotifyFieldChanged(new(origin.Model, field));
        }
    }

    private void SetThreadKind(CollaborationDraft<CollaborationThreadEditorModel> origin, CollaborationInboxItemKind kind) {
        if (ReferenceEquals(View.NewThread, origin) && !origin.IsLocked && origin.Model.ItemKind != kind) {
            origin.Model.ItemKind = kind;
            origin.Context.NotifyFieldChanged(new(origin.Model, nameof(origin.Model.ItemKind)));
        }
    }

    private static string FormatItemCount(int count) => count == 1 ? "1 item" : $"{count} items";

    private string ResolveListTitle() {
        return View.Section switch {
            CollaborationSection.Escalations => "Escalations",
            CollaborationSection.Threads => "Threads",
            _ => "Inbox"
        };
    }

    private string ResolveListDescription() {
        return View.Section switch {
            CollaborationSection.Escalations => "Items that require explicit human attention or approval.",
            CollaborationSection.Threads => "All canonical conversation threads, regardless of unread state.",
            _ => "Unread and recently updated collaboration items."
        };
    }

    private static string? ResolveBadgeText(int count) {
        return count > 0 ? count.ToString() : null;
    }

    private static string ResolveItemEyebrow(CollaborationInboxItemSummary item) {
        return item.ItemKind == CollaborationInboxItemKind.Escalation ? "Escalation" : "Notification";
    }

    private static string ResolveItemTone(CollaborationInboxItemKind itemKind) {
        return itemKind == CollaborationInboxItemKind.Escalation ? "warning" : "info";
    }
}
