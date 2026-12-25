using System.Text.Json;
using System.Text.Json.Nodes;

namespace CanDoItAll.AgentFramework.Models;

public sealed record DecisionModelBinding(
    string Model, DecisionProtocol Protocol, string Endpoint, bool SupportsImages = false, bool LocalOnly = false,
    bool DecisionOnly = false, DateTimeOffset? VerifiedAtUtc = null);

public static class DecisionModelPolicy {
    public const string PropertyName = "decisionModels";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) {
        AllowDuplicateProperties = false,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter<DecisionProtocol>(allowIntegerValues: false) }
    };

    public static IReadOnlyList<DecisionModelBinding> Read(string configuration) {
        if (string.IsNullOrWhiteSpace(configuration)) {
            return [];
        }
        using var doc = JsonDocument.Parse(configuration, new JsonDocumentOptions { AllowDuplicateProperties = false });
        if (doc.RootElement.ValueKind != JsonValueKind.Object) {
            throw new JsonException("Provider configuration must be a JSON object.");
        }
        if (!doc.RootElement.TryGetProperty(PropertyName, out var node)) {
            return [];
        }
        var bindings = node.Deserialize<DecisionModelBinding[]>(Json);
        if (bindings is null || bindings.Length > 512 ||
            bindings.Any(binding => binding is null || !ValidModel(binding.Model) || !Enum.IsDefined(binding.Protocol) ||
                !Uri.TryCreate(binding.Endpoint, UriKind.Absolute, out var endpoint) || endpoint.Scheme is not ("https" or "http") ||
                endpoint.UserInfo.Length > 0 || endpoint.Query.Length > 0 || endpoint.Fragment.Length > 0 ||
                binding.DecisionOnly && (binding.Protocol == DecisionProtocol.StructuredChat ||
                    bindings.Any(other => other is { Protocol: DecisionProtocol.StructuredChat } &&
                        string.Equals(other.Model, binding.Model, StringComparison.OrdinalIgnoreCase))) ||
                binding.LocalOnly && (binding.Protocol != DecisionProtocol.Ollama || !CanBeLocal(binding.Endpoint, binding.Model))) ||
            bindings.DistinctBy(binding => (binding.Model, binding.Protocol)).Count() != bindings.Length) {
            throw new JsonException("Invalid or duplicate decision model configuration.");
        }
        return bindings;
    }

    public static string Write(string configuration, IReadOnlyList<DecisionModelBinding> bindings) {
        var node = string.IsNullOrWhiteSpace(configuration) ? new JsonObject() : JsonNode.Parse(configuration)?.AsObject()
            ?? throw new JsonException("Provider configuration must be an object.");
        if (bindings.Count == 0) {
            node.Remove(PropertyName);
        } else {
            node[PropertyName] = JsonSerializer.SerializeToNode(bindings, Json);
        }
        var result = node.ToJsonString();
        Read(result);
        return result;
    }

    public static IReadOnlyList<DecisionTarget> Targets(ProviderProfile profile) =>
        Effective(profile).Select(binding => new DecisionTarget(profile.Id, binding.Model, binding.Protocol)).ToArray();

    public static bool Supports(ProviderProfile profile, DecisionTarget target) => Resolve(profile, target) is not null;

    public static bool SupportsChat(ProviderProfile profile, string model) {
        if (profile.Purpose == ProviderProfilePurpose.Voice ||
            InferenceServices.Read(profile.ConfigurationJson) is not null &&
            !InferenceServices.Allows(profile, AgentProviderOperationKind.CompleteChat, model)) {
            return false;
        }
        if (string.IsNullOrEmpty(profile.ConfigurationJson) ||
            !profile.ConfigurationJson.Contains(PropertyName, StringComparison.Ordinal) &&
            !profile.ConfigurationJson.Contains("\\u", StringComparison.Ordinal)) {
            return true;
        }

        try {
            return SupportsChat(Read(profile.ConfigurationJson), model);
        } catch (JsonException) {
            return false;
        }
    }

    public static bool SupportsChat(IReadOnlyList<DecisionModelBinding> bindings, string model) =>
        !bindings.Any(binding => binding.DecisionOnly && string.Equals(binding.Model, model?.Trim(), StringComparison.OrdinalIgnoreCase));

    public static bool IsLocal(ProviderProfile profile, DecisionTarget target) => Resolve(profile, target)?.LocalOnly == true;

    public static DecisionModelBinding? Resolve(ProviderProfile profile, DecisionTarget target) =>
        profile.Id != target.ProviderProfileId ? null : Effective(profile).FirstOrDefault(binding =>
            binding.Model == target.Model && binding.Protocol == target.Protocol);

    public static bool CanBeLocal(string endpoint, string model) =>
        Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" && uri.IsLoopback &&
        uri.Host is "127.0.0.1" or "[::1]" or "localhost" && uri.UserInfo.Length == 0 &&
        uri.PathAndQuery == "/" && string.IsNullOrEmpty(uri.Fragment) &&
        !model.EndsWith(":cloud", StringComparison.OrdinalIgnoreCase) &&
        !model.EndsWith("-cloud", StringComparison.OrdinalIgnoreCase);

    public static bool ValidModel(string model) => !string.IsNullOrWhiteSpace(model) && model.Length <= 256 &&
        model == model.Trim() && !model.Any(char.IsControl);

    public static DecisionModelBinding? PublishedBinding(ProviderProfile profile, string model) {
        if (profile.IsSourceManaged) {
            return null;
        }
        var matches = Effective(profile).Where(binding => binding.Model == model).Take(2).ToArray();
        return matches is [{ Protocol: DecisionProtocol.Ollama or DecisionProtocol.OpenAI } binding] ? binding : null;
    }

    public static IEnumerable<DecisionModelBinding> Effective(ProviderProfile profile) {
        if (profile.IsSourceManaged) {
            return Imported(profile);
        }
        if (profile.Id == Guid.Empty || !profile.IsEnabled || profile.Purpose != ProviderProfilePurpose.Chat ||
            profile.FeatureConstraints is not null || profile.ModelSelectionConstraint is not null ||
            profile.CredentialBinding is not null || profile.NetworkAccessPolicy != ProviderNetworkAccessPolicy.Default ||
            profile.Kind is not (ProviderKind.Ollama or ProviderKind.OpenAi)) {
            return [];
        }

        IReadOnlyList<DecisionModelBinding> bindings;
        try {
            bindings = Read(profile.ConfigurationJson);
        } catch (JsonException) {
            return [];
        }
        return bindings.Where(binding =>
            binding.Endpoint.TrimEnd('/') == profile.BaseUrl.Trim().TrimEnd('/') &&
            (binding.Model == profile.DefaultModel || profile.SuggestedModels.Contains(binding.Model, StringComparer.Ordinal) ||
                InferenceServices.Read(profile.ConfigurationJson) is not null) &&
            (binding.Protocol == DecisionProtocol.StructuredChat ||
                profile.Kind == ProviderKind.Ollama && binding.Protocol == DecisionProtocol.Ollama ||
                profile.Kind == ProviderKind.OpenAi && binding.Protocol == DecisionProtocol.OpenAI));
    }

    private static IEnumerable<DecisionModelBinding> Imported(ProviderProfile profile) {
        if (profile.Id == Guid.Empty || !profile.IsEnabled || profile.Kind != ProviderKind.OpenAi ||
            profile.SharedMedia is not { DecisionProtocol: DecisionProtocol.Ollama or DecisionProtocol.OpenAI } route ||
            profile.ModelSelectionConstraint is null || profile.NetworkAccessPolicy == ProviderNetworkAccessPolicy.Default ||
            profile.CredentialBinding is not { Purpose: ProviderCredentialPurpose.SourceAccessToken, ConsumerKind: ProviderCredentialConsumerKind.Source }) {
            return [];
        }
        return InferenceServices.Models(profile, AgentProviderOperationKind.Decide)
            .Where(model => route.Models.Contains(model, StringComparer.Ordinal) &&
                !InferenceServices.Allows(profile, AgentProviderOperationKind.CompleteChat, model))
            .Select(model => new DecisionModelBinding(model, route.DecisionProtocol.Value, profile.BaseUrl, DecisionOnly: true));
    }
}
