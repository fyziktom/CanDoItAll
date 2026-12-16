using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.Workspace.ApiAccess;
using CanDoItAll.SharedKernel;

namespace CanDoItAll.Web.Collaboration;

internal sealed class SharedRunCosts(SharedProjectWebSession session, SharedProjectPortfolio portfolio) {
    private static bool CanAllocate(SharedProjectSummary project) =>
        project.EffectiveFeatures.HasFlag(ProjectWorkspaceFeatures.EditStructure | ProjectWorkspaceFeatures.ManagerSummary);

    internal async Task<IReadOnlyList<SharedProjectSummary>> OptionsAsync(CancellationToken token) {
        var account = await session.RequireAccountAsync(token);
        if (!account.Scopes.Contains(ApiAccessScopeNames.ReadProjects)) {
            return [];
        }
        return (await portfolio.ListAsync(token)).Where(CanAllocate).OrderBy(item => item.Name).ToArray();
    }

    internal async Task RequireAsync(ProjectCostScope? target, Guid account, CancellationToken token) {
        if (target is null) {
            return;
        }
        var current = await portfolio.RequireProjectAsync(target.ProjectId, token);
        if (target.LifetimeId != current.LifetimeId || !CanAllocate(current) ||
            (await session.RequireAccountAsync(token)).UserId != account) {
            throw new UnauthorizedAccessException();
        }
    }
}
