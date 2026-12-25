using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization;
using CanDoItAll.Infrastructure.Persistence;
using CanDoItAll.RemoteInstances;
using CanDoItAll.Security.Abstractions;
using CanDoItAll.SharedKernel;
using CanDoItAll.SharedProviders.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace CanDoItAll.Modules.AgentFramework.ProviderManagement;

[Description("Source catalog and the consumer's independent local choices.")]
public sealed record SharedMediaPreview(
    [property: Description("Current source revision.")] Guid SourceRevision,
    [property: Description("Current remote offers. A new offer never enables a service locally.")] SharedMediaCatalog Catalog,
    [property: Description("Local selections, including those unavailable remotely.")] SharedMediaSelection[] Local);

[Description("Existing local import and its selected media services.")]
public sealed record SharedMediaSelection(
    [property: Description("Stable public identifier of the publication.")] Guid PublicationId,
    [property: Description("Local provider profile for agent and workflow settings.")] Guid ProviderId,
    [property: Description("Current import revision.")] Guid ImportRevision,
    [property: Description("Approved public revision or null for a legacy import.")] string? ApprovedRevision,
    [property: Description("Previously approved services.")] SharedMediaService[] Enabled) {
    [JsonIgnore] public SharedProviderChange? Change { get; init; }
}

[Description("Explicit local selection for a verified remote publication.")]
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SharedMediaApproval(
    [property: Description("Source revision from the preview.")] Guid SourceRevision,
    [property: Description("Existing import revision or null when creating a new import.")] Guid? ImportRevision,
    [property: Description("Stable publication identifier.")] Guid PublicationId,
    [property: Description("Public revision of the exact reviewed offer.")] string Revision,
    [property: Description("Selected defaults must include this routing ID.")] string DefaultModel,
    [property: Description("Selected services, or an empty array to remove this approval.")] SharedMediaService[] Enabled);

public sealed class SharedMediaConsumer(
    IDbContextFactory<ProvidersDbContext> factory, SharedProviderSourceService sources,
    IRemoteInstanceJsonReader reader, ISecretRuntimeResolver secrets, CoordinatedDatabaseTransaction transactions,
    IClock clock, ProviderEditingChanges changes, IEnumerable<IProviderProfileCommitObserver> observers) {
    public async Task<SharedMediaPreview> PreviewAsync(Guid sourceId, CancellationToken token) {
        var source = await sources.GetAsync(sourceId, token);
        var catalog = await LoadAsync(source, token);
        await using var db = await factory.CreateDbContextAsync(token);
        var imports = await db.Set<SharedProviderImport>().AsNoTracking().Where(item => item.SourceId == sourceId).ToArrayAsync(token);
        await RequireCurrentAsync(source, token);
        return new(source.ConcurrencyToken, catalog, imports.Select(Selection).ToArray());
    }

    private static SharedMediaSelection Selection(SharedProviderImport import) {
        var binding = SharedMediaImportBinding.Read(import);
        return new(import.RemotePublicationId.Value, import.ProviderProfileId, import.ConcurrencyToken,
            binding?.Publication.Revision, import.SelectionState == SharedProviderSelectionState.Selected ? binding?.Enabled ?? [] : []);
    }

    private async Task<SharedMediaCatalog> LoadAsync(SharedProviderSourceSnapshot source, CancellationToken token) {
        if (!source.IsEnabled || source.RemoteInstanceId is not { } identity || source.Status != SharedProviderSourceStatus.Available) {
            throw new InvalidOperationException("Verify the remote instance before requesting media services.");
        }
        var value = await secrets.ResolveValueAsync(SecretRuntimeRequests.RemoteInstanceToken(source.Id, source.ApiTokenSecretId), token);
        if (string.IsNullOrWhiteSpace(value)) {
            throw new RemoteInstanceReadException("The source credential is unavailable.");
        }
        var network = source.NetworkPolicy == SharedProviderSourceNetworkPolicy.AllowPrivateNetwork
            ? RemoteInstanceNetworkPolicy.AllowPrivateNetwork : RemoteInstanceNetworkPolicy.PublicOnly;
        await RequireCurrentAsync(source, token);
        var catalog = await reader.ReadAsync<SharedMediaCatalog>(source.BaseUri, network,
            new RemoteInstanceAccessToken(value), SharedProviderRoutes.ServicesCatalog.TrimStart('/'), token);
        if (catalog.Version != SharedMediaProtocol.Version || catalog.Publications is not { Length: <= 256 } ||
            catalog.Publications.Any(item => !SharedMediaImportBinding.Valid(item)) ||
            catalog.Publications.DistinctBy(item => item.PublicationId).Count() != catalog.Publications.Length) {
            throw new RemoteInstanceReadException("The remote media catalog is invalid.");
        }
        if (catalog.SourceInstanceId != identity.Value) {
            await sources.RecordFetchFailureAsync(source.Id, source.ConcurrencyToken,
                new(SharedProviderSourceFailureKind.IdentityMismatch, 200, "The source identity changed."), token);
            throw new RemoteInstanceReadException("The source identity changed.");
        }
        return catalog;
    }

    private async Task RequireCurrentAsync(SharedProviderSourceSnapshot source, CancellationToken token) {
        if ((await sources.GetAsync(source.Id, token)).ConcurrencyToken != source.ConcurrencyToken) {
            throw new SharedProviderConcurrencyException(nameof(SharedProviderSource), source.Id);
        }
    }

    public async Task<SharedMediaSelection> ApplyAsync(Guid sourceId, SharedMediaApproval approval,
        Func<CancellationToken, ValueTask> authorize, CancellationToken token) {
        ArgumentNullException.ThrowIfNull(approval);
        if (approval.PublicationId == Guid.Empty || approval.Enabled is null) {
            throw new ArgumentException("A publication and selection are required.", nameof(approval));
        }
        var snapshot = await sources.GetAsync(sourceId, token);
        if (snapshot.ConcurrencyToken != approval.SourceRevision) {
            throw new SharedProviderConcurrencyException(nameof(SharedProviderSource), sourceId);
        }
        var revoke = approval.Enabled.Length == 0;
        var catalog = revoke ? null : await LoadAsync(snapshot, token);
        var key = new SharedProviderPublicationId(approval.PublicationId);
        await using var db = await factory.CreateDbContextAsync(token);
        await using var mutation = await SharedProviderSourceService.BeginMutationAsync(db, sourceId, token);
        using var coordination = transactions.Enter(db);
        var source = await db.Set<SharedProviderSource>().SingleAsync(item => item.Id == sourceId, token);
        var import = await db.Set<SharedProviderImport>().SingleOrDefaultAsync(item =>
            item.SourceId == sourceId && item.RemotePublicationId == key, token);
        if (source.ConcurrencyToken != snapshot.ConcurrencyToken || approval.ImportRevision != import?.ConcurrencyToken) {
            throw new SharedProviderConcurrencyException(nameof(SharedProviderSource), sourceId);
        }
        var now = clock.GetUtcNow();
        if (revoke) {
            if (import?.V2ConfigurationJson is null) {
                throw new KeyNotFoundException();
            }
            if (SharedMediaImportBinding.IsMediaOnly(import)) {
                SharedProviderImportTransitions.Retire(import, now);
            } else {
                import.V2ConfigurationJson = null;
            }
        } else {
            var offered = catalog!.Publications.SingleOrDefault(item => item.PublicationId == approval.PublicationId);
            if (offered is null || offered.Revision != approval.Revision) {
                throw new SharedProviderConcurrencyException(nameof(SharedProviderImport), sourceId);
            }
            var binding = new SharedMediaImportBinding(SharedMediaProtocol.Version, source.Id, catalog.SourceInstanceId,
                source.ApiTokenSecretId, source.BaseUri, offered, approval.Enabled, approval.DefaultModel);
            if (!binding.ValidSelection()) {
                throw new ArgumentException("The selected services are not assigned to this connection.", nameof(approval));
            }
            if (import is null || SharedMediaImportBinding.IsMediaOnly(import)) {
                import = await ApplyMediaOnlyAsync(db, source, import, binding.AsPublication(), now, token);
            } else if (import.AvailabilityState != SharedProviderAvailabilityState.Available ||
                import.SelectionState != SharedProviderSelectionState.Selected) {
                throw new InvalidOperationException("Restore the original legacy import before adding media services.");
            }
            import.V2ConfigurationJson = JsonSerializer.Serialize(binding, SharedMediaProtocol.Options);
            if (SharedMediaImportBinding.Read(import, source) is null) {
                throw new ArgumentException("The media selection cannot be stored.", nameof(approval));
            }
        }
        import.UpdatedAtUtc = now;
        await authorize(token);
        await db.SaveChangesAsync(token);
        await authorize(token);
        await mutation.CommitAsync(token);
        coordination.Dispose();
        changes.SourcesChanged(sourceId);
        var change = await SharedProviderCommitEffects.NotifySavedAsync(new(SharedProviderChangeKind.Reconciliation,
            [import.ProviderProfileId], remoteOwnedFieldsChanged: true, catalogMembershipMayHaveChanged: true), observers.ToArray());
        return Selection(import) with { Change = change };
    }

    private static async Task<SharedProviderImport> ApplyMediaOnlyAsync(ProvidersDbContext db, SharedProviderSource source,
        SharedProviderImport? import, SharedProviderCatalogPublication projection, DateTimeOffset now, CancellationToken token) {
        if (import is null) {
            var profile = SharedProviderReconciliationCoordinator.CreateImportedProfile(source, projection);
            db.Add(profile);
            import = new SharedProviderImport {
                SourceId = source.Id, ProviderProfileId = profile.Id, CreatedAtUtc = now, RemotePublicationId = projection.PublicationId,
                RemoteCatalogSnapshotJson = SharedMediaImportBinding.MediaOnlySnapshot
            };
            db.Add(import);
        } else {
            var profile = await db.Set<ProviderProfile>().SingleAsync(item => item.Id == import.ProviderProfileId, token);
            if (!SharedProviderProfileOwnershipPolicy.IsSourceManagedConnector(profile.ConnectorPluginKey)) {
                throw new InvalidOperationException("The original imported provider is missing.");
            }
            SharedProviderReconciliationCoordinator.ApplyRemoteOwnedProfileFields(profile, source, projection);
        }
        import.RemotePurpose = projection.Purpose;
        import.RemoteTransport = projection.Transport;
        import.RemoteRevision = projection.Revision;
        import.RemoteDisplayName = projection.DisplayName;
        import.RemoteDefaultModelId = projection.DefaultModelId;
        import.LastSeenAtUtc = now;
        import.LastSyncAtUtc = now;
        import.AvailabilityState = SharedProviderAvailabilityState.Available;
        import.SelectionState = SharedProviderSelectionState.Selected;
        return import;
    }
}
