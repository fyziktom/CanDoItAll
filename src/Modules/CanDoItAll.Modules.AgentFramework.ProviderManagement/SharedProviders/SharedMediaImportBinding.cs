using System.Text.Json;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.SharedProviders.Abstractions;

namespace CanDoItAll.Modules.AgentFramework.ProviderManagement;

internal sealed record SharedMediaImportBinding(int Version, Guid SourceId, Guid InstanceId, Guid SecretId,
    string Address, SharedMediaPublication Publication, SharedMediaService[] Enabled, string DefaultModel) {
    public const string MediaOnlySnapshot = "{\"schemaVersion\":2}";

    public static bool IsMediaOnly(SharedProviderImport import) => import.RemoteCatalogSnapshotJson == MediaOnlySnapshot;

    public static bool Valid(SharedMediaPublication? publication) {
        if (publication is not { PublicationId: var id, Name.Length: <= 200, Revision.Length: 64, ModelNames: not null } ||
            id == Guid.Empty || !DecisionModelPolicy.ValidModel(publication.Name) ||
            !SharedProviderPublicRevision.TryParse($"sha256:{publication.Revision}", out _) ||
            !SharedMediaProtocol.Valid(publication.Services)) {
            return false;
        }
        var decisions = publication.Services.Any(service => service.Operation == SharedMediaOperation.Decide);
        if (decisions ? publication.DecisionProtocol is not (DecisionProtocol.Ollama or DecisionProtocol.OpenAI)
            : publication.DecisionProtocol is not null) {
            return false;
        }
        var ids = publication.Services.SelectMany(service => service.Models).ToArray();
        return ids.Distinct(StringComparer.Ordinal).Count() == ids.Length && ids.Length == publication.ModelNames.Count &&
            ids.All(model => SharedProviderRoutingModelIdCodec.TryParse(model, out _, out var route) && route.PublicationId.Value == id &&
                publication.ModelNames.TryGetValue(model, out var name) && DecisionModelPolicy.ValidModel(name));
    }

    public bool ValidSelection() => Version == SharedMediaProtocol.Version && Valid(Publication) && SharedMediaProtocol.Valid(Enabled) &&
        Enabled.Any(service => service.DefaultModel == DefaultModel) && Enabled.All(service =>
            Publication.Services.SingleOrDefault(remote => remote.Operation == service.Operation) is { } remote &&
            service.Models.All(id => remote.Models.Contains(id, StringComparer.Ordinal)) &&
            service.Voices.All(id => remote.Voices.Contains(id, StringComparer.Ordinal)));

    public static SharedMediaImportBinding? Read(SharedProviderImport import, SharedProviderSource? source = null) {
        if (import.V2ConfigurationJson is not { Length: > 0 and <= 262144 } json) {
            return null;
        }
        try {
            var binding = JsonSerializer.Deserialize<SharedMediaImportBinding>(json, SharedMediaProtocol.Options);
            return binding is not null && binding.ValidSelection() &&
                binding.Publication.PublicationId == import.RemotePublicationId.Value && binding.SourceId == import.SourceId &&
                (source is null || binding.InstanceId == source.RemoteInstanceId?.Value &&
                    binding.SecretId == source.ApiTokenSecretId && binding.Address == source.BaseUri)
                ? binding : null;
        } catch (JsonException) {
            return null;
        }
    }

    public SharedProviderCatalogModel[] Models() => Enabled.SelectMany(service => service.Models)
        .Select(id => new SharedProviderCatalogModel(SharedProviderRoutingModelIdCodec.Parse(id), Publication.ModelNames[id], []))
        .ToArray();

    public SharedProviderCatalogPublication AsPublication() =>
        new(new(Publication.PublicationId), new($"sha256:{Publication.Revision}"), Publication.Name,
            Enabled.Any(service => service.Operation == SharedMediaOperation.Decide || InferenceServices.IsVoice(service.Operation.ToOperation()))
                ? SharedProviderPurpose.Chat : SharedProviderPurpose.ImageGeneration,
            SharedProviderTransport.OpenAiCompatible, SharedProviderRoutingModelIdCodec.Parse(DefaultModel), Models(),
            new(SharedProviderHealthState.Available)) { IsPrivateProvider = Publication.IsPrivate };
}
