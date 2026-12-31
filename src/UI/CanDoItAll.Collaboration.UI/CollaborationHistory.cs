using CanDoItAll.Modules.Collaboration;

namespace CanDoItAll.Collaboration.UI;

public static class CollaborationHistory {
    public const int VisibleHistoryLimit = 5 * CollaborationMessageWindow.Size;

    public static CollaborationThreadDetailModel Merge(CollaborationThreadDetailModel current, CollaborationMessagePage page,
        CollaborationMessageDirection direction) {
        if (current.ThreadId != page.ThreadId || current.Messages.Count == 0 || page.Messages.Count == 0 ||
            page.LastSequence < current.LastSequence) {
            throw new InvalidOperationException("The history page does not match the open conversation.");
        }

        var older = direction switch {
            CollaborationMessageDirection.Before => true,
            CollaborationMessageDirection.After => false,
            _ => throw new ArgumentOutOfRangeException(nameof(direction))
        };
        var left = older ? page.Messages : current.Messages;
        var right = older ? current.Messages : page.Messages;
        if (right[0].Sequence - left[^1].Sequence != 1) {
            throw new InvalidOperationException("The history page is not adjacent to the displayed messages.");
        }

        var combined = left.Concat(right);
        var messages = (older ? combined.Take(VisibleHistoryLimit) : combined.TakeLast(VisibleHistoryLimit)).ToArray();
        return current with {
            Messages = messages,
            LastSequence = page.LastSequence,
            HasOlder = messages[0].Sequence > 1,
            HasNewer = messages[^1].Sequence < page.LastSequence
        };
    }

    public static CollaborationThreadDetailModel Refresh(CollaborationThreadDetailModel current, CollaborationThreadDetailModel latest) {
        if (current.ThreadId != latest.ThreadId || current.Messages.Count == 0 || latest.Messages.Count == 0 ||
            latest.LastSequence < current.LastSequence || latest.LastSequence == 0) {
            return latest;
        }

        var end = current.Messages[^1].Sequence;
        var retained = latest with { Messages = current.Messages, HasOlder = current.HasOlder, HasNewer = end < latest.LastSequence };
        // Only an explicit paging action may evict the reader's current position.
        if (end == latest.LastSequence || latest.Messages[0].Sequence - end > 1 ||
            latest.LastSequence - end > VisibleHistoryLimit - current.Messages.Count) {
            return retained;
        }

        var incoming = latest.Messages.Where(message => message.Sequence > end).ToArray();
        return Merge(retained, new(latest.ThreadId, incoming, latest.LastSequence, latest.HasOlder, false), CollaborationMessageDirection.After);
    }
}
