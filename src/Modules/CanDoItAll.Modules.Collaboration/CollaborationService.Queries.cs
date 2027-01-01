using System.Data;
using Microsoft.EntityFrameworkCore;

namespace CanDoItAll.Modules.Collaboration;

public sealed partial class CollaborationService {
    public async Task<CollaborationWorkspaceModel> GetWorkspaceAsync(
        Guid? selectedThreadId = null,
        CancellationToken cancellationToken = default,
        CollaborationListWindow window = default) {
        ArgumentOutOfRangeException.ThrowIfNegative(window.Offset);
        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        await using var snapshot = dbContext.Database.IsRelational() && dbContext.Database.CurrentTransaction is null
            ? await dbContext.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken)
            : null;
        var inbox = dbContext.Set<CollaborationInboxItemRecord>().AsNoTracking();
        var threads = dbContext.Set<CollaborationThreadRecord>().AsNoTracking();
        var filtered = window.UnreadOnly ? inbox.Where(item => item.IsUnread) : inbox;
        var inboxSummaries = await ReadInboxAsync(filtered, window.OffsetFor(CollaborationSection.Inbox), cancellationToken);
        var escalations = await ReadInboxAsync(filtered.Where(item => item.ItemKind == CollaborationInboxItemKind.Escalation),
            window.OffsetFor(CollaborationSection.Escalations), cancellationToken);
        var threadSummaries = await threads
            .OrderByDescending(item => item.LastActivityAtUtc)
            .ThenBy(item => item.Id)
            .Skip(window.OffsetFor(CollaborationSection.Threads))
            .Take(CollaborationListWindow.Size)
            .Select(thread => new CollaborationThreadSummary(
                thread.Id,
                thread.Subject,
                thread.ContextKind,
                thread.ContextLabel,
                inbox.Where(item => item.ThreadId == thread.Id).Select(item => (CollaborationInboxItemKind?)item.ItemKind).FirstOrDefault()
                    ?? thread.PrimaryItemKind,
                thread.State,
                thread.LastActivityAtUtc,
                thread.LastSequence))
            .ToArrayAsync(cancellationToken);
        var counts = await inbox.GroupBy(_ => 1).Select(group => new {
            Total = group.Count(),
            UnreadMessages = group.Sum(item => item.UnreadCount),
            UnreadItems = group.Count(item => item.IsUnread),
            Escalations = group.Count(item => item.ItemKind == CollaborationInboxItemKind.Escalation),
            UnreadEscalations = group.Count(item => item.ItemKind == CollaborationInboxItemKind.Escalation && item.IsUnread)
        }).SingleOrDefaultAsync(cancellationToken);
        var threadCount = await threads.CountAsync(cancellationToken);
        var effectiveThreadId = selectedThreadId ?? (window.Section switch {
            CollaborationSection.Threads => threadSummaries.FirstOrDefault()?.ThreadId,
            CollaborationSection.Escalations => escalations.FirstOrDefault()?.ThreadId,
            _ => inboxSummaries.FirstOrDefault()?.ThreadId ?? (window.UnreadOnly ? null : threadSummaries.FirstOrDefault()?.ThreadId)
        });
        var selectedThread = effectiveThreadId is { } id
            ? await ReadThreadAsync(dbContext, id, selectedThreadId.HasValue ? window.MessageId : null, cancellationToken)
            : null;
        if (snapshot is not null) {
            await snapshot.CommitAsync(cancellationToken);
        }

        return new CollaborationWorkspaceModel(inboxSummaries, threadSummaries, escalations, selectedThread,
            new(counts?.UnreadMessages ?? 0, counts?.UnreadEscalations ?? 0)) {
            Totals = new(counts?.Total ?? 0, threadCount, counts?.Escalations ?? 0, counts?.UnreadItems ?? 0, counts?.UnreadEscalations ?? 0)
        };
    }

    private static async Task<CollaborationThreadDetailModel?> ReadThreadAsync(CollaborationDbContext db, Guid id,
        Guid? messageId, CancellationToken token) {
        var header = await (from thread in db.Set<CollaborationThreadRecord>()
                            join item in db.Set<CollaborationInboxItemRecord>() on thread.Id equals item.ThreadId
                            where thread.Id == id
                            select new {
                                thread.Subject, thread.ContextKind, thread.ContextId, thread.ProjectId, thread.ContextLabel, thread.ContextRoute,
                                item.ItemKind, thread.State, item.IsUnread, item.UnreadCount, thread.CreatedAtUtc, thread.LastActivityAtUtc,
                                thread.LastSequence
                            }).SingleOrDefaultAsync(token);
        if (header is null) {
            return null;
        }

        var participants = await db.Set<CollaborationParticipantRecord>()
            .Where(participant => participant.ThreadId == id)
            .OrderBy(participant => participant.AddedAtUtc).ThenBy(participant => participant.Id)
            .Select(participant => new CollaborationParticipantSummary(participant.Id, participant.ParticipantKey,
                participant.DisplayName, participant.ParticipantKind, participant.RoleLabel))
            .ToArrayAsync(token);
        var window = messageId is { } anchor ? CollaborationMessageWindow.Around(anchor) : CollaborationMessageWindow.Latest;
        var page = await ReadPageAsync(db, id, header.LastSequence, window, token);
        return new(id, header.Subject, header.ContextKind, header.ContextId, header.ProjectId, header.ContextLabel,
            header.ContextRoute, header.ItemKind, header.State, header.IsUnread, header.UnreadCount,
            header.CreatedAtUtc, header.LastActivityAtUtc, participants, page?.Messages ?? [], header.LastSequence,
            page?.HasOlder ?? false, page?.HasNewer ?? header.LastSequence > 0);
    }

    public async Task<CollaborationMessagePage?> ReadMessagesAsync(Guid threadId, CollaborationMessageWindow window,
        CancellationToken cancellationToken = default) {
        await using var db = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        await using var snapshot = db.Database.IsRelational() && db.Database.CurrentTransaction is null
            ? await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken)
            : null;
        var last = await (from thread in db.Set<CollaborationThreadRecord>()
                          join item in db.Set<CollaborationInboxItemRecord>() on thread.Id equals item.ThreadId
                          where thread.Id == threadId
                          select (long?)thread.LastSequence).SingleOrDefaultAsync(cancellationToken);
        var page = last.HasValue ? await ReadPageAsync(db, threadId, last.Value, window, cancellationToken) : null;
        if (snapshot is not null) {
            await snapshot.CommitAsync(cancellationToken);
        }
        return page;
    }

    private static async Task<CollaborationMessagePage?> ReadPageAsync(CollaborationDbContext db, Guid threadId,
        long lastSequence, CollaborationMessageWindow window, CancellationToken token) {
        const int size = CollaborationMessageWindow.Size;
        var source = db.Set<CollaborationMessageRecord>().Where(message => message.ThreadId == threadId);
        if (window.Direction == CollaborationMessageDirection.Around) {
            var anchor = await source.Where(message => message.Id == window.MessageId)
                .Select(message => (long?)message.Sequence).SingleOrDefaultAsync(token);
            if (!anchor.HasValue) {
                return null;
            }
            var first = Math.Max(1, Math.Min(anchor.Value - size / 2, lastSequence - size + 1));
            source = source.Where(message => message.Sequence >= first);
        } else if (window.Direction == CollaborationMessageDirection.Before) {
            source = source.Where(message => message.Sequence < window.Sequence);
        } else if (window.Direction == CollaborationMessageDirection.After) {
            source = source.Where(message => message.Sequence > window.Sequence);
        }

        var backwards = window.Direction is CollaborationMessageDirection.Latest or CollaborationMessageDirection.Before;
        var ordered = backwards ? source.OrderByDescending(message => message.Sequence) : source.OrderBy(message => message.Sequence);
        var messages = await ordered.Take(size)
            .Select(message => new CollaborationMessageSummary(message.Id, message.Kind, message.AuthorKind,
                message.AuthorName, message.Body, message.RaisesEscalation, message.CreatedAtUtc, message.Sequence))
            .ToArrayAsync(token);
        if (backwards) {
            Array.Reverse(messages);
        }

        // Organizational transcripts are append-only, with contiguous sequences starting at one.
        var hasOlder = messages.Length > 0 ? messages[0].Sequence > 1 : !backwards && lastSequence > 0;
        var hasNewer = messages.Length > 0 ? messages[^1].Sequence < lastSequence : backwards && lastSequence > 0;
        return new(threadId, messages, lastSequence, hasOlder, hasNewer);
    }

    private static Task<CollaborationInboxItemSummary[]> ReadInboxAsync(IQueryable<CollaborationInboxItemRecord> source,
        int offset, CancellationToken cancellationToken) => source.OrderByDescending(item => item.UpdatedAtUtc).ThenBy(item => item.Id)
            .Skip(offset).Take(CollaborationListWindow.Size)
            .Select(item => new CollaborationInboxItemSummary(
                item.Id,
                item.ThreadId,
                item.ItemKind,
                item.Title,
                item.PreviewText,
                item.Route,
                item.IsUnread,
                item.UnreadCount,
                item.UpdatedAtUtc))
            .ToArrayAsync(cancellationToken);

    public async Task<CollaborationShellState> GetShellStateAsync(CancellationToken cancellationToken = default) {
        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.Set<CollaborationInboxItemRecord>()
            .AsNoTracking()
            .GroupBy(_ => 1)
            .Select(group => new CollaborationShellState(group.Sum(item => item.UnreadCount),
                group.Count(item => item.ItemKind == CollaborationInboxItemKind.Escalation && item.IsUnread)))
            .SingleOrDefaultAsync(cancellationToken) ?? new(0, 0);
    }
}
