using System.Security.Claims;
using CanDoItAll.Web.Infrastructure;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server;
using Microsoft.AspNetCore.Components.Server.Circuits;

namespace CanDoItAll.Web.Collaboration;

internal sealed class SharedAuthenticationStateProvider : ServerAuthenticationStateProvider {
    public SharedAuthenticationStateProvider() {
        AuthenticationStateChanged += _ => IsInitialized = true;
    }

    public bool IsInitialized { get; private set; }
}

internal sealed class SharedInteractivePrincipal(AuthenticationStateProvider authentication, IHttpContextAccessor http) : IInteractiveAccessPrincipalProvider {
    public bool IsAvailable => http.HttpContext is { } context
        ? !context.Request.Path.StartsWithSegments("/api")
        : authentication is not SharedAuthenticationStateProvider { IsInitialized: false };

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "BL0013", Justification = "Reads the current principal per operation. No identity is retained between calls.")]
    public async ValueTask<ClaimsPrincipal> GetCurrentAsync(CancellationToken cancellationToken) =>
        http.HttpContext is { User.Identity.AuthenticationType: SharedWebAuthentication.Cookie } context ? context.User
            : (await authentication.GetAuthenticationStateAsync().WaitAsync(cancellationToken)).User;
}

internal sealed class SharedCircuitAccess(SharedProjectWebSession session,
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
            await session.NotifySessionEndedAsync();
        } catch (Exception error) {
            logger.LogWarning(error, "Unable to verify a shared circuit before dispatching its event.");
            await session.NotifySessionEndedAsync();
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
