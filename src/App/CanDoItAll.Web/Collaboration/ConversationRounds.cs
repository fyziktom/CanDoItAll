using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Modules.Collaboration;

namespace CanDoItAll.Web.Collaboration;

internal sealed class ConversationAgentDirectory(IConversationAgentRuntime runtime) : IConversationAgentDirectory {
    public async Task<IReadOnlyList<ConversationAgentCard>> ListAsync(CancellationToken token) =>
        (await runtime.AvailableAsync(token)).Select(agent =>
            new ConversationAgentCard(agent.Id, agent.Name, Avatar(agent.AvatarUrl), agent.Profile.Trim())).ToArray();

    internal static string? Avatar(string? value) => AgentAvatarImageCatalog.IsBundledAvatarUrl(value) ||
        value?.StartsWith("data:", StringComparison.OrdinalIgnoreCase) == true ? RemoteTemplateAvatar.ForDisplay(value) : null;
}

internal sealed class ConversationRounds(PrivateConversationService owner, IConversationAccounts accounts,
    ConversationAgentActions actions) : IConversationRounds {
    public Task SetAgentsAsync(ConversationMembershipKey membership, IReadOnlyList<Guid> agents, CancellationToken token) =>
        owner.SetAgentsAsync(membership, agents, token);

    public Task<ConversationEvidence> ReviewFileAsync(ConversationMembershipKey membership, Guid messageId, CancellationToken token) =>
        actions.ReviewFileAsync(membership, messageId, token);

    public Task<ConversationFileChoice[]> EarlierFilesAsync(ConversationMembershipKey membership, long before, CancellationToken token) =>
        owner.EarlierFilesAsync(membership, before, token);

    public async Task<string?> ExecuteAsync(ConversationRound request, IReadOnlyList<Guid> agents, CancellationToken token) {
        var selected = agents.ToArray();
        var actor = await accounts.RequireCurrentAsync(token);
        var key = request.Membership;
        var detail = await owner.OpenAsync(key.ConversationId, token: token);
        if (key.State != ConversationMembership.Active || detail?.Summary.MembershipKey != key ||
            selected.Length is < 1 or > ConversationRound.MaximumAgents || selected.Distinct().Count() != selected.Length ||
            selected.Any(id => !detail.Agents.Any(agent => agent.SponsorId == actor.UserId && agent.Id == id))) {
            throw new ConversationRejectedException("Review your agents and conversation membership again.");
        }
        if (request.Files.Length > ConversationRound.MaximumFiles || request.LastMessageId != detail.Messages.LastOrDefault()?.MessageId) {
            throw new ConversationRejectedException("This conversation changed. Close the preview and review the latest messages.");
        }
        var earlier = new List<ConversationFileChoice>();
        foreach (var file in request.Files.Where(file => !detail.Messages.Any(message => message.MessageId == file.MessageId))) {
            var page = await owner.OpenAsync(key.ConversationId, CollaborationMessageWindow.Around(file.MessageId), token);
            if (page?.Summary.MembershipKey != key || page.Messages.SingleOrDefault(row => row.MessageId == file.MessageId)
                is not { Attachment: not null } entry) {
                throw new ConversationRejectedException("This conversation changed. Review the files again.");
            }
            earlier.Add(ConversationFileChoice.From(entry));
        }
        var reviewed = ConversationRound.Review(detail, request.SubmissionId, request.Question, request.QuoteLimit, request.Files, earlier);
        if (reviewed.Prompt != request.Prompt || !reviewed.ContextIds.SequenceEqual(request.ContextIds) ||
            !reviewed.Audience.SequenceEqual(request.Audience)) {
            throw new ConversationRejectedException("This conversation changed. Close the preview and review the latest messages.");
        }
        foreach (var agent in selected) {
            await actions.RequireAgentAsync(detail.Summary, agent, token);
        }
        var audience = await owner.ReviewRoundAudienceAsync(key, reviewed.Audience, reviewed.ContextIds, token);
        await owner.SendAgentQuestionAsync(key, request.SubmissionId, reviewed.Question, reviewed.LastMessageId, audience, token);
        var failures = new List<string>();
        foreach (var agentId in selected) {
            var operation = Guid.NewGuid();
            try {
                var latest = await owner.OpenAsync(key.ConversationId, token: token);
                if (latest?.Summary.MembershipKey != key || !latest.Agents.Any(agent => agent.Id == agentId && agent.SponsorId == actor.UserId) ||
                    !latest.Members.Where(member => member.Membership == ConversationMembership.Active)
                        .Select(member => member.Person.UserId).Order().SequenceEqual(reviewed.Audience)) {
                    return "The question was posted. Participants changed, so remaining requests were stopped.";
                }
                var answer = await actions.RequestAsync(detail.Summary, reviewed.ContextIds, reviewed.Prompt, agentId,
                    operation, request.SubmissionId, token, reviewed.Files);
                await owner.PublishAgentReplyAsync(key, operation, agentId, answer.Text, audience, token);
            } catch (ConversationRejectedException error) {
                var name = detail.Agents.Single(agent => agent.SponsorId == actor.UserId && agent.Id == agentId).Name;
                failures.Add($"{name} — {error.Message}");
            }
        }
        return failures.Count == 0 ? null : $"Question posted. {string.Join(" ", failures)}";
    }
}
