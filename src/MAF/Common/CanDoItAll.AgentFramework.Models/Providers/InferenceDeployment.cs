using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace CanDoItAll.AgentFramework.Models;

[JsonConverter(typeof(JsonStringEnumConverter<InferenceLocation>))]
[Description("Location relative to the instance. 0 Unknown, 1 Host, 2 Lan, 3 Remote.")]
public enum InferenceLocation {
    Unknown,
    Host,
    Lan,
    Remote
}

[JsonConverter(typeof(JsonStringEnumConverter<InferenceInternet>))]
[Description("Dependency on internet access. 0 Unknown, 1 Required, 2 VerifiedOffline.")]
public enum InferenceInternet {
    Unknown,
    Required,
    VerifiedOffline
}

[JsonConverter(typeof(JsonStringEnumConverter<InferenceState>))]
[Description("Observed service state. 0 Unknown, 1 Ready, 2 Unavailable, 3 Limited.")]
public enum InferenceState {
    Unknown,
    Ready,
    Unavailable,
    Limited
}

public sealed record OfflineVerification(
    AgentProviderOperationKind Operation,
    string Model,
    DateTimeOffset VerifiedAtUtc,
    string? Variant = null,
    string? Digest = null);

public sealed record InferenceDeployment(
    InferenceLocation Location,
    IReadOnlyList<OfflineVerification> Verified,
    string? Endpoint = null) {
    public const string Property = "inferenceDeployment";
    public static InferenceDeployment Unknown { get; } = new(InferenceLocation.Unknown, []);
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) {
        AllowDuplicateProperties = false,
        PropertyNameCaseInsensitive = false,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter<AgentProviderOperationKind>(allowIntegerValues: false) }
    };
    public int Version { get; init; } = 1;

    public static void Validate(string configurationJson) => Read(configurationJson);

    public static InferenceDeployment Read(string configurationJson) {
        if (string.IsNullOrWhiteSpace(configurationJson)) {
            return Unknown;
        }
        try {
            using var json = JsonDocument.Parse(configurationJson, new JsonDocumentOptions { AllowDuplicateProperties = false });
            if (json.RootElement.ValueKind != JsonValueKind.Object || !json.RootElement.TryGetProperty(Property, out var property)) {
                return Unknown;
            }
            var result = property.Deserialize<InferenceDeployment>(Options) ?? throw new JsonException();
            result.Validate();
            return result;
        } catch (JsonException) {
            throw new InvalidOperationException("Invalid inference deployment settings.");
        }
    }

    public static string Write(string configurationJson, InferenceDeployment settings) {
        settings.Validate();
        var json = string.IsNullOrWhiteSpace(configurationJson) ? new JsonObject() : JsonNode.Parse(configurationJson)!.AsObject();
        if (settings.Location == InferenceLocation.Unknown) {
            json.Remove(Property);
        } else {
            json[Property] = JsonSerializer.SerializeToNode(settings, Options);
        }
        return json.ToJsonString();
    }

    private void Validate() {
        if (Version != 1 || !Enum.IsDefined(Location) || Verified is null || Verified.Count > 512 ||
            Location != InferenceLocation.Unknown && (Endpoint is not { Length: > 0 and <= 2048 } ||
                !Uri.TryCreate(Endpoint, UriKind.Absolute, out var endpoint) || endpoint.Scheme is not ("https" or "http") ||
                endpoint.UserInfo.Length > 0 || endpoint.Query.Length > 0 || endpoint.Fragment.Length > 0) ||
            Verified.Count != 0 && Location is not (InferenceLocation.Host or InferenceLocation.Lan) ||
            Verified.Any(item => item is null || !InferenceServices.IsInference(item.Operation) || !DecisionModelPolicy.ValidModel(item.Model) ||
                item.VerifiedAtUtc == default || item.Variant is { Length: > 256 } || item.Digest is { Length: > 256 }) ||
            Verified.DistinctBy(item => (item.Operation, item.Model, item.Variant)).Count() != Verified.Count) {
            throw new InvalidOperationException("Choose a deployment location and unique offline checks for supported model operations.");
        }
    }

}

[Description("Execution placement and observed availability for one allowed service, operation, model and variant on this host.")]
public sealed record InferenceReadiness(
    [property: Description("Effective trust classification on this instance.")] bool IsPrivateProvider,
    [property: Description("Execution relative to this host: Host, Lan, Remote or Unknown.")] InferenceLocation Location,
    [property: Description("Whether the service requires internet, is verified offline, or has unknown dependencies.")] InferenceInternet InternetRequirement,
    [property: Description("A short-lived observation, independent of permissions and stored settings.")] InferenceState State,
    [property: Description("Safe explanation of the current status.")] string Reason,
    [property: Description("UTC time of observation, when available.")] DateTimeOffset? CheckedAtUtc = null,
    [property: Description("Exclusive end of observation validity, when available.")] DateTimeOffset? ExpiresAtUtc = null) {
    public bool Matches(bool privateOnly, bool hostOnly, bool withoutInternet, bool readyOnly) =>
        (!privateOnly || IsPrivateProvider) &&
        (!hostOnly || Location == InferenceLocation.Host) &&
        (!withoutInternet || InternetRequirement == InferenceInternet.VerifiedOffline) &&
        (!readyOnly || State == InferenceState.Ready);
}

public interface IInferenceExecutionPolicy {
    bool OfflineRequired { get; }
    bool Allows(ProviderProfile profile, AgentProviderOperationKind operation, string model, string? variant = null);
}

public interface IInferenceAvailability {
    bool Offline { get; }
    void ObserveSuccess(ProviderProfile profile, AgentProviderOperationKind operation, string model, string? variant = null);
    InferenceReadiness Inspect(ProviderProfile profile, AgentProviderOperationKind operation, string model, string? variant = null);
    Task<InferenceReadiness> CheckAsync(ProviderProfile profile, AgentProviderOperationKind operation, string model,
        string? variant, CancellationToken token);
}
