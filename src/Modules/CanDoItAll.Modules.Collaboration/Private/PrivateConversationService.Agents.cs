using Microsoft.EntityFrameworkCore;

namespace CanDoItAll.Modules.Collaboration;

public sealed class ConversationRoundAudience {
    internal Guid[] MembershipIds { get; }
    internal Guid[] SourceIds { get; }

    internal ConversationRoundAudience(Guid[] membershipIds, Guid[] sourceIds) {
        MembershipIds = membershipIds;
        SourceIds = sourceIds;
    }
}

public sealed partial class PrivateConversationService {
    private const string RoundChanged = "This conversation changed. Close the preview and review the latest messages and participants.";

    public Task<ConversationRoundAudience> ReviewRoundAudienceAsync(ConversationMembershipKey membership, Guid[] expectedUserIds,
        Guid[] sourceIds, CancellationToken token) {
        var users = expectedUserIds.Order().ToArray();
        var sources = sourceIds.ToArray();
        return ReadAsync(async (db, actor) => {
            var active = await RoundMembersAsync(db, membership.ConversationId, token);
            if (membership.State != ConversationMembership.Active ||
                !active.Any(row => row.UserId == actor && row.Id == membership.MembershipId) ||
                !active.Select(row => row.UserId).SequenceEqual(users)) {
                throw new ConversationRejectedException(RoundChanged, ConversationFailure.StateConflict);
            }
            await RequireCommonSourcesAsync(db, membership.ConversationId, active, sources, token);
            return new ConversationRoundAudience(active.Select(row => row.Id).ToArray(), sources);
        }, token);
    }

    private sealed record RoundMember(Guid Id, Guid UserId, long JoinedAfter);

    private static Task<RoundMember[]> RoundMembersAsync(PrivateConversationDbContext db, Guid conversationId, CancellationToken token) =>
        CurrentMembers(db).Where(row => row.ConversationId == conversationId && row.State == ConversationMembership.Active)
            .OrderBy(row => row.UserId).Select(row => new RoundMember(row.Id, row.UserId, row.JoinedAfter)).ToArrayAsync(token);

    private static async Task RequireCommonSourcesAsync(PrivateConversationDbContext db, Guid conversationId, RoundMember[] active,
        Guid[] sources, CancellationToken token) {
        if (sources.Length == 0) {
            return;
        }
        var boundary = active.Max(row => row.JoinedAfter);
        var visible = await db.Set<PrivateMessage>().Where(row => row.ConversationId == conversationId &&
                row.Sequence > boundary && sources.Contains(row.Id))
            .OrderBy(row => row.Sequence).Select(row => row.Id).ToArrayAsync(token);
        if (!visible.SequenceEqual(sources)) {
            throw new ConversationRejectedException("This conversation changed. Choose only messages and files visible to everyone in the group.",
                ConversationFailure.StateConflict);
        }
    }

    private static async Task RequireRoundAudienceAsync(PrivateConversationDbContext db, PrivateMembership member,
        ConversationRoundAudience audience, bool question, Guid? expectedLastMessageId, CancellationToken token) {
        var active = await RoundMembersAsync(db, member.ConversationId, token);
        if (!active.Select(row => row.Id).SequenceEqual(audience.MembershipIds)) {
            throw new ConversationRejectedException(RoundChanged, ConversationFailure.StateConflict);
        }
        if (question) {
            var latest = await Visible(db, member).OrderByDescending(row => row.Sequence)
                .Select(row => (Guid?)row.Id).FirstOrDefaultAsync(token);
            if (latest != expectedLastMessageId) {
                throw new ConversationRejectedException(RoundChanged, ConversationFailure.StateConflict);
            }
        }
        await RequireCommonSourcesAsync(db, member.ConversationId, active, audience.SourceIds, token);
    }

    private async Task<ConversationAgentCard[]> ResolveAgentsAsync(IReadOnlyList<Guid> ids, CancellationToken token) {
        if (ids.Count == 0) {
            return [];
        }
        if (directory is null || ids.Count > ConversationRound.MaximumAgents || ids.Contains(Guid.Empty) || ids.Distinct().Count() != ids.Count) {
            throw new ConversationRejectedException("Choose up to three different agents.");
        }
        var selected = (await directory.ListAsync(token)).Where(agent => ids.Contains(agent.Id)).ToArray();
        if (selected.Length != ids.Count || selected.Any(agent => string.IsNullOrWhiteSpace(agent.Name) ||
            agent.Name.Length > CollaborationTextLimits.DisplayName)) {
            throw new ConversationRejectedException("One of the selected agents is no longer available.");
        }
        return selected;
    }

    public Task AddAgentAsync(ConversationMembershipKey key, Guid id, CancellationToken token = default) =>
        ChangeAsync(key.ConversationId, token, async (db, chat, member, _) => {
            if (chat.Kind != ConversationKind.Group) {
                throw new ConversationRejectedException("Start a group chat to add agents.");
            }
            var agent = (await ResolveAgentsAsync([id], token)).Single();
            var assigned = await db.Set<PrivateChatAgent>().Where(row => row.MembershipId == member.Id)
                .Select(row => row.AgentId).ToArrayAsync(token);
            if (assigned.Contains(id)) {
                return;
            }
            if (assigned.Length >= ConversationRound.MaximumAgents) {
                throw new ConversationRejectedException("Manage your agents in Participants to free a place.");
            }
            db.Add(new PrivateChatAgent { MembershipId = member.Id, AgentId = agent.Id, Name = agent.Name });
            chat.UpdatedAtUtc = clock.GetUtcNow();
        }, expected: key);

    public Task SetAgentsAsync(ConversationMembershipKey membership, IReadOnlyList<Guid> ids, CancellationToken token) =>
        ChangeAsync(membership.ConversationId, token, async (db, chat, member, _) => {
            if (chat.Kind != ConversationKind.Group) {
                throw new ConversationRejectedException("Start a group chat to add agents.");
            }
            var agents = await ResolveAgentsAsync(ids, token);
            var assigned = await db.Set<PrivateChatAgent>().Where(row => row.MembershipId == member.Id).ToListAsync(token);
            db.RemoveRange(assigned.Where(row => !ids.Contains(row.AgentId)));
            foreach (var agent in agents) {
                if (assigned.SingleOrDefault(row => row.AgentId == agent.Id) is { } existing) {
                    existing.Name = agent.Name;
                    continue;
                }
                db.Add(new PrivateChatAgent { MembershipId = member.Id, AgentId = agent.Id, Name = agent.Name });
            }
            chat.UpdatedAtUtc = clock.GetUtcNow();
        }, expected: membership);
}
