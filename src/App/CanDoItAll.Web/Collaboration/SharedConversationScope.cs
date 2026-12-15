using CanDoItAll.AgentFramework.Llm.SimpleChats.Components;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Ports;
using CanDoItAll.Modules.Workspace.ApiAccess;

namespace CanDoItAll.Web.Collaboration;

internal sealed class SharedConversationScope(SharedProjectWebSession session, ILlmChatConversationOwnership ownership)
    : ILlmChatUiConversationScope {
    // The configured administrator has no user row. Reserve a non-UUID user key for this account only.
    private static readonly Guid ConfiguredAdministrator = Guid.AllBitsSet;

    public async ValueTask<Guid> CurrentOwnerAsync(CancellationToken token) =>
        OwnerOf(await session.RequireAccountAsync(token));

    internal static Guid OwnerOf(ApiSessionIdentity account) => account switch {
        { IsAdministrator: true, UserId: null } => ConfiguredAdministrator,
        { IsAdministrator: false, UserId: { } id } when id != Guid.Empty && id != ConfiguredAdministrator &&
            account.Scopes.Contains(ApiAccessScopeNames.ReadLlmChats, StringComparer.Ordinal) => id,
        _ => throw new UnauthorizedAccessException()
    };

    public async Task<bool> CanAccessAsync(Guid? conversationId, Guid? operationId, CancellationToken token) {
        var account = await CurrentOwnerAsync(token);
        return await ownership.ContainsAsync(account, conversationId, operationId, token);
    }
}
