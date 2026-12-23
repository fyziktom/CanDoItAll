using System.Net;
using System.Net.Http.Json;
using CanDoItAll.Modules.Prompts;
using CanDoItAll.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static CanDoItAll.Tests.Integration.Api.ApiUserSessionIntegrationTests;

namespace CanDoItAll.Tests.Integration.Api;

public sealed class PromptPolicyEpochTests {
    private const string Path = "/api/prompt-firewall";
    private static readonly PromptInput Input = new(PromptChannel.AgentChat, "Review this note.");
    private static readonly PromptPolicyDraft Activate = new(0, true, "Audit", [new("local", [Input.Channel])]);

    [Fact]
    public async Task Confirmed_off_performs_zero_store_accesses_for_a_thousand_requests_and_expiry_fails_closed() {
        await using var host = await ApiTestHost.CreateAsync(jwtEnabled: true, useInMemoryDatabase: true);
        var services = host.App.Services;
        var time = new Clock();
        var factory = new CountFactory(services.GetRequiredService<IDbContextFactory<PromptsDbContext>>());
        using var node = ActivatorUtilities.CreateInstance<PromptPolicyCoordinator>(services, factory, time);
        using var firewall = ActivatorUtilities.CreateInstance<PromptFirewall>(services, node, factory);
        Assert.True(await firewall.AppliesAsync(Input.Channel));
        Assert.Equal(new PromptInspection(false, PromptVerdict.Unavailable), await firewall.InspectAsync(Input));
        Assert.False((await firewall.BeginOutputAsync(PromptChannel.SpeechSynthesis)).Inspection.Allowed);
        await node.SynchronizeAsync(default);
        var reads = factory.Reads;
        Assert.True(reads > 0);
        var approval = await firewall.AuthorizeAsync(Input);
        for (var i = 0; i < 1000; i++) {
            var output = await firewall.BeginOutputAsync(PromptChannel.SpeechSynthesis);
            Assert.True(output.Inspection.Allowed);
            Assert.Equal(PromptOutputMode.None, output.OutputMode);
            Assert.Equal(PromptOutputMode.None, await firewall.OutputModeAsync(PromptChannel.SimpleChat, output.Revision));
            Assert.False(await firewall.AppliesAsync(Input.Channel));
            Assert.Equal(PromptInspection.Bypassed, await firewall.InspectAsync(Input));
            await approval.RequireCurrentAsync(default);
        }
        Assert.Equal(reads, factory.Reads);

        time.Advance(TimeSpan.FromSeconds(13));
        await Assert.ThrowsAsync<PromptPolicyUnavailableException>(() => approval.RequireCurrentAsync(default).AsTask());
        Assert.Equal(new PromptInspection(false, PromptVerdict.Unavailable), await firewall.InspectAsync(Input));
        Assert.Equal(reads, factory.Reads);
        await node.SynchronizeAsync(default);
        Assert.False(await firewall.AppliesAsync(Input.Channel));
        Assert.Equal(reads + 1, factory.Reads);
        await node.StopAsync(default);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Suspended_or_late_renewals_cannot_extend_the_permission(bool responseDelayed) {
        await using var host = await ApiTestHost.CreateAsync(jwtEnabled: true, useInMemoryDatabase: true);
        var services = host.App.Services;
        var time = new Clock();
        var factory = new CountFactory(services.GetRequiredService<IDbContextFactory<PromptsDbContext>>());
        using var node = ActivatorUtilities.CreateInstance<PromptPolicyCoordinator>(services, factory, time);
        using var firewall = ActivatorUtilities.CreateInstance<PromptFirewall>(services, node, factory);
        await node.SynchronizeAsync(default);
        var approval = await firewall.AuthorizeAsync(Input);
        if (responseDelayed) {
            factory.OnRead = () => time.Advance(TimeSpan.FromSeconds(16));
            await Assert.ThrowsAsync<PromptPolicyUnavailableException>(() => node.SynchronizeAsync(default));
            factory.OnRead = null;
        } else {
            time.WallOffset = TimeSpan.FromSeconds(5);
        }
        await Assert.ThrowsAsync<PromptPolicyUnavailableException>(() => approval.RequireCurrentAsync(default).AsTask());
        await node.StopAsync(default);
    }

    [Fact]
    public async Task PostgreSql_unsupported_protocol_fences_existing_and_joining_hosts_without_rewriting_policy() {
        await using var host = await CreateHostAsync(Password(), useInMemoryDatabase: false);
        var services = host.App.Services;
        await using var db = await services.GetRequiredService<IDbContextFactory<PromptsDbContext>>().CreateDbContextAsync();
        using var worker = ActivatorUtilities.CreateInstance<PromptPolicyCoordinator>(services);
        using var joining = ActivatorUtilities.CreateInstance<PromptPolicyCoordinator>(services);
        using var firewall = ActivatorUtilities.CreateInstance<PromptFirewall>(services, worker);
        await worker.SynchronizeAsync(default);
        var approved = await firewall.AuthorizeAsync(Input);
        Assert.Equal(PromptInspection.Bypassed, approved.Inspection);
        const int current = PromptPolicyAuthority.ProtocolVersion;
        const int unsupported = PromptPolicyAuthority.OutputProtocolVersion + 1;
        var authority = db.Set<PromptPolicyAuthority>();
        Assert.Equal(1, await authority.Where(row => row.Protocol == current)
            .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.Protocol, unsupported)));
        try {
            await Assert.ThrowsAsync<PromptPolicyUnavailableException>(() => worker.SynchronizeAsync(default));
            await Assert.ThrowsAsync<PromptPolicyUnavailableException>(() => joining.SynchronizeAsync(default));
            await Assert.ThrowsAsync<PromptPolicyUnavailableException>(() => approved.RequireCurrentAsync(default).AsTask());
            Assert.Equal(new PromptInspection(false, PromptVerdict.Unavailable), await firewall.InspectAsync(Input));
            Assert.Equal(2, await db.Set<PromptPolicyHostRecord>().CountAsync());
            Assert.False(await db.Set<PromptPolicyRecord>().AnyAsync());
        } finally {
            await authority.Where(row => row.Protocol == unsupported)
                .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.Protocol, current));
            await worker.StopAsync(default);
        }
    }

    [Fact]
    public async Task PostgreSql_output_activation_fences_older_hosts_and_requires_explicit_rollback() {
        var password = Password();
        await using var host = await CreateHostAsync(password, useInMemoryDatabase: false,
            firewallUntil: DateTimeOffset.UtcNow.AddMinutes(10));
        SetToken(host.Client, (await LoginAsync(host.Client, "admin", password)).Token);
        var services = host.App.Services;
        var firewall = services.GetRequiredService<IPromptFirewall>();
        var before = await firewall.BeginOutputAsync(PromptChannel.SpeechSynthesis);
        await using var db = await services.GetRequiredService<IDbContextFactory<PromptsDbContext>>().CreateDbContextAsync();
        var state = await db.Set<PromptPolicyAuthority>().AsNoTracking().SingleAsync();
        var previous = new PromptPolicyHostRecord {
            Id = Guid.NewGuid(), DatasetId = state.DatasetId, Epoch = state.Epoch, Renewal = 1,
            Protocol = PromptPolicyAuthority.ProtocolVersion, ValidUntilUtc = DateTimeOffset.UtcNow.AddMinutes(1)
        };
        db.Add(previous);
        await db.SaveChangesAsync();
        var policy = new PromptPolicyDraft(0, true, "Protect speech", []) {
            OutputRules = [new("speech", [PromptChannel.SpeechSynthesis], PromptProtection.Enforce)]
        };
        try {
            using var rejected = await host.Client.PostAsJsonAsync(Path, policy);
            Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
            Assert.Equal(0, await db.Set<PromptPolicyRecord>().CountAsync());
            await before.RequireCurrentAsync(default);
        } finally {
            db.Remove(previous);
            await db.SaveChangesAsync();
        }
        using var approved = await host.Client.PostAsJsonAsync(Path, policy);
        Assert.Equal(HttpStatusCode.OK, approved.StatusCode);
        Assert.Equal(PromptPolicyAuthority.OutputProtocolVersion, (await db.Set<PromptPolicyAuthority>().AsNoTracking().SingleAsync()).Protocol);
        await Assert.ThrowsAsync<PromptPolicyUnavailableException>(() => before.RequireCurrentAsync(default).AsTask());
        var during = await firewall.BeginOutputAsync(PromptChannel.SpeechSynthesis);
        Assert.Equal(PromptOutputMode.Enforce, during.OutputMode);
        var legacy = new PromptPolicyDraft(1, false, "Input-only editor", []);
        using var implicitReset = await host.Client.PostAsJsonAsync(Path, legacy);
        Assert.Equal(HttpStatusCode.BadRequest, implicitReset.StatusCode);
        await during.RequireCurrentAsync(default);
        using var explicitReset = await host.Client.PostAsJsonAsync(Path, legacy with { OutputRules = [] });
        Assert.Equal(HttpStatusCode.OK, explicitReset.StatusCode);
        Assert.Null((await explicitReset.Content.ReadFromJsonAsync<PromptPolicy>())!.OutputRules);
        Assert.Equal(PromptPolicyAuthority.ProtocolVersion, (await db.Set<PromptPolicyAuthority>().AsNoTracking().SingleAsync()).Protocol);
        await Assert.ThrowsAsync<PromptPolicyUnavailableException>(() => during.RequireCurrentAsync(default).AsTask());
        var stale = await firewall.AuthorizeOutputAsync(new(PromptChannel.SpeechSynthesis, "Hello."),
            PromptOutputKind.SpeechText, during.Revision);
        Assert.False(stale.Inspection.Allowed);
        Assert.Equal(PromptOutputMode.None, (await firewall.BeginOutputAsync(PromptChannel.SpeechSynthesis)).OutputMode);
    }

    [Fact]
    public async Task PostgreSql_waits_for_another_host_and_rejects_stale_authorization_even_after_reopening() {
        var password = Password();
        await using var host = await CreateHostAsync(password, useInMemoryDatabase: false, firewallUntil: DateTimeOffset.UtcNow.AddMinutes(10));
        SetToken(host.Client, (await LoginAsync(host.Client, "admin", password)).Token);
        var services = host.App.Services;
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var token = deadline.Token;
        using var second = ActivatorUtilities.CreateInstance<PromptPolicyCoordinator>(services);
        using var firewall = ActivatorUtilities.CreateInstance<PromptFirewall>(services, second);
        await second.SynchronizeAsync(token);
        var old = await firewall.AuthorizeAsync(Input, token);
        Assert.Equal(PromptInspection.Bypassed, old.Inspection);
        var factory = services.GetRequiredService<IDbContextFactory<PromptsDbContext>>();
        await using var db = await factory.CreateDbContextAsync(token);
        Assert.Equal(2, await db.Set<PromptPolicyHostRecord>().CountAsync(token));

        var publishing = host.Client.PostAsJsonAsync(Path, Activate, token);
        while (!await db.Set<PromptPolicyAuthority>().AnyAsync(row => row.TransitionId != null, token)) {
            Assert.False(publishing.IsCompleted);
            await Task.Delay(20, token);
        }
        Assert.False(publishing.IsCompleted);
        Assert.False(await db.Set<PromptPolicyRecord>().AnyAsync(token));
        using var joining = ActivatorUtilities.CreateInstance<PromptPolicyCoordinator>(services);
        using var joiningFirewall = ActivatorUtilities.CreateInstance<PromptFirewall>(services, joining);
        await joining.SynchronizeAsync(token);
        Assert.True(await joiningFirewall.AppliesAsync(Input.Channel, token));
        Assert.Equal(new PromptInspection(false, PromptVerdict.Unavailable), await joiningFirewall.InspectAsync(Input, token));
        Assert.Equal(2, await db.Set<PromptPolicyHostRecord>().CountAsync(token));
        await second.SynchronizeAsync(token);
        await Assert.ThrowsAsync<PromptPolicyUnavailableException>(() => old.RequireCurrentAsync(token).AsTask());
        using var result = await publishing;
        Assert.Equal(HttpStatusCode.OK, result.StatusCode);
        await second.SynchronizeAsync(token);
        await joining.SynchronizeAsync(token);
        Assert.True(await firewall.AppliesAsync(Input.Channel, token));
        Assert.True(await joiningFirewall.AppliesAsync(Input.Channel, token));
        await Assert.ThrowsAsync<PromptPolicyUnavailableException>(() => old.RequireCurrentAsync(token).AsTask());
        Assert.Equal(1, await db.Set<PromptPolicyRecord>().CountAsync(token));
        var state = await db.Set<PromptPolicyAuthority>().SingleAsync(token);
        Assert.Null(state.TransitionId);
        Assert.Equal(1L, state.Epoch);
        await joining.StopAsync(token);
        await second.StopAsync(token);
    }

    [Fact]
    public async Task Concurrent_publishers_commit_once_and_replay_recovers_that_revision_after_a_later_change() {
        var password = Password();
        await using var host = await CreateHostAsync(password, firewallUntil: DateTimeOffset.UtcNow.AddMinutes(10));
        var client = host.Client;
        SetToken(client, (await LoginAsync(client, "admin", password)).Token);
        var a = Activate with { PublicationId = Guid.NewGuid() };
        var b = Activate with { PublicationId = Guid.NewGuid() };
        var responses = await Task.WhenAll(client.PostAsJsonAsync(Path, a), client.PostAsJsonAsync(Path, b));
        using var winner = Assert.Single(responses, result => result.StatusCode == HttpStatusCode.OK);
        using var loser = Assert.Single(responses, result => result.StatusCode == HttpStatusCode.Conflict);
        var first = (await winner.Content.ReadFromJsonAsync<PromptPolicy>())!;
        var target = first.PublicationId == a.PublicationId ? a : b;
        Assert.Equal(target.PublicationId, first.PublicationId);
        using var disable = await client.PostAsJsonAsync(Path, new PromptPolicyDraft(1, false, "Pause", []));
        Assert.Equal(HttpStatusCode.OK, disable.StatusCode);
        using var replay = await client.PostAsJsonAsync(Path, target);
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        var recovered = (await replay.Content.ReadFromJsonAsync<PromptPolicy>())!;
        Assert.Equal(first.PublicationId, recovered.PublicationId);
        Assert.Equal(first.TimeUtc, recovered.TimeUtc);
        Assert.Equal(1, recovered.Revision);
        using var mismatch = await client.PostAsJsonAsync(Path, target with { Reason = "Changed" });
        Assert.Equal(HttpStatusCode.Conflict, mismatch.StatusCode);
        Assert.Equal([2, 1], (await client.GetFromJsonAsync<PromptPolicy[]>(Path + "/history"))!.Select(policy => policy.Revision));
        Assert.False(await host.App.Services.GetRequiredService<IPromptFirewall>().AppliesAsync(Input.Channel));
    }

    [Fact]
    public async Task Lost_administrator_before_commit_reopens_the_original_revision_without_persisting_the_draft() {
        await using var host = await ApiTestHost.CreateAsync(jwtEnabled: true, useInMemoryDatabase: true);
        var services = host.App.Services;
        var access = new Revoked();
        var admin = ActivatorUtilities.CreateInstance<PromptPolicyAdministration>(services, access);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => admin.PublishAsync(Activate, default));
        Assert.Equal(2, access.Checks);
        var factory = services.GetRequiredService<IDbContextFactory<PromptsDbContext>>();
        await using var db = await factory.CreateDbContextAsync();
        Assert.False(await db.Set<PromptPolicyRecord>().AnyAsync());
        Assert.Null((await db.Set<PromptPolicyAuthority>().SingleAsync()).TransitionId);
        Assert.False(await services.GetRequiredService<IPromptFirewall>().AppliesAsync(Input.Channel));
    }

    [Fact]
    public async Task Restart_needs_proven_isolation_of_the_exact_expired_lease_and_permanently_fences_its_host_id() {
        var password = Password();
        var time = new Clock();
        await using var host = await CreateHostAsync(password, firewallUntil: DateTimeOffset.UtcNow.AddMinutes(10),
            configureServices: services => services.AddSingleton(provider =>
                ActivatorUtilities.CreateInstance<PromptPolicyCoordinator>(provider, time)));
        var client = host.Client;
        SetToken(client, (await LoginAsync(client, "admin", password)).Token);
        var services = host.App.Services;
        var owner = services.GetRequiredService<PromptPolicyCoordinator>();
        var factory = services.GetRequiredService<IDbContextFactory<PromptsDbContext>>();
        using var stopped = ActivatorUtilities.CreateInstance<PromptPolicyCoordinator>(services, time);
        await stopped.SynchronizeAsync(default);
        Assert.Empty((await client.GetFromJsonAsync<PromptExpiredHost[]>(Path + "/expired-hosts"))!);
        time.Advance(TimeSpan.FromSeconds(16));
        await owner.SynchronizeAsync(default);
        var expired = Assert.Single((await client.GetFromJsonAsync<PromptExpiredHost[]>(Path + "/expired-hosts"))!);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        await using var db = await factory.CreateDbContextAsync();
        var blocked = client.PostAsJsonAsync(Path, Activate, timeout.Token);
        while (!await db.Set<PromptPolicyAuthority>().AnyAsync(row => row.TransitionId != null, timeout.Token)) {
            Assert.False(blocked.IsCompleted);
            await Task.Delay(20, timeout.Token);
        }
        time.Advance(TimeSpan.FromSeconds(21));
        using var refused = await blocked;
        Assert.Equal(HttpStatusCode.ServiceUnavailable, refused.StatusCode);
        Assert.False(await db.Set<PromptPolicyRecord>().AnyAsync());
        Assert.Equal(expired, Assert.Single((await client.GetFromJsonAsync<PromptExpiredHost[]>(Path + "/expired-hosts"))!));
        var proof = new PromptHostIsolation(expired, PromptIsolationKind.ProcessStopped, Guid.NewGuid());
        var draft = Activate with { PublicationId = Guid.NewGuid(), Isolations = [proof] };
        using var stale = await client.PostAsJsonAsync(Path, draft with {
            Isolations = [proof with { Host = expired with { Renewal = expired.Renewal + 1 } }]
        });
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        using var noEvidence = await client.PostAsJsonAsync(Path, draft with { Isolations = [proof with { EvidenceId = Guid.Empty }] });
        Assert.Equal(HttpStatusCode.BadRequest, noEvidence.StatusCode);
        using var recovered = await client.PostAsJsonAsync(Path, draft);
        Assert.Equal(HttpStatusCode.OK, recovered.StatusCode);
        var published = Assert.Single((await client.GetFromJsonAsync<PromptPolicy[]>(Path + "/history"))!);
        Assert.Equal(proof, Assert.Single(published.Isolations));
        Assert.StartsWith("Administrator/", published.Publisher);
        await Assert.ThrowsAsync<PromptPolicyUnavailableException>(() => stopped.SynchronizeAsync(default));
        Assert.Empty((await client.GetFromJsonAsync<PromptExpiredHost[]>(Path + "/expired-hosts"))!);

        using var restarted = ActivatorUtilities.CreateInstance<PromptPolicyCoordinator>(services, time);
        using var firewall = ActivatorUtilities.CreateInstance<PromptFirewall>(services, restarted);
        await restarted.SynchronizeAsync(default);
        Assert.True(await firewall.AppliesAsync(Input.Channel));
        await restarted.StopAsync(default);
        using var later = await client.PostAsJsonAsync(Path, new PromptPolicyDraft(1, false, "Recovery complete", []));
        Assert.Equal(HttpStatusCode.OK, later.StatusCode);
        await Assert.ThrowsAsync<PromptPolicyUnavailableException>(() => stopped.SynchronizeAsync(default));
    }

    [Fact]
    public async Task Persisted_revision_zero_is_corrupt_and_cannot_authorize_as_an_empty_table() {
        await using var host = await ApiTestHost.CreateAsync(jwtEnabled: true, useInMemoryDatabase: true);
        var services = host.App.Services;
        var coordinator = services.GetRequiredService<PromptPolicyCoordinator>();
        var firewall = services.GetRequiredService<IPromptFirewall>();
        var old = await firewall.AuthorizeAsync(Input);
        var factory = services.GetRequiredService<IDbContextFactory<PromptsDbContext>>();
        await using var db = await factory.CreateDbContextAsync();
        var corrupt = new PromptPolicyRecord { Revision = 0, Definition = "{}" };
        db.Add(corrupt);
        await db.SaveChangesAsync();
        try {
            await Assert.ThrowsAsync<PromptPolicyUnavailableException>(() => coordinator.SynchronizeAsync(default));
            Assert.True(await firewall.AppliesAsync(Input.Channel));
            var refusal = await firewall.InspectAsync(Input);
            Assert.False(refusal.Allowed);
            Assert.Equal(503, refusal.StatusCode);
            await Assert.ThrowsAsync<PromptPolicyUnavailableException>(() => old.RequireCurrentAsync(default).AsTask());
        } finally {
            db.Remove(corrupt);
            await db.SaveChangesAsync();
        }
        await coordinator.SynchronizeAsync(default);
        Assert.False(await firewall.AppliesAsync(Input.Channel));
    }

    [Fact]
    public async Task Expiry_during_final_publisher_lookup_aborts_without_persisting_a_revision() {
        var time = new Clock();
        await using var host = await ApiTestHost.CreateAsync(jwtEnabled: true, useInMemoryDatabase: true,
            configureServices: services => services.AddSingleton(provider =>
                ActivatorUtilities.CreateInstance<PromptPolicyCoordinator>(provider, time)));
        var services = host.App.Services;
        var access = new SlowPublisher(time);
        var admin = ActivatorUtilities.CreateInstance<PromptPolicyAdministration>(services, access);
        await Assert.ThrowsAsync<PromptPolicyUnavailableException>(() => admin.PublishAsync(Activate, default));
        Assert.Equal(2, access.Checks);
        var factory = services.GetRequiredService<IDbContextFactory<PromptsDbContext>>();
        await using var db = await factory.CreateDbContextAsync();
        Assert.False(await db.Set<PromptPolicyRecord>().AnyAsync());
        Assert.Null((await db.Set<PromptPolicyAuthority>().SingleAsync()).TransitionId);
        Assert.False(await services.GetRequiredService<IPromptFirewall>().AppliesAsync(Input.Channel));
    }

    private sealed class SlowPublisher(Clock time) : IPromptPolicyAccess {
        public int Checks { get; private set; }

        public ValueTask<string> RequireAdministratorAsync(CancellationToken token) {
            if (++Checks == 2) {
                time.Advance(TimeSpan.FromSeconds(21));
            }
            return ValueTask.FromResult("operator");
        }
    }

    [Fact]
    public async Task Concurrent_shutdown_removes_the_lease_once_and_late_stop_does_not_reopen_the_database() {
        await using var host = await ApiTestHost.CreateAsync(jwtEnabled: true, useInMemoryDatabase: true);
        var services = host.App.Services;
        var factory = new CountFactory(services.GetRequiredService<IDbContextFactory<PromptsDbContext>>());
        using var node = ActivatorUtilities.CreateInstance<PromptPolicyCoordinator>(services, factory);
        using var renewal = ActivatorUtilities.CreateInstance<PromptPolicyRenewalService>(services, node);
        await using var db = factory.CreateDbContext();
        var existing = await db.Set<PromptPolicyHostRecord>().AsNoTracking().Select(row => row.Id).ToArrayAsync();
        await renewal.StartAsync(default);
        Assert.Equal(existing.Length + 1, await db.Set<PromptPolicyHostRecord>().CountAsync());
        var before = factory.Reads;
        var shutdown = renewal.StopAsync(default);
        var concurrent = renewal.StopAsync(default);
        await Task.WhenAll(shutdown, concurrent);
        Assert.True(node.Closed);
        Assert.Equal(existing, await db.Set<PromptPolicyHostRecord>().AsNoTracking().Select(row => row.Id).ToArrayAsync());
        await renewal.StopAsync(default);
        Assert.Equal(before + 1, factory.Reads);
    }

    [Fact]
    public async Task Revoking_administration_during_the_effect_query_never_returns_cost_or_delivery_metadata() {
        await using var host = await ApiTestHost.CreateAsync(jwtEnabled: true, useInMemoryDatabase: true);
        var services = host.App.Services;
        var effect = new PromptEffect(Guid.NewGuid(), Guid.NewGuid(), 1, PromptChannel.Decision, PromptEffectKind.Detector);
        var audit = services.GetRequiredService<PromptEffectAudit>();
        await audit.RecordAsync(effect, PromptEffectStage.Prepared, null, default);
        await audit.RecordAsync(effect, PromptEffectStage.Settled,
            new(effect.OperationId, PromptProbeOutcome.Completed, EstimatedCost: 0.01m, Currency: "USD"), default);
        var access = new Revoked();
        var admin = ActivatorUtilities.CreateInstance<PromptPolicyAdministration>(services, access);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => admin.EffectsAsync(effect.InspectionId, default));
        Assert.Equal(2, access.Checks);
    }

    private sealed class Revoked : IPromptPolicyAccess {
        public int Checks { get; private set; }

        public ValueTask<string> RequireAdministratorAsync(CancellationToken token) =>
            ++Checks == 1 ? ValueTask.FromResult("first") : throw new UnauthorizedAccessException();
    }

    private sealed class Clock : TimeProvider {
        private TimeSpan elapsed;
        public TimeSpan WallOffset { get; set; }
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => elapsed.Ticks;
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch + elapsed + WallOffset;
        public void Advance(TimeSpan value) => elapsed += value;
    }

    private sealed class CountFactory(IDbContextFactory<PromptsDbContext> inner) : IDbContextFactory<PromptsDbContext> {
        public int Reads { get; private set; }
        public Action? OnRead { get; set; }

        public PromptsDbContext CreateDbContext() {
            Reads++;
            OnRead?.Invoke();
            return inner.CreateDbContext();
        }
    }
}
