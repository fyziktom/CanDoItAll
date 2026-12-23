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
                current?.Retire();
                entries[providerProfileId] = replacement;
                return replacement;
            }
        }
    }

    public async ValueTask InvalidateAsync(Guid providerProfileId, ProviderRuntimeInvalidationReason reason,
        CancellationToken cancellationToken = default) {
        cancellationToken.ThrowIfCancellationRequested();
        IProviderRuntimeHandle? current;
        lock (gate) {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (!entries.Remove(providerProfileId, out current)) {
                return;
            }
            current.Retire();
        }
        if (reason is not (ProviderRuntimeInvalidationReason.ProfileSaved or ProviderRuntimeInvalidationReason.ConfigSchemaChanged)) {
            await current.DisposeAsync().ConfigureAwait(false);
        }
    }

    public async ValueTask DisposeAsync() {
        IProviderRuntimeHandle[] handles;
        lock (gate) {
            if (disposed) {
                return;
            }
            disposed = true;
            handles = [.. entries.Values];
            entries.Clear();
            foreach (var handle in handles) {
                handle.Retire();
            }
        }
        foreach (var handle in handles) {
            await handle.DisposeAsync().ConfigureAwait(false);
        }
    }
}
