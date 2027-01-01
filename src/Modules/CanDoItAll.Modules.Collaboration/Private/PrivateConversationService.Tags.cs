using Microsoft.EntityFrameworkCore;

namespace CanDoItAll.Modules.Collaboration;

public sealed partial class PrivateConversationService {
    private static (string Label, string Key) NormalizeTag(string tag, bool allowEmpty = false) {
        var label = string.Join(' ', tag.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).Normalize();
        var key = label.ToUpperInvariant();
        if ((!allowEmpty && label.Length == 0) || label.Length > ConversationLimits.Tag ||
            key.Length > ConversationLimits.Tag || label.Any(char.IsControl)) {
            throw new ConversationRejectedException("Provide a valid tag within the length limit.");
        }
        return (label, key);
    }

    public Task TagAsync(Guid conversationId, Guid messageId, string tag, int count = 1, CancellationToken token = default) =>
        ChangeAsync(conversationId, token, async (db, _, member, actor) => {
            var (label, key) = NormalizeTag(tag);
            if (count is < 1 or > PageSize) {
                throw new ConversationRejectedException("Select between one and fifty messages.");
            }
            var visible = Visible(db, member);
            var end = await visible.Where(message => message.Id == messageId)
                .Select(message => (long?)message.Sequence).SingleOrDefaultAsync(token);
            if (!end.HasValue || end.Value - member.JoinedAfter < count) {
                throw new ConversationRejectedException(Unavailable, ConversationFailure.Unavailable);
            }
            var ids = await visible.Where(message => message.Sequence <= end.Value)
                .OrderByDescending(message => message.Sequence).Take(count).Select(message => message.Id).ToArrayAsync(token);
            var existing = await db.Set<PrivateMessageTag>().Where(row => row.Key == key && ids.Contains(row.MessageId))
                .Select(row => row.MessageId).ToArrayAsync(token);
            foreach (var id in ids.Except(existing)) {
                db.Add(new PrivateMessageTag { MessageId = id, Label = label, Key = key, AddedBy = actor.UserId });
            }
        });

    public async Task<IReadOnlyList<ConversationHit>> SearchAsync(string tag, CancellationToken token = default) =>
        (await SearchPageAsync(tag, 0, token)).Hits;

    public Task<ConversationHitPage> SearchPageAsync(string tag, int offset, CancellationToken token = default) {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        return ReadAsync<ConversationHitPage>(async (db, user) => {
            var (_, key) = NormalizeTag(tag);
            var hits = from row in Accessible(db, user)
                       join message in db.MemberText() on row.Chat.Id equals message.ConversationId
                       join assignment in db.Set<PrivateMessageTag>() on message.Id equals assignment.MessageId
                       where row.Member.State == ConversationMembership.Active &&
                           message.Sequence > row.Member.JoinedAfter && assignment.Key == key
                       orderby message.CreatedAtUtc descending, message.Sequence descending, message.Id
                       select new ConversationHit(row.Chat.Id, message.Id, row.Title,
                           message.Body.Length > 160 ? message.Body.Substring(0, 160) : message.Body);
            var page = await hits.Skip(offset).Take(PageSize + 1).ToArrayAsync(token);
            return page.Length > PageSize ? new(page[..PageSize], true) : new(page, false);
        }, token);
    }

    public Task<IReadOnlyList<string>> SuggestTagsAsync(string prefix, CancellationToken token = default) =>
        ReadAsync<IReadOnlyList<string>>(async (db, user) => {
            var (_, key) = NormalizeTag(prefix, allowEmpty: true);
            var labels = from member in Active(db, user)
                         join message in db.Set<PrivateMessage>() on member.ConversationId equals message.ConversationId
                         join assignment in db.Set<PrivateMessageTag>() on message.Id equals assignment.MessageId
                         where message.Sequence > member.JoinedAfter && assignment.Key.StartsWith(key)
                         group assignment by assignment.Key into matches
                         orderby matches.Key
                         select matches.Min(row => row.Label)!;
            return await labels.Take(PageSize).ToArrayAsync(token);
        }, token);
}
