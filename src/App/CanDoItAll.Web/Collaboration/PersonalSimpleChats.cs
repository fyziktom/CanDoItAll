using CanDoItAll.AgentFramework.Llm.Abstractions;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Application;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Common;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Components;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Conversations;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Definitions;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Ports;
using CanDoItAll.Conversations.Shell;
using CanDoItAll.Modules.Collaboration;

namespace CanDoItAll.Web.Collaboration;

internal sealed class PersonalSimpleChats(PersonalConversationAccounts accounts, ILlmChatDefinitionUiGateway definitions,
    ILlmChatConversationUiGateway conversations, ILlmChatConversationOwnership ownership, IEnumerable<IConversationShellContributor> sources) {
    private const int PageSize = PersonalFloatingChatHistory.PageSize;
    private LlmChatConversationShellContributor Windows => sources.OfType<LlmChatConversationShellContributor>().Single();

    public async Task<LlmChatPage<LlmChatDefinitionListItem, LlmChatDefinitionCursor>> ChoicesAsync(
        string query, LlmChatDefinitionCursor? cursor, CancellationToken token) {
        await accounts.RequireCurrentAsync(token);
        while (true) {
            var page = Require(await definitions.ListPageAsync(new(PageSize, LlmChatDefinitionStatus.Active, cursor, query), token));
            await accounts.RequireCurrentAsync(token);
            var choices = page.Items.Where(item => item.Decision is null && item.Status == LlmChatDefinitionStatus.Active).ToArray();
            if (choices.Length > 0 || page.NextCursor is not { } next || cursor == next) {
                return page with { Items = choices };
            }
            cursor = next;
        }
    }

    public async Task<LlmChatUiResult<LlmChatConversationView>> StartAsync(LlmChatDefinitionListItem selection, string title, CancellationToken token) {
        await accounts.RequireCurrentAsync(token);
        var result = await Windows.StartWindowAsync(selection, title, token);
        await accounts.RequireCurrentAsync(token);
        return result;
    }

    public async Task<FloatingChatPage> SearchAsync(string query, LlmChatConversationCursor? cursor, CancellationToken token, int take = PageSize) {
        await accounts.RequireCurrentAsync(token);
        var threads = new List<FloatingThread>();
        while (threads.Count < take) {
            var size = Math.Min(take - threads.Count, LlmChatConversationQuery.MaximumTake);
            var page = Require(await conversations.ListPageAsync(new(size, cursor: cursor) {
                Filter = new(LlmChatConversationOrigin.Application, query)
            }, token));
            await accounts.RequireCurrentAsync(token);
            threads.AddRange(page.Items.Select(Thread));
            if (page.NextCursor is null || page.NextCursor == cursor) {
                return new(threads, false);
            }
            cursor = page.NextCursor;
        }
        return new(threads, true, cursor);
    }

    public async Task<FloatingTranscript> ReadAsync(FloatingThread thread, LlmChatTranscriptCursor? cursor, CancellationToken token) {
        await RequirePersonalAsync(thread, token);
        var chat = Require(await conversations.GetAsync(thread.Id, new(PageSize, cursor), token));
        await accounts.RequireCurrentAsync(token);
        if (chat.Conversation.ConversationId != thread.Id || chat.Conversation.DefinitionId != thread.DefinitionId) {
            throw new UnauthorizedAccessException();
        }
        var messages = chat.Messages.Where(message => message.Role is LlmMessageRole.User or LlmMessageRole.Assistant &&
            !string.IsNullOrWhiteSpace(message.Text)).Select(message => FloatingMessage.Preview(message.EntryId,
                message.Role == LlmMessageRole.User, message.Text, message.CreatedAtUtc)).ToArray();
        return new(Thread(chat.Conversation), messages, false, cursor, chat.NextMessageCursor);
    }

    public async Task<string> ReadAnswerAsync(FloatingTranscript transcript, FloatingMessage message, CancellationToken token) {
        var current = await ReadAsync(transcript.Thread, transcript.Cursor, token);
        if (message.IsMine || message.Clipped || !current.Messages.Contains(message)) {
            throw new ConversationRejectedException("The answer changed. Review the current conversation.");
        }
        return message.Text;
    }

    public async Task ResumeAsync(FloatingThread thread, CancellationToken token) {
        var definition = await RequirePersonalAsync(thread, token);
        Require(await Windows.ResumeWindowAsync(thread.Id, definition, token));
    }

    private async Task<Guid> RequirePersonalAsync(FloatingThread thread, CancellationToken token) {
        await accounts.RequireCurrentAsync(token);
        if (thread.DefinitionId is not { } definition || await ownership.HasPrivateOwnerAsync(thread.Id, null, token)) {
            throw new UnauthorizedAccessException();
        }
        return definition;
    }

    private static FloatingThread Thread(LlmChatConversationListItem item) => item.Origin == LlmChatConversationOrigin.Application
        ? new(Guid.Empty, item.DefinitionName, null, item.ConversationId, item.Title, item.UpdatedAtUtc,
            item.DefinitionId, item.Status == LlmChatConversationStatus.Archived)
        : throw new UnauthorizedAccessException();

    private static T Require<T>(LlmChatUiResult<T> result) where T : class => result.Value ??
        throw new ConversationRejectedException(result.Failures.FirstOrDefault()?.Message ?? "Check access to Simple Chats.");
}
