using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Common;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Modules.Collaboration;

namespace CanDoItAll.Web.Collaboration;

internal sealed record FloatingThread(Guid AgentId, string Name, string? Avatar, Guid Id, string Title, DateTimeOffset UpdatedAt,
    Guid? DefinitionId = null, bool Archived = false);
internal sealed record FloatingMessage(Guid Id, bool IsMine, string Text, DateTimeOffset SentAt, bool Clipped) {
    public static FloatingMessage Preview(Guid id, bool mine, string text, DateTimeOffset sentAt) {
        var length = Math.Min(text.Length, ConversationLimits.Body);
        if (length < text.Length && char.IsHighSurrogate(text[length - 1])) {
            length--;
        }
        return new(id, mine, text[..length], sentAt, length < text.Length);
    }
}
internal sealed record FloatingTranscript(FloatingThread Thread, IReadOnlyList<FloatingMessage> Messages, bool HasOlder,
    LlmChatTranscriptCursor? Cursor = null, LlmChatTranscriptCursor? Next = null);
internal sealed record FloatingChatPage(IReadOnlyList<FloatingThread> Threads, bool HasOlder, LlmChatConversationCursor? Next = null);

internal sealed class PersonalFloatingChatHistory(PersonalConversationAccounts accounts, ISandboxWorkspaceStore workspace,
    IAgentFrameworkWorkspaceService agents, IAgentChatContextRegistry contexts, PersonalConversationAgents runtime) {
    internal const int PageSize = 20;

    private ISandboxWorkspaceChatQueryStore Index => workspace as ISandboxWorkspaceChatQueryStore
        ?? throw new ConversationRejectedException("This workspace does not support indexed agent history.");

    public async Task<FloatingChatPage> SearchAsync(string query, FloatingThread? before, CancellationToken token, int take = PageSize) {
        await accounts.RequireCurrentAsync(token);
        var available = await ReadableAsync(token);
        var names = available.ToDictionary(pair => pair.Key, pair => pair.Value.Name);
        ChatHistoryCursor? cursor = before is null ? null : new(before.UpdatedAt, before.Id);
        var matches = await Index.SearchChatHistoryAsync(new(names, query, cursor, checked(take + 1)), token);
        await accounts.RequireCurrentAsync(token);
        var current = contexts.Capture();
        if (matches.Any(item => !available.ContainsKey(item.AgentId) || current?.CanRead(item.AgentId) == false)) {
            throw new UnauthorizedAccessException();
        }
        var page = matches.Take(take).Select(item => Thread(available[item.AgentId], item.Id, item.Title, item.UpdatedAtUtc)).ToArray();
        return new(page, matches.Count > take);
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
            messages.Add(FloatingMessage.Preview(message.Id, message.Role == ChatMessageRole.User, message.Content, message.CreatedAtUtc));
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
