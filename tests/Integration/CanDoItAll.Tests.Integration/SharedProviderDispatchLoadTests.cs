using System.Diagnostics;
using CanDoItAll.AgentFramework.ProviderHistory;
using CanDoItAll.AgentFramework.ProviderHistory.Persistence;
using CanDoItAll.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit.Abstractions;

namespace CanDoItAll.Tests.Integration;

[Trait("Category", "HostPlatform")]
public sealed class SharedProviderDispatchLoadTests(ITestOutputHelper output) {
    private const string FullLoad = "CANDOITALL_SHARED_DISPATCH_L10";

    [Fact]
    public async Task L10_pausing_the_read_projection_cannot_lower_the_reserved_budget_or_replay_transfers() {
        var scale = Environment.GetEnvironmentVariable(FullLoad) == "1" ? 100 : 1;
        var profile = Guid.NewGuid();
        var budget = Guid.NewGuid();
        var account = Guid.NewGuid();
        var clock = new Clock();
        await using var environment = CanDoItAllTestEnvironment.Create("shared-dispatch-accounting");
        var options = new TestHarnessOptions {
            TestEnvironment = environment,
            ActiveProfile = environment.CreatePostgreSqlProfile("primary"),
            ConfigurationOverrides = new Dictionary<string, string?> {
                ["ProviderDispatch:Shared"] = "true",
                ["ProviderDispatch:Resources:0:Id"] = Guid.NewGuid().ToString(),
                ["ProviderDispatch:Resources:0:ProviderIds:0"] = profile.ToString(),
                ["ProviderDispatch:Resources:0:Capacity"] = "8",
                ["ProviderDispatch:Resources:0:MaximumBillableTokens"] = "8192",
                ["ProviderDispatch:Resources:0:Budget:Id"] = budget.ToString(),
                ["ProviderDispatch:Resources:0:Budget:Currency"] = "USD",
                ["ProviderDispatch:Resources:0:Budget:Limit"] = (scale * .10m).ToString(System.Globalization.CultureInfo.InvariantCulture)
            },
            ConfigureServices = services => services.Replace(ServiceDescriptor.Singleton(provider =>
                ActivatorUtilities.CreateInstance<SharedProviderDispatchReservations>(provider, clock)))
        };
        await using var hostA = await TestApplication.CreateAsync(options);
        await using var hostB = await TestApplication.CreateAsync(options);
        var stores = new[] {
            hostA.Services.GetRequiredService<IProviderDispatchReservations>(),
            hostB.Services.GetRequiredService<IProviderDispatchReservations>()
        };
        var projection = hostB.Services.GetRequiredService<IProviderDispatchReports>();
        var concurrent = new ParallelOptions { MaxDegreeOfParallelism = 8 };
        var operations = 10 * scale;
        var calls = 0;
        var checks = new Guid[operations];
        var watch = Stopwatch.StartNew();
        await Parallel.ForEachAsync(Enumerable.Range(0, operations), concurrent, async (index, token) => {
            checks[index] = await SendAsync(index, .001m, token);
        });
        await Parallel.ForEachAsync(Enumerable.Range(scale, 7 * scale), concurrent, async (index, token) => {
            await SendAsync(index, .01m, token);
        });
        var cutoff = clock.GetUtcNow();
        clock.Advance();
        await Parallel.ForEachAsync(Enumerable.Range(8 * scale, 2 * scale), concurrent, async (index, token) => {
            await SendAsync(index, .01m, token);
        });
        var duplicates = Math.Min(50, operations);
        await Parallel.ForEachAsync(checks.Take(duplicates), concurrent, async (transfer, token) => {
            Assert.Equal(ProviderChargeState.Settled,
                await stores[1].ReconcileAsync(transfer, Charge(.001m), token));
        });
        var partial = await projection.ReadThroughAsync(budget, cutoff, default);
        Assert.False(partial.Complete);
        Assert.Equal(.08m * scale, partial.Amount);
        Assert.Equal(17 * scale, partial.Settled);
        Assert.Equal(2 * scale, partial.Pending);
        Assert.Equal(clock.GetUtcNow(), partial.OldestPendingUtc);
        Assert.Equal(new ProviderBudgetBalance(.10m * scale, 0, 0, false, "USD"),
            await stores[0].ReadBudgetAsync(budget, default));
        await Assert.ThrowsAsync<ProviderReservationRejectedException>(() => SendAsync(0, .001m, default));
        var progress = watch.Elapsed;
        var full = await projection.ReadThroughAsync(budget, clock.GetUtcNow(), default);
        Assert.True(full.Complete);
        Assert.Equal(.10m * scale, full.Amount);
        Assert.Equal(19 * scale, full.Settled);
        Assert.Equal(19 * scale, calls);
        output.WriteLine("Operations {0}, transfers {1}, duplicates {2}, pending {3}, total {4} ms, catch-up {5} ms.",
            operations, calls, duplicates, partial.Pending, watch.Elapsed.TotalMilliseconds, (watch.Elapsed - progress).TotalMilliseconds);

        async Task<Guid> SendAsync(int index, decimal price, CancellationToken token) {
            var store = stores[index % stores.Length];
            var id = Guid.NewGuid();
            var reservation = new ProviderTransferReservation(profile, id, account, false,
                [new(ProviderAttemptId.New(), budget, "USD", price, new string('A', 64))]);
            Assert.True(await store.TryReserveAsync(reservation, token));
            Interlocked.Increment(ref calls);
            await store.ReleaseAsync(id, true, Charge(price), token);
            return id;
        }
    }

    private static ProviderTransferCharge Charge(decimal amount) =>
        new("USD", amount, new Dictionary<ProviderAttemptId, decimal>());

    private sealed class Clock : TimeProvider {
        private DateTimeOffset now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => now;
        public void Advance() => now = now.AddMinutes(1);
    }
}
