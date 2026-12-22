using System.Security.Claims;
using CanDoItAll.Modules.Prompts;
using CanDoItAll.Web.Collaboration;
using CanDoItAll.Web.Infrastructure;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;

namespace CanDoItAll.Tests.Integration.Api;

public sealed class SharedPromptAuditIdentityTests {
    [Fact]
    public async Task Background_scope_records_service_origin_without_granting_interactive_access() {
        await using var host = await CreateHostAsync();
        await using var scope = host.App.Services.CreateAsyncScope();
        var audit = scope.ServiceProvider.GetRequiredService<IPromptAuditIdentity>();
        var access = scope.ServiceProvider.GetRequiredService<IPromptTestSuiteAccess>();

        Assert.Equal(new PromptAuditActor(PromptActorKind.InternalService), await audit.ResolveAsync(default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => access.RequireAsync(true, default).AsTask());
    }

    [Fact]
    public async Task Unrecognized_shared_session_and_subsequent_sign_out_never_become_background_writes() {
        await using var host = await CreateHostAsync();
        await using var scope = host.App.Services.CreateAsyncScope();
        var audit = scope.ServiceProvider.GetRequiredService<IPromptAuditIdentity>();
        var state = Assert.IsAssignableFrom<IHostEnvironmentAuthenticationStateProvider>(
            scope.ServiceProvider.GetRequiredService<AuthenticationStateProvider>());
        var expired = new ClaimsIdentity([new Claim(SharedWebAuthentication.SessionClaim, Guid.NewGuid().ToString("D"))],
            SharedWebAuthentication.Cookie);
        state.SetAuthenticationState(Task.FromResult(new AuthenticationState(new ClaimsPrincipal(expired))));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => audit.ResolveAsync(default).AsTask());

        state.SetAuthenticationState(Task.FromResult(new AuthenticationState(new ClaimsPrincipal(new ClaimsIdentity()))));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => audit.ResolveAsync(default).AsTask());
    }

    private static Task<ApiTestHost> CreateHostAsync() => ApiTestHost.CreateAsync(true, services => {
        services.AddScoped<AuthenticationStateProvider, SharedAuthenticationStateProvider>();
        services.AddScoped<IInteractiveAccessPrincipalProvider, SharedInteractivePrincipal>();
        services.AddSingleton<SharedOpenIdOptions>();
        services.AddScoped<SharedWebSessionResolver>();
    }, useInMemoryDatabase: true);
}
