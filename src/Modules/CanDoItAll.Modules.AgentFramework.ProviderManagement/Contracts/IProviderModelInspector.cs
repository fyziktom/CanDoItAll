using CanDoItAll.AgentFramework.Models;

namespace CanDoItAll.Modules.AgentFramework.ProviderManagement;

public enum ProviderInventoryStatus { Complete, Partial, Unavailable, AccessDenied, Throttled, Unsupported }

public sealed record ProviderInventoryModel(string Id, DateOnly? Shutdown = null, string? Digest = null, bool HasShutdownDate = false);

public sealed record ProviderInventory(ProviderInventoryStatus Status, IReadOnlyList<ProviderInventoryModel> Models, DateTimeOffset CheckedAtUtc) {
    public IReadOnlyList<VoiceCatalogModel> SpeechModels { get; init; } = [];
}

public interface IProviderModelInspector {
    Task<ProviderInventory> InspectAsync(Guid providerId, Guid expectedConcurrencyToken,
        Func<CancellationToken, ValueTask> revalidate, CancellationToken token);
}
