using System.Security.Claims;
using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.Modules.Workspace.ApiAccess;
using CanDoItAll.Web.Api;
using Microsoft.AspNetCore.Components.Authorization;

namespace CanDoItAll.Web.Collaboration;

internal sealed class SharedWebSessionResolver(IApiTokenRegistry registry, ApiSessionService sessions, SharedOpenIdOptions external) {
    public async Task<(Guid SessionId, ApiSessionIdentity Account)?> ResolveAsync(ClaimsPrincipal? principal, CancellationToken cancellationToken) {
        if (principal?.Identity?.AuthenticationType != SharedWebAuthentication.Cookie ||
                !Guid.TryParseExact(principal.FindFirstValue(SharedWebAuthentication.SessionClaim), "D", out var id)) {
            return null;
        }
        var record = await registry.FindAsync(id, cancellationToken);
        var account = record is null ? null : await sessions.ResolveWebIdentityAsync(record, cancellationToken);
        var issuer = principal.FindFirstValue(SharedWebAuthentication.IssuerClaim);
        var subject = principal.FindFirstValue(SharedWebAuthentication.SubjectClaim);
        if ((issuer is not null || subject is not null) && (issuer != external.Authority || subject is null ||
                !external.Accounts.TryGetValue(subject, out var mappedAccount) || mappedAccount != account?.UserId)) {
            return null;
        }
        return account is null ? null : (id, account);
    }
}

internal sealed class SharedProjectWebSession(AuthenticationStateProvider authentication, SharedWebSessionResolver resolver,
    IApiTokenRegistry registry, ApiSessionService sessions, IApiUserStore accounts, IHttpContextAccessor http) : ISharedProjectSession, ISharedTransferSession {
    public async Task<SharedProjectActor> RequireCurrentAsync(CancellationToken cancellationToken) {
        return Actor(await RequireAccountAsync(cancellationToken));
    }

    public async Task<SharedTransferActor> CurrentAsync(CancellationToken token) {
        var account = await RequireAccountAsync(token);
        return new(account.UserId, account.Scopes.Contains(ApiAccessScopeNames.SubmitTransfer, StringComparer.Ordinal), account.IsAdministrator);
    }

    private async Task<ApiSessionIdentity> RequireAccountAsync(CancellationToken cancellationToken) {
        if (http.HttpContext?.Features.Get<SharedWebEndpoints.FileDownloadSession>() is { } file) {
            return (await resolver.ResolveAsync(file.Principal, cancellationToken))?.Account ?? throw new UnauthorizedAccessException();
        }
        if (http.HttpContext?.Features.Get<ValidatedApiCredential>() is { Session: not null } credential) {
            var record = await registry.FindAsync(credential.Id, cancellationToken);
            var account = record is null ? null : await sessions.ResolveIdentityAsync(record, cancellationToken);
            return account ?? throw new UnauthorizedAccessException();
        }
        var state = await authentication.GetAuthenticationStateAsync();
        var current = await resolver.ResolveAsync(state.User, cancellationToken) ?? throw new UnauthorizedAccessException();
        return current.Account;
    }

    private static SharedProjectActor Actor(ApiSessionIdentity account) => account.IsAdministrator ? new SharedProjectActor.Administrator()
        : new SharedProjectActor.Member(account.UserId ?? throw new UnauthorizedAccessException());

    public async Task<bool> IsActiveAccountAsync(Guid accountId, CancellationToken cancellationToken) =>
        (await accounts.ReadAsync(cancellationToken)).Any(user => user.Id == accountId && user.Enabled);
}
