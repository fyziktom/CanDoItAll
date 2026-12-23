using System.Collections.Concurrent;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.ProviderPipelines;

namespace CanDoItAll.Tests.Unit.AgentFramework.Providers.Pipelines;

public sealed class InferenceTransferTraceTests {
    private static readonly ProviderDispatchKey Key = new(Guid.NewGuid(), ProviderKind.Ollama,
        AgentProviderCapabilityKind.ChatCompletion, AgentProviderOperationKind.CompleteChat, "chat", "test-model");

    [Fact]
    public async Task ReadyItemsReachOnePhysicalBatchBeforeSlowInspection() {
        await using var hub = new ProviderLocalBatchDispatcherHub<string, string>();
        var trace = new ConcurrentQueue<(Guid Id, string Body)[]>();
        var policy = new ProviderBatchPolicy(Key, ProviderDispatchLimits.Batched(2, 1, 16,
            TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(20)));
        var items = new[] { "A", "B", "C" }.Select(body => new ProviderBatchEnvelope<string>(Key, body, Guid.NewGuid())).ToArray();
        var inspections = items.Select(_ => new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously)).ToArray();

        Task<IReadOnlyList<ProviderBatchItemResult<string>>> SendAsync(
            IReadOnlyList<ProviderBatchExecutionItem<string>> batch, CancellationToken token) {
            token.ThrowIfCancellationRequested();
            trace.Enqueue(batch.Select(item => (item.CorrelationId, item.Payload)).ToArray());
            return Task.FromResult<IReadOnlyList<ProviderBatchItemResult<string>>>(batch.Reverse()
                .Select(item => ProviderBatchItemResult<string>.Succeeded(item.CorrelationId, item.Payload + "!")).ToArray());
        }

        async Task<string?> RunAsync(int index) {
            if (!await inspections[index].Task) {
                return null;
            }
            return await hub.DispatchAsync(items[index], policy, SendAsync);
        }

        var pending = Enumerable.Range(0, items.Length).Select(RunAsync).ToArray();
        inspections[0].SetResult(true);
        inspections[2].SetResult(true);
        var answers = await Task.WhenAll(pending[0], pending[2]).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("A!", answers[0]);
        Assert.Equal("C!", answers[1]);
        Assert.False(pending[1].IsCompleted);
        inspections[1].SetResult(false);
        Assert.Null(await pending[1]);
        var expected = new[] { 0, 2 }.Select(i => (items[i].CorrelationId!.Value, items[i].Payload)).ToArray();
        Assert.True(Matches(expected, Assert.Single(trace)));
    }

    [Fact]
    public async Task The_first_callers_executor_and_ambient_identity_are_not_inherited() {
        var owner = new AsyncLocal<string?>();
        var policy = new ProviderBatchPolicy(Key, ProviderDispatchLimits.Batched(2, 1, 4, TimeSpan.Zero, TimeSpan.FromSeconds(5)));
        await using var hub = new ProviderLocalBatchDispatcherHub<int, string>();
        async Task<string> RunAsync(string identity) {
            owner.Value = identity;
            return await hub.DispatchAsync(new(Key, 1), policy, (batch, _) => {
                Assert.Null(owner.Value);
                return Task.FromResult<IReadOnlyList<ProviderBatchItemResult<string>>>(
                    [ProviderBatchItemResult<string>.Succeeded(Assert.Single(batch).CorrelationId, identity)]);
            });
        }
        Assert.Equal("first", await RunAsync("first"));
        Assert.Equal("second", await RunAsync("second"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Unrequested_result_is_rejected_before_any_consumer_can_receive_a_response(bool batched) {
        var limits = batched ? ProviderDispatchLimits.Batched(2, 1, 4, TimeSpan.Zero, TimeSpan.FromSeconds(5))
            : ProviderDispatchLimits.Unbatched();
        await using var hub = new ProviderLocalBatchDispatcherHub<int, int>();
        await Assert.ThrowsAsync<InvalidOperationException>(() => hub.DispatchAsync(new(Key, 1), new(Key, limits), (batch, _) =>
            Task.FromResult<IReadOnlyList<ProviderBatchItemResult<int>>>([
                ProviderBatchItemResult<int>.Succeeded(Assert.Single(batch).CorrelationId, 1),
                ProviderBatchItemResult<int>.Succeeded(Guid.NewGuid(), 2)
            ])));
    }

    [Fact]
    public async Task Shutdown_cancels_full_queue_and_awaits_the_physical_transfer_after_reader_disconnect() {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var reader = new CancellationTokenSource();
        var policy = new ProviderBatchPolicy(Key, ProviderDispatchLimits.Batched(2, 1, 2, TimeSpan.Zero, TimeSpan.FromSeconds(10)),
            ProviderBatchQueueFullBehavior.Wait);
        await using var dispatcher = new ProviderLocalBatchDispatcher<int, int>(policy, async (items, _) => {
            started.TrySetResult();
            await finish.Task;
            return items.Select(i => ProviderBatchItemResult<int>.Succeeded(i.CorrelationId, i.Payload)).ToArray();
        });
        var first = dispatcher.EnqueueAsync(new(Key, 1), reader.Token);
        try {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(3));
            await reader.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
            var queued = dispatcher.EnqueueAsync(new(Key, 2));
            var waiting = dispatcher.EnqueueAsync(new(Key, 3));
            var draining = dispatcher.DisposeAsync().AsTask();
            Assert.False(draining.IsCompleted);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => queued.WaitAsync(TimeSpan.FromSeconds(2)));
            await Assert.ThrowsAsync<ObjectDisposedException>(() => waiting.WaitAsync(TimeSpan.FromSeconds(2)));
            finish.SetResult();
            await draining.WaitAsync(TimeSpan.FromSeconds(2));
        } finally {
            finish.TrySetResult();
        }
    }

    [Fact]
    public void TransportTraceDetectsExtraSend() {
        var a = (Guid.NewGuid(), "A");
        var c = (Guid.NewGuid(), "C");
        (Guid, string)[] expected = [a, c];
        Assert.True(Matches(expected, [c, a]));
        Assert.False(Matches(expected, [a]));
        Assert.False(Matches(expected, [a, c, c]));
        Assert.False(Matches(expected, [a, a]));
        Assert.False(Matches(expected, [(a.Item1, "C"), (c.Item1, "A")]));
        Assert.False(Matches(expected, [a, (Guid.NewGuid(), "B")]));
    }

    private static bool Matches((Guid Id, string Body)[] expected, (Guid Id, string Body)[] observed) =>
        expected.Length == observed.Length && expected.OrderBy(row => row.Id).SequenceEqual(observed.OrderBy(row => row.Id));
}
