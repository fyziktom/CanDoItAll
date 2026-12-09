using CanDoItAll.Modules.Workspace.ApiAccess;
using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Web.Infrastructure;
using Microsoft.Extensions.Options;

namespace CanDoItAll.Web.Api;

internal sealed class WebApiTokenAdministrationAccess(
    IInteractiveAccessPrincipalProvider interactive,
    IHttpContextAccessor httpContextAccessor,
    IOptions<ApiAccessOptions> options,
    IApiTokenRegistry registry,
    ApiSessionService sessions,
    ISharedProjectSession? shared = null) : IApiTokenAdministrationAccess {
    public async ValueTask<bool> CanManageAsync(CancellationToken cancellationToken = default) {
        var context = httpContextAccessor.HttpContext;
        if (context?.Features.Get<ValidatedApiCredential>() is { Kind: ApiCredentialKind.AdministratorSession } credential) {
            if (!options.Value.AccessManagement.Enabled || context.User.Identity?.IsAuthenticated != true) {
                return false;
            }
            var token = await registry.FindAsync(credential.Id, cancellationToken);
            return token is not null && (await sessions.ResolveIdentityAsync(token, cancellationToken))?.IsAdministrator == true;
        }
        if (context?.Request.Path.StartsWithSegments("/api") == true) {
            return false;
        }
        if (shared is not null) {
            if (!options.Value.AccessManagement.Enabled) {
                return false;
            }
            try {
                return await shared.RequireCurrentAsync(cancellationToken) is SharedProjectActor.Administrator;
            } catch (UnauthorizedAccessException) {
                return false;
            }
        }
        if (!interactive.IsAvailable) {
            return false;
        }
        var principal = await interactive.TryGetTrustedLocalOperatorAsync(cancellationToken);
        return principal?.Identity?.AuthenticationType == LocalOperatorAuthenticationStateProvider.AuthenticationType;
    }
}
