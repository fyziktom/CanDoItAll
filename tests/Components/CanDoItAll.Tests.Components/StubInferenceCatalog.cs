using CanDoItAll.AgentFramework.Models;

namespace CanDoItAll.Tests.Components;

internal sealed class StubInferenceCatalog : IInferenceCatalog, IInferenceSelection {
    public bool Offline { get; init; }
    public bool Filtering => Offline || Filter != InferenceCatalogFilter.Automatic;
    public event Action? Changed;
    public InferenceCatalogFilter Filter {
        get;
        set {
            field = value;
            Changed?.Invoke();
        }
    }

    public int Reads { get; private set; }

    public Task<IInferenceSelection> ReadAsync(CancellationToken cancellationToken, InferenceAudience audience = InferenceAudience.Agents) {
        Reads++;
        return Task.FromResult<IInferenceSelection>(this);
    }

    public bool Includes(Guid? providerId, AgentProviderOperationKind operation, string? model) => true;

    public Task RefreshAsync(CancellationToken cancellationToken) =>
        Task.FromException(new InvalidOperationException("Private provider diagnostics"));
}
