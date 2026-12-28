using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace CanDoItAll.AgentFramework.Models;

public enum ProviderCatalogCategory {
    Automatic,
    Local,
    Private,
    Online
}

public static class ProviderCatalogGrouping {
    public const string Property = "providerCatalogCategory";

    public static ProviderCatalogCategory Read(string? configurationJson) => ReadCategory(Parse(configurationJson));

    public static bool TryRead(string? configurationJson, out ProviderCatalogCategory category) =>
        TryRead(configurationJson, out category, out _);

    public static bool TryRead(string? configurationJson, out ProviderCatalogCategory category, out bool hasOtherSettings) {
        try {
            var settings = Parse(configurationJson);
            category = ReadCategory(settings);
            hasOtherSettings = settings.Count > (settings.ContainsKey(Property) ? 1 : 0);
            return true;
        } catch (InvalidOperationException) {
            category = ProviderCatalogCategory.Automatic;
            hasOtherSettings = false;
            return false;
        }
    }

    public static string Write(string? configurationJson, ProviderCatalogCategory category) {
        if (!Enum.IsDefined(category)) {
            throw new ArgumentOutOfRangeException(nameof(category));
        }
        var settings = Parse(configurationJson);
        ReadCategory(settings);
        if (category == ProviderCatalogCategory.Automatic) {
            settings.Remove(Property);
        } else {
            settings[Property] = category.ToString();
        }
        return settings.ToJsonString();
    }

    public static ProviderCatalogCategory Resolve(ProviderProfile profile) {
        var remote = profile.IsPrivateProvider ? ProviderCatalogCategory.Private : ProviderCatalogCategory.Online;
        if (profile.IsSourceManaged) {
            return remote;
        }
        if (TryRead(profile.ConfigurationJson, out var category) && category != ProviderCatalogCategory.Automatic) {
            return category;
        }
        if (InferencePlacement.RequiresInternet(profile.Kind, profile.BaseUrl, profile.DefaultModel)) {
            return ProviderCatalogCategory.Online;
        }
        switch (Location(profile)) {
            case InferenceLocation.Host:
                return ProviderCatalogCategory.Local;
            case InferenceLocation.Lan:
                return ProviderCatalogCategory.Private;
            case InferenceLocation.Remote:
                return remote;
        }
        if (!Uri.TryCreate(profile.BaseUrl, UriKind.Absolute, out var endpoint)) {
            return remote;
        }
        if (endpoint.IsLoopback) {
            return ProviderCatalogCategory.Local;
        }
        return IPAddress.TryParse(endpoint.DnsSafeHost, out var address) &&
            (address.IsIPv6UniqueLocal || address.GetAddressBytes() is [10, _, _, _] or [192, 168, _, _] or [172, >= 16 and <= 31, _, _])
            ? ProviderCatalogCategory.Private : remote;
    }

    private static InferenceLocation Location(ProviderProfile profile) {
        try {
            var deployment = InferenceDeployment.Read(profile.ConfigurationJson);
            return deployment.Endpoint?.TrimEnd('/') == profile.BaseUrl.TrimEnd('/') ? deployment.Location : InferenceLocation.Unknown;
        } catch (InvalidOperationException) {
            // Keep malformed profiles reachable for repair. The editor and save service report the invalid settings.
            return InferenceLocation.Unknown;
        }
    }

    private static JsonObject Parse(string? configurationJson) {
        if (string.IsNullOrWhiteSpace(configurationJson)) {
            return new();
        }
        try {
            return JsonNode.Parse(configurationJson, documentOptions: new() { AllowDuplicateProperties = false }) as JsonObject
                ?? throw new InvalidOperationException("Provider configuration must be a JSON object.");
        } catch (JsonException) {
            throw new InvalidOperationException("Provider configuration must be valid JSON with unique properties.");
        }
    }

    private static ProviderCatalogCategory ReadCategory(JsonObject settings) {
        if (!settings.TryGetPropertyValue(Property, out var node)) {
            return ProviderCatalogCategory.Automatic;
        }
        if (node is JsonValue value && value.TryGetValue<string>(out var text) &&
            Enum.TryParse<ProviderCatalogCategory>(text, true, out var category) && Enum.IsDefined(category) &&
            category.ToString().Equals(text, StringComparison.OrdinalIgnoreCase)) {
            return category;
        }
        throw new InvalidOperationException($"Invalid {Property}. Choose Local, Private or Online, or remove the property for automatic grouping.");
    }
}
