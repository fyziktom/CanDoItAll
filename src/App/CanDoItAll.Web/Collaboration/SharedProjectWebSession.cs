using System.Security.Claims;
using CanDoItAll.AgentFramework.ProviderHistory;
using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.Modules.Workspace.ApiAccess;
using CanDoItAll.Web.Api;
using Microsoft.AspNetCore.Components.Authorization;

namespace CanDoItAll.Web.Collaboration;

internal sealed class SharedWebSessionResolver(IApiTokenRegistry registry, ApiSessionService sessions, SharedOpenIdOptions external,
    ICanonicalRuntimeDatabase database) {
    public async Task<(ApiTokenRecord Credential, ApiSessionIdentity Account)?> ResolveAsync(ClaimsPrincipal? principal, CancellationToken cancellationToken) {
        if (principal?.Identity?.AuthenticationType != SharedWebAuthentication.Cookie ||
                !Guid.TryParseExact(principal.FindFirstValue(SharedWebAuthentication.SessionClaim), "D", out var id)) {
            return null;
        }
        var record = await registry.FindAsync(id, cancellationToken);
        var account = record is null ? null : await sessions.ResolveWebIdentityAsync(record, cancellationToken, database.Profile.Profile.Id);
        var issuer = principal.FindFirstValue(SharedWebAuthentication.IssuerClaim);
        var subject = principal.FindFirstValue(SharedWebAuthentication.SubjectClaim);
        if ((issuer is not null || subject is not null) && (issuer != external.Authority || subject is null ||
                !external.Accounts.TryGetValue(subject, out var mappedAccount) || mappedAccount != account?.UserId)) {
            return null;
        }
        return account is null ? null : (record!, account);
    }
}

internal sealed class SharedProjectWebSession(AuthenticationStateProvider authentication, SharedWebSessionResolver resolver,
    IApiTokenRegistry registry, ApiSessionService sessions, IApiUserStore accounts, IHttpContextAccessor http) : ISharedProjectSession, ISharedTransferSession {
    internal event Func<Task>? SessionEnded;
    internal Task NotifySessionEndedAsync() => SessionEnded?.Invoke() ?? Task.CompletedTask;

    public async Task<SharedProjectActor> RequireCurrentAsync(CancellationToken cancellationToken) {
        return Actor(await RequireAccountAsync(cancellationToken));
    }

    public async Task<SharedTransferActor> CurrentAsync(CancellationToken token) {
        return TransferAccess(await RequireAccountAsync(token));
    }

    internal static SharedTransferActor TransferAccess(ApiSessionIdentity account) => new(account.UserId,
        account.Scopes.Contains(ApiAccessScopeNames.SubmitTransfer, StringComparer.Ordinal),
        account.Scopes.Contains(ApiAccessScopeNames.ManageTransfers, StringComparer.Ordinal), account.IsAdministrator, account.UserName) {
            CanAssignPeople = account.IsAdministrator || account.Scopes.Contains(ApiAccessScopeNames.OperateSharedWorkspace) &&
                account.Scopes.Contains(ApiAccessScopeNames.ReadCrmHr) && account.Scopes.Contains(ApiAccessScopeNames.WriteCrmHr)
        };

    public async Task<Guid> ResolveRecipientAsync(string userName, CancellationToken token) {
        var normalized = ApiIdentityRules.NormalizeUserName(userName);
        var users = await accounts.ReadAsync(token);
        return users.SingleOrDefault(user => user.Enabled && user.NormalizedUserName == normalized &&
            user.AllowedScopes.Contains(ApiAccessScopeNames.SubmitTransfer, StringComparer.Ordinal))?.Id
            ?? throw new TransferTicketException("The recipient needs an active account with the Submit transfers permission.");
    }

    public async Task<TransferTicketAuthority> ReadTicketAuthorityAsync(Guid recipientId, Guid? issuerId, CancellationToken token) {
        var users = await accounts.ReadAsync(token);
        ApiUserRecord Active(Guid id, string scope) => users.SingleOrDefault(user => user.Id == id && user.Enabled &&
            user.AllowedScopes.Contains(scope, StringComparer.Ordinal)) ?? throw new UnauthorizedAccessException();
        var recipient = Active(recipientId, ApiAccessScopeNames.SubmitTransfer);
        return new(recipient.Id, recipient.AuthenticationRevision,
            issuerId is { } manager ? Active(manager, ApiAccessScopeNames.ManageTransfers).AuthenticationRevision : null, recipient.UserName);
    }

    internal async Task<ApiSessionIdentity> RequireAccountAsync(CancellationToken cancellationToken) =>
        (await RequireSessionAsync(cancellationToken)).Account;

    internal async Task<(ApiSessionIdentity Account, HistoryCaller Caller)> RequireAgentSessionAsync(CancellationToken token) {
        var (record, account) = await RequireSessionAsync(token);
        if (record.Id == Guid.Empty || record.Kind != ApiCredentialKind.UserSession || account.UserId is null ||
            record.UserId != account.UserId || account.IsAdministrator) {
            throw new UnauthorizedAccessException();
        }
        return (account, new(HistoryAuthenticationKind.ManagedCredential, new ManagedCredentialId(record.Id),
            http.HttpContext?.Features.Get<ValidatedApiCredential>()?.Issuer, record.Subject, record.DisplayName));
    }

    internal async Task<(ApiTokenRecord Credential, ApiSessionIdentity Account)> RequireSessionAsync(CancellationToken cancellationToken) {
        if (http.HttpContext?.Features.Get<SharedWebEndpoints.FileDownloadSession>() is { } file) {
            return await resolver.ResolveAsync(file.Principal, cancellationToken) ?? throw new UnauthorizedAccessException();
        }
        if (http.HttpContext?.Features.Get<ValidatedApiCredential>() is { } credential) {
            var record = await registry.FindAsync(credential.Id, cancellationToken);
            var account = record is null ? null : await sessions.ResolveIdentityAsync(record, cancellationToken);
            if (record is null || account is null || credential.Session is null || credential.Kind != record.Kind ||
                credential.Session.UserId != account.UserId || credential.Session.IsAdministrator != account.IsAdministrator) {
                throw new UnauthorizedAccessException();
            }
            return (record, account);
        }
        return await RequireBrowserSessionAsync(cancellationToken);
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "BL0013", Justification = "Reads the current principal per operation. No identity is retained between calls.")]
    internal async Task<(ApiTokenRecord Credential, ApiSessionIdentity Account)> RequireBrowserSessionAsync(CancellationToken token) {
        var state = await authentication.GetAuthenticationStateAsync();
        return await resolver.ResolveAsync(state.User, token) ?? throw new UnauthorizedAccessException();
    }

    internal async Task<(Guid AccountId, Guid SessionId)> RequireBrowserBindingAsync(CancellationToken token) {
        var current = await RequireBrowserSessionAsync(token);
        return (current.Account.UserId ?? throw new UnauthorizedAccessException(), current.Credential.Id);
    }

    private static SharedProjectActor Actor(ApiSessionIdentity account) => account.IsAdministrator ? new SharedProjectActor.Administrator()
        : new SharedProjectActor.Member(account.UserId ?? throw new UnauthorizedAccessException(), account.Scopes.Contains(ApiAccessScopeNames.ManageTransfers),
            account.Scopes.Contains(ApiAccessScopeNames.ReadProjects),
            account.Scopes.Contains(ApiAccessScopeNames.WriteProjects) || account.Scopes.Contains(ApiAccessScopeNames.WriteProjectStructure),
            account.Scopes.Contains(ApiAccessScopeNames.WriteProjects), account.Scopes.Contains(ApiAccessScopeNames.DelegateWorkspaceAccess),
            account.Scopes.Contains(ApiAccessScopeNames.OperateAcrossProjects), account.Scopes.Contains(ApiAccessScopeNames.CreateProjects));

    internal static ProjectWorkspaceFeatures ProjectFeatures(IReadOnlyList<string> scopes) => scopes.Contains(ApiAccessScopeNames.ReadProjects)
        ? ProjectWorkspaceAccess.AccountCeiling(scopes.Contains(ApiAccessScopeNames.WriteProjects) || scopes.Contains(ApiAccessScopeNames.WriteProjectStructure),
            scopes.Contains(ApiAccessScopeNames.WriteProjects))
        : ProjectWorkspaceFeatures.None;

    public async Task<ProjectWorkspaceFeatures> GetAccountFeaturesAsync(Guid accountId, CancellationToken cancellationToken) {
        var user = (await accounts.ReadAsync(cancellationToken)).SingleOrDefault(row => row.Id == accountId && row.CanSignIn);
        return user is null ? ProjectWorkspaceFeatures.None : ProjectFeatures(user.AllowedScopes);
    }

    public async Task<bool> IsActiveAccountAsync(Guid accountId, CancellationToken cancellationToken) =>
        (await accounts.ReadAsync(cancellationToken)).Any(user => user.Id == accountId && user.CanSignIn);
}
