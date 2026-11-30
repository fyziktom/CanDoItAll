namespace CanDoItAll.AgentFramework.Core;

public interface IIndexedWorkspaceReadGuard {
    bool HasExplicitStarterPolicy { get; }
    Task EnsureReadyAsync(bool requireSummaryIndex = false, CancellationToken cancellationToken = default);
}
