using CanDoItAll.AgentFramework.Llm.Abstractions;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.ProviderHistory;

namespace CanDoItAll.AgentFramework.Llm.ProviderRuntime;

internal sealed class DecisionDispatchCapacity {
    private const int MaximumPending = 64;
    private const int MaximumPendingPerEndpoint = 16;
    private readonly Dictionary<(string Host, int Port), Lane> lanes = [];
    private readonly Lock gate = new();
    private int pending;

    public async Task<DecisionResult> RunAsync(ProviderProfile provider, HistoryWorkload workload,
        Func<Task<DecisionResult>> dispatch, CancellationToken token) {
        var endpoint = new Uri(provider.BaseUrl);
        var key = (endpoint.IsLoopback ? "localhost" : endpoint.IdnHost, endpoint.Port);
        Lane lane;
        lock (gate) {
            if (pending >= MaximumPending) {
                throw new DecisionInvocationException(DecisionFailureKind.Busy);
            }
            if (!lanes.TryGetValue(key, out lane!)) {
                lane = new(endpoint.IsLoopback || provider.Kind == ProviderKind.Ollama);
                lanes.Add(key, lane);
            }
            if (lane.Pending >= MaximumPendingPerEndpoint) {
                throw new DecisionInvocationException(DecisionFailureKind.Busy);
            }
            pending++;
            lane.Pending++;
        }
        var batch = workload == HistoryWorkload.Batch;
        try {
            if (batch) {
                await lane.Offline.WaitAsync(token).ConfigureAwait(false);
            }
            try {
                await lane.All.WaitAsync(token).ConfigureAwait(false);
                try {
                    token.ThrowIfCancellationRequested();
                    return await dispatch().ConfigureAwait(false);
                } finally {
                    lane.All.Release();
                }
            } finally {
                if (batch) {
                    lane.Offline.Release();
                }
            }
        } finally {
            lock (gate) {
                pending--;
                if (--lane.Pending == 0) {
                    lanes.Remove(key);
                    lane.Dispose();
                }
            }
        }
    }

    private sealed class Lane(bool conservative) : IDisposable {
        public SemaphoreSlim All { get; } = new(conservative ? 1 : 4);
        public SemaphoreSlim Offline { get; } = new(conservative ? 1 : 2);
        public int Pending { get; set; }

        public void Dispose() {
            All.Dispose();
            Offline.Dispose();
        }
    }
}
