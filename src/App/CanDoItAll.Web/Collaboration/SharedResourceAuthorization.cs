using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.Modules.Workspace.ApiAccess;

namespace CanDoItAll.Web.Collaboration;

internal sealed record SharedResourceAccess(bool PublishedCatalog, IReadOnlyDictionary<Guid, AccountResourceRights> Direct,
    IReadOnlySet<SharedAutomationDependency> Dependencies) {
    public required Guid AccountId { get; init; }
    public IReadOnlyDictionary<Guid, AccountResourceRights>? LinkedGrants { get; init; }

    public bool Has(Guid id, AccountResourceRights rights) => (Direct.GetValueOrDefault(id) & rights) == rights;
    public bool CanReadPublication(Guid id, Guid? version) => PublishedCatalog || Has(id, AccountResourceRights.Read) ||
        Dependencies.Any(row => row.Definition == id && row.Version == version);
}

internal sealed class SharedResourceAuthorization(SharedProjectWebSession session, IApiUserStore accounts, ICanonicalRuntimeDatabase database,
    SharedProjectStructure structure) {
    internal Guid ProfileId => database.Profile.Profile.Id;

    public async Task<SharedResourceAccess> ReadAsync(AccountResourceKind kind, CancellationToken token, Guid? projectId = null, bool directOnly = false) {
        var actor = await session.RequireAccountAsync(token);
        var profile = database.Profile.Profile.Id;
        var user = (await accounts.ReadAsync(token)).SingleOrDefault(row => row.Id == actor.UserId && row.CanSignIn) ?? throw new UnauthorizedAccessException();
        var ceiling = AccountResourceAccess.ModuleRights(actor.Scopes, kind);
        var direct = user.ResourceGrants.Where(row => row.ProfileId == profile && row.Kind == kind && (row.Rights & ceiling) != 0)
            .ToDictionary(row => row.ResourceId, row => row.Rights & ceiling);
        if (directOnly) {
            return new(false, direct, new HashSet<SharedAutomationDependency>()) { AccountId = user.Id };
        }
        if (projectId is { } project) {
            if (kind != AccountResourceKind.Process) {
                throw new ArgumentException("The project process catalog accepts process definitions only.", nameof(kind));
            }
            var graph = await structure.ReadAsync(project, token);
            var linked = graph.Nodes.Select(node => node.Definition).OfType<SharedAutomationDependency>()
                .Where(link => link.Kind == ProjectAutomationKind.Process).ToHashSet();
            // The project always opens its published dependency. A direct grant also permits a separate visit to the current definition.
            var definitions = linked.Select(link => link.Definition).ToHashSet();
            return new(false, new Dictionary<Guid, AccountResourceRights>(), linked) {
                AccountId = user.Id,
                LinkedGrants = direct.Where(pair => definitions.Contains(pair.Key)).ToDictionary()
            };
        }
        var browse = ceiling.HasFlag(AccountResourceRights.Read) && actor.Scopes.Contains(ApiAccessScopeNames.BrowsePublishedDefinitions);
        IReadOnlySet<SharedAutomationDependency> dependencies = new HashSet<SharedAutomationDependency>();
        if (kind != AccountResourceKind.Agent && actor.Scopes.Contains(ApiAccessScopeNames.ReadProjects)) {
            var dependencyKind = kind == AccountResourceKind.Workflow ? ProjectAutomationKind.Workflow : ProjectAutomationKind.Process;
            dependencies = await structure.DependenciesAsync(dependencyKind, token);
        }
        return new(browse, direct, dependencies) { AccountId = user.Id };
    }
}
