using System.Diagnostics;
using System.Text.Json;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.ProviderHistory;
using CanDoItAll.AgentFramework.Providers;
using CanDoItAll.AgentFramework.Voice;
using Xunit.Abstractions;
using static CanDoItAll.Tests.Unit.AgentFramework.Providers.ProviderDispatchLaneGateTests;

namespace CanDoItAll.Tests.Unit.AgentFramework.Providers;

public sealed class ProviderDispatchLoadQualificationTests(ITestOutputHelper output) {
    private static ProviderDispatchLaneGate Gate(int slots, IProviderDispatchReservations? shared = null) =>
        new(new FakeProviderFactory(ProviderDispatchLimits.Unbatched(maxInFlightRequests: slots)), shared);

    private static ProviderDispatchQuery Chat(ProviderProfile provider) =>
        new(provider, AgentProviderCapabilityKind.ChatCompletion, AgentProviderOperationKind.CompleteChat, "chat");

    private static double Percentile(List<double> values, double fraction) =>
        values.Order().ElementAt((int)Math.Ceiling(fraction * values.Count) - 1);

    private static ProviderDispatchSnapshot Drained(ProviderDispatchLaneGate gate, int total) {
        var final = gate.GetSnapshot();
        Assert.Equal(0, final.Active + final.Waiting + final.Resources);
        Assert.Equal(total, final.Admitted + final.Refused);
        Assert.Equal(final.Admitted, final.Released + final.CancelledWhileWaiting);
        Assert.InRange(final.PeakPending, 1, 16);
        return final;
    }

    [Fact]
    public async Task L03_open_loop_finds_the_controlled_service_limit_and_recovers_after_overload() {
        var good = 0;
        var bad = 1;
        while (bad <= 32 && await ReplayAsync(bad, 120)) {
            good = bad;
            bad *= 2;
        }
        Assert.InRange(good, 1, 16);
        while (bad - good > good / 10d) {
            var rate = (good + bad) / 2;
            if (await ReplayAsync(rate, 120)) {
                good = rate;
            } else {
                bad = rate;
            }
        }
        Assert.Equal(10, good);
        foreach (var percent in new[] { 50, 80, 100, 120 }) {
            for (var run = 1; run <= 3; run++) {
                Assert.Equal(percent <= 100, await ReplayAsync(good * percent / 100, 600, run));
            }
        }
    }

    [Fact]
    public async Task L06_two_logical_hours_with_waves_profile_rotation_and_cancellation_drain_twice() {
        for (var run = 1; run <= 2; run++) {
            await ReplayAsync(8, 7200, run, soak: true);
        }
    }

    private sealed record Pending(long Arrival, long Duration, Task<IAsyncDisposable> Lease);

    private async Task<bool> ReplayAsync(int rate, int seconds, int run = 0, bool soak = false) {
        const long second = 1_000_000;
        const long duration = second / 5;
        const int slots = 2;
        var gate = Gate(slots);
        var profile = CreateProvider(Guid.NewGuid());
        var queries = new[] { Chat(profile), Chat(profile with { Id = Guid.NewGuid(), BaseUrl = "http://127.0.0.1:11434/v1" }) };
        var waiting = new Queue<Pending>();
        var active = new PriorityQueue<IAsyncDisposable, long>();
        var latencies = new List<double>();
        var elapsed = Stopwatch.StartNew();
        var rejected = 0;
        var submitted = 0;
        var cancellations = 0;
        var waves = 0;
        var heap = new List<long>();

        async Task GrantAsync(long now) {
            while (active.Count < slots && waiting.TryDequeue(out var item)) {
                var lease = await item.Lease.WaitAsync(TimeSpan.FromSeconds(5));
                var end = now + item.Duration;
                active.Enqueue(lease, end);
                latencies.Add((end - item.Arrival) / 1000d);
            }
        }

        async Task AdvanceAsync(long now) {
            while (active.TryPeek(out _, out var end) && end <= now) {
                await active.Dequeue().DisposeAsync();
                await GrantAsync(end);
            }
        }

        async Task SubmitAsync(long now, long service, bool disconnect = false) {
            submitted++;
            using var stop = disconnect ? new CancellationTokenSource() : null;
            try {
                var lease = gate.EnterAsync(queries[submitted % 2], cancellationToken: stop?.Token ?? default).AsTask();
                if (stop is not null) {
                    Assert.False(lease.IsCompleted);
                    await stop.CancelAsync();
                    await Assert.ThrowsAnyAsync<OperationCanceledException>(() => lease);
                    cancellations++;
                    return;
                }
                waiting.Enqueue(new(now, service, lease));
                await GrantAsync(now);
            } catch (ProviderDispatchCapacityException) {
                rejected++;
            }
        }

        for (var i = 0; i < seconds * rate; i++) {
            var now = i * second / rate;
            await AdvanceAsync(now);
            if (soak && i % (300 * rate) == 0) {
                waves++;
                heap.Add(GC.GetTotalMemory(false));
                for (var burst = 0; burst < 24; burst++) {
                    await SubmitAsync(now, burst == 0 ? 2 * second : duration, disconnect: burst == 2);
                }
            }
            await SubmitAsync(now, duration);
        }
        var atEnd = gate.GetSnapshot();
        var firstPhase = submitted - rejected - cancellations;
        var rejectedAtEnd = rejected;
        for (var i = 0; i < 50; i++) {
            var now = seconds * second + i * duration;
            await AdvanceAsync(now);
            await SubmitAsync(now, duration);
        }
        Assert.Empty(waiting);
        await AdvanceAsync(long.MaxValue);
        Assert.Empty(active.UnorderedItems);
        var p95 = Percentile(latencies.GetRange(0, firstPhase), 0.95);
        var final = Drained(gate, submitted);
        Assert.Equal(rejected, final.Refused);
        Assert.Equal(cancellations, final.CancelledWhileWaiting);
        Assert.Equal(latencies.Count, final.Released);
        if (soak) {
            Assert.Equal(24, waves);
            Assert.Equal(waves, cancellations);
            Assert.True(rejected > 0);
        }
        output.WriteLine((soak ? "L06 " : "L03 ") + JsonSerializer.Serialize(new {
            LogicalSeconds = seconds, ArrivalsPerSecond = rate, ServiceMs = 200, Run = run, Waves = waves,
            P95Ms = p95, BeforeRecovery = atEnd, AfterRecoveryAndDrain = final, RealRunMs = elapsed.Elapsed.TotalMilliseconds,
            SampledManagedHeapBytes = heap, Threads = ThreadPool.ThreadCount
        }));
        return rejectedAtEnd == 0 && atEnd.Waiting == 0 && p95 <= 200;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(8)]
    public async Task L04_shared_accounts_and_background_work_progress_without_exceeding_either_cap(int slots) {
        foreach (var dominant in new[] { false, true }) {
            var alone = await AccountsAsync(slots, dominant, false);
            var mixed = await AccountsAsync(slots, dominant, true);
            output.WriteLine("L04 " + JsonSerializer.Serialize(new {
                Slots = slots, Dominant = dominant, InteractiveP95Ms = alone, MixedInteractiveP95Ms = mixed,
                Ratio = mixed / alone, WithinTenPercent = mixed <= 1.1 * alone
            }));
        }
    }

    private async Task<double> AccountsAsync(int slots, bool dominant, bool background) {
        var shared = new Reservations(slots);
        var gate = Gate(slots, shared);
        var provider = CreateProvider(Guid.NewGuid());
        var descriptor = ProviderRuntimeDescriptor.FromProfile(provider);
        var accounts = Enumerable.Range(0, 11).Select(_ => Guid.NewGuid()).ToArray();
        var latency = new List<double>();
        var offline = new List<double>();
        var workload = background ? 10 : 5;
        for (var wave = 0; wave < 200; wave++) {
            var pending = new Dictionary<Task<IAsyncDisposable>, bool>();
            var start = Stopwatch.GetTimestamp();
            for (var index = 0; index < workload; index++) {
                var batch = index >= 5;
                var number = wave * 5 + index % 5;
                var account = dominant ? number % 100 < 90 ? 0 : number % 100 - 89 : number % 11;
                var history = HistoryInvocationContext.Create(batch ? HistoryWorkload.Batch : HistoryWorkload.Direct,
                    new(HistoryAuthenticationKind.ManagedCredential, new(accounts[account]), "fixture", "account"));
                var request = new ProviderDecisionRequest(provider, new(provider.Id, "judge", DecisionProtocol.Ollama),
                    "case", [new("risk", "Is this risky?")], null, [], history);
                var query = new ProviderDispatchQuery(provider, AgentProviderCapabilityKind.Decision,
                    AgentProviderOperationKind.Decide, "judge") { IsBackground = batch };
                var context = new ProviderRuntimeDispatchContext<ProviderDecisionRequest>(descriptor, query, request, Guid.NewGuid());
                pending.Add(gate.EnterRuntimeAsync(context, CancellationToken.None).AsTask(), batch);
            }
            while (pending.Count > 0) {
                var next = await Task.WhenAny(pending.Keys).WaitAsync(TimeSpan.FromSeconds(5));
                var lease = await next;
                (pending[next] ? offline : latency).Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                pending.Remove(next);
                await lease.DisposeAsync();
            }
        }
        var result = Drained(gate, 200 * workload);
        Assert.Equal(0, result.Refused);
        Assert.Equal(1000, latency.Count);
        Assert.Equal(background ? 1000 : 0, offline.Count);
        Assert.Equal(0, shared.Active);
        Assert.Equal(11, shared.Accounts);
        Assert.InRange(shared.Peak, 1, slots);
        Assert.InRange(shared.PeakAccount, 1, shared.Resource.PerAccount);
        output.WriteLine("L04 " + JsonSerializer.Serialize(new {
            Slots = slots, Dominant = dominant, Background = background, shared.Peak, shared.PeakAccount,
            LongestInteractiveMs = latency.Max(), LongestBatchMs = offline.Count == 0 ? 0 : offline.Max(), Snapshot = result
        }));
        return Percentile(latency, 0.95);
    }

    private sealed class Reservations(int slots) : IProviderDispatchReservations {
        internal ProviderSharedResource Resource { get; } = new(Guid.NewGuid(), slots, Math.Max(1, slots / 2), null);
        private readonly Dictionary<Guid, Guid> active = [];
        private readonly HashSet<Guid> accounts = [];
        public int Active => active.Count;
        public int Accounts => accounts.Count;
        public int Peak { get; private set; }
        public int PeakAccount { get; private set; }
        public TaskCompletionSource? ReleaseConfirmation { get; set; }

        public ProviderSharedResource Resolve(Guid providerId) => Resource;

        public Task<bool> TryReserveAsync(ProviderTransferReservation reservation, CancellationToken cancellationToken) {
            lock (active) {
                var account = reservation.AccountId!.Value;
                if (active.Count >= Resource.Capacity || active.Values.Count(id => id == account) >= Resource.PerAccount) {
                    return Task.FromResult(false);
                }
                active.Add(reservation.TransferId, account);
                accounts.Add(account);
                Peak = Math.Max(Peak, active.Count);
                PeakAccount = Math.Max(PeakAccount, active.Values.Count(id => id == account));
                return Task.FromResult(true);
            }
        }

        public async Task ReleaseAsync(Guid transferId, bool sent, ProviderTransferCharge? charge, CancellationToken cancellationToken) {
            if (ReleaseConfirmation is { } confirmation) {
                await confirmation.Task.WaitAsync(cancellationToken);
            }
            lock (active) {
                Assert.True(active.Remove(transferId));
            }
        }

        public Task<ProviderChargeState> ReconcileAsync(Guid transferId, ProviderTransferCharge charge, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<ProviderBudgetBalance> ReadBudgetAsync(Guid budgetId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    [Fact]
    public async Task L05_shared_slots_are_not_reassigned_before_release_confirmation() {
        var profile = CreateProvider(Guid.NewGuid());
        var descriptor = ProviderRuntimeDescriptor.FromProfile(profile);
        var query = new ProviderDispatchQuery(profile, AgentProviderCapabilityKind.Decision, AgentProviderOperationKind.Decide, "judge");
        Task<IAsyncDisposable> EnterAsync(ProviderDispatchLaneGate host) {
            var history = HistoryInvocationContext.Create(caller: new(HistoryAuthenticationKind.ManagedCredential,
                new(Guid.NewGuid()), "fixture", "account"));
            var request = new ProviderDecisionRequest(profile, new(profile.Id, "judge", DecisionProtocol.Ollama),
                "case", [new("risk", "Is this risky?")], null, [], history);
            return host.EnterRuntimeAsync(new ProviderRuntimeDispatchContext<ProviderDecisionRequest>(
                descriptor, query, request, Guid.NewGuid()), CancellationToken.None).AsTask();
        }

        const int cycles = 100;
        var started = Stopwatch.GetTimestamp();
        for (var i = 0; i < cycles; i++) {
            var pool = new Reservations(2);
            var first = Gate(2, pool);
            var second = Gate(2, pool);
            var a = await EnterAsync(first);
            var b = await EnterAsync(second);
            await Assert.ThrowsAsync<ProviderDispatchCapacityException>(() => EnterAsync(second));
            pool.ReleaseConfirmation = new(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = a.DisposeAsync().AsTask();
            Assert.False(release.IsCompleted);
            await Assert.ThrowsAsync<ProviderDispatchCapacityException>(() => EnterAsync(second));
            Assert.Equal(2, pool.Active);
            pool.ReleaseConfirmation.SetResult();
            await release.WaitAsync(TimeSpan.FromSeconds(5));
            var c = await EnterAsync(second);
            Assert.Equal(2, pool.Active);
            await b.DisposeAsync();
            await c.DisposeAsync();
            Assert.Equal(2, pool.Peak);
            Assert.Equal(0, pool.Active);
            Drained(first, 1);
            Drained(second, 4);
        }
        output.WriteLine("L05 " + JsonSerializer.Serialize(new {
            Hosts = 2, Slots = 2, Cycles = cycles, SharedRefusals = 2 * cycles, Completed = 3 * cycles,
            ElapsedMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds
        }));
    }

    [Fact]
    public async Task L07_local_aliases_serialize_but_distinct_destinations_can_overlap() {
        var profile = CreateProvider(Guid.NewGuid());
        foreach (var together in new[] { true, false }) {
            var gate = Gate(1);
            var alias = profile with {
                Id = Guid.NewGuid(), BaseUrl = together ? "http://127.0.0.1:11434/v1" : "http://127.0.0.1:11435"
            };
            var decision = new ProviderDispatchQuery(alias, AgentProviderCapabilityKind.Decision, AgentProviderOperationKind.Decide, "judge");
            var started = Stopwatch.GetTimestamp();
            for (var i = 0; i < 1000; i++) {
                await using var first = await gate.EnterAsync(Chat(profile));
                var second = gate.EnterAsync(decision).AsTask();
                Assert.Equal(!together, second.IsCompletedSuccessfully);
                Assert.Equal(together ? 1 : 2, gate.GetSnapshot().Active);
                await first.DisposeAsync();
                await using var lease = await second.WaitAsync(TimeSpan.FromSeconds(5));
            }
            output.WriteLine("L07 " + JsonSerializer.Serialize(new {
                SameEndpoint = together, ElapsedMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds, Snapshot = Drained(gate, 2000)
            }));
        }
    }

    private enum Work { Chat, Decision, Voice, Workflow, Experiment }

    [Theory]
    [InlineData(1, 65536)]
    [InlineData(12, 4194304)]
    public async Task L08_mixed_workload_preserves_voice_reservations_and_accounts_for_disconnects(int chunks, int bytes) {
        var capacity = new AgentVoiceInputCapacity();
        var profile = CreateProvider(Guid.NewGuid());
        var gate = Gate(2);
        var counts = new int[5];
        var before = 0;
        var after = 0;
        var slow = 0;
        var transferred = 0;
        var source = new byte[bytes];
        var buffers = new[] { new byte[bytes], new byte[bytes] };
        var peakAudio = 0;
        long loaded = 0;
        var started = Stopwatch.GetTimestamp();

        for (var pulse = 0; pulse < 100; pulse++) {
            var pending = new Dictionary<Task<IAsyncDisposable>, IDisposable?>();
            using var stop = new CancellationTokenSource();
            var reserved = 0;
            // The last arrival misses the first release group in every pulse.
            for (var index = 0; index < 10; index++) {
                var position = pulse % 2 * 10 + index;
                var kind = position switch {
                    < 12 => Work.Chat,
                    < 15 => Work.Decision,
                    < 17 => Work.Voice,
                    < 19 => Work.Workflow,
                    _ => Work.Experiment
                };
                counts[(int)kind]++;
                if (index == 9) {
                    await CompleteOneAsync();
                    slow++;
                }
                ProviderDispatchQuery query = kind switch {
                    Work.Decision => new(profile, AgentProviderCapabilityKind.Decision, AgentProviderOperationKind.Decide, "judge"),
                    Work.Voice => new(profile, AgentProviderCapabilityKind.SpeechToText, AgentProviderOperationKind.TranscribeSpeech, "speech"),
                    _ => Chat(profile) with { IsBackground = kind == Work.Experiment }
                };
                IDisposable? reservation = null;
                if (kind == Work.Voice) {
                    var encoded = 0;
                    for (var part = 0; part < chunks; part++) {
                        var size = bytes * (part + 1) / chunks - bytes * part / chunks;
                        encoded += (size + 2) / 3 * 8;
                    }
                    reservation = capacity.Reserve("reader", bytes, encoded);
                    reserved += bytes;
                    peakAudio = Math.Max(peakAudio, reserved);
                    using var stream = new MemoryStream(source, writable: false);
                    for (var part = 0; part < chunks; part++) {
                        var offset = bytes * part / chunks;
                        var length = bytes * (part + 1) / chunks - offset;
                        stream.ReadExactly(buffers[position - 15].AsSpan(offset, length));
                        loaded += length;
                    }
                }
                var cancelBefore = pulse % 4 == 0 && index == 3;
                var cancelAfter = pulse % 4 == 1 && index == 0;
                var task = gate.EnterAsync(query, cancellationToken: cancelBefore || cancelAfter ? stop.Token : default).AsTask();
                if (cancelBefore) {
                    Assert.False(task.IsCompleted);
                    await stop.CancelAsync();
                    await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
                    before++;
                } else {
                    if (cancelAfter) {
                        Assert.True(task.IsCompletedSuccessfully);
                        await stop.CancelAsync();
                        Assert.Equal(1, gate.GetSnapshot().Active);
                        after++;
                    }
                    pending.Add(task, reservation);
                }
            }
            while (pending.Count > 0) {
                await CompleteOneAsync();
            }
            Assert.Equal(0, reserved);

            async Task CompleteOneAsync() {
                var next = await Task.WhenAny(pending.Keys).WaitAsync(TimeSpan.FromSeconds(5));
                await (await next).DisposeAsync();
                if (pending.Remove(next, out var audio) && audio is not null) {
                    audio.Dispose();
                    reserved -= bytes;
                }
                transferred++;
            }
        }
        var snapshot = Drained(gate, 1000);
        Assert.Equal(new[] { 600, 150, 100, 100, 50 }, counts);
        Assert.Equal((25, 25, 100, 975), (before, after, slow, transferred));
        Assert.Equal(before, snapshot.CancelledWhileWaiting);
        Assert.Equal(transferred, snapshot.Released);
        Assert.Equal(bytes * 100L, loaded);
        Assert.Equal(bytes * 2, peakAudio);
        using var first = capacity.Reserve("reader", AgentVoiceInputCapacity.MaximumAudioBytes, 1);
        using var second = capacity.Reserve("reader", AgentVoiceInputCapacity.MaximumAudioBytes, 1);
        output.WriteLine("L08 " + JsonSerializer.Serialize(new {
            Chunks = chunks, Bytes = bytes, Loaded = loaded, PeakAudio = peakAudio, Before = before, After = after,
            Late = slow, Counts = counts, Snapshot = snapshot, ElapsedMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds
        }));
    }
}
