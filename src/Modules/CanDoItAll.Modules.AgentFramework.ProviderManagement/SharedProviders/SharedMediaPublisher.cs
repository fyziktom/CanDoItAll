using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization;
using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Infrastructure.Persistence;
using CanDoItAll.SharedKernel;
using CanDoItAll.SharedProviders.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace CanDoItAll.Modules.AgentFramework.ProviderManagement;

[Description("Administrator view of shared media assignments. Legacy sharing is independent and may remain broader.")]
public sealed record SharedMediaAssignments(
    [property: Description("Current provider revision.")] Guid ProviderRevision,
    [property: Description("Current publication revision, null before initial publication.")] Guid? PublicationRevision,
    [property: Description("Whether version one sharing is independently active.")] bool LegacySharingActive,
    [property: Description("Complete set of explicit machine assignments.")] SharedMediaGrant[] Grants);

[Description("Conditional replacement of all media assignments for a local provider.")]
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SharedMediaAssignmentChange(
    [property: Description("Original provider revision from the administrator view.")] Guid ProviderRevision,
    [property: Description("Original publication revision or null for a new publication.")] Guid? PublicationRevision,
    [property: Description("Acknowledge that active version one sharing will not be restricted by this change.")] bool AcceptLegacySharing,
    [property: Description("Complete set of grants or an empty array to revoke all version two access.")] SharedMediaGrant[] Grants);

public sealed class SharedMediaPublisher(
    IDbContextFactory<ProvidersDbContext> factory, SharedProviderServiceIdentityStore identity, ProviderProfileMapper mapper,
    CoordinatedDatabaseTransaction transactions, IClock clock, ProviderEditingWrites editing, ICanonicalRuntimeDatabase database) {
    private sealed record Assignments(int Version, SharedMediaGrant[] Grants);

    public async Task<SharedMediaAssignments> ReadAsync(Guid profileId, CancellationToken token) {
        await using var db = await factory.CreateDbContextAsync(token);
        var row = await (from provider in db.Set<ProviderProfile>().AsNoTracking()
                         join share in db.Set<ProviderSharePublication>().AsNoTracking()
                         on provider.Id equals share.ProviderProfileId into shares
                         from share in shares.DefaultIfEmpty()
                         where provider.Id == profileId
                         select new { provider, share }).SingleOrDefaultAsync(token) ?? throw new KeyNotFoundException();
        RequireLocal(row.provider);
        return new(row.provider.ConcurrencyToken, row.share?.ConcurrencyToken, row.share?.IsPublished == true, ReadGrants(row.share));
    }

    public async Task<SharedMediaAssignments> ReplaceAsync(Guid profileId, SharedMediaAssignmentChange change,
        Func<CancellationToken, ValueTask> authorize, CancellationToken token) {
        ArgumentNullException.ThrowIfNull(change);
        if (change.Grants is not { Length: <= 128 } ||
            change.Grants.Any(grant => grant is null || grant.CredentialId == Guid.Empty || !SharedMediaProtocol.Valid(grant.Services)) ||
            change.Grants.DistinctBy(grant => grant.CredentialId).Count() != change.Grants.Length) {
            throw new ArgumentException("Each machine needs one valid service assignment.", nameof(change));
        }
        await editing.RequireAsync(database.Profile.Profile.Id, profileId, token);
        await using var db = await factory.CreateDbContextAsync(token);
        await using var mutation = await SerializableMutationScope.BeginAsync(db, $"shared-provider-publication:{profileId:D}", token);
        using var coordination = transactions.Enter(db);
        var provider = await db.Set<ProviderProfile>().SingleOrDefaultAsync(item => item.Id == profileId, token)
            ?? throw new KeyNotFoundException();
        RequireLocal(provider);
        var share = await db.Set<ProviderSharePublication>().SingleOrDefaultAsync(item => item.ProviderProfileId == profileId, token);
        if (provider.ConcurrencyToken != change.ProviderRevision || share?.ConcurrencyToken != change.PublicationRevision ||
            share?.IsPublished == true && !change.AcceptLegacySharing) {
            throw new SharedProviderConcurrencyException(nameof(ProviderSharePublication), profileId);
        }
        if (change.Grants.Length > 0) {
            var runtime = mapper.Map(provider);
            if (!provider.IsEnabled || runtime.IsSourceManaged ||
                change.Grants.SelectMany(grant => grant.Services).Any(service => !SharedMediaProtocol.Allowed(runtime, service))) {
                throw new ArgumentException("Only enabled local services, models and voices can be granted.", nameof(change));
            }
        }
        var now = clock.GetUtcNow();
        if (share is null) {
            share = SharedProviderPublicationTransitions.Create(profileId, SharedProviderPublicationStore.CreatePublicId(profileId), now);
            db.Add(share);
        }
        share.V2ConfigurationJson = change.Grants.Length == 0 ? null :
            JsonSerializer.Serialize(new Assignments(SharedMediaProtocol.Version, change.Grants), SharedMediaProtocol.Options);
        share.UpdatedAtUtc = now;
        await authorize(token);
        await db.SaveChangesAsync(token);
        await editing.RequireAsync(database.Profile.Profile.Id, profileId, token);
        await authorize(token);
        await mutation.CommitAsync(token);
        return new(provider.ConcurrencyToken, share.ConcurrencyToken, share.IsPublished, change.Grants);
    }

    public async Task<SharedMediaCatalog> CatalogAsync(Guid credentialId, CancellationToken token) {
        var instance = await identity.GetOrCreateAsync(token);
        var publications = await ProjectAsync(instance, credentialId, null, token);
        return new(SharedMediaProtocol.Version, instance.Value,
            publications.Select(item => item.Publication).OrderBy(item => item.PublicationId).ToArray());
    }

    public async Task<SharedMediaTarget?> ResolveAsync(Guid credentialId, Guid publicationId, string revision,
        SharedMediaOperation operation, string id, CancellationToken token) {
        var instance = await identity.GetOrCreateAsync(token);
        var results = await ProjectAsync(instance, credentialId, new SharedProviderPublicationId(publicationId), token);
        if (results.Count != 1) {
            return null;
        }
        var (profileId, publication) = results[0];
        if (publication.Revision != revision ||
            publication.Services.SingleOrDefault(service => service.Operation == operation) is not { } service ||
            !service.Models.Contains(id, StringComparer.Ordinal)) {
            return null;
        }
        return new(profileId, operation.ToOperation(), publication.ModelNames[id], service.Voices);
    }

    private async Task<List<(Guid ProfileId, SharedMediaPublication Publication)>> ProjectAsync(SharedProviderSourceInstanceId instance, Guid credentialId,
        SharedProviderPublicationId? key, CancellationToken token) {
        ArgumentOutOfRangeException.ThrowIfEqual(credentialId, Guid.Empty);
        await using var db = await factory.CreateDbContextAsync(token);
        var shares = db.Set<ProviderSharePublication>().AsNoTracking().Where(item => item.V2ConfigurationJson != null);
        if (key is { } publicationId) {
            shares = shares.Where(item => item.PublicId == publicationId);
        }
        var rows = await (from share in shares
                          join provider in db.Set<ProviderProfile>().AsNoTracking() on share.ProviderProfileId equals provider.Id
                          where provider.IsEnabled
                          select new { share, provider }).ToListAsync(token);
        var result = new List<(Guid, SharedMediaPublication)>();
        foreach (var row in rows) {
            if (!SharedProviderProfileOwnershipPolicy.IsSourceManagedConnector(row.provider.ConnectorPluginKey) &&
                ReadGrants(row.share).SingleOrDefault(grant => grant.CredentialId == credentialId) is { } grant &&
                SharedMediaProtocol.Project(instance.Value, row.share, mapper.Map(row.provider), row.provider.ConcurrencyToken, grant) is { } visible) {
                result.Add((row.provider.Id, visible));
            }
        }
        return result;
    }

    private static SharedMediaGrant[] ReadGrants(ProviderSharePublication? share) {
        if (share?.V2ConfigurationJson is not { } json) {
            return [];
        }
        return JsonSerializer.Deserialize<Assignments>(json, SharedMediaProtocol.Options) is
            { Version: SharedMediaProtocol.Version, Grants: { Length: <= 128 } grants } ? grants :
            throw new JsonException("Invalid media assignment configuration.");
    }

    private static void RequireLocal(ProviderProfile profile) {
        if (SharedProviderProfileOwnershipPolicy.IsSourceManagedConnector(profile.ConnectorPluginKey)) {
            throw new ArgumentException("Imported providers cannot be republished.", nameof(profile));
        }
    }
}
