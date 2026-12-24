using CanDoItAll.AgentFramework.Llm.SimpleChats.Common;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Operations;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Ports;
using CanDoItAll.AgentFramework.ProviderHistory;
using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Modules.AgentFramework;
using CanDoItAll.Modules.Workspace.ApiAccess;
using CanDoItAll.Web.Collaboration;
using Microsoft.Extensions.Options;

namespace CanDoItAll.Web.Api;

internal sealed class WebLlmChatExecutionAuthority(WebCurrentPrincipalResolver principals, IApiTokenRegistry tokens,
    ApiSessionService sessions, RemoteTemplatePublicationStore publications, ILlmChatConversationOwnership ownership,
    IOptions<ApiAccessOptions> options, TimeProvider clock) : ILlmChatExecutionAuthority {
    public async ValueTask<HistoryCaller> ResolveOwnerAsync(LlmChatConversationId conversation, Guid ownerAccountId,
        CancellationToken token) {
        WebCurrentPrincipal principal;
        try {
            principal = await principals.ResolveAsync(token);
            await principals.RequireScopeAsync(principal, ApiAuthorizationPolicies.ExecuteLlmChats, ApiAccessScopeNames.ExecuteLlmChats, token);
        } catch (WebCurrentPrincipalDeniedException) {
            throw Denied();
        }
        if (principal.Credential is not { } credential ||
            await sessions.ResolveIdentityAsync(credential, token) is not { } account ||
            SharedConversationScope.OwnerOf(account) != ownerAccountId ||
            !await ownership.ContainsAsync(ownerAccountId, conversation.Value, null, token)) {
            throw Denied();
        }
        return new(HistoryAuthenticationKind.ManagedCredential, new ManagedCredentialId(credential.Id),
            principal.Issuer, credential.Subject, credential.DisplayName);
    }

    public async ValueTask RequireAsync(LlmChatOperation operation, LlmChatDefinitionId definition, bool protectedTransfer,
        CancellationToken token) {
        if (operation.RequiresPublication == true &&
            !await publications.IsApiAvailableAsync(RemoteTemplateKind.SimpleChat, definition.Value, token)) {
            throw Denied();
        }
        await RequireReplayAsync(operation, definition, token);
    }

    public async ValueTask RequireReplayAsync(LlmChatOperation operation, LlmChatDefinitionId definition, CancellationToken token) {
        if (operation.RequiresPublication is not { } api || api && !options.Value.Enabled) {
            throw Denied();
        }
        var caller = operation.HistoryCaller;
        if (caller is null && !api) {
            return;
        }
        if (api && caller?.Kind == HistoryAuthenticationKind.AuthenticationDisabled && !options.Value.Authorization.Enabled) {
            return;
        }
        if (caller is not { Kind: HistoryAuthenticationKind.ManagedCredential, CredentialId: { } id } ||
            caller.Issuer is { } issuer && issuer != options.Value.Authorization.Issuer ||
            await tokens.FindAsync(id.Value, token) is not { } credential ||
            credential.GetStatus(clock.GetUtcNow()) != ApiTokenStatus.Active ||
            credential.Subject != caller.Subject || !credential.Scopes.Contains(ApiAccessScopeNames.ExecuteLlmChats, StringComparer.Ordinal)) {
            throw Denied();
        }
        if (credential.Kind == ApiCredentialKind.Machine && api) {
            return;
        }
        var account = await sessions.ResolveIdentityAsync(credential, token);
        if (account is null || !account.Scopes.Contains(ApiAccessScopeNames.ExecuteLlmChats, StringComparer.Ordinal) ||
            !api && !await ownership.ContainsAsync(SharedConversationScope.OwnerOf(account), operation.ConversationId.Value, null, token)) {
            throw Denied();
        }
    }

    private static UnauthorizedAccessException Denied() =>
        new("Current Simple Chat execution authority could not be confirmed.");
}
