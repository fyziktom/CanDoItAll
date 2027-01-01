using Microsoft.EntityFrameworkCore;

namespace CanDoItAll.Modules.Collaboration;

public sealed partial class PrivateConversationService {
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
