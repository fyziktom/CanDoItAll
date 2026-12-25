namespace CanDoItAll.AgentFramework.Models;

public enum InferenceCatalogFilter {
    Automatic,
    Host,
    WithoutInternet,
    Private
}

public enum InferenceAudience {
    Agents,
    SimpleChats,
    Conversations,
    Workflows
}

public interface IInferenceCatalog {
    bool Offline { get; }
    InferenceCatalogFilter Filter { get; set; }
    bool Filtering { get; }
    event Action? Changed;
    Task<IInferenceSelection> ReadAsync(CancellationToken cancellationToken, InferenceAudience audience = InferenceAudience.Agents);
    Task RefreshAsync(CancellationToken cancellationToken);
}

public interface IInferenceSelection {
    bool Includes(Guid? providerId, AgentProviderOperationKind operation, string? model);
}

public static class InferencePlacement {
    public static bool RemoteModel(string model) => model.EndsWith(":cloud", StringComparison.OrdinalIgnoreCase) ||
        model.EndsWith("-cloud", StringComparison.OrdinalIgnoreCase);

    public static bool RequiresInternet(ProviderKind kind, string endpoint, string model) =>
        kind == ProviderKind.AzureOpenAi ||
        kind == ProviderKind.OpenAi && ProviderLifecycleRules.IsPublicEndpoint(endpoint) ||
        kind == ProviderKind.Ollama && RemoteModel(model) ||
        Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) &&
        (uri.Host.Equals("api.openai.com", StringComparison.OrdinalIgnoreCase) ||
         uri.Host.Equals("ollama.com", StringComparison.OrdinalIgnoreCase) ||
         uri.Host.EndsWith(".ollama.com", StringComparison.OrdinalIgnoreCase));

    public static InferenceReadiness Describe(ProviderProfile profile, AgentProviderOperationKind operation, string model,
        string? variant, DateTimeOffset now) {
        var disabled = !profile.IsEnabled || !InferenceServices.Allows(profile, operation, model);
        if (!profile.IsSourceManaged && RequiresInternet(profile.Kind, profile.BaseUrl, model)) {
            return new(profile.IsPrivateProvider, InferenceLocation.Remote, InferenceInternet.Required,
                disabled ? InferenceState.Unavailable : InferenceState.Unknown, disabled ? "Service disabled" : "Internet required");
        }
        var deployment = InferenceDeployment.Read(profile.ConfigurationJson);
        var matches = string.Equals(deployment.Endpoint?.TrimEnd('/'), profile.BaseUrl.TrimEnd('/'), StringComparison.Ordinal);
        var location = matches ? deployment.Location : InferenceLocation.Unknown;
        if (profile.IsSourceManaged && location == InferenceLocation.Host) {
            location = InferenceLocation.Unknown;
        }
        var proof = location is InferenceLocation.Host or InferenceLocation.Lan
            ? deployment.Verified.FirstOrDefault(item => item.Operation == operation && item.Model == model && item.Variant == variant &&
                item.VerifiedAtUtc <= now)
            : null;
        var dependency = proof is not null ? InferenceInternet.VerifiedOffline :
            location == InferenceLocation.Remote ? InferenceInternet.Required : InferenceInternet.Unknown;
        return new(profile.IsPrivateProvider, location, dependency, disabled ? InferenceState.Unavailable : InferenceState.Unknown,
            disabled ? "Service disabled" : "Availability has not been checked");
    }
}
