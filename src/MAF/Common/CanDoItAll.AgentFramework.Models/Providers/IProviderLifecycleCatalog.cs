namespace CanDoItAll.AgentFramework.Models;

public interface IProviderLifecycleCatalog {
    ProviderLifecycleSnapshot Capture();
}

public sealed record ProviderLifecycleSnapshot(string Revision,
    Func<ProviderProfile, AgentProviderOperationKind, string?, ModelRetirement?> Find) {
    public string? ConfigurationError { get; init; }
    public Func<AgentProviderOperationKind, string?, ModelRetirement?> FindPublic { get; init; } = ProviderLifecycleRules.FindPublic;
}
