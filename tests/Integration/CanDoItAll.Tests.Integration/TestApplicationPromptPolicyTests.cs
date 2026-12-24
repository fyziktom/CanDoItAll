using CanDoItAll.Modules.Prompts;
using CanDoItAll.SharedKernel;
using CanDoItAll.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CanDoItAll.Tests.Integration;

public sealed class TestApplicationPromptPolicyTests {
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task In_memory_non_web_host_starts_only_the_configured_firewall(bool replace) {
        await using var environment = CanDoItAllTestEnvironment.Create("prompt-policy-bootstrap");
        await using var host = await TestApplication.CreateAsync(new() {
            TestEnvironment = environment,
            ActiveProfile = environment.CreateInMemoryProfile("primary"),
            ConfigureServices = services => {
                if (replace) {
                    services.RemoveAll<IPromptFirewall>();
                    services.AddScoped<IPromptFirewall, RejectingFirewall>();
                }
            }
        });
        await using var scope = host.Services.CreateAsyncScope();
        var firewall = scope.ServiceProvider.GetRequiredService<IPromptFirewall>();
        var inspection = await firewall.InspectAsync(new(PromptChannel.WorkflowNode, "{}"));
        Assert.Equal(replace ? new PromptInspection(false, PromptVerdict.Risk) : PromptInspection.Bypassed, inspection);
        Assert.Equal(replace ? 0 : 1, (await LeasesAsync(host)).Length);
    }

    [Fact]
    [Trait("Category", "HostPlatform")]
    public async Task PostgreSql_non_web_hosts_renew_after_expiry_and_release_only_their_own_lease_at_restart() {
        await using var environment = CanDoItAllTestEnvironment.Create("prompt-policy-hosts");
        var profile = environment.CreatePostgreSqlProfile("primary");
        var clock = new Clock();
        var options = new TestHarnessOptions {
            TestEnvironment = environment,
            ActiveProfile = profile,
            ConfigureServices = services => services.Replace(ServiceDescriptor.Singleton(provider =>
                ActivatorUtilities.CreateInstance<PromptPolicyCoordinator>(provider, clock)))
        };
        await using var first = await TestApplication.CreateAsync(options);
        var original = Assert.Single(await LeasesAsync(first));
        var firewall = first.Services.GetRequiredService<IPromptFirewall>();
        Assert.False(await firewall.AppliesAsync(PromptChannel.WorkflowNode));
        clock.Advance(TimeSpan.FromSeconds(14));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(50));
        while (await firewall.AppliesAsync(PromptChannel.WorkflowNode, timeout.Token)) {
            await timer.WaitForNextTickAsync(timeout.Token);
        }
        var renewed = Assert.Single(await LeasesAsync(first));
        Assert.Equal(original.Id, renewed.Id);
        Assert.True(renewed.Renewal > original.Renewal);
        Guid secondId;
        await using (var second = await TestApplication.CreateAsync(options)) {
            secondId = Assert.Single(await LeasesAsync(first), row => row.Id != original.Id).Id;
            Assert.False(await second.Services.GetRequiredService<IPromptFirewall>().AppliesAsync(PromptChannel.WorkflowNode));
        }
        Assert.Equal(original.Id, Assert.Single(await LeasesAsync(first)).Id);
        await using (var restarted = await TestApplication.CreateAsync(options)) {
            var replacement = Assert.Single(await LeasesAsync(restarted), row => row.Id != original.Id);
            Assert.NotEqual(secondId, replacement.Id);
        }
        Assert.Equal(original.Id, Assert.Single(await LeasesAsync(first)).Id);
        Assert.False(await firewall.AppliesAsync(PromptChannel.WorkflowNode));
    }

    private static async Task<PromptPolicyHostRecord[]> LeasesAsync(TestApplication host) {
        var factory = host.Services.GetRequiredService<IDbContextFactory<PromptsDbContext>>();
        await using var db = await factory.CreateDbContextAsync();
        return await db.Set<PromptPolicyHostRecord>().AsNoTracking().ToArrayAsync();
    }

    private sealed class Clock : TimeProvider {
        private long ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => Interlocked.Read(ref ticks);
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch.AddTicks(GetTimestamp());
        public void Advance(TimeSpan value) => Interlocked.Add(ref ticks, value.Ticks);
    }

    private sealed class RejectingFirewall : IPromptFirewall {
        public ValueTask<PromptInspection> InspectAsync(PromptInput input, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new PromptInspection(false, PromptVerdict.Risk));
    }
}
