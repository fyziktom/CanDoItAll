using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Providers;
using Xunit.Abstractions;
using static CanDoItAll.Tests.Unit.AgentFramework.Providers.ProviderDispatchLaneGateTests;

namespace CanDoItAll.Tests.Unit.AgentFramework.Providers;

internal sealed class DispatchSoakFactAttribute : FactAttribute {
    internal const string Duration = "CANDOITALL_DISPATCH_SOAK_SECONDS";

    public DispatchSoakFactAttribute() {
        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CI")) ||
            !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("GITHUB_ACTIONS")) ||
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(Duration))) {
            Skip = $"Local wall-clock test only. Set {Duration} to 60 through 7200.";
        }
    }
}

[Trait("Category", "LongRunning")]
public sealed class ProviderDispatchSoakTests(ITestOutputHelper output) {
    private enum Disconnect { None, Waiting, Transferred }

    [DispatchSoakFact]
    public async Task L06_real_open_loop_traffic_releases_every_granted_slot_after_disconnects() {
        Assert.True(int.TryParse(Environment.GetEnvironmentVariable(DispatchSoakFactAttribute.Duration),
            NumberStyles.None, CultureInfo.InvariantCulture, out var seconds));
        Assert.InRange(seconds, 60, 7200);
        const int rate = 8;
        const int intervalMs = 1000 / rate;
        const int waveSeconds = 300;
        const int burst = 24;
        const int slots = 2;
        const int serviceMs = 200;
        var waves = (seconds + waveSeconds - 1) / waveSeconds;
        var planned = seconds * rate + burst * waves;
        var gate = new ProviderDispatchLaneGate(new FakeProviderFactory(
            ProviderDispatchLimits.Unbatched(maxInFlightRequests: slots)));
        var provider = CreateProvider(Guid.NewGuid());
        ProviderDispatchQuery Chat(ProviderProfile profile) =>
            new(profile, AgentProviderCapabilityKind.ChatCompletion, AgentProviderOperationKind.CompleteChat, "chat");
        var profiles = new[] { Chat(provider), Chat(provider with { Id = Guid.NewGuid(), BaseUrl = "http://127.0.0.1:11434/v1" }) };
        var pending = new List<Task>();
        var samples = new List<object>();
        var drift = new double[planned];
        var latency = new double[planned];
        var actualLatency = new double[planned];
        var queueWait = new double[planned];
        var rejected = 0;
        var cancelledWaiting = 0;
        var detached = 0;
        var completed = 0;
        var submitted = 0;
        var clock = Stopwatch.StartNew();
        try {
            for (var tick = 0; tick < seconds * rate; tick++) {
                var due = tick * intervalMs;
                await UntilAsync(due);
                pending.RemoveAll(task => task.IsCompletedSuccessfully);
                if (tick % (30 * rate) == 0) {
                    Sample();
                }
                if (tick % (waveSeconds * rate) == 0) {
                    for (var i = 0; i < burst; i++) {
                        Submit(due, i switch {
                            0 => Disconnect.Transferred,
                            3 => Disconnect.Waiting,
                            _ => Disconnect.None
                        });
                    }
                }
                Submit(due, Disconnect.None);
            }
            await UntilAsync(seconds * 1000);
        } finally {
            await Task.WhenAll(pending);
        }
        clock.Stop();
        Sample();
        var final = gate.GetSnapshot();
        output.WriteLine("L06-real " + JsonSerializer.Serialize(new {
            PlannedSeconds = seconds, TotalWithDrainSeconds = clock.Elapsed.TotalSeconds,
            ArrivalRate = rate, WaveCount = waves, WaveSize = burst, Slots = slots, ServiceMs = serviceMs,
            Planned = planned, Submitted = submitted, Rejected = rejected, CancelledWhileWaiting = cancelledWaiting,
            DetachedAfterGrant = detached, Completed = completed, Final = final,
            ArrivalDelayMs = Summary(drift, submitted), ScheduledToCompletionMs = Summary(latency, completed),
            ActualToCompletionMs = Summary(actualLatency, completed), CompletedQueueWaitMs = Summary(queueWait, completed),
            Samples = samples
        }));
        Assert.Equal(planned, submitted);
        Assert.Equal(submitted, completed + detached + cancelledWaiting + rejected);
        Assert.Equal(rejected, final.Refused);
        Assert.Equal(cancelledWaiting, final.CancelledWhileWaiting);
        Assert.Equal(completed + detached, final.Released);
        Assert.Equal(final.Admitted, final.Released + final.CancelledWhileWaiting);
        Assert.Equal(0, final.Resources + final.Active + final.Waiting);
        Assert.InRange(final.PeakPending, 1, 16);
        Assert.True(completed > 0);
        Assert.True(detached > 0);
        Assert.True(cancelledWaiting > 0);

        async Task UntilAsync(int due) {
            while (true) {
                var remaining = due - clock.Elapsed.TotalMilliseconds;
                if (remaining <= 0) {
                    return;
                }
                await Task.Delay(TimeSpan.FromMilliseconds(Math.Ceiling(remaining)));
            }
        }

        void Submit(int due, Disconnect disconnect) {
            var now = clock.Elapsed.TotalMilliseconds;
            drift[submitted] = now - due;
            var profile = profiles[submitted++ % profiles.Length];
            pending.Add(TransferAsync(profile, due, now, disconnect));
        }

        async Task TransferAsync(ProviderDispatchQuery query, int due, double arrived, Disconnect disconnect) {
            using var observer = disconnect == Disconnect.None ? null : new CancellationTokenSource();
            IAsyncDisposable lease;
            try {
                var grant = gate.EnterAsync(query, cancellationToken: observer?.Token ?? default);
                if (disconnect == Disconnect.Waiting) {
                    await observer!.CancelAsync();
                }
                lease = await grant;
            } catch (OperationCanceledException) when (observer?.IsCancellationRequested == true) {
                Interlocked.Increment(ref cancelledWaiting);
                return;
            } catch (ProviderDispatchCapacityException) {
                Interlocked.Increment(ref rejected);
                return;
            }
            var granted = clock.Elapsed.TotalMilliseconds;
            await using (lease) {
                if (disconnect != Disconnect.None) {
                    await observer!.CancelAsync();
                    Interlocked.Increment(ref detached);
                    // The transport retains its lease until the delayed response actually ends.
                    await Task.Delay(TimeSpan.FromSeconds(2));
                    return;
                }
                await Task.Delay(serviceMs);
            }
            var end = clock.Elapsed.TotalMilliseconds;
            var index = Interlocked.Increment(ref completed) - 1;
            latency[index] = end - due;
            actualLatency[index] = end - arrived;
            queueWait[index] = granted - arrived;
        }

        void Sample() {
            var snapshot = gate.GetSnapshot();
            Assert.InRange(snapshot.Active, 0, slots);
            samples.Add(new {
                AtMs = clock.Elapsed.TotalMilliseconds, Gate = snapshot, Threads = ThreadPool.ThreadCount,
                PendingWork = ThreadPool.PendingWorkItemCount, HeapBytes = GC.GetTotalMemory(false),
                LastGcHeapBytes = GC.GetGCMemoryInfo().HeapSizeBytes,
                Gen0 = GC.CollectionCount(0), Gen1 = GC.CollectionCount(1), Gen2 = GC.CollectionCount(2)
            });
        }
    }

    private static object? Summary(double[] values, int count) {
        if (count == 0) {
            return null;
        }
        Array.Sort(values, 0, count);
        double Pick(double fraction) => values[(int)Math.Ceiling(fraction * count) - 1];
        return new { N = count, P50 = Pick(0.5), P95 = Pick(0.95), P99 = Pick(0.99), Max = values[count - 1] };
    }
}
