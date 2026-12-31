using Microsoft.EntityFrameworkCore;

namespace CanDoItAll.Modules.Collaboration;

public sealed record ConversationNotice(Guid MessageId, long Sequence);
public sealed record ConversationCatchUp(long Cursor, bool Gap, bool HasMore, long ReadThrough, bool Archived,
    DateTimeOffset UpdatedAtUtc, IReadOnlyList<ConversationNotice> Messages);
public sealed record ConversationReceipt(Guid? StartedConversationId, Guid? PostedConversationId, Guid? MessageId);

public sealed class ConversationFeed(IDbContextFactory<PrivateConversationDbContext> contexts, IConversationAccounts accounts) {
    private static IQueryable<PrivateMembership> Memberships(PrivateConversationDbContext db, Guid actor) =>
        db.Set<PrivateMembership>().AsNoTracking().Where(member => member.UserId == actor &&
            member.State == ConversationMembership.Active && member.EndedAtUtc == null);

    public async Task<ConversationCatchUp?> ReadAsync(Guid conversationId, Guid membershipId, long after, CancellationToken token) {
        ArgumentOutOfRangeException.ThrowIfNegative(after);
        var actor = await accounts.RequireCurrentAsync(token);
        await using var db = await contexts.CreateDbContextAsync(token);
        var current = Memberships(db, actor.UserId).Where(member => member.Id == membershipId && member.ConversationId == conversationId);
        var state = await (from member in current
                           join chat in db.Set<PrivateConversation>() on member.ConversationId equals chat.Id
                           select new { member.JoinedAfter, member.LastRead, member.Archived, chat.LastSequence, chat.UpdatedAtUtc })
            .SingleOrDefaultAsync(token);
        if (state is null) {
            return null;
        }
        var gap = after > state.LastSequence || after > 0 && after < state.JoinedAfter;
        var cursor = gap ? state.LastSequence : Math.Max(after, state.JoinedAfter);
        ConversationNotice[] messages = [];
        if (cursor < state.LastSequence) {
            messages = await db.Set<PrivateMessage>()
                .Where(row => row.ConversationId == conversationId && row.Sequence > cursor && row.Sequence <= state.LastSequence)
                .OrderBy(row => row.Sequence).Take(CollaborationMessageWindow.Size)
                .Select(row => new ConversationNotice(row.Id, row.Sequence)).ToArrayAsync(token);
            if (messages.Length == 0 || messages[^1].Sequence != cursor + messages.Length) {
                gap = true;
                cursor = state.LastSequence;
                messages = [];
            } else {
                cursor = messages[^1].Sequence;
            }
        }
        if (!await current.AnyAsync(token) || (await accounts.RequireCurrentAsync(token)).UserId != actor.UserId) {
            return null;
        }
        return new(cursor, gap, cursor < state.LastSequence, state.LastRead, state.Archived, state.UpdatedAtUtc, messages);
    }

    public async Task<ConversationReceipt?> LookupAsync(Guid submissionId, CancellationToken token) {
        var actor = await accounts.RequireCurrentAsync(token);
        await using var db = await contexts.CreateDbContextAsync(token);
        var current = Memberships(db, actor.UserId);
        var start = await (from receipt in db.Set<PrivateStartReceipt>()
                           join member in current on receipt.ConversationId equals member.ConversationId
                           where receipt.UserId == actor.UserId && receipt.SubmissionId == submissionId
                           select new { receipt.ConversationId, member.Id }).SingleOrDefaultAsync(token);
        var post = await (from entry in db.Set<PrivateMessage>()
                          join member in current on entry.MembershipId equals member.Id
                          where entry.AuthorId == actor.UserId && entry.SubmissionId == submissionId &&
                              entry.ConversationId == member.ConversationId && entry.Sequence > member.JoinedAfter
                          select new { entry.ConversationId, entry.Id, entry.MembershipId }).SingleOrDefaultAsync(token);
        if (start is null && post is null || start is not null && !await current.AnyAsync(row => row.Id == start.Id, token) ||
            post is not null && !await current.AnyAsync(row => row.Id == post.MembershipId, token) ||
            (await accounts.RequireCurrentAsync(token)).UserId != actor.UserId) {
            return null;
        }
        return new(start?.ConversationId, post?.ConversationId, post?.Id);
    }
}
