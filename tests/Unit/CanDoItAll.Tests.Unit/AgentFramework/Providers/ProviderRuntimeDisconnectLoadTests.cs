using System.Collections.Concurrent;
using System.Text.Json;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Application;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Common;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Operations;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Ports;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Runtime;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Providers;
using CanDoItAll.SharedProviders.Abstractions;
using CanDoItAll.SharedProviders.Http;
using CanDoItAll.Tests.Unit.LlmChats;
using Xunit.Abstractions;

namespace CanDoItAll.Tests.Unit.AgentFramework.Providers;

public sealed class ProviderRuntimeDisconnectLoadTests(ITestOutputHelper output) {
    private static readonly TimeSpan Guard = TimeSpan.FromSeconds(10);
    private readonly AgentProviderDriverRegistry drivers = new([new ProviderHistoryTestDriver()]);
    private readonly ProviderProfile provider = ProviderHistoryTestDriver.Provider();
    private readonly ConcurrentQueue<ProviderRuntimeDispatchContext<Guid>> transfers = new();

    [Fact]
    public async Task L09_one_thousand_operations_keep_late_responses_partial_streams_and_followers_isolated() {
        var lanes = new ProviderDispatchLaneGate(drivers);
        await using var runtime = new ProviderRuntimeHandle(ProviderRuntimeDescriptor.FromProfile(provider), drivers, lanes);
        var submitted = new HashSet<Guid>();
        var queued = new HashSet<Guid>();
        var partial = new HashSet<Guid>();
        var late = new HashSet<Guid>();
        var resumed = new HashSet<Guid>();
        var completed = new HashSet<Guid>();
        for (var wave = 0; wave < 200; wave++) {
            using var beforeSend = new CancellationTokenSource();
            using var afterSend = new CancellationTokenSource();
            using var afterDelta = new CancellationTokenSource();
            using var owner = new CancellationTokenSource();
            var normal = Start(runtime, "normal");
            var observed = Start(runtime, "observed", owner.Token);
            var stream = Start(runtime, "stream", afterDelta.Token);
            var accepted = Start(runtime, "accepted", afterSend.Token);
            var waiting = Start(runtime, "normal", beforeSend.Token);
            submitted.UnionWith([normal.Id, observed.Id, stream.Id, accepted.Id, waiting.Id]);
            Assert.Equal(4, lanes.GetSnapshot().Active);
            Assert.Equal(1, lanes.GetSnapshot().Waiting);
            await beforeSend.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting.Result.WaitAsync(Guard));
            queued.Add(waiting.Id);

            var sent = await accepted.Sent.Task.WaitAsync(Guard);
            await afterSend.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => accepted.Result.WaitAsync(Guard));
            Assert.Equal(4, lanes.GetSnapshot().Active);
            await AssertPartialAsync(stream, afterDelta);
            partial.Add(stream.Id);

            var abandoned = accepted.Respond();
            await accepted.Closed.Task.WaitAsync(Guard);
            await abandoned.DisposeAsync();
            Assert.Equal(sent.AttemptId, abandoned.AttemptId);
            Assert.Equal(sent.TransferId, abandoned.TransferId);
            Assert.True(abandoned.DispatchCancellation.IsCancellationRequested);
            late.Add(sent.CorrelationId);
            Assert.False(normal.Result.IsCompleted);
            Assert.False(observed.Result.IsCompleted);
            Assert.Equal(2, lanes.GetSnapshot().Active);
            await AssertFollowerReplayAsync(observed);
            resumed.Add(observed.Id);
            Assert.False(owner.IsCancellationRequested);
            await AssertDeliveredAsync(normal);
            completed.Add(normal.Id);
            Assert.Equal(0, runtime.InFlightRequestCount);
            Assert.Equal(0, lanes.GetSnapshot().Resources);
        }

        var actual = transfers.Select(item => item.CorrelationId).ToHashSet();
        Assert.Equal(1000, submitted.Count);
        Assert.Equal(200, queued.Count);
        Assert.Equal(200, partial.Count);
        Assert.Equal(200, late.Count);
        Assert.Equal(200, resumed.Count);
        Assert.Equal(200, completed.Count);
        Assert.True(actual.SetEquals(submitted.Except(queued)));
        Assert.True(actual.SetEquals([.. partial, .. late, .. resumed, .. completed]));
        AssertTransfers(800);
        Assert.Equal(new ProviderDispatchSnapshot(0, 0, 0, 5, 1000, 0, 200, 800), lanes.GetSnapshot());
        output.WriteLine($"L09 submitted={submitted.Count} queuedCancelled={queued.Count} late={late.Count} " +
            $"partial={partial.Count} followerResumes={resumed.Count} completedNeighbors={completed.Count} transfers={transfers.Count}");
    }

    [Fact]
    public async Task L09_overload_removes_refusals_and_queued_cancellations_from_expected_transfers() {
        var lanes = new ProviderDispatchLaneGate(drivers);
        await using var runtime = new ProviderRuntimeHandle(ProviderRuntimeDescriptor.FromProfile(provider), drivers, lanes);
        using var cancel = new CancellationTokenSource();
        var wave = Enumerable.Range(0, 20).Select(index =>
            Start(runtime, "normal", index is 1 or 2 ? cancel.Token : default)).ToArray();
        Assert.Equal(new ProviderDispatchSnapshot(1, 15, 1, 16, 16, 4, 0, 0), lanes.GetSnapshot());
        foreach (var rejected in wave.Skip(16)) {
            await Assert.ThrowsAsync<ProviderDispatchCapacityException>(() => rejected.Result.WaitAsync(Guard));
        }
        await cancel.CancelAsync();
        foreach (var cancelled in wave.Skip(1).Take(2)) {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled.Result.WaitAsync(Guard));
        }
        var admitted = wave.Take(16).Where((_, index) => index is not (1 or 2)).ToArray();
        foreach (var call in admitted) {
            await AssertDeliveredAsync(call);
        }
        var counts = lanes.GetSnapshot();
        var expected = wave.Length - counts.Refused - counts.CancelledWhileWaiting;
        Assert.Equal(14, expected);
        Assert.Equal(admitted.Select(call => call.Id), transfers.Select(item => item.CorrelationId));
        AssertTransfers(expected);
        Assert.Equal(new ProviderDispatchSnapshot(0, 0, 0, 16, 16, 4, 2, 14), counts);
        Assert.Equal(0, runtime.InFlightRequestCount);
        output.WriteLine($"L09 submitted={wave.Length} refused={counts.Refused} queuedCancelled={counts.CancelledWhileWaiting} transfers={transfers.Count}");
    }

    private Exchange Start(ProviderRuntimeHandle runtime, string model, CancellationToken token = default) {
        var id = Guid.NewGuid();
        var request = new ProviderRuntimeDispatchRequest<Guid>(
            new(provider, AgentProviderCapabilityKind.ChatCompletion, AgentProviderOperationKind.CompleteChat, model), id, id);
        return new(runtime, request, transfers, token);
    }

    private void AssertTransfers(long expected) {
        Assert.Equal(expected, transfers.Count);
        Assert.Equal(expected, transfers.Select(item => item.AttemptId).Distinct().LongCount());
        Assert.Equal(expected, transfers.Select(item => item.TransferId).Distinct().LongCount());
        Assert.All(transfers, item => Assert.Equal(item.Payload, item.CorrelationId));
    }

    private async Task AssertPartialAsync(Exchange stream, CancellationTokenSource caller) {
        var delta = JsonSerializer.Serialize(new { choices = new[] { new { delta = new { content = stream.Id } } } });
        stream.Respond($"data: {delta}\n\ndata: {delta}\n\ndata: [DONE]\n\n");
        await using var body = await stream.Result.WaitAsync(Guard);
        var source = await body.Response.Content.ReadAsStreamAsync();
        var model = SharedProviderRoutingModelIdCodec.Create(new(provider.Id), stream.Request.Query.Model);
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(caller.Token);
        await using var relay = new SharedProviderSseRelayStream(body, source, lifetime, caller.Token,
            SharedProviderRelayOperation.ChatCompletions, model, Guard, new());
        await using var frames = relay.ReadFramesAsync().GetAsyncEnumerator();
        Assert.True(await frames.MoveNextAsync());
        Assert.Contains(stream.Id.ToString("D"), frames.Current.Data);
        await caller.CancelAsync();
        Assert.False(await frames.MoveNextAsync());
        Assert.Equal(SharedProviderFailureCategory.Cancelled, (await relay.Completion.WaitAsync(Guard)).Failure?.Category);
        Assert.True(stream.Closed.Task.IsCompletedSuccessfully);
    }

    private static async Task<string> AssertDeliveredAsync(Exchange call) {
        var sent = await call.Sent.Task.WaitAsync(Guard);
        call.Respond();
        await using var body = await call.Result.WaitAsync(Guard);
        Assert.Equal(sent.AttemptId, body.AttemptId);
        Assert.Equal(sent.TransferId, body.TransferId);
        Assert.False(body.DispatchCancellation.IsCancellationRequested);
        var content = await body.Response.Content.ReadAsStringAsync();
        Assert.Equal(call.Id.ToString("D"), content);
        return content;
    }

    private static async Task AssertFollowerReplayAsync(Exchange call) {
        var id = new LlmChatOperationId(call.Id);
        var now = TimeProvider.System.GetUtcNow();
        var owner = new LlmChatExecutionLeaseIdentity(id, LlmChatExecutionOwnerId.New(), 1);
        var operation = new LlmChatOperation(id, LlmChatConversationId.New(), LlmChatOperationKind.SendTurn,
            new LlmChatRequestFingerprint(new string('a', 64)), 0, LlmChatOperationStatus.Running, now, 0) {
            ExecutionOwnerId = owner.OwnerId, ExecutionEpoch = owner.Epoch, ClaimedAtUtc = now, LeaseExpiresAtUtc = now.AddMinutes(1)
        };
        var operations = new InMemoryLlmChatOperationRepository();
        operations.Seed(operation);
        var scope = new LlmChatOperationScopeAccessor();
        var options = new LlmChatStreamingOptions();
        var journal = new LlmChatOperationEventJournal(operations, new InMemoryLlmChatOperationEventRepository(operations),
            new InlineLlmChatUnitOfWork(), new LlmChatOperationEventSignal(TimeProvider.System), scope, options, TimeProvider.System);
        await using var worker = new MutableLlmChatRuntimeLease();
        using var execution = scope.Push(new(id, worker.Identity) { ExecutionLease = owner });
        var first = await journal.AppendStateChangedAsync(operation);
        await using var follower = await OpenAsync(new());
        var reader = new MutableLlmChatRuntimeLease();
        await using (var leaving = await OpenAsync(reader)) {
            var initial = await leaving.ReadAsync(0, 1, Guard);
            Assert.Equal(first, Assert.Single(initial.Events));
        }
        Assert.Equal(1, reader.DisposeCount);
        Assert.Equal(0, worker.DisposeCount);
        Assert.False(call.Result.IsCompleted);
        var pending = follower.ReadAsync(first.Sequence, 1, Guard).AsTask();
        Assert.False(pending.IsCompleted);
        var text = await AssertDeliveredAsync(call);
        var delta = await journal.AppendTextDeltaAsync(id, 1, text, TimeProvider.System.GetUtcNow());
        var continued = await pending.WaitAsync(Guard);
        Assert.Equal(delta, Assert.Single(continued.Events));
        Assert.Equal(0, continued.Operation.CancellationGeneration);
        Assert.Equal(owner.OwnerId, continued.Operation.ExecutionOwnerId);
        var stale = new MutableLlmChatRuntimeLease { IsCurrent = false };
        var denied = await Factory(stale).OpenAsync(id);
        Assert.True(denied.IsFailure);
        Assert.Equal(1, stale.DisposeCount);
        await using var resumed = await OpenAsync(new());
        var replay = await resumed.ReadAsync(first.Sequence, 1, Guard);
        Assert.Equal(delta, Assert.Single(replay.Events));
        Assert.Equal(call.Id.ToString("D"), Assert.IsType<LlmChatOperationTextDeltaEvent>(delta).Text);

        LlmChatOperationEventStreamSessionFactory Factory(MutableLlmChatRuntimeLease lease) =>
            new(new TestLlmChatRuntimeLeaseFactory(lease), scope, journal, options);

        async Task<LlmChatOperationEventStreamSession> OpenAsync(MutableLlmChatRuntimeLease lease) {
            var opened = await Factory(lease).OpenAsync(id);
            Assert.True(opened.IsSuccess);
            return opened.Value!;
        }
    }

    private sealed class Exchange : IDisposable {
        private readonly TaskCompletionSource<ProviderInferenceRelayTransportResponse> reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<ProviderRuntimeDispatchContext<Guid>> Sent { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Closed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public ProviderRuntimeDispatchRequest<Guid> Request { get; }
        public Guid Id => Request.Payload;
        public Task<ProviderInferenceRelayTransportResponse> Result { get; }

        public Exchange(ProviderRuntimeHandle runtime, ProviderRuntimeDispatchRequest<Guid> request,
            ConcurrentQueue<ProviderRuntimeDispatchContext<Guid>> transfers, CancellationToken token) {
            Request = request;
            Result = runtime.DispatchAsync(request, (context, _) => {
                transfers.Enqueue(context);
                Sent.SetResult(context);
                return reply.Task.WaitAsync(Guard);
            }, token);
        }

        public ProviderInferenceRelayTransportResponse Respond(string? content = null) {
            var response = new ProviderInferenceRelayTransportResponse(
                new HttpResponseMessage { Content = new StringContent(content ?? Id.ToString("D")) }, this);
            reply.SetResult(response);
            return response;
        }

        public void Dispose() => Closed.TrySetResult();
    }
}
