using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using CanDoItAll.SharedProviders.Abstractions;

namespace CanDoItAll.Modules.AgentFramework.ProviderManagement;

internal static class SharedProviderLocalTrust {
    private const string PropertyName = "sharedTrust";
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) {
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters = true,
        Converters = { new JsonStringEnumConverter<SharedProviderTrust>(allowIntegerValues: false) }
    };

    private sealed record Binding(SharedProviderTrust Trust, Guid ImportId, Guid SourceId, Guid InstanceId,
        Guid PublicationId, string Address, Guid CredentialId);

    private static Binding Bind(SharedProviderTrust trust, SharedProviderImport import, SharedProviderSource source) =>
        new(trust, import.Id, source.Id, source.RemoteInstanceId?.Value ?? Guid.Empty,
            import.RemotePublicationId.Value, source.BaseUri, source.ApiTokenSecretId);

    public static SharedProviderTrust? Read(ProviderProfile profile, SharedProviderImport import, SharedProviderSource source) {
        try {
            using var document = JsonDocument.Parse(profile.ExtraSettingsJson, new JsonDocumentOptions { AllowDuplicateProperties = false });
            if (document.RootElement.ValueKind != JsonValueKind.Object) {
                return null;
            }
            if (!document.RootElement.TryGetProperty(PropertyName, out var value)) {
                return SharedProviderTrust.Inherit;
            }
            var binding = value.Deserialize<Binding>(Options);
            return binding is not null && Enum.IsDefined(binding.Trust) && binding.InstanceId != Guid.Empty &&
                binding == Bind(binding.Trust, import, source) ? binding.Trust : null;
        } catch (JsonException) {
            return null;
        }
    }

    public static void Set(ProviderProfile profile, SharedProviderImport import, SharedProviderSource source, SharedProviderTrust trust) {
        if (!Enum.IsDefined(trust)) {
            throw new ArgumentOutOfRangeException(nameof(trust));
        }
        if (source.RemoteInstanceId is null || source.Status != SharedProviderSourceStatus.Available ||
            import.AvailabilityState != SharedProviderAvailabilityState.Available) {
            throw new InvalidOperationException("Synchronize the selected publication before changing trust.");
        }
        var settings = JsonNode.Parse(profile.ExtraSettingsJson, documentOptions: new JsonDocumentOptions { AllowDuplicateProperties = false }) as JsonObject
            ?? throw new InvalidOperationException("The local import configuration is invalid.");
        settings[PropertyName] = JsonSerializer.SerializeToNode(Bind(trust, import, source), Options);
        profile.ExtraSettingsJson = settings.ToJsonString();
    }
}
