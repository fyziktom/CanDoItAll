using CanDoItAll.AgentFramework.Models;

namespace CanDoItAll.AgentFramework.ProviderPipelines;

public sealed class ProviderLocalBatchDispatcherHub<TPayload, TResult>(TimeProvider? clock = null, int maximumKeys = 64) : IAsyncDisposable {
    private readonly Lock gate = new();
    private readonly int keyLimit = maximumKeys > 0 ? maximumKeys : throw new ArgumentOutOfRangeException(nameof(maximumKeys));
    private readonly List<Task> retiring = [];
    private readonly Dictionary<ProviderDispatchKey, ProviderLocalBatchDispatcher<TPayload, TResult>> dispatchers = [];
    private Task? shutdown;

    public int DispatcherCount {
        get {
            lock (gate) {
                return dispatchers.Count;
            }
        }
    }

    public Task<TResult> DispatchAsync(ProviderBatchEnvelope<TPayload> envelope, ProviderBatchPolicy policy,
        Func<IReadOnlyList<ProviderBatchExecutionItem<TPayload>>, CancellationToken, Task<IReadOnlyList<ProviderBatchItemResult<TResult>>>> executeBatchAsync,
        CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(envelope);
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(executeBatchAsync);
        cancellationToken.ThrowIfCancellationRequested();
        if (envelope.DispatchKey != policy.DispatchKey) {
            throw new InvalidOperationException("Batch envelope key must match the policy dispatch key.");
        }
        lock (gate) {
            ObjectDisposedException.ThrowIf(shutdown is not null, this);
            if (policy.Limits.SupportsBatching) {
                if (!dispatchers.TryGetValue(policy.DispatchKey, out var dispatcher)) {
                    if (dispatchers.Count == keyLimit) {
                        var idle = dispatchers.Values.FirstOrDefault(d => d.IsIdle);
                        retiring.RemoveAll(task => task.IsCompletedSuccessfully);
                        if (idle is null || retiring.Count >= keyLimit) {
                            throw new ProviderBatchQueueCapacityExceededException(policy.DispatchKey, keyLimit);
                        }
                        dispatchers.Remove(idle.Policy.DispatchKey);
                        retiring.Add(idle.DisposeAsync().AsTask());
                    }
                    dispatcher = new(policy, clock ?? TimeProvider.System);
                    dispatchers.Add(policy.DispatchKey, dispatcher);
                } else if (policy != dispatcher.Policy) {
                    throw new InvalidOperationException("The dispatch policy changed without a new dispatch key.");
                }
                return dispatcher.EnqueueAsync(envelope, executeBatchAsync, cancellationToken);
            }
        }
        return DirectAsync(envelope, executeBatchAsync, cancellationToken);
    }

    public ValueTask DisposeAsync() {
        lock (gate) {
            shutdown ??= Task.WhenAll(dispatchers.Values.Select(d => d.DisposeAsync().AsTask()).Concat(retiring));
            dispatchers.Clear();
            retiring.Clear();
            return new(shutdown);
        }
    }

    private static async Task<TResult> DirectAsync(ProviderBatchEnvelope<TPayload> envelope,
        Func<IReadOnlyList<ProviderBatchExecutionItem<TPayload>>, CancellationToken, Task<IReadOnlyList<ProviderBatchItemResult<TResult>>>> execute,
        CancellationToken token) {
        var item = CreateItem(envelope);
        var results = await execute([item], token).ConfigureAwait(false);
        if (results is not [var result] || result.CorrelationId != item.CorrelationId) {
            throw new InvalidOperationException("Expected exactly one response matching the request.");
        }
        return result.Success ? result.Result! : throw result.Exception ?? new InvalidOperationException("Batch item failed.");
    }

    internal static ProviderBatchExecutionItem<TPayload> CreateItem(ProviderBatchEnvelope<TPayload> envelope) =>
        new(envelope.CorrelationId is { } id && id != Guid.Empty ? id : Guid.NewGuid(), envelope.DispatchKey, envelope.Payload);
}

public sealed class ProviderLocalBatchDispatcher<TPayload, TResult> : IAsyncDisposable {
    private readonly Lock gate = new();
    private readonly TimeProvider clock;
    private readonly CancellationTokenSource stopping = new();
    private readonly Dictionary<Guid, Entry> pending = [];
    private readonly List<Entry> ready = [];
    private readonly Task[] workers;
    private readonly Func<IReadOnlyList<ProviderBatchExecutionItem<TPayload>>, CancellationToken, Task<IReadOnlyList<ProviderBatchItemResult<TResult>>>>? executor;
    private TaskCompletionSource changed = NewSignal();
    private Task? shutdown;
    private int waiting;

    public ProviderLocalBatchDispatcher(ProviderBatchPolicy policy,
        Func<IReadOnlyList<ProviderBatchExecutionItem<TPayload>>, CancellationToken, Task<IReadOnlyList<ProviderBatchItemResult<TResult>>>> executeBatchAsync)
        : this(ValidateExecutor(policy, executeBatchAsync), TimeProvider.System) {
        executor = executeBatchAsync;
    }

    private static ProviderBatchPolicy ValidateExecutor(ProviderBatchPolicy policy, Delegate execute) {
        ArgumentNullException.ThrowIfNull(execute);
        return policy;
    }

    internal ProviderLocalBatchDispatcher(ProviderBatchPolicy policy, TimeProvider clock) {
        ArgumentNullException.ThrowIfNull(policy);
        if (policy.Limits is not { SupportsBatching: true, MaxBatchSize: >= 2, MaxInFlightBatches: >= 1 } limits ||
            limits.MaxQueueDepth < limits.MaxBatchSize || limits.MaxQueueDelay < TimeSpan.Zero || limits.RequestTimeout <= TimeSpan.Zero) {
            throw new ArgumentException("Invalid batch limits.", nameof(policy));
        }
        Policy = policy;
        this.clock = clock;
        using var suppression = ExecutionContext.IsFlowSuppressed() ? default : ExecutionContext.SuppressFlow();
        workers = Enumerable.Range(0, Math.Min(limits.MaxInFlightBatches, limits.MaxQueueDepth))
            .Select(_ => Task.Run(RunAsync)).ToArray();
    }

    internal ProviderBatchPolicy Policy { get; }

    internal bool IsIdle {
        get {
            lock (gate) {
                return pending.Count == 0 && waiting == 0;
            }
        }
    }

    public Task<TResult> EnqueueAsync(ProviderBatchEnvelope<TPayload> envelope, CancellationToken cancellationToken = default) =>
        EnqueueAsync(envelope, executor ?? throw new InvalidOperationException("No executor was registered."), cancellationToken);

    internal async Task<TResult> EnqueueAsync(ProviderBatchEnvelope<TPayload> envelope,
        Func<IReadOnlyList<ProviderBatchExecutionItem<TPayload>>, CancellationToken, Task<IReadOnlyList<ProviderBatchItemResult<TResult>>>> execute,
        CancellationToken token) {
        ArgumentNullException.ThrowIfNull(envelope);
        if (envelope.DispatchKey != Policy.DispatchKey) {
            throw new InvalidOperationException("Batch envelope key does not match this dispatcher policy.");
        }
        var entry = new Entry(ProviderLocalBatchDispatcherHub<TPayload, TResult>.CreateItem(envelope), execute, clock.GetTimestamp(), token);
        var limits = Policy.Limits;
        while (true) {
            Task signal;
            lock (gate) {
                token.ThrowIfCancellationRequested();
                ObjectDisposedException.ThrowIf(shutdown is not null, this);
                if (pending.ContainsKey(entry.Item.CorrelationId)) {
                    throw new InvalidOperationException("Duplicate active batch correlation.");
                }
                if (pending.Count < limits.MaxQueueDepth) {
                    pending.Add(entry.Item.CorrelationId, entry);
                    ready.Add(entry);
                    Notify();
                    break;
                }
                if (Policy.QueueFullBehavior != ProviderBatchQueueFullBehavior.Wait || waiting >= limits.MaxQueueDepth) {
                    throw new ProviderBatchQueueCapacityExceededException(Policy.DispatchKey, limits.MaxQueueDepth);
                }
                waiting++;
                signal = changed.Task;
            }
            try {
                await signal.WaitAsync(Remaining(entry), clock, token).ConfigureAwait(false);
            } finally {
                lock (gate) {
                    waiting--;
                }
            }
        }
        try {
            return await entry.Completion.Task.WaitAsync(Remaining(entry), clock, token).ConfigureAwait(false);
        } finally {
            lock (gate) {
                if (ready.Remove(entry)) {
                    pending.Remove(entry.Item.CorrelationId);
                    Notify();
                }
            }
        }
    }

    public ValueTask DisposeAsync() {
        lock (gate) {
            shutdown ??= StopAsync();
            return new(shutdown);
        }
    }

    private async Task StopAsync() {
        foreach (var entry in pending.Values) {
            entry.Completion.TrySetCanceled();
        }
        ready.Clear();
        pending.Clear();
        Notify();
        await stopping.CancelAsync().ConfigureAwait(false);
        await Task.WhenAll(workers).ConfigureAwait(false);
        stopping.Dispose();
    }

    private async Task RunAsync() {
        while (true) {
            Task signal;
            List<Entry> batch;
            TimeSpan delay;
            lock (gate) {
                if (shutdown is not null || stopping.IsCancellationRequested) {
                    return;
                }
                batch = SelectBatch(out delay);
                signal = changed.Task;
            }
            if (batch.Count == 0) {
                try {
                    await signal.WaitAsync(delay, clock).ConfigureAwait(false);
                } catch (TimeoutException) {
                    continue;
                }
                continue;
            }
            await ExecuteAsync(batch).ConfigureAwait(false);
        }
    }

    private List<Entry> SelectBatch(out TimeSpan delay) {
        delay = Timeout.InfiniteTimeSpan;
        var limits = Policy.Limits;
        for (var index = ready.Count - 1; index >= 0; index--) {
            var entry = ready[index];
            if (!entry.Token.IsCancellationRequested && Remaining(entry) > TimeSpan.Zero) {
                continue;
            }
            ready.RemoveAt(index);
            pending.Remove(entry.Item.CorrelationId);
            if (entry.Token.IsCancellationRequested) {
                entry.Completion.TrySetCanceled(entry.Token);
            } else {
                entry.Completion.TrySetException(new TimeoutException("Batch request expired before dispatch."));
            }
            Notify();
        }
        if (ready.Count == 0) {
            return [];
        }
        var first = ready[0];
        var batch = ready.Where(entry => entry.Execute == first.Execute).Take(limits.MaxBatchSize).ToList();
        var window = limits.MaxQueueDelay - clock.GetElapsedTime(first.Arrived);
        if (batch.Count < limits.MaxBatchSize && window > TimeSpan.Zero) {
            delay = window;
            return [];
        }
        foreach (var entry in batch) {
            ready.Remove(entry);
        }
        return batch;
    }

    private async Task ExecuteAsync(List<Entry> batch) {
        Dictionary<Guid, ProviderBatchItemResult<TResult>>? mapped = null;
        Exception? batchFailure = null;
        try {
            var items = batch.Select(entry => entry.Item).ToArray();
            var results = await batch[0].Execute(items, stopping.Token).ConfigureAwait(false);
            mapped = results.ToDictionary(result => result.CorrelationId);
            if (mapped.Count != items.Length || items.Any(item => !mapped.ContainsKey(item.CorrelationId))) {
                throw new InvalidOperationException("The batch response does not match the submitted items.");
            }
        } catch (Exception failure) {
            batchFailure = failure;
        }
        lock (gate) {
            foreach (var entry in batch) {
                pending.Remove(entry.Item.CorrelationId);
                if (batchFailure is not null) {
                    entry.Completion.TrySetException(batchFailure);
                    continue;
                }
                var result = mapped![entry.Item.CorrelationId];
                if (result.Success) {
                    entry.Completion.TrySetResult(result.Result!);
                } else {
                    entry.Completion.TrySetException(result.Exception ?? new InvalidOperationException("Batch item failed."));
                }
            }
            Notify();
        }
    }

    private TimeSpan Remaining(Entry entry) {
        var duration = Policy.Limits.RequestTimeout - clock.GetElapsedTime(entry.Arrived);
        return duration > TimeSpan.Zero ? duration : TimeSpan.Zero;
    }

    private void Notify() {
        var previous = changed;
        changed = NewSignal();
        previous.SetResult();
    }

    private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private sealed class Entry(ProviderBatchExecutionItem<TPayload> item,
        Func<IReadOnlyList<ProviderBatchExecutionItem<TPayload>>, CancellationToken, Task<IReadOnlyList<ProviderBatchItemResult<TResult>>>> execute,
        long arrived, CancellationToken token) {
        public ProviderBatchExecutionItem<TPayload> Item { get; } = item;
        public Func<IReadOnlyList<ProviderBatchExecutionItem<TPayload>>, CancellationToken, Task<IReadOnlyList<ProviderBatchItemResult<TResult>>>> Execute { get; } = execute;
        public long Arrived { get; } = arrived;
        public CancellationToken Token { get; } = token;
        public TaskCompletionSource<TResult> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
