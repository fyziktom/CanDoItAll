using Microsoft.EntityFrameworkCore;

namespace CanDoItAll.Modules.Collaboration;

public sealed record ConversationRecommendation(Guid ConversationId, Guid MessageId, Guid RequestSubmissionId,
    Guid ReviewerId, string DisplayName, string Body, DateTimeOffset CreatedAtUtc);

public sealed class ConversationAdviceReader(IDbContextFactory<PrivateConversationDbContext> contexts, IConversationAccounts accounts) {
    public const int Limit = 20;

    public async Task<IReadOnlyList<ConversationRecommendation>> ReadAsync(ConversationReference incident, Guid requester,
        Guid[] reviewers, CancellationToken token) {
        if (incident.Kind != ConversationTargetKind.ProcessRun || incident.ProjectId.HasValue || incident.Id == Guid.Empty ||
            incident.LifetimeId is not { } lifetime || lifetime == Guid.Empty || requester == Guid.Empty ||
            (await accounts.RequireCurrentAsync(token)).UserId != requester) {
            throw new UnauthorizedAccessException();
        }
        if (reviewers.Length == 0) {
            return [];
        }
        await using var db = await contexts.CreateDbContextAsync(token);
        var active = db.Set<PrivateMembership>().Where(member => member.EndedAtUtc == null && member.State == ConversationMembership.Active);
        var messages = db.Set<PrivateMessage>().Where(item => item.TargetId == incident.Id &&
            item.TargetLifetimeId == lifetime && item.TargetProjectId == null);
        var rows = await (from member in active
                          join thread in db.Set<PrivateConversation>() on member.ConversationId equals thread.Id
                          join request in messages on member.Id equals request.MembershipId
                          join reply in messages on thread.Id equals reply.ConversationId
                          join peer in active on reply.MembershipId equals peer.Id
                          where member.UserId == requester && thread.Kind == ConversationKind.Direct &&
                              request.ConversationId == thread.Id && request.AuthorId == requester &&
                              request.TargetKind == ConversationTargetKind.ProcessRun && request.Sequence > member.JoinedAfter &&
                              reply.TargetKind == ConversationTargetKind.ProcessRecommendation && reply.Sequence > request.Sequence &&
                              peer.ConversationId == thread.Id && peer.UserId == reply.AuthorId && peer.UserId != requester &&
                              request.Sequence > peer.JoinedAfter && reviewers.Contains(peer.UserId)
                          orderby reply.CreatedAtUtc descending, reply.Id descending
                          select new {
                              OwnerMembership = member.Id, ReviewerMembership = peer.Id,
                              Item = new ConversationRecommendation(thread.Id, reply.Id, request.SubmissionId, reply.AuthorId,
                                  reply.AuthorName, reply.Body, reply.CreatedAtUtc)
                          }).Take(Limit).ToArrayAsync(token);
        var ids = rows.SelectMany(row => new[] { row.OwnerMembership, row.ReviewerMembership }).Distinct().ToArray();
        var retained = await active.Where(member => ids.Contains(member.Id)).Select(member => member.Id).ToHashSetAsync(token);
        if ((await accounts.RequireCurrentAsync(token)).UserId != requester) {
            throw new UnauthorizedAccessException();
        }
        return rows.Where(row => retained.Contains(row.OwnerMembership) && retained.Contains(row.ReviewerMembership))
            .Select(row => row.Item).ToArray();
    }
}
