using Microsoft.EntityFrameworkCore;

namespace CanDoItAll.Modules.Collaboration;

public sealed partial class PrivateConversationService {
    private sealed class Access {
        public required PrivateMembership Member { get; init; }
        public required PrivateConversation Chat { get; init; }
        public required string Title { get; init; }
    }

    private static IQueryable<Access> Accessible(PrivateConversationDbContext db, Guid user) {
        var members = CurrentMembers(db);
        return from member in members
               join chat in db.Set<PrivateConversation>() on member.ConversationId equals chat.Id
               where member.UserId == user
               select new Access {
                   Member = member, Chat = chat,
                   Title = chat.Kind == ConversationKind.Group ? chat.Title :
                       members.Where(peer => peer.ConversationId == chat.Id && peer.UserId != user)
                           .Select(peer => peer.DisplayName).First()
               };
    }

    private static IQueryable<ConversationSummary> Summaries(PrivateConversationDbContext db, IQueryable<Access> source) =>
        source.Select(row => new ConversationSummary(row.Chat.Id, row.Chat.Kind, row.Title, row.Member.State,
            row.Chat.Kind == ConversationKind.Group && row.Chat.OwnerId == row.Member.UserId, row.Member.Archived,
            row.Member.State == ConversationMembership.Invited ? 0 :
                db.Set<PrivateMessage>().Count(message => message.ConversationId == row.Chat.Id &&
                    message.Sequence > row.Member.LastRead && (message.AgentId != null || message.AuthorId != row.Member.UserId)),
            row.Member.State == ConversationMembership.Invited ? row.Member.InvitedAtUtc : row.Chat.UpdatedAtUtc, row.Member.Id) {
            InvitationIncludesHistory = row.Member.State == ConversationMembership.Invited && row.Member.IncludeHistory
        });

    public Task<int> UnreadAsync(CancellationToken token = default) =>
        ReadAsync((db, user) =>
            (from member in Active(db, user)
             join message in db.Set<PrivateMessage>() on member.ConversationId equals message.ConversationId
             where !member.Archived && message.Sequence > member.LastRead && (message.AgentId != null || message.AuthorId != user)
             select message.Id).CountAsync(token), token);

    public Task<IReadOnlyList<ConversationSummary>> ListAsync(bool archived = false, int offset = 0, CancellationToken token = default) {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        return ReadAsync<IReadOnlyList<ConversationSummary>>(async (db, user) => {
            var page = Accessible(db, user).Where(row => row.Member.Archived == archived)
                .OrderByDescending(row => row.Member.State == ConversationMembership.Invited
                    ? row.Member.InvitedAtUtc : row.Chat.UpdatedAtUtc)
                .ThenBy(row => row.Chat.Id).Skip(offset).Take(PageSize);
            return await Summaries(db, page).ToArrayAsync(token);
        }, token);
    }

    public Task<ConversationDetail?> OpenAsync(Guid conversationId, CollaborationMessageWindow window = default,
        CancellationToken token = default) =>
        ReadAsync<ConversationDetail?>(async (db, user) => {
            var access = Accessible(db, user).Where(row => row.Chat.Id == conversationId &&
                row.Member.State == ConversationMembership.Active);
            var row = await access.SingleOrDefaultAsync(token);
            if (row is null) {
                return null;
            }
            var messages = await ReadPageAsync(db, row.Member, row.Chat.LastSequence, window, token);
            if (messages is null) {
                return null;
            }
            var summary = await Summaries(db, access).SingleAsync(token);
            var owner = row.Chat.OwnerId;
            var members = await CurrentMembers(db).Where(peer => peer.ConversationId == conversationId &&
                    (owner == user || peer.State == ConversationMembership.Active))
                .OrderBy(peer => peer.DisplayName).ThenBy(peer => peer.UserId).Take(ConversationLimits.Members)
                .Select(peer => new ConversationMember(new(peer.UserId, peer.DisplayName), peer.State,
                    summary.Kind == ConversationKind.Group && peer.UserId == owner,
                    summary.IsOwner ? peer.Id : null) {
                    InvitationIncludesHistory = peer.State == ConversationMembership.Invited && peer.IncludeHistory
                }).ToArrayAsync(token);
            var agents = await (from agent in db.Set<PrivateChatAgent>()
                                join sponsor in CurrentMembers(db) on agent.MembershipId equals sponsor.Id
                                where sponsor.ConversationId == conversationId && sponsor.State == ConversationMembership.Active
                                orderby agent.Name, agent.AgentId
                                select new ConversationChatAgent(agent.AgentId, agent.Name, sponsor.UserId)).ToArrayAsync(token);
            return new(summary, members, messages,
                messages.Length > 0 && messages[0].Sequence > row.Member.JoinedAfter + 1,
                messages.Length > 0 && messages[^1].Sequence < row.Chat.LastSequence) {
                Agents = agents,
                TailSequence = row.Chat.LastSequence
            };
        }, token, async (db, user, detail) => {
            if (detail is null) {
                return null;
            }
            var membership = detail.Summary.MembershipId;
            return await Active(db, user).AnyAsync(item => item.Id == membership, token) ? detail : null;
        });

    public Task<ConversationFileChoice[]> EarlierFilesAsync(ConversationMembershipKey membership, long before, CancellationToken token) =>
        ReadAsync(async (db, actor) => {
            var member = await Active(db, actor).SingleOrDefaultAsync(row =>
                row.ConversationId == membership.ConversationId && row.Id == membership.MembershipId, token);
            if (membership.State != ConversationMembership.Active || member is null || before < 1) {
                throw new ConversationRejectedException(Unavailable);
            }
            return await (from entry in Visible(db, member)
                          join file in db.Set<PrivateAttachment>() on entry.Id equals file.MessageId
                          where entry.Sequence < before
                          orderby entry.Sequence descending
                          select new ConversationFileChoice(entry.Id, entry.Sequence, entry.AuthorName, file.Name))
                .Take(PageSize).ToArrayAsync(token);
        }, token, async (db, actor, choices) =>
            await Active(db, actor).AnyAsync(row => row.Id == membership.MembershipId, token)
                ? choices : throw new ConversationRejectedException(Unavailable));

    private async Task<ConversationEntry[]?> ReadPageAsync(PrivateConversationDbContext db, PrivateMembership member,
        long tail, CollaborationMessageWindow window, CancellationToken token) {
        var source = Visible(db, member);
        if (window.Direction == CollaborationMessageDirection.Around) {
            var anchor = await source.Where(message => message.Id == window.MessageId)
                .Select(message => (long?)message.Sequence).SingleOrDefaultAsync(token);
            if (anchor is null) {
                return null;
            }
            var first = Math.Max(member.JoinedAfter + 1, Math.Min(anchor.Value - PageSize / 2, tail - PageSize + 1));
            source = source.Where(message => message.Sequence >= first);
        } else if (window.Direction is CollaborationMessageDirection.Before or CollaborationMessageDirection.After) {
            if (window.Sequence <= member.JoinedAfter || window.Sequence > tail) {
                return null;
            }
            source = window.Direction == CollaborationMessageDirection.Before
                ? source.Where(message => message.Sequence < window.Sequence)
                : source.Where(message => message.Sequence > window.Sequence);
        }
        var reverse = window.Direction is CollaborationMessageDirection.Latest or CollaborationMessageDirection.Before;
        var ordered = reverse ? source.OrderByDescending(message => message.Sequence) : source.OrderBy(message => message.Sequence);
        var messages = await ordered.Take(PageSize).ToArrayAsync(token);
        if (reverse) {
            Array.Reverse(messages);
        }
        if (messages.Length == 0) {
            return [];
        }
        var ids = messages.Select(message => message.Id).ToArray();
        var tags = (await db.Set<PrivateMessageTag>().Where(tag => ids.Contains(tag.MessageId))
            .OrderBy(tag => tag.Key).Select(tag => new { tag.MessageId, tag.Label }).ToArrayAsync(token))
            .ToLookup(tag => tag.MessageId, tag => tag.Label);
        var attachments = await db.Set<PrivateAttachment>().Where(file => ids.Contains(file.MessageId))
            .Select(file => new { file.MessageId, file.Name, file.Thumbnail })
            .ToDictionaryAsync(file => file.MessageId, file => new ConversationFileInfo(file.Name, file.Thumbnail), token);
        var result = new ConversationEntry[messages.Length];
        var resolved = new Dictionary<ConversationReference, ConversationLink?>();
        for (var index = 0; index < messages.Length; index++) {
            var message = messages[index];
            var reference = ReferenceOf(message);
            ConversationLink? link = null;
            if (reference is not null) {
                if (!resolved.TryGetValue(reference, out link)) {
                    link = await ResolveReferenceAsync(reference, token);
                    resolved.Add(reference, link);
                }
                reference = link?.Reference;
            }
            var attachment = attachments.GetValueOrDefault(message.Id);
            result[index] = new(message.Id, message.Sequence, new(message.AuthorId, message.AuthorName),
                attachment?.Name ?? message.Body, message.CreatedAtUtc, tags[message.Id].ToArray(), reference, message.AgentId) {
                Attachment = attachment,
                TaskLabel = reference?.Kind is ConversationTargetKind.Task or ConversationTargetKind.GanttTask ? link?.Label : null
            };
        }
        return result;
    }
}
