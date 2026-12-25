using System.ComponentModel;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.SharedProviders.Abstractions;
using Op = CanDoItAll.AgentFramework.Models.AgentProviderOperationKind;
using RuntimeProfile = CanDoItAll.AgentFramework.Models.ProviderProfile;

namespace CanDoItAll.Modules.AgentFramework.ProviderManagement;

[Description("A machine assignment with independently selected media services.")]
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SharedMediaGrant(
    [property: Description("Registry identity of a managed machine credential.")] Guid CredentialId,
    [property: Description("Exact operations, models and voices allowed for this credential.")] SharedMediaService[] Services);

[Description("A media operation and its explicit selection. An empty voice list is required except for speech synthesis.")]
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SharedMediaService(
    [property: Description("Operation performed by the publisher.")] SharedMediaOperation Operation,
    [property: Description("Selected identifiers. Catalogs and consumers use opaque routing IDs.")] string[] Models,
    [property: Description("An explicit default from this selection.")] string DefaultModel,
    [property: Description("Allowed synthesis voices.")] string[] Voices);

[Description("Media operations available for delegation, including bounded live PCM transcription.")]
[JsonConverter(typeof(JsonStringEnumConverter<SharedMediaOperation>))]
public enum SharedMediaOperation {
    TranscribeSpeech,
    SynthesizeSpeech,
    GenerateImage,
    EditImage,
    TranscribeRealtimeSpeech,
    SynthesizeRealtimeSpeech,
    Decide
}

[Description("Assigned services of one publication. Contains no upstream connection information.")]
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SharedMediaPublication(
    [property: Description("Stable public identifier of the publication.")] Guid PublicationId,
    [property: Description("Opaque revision binding the publication to the caller and current configuration.")] string Revision,
    [property: Description("Publisher-assigned display name.")] string Name,
    [property: Description("Trust classification set by the publisher.")] bool IsPrivate,
    [property: Description("Services granted to this credential.")] SharedMediaService[] Services,
    [property: Description("Display labels indexed by public routing ID.")] Dictionary<string, string> ModelNames) {
    [Description("Native protocol bound to the delegated text decisions. 0 Ollama, 1 OpenAI. Omitted for other operations.")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DecisionProtocol? DecisionProtocol { get; init; }
}

[Description("Credential-specific shared media catalog version two.")]
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SharedMediaCatalog(
    [property: Description("Protocol version, currently 2.")] int Version,
    [property: Description("Publisher instance identity.")] Guid SourceInstanceId,
    [property: Description("Only publications assigned to the calling credential.")] SharedMediaPublication[] Publications);

public sealed record SharedMediaTarget(Guid ProfileId, Op Operation, string Model, string[] Voices);

internal static class SharedMediaProtocol {
    public const int Version = 2;
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) {
        AllowDuplicateProperties = false,
        PropertyNameCaseInsensitive = false,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    public static Op ToOperation(this SharedMediaOperation operation) => operation switch {
        SharedMediaOperation.TranscribeSpeech => Op.TranscribeSpeech,
        SharedMediaOperation.SynthesizeSpeech => Op.SynthesizeSpeech,
        SharedMediaOperation.GenerateImage => Op.GenerateImage,
        SharedMediaOperation.EditImage => Op.EditImage,
        SharedMediaOperation.TranscribeRealtimeSpeech => Op.TranscribeRealtimeSpeech,
        SharedMediaOperation.SynthesizeRealtimeSpeech => Op.SynthesizeRealtimeSpeech,
        SharedMediaOperation.Decide => Op.Decide,
        _ => throw new ArgumentOutOfRangeException(nameof(operation))
    };

    public static bool Valid(SharedMediaService[]? services) =>
        services is { Length: >= 1 and <= 7 } &&
        services.All(service => service is not null && Enum.IsDefined(service.Operation) &&
            ValidNames(service.Models) && service.Models.Contains(service.DefaultModel, StringComparer.Ordinal) &&
            (InferenceServices.IsSpeech(service.Operation.ToOperation())
                ? ValidNames(service.Voices) : service.Voices is { Length: 0 })) &&
        services.DistinctBy(service => service.Operation).Count() == services.Length;

    private static bool ValidNames(string[]? names) =>
        names is { Length: >= 1 and <= 32 } && names.All(DecisionModelPolicy.ValidModel) &&
        names.Distinct(StringComparer.Ordinal).Count() == names.Length;

    public static bool Allowed(RuntimeProfile profile, SharedMediaService service) {
        if (service.Operation == SharedMediaOperation.Decide) {
            return service.Models.All(model => DecisionModelPolicy.PublishedBinding(profile, model) is not null);
        }
        if (profile.Kind != CanDoItAll.AgentFramework.Models.ProviderKind.VoiceHttp &&
            InferenceServices.Read(profile.ConfigurationJson) is null) {
            return false;
        }
        var operation = service.Operation.ToOperation();
        var models = InferenceServices.Models(profile, operation);
        return service.Models.All(id => models.Contains(id, StringComparer.Ordinal) &&
            InferenceServices.Allows(profile, operation, id) &&
            service.Voices.All(voice => InferenceServices.Voices(profile, operation, id).Contains(voice, StringComparer.Ordinal)));
    }

    public static string Revision<T>(T value) =>
        Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value, Options)));

    private static string Id(SharedProviderPublicationId publication, SharedMediaOperation operation, string model,
        DecisionProtocol? protocol) =>
        SharedProviderRoutingModelIdCodec.Create(publication, protocol is null
            ? Revision(new { Version, operation, model }) : Revision(new { Version, operation, model, protocol })).Value;

    public static SharedMediaPublication? Project(Guid instanceId, ProviderSharePublication publication,
        RuntimeProfile profile, Guid providerVersion, SharedMediaGrant grant) {
        if (!profile.IsEnabled || profile.IsSourceManaged || !Valid(grant.Services)) {
            return null;
        }
        var services = new List<SharedMediaService>();
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        DecisionProtocol? protocol = null;
        foreach (var service in grant.Services.Where(service => Allowed(profile, service)).OrderBy(service => service.Operation)) {
            var decision = service.Operation == SharedMediaOperation.Decide;
            if (decision) {
                protocol = DecisionModelPolicy.PublishedBinding(profile, service.DefaultModel)!.Protocol;
            }
            string Public(string model) => Id(publication.PublicId, service.Operation, model, decision ? protocol : null);
            services.Add(service with { Models = service.Models.Select(Public).ToArray(), DefaultModel = Public(service.DefaultModel) });
            foreach (var model in service.Models) {
                names.Add(Public(model), model);
            }
        }
        if (services.Count == 0) {
            return null;
        }
        var revision = Revision(new {
            Version, instanceId, publication.ConcurrencyToken, providerVersion, grant.CredentialId,
            profile.Name, profile.IsPrivateProvider, services
        });
        return new(publication.PublicId.Value, revision, profile.Name, profile.IsPrivateProvider, [.. services], names) {
            DecisionProtocol = protocol
        };
    }
}
