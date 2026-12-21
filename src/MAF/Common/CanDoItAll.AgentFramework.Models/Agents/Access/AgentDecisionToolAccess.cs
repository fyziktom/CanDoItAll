using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace CanDoItAll.AgentFramework.Models;

[Description("Optional decision tool pinned to one provider, model, protocol and endpoint.")]
public sealed record AgentDecisionToolAccess(
    [property: Description("Single permitted route. A null target disables the tool.")] DecisionTarget? Target = null,
    [property: Description("Allow input transfer and charges on this specific non-local route.")] bool AllowExternal = false,
    [property: Description("Endpoint pinned by the server on save. An existing pin must still match.")] string? Endpoint = null) {
    public DecisionModelBinding? Resolve(ProviderProfile profile) {
        if (Target is null || DecisionModelPolicy.Resolve(profile, Target) is not { } binding ||
            binding.Endpoint != Endpoint || AllowExternal == binding.LocalOnly) {
            return null;
        }
        return binding;
    }
}

public static class AgentDecisionToolMetadata {
    private const string Section = "decisionTool";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) {
        AllowDuplicateProperties = false,
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true
    };

    public static AgentDecisionToolAccess Read(string? configuration) {
        if (string.IsNullOrWhiteSpace(configuration)) {
            return new();
        }
        try {
            using var root = JsonDocument.Parse(configuration, new JsonDocumentOptions { AllowDuplicateProperties = false });
            if (root.RootElement.ValueKind == JsonValueKind.Object && root.RootElement.TryGetProperty(Section, out var node) &&
                node.Deserialize<AgentDecisionToolAccess>(Json) is { Target: { } target, Endpoint.Length: > 0 } access &&
                target.ProviderProfileId != Guid.Empty && DecisionModelPolicy.ValidModel(target.Model) && Enum.IsDefined(target.Protocol)) {
                return access;
            }
        } catch (JsonException) {
            return new();
        }
        return new();
    }

    public static string Write(string configuration, AgentDecisionToolAccess? access, IReadOnlyList<ProviderProfile> providers) {
        var root = string.IsNullOrWhiteSpace(configuration) ? new JsonObject()
            : JsonNode.Parse(configuration)?.AsObject() ?? throw new JsonException("Expected an agent configuration object.");
        if (access?.Target is not { } target) {
            root.Remove(Section);
            return root.ToJsonString();
        }
        var provider = providers.SingleOrDefault(item => item.Id == target.ProviderProfileId);
        if (provider is null || DecisionModelPolicy.Resolve(provider, target) is not { } binding ||
            access.Endpoint is not null && binding.Endpoint != access.Endpoint) {
            throw new InvalidOperationException("The decision tool target has changed or is unavailable. Review the Decisions tab.");
        }
        if (binding.LocalOnly == access.AllowExternal) {
            throw new InvalidOperationException("Review the allowed data transfer for this decision provider on the Decisions tab.");
        }
        root[Section] = JsonSerializer.SerializeToNode(access with { Endpoint = binding.Endpoint }, Json);
        return root.ToJsonString();
    }
}
