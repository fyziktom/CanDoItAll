using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Modules.Collaboration;

namespace CanDoItAll.Web.Collaboration;

internal sealed record FloatingThread(Guid AgentId, string Agent, string? Avatar, Guid Id, string Title, DateTimeOffset UpdatedAt);
internal sealed record FloatingMessage(Guid Id, bool IsMine, string Text, DateTimeOffset SentAt, bool Clipped);
internal sealed record FloatingTranscript(FloatingThread Thread, IReadOnlyList<FloatingMessage> Messages, bool HasOlder);
internal sealed record FloatingChatPage(IReadOnlyList<FloatingThread> Threads, bool HasOlder);

internal sealed class PersonalFloatingChatHistory(PersonalConversationAccounts accounts, ISandboxWorkspaceStore workspace,
    IAgentFrameworkWorkspaceService agents, IAgentChatContextRegistry contexts, PersonalConversationAgents runtime) {
    internal const int PageSize = 20;

    private ISandboxWorkspaceChatQueryStore Index => workspace as ISandboxWorkspaceChatQueryStore
        ?? throw new ConversationRejectedException("This workspace does not support indexed agent history.");

    public async Task<FloatingChatPage> SearchAsync(string query, FloatingThread? before, CancellationToken token) {
        await accounts.RequireCurrentAsync(token);
        var sessions = await Index.ListChatSessionSummariesAsync(cancellationToken: token);
        var available = await ReadableAsync(token);
        var filter = query.Trim();
        var matches = sessions.Where(item => item.MessageCount > 0 && available.TryGetValue(item.AgentId, out var agent) &&
            (before is null || item.UpdatedAtUtc < before.UpdatedAt ||
                item.UpdatedAtUtc == before.UpdatedAt && item.Id.CompareTo(before.Id) > 0) &&
            (item.Title.Contains(filter, StringComparison.OrdinalIgnoreCase) || agent.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(item => item.UpdatedAtUtc).ThenBy(item => item.Id)
            .Take(PageSize + 1).ToArray();
        var page = matches.Take(PageSize).Select(item => Thread(available[item.AgentId], item.Id, item.Title, item.UpdatedAtUtc)).ToArray();
        return new(page, matches.Length > PageSize);
    }

    public async Task<FloatingTranscript> ReadAsync(FloatingThread thread, Guid? before, CancellationToken token) {
        var (agent, session) = await RequireSessionAsync(thread, token);
        var end = session.Messages.Count;
        if (before is { } anchor) {
            end = session.Messages.TakeWhile(message => message.Id != anchor).Count();
            if (end == session.Messages.Count) {
                throw new ConversationRejectedException("The conversation changed. Open the latest messages again.");
            }
        }
        var messages = new List<FloatingMessage>(PageSize);
        var older = false;
        for (var index = end - 1; index >= 0; index--) {
            var message = session.Messages[index];
            if (!Visible(message)) {
                continue;
            }
            if (messages.Count == PageSize) {
                older = true;
                break;
            }
            var length = Math.Min(message.Content.Length, ConversationLimits.Body);
            if (length < message.Content.Length && char.IsHighSurrogate(message.Content[length - 1])) {
                length--;
            }
            messages.Add(new(message.Id, message.Role == ChatMessageRole.User, message.Content[..length],
                message.CreatedAtUtc, length < message.Content.Length));
        }
        messages.Reverse();
        return new(Thread(agent, session.Id, session.Title, session.UpdatedAtUtc), messages, older);
    }

    public async Task<string> ReadAnswerAsync(FloatingThread thread, FloatingMessage answer, CancellationToken token) {
        var (_, session) = await RequireSessionAsync(thread, token);
        var source = session.Messages.SingleOrDefault(message => message.Id == answer.Id);
        if (source is not { Role: ChatMessageRole.Assistant } || !Visible(source) || answer.Clipped || source.Content != answer.Text) {
            throw new ConversationRejectedException("This answer changed. Review the current conversation.");
        }
        return source.Content;
    }

    public async Task ResumeAsync(FloatingThread thread, CancellationToken token) {
        await RequireSessionAsync(thread, token);
        await runtime.OpenOwnAsync(thread.AgentId, thread.Id, token);
    }

    private async Task<(AgentDefinition, ChatSessionRecord)> RequireSessionAsync(FloatingThread thread, CancellationToken token) {
        await accounts.RequireCurrentAsync(token);
        var session = await Index.GetChatSessionAsync(thread.Id, token);
        var available = await ReadableAsync(token);
        if (session is null || session.Id != thread.Id || session.AgentId != thread.AgentId ||
            !available.TryGetValue(thread.AgentId, out var agent)) {
            throw new UnauthorizedAccessException();
        }
        return (agent, session);
    }

    private async Task<Dictionary<Guid, AgentDefinition>> ReadableAsync(CancellationToken token) {
        var catalog = await agents.ListAgentsAsync(false, token);
        await accounts.RequireCurrentAsync(token);
        var context = contexts.Capture();
        return catalog.Where(agent => agent is { IsTemplate: false, Status: AgentLifecycleStatus.Active } &&
            (context is null || context.CanRead(agent.Id))).ToDictionary(agent => agent.Id);
    }

    private static bool Visible(ChatMessageRecord message) =>
        message.Role is ChatMessageRole.User or ChatMessageRole.Assistant &&
        message.ToolEvidenceOwnership is null && !string.IsNullOrWhiteSpace(message.Content);

    private static FloatingThread Thread(AgentDefinition agent, Guid id, string title, DateTimeOffset updatedAt) =>
        new(agent.Id, agent.Name, ConversationAgentDirectory.Avatar(agent.AvatarImageUrl), id,
            string.IsNullOrWhiteSpace(title) ? "Untitled chat" : title, updatedAt);
}
