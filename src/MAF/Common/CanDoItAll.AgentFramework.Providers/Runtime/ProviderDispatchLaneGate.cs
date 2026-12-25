using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.ProviderHistory;

namespace CanDoItAll.AgentFramework.Providers;

public interface IProviderDispatchLaneGate {
    ValueTask<IAsyncDisposable> EnterRuntimeAsync<T>(ProviderRuntimeDispatchContext<T> context, CancellationToken cancellationToken) =>
        EnterAsync(context.Query, cancellationToken: cancellationToken);

    ValueTask<IAsyncDisposable> EnterAsync(
        ProviderDispatchQuery query,
        string? subdriverKind = null,
        CancellationToken cancellationToken = default);
}

public sealed class ProviderDispatchCapacityException()
    : InvalidOperationException("The provider dispatch queue is full.");

public readonly record struct ProviderDispatchSnapshot(int Resources, int Waiting, int Active, int PeakPending,
    long Admitted, long Refused, long CancelledWhileWaiting, long Released);

public sealed class ProviderDispatchLaneGate(IAgentProviderFactory providerFactory,
    IProviderDispatchReservations? reservations = null, IInferenceExecutionPolicy? executionPolicy = null) : IProviderDispatchLaneGate {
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
        EnsureAllowed(query, null);
        var shared = reservations?.Resolve(query.Provider.Id);
        if (shared is null) {
            return EnterLocal(query, subdriverKind, null, null, cancellationToken);
        }
        if (shared.Budget is not null || shared.PerAccount > 0) {
            throw new ProviderReservationRejectedException();
        }
        var lease = new ProviderSharedDispatchLease(reservations!,
            new(query.Provider.Id, Guid.NewGuid(), null, query.IsBackground, []), null);
        lease.Started();
        return lease.AcquireAsync(EnterLocal(query, subdriverKind, shared, null, cancellationToken), cancellationToken);
    }

    public ValueTask<IAsyncDisposable> EnterRuntimeAsync<T>(ProviderRuntimeDispatchContext<T> context, CancellationToken cancellationToken) {
        cancellationToken.ThrowIfCancellationRequested();
        var variant = context.Payload is ProviderTextToSpeechRequest speech ? speech.VoiceId : null;
        EnsureAllowed(context.Query, variant);
        var shared = reservations?.Resolve(context.Query.Provider.Id);
        if (shared is null) {
            return EnterLocal(context.Query, null, null, null, cancellationToken, variant);
        }
        var lease = ProviderSharedDispatchLease.Prepare(reservations!, shared, context);
        return lease.AcquireAsync(EnterLocal(context.Query, null, shared, lease.AccountId, cancellationToken, variant), cancellationToken);
    }

    private void EnsureAllowed(ProviderDispatchQuery query, string? variant) {
        if (executionPolicy?.Allows(query.Provider, query.Operation, query.Model, variant) == false) {
            throw new InvalidOperationException($"Offline mode requires a verified local or LAN target for {query.Operation} on provider {query.Provider.Id:D}.");
        }
    }

    private ValueTask<IAsyncDisposable> EnterLocal(ProviderDispatchQuery query, string? subdriverKind,
        ProviderSharedResource? shared, Guid? account, CancellationToken cancellationToken, string? variant = null) {
        var limits = providerFactory.GetDispatchLimits(query);
        var endpoint = shared is null ? Endpoint.For(query.Provider) : new Endpoint(shared.Id.ToString("N"), 0, false);
        var key = ProviderDispatchKey.FromQuery(query, subdriverKind ?? query.Capability.ToString());
        var depth = limits.MaxQueueDepth > 0 ? Math.Min(limits.MaxQueueDepth, MaximumPendingPerEndpoint) : MaximumPendingPerEndpoint;
        lock (gate) {
            if (pending >= MaximumPending) {
                refused++;
                throw new ProviderDispatchCapacityException();
            }
            if (!resources.TryGetValue(endpoint, out var resource)) {
                resource = new(endpoint, shared);
                resources.Add(endpoint, resource);
            }
            if (resource.Active.Count + resource.Waiting.Count >= depth ||
                shared?.PerAccount > 0 && depth > 1 && resource.Waiting.Count(t => t.AccountId == account)
                    + resource.Active.Count(t => t.AccountId == account) >= depth - 1) {
                refused++;
                throw new ProviderDispatchCapacityException();
            }
            var ticket = new Ticket(this, resource, key, limits, query.IsBackground, account);
            pending++;
            admitted++;
            peakPending = Math.Max(peakPending, pending);
            resource.Waiting.Add(ticket);
            Schedule(resource);
            return ticket.Granted.Task.IsCompletedSuccessfully
                ? ValueTask.FromResult<IAsyncDisposable>(ticket)
                : AwaitGrantAsync(ticket, query, variant, cancellationToken);
        }
    }

    private async ValueTask<IAsyncDisposable> AwaitGrantAsync(Ticket ticket, ProviderDispatchQuery query, string? variant, CancellationToken token) {
        using var registration = token.UnsafeRegister(static (state, ct) => ((Ticket)state!).Cancel(ct), ticket);
        var lease = await ticket.Granted.Task.ConfigureAwait(false);
        try {
            EnsureAllowed(query, variant);
            return lease;
        } catch {
            await lease.DisposeAsync().ConfigureAwait(false);
            throw;
        }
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
            resource.LastAccount = next.AccountId;
            resource.ConsecutiveInteractive = next.IsBackground ? 0 : Math.Min(InteractiveBurst, resource.ConsecutiveInteractive + 1);
            next.Granted.SetResult(next);
        }
    }

    private readonly record struct Endpoint(string Host, int Port, bool Local) {
        public static Endpoint For(ProviderProfile provider) {
            if (!Uri.TryCreate(provider.BaseUrl, UriKind.Absolute, out var uri)) {
                return new(provider.Id.ToString("N"), 0, false);
            }
            return new(uri.IsLoopback ? "localhost" : uri.IdnHost.ToLowerInvariant(), uri.Port, uri.IsLoopback);
        }
    }

    private sealed class Resource(Endpoint endpoint, ProviderSharedResource? shared) {
        public Endpoint Endpoint { get; } = endpoint;
        public Guid? LastAccount { get; set; }
        public List<Ticket> Waiting { get; } = [];
        public List<Ticket> Active { get; } = [];
        public int ConsecutiveInteractive { get; set; }

        public Ticket? Next() {
            var preferBackground = ConsecutiveInteractive >= InteractiveBurst;
            Ticket? selected = null;
            foreach (var ticket in Waiting) {
                if (!CanRun(ticket)) {
                    continue;
                }
                if (selected is null || ticket.IsBackground != selected.IsBackground && ticket.IsBackground == preferBackground ||
                    ticket.IsBackground == selected.IsBackground && selected.AccountId == LastAccount && ticket.AccountId != LastAccount) {
                    selected = ticket;
                }
            }
            return selected;
        }

        private bool CanRun(Ticket ticket) {
            if (shared is not null) {
                return Active.Count < shared.Capacity &&
                    (shared.PerAccount == 0 || Active.Count(t => t.AccountId == ticket.AccountId) < shared.PerAccount) &&
                    (!ticket.IsBackground || Active.Count(t => t.IsBackground) < Math.Max(1, shared.Capacity / 2)) &&
                    Active.Count(t => t.Key == ticket.Key) < ticket.Limit;
            }
            if (Endpoint.Local || ticket.SharesEndpointCapacity || Active.Exists(item => item.SharesEndpointCapacity)) {
                return Active.Count < ticket.Limit && Active.TrueForAll(item => Active.Count < item.Limit);
            }
            var parallelism = Math.Max(RemoteParallelism, ticket.Limit);
            return Active.Count < parallelism &&
                (!ticket.IsBackground || Active.Count(item => item.IsBackground) < parallelism / 2) &&
                Active.Count(item => item.Key == ticket.Key) < ticket.Limit;
        }
    }

    private sealed class Ticket(ProviderDispatchLaneGate owner, Resource resource, ProviderDispatchKey key, ProviderDispatchLimits limits,
        bool background, Guid? accountId) : IAsyncDisposable {
        public Resource Resource { get; } = resource;
        public ProviderDispatchKey Key { get; } = key;
        public int Limit { get; } = Math.Max(1, limits.MaxInFlightBatches);
        public bool SharesEndpointCapacity { get; } = limits.SharesEndpointCapacity;
        public bool IsBackground { get; } = background;
        public Guid? AccountId { get; } = accountId;
        public TaskCompletionSource<IAsyncDisposable> Granted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Cancel(CancellationToken token) => owner.Release(this, token);

        public ValueTask DisposeAsync() {
            owner.Release(this);
            return ValueTask.CompletedTask;
        }
    }
}
