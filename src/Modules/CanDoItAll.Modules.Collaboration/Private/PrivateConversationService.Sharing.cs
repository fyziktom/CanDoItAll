using Microsoft.EntityFrameworkCore;

namespace CanDoItAll.Modules.Collaboration;

public sealed record ConversationShare(Guid Id, Guid RecipientId, string Recipient, long Through, bool Follow, DateTimeOffset CreatedAtUtc,
    DateTimeOffset ExpiresAtUtc, DateTimeOffset? RevokedAtUtc, DateTimeOffset? FirstOpenedAtUtc);

public sealed record SharedMessage(long Sequence, string Author, bool IsAgent, string Body, DateTimeOffset CreatedAtUtc);

public sealed record SharedConversation(string Title, string Sender, bool Follow, long Through, DateTimeOffset ExpiresAtUtc,
    SharedMessage[] Messages, bool HasOlder);

public sealed partial class PrivateConversationService {
    private const string OmittedReference = "Linked item omitted";

    private sealed class ReplacedShare {
        public Guid Id { get; init; }
        public DateTimeOffset? AcceptedAtUtc { get; init; }
    }

    // Older invitations did not revoke incoming links when the reader joined the group.
    private static IQueryable<ReplacedShare> ReplacedShares(PrivateConversationDbContext db) =>
        from share in db.Set<PrivateThreadShare>()
        join sender in db.Set<PrivateMembership>() on share.MembershipId equals sender.Id
        join reader in db.Set<PrivateMembership>() on sender.ConversationId equals reader.ConversationId
        where reader.UserId == share.RecipientId && reader.AcceptedAtUtc >= share.CreatedAtUtc &&
            reader.AcceptedAtUtc < share.ExpiresAtUtc && (reader.EndedAtUtc == null || reader.EndedAtUtc > share.CreatedAtUtc)
        select new ReplacedShare { Id = share.Id, AcceptedAtUtc = reader.AcceptedAtUtc };

    public async Task<Guid> ShareThreadAsync(ConversationMembershipKey key, Guid recipientId, Guid requestId, long through,
        bool follow, int days, CancellationToken token = default) {
        var actor = await ActorAsync(token);
        if (accounts.IsPersonal || key.State != ConversationMembership.Active || recipientId == Guid.Empty || recipientId == actor.UserId ||
            requestId == Guid.Empty || days is not (1 or 7 or 30) || through < 0) {
            throw new ConversationRejectedException("Choose another account and an expiry of 1, 7 or 30 days.");
        }
        return await MutateAsync(actor, [ConversationLock(key.ConversationId), SubmissionLock(actor.UserId, requestId)], async db => {
            var source = await Accessible(db, actor.UserId).SingleOrDefaultAsync(row => row.Member.Id == key.MembershipId &&
                row.Member.State == ConversationMembership.Active && row.Chat.Id == key.ConversationId, token)
                ?? throw new ConversationRejectedException(Unavailable);
            var recipient = await RecipientAsync(recipientId, token);
            var now = clock.GetUtcNow();
            var duration = TimeSpan.FromDays(days);
            var shares = db.Set<PrivateThreadShare>();
            var prior = await shares.SingleOrDefaultAsync(row => row.Id == requestId, token);
            if (prior is not null) {
                if (prior.MembershipId != key.MembershipId || prior.RecipientId != recipientId || prior.Through != through ||
                    prior.Follow != follow || prior.ExpiresAtUtc - prior.CreatedAtUtc != duration ||
                    prior.RevokedAtUtc is not null || prior.ExpiresAtUtc <= now ||
                    await ReplacedShares(db).AnyAsync(row => row.Id == prior.Id, token)) {
                    throw new ConversationRejectedException(ReplayConflict, ConversationFailure.SubmissionConflict);
                }
                return prior.Id;
            }
            if (through > source.Chat.LastSequence || !follow && through <= source.Member.JoinedAfter) {
                throw new ConversationRejectedException("Choose a visible message or include future messages in an empty conversation.");
            }
            if (await CurrentMembers(db).AnyAsync(member => member.ConversationId == key.ConversationId &&
                member.UserId == recipientId, token)) {
                throw new ConversationRejectedException("This person already has a membership or invitation.");
            }
            var grant = new PrivateThreadShare {
                Id = requestId, MembershipId = key.MembershipId, Through = through, Follow = follow,
                RecipientId = recipient.UserId, RecipientName = recipient.DisplayName, CreatedAtUtc = now, ExpiresAtUtc = now + duration
            };
            db.Add(grant);
            return grant.Id;
        }, token);
    }

    public Task<ConversationShare[]> ThreadSharesAsync(ConversationMembershipKey key, int offset = 0, CancellationToken token = default) {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        return ReadAsync((db, user) => {
            var replacements = ReplacedShares(db);
            return (from share in db.Set<PrivateThreadShare>()
             join owner in Active(db, user) on share.MembershipId equals owner.Id
             where owner.Id == key.MembershipId && owner.ConversationId == key.ConversationId
             orderby share.CreatedAtUtc descending, share.Id
             select new ConversationShare(share.Id, share.RecipientId, share.RecipientName, share.Through, share.Follow, share.CreatedAtUtc,
                 share.ExpiresAtUtc, share.RevokedAtUtc ?? replacements.Where(row => row.Id == share.Id).Min(row => row.AcceptedAtUtc),
                 share.FirstOpenedAtUtc))
                .Skip(offset).Take(CollaborationListWindow.Size).ToArrayAsync(token);
        }, token,
            async (db, user, shares) => await Active(db, user).AnyAsync(member => member.Id == key.MembershipId, token) ? shares : []);
    }

    public Task RevokeThreadShareAsync(ConversationMembershipKey key, Guid id, CancellationToken token = default) =>
        ChangeAsync(key.ConversationId, token, async (db, _, member, _) => {
            var share = await db.Set<PrivateThreadShare>().SingleOrDefaultAsync(row => row.Id == id && row.MembershipId == member.Id, token)
                ?? throw new ConversationRejectedException("This link is unavailable.");
            share.RevokedAtUtc ??= clock.GetUtcNow();
        }, expected: key);

    public Task<SharedConversation?> OpenThreadShareAsync(Guid id, long? before = null, CancellationToken token = default) {
        IQueryable<PrivateThreadShare> Allowed(PrivateConversationDbContext db, Guid user) {
            var now = clock.GetUtcNow();
            var replacements = ReplacedShares(db);
            return db.Set<PrivateThreadShare>().Where(share => share.Id == id && share.RecipientId == user &&
                share.RevokedAtUtc == null && share.ExpiresAtUtc > now && !replacements.Any(row => row.Id == share.Id) &&
                db.Set<PrivateMembership>().Any(member => member.Id == share.MembershipId &&
                    member.EndedAtUtc == null && member.State == ConversationMembership.Active));
        }

        var recordFirstOpen = false;
        return ReadAsync<SharedConversation?>(async (db, user) => {
            var source = await (from grant in Allowed(db, user)
                                join owner in CurrentMembers(db) on grant.MembershipId equals owner.Id
                                join chat in db.Set<PrivateConversation>() on owner.ConversationId equals chat.Id
                                select new { Grant = grant, Owner = owner, Chat = chat }).SingleOrDefaultAsync(token);
            if (source is null || await accounts.FindAsync(source.Owner.UserId, token) is not { } sender ||
                sender.UserId != source.Owner.UserId) {
                return null;
            }
            recordFirstOpen = !source.Grant.FirstOpenedAtUtc.HasValue;
            var through = source.Grant.Follow ? source.Chat.LastSequence : source.Grant.Through;
            var query = Visible(db, source.Owner).Where(row => row.Sequence <= through);
            if (before is { } cursor) {
                query = query.Where(row => row.Sequence < cursor);
            }
            var messages = await query.OrderByDescending(row => row.Sequence).Take(PageSize)
                .Select(row => new SharedMessage(row.Sequence, row.AuthorName, row.AgentId != null,
                    row.Body == "" ? OmittedReference : row.Body, row.CreatedAtUtc))
                .ToArrayAsync(token);
            Array.Reverse(messages);
            var title = source.Chat.Kind == ConversationKind.Direct ? "Direct conversation" : source.Chat.Title;
            return new(title, sender.DisplayName, source.Grant.Follow, through, source.Grant.ExpiresAtUtc,
                messages, messages.Length > 0 && messages[0].Sequence > source.Owner.JoinedAfter + 1);
        }, token, async (db, user, result) => {
            if (result is null) {
                return null;
            }
            if (recordFirstOpen) {
                var now = clock.GetUtcNow();
                await Allowed(db, user).Where(row => row.FirstOpenedAtUtc == null)
                    .ExecuteUpdateAsync(update => update.SetProperty(row => row.FirstOpenedAtUtc, now), token);
            }
            return await Allowed(db, user).AnyAsync(token) ? result : null;
        });
    }
}
