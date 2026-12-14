using CanDoItAll.AgentFramework.Llm.SimpleChats.Components;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Ports;
using CanDoItAll.Modules.Workspace.ApiAccess;

namespace CanDoItAll.Web.Collaboration;

internal sealed class SharedConversationScope(SharedProjectWebSession session, ILlmChatConversationOwnership ownership)
    : ILlmChatUiConversationScope {
    public async ValueTask<Guid?> CurrentOwnerAsync(CancellationToken token) {
        var account = await session.RequireAccountAsync(token);
        if (account.IsAdministrator) {
            return null;
        }
        if (account.UserId is not { } id || id == Guid.Empty || !account.Scopes.Contains(ApiAccessScopeNames.ReadLlmChats)) {
            throw new UnauthorizedAccessException();
        }
        return id;
    }

    public async Task<bool> CanAccessAsync(Guid? conversationId, Guid? operationId, CancellationToken token) {
        var account = await CurrentOwnerAsync(token);
        return account is null || await ownership.ContainsAsync(account.Value, conversationId, operationId, token);
    }
}
