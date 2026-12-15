using CanDoItAll.AgentFramework.Components;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Components.BaseLib;
using CanDoItAll.Conversations.Components.Presentation;
using CanDoItAll.Conversations.Shell;
using CanDoItAll.Modules.AgentFramework.Pages.Components;
using Microsoft.AspNetCore.Components;

namespace CanDoItAll.Modules.AgentFramework;

public static class AgentConversationShellUi {
    public static readonly ConversationPresentationKey NewChat = new("new-chat");
    public static readonly ConversationPresentationKey History = new("history");

    public static ConversationShellParticipant Participant(string sourceId, AgentDefinition agent,
        ConversationPresentationKey key, bool busy, ProviderProfile? provider = null,
        IEnumerable<string>? teams = null, bool showModel = true, string? itemTestId = null, string? startTestId = null) =>
        new(sourceId, ConversationParticipantKind.Agent, AgentParticipantPresentationMapper.MapCompactItem(
            agent, false, busy, itemTestId ?? $"floating-agent-chat-agent-list-item-{agent.Id:N}",
            $"floating-agent-chat-agent-list-select-{agent.Id:N}",
            [
                new(NewChat, $"Start a new chat with {agent.Name}", "add_comment",
                    startTestId ?? $"floating-agent-chat-agent-list-new-chat-{agent.Id:N}", busy),
                new(History, $"Open chat history for {agent.Name}", "history",
                    $"floating-agent-chat-agent-list-history-{agent.Id:N}", busy, ParticipantActionStyle.Light)
            ], key, provider, teams, showModel));

    public static ConversationShellWindowDescriptor Window<TContent>(ConversationShellWindowKey key,
        AgentChatIdentity agent, IDictionary<string, object> parameters) where TContent : IComponent =>
        new(key, ConversationParticipantKind.Agent, "floating-agent-chat-window", $"Chat with {agent.Name}",
            "Active agent chat", agent.Name, agent.RoleTitle, typeof(TContent), parameters, keepContentMounted: true) {
                Avatar = new(agent.Name, agent.AvatarImageUrl, string.Empty, agent.Name)
            };

    public static async Task<Guid?> SelectThreadAsync(DialogService dialogs, AgentDefinition agent,
        IReadOnlyList<ChatSessionSummaryRecord> summaries, Guid? activeSessionId, CancellationToken token) {
        token.ThrowIfCancellationRequested();
        var sessions = summaries.Take(AgentThreadHistoryDialog.MaxThreadCount).ToArray();
        var result = await dialogs.OpenAsync<AgentThreadHistoryDialog>("Agent thread history",
            new Dictionary<string, object?> {
                [nameof(AgentThreadHistoryDialog.Agent)] = agent,
                [nameof(AgentThreadHistoryDialog.SessionSummaries)] = sessions,
                [nameof(AgentThreadHistoryDialog.SelectedSessionId)] = activeSessionId
            },
            new DialogOptions {
                Eyebrow = "Floating agent chat",
                Subtitle = $"{agent.Name} / latest {sessions.Length} thread(s)",
                Size = ModalSize.Wide,
                DenseChrome = true,
                TestId = "floating-agent-chat-history-dialog",
                AriaLabel = "Agent thread history"
            }, token);
        if (token.IsCancellationRequested || result is not Guid sessionId) {
            return null;
        }
        if (!sessions.Any(session => session.Id == sessionId)) {
            throw new InvalidOperationException("The selected thread was not part of the opening Agent history.");
        }
        return sessionId;
    }

    public static async Task<FloatingAgentChatCloseDecision> ConfirmCloseAsync(DialogService dialogs,
        ActiveAgentChat chat, CancellationToken token) {
        var result = await dialogs.OpenAsync<FloatingAgentChatCloseDialog>("Close active chat",
            new Dictionary<string, object?> {
                [nameof(FloatingAgentChatCloseDialog.Chat)] = chat
            },
            new DialogOptions {
                Eyebrow = "Floating agent chat",
                Subtitle = chat.Agent.Name,
                Size = ModalSize.Compact,
                DenseChrome = true,
                TestId = "floating-agent-chat-close-confirmation",
                AriaLabel = "Close active agent chat"
            }, token);
        return result is FloatingAgentChatCloseDecision decision ? decision : FloatingAgentChatCloseDecision.Cancel;
    }
}
