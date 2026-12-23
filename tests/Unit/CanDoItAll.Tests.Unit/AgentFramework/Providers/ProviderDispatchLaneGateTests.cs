using System.Diagnostics;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Providers;
using Xunit.Abstractions;

namespace CanDoItAll.Tests.Unit.AgentFramework.Providers;

public sealed class ProviderDispatchLaneGateTests(ITestOutputHelper output)
{
    [Fact]
    public async Task EnterAsync_serializes_same_provider_operation_and_model()
    {
        var provider = CreateProvider(Guid.Parse("a1089dac-a65a-4d87-9c8f-7174417111b0"));
        var gate = new ProviderDispatchLaneGate(
            new FakeProviderFactory(ProviderDispatchLimits.Unbatched(TimeSpan.FromSeconds(30))));
        var query = CreateQuery(provider, "shared-model");

        await using var firstLease = await gate.EnterAsync(query);
        var secondLeaseTask = gate.EnterAsync(query).AsTask();

        var secondEnteredBeforeRelease = await Task.WhenAny(secondLeaseTask, Task.Delay(100)) == secondLeaseTask;

        Assert.False(secondEnteredBeforeRelease);

        await firstLease.DisposeAsync();
        var secondLease = await secondLeaseTask.WaitAsync(TimeSpan.FromSeconds(2));
        await secondLease.DisposeAsync();
    }

    [Fact]
    public async Task EnterAsync_allows_different_models_to_use_independent_lanes()
    {
        var provider = CreateRemoteProvider(Guid.Parse("4b1f0632-c744-4cc2-bc3d-43245f3b5ee2"));
        var gate = new ProviderDispatchLaneGate(
            new FakeProviderFactory(ProviderDispatchLimits.Unbatched(TimeSpan.FromSeconds(30))));

        await using var firstLease = await gate.EnterAsync(CreateQuery(provider, "model-a"));
        var secondLease = await gate
            .EnterAsync(CreateQuery(provider, "model-b"))
            .AsTask()
            .WaitAsync(TimeSpan.FromSeconds(2));

        await secondLease.DisposeAsync();
    }

    [Fact]
    public async Task EnterAsync_allows_image_analysis_subdriver_during_chat_completion_for_same_model()
    {
        var provider = CreateRemoteProvider(Guid.Parse("42be0c93-4d2a-45c4-a18c-4f7e52901c7d"));
        var gate = new ProviderDispatchLaneGate(
            new FakeProviderFactory(ProviderDispatchLimits.Unbatched(TimeSpan.FromSeconds(30))));

        await using var chatLease = await gate.EnterAsync(CreateQuery(provider, "shared-model"));
        var imageLease = await gate
            .EnterAsync(CreateQuery(provider, "shared-model", AgentProviderOperationKind.AnalyzeImage))
            .AsTask()
            .WaitAsync(TimeSpan.FromSeconds(2));

        await imageLease.DisposeAsync();
    }

    private static ProviderProfile CreateRemoteProvider(Guid id) =>
        CreateProvider(id) with { Kind = ProviderKind.OpenAi, BaseUrl = "https://provider.example" };

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Native_and_compatible_routes_to_one_remote_device_share_capacity_in_either_order(bool nativeFirst) {
        using var client = new HttpClient();
        var native = CreateProvider(Guid.NewGuid()) with { BaseUrl = "https://provider.example" };
        var compatible = CreateRemoteProvider(Guid.NewGuid()) with { BaseUrl = "https://provider.example/v1" };
        var limits = new OllamaProviderDriver(client).GetDispatchLimits(CreateQuery(native, "model-a"));
        var gate = new ProviderDispatchLaneGate(new FakeProviderFactory(limits, native.Id));
        await using var first = await gate.EnterAsync(CreateQuery(nativeFirst ? native : compatible, "model-a"));
        var next = gate.EnterAsync(CreateQuery(nativeFirst ? compatible : native, "model-b")).AsTask();
        Assert.False(next.IsCompleted);
        await first.DisposeAsync();
        await using var granted = await next.WaitAsync(TimeSpan.FromSeconds(2));
    }

    [Fact]
    public async Task Aliases_share_one_transfer_slot_even_when_a_batch_can_hold_many_items() {
        var gate = new ProviderDispatchLaneGate(new FakeProviderFactory(
            ProviderDispatchLimits.Batched(8, 1, 8, TimeSpan.Zero, TimeSpan.FromSeconds(10))));
        var profile = CreateProvider(Guid.NewGuid());
        var alias = profile with { Id = Guid.NewGuid(), BaseUrl = "http://127.0.0.1:11434/v1" };
        await using var first = await gate.EnterAsync(CreateQuery(profile, "model-a"));
        var next = gate.EnterAsync(new(alias, AgentProviderCapabilityKind.Decision, AgentProviderOperationKind.Decide, "model-b")).AsTask();
        Assert.False(next.IsCompleted);
        await first.DisposeAsync();
        await using var granted = await next.WaitAsync(TimeSpan.FromSeconds(2));
    }

    [Fact]
    public async Task Cancellation_returns_capacity_and_continuous_interactive_work_cannot_starve_background() {
        var gate = new ProviderDispatchLaneGate(new FakeProviderFactory(ProviderDispatchLimits.Unbatched()));
        var query = CreateQuery(CreateProvider(Guid.NewGuid()), "shared-model");
        await using var first = await gate.EnterAsync(query);
        using var stop = new CancellationTokenSource();
        var waiting = Enumerable.Range(0, 15).Select(_ => gate.EnterAsync(query, cancellationToken: stop.Token).AsTask()).ToList();
        await Assert.ThrowsAsync<ProviderDispatchCapacityException>(async () => await gate.EnterAsync(query));
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Task.WhenAll(waiting));
        Assert.Equal(new ProviderDispatchSnapshot(1, 0, 1, 16, 16, 1, 15, 0), gate.GetSnapshot());
        var background = gate.EnterAsync(query with { IsBackground = true }).AsTask();
        var interactive = Enumerable.Range(0, 3).Select(_ => gate.EnterAsync(query).AsTask()).ToList();
        await first.DisposeAsync();
        foreach (var next in interactive.Take(2)) {
            Assert.False(background.IsCompleted);
            await (await next.WaitAsync(TimeSpan.FromSeconds(2))).DisposeAsync();
        }
        await using var batch = await background.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.False(interactive.Last().IsCompleted);
        await batch.DisposeAsync();
        await using var last = await interactive.Last().WaitAsync(TimeSpan.FromSeconds(2));
    }

    [Fact]
    public async Task L02_measured_arrivals_include_every_rejection_and_drain_before_reuse() {
        var profiles = from size in new[] { 10, 100, 1000 }
                       from spread in new[] { false, true }
                       select MeasureAsync(size, spread);
        foreach (var sample in await Task.WhenAll(profiles)) {
            output.WriteLine(sample);
        }

        static async Task<string> MeasureAsync(int size, bool spread) {
            const int capacity = 16;
            const int repetitions = 30;
            const int overlappingWaves = 20;
            var gate = new ProviderDispatchLaneGate(new FakeProviderFactory(ProviderDispatchLimits.Unbatched()));
            var query = CreateQuery(CreateProvider(Guid.NewGuid()), "shared-model");
            var peak = 0;
            var admitted = 0;
            var refused = 0;
            var drained = 0;
            var worstLag = TimeSpan.Zero;
            var clock = new Stopwatch();
            await Task.Yield();
            for (var run = 0; run <= repetitions; run++) {
                var waves = run == repetitions ? overlappingWaves : 1;
                var expected = Math.Min(capacity, size * waves);
                var leases = new List<Task<IAsyncDisposable>>(capacity);
                var rejected = new List<int>();
                clock.Restart();
                for (var index = 0; index < size * waves; index++) {
                    var planned = TimeSpan.FromMilliseconds(100 * (index / size) + (spread ? 100d * (index % size) / size : 0));
                    await WaitForArrivalAsync(clock, planned);
                    var lag = clock.Elapsed - planned;
                    if (lag > worstLag) {
                        worstLag = lag;
                    }
                    try {
                        leases.Add(gate.EnterAsync(query).AsTask());
                    } catch (ProviderDispatchCapacityException) {
                        rejected.Add(index);
                    }
                }
                if (spread || waves > 1) {
                    await WaitForArrivalAsync(clock, TimeSpan.FromMilliseconds(100 * waves));
                }
                peak = Math.Max(peak, leases.Count);
                admitted += leases.Count;
                refused += rejected.Count;
                Assert.Equal(expected, leases.Count);
                Assert.Equal(Enumerable.Range(expected, size * waves - expected), rejected);
                _ = Assert.Single(leases, lease => lease.IsCompletedSuccessfully);
                Assert.Equal(new ProviderDispatchSnapshot(1, expected - 1, 1, peak, admitted, refused, 0, drained), gate.GetSnapshot());
                foreach (var lease in leases) {
                    await (await lease.WaitAsync(TimeSpan.FromSeconds(5))).DisposeAsync();
                    drained++;
                }
                Assert.Equal(new ProviderDispatchSnapshot(0, 0, 0, peak, admitted, refused, 0, drained), gate.GetSnapshot());
            }
            Assert.Equal(capacity, peak);
            Assert.Equal(repetitions * Math.Min(size, capacity) + capacity, admitted);
            Assert.Equal(size * (repetitions + overlappingWaves), admitted + refused);
            Assert.Equal(admitted, drained);
            await using var recovered = await gate.EnterAsync(query).AsTask().WaitAsync(TimeSpan.FromSeconds(5));
            return $"L02 size={size} spread={spread} admitted={admitted} refused={refused} drained={drained} " +
                $"peak={peak} active=1 expired=0 maxArrivalLagMs={worstLag.TotalMilliseconds:F2}";
        }
    }

    private static async Task WaitForArrivalAsync(Stopwatch clock, TimeSpan planned) {
        while (clock.Elapsed < planned) {
            await Task.Delay(Math.Max(1, (int)Math.Ceiling((planned - clock.Elapsed).TotalMilliseconds)));
        }
    }

    [Fact]
    public async Task L02_four_full_endpoints_refuse_a_fifth_until_a_slot_is_released() {
        var gate = new ProviderDispatchLaneGate(new FakeProviderFactory(ProviderDispatchLimits.Unbatched()));
        var endpoints = Enumerable.Range(0, 5).Select(index => CreateQuery(CreateProvider(Guid.NewGuid()) with {
            BaseUrl = $"http://localhost:{11434 + index}"
        }, "shared-model")).ToArray();
        var leases = endpoints.Take(4).SelectMany(endpoint =>
            Enumerable.Range(0, 16).Select(_ => gate.EnterAsync(endpoint).AsTask())).ToArray();
        Assert.Equal(64, leases.Length);
        Assert.Equal(4, leases.Count(lease => lease.IsCompletedSuccessfully));
        await Assert.ThrowsAsync<ProviderDispatchCapacityException>(async () => await gate.EnterAsync(endpoints[4]));
        Assert.Equal(new ProviderDispatchSnapshot(4, 60, 4, 64, 64, 1, 0, 0), gate.GetSnapshot());
        await (await leases[0]).DisposeAsync();
        await using var fifth = await gate.EnterAsync(endpoints[4]).AsTask().WaitAsync(TimeSpan.FromSeconds(5));
        foreach (var lease in leases.Skip(1)) {
            await (await lease.WaitAsync(TimeSpan.FromSeconds(5))).DisposeAsync();
        }
    }

    [Fact]
    public async Task ProviderRuntimeHandle_dispatch_enforces_descriptor_timeout_and_clears_pending_request()
    {
        var provider = CreateProvider(Guid.Parse("48e78e35-0a5e-4d27-b593-a3ab925518bd"));
        var descriptor = ProviderRuntimeDescriptor.FromProfile(provider, timeoutSeconds: 5);
        await using var handle = new ProviderRuntimeHandle(
            descriptor,
            new FakeProviderFactory(ProviderDispatchLimits.Unbatched(TimeSpan.FromSeconds(30))),
            new ImmediateDispatchLaneGate());
        var request = new ProviderRuntimeDispatchRequest<string>(
            CreateQuery(provider, "shared-model"),
            "payload");

        var exception = await Assert.ThrowsAsync<TimeoutException>(() =>
            handle.DispatchAsync(
                request,
                async (_, cancellationToken) =>
                {
                    await Task.Delay(TimeSpan.FromMinutes(1), cancellationToken);
                    return "unreachable";
                }));

        Assert.Contains("exceeded the configured timeout", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, handle.InFlightRequestCount);
    }

    internal static ProviderProfile CreateProvider(Guid providerId)
    {
        return new ProviderProfile(
            providerId,
            "Dispatch provider",
            ProviderKind.Ollama,
            "http://localhost:11434",
            string.Empty,
            "shared-model",
            ProviderTransportKind.ChatCompletions,
            IsEnabled: true,
            SupportsStreaming: true,
            SupportsTools: true,
            PreferFrameworkManagedChatHistory: true,
            SupportsBackgroundResponses: false,
            ConfigurationJson: "{}",
            Notes: string.Empty,
            HealthStatus: "Not checked",
            LastCheckedAtUtc: null,
            SuggestedModels: ["shared-model", "model-a", "model-b"]);
    }

    private static ProviderDispatchQuery CreateQuery(
        ProviderProfile provider,
        string model,
        AgentProviderOperationKind operation = AgentProviderOperationKind.CompleteChat)
    {
        return new ProviderDispatchQuery(
            provider,
            AgentProviderCapabilityKind.ChatCompletion,
            operation,
            model);
    }

    internal sealed class FakeProviderFactory(ProviderDispatchLimits limits, Guid? constrainedProvider = null) : IAgentProviderFactory
    {
        public IReadOnlyList<ProviderCapabilityDescriptor> ListCapabilities(ProviderKind providerKind)
        {
            throw new NotSupportedException();
        }

        public bool Supports(ProviderKind providerKind, AgentProviderCapabilityKind capability)
        {
            throw new NotSupportedException();
        }

        public TDriver Resolve<TDriver>(ProviderKind providerKind)
            where TDriver : class, IAgentProviderDriver
        {
            throw new NotSupportedException();
        }

        public bool TryResolve<TDriver>(ProviderKind providerKind, out TDriver driver)
            where TDriver : class, IAgentProviderDriver
        {
            driver = null!;
            throw new NotSupportedException();
        }

        public ProviderDispatchLimits GetDispatchLimits(ProviderDispatchQuery query)
        {
            return constrainedProvider is null || query.Provider.Id == constrainedProvider
                ? limits
                : ProviderDispatchLimits.Unbatched();
        }
    }

    private sealed class ImmediateDispatchLaneGate : IProviderDispatchLaneGate
    {
        public ValueTask<IAsyncDisposable> EnterAsync(
            ProviderDispatchQuery query,
            string? subdriverKind = null,
            CancellationToken cancellationToken = default)
        {
            return ValueTask.FromResult<IAsyncDisposable>(new Lease());
        }

        private sealed class Lease : IAsyncDisposable
        {
            public ValueTask DisposeAsync()
            {
                return ValueTask.CompletedTask;
            }
        }
    }
}
