using System.Security.Claims;
using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.SharedKernel;
using CanDoItAll.Web.Api;

namespace CanDoItAll.Web.Collaboration;

internal sealed class SharedAccountUiPreferences(SharedWebSessionResolver sessions, IUserUiPreferencesStore store) : IAccountUiPreferences {
    public async Task<UserUiPreferencesSnapshot?> ReadAsync(ClaimsPrincipal principal, CancellationToken cancellationToken) {
        var account = await RequireAsync(principal, cancellationToken);
        var preferences = await store.ReadAsync(account, cancellationToken);
        await RequireAsync(principal, cancellationToken);
        return new(account, preferences);
    }

    public async Task<UserUiPreferencesSnapshot?> UpdateAsync(ClaimsPrincipal principal, UserUiPreferencesPatch patch, CancellationToken cancellationToken) {
        var account = await RequireAsync(principal, cancellationToken);
        var preferences = await store.UpdateAsync(account, patch, token => RequireAsync(principal, token), cancellationToken);
        await RequireAsync(principal, cancellationToken);
        return new(account, preferences);
    }

    private async Task<UserUiPreferencesAccount> RequireAsync(ClaimsPrincipal principal, CancellationToken token) {
        var session = await sessions.ResolveAsync(principal, token) ?? throw new UnauthorizedAccessException();
        return session.Account switch {
            { IsAdministrator: true, UserId: null } => UserUiPreferencesAccount.ConfiguredAdministrator,
            { IsAdministrator: false, UserId: { } id } => UserUiPreferencesAccount.ForUser(id),
            _ => throw new UnauthorizedAccessException()
        };
    }
}
