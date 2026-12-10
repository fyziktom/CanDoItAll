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
    public override Func<CircuitInboundActivityContext, Task> CreateInboundActivityHandler(Func<CircuitInboundActivityContext, Task> next) {
        var admission = new SharedCircuitAdmission(ValidateAsync);
        return activity => admission.DispatchAsync(() => next(activity));
    }

    private async Task<bool> ValidateAsync() {
        try {
            await session.RequireAccountAsync(default);
            return true;
        } catch (UnauthorizedAccessException) {
            navigation.NavigateTo(SharedWebAuthentication.LoginPath, forceLoad: true);
        } catch (Exception error) {
            logger.LogWarning(error, "Unable to verify a shared circuit before dispatching its event.");
            navigation.NavigateTo(SharedWebAuthentication.LoginPath, forceLoad: true);
        }
        return false;
    }
}

internal sealed class SharedCircuitAdmission(Func<Task<bool>> validate) {
    private Task previousDispatch = Task.CompletedTask;

    public async Task DispatchAsync(Func<Task> dispatch) {
        var admitted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var previous = Interlocked.Exchange(ref previousDispatch, admitted.Task);
        Task activity;
        try {
            await previous;
            if (!await validate()) {
                return;
            }
            activity = dispatch();
        } finally {
            // A dispatched activity may await a browser reply delivered by the next activity.
            admitted.SetResult();
        }
        await activity;
    }
}
