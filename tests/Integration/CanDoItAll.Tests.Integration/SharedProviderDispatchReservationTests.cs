using CanDoItAll.AgentFramework.ProviderHistory;
using CanDoItAll.AgentFramework.ProviderHistory.Persistence;
using CanDoItAll.Infrastructure.Persistence;
using CanDoItAll.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace CanDoItAll.Tests.Integration;

[Trait("Category", "HostPlatform")]
public sealed class SharedProviderDispatchReservationTests {
    private readonly Guid profile = Guid.NewGuid();
    private readonly Guid alias = Guid.NewGuid();
    private readonly Guid account = Guid.NewGuid();
    private readonly Guid resource = Guid.NewGuid();
    private readonly Guid budget = Guid.NewGuid();

    [Theory]
    [InlineData(ProviderChargeState.Reserved)]
    [InlineData(ProviderChargeState.Uncertain)]
    [InlineData(ProviderChargeState.Disputed)]
    [InlineData(ProviderChargeState.Settled)]
    public async Task Retention_keeps_only_the_reconciliation_link_until_settlement(ProviderChargeState state) {
        await using var fixture = await HistoryPersistenceTestDatabase.CreateAsync();
        var config = new ConfigurationBuilder().AddInMemoryCollection(Configuration(2, 0)).Build();
        var store = new SharedProviderDispatchReservations(fixture.HistoryFactory, fixture.Runtime, fixture.Runtime,
            fixture.Clock, config);
        var operation = Guid.NewGuid();
        var start = fixture.Start() with { CorrelationId = operation.ToString("D") };
        var request = Request(.2m);
        request = request with { Attempts = [request.Attempts[0] with { Id = start.AttemptId }] };
        Assert.True(await store.TryReserveAsync(request, default));
        await fixture.Capture.BeginAsync(start, null, default);
        await fixture.Capture.CompleteAsync(start, fixture.Completion(), null, default);
        if (state != ProviderChargeState.Reserved) {
            await store.ReleaseAsync(request.TransferId, true, state == ProviderChargeState.Uncertain ? null : Summary(.1m), default);
        }
        if (state == ProviderChargeState.Disputed) {
            Assert.Equal(state, await store.ReconcileAsync(request.TransferId, Summary(.2m), default));
        }
        fixture.Clock.Now += TimeSpan.FromDays(366);
        var retention = new HistoryRetentionStore(fixture.HistoryFactory, fixture.HistoryOptions, fixture.Transactions, fixture.Clock);
        await retention.PurgeExpiredMetadataAsync(fixture.Partition, 10, default);
        await using var db = fixture.HistoryFactory.CreateDbContext();
        Assert.Empty(await db.Set<HistoryEntryRow>().ToArrayAsync());
        var evidence = db.Database.SqlQuery<string?>($"""
            SELECT "Reconciliation"::text AS "Value" FROM "ProviderHistory_DispatchAttempts" WHERE "Id" = {start.AttemptId.Value}
            """);
        if (state == ProviderChargeState.Settled) {
            Assert.Null(await evidence.SingleAsync());
            return;
        }
        var proof = Assert.IsType<string>(await evidence.SingleAsync());
        Assert.Contains(operation.ToString("D"), proof);
        Assert.Contains("exact-model", proof);
        Assert.DoesNotContain("fixture-subject", proof);
        if (state == ProviderChargeState.Uncertain) {
            Assert.Equal(ProviderChargeState.Settled, await store.ReconcileAsync(request.TransferId, Summary(.1m), default));
            await retention.PurgeExpiredMetadataAsync(fixture.Partition, 10, default);
            Assert.Null(await evidence.SingleAsync());
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Two_hosts_share_one_atomic_budget_and_reconcile_the_winner_only_once(bool overrun) {
        await using var environment = CanDoItAllTestEnvironment.Create("shared-provider-budget");
        var options = Options(environment);
        await using var hostA = await TestApplication.CreateAsync(options);
        await using var hostB = await TestApplication.CreateAsync(options);
        var first = Reservations(hostA);
        var second = Reservations(hostB);
        var existing = Request(0.30m);
        Assert.True(await first.TryReserveAsync(existing, default));
        await first.ReleaseAsync(existing.TransferId, true, Summary(0.30m), default);
        var a = Request(0.50m);
        var b = Request(0.50m) with { ProviderId = alias, AccountId = Guid.NewGuid() };
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var race = Task.WhenAll(TryAsync(first, a), TryAsync(second, b));
        start.SetResult();
        var accepted = await race;
        Assert.NotEqual(accepted[0], accepted[1]);
        var (winner, transfer) = accepted[0] ? (first, a.TransferId) : (second, b.TransferId);
        Assert.Equal(new ProviderBudgetBalance(.30m, .50m, .20m, false, "USD"), await first.ReadBudgetAsync(budget, default));
        var receipt = Summary(overrun ? .80m : .35m);
        await winner.ReleaseAsync(transfer, true, receipt, default);
        Assert.Equal(ProviderChargeState.Settled, await second.ReconcileAsync(transfer, receipt, default));
        Assert.Equal(overrun
            ? new ProviderBudgetBalance(1.10m, 0, -.10m, true, "USD")
            : new ProviderBudgetBalance(.65m, 0, .35m, false, "USD"), await second.ReadBudgetAsync(budget, default));
        if (overrun) {
            await Assert.ThrowsAsync<ProviderReservationRejectedException>(() => first.TryReserveAsync(Request(0), default));
        }

        async Task<bool> TryAsync(IProviderDispatchReservations service, ProviderTransferReservation request) {
            await start.Task;
            try {
                return await service.TryReserveAsync(request, default);
            } catch (ProviderReservationRejectedException) {
                return false;
            }
        }
    }

    [Fact]
    public async Task One_batch_debits_once_and_pairs_reversed_receipts_by_attempt_without_inventing_a_split() {
        await using var environment = CanDoItAllTestEnvironment.Create("shared-provider-batch");
        var options = Options(environment);
        await using var host = await TestApplication.CreateAsync(options);
        var store = Reservations(host);
        var batch = Request(.06m, .06m, .06m);
        var id = batch.TransferId;
        var mixed = batch with { Attempts = [batch.Attempts[0], batch.Attempts[1] with { BudgetId = Guid.NewGuid() }] };
        await Assert.ThrowsAsync<ProviderReservationRejectedException>(() => store.TryReserveAsync(mixed, default));
        var duplicate = batch with { Attempts = [batch.Attempts[0], batch.Attempts[0]] };
        await Assert.ThrowsAsync<ProviderReservationRejectedException>(() => store.TryReserveAsync(duplicate, default));
        await Assert.ThrowsAsync<ProviderReservationRejectedException>(() => store.TryReserveAsync(Request(decimal.MaxValue, 1m), default));
        Assert.True(await store.TryReserveAsync(batch, default));
        await store.ReleaseAsync(id, true, Summary(.12m), default);
        await using var db = await host.Services.GetRequiredService<IDbContextFactory<ProviderHistoryDbContext>>().CreateDbContextAsync();
        var details = db.Database.SqlQuery<decimal?>($"""
            SELECT "Amount" AS "Value" FROM "ProviderHistory_DispatchAttempts" WHERE "TransferId" = {id}
            """);
        Assert.Equal(3, await details.CountAsync(value => value == null));
        var receipt = new ProviderTransferCharge("USD", null, new Dictionary<ProviderAttemptId, decimal> {
            [batch.Attempts[2].Id] = .06m, [batch.Attempts[1].Id] = .04m, [batch.Attempts[0].Id] = .02m
        });
        Assert.Equal(ProviderChargeState.Settled, await store.ReconcileAsync(id, receipt, default));
        Assert.Equal(ProviderChargeState.Settled, await store.ReconcileAsync(id, receipt, default));
        Assert.Equal(ProviderChargeState.Settled, await store.ReconcileAsync(id, Summary(.12m), default));
        foreach (var item in receipt.Items) {
            var amount = await db.Database.SqlQuery<decimal>($"""
                SELECT "Amount" AS "Value" FROM "ProviderHistory_DispatchAttempts" WHERE "Id" = {item.Key.Value}
                """).SingleAsync();
            Assert.Equal(item.Value, amount);
        }
        Assert.Equal(new ProviderBudgetBalance(.12m, 0, .88m, false, "USD"), await store.ReadBudgetAsync(budget, default));
        Assert.Equal(ProviderChargeState.Disputed, await store.ReconcileAsync(id, Summary(.13m), default));
        await using var second = await TestApplication.CreateAsync(options);
        var verifier = Reservations(second);
        Assert.Equal(ProviderChargeState.Disputed, await verifier.ReconcileAsync(id, Summary(.14m), default));
        Assert.Equal(new ProviderBudgetBalance(.12m, 0, .88m, true, "USD"), await verifier.ReadBudgetAsync(budget, default));
        await using var audit = await second.Services.GetRequiredService<IDbContextFactory<ProviderHistoryDbContext>>().CreateDbContextAsync();
        Assert.True(await audit.Database.SqlQuery<bool>($"""
            SELECT "ReportedTotal" = 0.12 AND "Amount" = 0.12 AND "ConflictingReceipt"->>'Currency' = 'USD'
                AND ("ConflictingReceipt"->>'Total')::numeric = 0.13 AND "ConflictingReceipt"->>'ReceivedAtUtc' IS NOT NULL AS "Value"
            FROM "ProviderHistory_DispatchTransfers" WHERE "Id" = {id}
            """).SingleAsync());
    }

    [Fact]
    public async Task Contradictory_itemized_receipt_preserves_both_amounts_and_does_not_release_the_reservation() {
        await using var environment = CanDoItAllTestEnvironment.Create("shared-provider-item-dispute");
        await using var host = await TestApplication.CreateAsync(Options(environment));
        var store = Reservations(host);
        var batch = Request(.15m, .15m);
        Assert.True(await store.TryReserveAsync(batch, default));
        var items = batch.Attempts.ToDictionary(attempt => attempt.Id, _ => .10m);
        var receipt = new ProviderTransferCharge("USD", .15m, items);
        await store.ReleaseAsync(batch.TransferId, true, receipt, default);
        Assert.Equal(new ProviderBudgetBalance(0m, .30m, .70m, true, "USD"), await store.ReadBudgetAsync(budget, default));
        await using var db = await host.Services.GetRequiredService<IDbContextFactory<ProviderHistoryDbContext>>().CreateDbContextAsync();
        foreach (var attempt in batch.Attempts) {
            Assert.True(await db.Database.SqlQuery<bool>($"""
                SELECT "Amount" IS NULL AND ("ConflictingReceipt"->>'Total')::numeric = 0.15
                    AND ("ConflictingReceipt"->'Items'->>{attempt.Id.Value.ToString()})::numeric = 0.10 AS "Value"
                FROM "ProviderHistory_DispatchTransfers" WHERE "Id" = {batch.TransferId}
                """).SingleAsync());
        }
    }

    [Fact]
    public async Task Restart_cannot_steal_an_old_host_slot_or_clear_an_uncertain_charge() {
        await using var environment = CanDoItAllTestEnvironment.Create("shared-provider-restart");
        var options = Options(environment, capacity: 1);
        var old = Request(.40m);
        var next = Request(.30m);
        await using (var host = await TestApplication.CreateAsync(options)) {
            Assert.True(await Reservations(host).TryReserveAsync(old, default));
        }
        await using var restarted = await TestApplication.CreateAsync(options);
        var store = Reservations(restarted);
        await Assert.ThrowsAsync<ProviderReservationRejectedException>(() => store.ReleaseAsync(old.TransferId, false, null, default));
        await Assert.ThrowsAsync<ProviderReservationRejectedException>(() => store.ReconcileAsync(old.TransferId, Summary(0), default));
        Assert.False(await store.TryReserveAsync(next, default));
        Assert.Equal(new ProviderBudgetBalance(0, .40m, .60m, false, "USD"), await store.ReadBudgetAsync(budget, default));
        var maintenance = restarted.Services.GetRequiredService<SharedProviderDispatchReservations>();
        var isolated = Assert.Single(await maintenance.ReadActiveAsync(resource, default));
        await Assert.ThrowsAsync<ProviderReservationRejectedException>(() =>
            maintenance.ConfirmIsolatedTransferStoppedAsync(isolated with { HostId = Guid.NewGuid() }, default));
        Assert.Equal(ProviderChargeState.Uncertain, await maintenance.ConfirmIsolatedTransferStoppedAsync(isolated, default));
        Assert.True(await store.TryReserveAsync(next, default));
        Assert.Equal(.70m, (await store.ReadBudgetAsync(budget, default)).Reserved);
        await Assert.ThrowsAsync<ProviderReservationRejectedException>(() =>
            maintenance.ConfirmIsolatedTransferStoppedAsync(isolated, default));
        await store.ReleaseAsync(next.TransferId, false, null, default);
        Assert.Equal(ProviderChargeState.Settled, await store.ReconcileAsync(old.TransferId, Summary(.23m), default));
        Assert.Equal(new ProviderBudgetBalance(.23m, 0, .77m, false, "USD"), await store.ReadBudgetAsync(budget, default));
    }

    [Fact]
    public async Task Independent_accounts_and_interactive_requests_can_use_capacity_while_background_work_is_held() {
        await using var environment = CanDoItAllTestEnvironment.Create("shared-provider-capacity");
        var options = Options(environment, capacity: 2, perAccount: 1);
        await using var hostA = await TestApplication.CreateAsync(options);
        await using var hostB = await TestApplication.CreateAsync(options);
        var first = Reservations(hostA);
        var second = Reservations(hostB);
        var a = Request(.20m) with { Background = true };
        var b = Request(.20m) with { ProviderId = alias, AccountId = Guid.NewGuid() };
        var c = Request(.20m) with { AccountId = Guid.NewGuid() };
        Assert.True(await first.TryReserveAsync(a, default));
        Assert.False(await second.TryReserveAsync(Request(.20m), default));
        Assert.False(await second.TryReserveAsync(b with { Background = true }, default));
        Assert.True(await second.TryReserveAsync(b, default));
        Assert.False(await first.TryReserveAsync(c, default));
        Assert.Equal(.40m, (await second.ReadBudgetAsync(budget, default)).Reserved);
        await first.ReleaseAsync(a.TransferId, true, null, default);
        Assert.True(await first.TryReserveAsync(c, default));
        await second.ReleaseAsync(b.TransferId, false, null, default);
        await first.ReleaseAsync(c.TransferId, false, null, default);
        Assert.Equal(.20m, (await second.ReadBudgetAsync(budget, default)).Reserved);
        Assert.Equal(ProviderChargeState.Settled, await second.ReconcileAsync(a.TransferId, Summary(.05m), default));
        Assert.Equal(new ProviderBudgetBalance(.05m, 0, .95m, false, "USD"), await first.ReadBudgetAsync(budget, default));
    }

    [Fact]
    public async Task In_memory_profile_without_history_supports_local_dispatch_only() {
        var database = $"dispatch-{Guid.NewGuid():N}";
        await using var services = new ServiceCollection()
            .AddDbContextFactory<ProviderHistoryDbContext>(options => options.UseInMemoryDatabase(database))
            .BuildServiceProvider();
        var factory = services.GetRequiredService<IDbContextFactory<ProviderHistoryDbContext>>();
        var runtime = new DatabaseRuntimeState(new DatabaseSwitchNotificationService());
        var local = new SharedProviderDispatchReservations(factory, runtime, runtime, TimeProvider.System);
        await local.VerifyProfileAsync(default);
        Assert.Null(local.Resolve(profile));
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(Configuration(2, 0)).Build();
        var shared = new SharedProviderDispatchReservations(factory, runtime, runtime, TimeProvider.System, configuration);
        await Assert.ThrowsAsync<ProviderReservationRejectedException>(() => shared.VerifyProfileAsync(default));
    }

    [Fact]
    public async Task Shared_profile_rejects_unconfigured_and_disabled_replicas_before_the_first_reservation() {
        await using var environment = CanDoItAllTestEnvironment.Create("shared-provider-startup");
        var options = Options(environment);
        var local = new TestHarnessOptions { TestEnvironment = environment, ActiveProfile = options.ActiveProfile };
        await using (var initial = await TestApplication.CreateAsync(local)) {
            Assert.Null(Reservations(initial).Resolve(profile));
        }
        await using var shared = await TestApplication.CreateAsync(options);
        await Assert.ThrowsAsync<ProviderReservationRejectedException>(() => TestApplication.CreateAsync(local));
        await Assert.ThrowsAsync<ProviderReservationRejectedException>(() => TestApplication.CreateAsync(new TestHarnessOptions {
            TestEnvironment = environment, ActiveProfile = options.ActiveProfile,
            ConfigurationOverrides = new Dictionary<string, string?> { ["ProviderDispatch:Shared"] = "false" }
        }));
        await using var replica = await TestApplication.CreateAsync(options);
        Assert.Equal(Reservations(shared).Resolve(profile), Reservations(replica).Resolve(profile));
        await using var db = await replica.Services.GetRequiredService<IDbContextFactory<ProviderHistoryDbContext>>().CreateDbContextAsync();
        Assert.Equal(Guid.Empty, await db.Database.SqlQuery<Guid>($"""
            SELECT "Id" AS "Value" FROM "ProviderHistory_DispatchResources"
            """).SingleAsync());
        Assert.Empty(await replica.Services.GetRequiredService<SharedProviderDispatchReservations>().ReadActiveAsync(resource, default));
    }

    [Fact]
    public async Task Different_configuration_identity_currency_or_incomplete_evidence_never_releases_money() {
        await using var environment = CanDoItAllTestEnvironment.Create("shared-provider-invalid");
        var options = Options(environment);
        await using var host = await TestApplication.CreateAsync(options);
        var store = Reservations(host);
        var request = Request(.20m);
        foreach (var invalid in new[] {
            request with { AccountId = null },
            request with { ProviderId = Guid.NewGuid() },
            request with { Attempts = [] },
            request with { Attempts = [request.Attempts[0] with { Currency = "EUR" }] },
            request with { Attempts = [request.Attempts[0] with { TariffHash = "" }] },
            request with { Attempts = [request.Attempts[0] with { Maximum = -1 }] }
        }) {
            await Assert.ThrowsAsync<ProviderReservationRejectedException>(() => store.TryReserveAsync(invalid, default));
        }
        Assert.True(await store.TryReserveAsync(request, default));
        var changed = new TestHarnessOptions {
            TestEnvironment = environment, ActiveProfile = options.ActiveProfile,
            ConfigurationOverrides = Configuration(3, 0)
        };
        await Assert.ThrowsAsync<ProviderReservationRejectedException>(() => TestApplication.CreateAsync(changed));
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(changed.ConfigurationOverrides).Build();
        var second = ActivatorUtilities.CreateInstance<SharedProviderDispatchReservations>(host.Services, configuration);
        await Assert.ThrowsAsync<ProviderReservationRejectedException>(() => second.TryReserveAsync(Request(.20m), default));
        await store.ReleaseAsync(request.TransferId, true, Summary(.03m) with { Currency = "EUR" }, default);
        Assert.Equal(new ProviderBudgetBalance(0, .20m, .80m, true, "USD"), await store.ReadBudgetAsync(budget, default));
    }

    private static IProviderDispatchReservations Reservations(TestApplication host) =>
        host.Services.GetRequiredService<IProviderDispatchReservations>();

    private static ProviderTransferCharge Summary(decimal amount) => new("USD", amount, new Dictionary<ProviderAttemptId, decimal>());

    private ProviderTransferReservation Request(params decimal[] amounts) => new(profile, Guid.NewGuid(), account, false,
        amounts.Select(maximum => new ProviderAttemptCeiling(ProviderAttemptId.New(), budget, "USD", maximum,
            new string('A', 64))).ToArray());

    private TestHarnessOptions Options(CanDoItAllTestEnvironment environment, int capacity = 2, int perAccount = 0) => new() {
        TestEnvironment = environment, ActiveProfile = environment.CreatePostgreSqlProfile("primary"),
        ConfigurationOverrides = Configuration(capacity, perAccount)
    };

    private Dictionary<string, string?> Configuration(int capacity, int perAccount) => new() {
        ["ProviderDispatch:Shared"] = "true",
        ["ProviderDispatch:Resources:0:Id"] = resource.ToString(),
        ["ProviderDispatch:Resources:0:ProviderIds:0"] = profile.ToString(),
        ["ProviderDispatch:Resources:0:ProviderIds:1"] = alias.ToString(),
        ["ProviderDispatch:Resources:0:Capacity"] = capacity.ToString(System.Globalization.CultureInfo.InvariantCulture),
        ["ProviderDispatch:Resources:0:PerAccount"] = perAccount.ToString(System.Globalization.CultureInfo.InvariantCulture),
        ["ProviderDispatch:Resources:0:MaximumBillableTokens"] = "8192",
        ["ProviderDispatch:Resources:0:Budget:Id"] = budget.ToString(),
        ["ProviderDispatch:Resources:0:Budget:Currency"] = "USD",
        ["ProviderDispatch:Resources:0:Budget:Limit"] = "1.00"
    };
}
