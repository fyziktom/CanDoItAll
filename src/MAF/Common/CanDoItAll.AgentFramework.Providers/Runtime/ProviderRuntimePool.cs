using CanDoItAll.AgentFramework.Models;

namespace CanDoItAll.AgentFramework.Providers;

public static class ProviderRuntimeAcquisition {
    public static async ValueTask<IProviderRuntimeHandle> AcquireAsync(this IProviderRuntimePool pool,
        IProviderRuntimeDescriptorStore store, ProviderProfile provider, CancellationToken cancellationToken) {
        cancellationToken.ThrowIfCancellationRequested();
        var expected = store.Upsert(provider, secretReferenceIdentity: provider.ApiKeyEnvironmentVariable);
        var handle = await pool.GetRequiredAsync(provider.Id, cancellationToken).ConfigureAwait(false);
        if (handle.Key != expected.Key) {
            throw new InvalidOperationException($"Provider profile '{provider.Id:D}' changed before dispatch.");
        }
        return handle;
    }
}

public sealed class ProviderRuntimePool(
    IProviderRuntimeDescriptorSource descriptorSource,
    IProviderRuntimeHandleFactory handleFactory) : IProviderRuntimePool {
    private readonly Lock gate = new();
    private readonly Dictionary<Guid, IProviderRuntimeHandle> entries = [];
    private readonly HashSet<IProviderRuntimeHandle> draining = new(ReferenceEqualityComparer.Instance);
    private bool disposed;

    public async ValueTask<IProviderRuntimeHandle> GetRequiredAsync(
        Guid providerProfileId, CancellationToken cancellationToken = default) {
        if (providerProfileId == Guid.Empty) {
            throw new ArgumentException("Provider profile id is required.", nameof(providerProfileId));
        }

        while (true) {
            IProviderRuntimeHandle? observed;
            lock (gate) {
                ObjectDisposedException.ThrowIf(disposed, this);
                observed = entries.GetValueOrDefault(providerProfileId);
            }
            var descriptor = await descriptorSource.GetRequiredAsync(providerProfileId, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            lock (gate) {
                ObjectDisposedException.ThrowIf(disposed, this);
                if (descriptor.Key.ProviderProfileId != providerProfileId) {
                    throw new InvalidOperationException("Runtime descriptor does not match the requested provider.");
                }
                var current = entries.GetValueOrDefault(providerProfileId);
                if (!ReferenceEquals(current, observed)) {
                    continue;
                }
                descriptor.EnsureCurrent();
                if (current is { IsDisposed: false } && current.Key == descriptor.Key) {
                    return current;
                }

                var replacement = handleFactory.Create(descriptor);
                if (current is not null) {
                    Retire(current);
                }
                entries[providerProfileId] = replacement;
                return replacement;
            }
        }
    }

    public async ValueTask InvalidateAsync(Guid providerProfileId, ProviderRuntimeInvalidationReason reason,
        CancellationToken cancellationToken = default) {
        cancellationToken.ThrowIfCancellationRequested();
        IProviderRuntimeHandle[] stop;
        lock (gate) {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (entries.Remove(providerProfileId, out var current)) {
                Retire(current);
            }
            if (reason is ProviderRuntimeInvalidationReason.ProfileSaved or ProviderRuntimeInvalidationReason.ConfigSchemaChanged) {
                return;
            }
            stop = draining.Where(handle => handle.Key.ProviderProfileId == providerProfileId).ToArray();
        }
        await StopAsync(stop).ConfigureAwait(false);
    }

    private void Retire(IProviderRuntimeHandle handle) {
        handle.Retire();
        var drained = handle.WhenRetiredAndDrained;
        if (!drained.IsCompleted && draining.Add(handle)) {
            _ = RemoveAfterDrainAsync(handle, drained);
        }
    }

    private async Task RemoveAfterDrainAsync(IProviderRuntimeHandle handle, Task drained) {
        await drained.ConfigureAwait(false);
        lock (gate) {
            draining.Remove(handle);
        }
    }

    public async ValueTask DisposeAsync() {
        IProviderRuntimeHandle[] handles;
        lock (gate) {
            if (disposed) {
                return;
            }
            disposed = true;
            handles = [.. entries.Values, .. draining];
            entries.Clear();
            draining.Clear();
            foreach (var handle in handles) {
                handle.Retire();
            }
        }
        await StopAsync(handles).ConfigureAwait(false);
    }

    private static Task StopAsync(IProviderRuntimeHandle[] handles) =>
        Task.WhenAll(handles.Select(handle => handle.DisposeAsync().AsTask()));
}
