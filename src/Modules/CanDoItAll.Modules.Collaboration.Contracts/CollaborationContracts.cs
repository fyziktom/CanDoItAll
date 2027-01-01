using System.ComponentModel.DataAnnotations;

namespace CanDoItAll.Modules.Collaboration;

public static class CollaborationTextLimits {
    public const int Subject = 240;
    public const int ContextLabel = 200;
    public const int Route = 500;
    public const int ParticipantKey = 200;
    public const int DisplayName = 160;
}

public sealed class CollaborationThreadEditorModel {
    [Required]
    [MaxLength(CollaborationTextLimits.Subject)]
    public string Subject { get; set; } = string.Empty;

    public CollaborationContextKind ContextKind { get; set; } = CollaborationContextKind.Manual;

    [MaxLength(CollaborationTextLimits.ContextLabel)]
    public string ContextLabel { get; set; } = string.Empty;

    [MaxLength(CollaborationTextLimits.Route)]
    public string? ContextRoute { get; set; }

    public CollaborationInboxItemKind ItemKind { get; set; } = CollaborationInboxItemKind.Notification;

    [Required]
    public string MessageBody { get; set; } = string.Empty;
}

public sealed class CollaborationReplyEditorModel {
    public CollaborationMessageKind MessageKind { get; set; } = CollaborationMessageKind.Standard;

    [Required]
    public string MessageBody { get; set; } = string.Empty;
}

public sealed record CollaborationThreadCreateRequest(
    string Subject,
    CollaborationContextKind ContextKind,
    Guid? ContextId,
    Guid? ProjectId,
    string ContextLabel,
    string? ContextRoute,
    CollaborationInboxItemKind ItemKind,
    string ParticipantKey,
    string ParticipantName,
    CollaborationParticipantKind ParticipantKind,
    string MessageBody,
    CollaborationMessageKind MessageKind,
    bool MarkAsUnread = true) {
    public Guid? SubmissionId { get; init; }
}

public sealed record CollaborationMessageWriteRequest(
    Guid ThreadId,
    string AuthorKey,
    string AuthorName,
    CollaborationMessageAuthorKind AuthorKind,
    string MessageBody,
    CollaborationMessageKind MessageKind,
    bool MarkAsUnread = true) {
    public Guid? SubmissionId { get; init; }
    public CollaborationReadObservation? ReadObservation { get; init; }
}

public readonly record struct CollaborationReadObservation(Guid ThreadId, long LastSequence) {
    public static CollaborationReadObservation From(CollaborationThreadDetailModel thread) =>
        new(thread.ThreadId, thread.Messages.Count == 0 ? 0 : thread.Messages[^1].Sequence);
}

public static class CollaborationWriteConflict {
    public const string ReadObservationChanged = "collaboration.read-observation-changed";
}

public sealed record CollaborationAutomationSignalRequest(
    string SourceKey,
    string SourceLabel,
    string Subject,
    string MessageBody,
    CollaborationInboxItemKind ItemKind,
    Guid? ProjectId = null,
    CollaborationContextKind ContextKind = CollaborationContextKind.AutomationSignal,
    Guid? ContextId = null,
    string? ContextLabel = null,
    string? ContextRoute = null);

public sealed record CollaborationInboxItemSummary(
    Guid ItemId,
    Guid ThreadId,
    CollaborationInboxItemKind ItemKind,
    string Title,
    string PreviewText,
    string Route,
    bool IsUnread,
    int UnreadCount,
    DateTimeOffset UpdatedAtUtc);

public sealed record CollaborationThreadSummary(
    Guid ThreadId,
    string Subject,
    CollaborationContextKind ContextKind,
    string ContextLabel,
    CollaborationInboxItemKind ItemKind,
    CollaborationThreadState State,
    DateTimeOffset LastActivityAtUtc,
    long MessageCount);

public sealed record CollaborationParticipantSummary(
    Guid ParticipantId,
    string ParticipantKey,
    string DisplayName,
    CollaborationParticipantKind ParticipantKind,
    string RoleLabel);

public sealed record CollaborationMessageSummary(
    Guid MessageId,
    CollaborationMessageKind MessageKind,
    CollaborationMessageAuthorKind AuthorKind,
    string AuthorName,
    string Body,
    bool RaisesEscalation,
    DateTimeOffset CreatedAtUtc,
    long Sequence = 0);

public enum CollaborationMessageDirection { Latest, Before, After, Around }

public readonly record struct CollaborationMessageWindow {
    public const int Size = 50;

    private CollaborationMessageWindow(CollaborationMessageDirection direction, long sequence, Guid messageId) {
        Direction = direction;
        Sequence = sequence;
        MessageId = messageId;
    }

    public CollaborationMessageDirection Direction { get; }
    public long Sequence { get; }
    public Guid MessageId { get; }

    public static CollaborationMessageWindow Latest => default;

    public static CollaborationMessageWindow Before(long sequence) {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sequence);
        return new(CollaborationMessageDirection.Before, sequence, Guid.Empty);
    }

    public static CollaborationMessageWindow After(long sequence) {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sequence);
        return new(CollaborationMessageDirection.After, sequence, Guid.Empty);
    }

    public static CollaborationMessageWindow Around(Guid messageId) {
        if (messageId == Guid.Empty) {
            throw new ArgumentException("A message identifier is required.", nameof(messageId));
        }
        return new(CollaborationMessageDirection.Around, 0, messageId);
    }
}

public sealed record CollaborationMessagePage(
    Guid ThreadId,
    IReadOnlyList<CollaborationMessageSummary> Messages,
    long LastSequence,
    bool HasOlder,
    bool HasNewer);

public sealed record CollaborationThreadDetailModel(
    Guid ThreadId,
    string Subject,
    CollaborationContextKind ContextKind,
    Guid? ContextId,
    Guid? ProjectId,
    string ContextLabel,
    string? ContextRoute,
    CollaborationInboxItemKind ItemKind,
    CollaborationThreadState State,
    bool IsUnread,
    int UnreadCount,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset LastActivityAtUtc,
    IReadOnlyList<CollaborationParticipantSummary> Participants,
    IReadOnlyList<CollaborationMessageSummary> Messages,
    long LastSequence = 0,
    bool HasOlder = false,
    bool HasNewer = false);

public sealed record CollaborationShellState(
    int UnreadCount,
    int EscalationCount);

public enum CollaborationSection { Inbox, Threads, Escalations }

public readonly record struct CollaborationListWindow(CollaborationSection Section, bool UnreadOnly, int Offset) {
    public const int Size = 50;
    public Guid? MessageId { get; init; }
    public int OffsetFor(CollaborationSection section) => Section == section ? Offset : 0;
}

public sealed record CollaborationListTotals(int Inbox, int Threads, int Escalations, int UnreadInbox, int UnreadEscalations) {
    public int Visible(CollaborationSection section, bool unreadOnly) => section switch {
        CollaborationSection.Threads => Threads,
        CollaborationSection.Escalations => unreadOnly ? UnreadEscalations : Escalations,
        _ => unreadOnly ? UnreadInbox : Inbox
    };
}

public sealed record CollaborationWorkspaceModel(
    IReadOnlyList<CollaborationInboxItemSummary> InboxItems,
    IReadOnlyList<CollaborationThreadSummary> Threads,
    IReadOnlyList<CollaborationInboxItemSummary> Escalations,
    CollaborationThreadDetailModel? SelectedThread,
    CollaborationShellState ShellState) {
    public CollaborationListTotals Totals { get; init; } = new(InboxItems.Count, Threads.Count, Escalations.Count,
        InboxItems.Count(item => item.IsUnread), Escalations.Count(item => item.IsUnread));
}
