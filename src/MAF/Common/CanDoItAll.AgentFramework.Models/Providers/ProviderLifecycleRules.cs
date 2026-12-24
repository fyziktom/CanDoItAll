namespace CanDoItAll.AgentFramework.Models;

public sealed record ModelRetirement(DateOnly Shutdown, string? Replacement, string Description) {
    public string Notice(DateOnly today) {
        var status = Shutdown.CompareTo(today) switch {
            < 0 => "Scheduled retirement date passed",
            0 => "Scheduled for retirement today",
            _ => "Scheduled for retirement"
        };
        return $"{status} ({Shutdown:yyyy-MM-dd}). {Description}";
    }
}

public static class ProviderLifecycleRules {
    public static string Revision => ProviderLifecyclePackage.Bundled.Revision.ToString(System.Globalization.CultureInfo.InvariantCulture);

    public static bool IsPublicOpenAi(ProviderProfile provider) =>
        !provider.IsSourceManaged && provider is { Kind: ProviderKind.OpenAi, IsPrivateProvider: false,
            ConnectorPluginKey: "" or ProviderProfile.OpenAiConnectorKey } && IsPublicEndpoint(provider.BaseUrl);

    public static bool IsPublicEndpoint(string? address) {
        if (string.IsNullOrWhiteSpace(address)) {
            return true;
        }
        var value = address.Trim();
        return Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps &&
            uri.Host == "api.openai.com" && uri.IsDefaultPort && uri.UserInfo.Length == 0 &&
            uri.Query.Length == 0 && uri.Fragment.Length == 0 && uri.AbsolutePath is "/" or "/v1" or "/v1/" or "/v1/models" &&
            (value.Equals("https://api.openai.com", StringComparison.OrdinalIgnoreCase) ||
             value.Equals("https://api.openai.com:443", StringComparison.OrdinalIgnoreCase) ||
             value.Equals("https://api.openai.com" + uri.AbsolutePath, StringComparison.OrdinalIgnoreCase) ||
             value.Equals("https://api.openai.com:443" + uri.AbsolutePath, StringComparison.OrdinalIgnoreCase));
    }

    public static ModelRetirement? Find(ProviderProfile provider, AgentProviderOperationKind operation, string? model) =>
        IsPublicOpenAi(provider) ? FindPublic(operation, model) : null;

    public static ModelRetirement? FindPublic(AgentProviderOperationKind operation, string? model) =>
        ProviderLifecyclePackage.Bundled.Lookup(operation, model);
}
