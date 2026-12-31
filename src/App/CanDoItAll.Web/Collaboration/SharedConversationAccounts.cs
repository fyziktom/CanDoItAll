using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Modules.Collaboration;
using CanDoItAll.Modules.Workspace.ApiAccess;
using CanDoItAll.Web.Api;
using Microsoft.Extensions.Options;

namespace CanDoItAll.Web.Collaboration;

internal sealed class SharedConversationAccounts(SharedProjectWebSession session, IApiUserStore users,
    IOptions<ApiAccessOptions> options, IHttpContextAccessor http) : IConversationAccounts {
    internal static bool IsPerson(ApiSessionIdentity account) =>
        !account.IsAdministrator && account.UserId is { } id && id != Guid.Empty;

    public async Task<ConversationPerson> RequireCurrentAsync(CancellationToken token = default) {
        var request = http.HttpContext;
        var permission = request?.GetEndpoint()?.Metadata.GetMetadata<ApiPermissionMetadata>();
        var external = permission is not null && ConversationApi.IsScope(permission.Scope);
        if (external && !ConversationApi.Allowed(request!, permission!.Scope)) {
            throw new UnauthorizedAccessException();
        }
        var (credential, account) = external
            ? await session.RequireSessionAsync(token)
            : await session.RequireBrowserSessionAsync(token);
        if (!IsPerson(account) || credential.Kind != ApiCredentialKind.UserSession ||
            account.UserId is not { } id || credential.UserId != id ||
            external && !account.Scopes.Contains(permission!.Scope, StringComparer.Ordinal)) {
            throw new UnauthorizedAccessException("Private conversations require a signed-in workspace account.");
        }
        return new(id, account.DisplayName);
    }

    public async Task<ConversationPerson?> FindAsync(Guid userId, CancellationToken token = default) {
        await RequireCurrentAsync(token);
        var user = (await users.ReadAsync(token)).SingleOrDefault(candidate => candidate.Id == userId);
        return user is not null && CanParticipate(user) ? new(user.Id, user.DisplayName) : null;
    }

    public async Task<IReadOnlyList<ConversationPerson>> SearchAsync(string query, CancellationToken token = default) {
        var current = await RequireCurrentAsync(token);
        var term = query.Trim();
        return (await users.ReadAsync(token))
            .Where(user => user.Id != current.UserId && user.DisplayName.Contains(term, StringComparison.OrdinalIgnoreCase) &&
                CanParticipate(user))
            .OrderBy(user => user.DisplayName, StringComparer.OrdinalIgnoreCase).ThenBy(user => user.Id)
            .Take(CollaborationListWindow.Size)
            .Select(user => new ConversationPerson(user.Id, user.DisplayName))
            .ToArray();
    }

    internal async Task<IReadOnlyList<ConversationPerson>> ReadOperatorsAsync(CancellationToken token) {
        await RequireCurrentAsync(token);
        return (await users.ReadAsync(token))
            .Where(user => CanParticipate(user) &&
                AccountResourceAccess.CanOperateAcrossProjects(user.AllowedScopes, AccountResourceKind.Process))
            .Select(user => new ConversationPerson(user.Id, user.DisplayName)).ToArray();
    }

    private bool CanParticipate(ApiUserRecord user) => user.Id != Guid.Empty && user.CanSignIn &&
        user.NormalizedUserName != ApiIdentityRules.NormalizeUserName(options.Value.BootstrapAdmin.UserName) &&
        ApiPasswordService.IsSupportedHash(user.PasswordHash);
}
