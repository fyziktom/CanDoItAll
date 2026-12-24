using System.Text.Json;
using System.Text.Json.Nodes;

namespace CanDoItAll.AgentFramework.Models;

public sealed record ProviderSeedOrigin(Guid TemplateId, string Revision, string DefaultModel) {
    private const string PropertyName = "providerSeedOrigin";
    private const string TemplateRevision = "2026-12-24.1";

    public static string RecordCreation(string configurationJson, Guid templateId, string defaultModel) {
        var configuration = JsonNode.Parse(configurationJson)!.AsObject();
        configuration[PropertyName] = JsonSerializer.SerializeToNode(
            new ProviderSeedOrigin(templateId, TemplateRevision, defaultModel), JsonSerializerOptions.Web);
        return configuration.ToJsonString();
    }

    public static ProviderSeedOrigin? Read(ProviderProfile provider) {
        if (provider.IsSourceManaged || string.IsNullOrWhiteSpace(provider.ConfigurationJson)) {
            return null;
        }
        try {
            using var json = JsonDocument.Parse(provider.ConfigurationJson);
            if (json.RootElement.ValueKind == JsonValueKind.Object &&
                json.RootElement.TryGetProperty(PropertyName, out var node) &&
                node.Deserialize<ProviderSeedOrigin>(JsonSerializerOptions.Web) is { } origin &&
                origin.TemplateId == provider.Id && !string.IsNullOrWhiteSpace(origin.Revision) &&
                !string.IsNullOrWhiteSpace(origin.DefaultModel)) {
                return origin;
            }
        } catch (JsonException) {
            return null;
        }
        return null;
    }
}
