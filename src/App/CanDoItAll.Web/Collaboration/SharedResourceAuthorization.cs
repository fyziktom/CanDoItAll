using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.Modules.Workspace.ApiAccess;

namespace CanDoItAll.Web.Collaboration;

internal sealed record SharedResourceAccess(bool PublishedCatalog, IReadOnlyDictionary<Guid, AccountResourceRights> Direct,
    IReadOnlySet<SharedAutomationDependency> Dependencies) {
    public bool Has(Guid id, AccountResourceRights rights) => (Direct.GetValueOrDefault(id) & rights) == rights;
    public bool CanReadPublication(Guid id, Guid? version) => PublishedCatalog || Has(id, AccountResourceRights.Read) ||
        Dependencies.Any(row => row.Definition == id && row.Version == version);
}

internal sealed class SharedResourceAuthorization(SharedProjectWebSession session, IApiUserStore accounts, ICanonicalRuntimeDatabase database,
    SharedProjectStructure structure) {
    internal Guid ProfileId => database.Profile.Profile.Id;

    public async Task<SharedResourceAccess> ReadAsync(AccountResourceKind kind, CancellationToken token) {
        var actor = await session.RequireAccountAsync(token);
        var profile = database.Profile.Profile.Id;
        var user = (await accounts.ReadAsync(token)).SingleOrDefault(row => row.Id == actor.UserId && row.CanSignIn) ?? throw new UnauthorizedAccessException();
        var ceiling = SharedAccountGrants.ModuleRights(actor.Scopes, kind);
        var direct = user.ResourceGrants.Where(row => row.ProfileId == profile && row.Kind == kind && (row.Rights & ceiling) != 0)
            .ToDictionary(row => row.ResourceId, row => row.Rights & ceiling);
        var browse = ceiling.HasFlag(AccountResourceRights.Read) && actor.Scopes.Contains(ApiAccessScopeNames.BrowsePublishedDefinitions);
        IReadOnlySet<SharedAutomationDependency> dependencies = new HashSet<SharedAutomationDependency>();
        if (kind != AccountResourceKind.Agent && actor.Scopes.Contains(ApiAccessScopeNames.ReadProjects)) {
            var dependencyKind = kind == AccountResourceKind.Workflow ? ProjectAutomationKind.Workflow : ProjectAutomationKind.Process;
            dependencies = await structure.DependenciesAsync(dependencyKind, token);
        }
        return new(browse, direct, dependencies);
    }
}
