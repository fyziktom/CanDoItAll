using System.Security.Claims;
using CanDoItAll.Web.Infrastructure;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server.Circuits;

namespace CanDoItAll.Web.Collaboration;

internal sealed class SharedInteractivePrincipal(AuthenticationStateProvider authentication, IHttpContextAccessor http) : IInteractiveAccessPrincipalProvider {
    public bool IsAvailable => http.HttpContext?.Request.Path.StartsWithSegments("/api") != true;

    public async ValueTask<ClaimsPrincipal> GetCurrentAsync(CancellationToken cancellationToken) =>
        http.HttpContext is { User.Identity.AuthenticationType: SharedWebAuthentication.Cookie } context ? context.User
            : (await authentication.GetAuthenticationStateAsync().WaitAsync(cancellationToken)).User;
}

internal sealed class SharedCircuitAccess(SharedProjectWebSession session, NavigationManager navigation,
    ILogger<SharedCircuitAccess> logger) : CircuitHandler {
    public override Func<CircuitInboundActivityContext, Task> CreateInboundActivityHandler(Func<CircuitInboundActivityContext, Task> next) =>
        async activity => {
            try {
                await session.RequireAccountAsync(default);
            } catch (UnauthorizedAccessException) {
                navigation.NavigateTo(SharedWebAuthentication.LoginPath, forceLoad: true);
                return;
            } catch (Exception error) {
                logger.LogWarning(error, "Unable to verify a shared circuit before dispatching its event.");
                navigation.NavigateTo(SharedWebAuthentication.LoginPath, forceLoad: true);
                return;
            }
            await next(activity);
        };
}
