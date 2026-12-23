using CanDoItAll.AgentFramework.Models;

namespace CanDoItAll.AgentFramework.Providers;

public interface IProviderDispatchLaneGate {
    ValueTask<IAsyncDisposable> EnterAsync(
        ProviderDispatchQuery query,
        string? subdriverKind = null,
        CancellationToken cancellationToken = default);
}

public sealed class ProviderDispatchCapacityException()
    : InvalidOperationException("The provider dispatch queue is full.");

public readonly record struct ProviderDispatchSnapshot(int Resources, int Waiting, int Active, int PeakPending,
    long Admitted, long Refused, long CancelledWhileWaiting, long Released);

public sealed class ProviderDispatchLaneGate(IAgentProviderFactory providerFactory) : IProviderDispatchLaneGate {
    internal const int MaximumPending = 64;
    private const int MaximumPendingPerEndpoint = 16;
    private const int RemoteParallelism = 4;
    private const int InteractiveBurst = 3;
    private readonly Lock gate = new();
    private readonly Dictionary<Endpoint, Resource> resources = [];
    private int pending;
    private int peakPending;
    private long admitted;
    private long refused;
    private long cancelled;
    private long released;

    public ProviderDispatchSnapshot GetSnapshot() {
        lock (gate) {
            var active = resources.Values.Sum(resource => resource.Active.Count);
            return new(resources.Count, pending - active, active, peakPending, admitted, refused, cancelled, released);
        }
    }

    public ValueTask<IAsyncDisposable> EnterAsync(ProviderDispatchQuery query,
        string? subdriverKind = null, CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(query);
        cancellationToken.ThrowIfCancellationRequested();
        var limits = providerFactory.GetDispatchLimits(query);
        var endpoint = Endpoint.For(query.Provider);
        var key = ProviderDispatchKey.FromQuery(query, subdriverKind ?? query.Capability.ToString());
        var depth = limits.MaxQueueDepth > 0 ? Math.Min(limits.MaxQueueDepth, MaximumPendingPerEndpoint) : MaximumPendingPerEndpoint;
        lock (gate) {
            if (pending >= MaximumPending) {
                refused++;
                throw new ProviderDispatchCapacityException();
            }
            if (!resources.TryGetValue(endpoint, out var resource)) {
                resource = new(endpoint);
                resources.Add(endpoint, resource);
            }
            if (resource.Active.Count + resource.Waiting.Count >= depth) {
                refused++;
                throw new ProviderDispatchCapacityException();
            }
            var ticket = new Ticket(this, resource, key, Math.Max(1, limits.MaxInFlightBatches), query.IsBackground);
            pending++;
            admitted++;
            peakPending = Math.Max(peakPending, pending);
            resource.Waiting.Add(ticket);
            Schedule(resource);
            return ticket.Granted.Task.IsCompletedSuccessfully
                ? ValueTask.FromResult<IAsyncDisposable>(ticket)
                : AwaitGrantAsync(ticket, cancellationToken);
        }
    }

    private static async ValueTask<IAsyncDisposable> AwaitGrantAsync(Ticket ticket, CancellationToken token) {
        using var registration = token.UnsafeRegister(static (state, ct) => ((Ticket)state!).Cancel(ct), ticket);
        return await ticket.Granted.Task.ConfigureAwait(false);
    }

    private void Release(Ticket ticket, CancellationToken? cancellation = null) {
        lock (gate) {
            var resource = ticket.Resource;
            if (cancellation is { } token) {
                if (!resource.Waiting.Remove(ticket)) {
                    return;
                }
                ticket.Granted.SetCanceled(token);
                cancelled++;
            } else if (!resource.Active.Remove(ticket)) {
                return;
            } else {
                released++;
            }
            pending--;
            if (resource.Waiting.Count + resource.Active.Count == 0) {
                resources.Remove(resource.Endpoint);
            } else {
                Schedule(resource);
            }
        }
    }

    private static void Schedule(Resource resource) {
        while (resource.Next() is { } next) {
            resource.Waiting.Remove(next);
            resource.Active.Add(next);
            resource.ConsecutiveInteractive = next.IsBackground ? 0 : Math.Min(InteractiveBurst, resource.ConsecutiveInteractive + 1);
            next.Granted.SetResult(next);
        }
    }

    private readonly record struct Endpoint(string Host, int Port, bool Local) {
        public static Endpoint For(ProviderProfile provider) {
            if (!Uri.TryCreate(provider.BaseUrl, UriKind.Absolute, out var uri)) {
                return new(provider.Id.ToString("N"), 0, false);
            }
            return new(uri.IsLoopback ? "localhost" : uri.IdnHost.ToLowerInvariant(), uri.Port,
                uri.IsLoopback || provider.Kind == ProviderKind.Ollama);
        }
    }

    private sealed class Resource(Endpoint endpoint) {
        public Endpoint Endpoint { get; } = endpoint;
        public List<Ticket> Waiting { get; } = [];
        public List<Ticket> Active { get; } = [];
        public int ConsecutiveInteractive { get; set; }

        public Ticket? Next() {
            var preferBackground = ConsecutiveInteractive >= InteractiveBurst;
            Ticket? alternative = null;
            foreach (var ticket in Waiting) {
                if (!CanRun(ticket)) {
                    continue;
                }
                if (ticket.IsBackground == preferBackground) {
                    return ticket;
                }
                alternative ??= ticket;
            }
            return alternative;
        }

        private bool CanRun(Ticket ticket) {
            if (Endpoint.Local) {
                return Active.Count < ticket.Limit && Active.TrueForAll(item => Active.Count < item.Limit);
            }
            var parallelism = Math.Max(RemoteParallelism, ticket.Limit);
            return Active.Count < parallelism &&
                (!ticket.IsBackground || Active.Count(item => item.IsBackground) < parallelism / 2) &&
                Active.Count(item => item.Key == ticket.Key) < ticket.Limit;
        }
    }

    private sealed class Ticket(ProviderDispatchLaneGate owner, Resource resource, ProviderDispatchKey key, int limit,
        bool background) : IAsyncDisposable {
        public Resource Resource { get; } = resource;
        public ProviderDispatchKey Key { get; } = key;
        public int Limit { get; } = limit;
        public bool IsBackground { get; } = background;
        public TaskCompletionSource<IAsyncDisposable> Granted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Cancel(CancellationToken token) => owner.Release(this, token);

        public ValueTask DisposeAsync() {
            owner.Release(this);
            return ValueTask.CompletedTask;
        }
    }
}
