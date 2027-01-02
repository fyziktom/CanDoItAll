using Microsoft.EntityFrameworkCore;

namespace CanDoItAll.Modules.Collaboration;

public sealed partial class PrivateConversationService {
    private static (string Label, string Key) NormalizeTag(string tag, bool allowEmpty = false) {
        if (tag is null) {
            throw new ConversationRejectedException("Provide a tag.");
        }
        string label;
        try {
            label = string.Join(' ', tag.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).Normalize();
        } catch (ArgumentException) {
            throw new ConversationRejectedException("Provide a valid Unicode tag.");
        }
        var key = label.ToUpperInvariant();
        if ((!allowEmpty && label.Length == 0) || label.Length > ConversationLimits.Tag ||
            key.Length > ConversationLimits.Tag || label.Any(char.IsControl)) {
            throw new ConversationRejectedException("Provide a valid tag within the length limit.");
        }
        return (label, key);
    }

    private static (string Label, string Key)[] NormalizeTags(IReadOnlyList<string> tags) {
        if (tags is not { Count: >= 1 and <= ConversationLimits.TagBatch }) {
            throw new ConversationRejectedException($"Choose between 1 and {ConversationLimits.TagBatch} tags.");
        }
        return tags.Select(tag => NormalizeTag(tag)).DistinctBy(tag => tag.Key).ToArray();
    }

    public Task TagAsync(Guid conversationId, Guid messageId, string tag, int count = 1, CancellationToken token = default) =>
        TagManyAsync(conversationId, messageId, [tag], count, token);

    public Task TagManyAsync(Guid conversationId, Guid messageId, IReadOnlyList<string> tags, int count = 1,
        CancellationToken token = default) {
        var normalized = NormalizeTags(tags);
        return ChangeAsync(conversationId, token, async (db, _, member, actor) => {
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
            if (ids.Length != count) {
                throw new ConversationRejectedException(Unavailable, ConversationFailure.Unavailable);
            }
            var keys = normalized.Select(tag => tag.Key).ToArray();
            var existing = await db.Set<PrivateMessageTag>()
                .Where(row => keys.Contains(row.Key) && ids.Contains(row.MessageId))
                .Select(row => new { row.MessageId, row.Key }).ToHashSetAsync(token);
            foreach (var id in ids) {
                foreach (var (label, key) in normalized) {
                    if (!existing.Contains(new { MessageId = id, Key = key })) {
                        db.Add(new PrivateMessageTag { MessageId = id, Label = label, Key = key, AddedBy = actor.UserId });
                    }
                }
            }
        });
    }

    public async Task<IReadOnlyList<ConversationHit>> SearchAsync(string tag, CancellationToken token = default) =>
        (await SearchPageAsync(tag, 0, token)).Hits;

    public Task<ConversationHitPage> SearchPageAsync(string tag, int offset, CancellationToken token = default) =>
        SearchTagsPageAsync([tag], ConversationTagMatch.All, offset, token);

    private static IQueryable<Guid> MatchingMessageIds(PrivateConversationDbContext db, string[] keys, ConversationTagMatch match) {
        var assignments = db.Set<PrivateMessageTag>().Where(row => keys.Contains(row.Key));
        return match switch {
            ConversationTagMatch.All when keys.Length > 1 => assignments.GroupBy(row => row.MessageId)
                .Where(group => group.Count() == keys.Length).Select(group => group.Key),
            ConversationTagMatch.All or ConversationTagMatch.Any => assignments.Select(row => row.MessageId),
            _ => throw new ConversationRejectedException("Choose whether to match all or any tags.")
        };
    }

    private sealed record SearchRow<T>(T Hit, Guid MembershipId);

    private static async Task<(T[] Hits, bool HasMore, Guid[] MembershipIds)> ReadSearchPageAsync<T>(
        IQueryable<SearchRow<T>> query, int offset, CancellationToken token) {
        var rows = await query.Skip(offset).Take(PageSize + 1).ToArrayAsync(token);
        var page = rows.Take(PageSize);
        return (page.Select(row => row.Hit).ToArray(), rows.Length > PageSize,
            page.Select(row => row.MembershipId).Distinct().ToArray());
    }

    public async Task<bool> CanReadSearchPageAsync(IReadOnlyList<Guid> membershipIds, CancellationToken token = default) {
        var actor = await ActorAsync(token);
        if (membershipIds.Count == 0) {
            return true;
        }
        if (membershipIds.Count > PageSize || membershipIds.Contains(Guid.Empty)) {
            return false;
        }
        var ids = membershipIds.Distinct().ToArray();
        await using var db = await dbContextFactory.CreateDbContextAsync(token);
        var count = await Active(db, actor.UserId).CountAsync(member => ids.Contains(member.Id), token);
        await VerifyAsync(actor, token);
        return count == ids.Length;
    }

    public Task<ConversationHitPage> SearchTagsPageAsync(IReadOnlyList<string> tags, ConversationTagMatch match,
        int offset, CancellationToken token = default) {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        var keys = NormalizeTags(tags).Select(tag => tag.Key).ToArray();
        return ReadAsync<ConversationHitPage>(async (db, user) => {
            var matching = MatchingMessageIds(db, keys, match);
            var hits = from row in Accessible(db, user)
                       join message in db.MemberText() on row.Chat.Id equals message.ConversationId
                       where row.Member.State == ConversationMembership.Active &&
                           message.Sequence > row.Member.JoinedAfter && matching.Contains(message.Id)
                       orderby message.CreatedAtUtc descending, message.Sequence descending, message.Id
                       select new SearchRow<ConversationHit>(new(row.Chat.Id, message.Id, row.Title,
                           message.Body.Length > 160 ? message.Body.Substring(0, 160) : message.Body) {
                               Author = message.AuthorName, CreatedAtUtc = message.CreatedAtUtc
                           }, row.Member.Id);
            var page = await ReadSearchPageAsync(hits, offset, token);
            return new(page.Hits, page.HasMore) { MembershipIds = page.MembershipIds };
        }, token);
    }

    public Task<ConversationChatHitPage> SearchTaggedChatsPageAsync(IReadOnlyList<string> tags, ConversationTagMatch match,
        int offset, CancellationToken token = default) {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        var keys = NormalizeTags(tags).Select(tag => tag.Key).ToArray();
        return ReadAsync<ConversationChatHitPage>(async (db, user) => {
            var matching = MatchingMessageIds(db, keys, match);
            var counts = from member in Active(db, user)
                         join message in db.Set<PrivateMessage>() on member.ConversationId equals message.ConversationId
                         where message.Sequence > member.JoinedAfter && matching.Contains(message.Id)
                         group message by message.ConversationId into chat
                         select new { Id = chat.Key, Count = chat.Count(), Latest = chat.Max(message => message.CreatedAtUtc) };
            var hits = from row in Accessible(db, user)
                       join total in counts on row.Chat.Id equals total.Id
                       orderby total.Latest descending, total.Id
                       select new SearchRow<ConversationChatHit>(new(total.Id, row.Title, total.Count, row.Chat.Kind), row.Member.Id);
            var page = await ReadSearchPageAsync(hits, offset, token);
            return new(page.Hits, page.HasMore) { MembershipIds = page.MembershipIds };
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
