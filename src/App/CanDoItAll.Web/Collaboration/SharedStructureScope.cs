using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.Modules.Workspace.ApiAccess;

namespace CanDoItAll.Web.Collaboration;

internal sealed class SharedStructureScope {
    public ProjectStructureMemberAccess? Current { get; set; }
}

internal sealed class SharedStructureReader(SharedProjectPortfolio portfolio, SharedProjectStructure structure,
    SharedProjectWebSession session, ICanonicalRuntimeDatabase database, SharedProjectFileAccess files, SharedStructureScope scope) {

    public async Task<ProjectStructureMemberAccess> ObserveAsync(Guid projectId, CancellationToken token) {
        var actor = await session.RequireAccountAsync(token);
        var project = await portfolio.RequireProjectAsync(projectId, token);
        token.ThrowIfCancellationRequested();
        var admission = new ProjectWriteAdmission(database.Profile.Profile.Id, project.Id, project.LifetimeId);
        if (scope.Current is { Active: true } current && current.Project == admission && current.Features == project.EffectiveFeatures &&
            await current.HasCurrentFilesAsync(files, token)) {
            return current;
        }
        token.ThrowIfCancellationRequested();
        scope.Current?.Retire();
        var scopes = actor.Scopes;
        scope.Current = new(portfolio, structure, admission, project.EffectiveFeatures, scopes.Contains(ApiAccessScopeNames.ReadAgents),
            scopes.Contains(ApiAccessScopeNames.OperateSharedWorkspace) && scopes.Contains(ApiAccessScopeNames.ReadCrmHr) && scopes.Contains(ApiAccessScopeNames.WriteCrmHr));
        return scope.Current;
    }
}
