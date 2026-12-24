using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.ProviderHistory;
using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Modules.Workspace.ApiAccess;
using CanDoItAll.SharedKernel;
using CanDoItAll.Web.Api;
using CanDoItAll.Web.Collaboration;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using static CanDoItAll.Tests.Integration.Api.ApiUserSessionIntegrationTests;

namespace CanDoItAll.Tests.Integration.Api;

[Trait("Category", "HostPlatform")]
public sealed class SharedAgentCallerTests {
    [Fact]
    public async Task Browser_and_API_bind_the_same_registered_session_while_distinct_sessions_keep_independent_limits() {
        var password = Password();
        var provider = Guid.NewGuid();
        await using var host = await ApiTestHost.CreateAsync(true, Configure, apiConfiguration: new Dictionary<string, string?> {
            ["Api:UserAuthentication:Enabled"] = "true",
            ["Api:UserAuthentication:AllowLoopbackHttp"] = "true",
            ["Api:AccessManagement:Enabled"] = "true",
            ["Api:BootstrapAdmin:PasswordHash"] = new ApiPasswordService().Hash(password),
            ["ProviderDispatch:Shared"] = "true",
            ["ProviderDispatch:Resources:0:Id"] = Guid.NewGuid().ToString(),
            ["ProviderDispatch:Resources:0:ProviderIds:0"] = provider.ToString(),
            ["ProviderDispatch:Resources:0:Capacity"] = "2",
            ["ProviderDispatch:Resources:0:PerAccount"] = "1"
        });
        SetToken(host.Client, (await LoginAsync(host.Client, "admin", password)).Token);
        var user = await CreateUserAsync(host.Client, "agent-operator", password,
            [ApiAccessScopeNames.ReadAgents, ApiAccessScopeNames.ExecuteAgents]);
        await using var scope = host.App.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var session = services.GetRequiredService<SharedProjectWebSession>();
        var sessions = services.GetRequiredService<ApiSessionService>();
        var browser = Assert.IsAssignableFrom<IHostEnvironmentAuthenticationStateProvider>(
            services.GetRequiredService<AuthenticationStateProvider>());
        var first = Assert.IsType<ApiTokenRecord>(await sessions.OpenPasswordSessionAsync(new(user.UserName, password), default));
        var second = Assert.IsType<ApiTokenRecord>(await sessions.OpenPasswordSessionAsync(new(user.UserName, password), default));
        Assert.Equal(first.DisplayName, second.DisplayName);
        Assert.NotEqual(first.Id, second.Id);
        browser.SetAuthenticationState(Task.FromResult(new AuthenticationState(SharedWebAuthentication.SessionTicket(first.Id))));
        var firstSession = await session.RequireAgentSessionAsync(default);
        Assert.Equal(new PromptCredential(first.Id), firstSession.Caller.ToPromptCredential());
        browser.SetAuthenticationState(Task.FromResult(new AuthenticationState(SharedWebAuthentication.SessionTicket(second.Id))));
        var next = await session.RequireAgentSessionAsync(default);
        Assert.Equal(new PromptCredential(second.Id), next.Caller.ToPromptCredential());
        var registry = services.GetRequiredService<IApiTokenRegistry>();
        var accessor = services.GetRequiredService<IHttpContextAccessor>();
        var http = new DefaultHttpContext();
        accessor.HttpContext = http;
        try {
            http.Features.Set(new ValidatedApiCredential(first.Id, "issuer", first.DisplayName, first.Kind, firstSession.Account));
            var api = await session.RequireAgentSessionAsync(default);
            Assert.Equal(firstSession.Caller.CredentialId, api.Caller.CredentialId);
            var slots = services.GetRequiredService<IProviderDispatchReservations>();
            ProviderTransferReservation Transfer(HistoryCaller caller) =>
                new(provider, Guid.NewGuid(), caller.CredentialId!.Value.Value, false, []);
            var a = Transfer(api.Caller);
            var b = Transfer(next.Caller);
            Assert.True(await slots.TryReserveAsync(a, default));
            try {
                Assert.False(await slots.TryReserveAsync(Transfer(firstSession.Caller), default));
                Assert.True(await slots.TryReserveAsync(b, default));
                await slots.ReleaseAsync(b.TransferId, false, null, default);
            } finally {
                await slots.ReleaseAsync(a.TransferId, false, null, default);
            }
            await registry.RevokeAsync(first.Id, DateTimeOffset.UtcNow);
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => session.RequireAgentSessionAsync(default));
            http.Features.Set(new ValidatedApiCredential(second.Id, "issuer", second.DisplayName));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => session.RequireAgentSessionAsync(default));
        } finally {
            accessor.HttpContext = null;
        }
        Assert.Equal(next.Caller, (await session.RequireAgentSessionAsync(default)).Caller);
        await registry.RevokeAsync(second.Id, DateTimeOffset.UtcNow);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => session.RequireAgentSessionAsync(default));
    }

    [Fact]
    public async Task Administrative_session_without_an_assigned_user_cannot_become_the_agent_caller() {
        var password = Password();
        await using var host = await CreateHostAsync(password, configureServices: Configure);
        await using var scope = host.App.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var session = services.GetRequiredService<SharedProjectWebSession>();
        var admin = Assert.IsType<ApiTokenRecord>(await services.GetRequiredService<ApiSessionService>()
            .OpenPasswordSessionAsync(new("admin", password), default));
        var browser = Assert.IsAssignableFrom<IHostEnvironmentAuthenticationStateProvider>(
            services.GetRequiredService<AuthenticationStateProvider>());
        browser.SetAuthenticationState(Task.FromResult(new AuthenticationState(SharedWebAuthentication.SessionTicket(admin.Id))));
        Assert.True((await session.RequireAccountAsync(default)).IsAdministrator);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => session.RequireAgentSessionAsync(default));
    }

    private static void Configure(IServiceCollection services) {
        services.AddScoped<AuthenticationStateProvider, SharedAuthenticationStateProvider>();
        services.AddSingleton<SharedOpenIdOptions>();
        services.AddScoped<SharedWebSessionResolver>();
        services.AddScoped<SharedProjectWebSession>();
    }
}
