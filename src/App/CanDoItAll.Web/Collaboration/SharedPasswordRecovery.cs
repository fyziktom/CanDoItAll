using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Modules.Workspace.ApiAccess;

namespace CanDoItAll.Web.Collaboration;

internal sealed class SharedPasswordRecovery(IApiUserStore accounts, SharedOpenIdOptions external, TimeProvider clock) {
    internal async Task RequestAsync(string username, CancellationToken token) {
        var normalized = ApiIdentityRules.NormalizeUserName(username);
        var account = (await accounts.ReadAsync(token)).SingleOrDefault(candidate => candidate.NormalizedUserName == normalized);
        if (account is not { Enabled: true, PasswordResetRequestedAtUtc: null } || external.Accounts.ContainsValue(account.Id)) {
            return;
        }
        var requested = clock.GetUtcNow();
        try {
            await accounts.SaveAsync(account with { PasswordResetRequestedAtUtc = requested, Version = checked(account.Version + 1) }, account.Version, token);
        } catch (ApiUserConflictException) {
            var current = (await accounts.ReadAsync(token)).SingleOrDefault(candidate => candidate.Id == account.Id);
            if (current is { Enabled: true, PasswordResetRequestedAtUtc: null } && current.AuthenticationRevision == account.AuthenticationRevision) {
                throw;
            }
        } catch (KeyNotFoundException) {
            // Deletion supersedes a pending recovery request.
        }
    }
}
