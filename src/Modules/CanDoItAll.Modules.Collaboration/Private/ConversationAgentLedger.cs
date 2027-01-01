using CanDoItAll.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CanDoItAll.Modules.Collaboration;

public sealed record AgentShareScope(Guid AgentId, Guid SessionId, Guid Revision, int FirstTurn, int TurnCount);
public sealed record AgentTranscriptGrant(Guid Id, Guid ConversationId, Guid OwnerId, Guid ReaderId, AgentShareScope Source);
public sealed record AgentShareRecipient(Guid MembershipId, string Name);
public sealed record AgentShareNotice(Guid Id, string Recipient, DateTimeOffset CreatedAtUtc, bool Posted);
public sealed record AgentActivityRequest(Guid Id, Guid AgentId, Guid BatchId, Guid[] MessageIds, string? RequestDigest);
public sealed record AgentActivityReceipt(Guid Id, Guid AgentId, ConversationAgentStage Stage, string? Answer, long? Tokens,
    decimal? CostUsd, ConversationAgentVote? Vote);

public sealed class ConversationAgentLedger(IDbContextFactory<PrivateConversationDbContext> contexts,
    IConversationAccounts accounts, TimeProvider clock) {
    private static IQueryable<PrivateMembership> Active(PrivateConversationDbContext db) =>
        db.Set<PrivateMembership>().Where(row => row.EndedAtUtc == null && row.State == ConversationMembership.Active);

    private async Task<T> AccessAsync<T>(Guid membershipId, Func<PrivateConversationDbContext, PrivateMembership, Task<T>> action,
        CancellationToken token, bool write = false) {
        var actor = await accounts.RequireCurrentAsync(token);
        await using var db = await contexts.CreateDbContextAsync(token);
        await using var transaction = write
            ? await SerializableMutationScope.BeginAsync(db, $"conversation-agents:{membershipId:D}", token) : null;
        var membership = Active(db).Where(row => row.Id == membershipId && row.UserId == actor.UserId);
        var member = await membership.SingleOrDefaultAsync(token) ?? throw new UnauthorizedAccessException();
        var result = await action(db, member);
        if ((await accounts.RequireCurrentAsync(token)).UserId != actor.UserId || !await membership.AnyAsync(token)) {
            throw new UnauthorizedAccessException();
        }
        if (transaction is not null) {
            await db.SaveChangesAsync(token);
            await transaction.CommitAsync(token);
        }
        return result;
    }

    public Task<AgentShareRecipient[]> RecipientsAsync(Guid membershipId, CancellationToken token) =>
        AccessAsync(membershipId, (db, actor) => Active(db)
            .Where(member => member.ConversationId == actor.ConversationId && member.UserId != actor.UserId)
            .OrderBy(member => member.DisplayName).ThenBy(member => member.Id).Take(ConversationLimits.Members)
            .Select(member => new AgentShareRecipient(member.Id, member.DisplayName)).ToArrayAsync(token), token);

    public Task GrantAsync(Guid membershipId, Guid readerMembershipId, Guid grantId, AgentShareScope source, CancellationToken token) =>
        AccessAsync(membershipId, async (db, actor) => {
            if (source.AgentId == Guid.Empty || source.SessionId == Guid.Empty || source.Revision == Guid.Empty ||
                grantId == Guid.Empty || source.FirstTurn < 0 || source.TurnCount is < 1 or > 10 ||
                !await Active(db).AnyAsync(row => row.Id == readerMembershipId && row.UserId != actor.UserId &&
                    row.ConversationId == actor.ConversationId, token)) {
                throw new ConversationRejectedException("Choose a current participant and review the selected turns.");
            }
            var existing = await db.Set<PrivateAgentShare>().SingleOrDefaultAsync(row => row.Id == grantId, token);
            if (existing is null) {
                db.Add(new PrivateAgentShare {
                    Id = grantId, OwnerMembershipId = actor.Id, ReaderMembershipId = readerMembershipId,
                    AgentId = source.AgentId, SessionId = source.SessionId, Revision = source.Revision,
                    FirstTurn = source.FirstTurn, TurnCount = source.TurnCount, SharedAtUtc = clock.GetUtcNow()
                });
            } else if (existing.OwnerMembershipId != actor.Id || existing.ReaderMembershipId != readerMembershipId ||
                existing.RevokedAtUtc.HasValue || source != new AgentShareScope(existing.AgentId, existing.SessionId,
                    existing.Revision, existing.FirstTurn, existing.TurnCount)) {
                throw new ConversationRejectedException("This approval has already been used.");
            }
            return grantId;
        }, token, write: true);

    public Task<AgentShareNotice[]> GrantsAsync(Guid membershipId, CancellationToken token, int offset = 0) =>
        AccessAsync(membershipId, (db, actor) =>
            (from share in db.Set<PrivateAgentShare>()
             join reader in Active(db) on share.ReaderMembershipId equals reader.Id
             where share.OwnerMembershipId == actor.Id && share.RevokedAtUtc == null
             orderby share.SharedAtUtc descending, share.Id
             select new AgentShareNotice(share.Id, reader.DisplayName, share.SharedAtUtc,
                db.Set<PrivateMessage>().Any(message => message.MembershipId == actor.Id &&
                    message.TargetKind == ConversationTargetKind.AgentTranscript && message.TargetId == share.Id)))
                .Skip(offset).Take(50).ToArrayAsync(token), token);

    public Task RevokeAsync(Guid membershipId, Guid grantId, CancellationToken token) =>
        AccessAsync(membershipId, async (db, actor) => {
            var grant = await db.Set<PrivateAgentShare>().SingleOrDefaultAsync(row =>
                row.OwnerMembershipId == actor.Id && row.Id == grantId, token) ?? throw new UnauthorizedAccessException();
            grant.RevokedAtUtc ??= clock.GetUtcNow();
            return grantId;
        }, token, write: true);

    public async Task<AgentTranscriptGrant?> FindAsync(Guid grantId, CancellationToken token) {
        var actor = await accounts.RequireCurrentAsync(token);
        await using var db = await contexts.CreateDbContextAsync(token);
        var grant = await (from share in db.Set<PrivateAgentShare>()
            join sender in Active(db) on share.OwnerMembershipId equals sender.Id
            join reader in Active(db) on share.ReaderMembershipId equals reader.Id
            where share.Id == grantId && share.RevokedAtUtc == null && sender.ConversationId == reader.ConversationId &&
                (sender.UserId == actor.UserId || reader.UserId == actor.UserId)
            select new AgentTranscriptGrant(share.Id, sender.ConversationId, sender.UserId, reader.UserId,
                new(share.AgentId, share.SessionId, share.Revision, share.FirstTurn, share.TurnCount))).SingleOrDefaultAsync(token);
        if (grant is null || (await accounts.RequireCurrentAsync(token)).UserId != actor.UserId ||
            await accounts.FindAsync(grant.OwnerId, token) is null) {
            return null;
        }
        return grant;
    }

    public async Task<bool> CanNotifyAsync(Guid conversationId, Guid? membershipId, Guid grantId, CancellationToken token) {
        var actor = await accounts.RequireCurrentAsync(token);
        await using var db = await contexts.CreateDbContextAsync(token);
        return await (from share in db.Set<PrivateAgentShare>()
            join sender in Active(db) on share.OwnerMembershipId equals sender.Id
            join reader in Active(db) on share.ReaderMembershipId equals reader.Id
            where share.Id == grantId && share.RevokedAtUtc == null && sender.Id == membershipId &&
                sender.UserId == actor.UserId && sender.ConversationId == conversationId && reader.ConversationId == conversationId
            select share.Id).AnyAsync(token);
    }

    public Task<Guid[]> ParticipantsAsync(Guid membershipId, CancellationToken token) =>
        AccessAsync(membershipId, (db, actor) => db.Set<PrivateAgentParticipation>()
            .Where(row => row.MembershipId == actor.Id).Select(row => row.AgentId).ToArrayAsync(token), token);

    public Task SetParticipantAsync(Guid membershipId, Guid agentId, bool enabled, CancellationToken token) =>
        AccessAsync(membershipId, async (db, actor) => {
            var participants = db.Set<PrivateAgentParticipation>().Where(row => row.MembershipId == actor.Id);
            var row = await participants.SingleOrDefaultAsync(item => item.AgentId == agentId, token);
            if (enabled && row is null) {
                if (agentId == Guid.Empty || await participants.CountAsync(token) >= 50) {
                    throw new ConversationRejectedException("Choose up to 50 agents for this conversation.");
                }
                db.Add(new PrivateAgentParticipation { MembershipId = actor.Id, AgentId = agentId });
            } else if (!enabled && row is not null) {
                db.Remove(row);
            }
            return agentId;
        }, token, write: true);

    public Task<AgentActivityReceipt?> ReserveAsync(Guid membershipId, AgentActivityRequest request, CancellationToken token) =>
        AccessAsync<AgentActivityReceipt?>(membershipId, async (db, actor) => {
            var proposal = request.RequestDigest is null;
            if (request.AgentId == Guid.Empty || request.Id == Guid.Empty || request.BatchId == Guid.Empty ||
                request.MessageIds.Length > (proposal ? 20 : ConversationRound.MaximumMessages + ConversationRound.MaximumFiles) ||
                request.RequestDigest is { Length: not 64 } ||
                proposal && (request.MessageIds.Length == 0 || !await db.Set<PrivateAgentParticipation>().AnyAsync(row =>
                    row.MembershipId == actor.Id && row.AgentId == request.AgentId, token))) {
                throw new ConversationRejectedException("Invalid request. Review the selected agents and source.");
            }
            var group = db.Set<PrivateAgentActivity>().Where(row => row.MembershipId == actor.Id && row.BatchId == request.BatchId);
            var existing = await group.SingleOrDefaultAsync(row => row.AgentId == request.AgentId, token);
            if (existing is not null) {
                if (proposal && existing.Stage == ConversationAgentStage.Proposed &&
                    !existing.MessageIds.SequenceEqual(request.MessageIds)) {
                    return null;
                }
                if ((!proposal && existing.Id != request.Id) || existing.RequestDigest != request.RequestDigest ||
                    !existing.MessageIds.SequenceEqual(request.MessageIds)) {
                    throw new ConversationRejectedException("This request is already associated with a different selection.");
                }
                return Receipt(existing);
            }
            var visible = await db.Set<PrivateMessage>().Where(row => row.ConversationId == actor.ConversationId &&
                    row.Sequence > actor.JoinedAfter && request.MessageIds.Contains(row.Id))
                    .OrderBy(row => row.Sequence).Select(row => row.Id).ToArrayAsync(token);
            if (await group.CountAsync(token) >= 3 || !request.MessageIds.SequenceEqual(visible)) {
                throw new ConversationRejectedException("Review the message selection and choose at most three agents.");
            }
            var created = new PrivateAgentActivity {
                Id = request.Id, AgentId = request.AgentId, MembershipId = actor.Id, BatchId = request.BatchId,
                RequestDigest = request.RequestDigest, MessageIds = request.MessageIds, CreatedAtUtc = clock.GetUtcNow(),
                Stage = proposal ? ConversationAgentStage.Proposed : ConversationAgentStage.Pending
            };
            db.Add(created);
            return proposal ? Receipt(created) : null;
        }, token, write: true);

    public Task FinishAsync(Guid membershipId, Guid activityId, string? answer, long? tokens, decimal? costUsd, CancellationToken token) =>
        AccessAsync(membershipId, async (db, actor) => {
            var row = await db.Set<PrivateAgentActivity>().SingleOrDefaultAsync(item => item.MembershipId == actor.Id &&
                item.Id == activityId && item.Stage == ConversationAgentStage.Pending, token) ?? throw new UnauthorizedAccessException();
            row.Stage = answer is null ? ConversationAgentStage.Rejected : ConversationAgentStage.Completed;
            row.Answer = answer;
            row.Tokens = tokens;
            row.CostUsd = costUsd;
            return activityId;
        }, token, write: true);

    public Task VoteAsync(Guid membershipId, Guid activityId, ConversationAgentVote? vote, CancellationToken token) =>
        AccessAsync(membershipId, async (db, actor) => {
            var row = await db.Set<PrivateAgentActivity>().SingleOrDefaultAsync(item => item.MembershipId == actor.Id &&
                item.Id == activityId && (item.Stage == ConversationAgentStage.Proposed || item.Stage == ConversationAgentStage.Completed),
                token) ?? throw new UnauthorizedAccessException();
            row.Vote = vote;
            return activityId;
        }, token, write: true);

    public Task<AgentActivityReceipt[]> RecentAsync(Guid membershipId, CancellationToken token) =>
        AccessAsync(membershipId, async (db, actor) => {
            var rows = await db.Set<PrivateAgentActivity>().Where(row => row.MembershipId == actor.Id &&
                row.Stage != ConversationAgentStage.Proposed).OrderByDescending(row => row.CreatedAtUtc)
                .ThenBy(row => row.Id).Take(10).ToArrayAsync(token);
            return rows.Select(Receipt).ToArray();
        }, token);

    private static AgentActivityReceipt Receipt(PrivateAgentActivity row) =>
        new(row.Id, row.AgentId, row.Stage, row.Answer, row.Tokens, row.CostUsd, row.Vote);
}
