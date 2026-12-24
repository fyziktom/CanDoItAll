using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Providers;
using CanDoItAll.SharedProviders.Abstractions;
using CanDoItAll.SharedProviders.Http;

namespace CanDoItAll.Tests.Unit.AgentFramework.Providers;

public sealed class ProviderRuntimeAttemptLifetimeTests {
    private static readonly TimeSpan Guard = TimeSpan.FromSeconds(10);
    private static readonly AgentProviderDriverRegistry Drivers = new([new ProviderHistoryTestDriver()]);
    private readonly ProviderDispatchLaneGate lanes = new(Drivers);
    private readonly ProviderProfile provider = ProviderHistoryTestDriver.Provider();
    private readonly Guid correlationId = Guid.NewGuid();

    public enum CompletionOrder { FirstSucceeds, FirstFails, FirstCancels, ReplacementFinishesFirst }

    [Theory]
    [InlineData(CompletionOrder.FirstSucceeds)]
    [InlineData(CompletionOrder.FirstFails)]
    [InlineData(CompletionOrder.FirstCancels)]
    [InlineData(CompletionOrder.ReplacementFinishesFirst)]
    public async Task Reusing_correlation_after_cancellation_keeps_each_result_with_its_attempt(CompletionOrder order) {
        await using var handle = CreateHandle();
        using var first = new HeldResponse<int>();
        using var replacement = new HeldResponse<int>();
        var a = Request("model-a");
        var b = Request("model-b");
        await CancelAfterSendAsync(handle, a, first);

        var result = handle.DispatchAsync(b, replacement.SendAsync);
        var nextAttempt = await replacement.Started.WaitAsync(Guard);
        var original = await first.Started;
        Assert.Equal(original.CorrelationId, nextAttempt.CorrelationId);
        Assert.NotEqual(original.AttemptId, nextAttempt.AttemptId);
        Assert.NotEqual(original.TransferId, nextAttempt.TransferId);
        if (order == CompletionOrder.ReplacementFinishesFirst) {
            replacement.Response.SetResult(2);
            Assert.Equal(2, await result.WaitAsync(Guard));
        }

        switch (order) {
            case CompletionOrder.FirstFails:
                first.Response.SetException(new IOException("Late failure from A."));
                break;
            case CompletionOrder.FirstCancels:
                first.Response.SetCanceled();
                break;
            default:
                first.Response.SetResult(1);
                break;
        }
        await WaitForLaneReleaseAsync(a.Query);
        var completedWhenFirstDrained = result.IsCompleted;
        var pendingWhenFirstDrained = handle.InFlightRequestCount;
        if (order != CompletionOrder.ReplacementFinishesFirst) {
            replacement.Response.SetResult(2);
        }

        await WaitForLaneReleaseAsync(b.Query);
        Assert.Equal(2, await result.WaitAsync(Guard));
        Assert.Equal(order == CompletionOrder.ReplacementFinishesFirst, completedWhenFirstDrained);
        Assert.Equal(order == CompletionOrder.ReplacementFinishesFirst ? 0 : 1, pendingWhenFirstDrained);
        Assert.Equal(0, handle.InFlightRequestCount);
    }

    [Fact]
    public async Task Abandoned_relay_body_is_disposed_without_removing_a_replacement_of_another_type() {
        await using var handle = CreateHandle();
        using var first = new HeldResponse<ProviderInferenceRelayTransportResponse>();
        using var replacement = new HeldResponse<int>();
        var request = Request("model-a");
        await CancelAfterSendAsync(handle, request, first);
        var result = handle.DispatchAsync(request, replacement.SendAsync);
        Assert.False(replacement.Started.IsCompleted);

        var transport = new TransportLifetime();
        using var body = new ProviderInferenceRelayTransportResponse(new HttpResponseMessage(), transport);
        first.Response.SetResult(body);
        await replacement.Started.WaitAsync(Guard);
        var disposalsBeforeReplacement = transport.Disposals;
        var pendingBeforeReplacement = handle.InFlightRequestCount;
        replacement.Response.SetResult(2);
        await WaitForLaneReleaseAsync(request.Query);
        Assert.Equal(1, disposalsBeforeReplacement);
        Assert.Equal(1, pendingBeforeReplacement);
        Assert.Equal(2, await result.WaitAsync(Guard));
        Assert.Equal(0, handle.InFlightRequestCount);
    }

    [Fact]
    public async Task Delivered_relay_body_owns_the_lane_until_disposed() {
        await using var handle = CreateHandle();
        var request = Request("model-a");
        var transport = new TransportLifetime();
        using var body = await handle.DispatchAsync(request, (_, _) =>
            Task.FromResult(new ProviderInferenceRelayTransportResponse(new HttpResponseMessage(), transport)));
        Assert.Equal(0, transport.Disposals);
        var next = lanes.EnterAsync(request.Query).AsTask();
        var enteredBeforeDispose = next.IsCompleted;
        body.Dispose();
        await using var lease = await next.WaitAsync(Guard);
        Assert.False(enteredBeforeDispose);
        Assert.Equal(1, transport.Disposals);
        Assert.Equal(0, handle.InFlightRequestCount);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Delivered_body_observes_caller_or_runtime_cancellation_but_keeps_capacity_until_closed(bool stopRuntime) {
        await using var handle = CreateHandle();
        using var caller = new CancellationTokenSource();
        using var first = new HeldResponse<ProviderInferenceRelayTransportResponse>();
        var request = Request("model-a");
        var dispatch = handle.DispatchAsync(request, first.SendAsync, caller.Token);
        var context = await first.Started.WaitAsync(Guard);
        var transport = new TransportLifetime();
        first.Response.SetResult(new(new HttpResponseMessage(), transport));
        await using var body = await dispatch.WaitAsync(Guard);
        Assert.Equal(context.AttemptId, body.AttemptId);
        Assert.Equal(context.TransferId, body.TransferId);
        Assert.False(body.DispatchCancellation.IsCancellationRequested);
        handle.Retire();
        Assert.False(body.DispatchCancellation.IsCancellationRequested);
        if (stopRuntime) {
            await handle.DisposeAsync().AsTask().WaitAsync(Guard);
        } else {
            await caller.CancelAsync();
        }

        Assert.True(body.DispatchCancellation.IsCancellationRequested);
        Assert.Equal(stopRuntime, body.IsRuntimeStopping);
        Assert.Equal(0, transport.Disposals);
        var next = lanes.EnterAsync(request.Query).AsTask();
        Assert.False(next.IsCompleted);
        await body.DisposeAsync();
        await using var lease = await next.WaitAsync(Guard);
        Assert.Equal(1, transport.Disposals);
    }

    [Fact]
    public async Task Shutdown_signals_all_retired_generations_without_releasing_open_relay_bodies() {
        var descriptors = new ProviderProfileRuntimeDescriptorStore();
        descriptors.Upsert(provider);
        await using var pool = new ProviderRuntimePool(descriptors, new ProviderRuntimeHandleFactory(Drivers, lanes));
        var first = await pool.GetRequiredAsync(provider.Id);
        var firstRequest = Request("model-a");
        var firstTransport = new TransportLifetime();
        await using var firstBody = await first.DispatchAsync(firstRequest, (_, _) =>
            Task.FromResult(new ProviderInferenceRelayTransportResponse(new HttpResponseMessage(), firstTransport)));

        var changed = provider with { BaseUrl = "https://replacement.example.test/v1" };
        descriptors.Upsert(changed);
        var second = await pool.GetRequiredAsync(provider.Id);
        Assert.NotSame(first, second);
        Assert.True(first.IsDisposed);
        var secondRequest = new ProviderRuntimeDispatchRequest<int>(new(changed, AgentProviderCapabilityKind.ChatCompletion,
            AgentProviderOperationKind.CompleteChat, "model-b"), 0);
        var secondTransport = new TransportLifetime();
        await using var secondBody = await second.DispatchAsync(secondRequest, (_, _) =>
            Task.FromResult(new ProviderInferenceRelayTransportResponse(new HttpResponseMessage(), secondTransport)));
        await pool.InvalidateAsync(provider.Id, ProviderRuntimeInvalidationReason.ProfileSaved);
        Assert.False(firstBody.DispatchCancellation.IsCancellationRequested);
        Assert.False(secondBody.DispatchCancellation.IsCancellationRequested);
        Assert.Equal(0, first.InFlightRequestCount);
        Assert.Equal(0, second.InFlightRequestCount);

        await pool.DisposeAsync().AsTask().WaitAsync(Guard);
        Assert.True(firstBody.IsRuntimeStopping);
        Assert.True(secondBody.IsRuntimeStopping);
        Assert.True(firstBody.DispatchCancellation.IsCancellationRequested);
        Assert.True(secondBody.DispatchCancellation.IsCancellationRequested);
        Assert.False(first.WhenRetiredAndDrained.IsCompleted);
        Assert.False(second.WhenRetiredAndDrained.IsCompleted);
        var queued = lanes.EnterAsync(firstRequest.Query).AsTask();
        Assert.False(queued.IsCompleted);
        await firstBody.DisposeAsync();
        await first.WhenRetiredAndDrained.WaitAsync(Guard);
        await using var next = await queued.WaitAsync(Guard);
        Assert.Equal(1, firstTransport.Disposals);
        Assert.Equal(0, secondTransport.Disposals);
        Assert.False(second.WhenRetiredAndDrained.IsCompleted);
        await secondBody.DisposeAsync();
        await second.WhenRetiredAndDrained.WaitAsync(Guard);
        Assert.Equal(1, secondTransport.Disposals);
    }

    [Fact]
    public async Task Revocation_cancels_retired_generation_without_stopping_an_unrelated_profile() {
        var other = provider with { Id = Guid.NewGuid() };
        var descriptors = new ProviderProfileRuntimeDescriptorStore();
        descriptors.Upsert(provider);
        descriptors.Upsert(other);
        await using var pool = new ProviderRuntimePool(descriptors, new ProviderRuntimeHandleFactory(Drivers, lanes));
        var first = await pool.GetRequiredAsync(provider.Id);
        var neighbor = await pool.GetRequiredAsync(other.Id);
        await using var body = await first.DispatchAsync(Request("model-a"), (_, _) =>
            Task.FromResult(new ProviderInferenceRelayTransportResponse(new HttpResponseMessage(), new TransportLifetime())));
        await pool.InvalidateAsync(provider.Id, ProviderRuntimeInvalidationReason.ConfigSchemaChanged);
        Assert.False(body.DispatchCancellation.IsCancellationRequested);
        await pool.InvalidateAsync(provider.Id, ProviderRuntimeInvalidationReason.SecretChanged);
        Assert.True(body.IsRuntimeStopping);
        Assert.True(body.DispatchCancellation.IsCancellationRequested);
        Assert.Same(neighbor, await pool.GetRequiredAsync(other.Id));
        Assert.False(neighbor.IsDisposed);
    }

    [Fact]
    public async Task Concurrent_relay_disposal_shares_one_asynchronous_release_without_blocking_the_caller() {
        var gate = new DelayedReleaseGate();
        await using var handle = new ProviderRuntimeHandle(ProviderRuntimeDescriptor.FromProfile(provider), Drivers, gate);
        var transport = new TransportLifetime();
        var body = await handle.DispatchAsync(Request("model-a"), (_, _) =>
            Task.FromResult(new ProviderInferenceRelayTransportResponse(new HttpResponseMessage(), transport)));
        try {
            await Task.Run(body.Dispose).WaitAsync(Guard);
            Assert.Equal(1, transport.Disposals);
            Assert.Equal(1, gate.Releases);
            Assert.False(body.DisposeAsync().IsCompleted);
        } finally {
            gate.Release.TrySetResult();
            await body.DisposeAsync().AsTask().WaitAsync(Guard);
        }
        Assert.Equal(1, gate.Releases);
    }

    [Fact]
    public async Task Failing_response_disposal_still_releases_the_transport_and_lane_once() {
        await using var handle = CreateHandle();
        var transport = new TransportLifetime();
        var request = Request("model-a");
        var body = await handle.DispatchAsync(request, (_, _) =>
            Task.FromResult(new ProviderInferenceRelayTransportResponse(new FailingResponse(), transport)));
        await Assert.ThrowsAsync<IOException>(() => body.DisposeAsync().AsTask());
        await Assert.ThrowsAsync<IOException>(() => body.DisposeAsync().AsTask());
        Assert.Equal(1, transport.Disposals);
        await WaitForLaneReleaseAsync(request.Query);
    }

    [Fact]
    public async Task Abandoned_sse_waits_for_the_active_read_and_does_not_forward_a_late_frame() {
        await using var handle = CreateHandle();
        using var lifetime = new CancellationTokenSource();
        var request = Request("model-a");
        var transport = new TransportLifetime();
        using var input = new HeldRead();
        var response = new HttpResponseMessage { Content = new StreamContent(input) };
        var body = await handle.DispatchAsync(request, (_, _) =>
            Task.FromResult(new ProviderInferenceRelayTransportResponse(response, transport)), lifetime.Token);
        var model = SharedProviderRoutingModelIdCodec.Create(new(provider.Id), request.Query.Model);
        await using var relay = new SharedProviderSseRelayStream(body, input, lifetime, default,
            SharedProviderRelayOperation.ChatCompletions, model, Guard, new());
        await using var frames = relay.ReadFramesAsync().GetAsyncEnumerator();
        var reading = frames.MoveNextAsync().AsTask();
        await input.Started.Task.WaitAsync(Guard);
        var close = relay.DisposeAsync().AsTask();
        try {
            await input.Cancelled.Task.WaitAsync(Guard);
            Assert.False(close.IsCompleted);
            Assert.Equal(0, transport.Disposals);
        } finally {
            input.Release.TrySetResult();
        }
        Assert.False(await reading.WaitAsync(Guard));
        await close.WaitAsync(Guard);
        Assert.Equal(SharedProviderFailureCategory.Cancelled, (await relay.Completion).Failure?.Category);
        Assert.Equal(1, transport.Disposals);
        await WaitForLaneReleaseAsync(request.Query);
    }

    private ProviderRuntimeHandle CreateHandle() => new(ProviderRuntimeDescriptor.FromProfile(provider), Drivers, lanes);

    private ProviderRuntimeDispatchRequest<int> Request(string model) => new(
        new(provider, AgentProviderCapabilityKind.ChatCompletion, AgentProviderOperationKind.CompleteChat, model),
        0, correlationId);

    private static async Task CancelAfterSendAsync<T>(ProviderRuntimeHandle handle, ProviderRuntimeDispatchRequest<int> request,
        HeldResponse<T> first) {
        using var cancellation = new CancellationTokenSource();
        var result = handle.DispatchAsync(request, first.SendAsync, cancellation.Token);
        await first.Started.WaitAsync(Guard);
        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => result.WaitAsync(Guard));
    }

    private async Task WaitForLaneReleaseAsync(ProviderDispatchQuery query) {
        await using var lease = await lanes.EnterAsync(query).AsTask().WaitAsync(Guard);
    }

    private sealed class HeldResponse<T> : IDisposable {
        private readonly TaskCompletionSource<ProviderRuntimeDispatchContext<int>> started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<ProviderRuntimeDispatchContext<int>> Started => started.Task;
        public TaskCompletionSource<T> Response { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<T> SendAsync(ProviderRuntimeDispatchContext<int> context, CancellationToken cancellationToken) {
            started.SetResult(context);
            return Response.Task;
        }

        public void Dispose() => Response.TrySetCanceled();
    }

    private sealed class TransportLifetime : IDisposable {
        private int disposals;
        public int Disposals => Volatile.Read(ref disposals);

        public void Dispose() => Interlocked.Increment(ref disposals);
    }

    private sealed class DelayedReleaseGate : IProviderDispatchLaneGate, IAsyncDisposable {
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Releases { get; private set; }

        public ValueTask<IAsyncDisposable> EnterAsync(ProviderDispatchQuery query, string? subdriverKind = null,
            CancellationToken cancellationToken = default) => ValueTask.FromResult<IAsyncDisposable>(this);

        public ValueTask DisposeAsync() {
            Releases++;
            return new(Release.Task);
        }
    }

    private sealed class FailingResponse : HttpResponseMessage {
        protected override void Dispose(bool disposing) {
            base.Dispose(disposing);
            if (disposing) {
                throw new IOException("Response cleanup failed.");
            }
        }
    }

    private sealed class HeldRead() : MemoryStream("data: [DONE]\n\n"u8.ToArray()) {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Cancelled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) {
            using var registration = cancellationToken.Register(() => Cancelled.TrySetResult());
            Started.TrySetResult();
            await Release.Task.WaitAsync(Guard);
            return await base.ReadAsync(buffer, CancellationToken.None);
        }
    }
}
