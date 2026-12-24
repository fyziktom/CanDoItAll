using CanDoItAll.AgentFramework.ProviderHistory;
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

internal sealed class SharedResourceAuthorization(SharedProjectWebSession session, ICanonicalRuntimeDatabase database,
    SharedProjectStructure structure) {
    internal Guid ProfileId => database.Profile.Profile.Id;

    internal async Task<(Guid AccountId, HistoryCaller Caller)> RequireAgentExecutionAsync(Guid agentId, CancellationToken token) {
        var (account, caller) = await session.RequireAgentSessionAsync(token);
        var rights = AccountResourceAccess.Direct(account, ProfileId, AccountResourceKind.Agent).GetValueOrDefault(agentId);
        if (account.UserId is not { } id || !rights.HasFlag(AccountResourceRights.Read | AccountResourceRights.Execute)) {
            throw new UnauthorizedAccessException();
        }
        return (id, caller);
    }

    internal static bool CanInspectCapabilities(ApiSessionIdentity account) =>
        account.Scopes.Contains(ApiAccessScopeNames.OperateSharedWorkspace) && account.Scopes.Contains(ApiAccessScopeNames.ReadAgents);

    internal async Task<bool> CanEditVoiceAsync(CancellationToken token) =>
        (await session.RequireAccountAsync(token)).Scopes.Contains(ApiAccessScopeNames.OperateSharedWorkspace);

    internal async Task RequireCapabilityInspectionAsync(CancellationToken token) {
        if (!CanInspectCapabilities(await session.RequireAccountAsync(token))) {
            throw new UnauthorizedAccessException();
        }
    }

    public async Task<SharedResourceAccess> ReadAsync(AccountResourceKind kind, CancellationToken token, Guid? projectId = null, bool directOnly = false) {
        var actor = await session.RequireAccountAsync(token);
        var accountId = actor.UserId ?? throw new UnauthorizedAccessException();
        var direct = AccountResourceAccess.Direct(actor, ProfileId, kind);
        if (directOnly) {
            return new(false, direct, new HashSet<SharedAutomationDependency>()) { AccountId = accountId };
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
                AccountId = accountId,
                LinkedGrants = direct.Where(pair => definitions.Contains(pair.Key)).ToDictionary()
            };
        }
        var browse = actor.Scopes.Contains(ApiAccessScopeNames.BrowsePublishedDefinitions) &&
            AccountResourceAccess.ModuleRights(actor.Scopes, kind).HasFlag(AccountResourceRights.Read);
        IReadOnlySet<SharedAutomationDependency> dependencies = new HashSet<SharedAutomationDependency>();
        if (kind != AccountResourceKind.Agent && actor.Scopes.Contains(ApiAccessScopeNames.ReadProjects)) {
            var dependencyKind = kind == AccountResourceKind.Workflow ? ProjectAutomationKind.Workflow : ProjectAutomationKind.Process;
            dependencies = await structure.DependenciesAsync(dependencyKind, token);
        }
        return new(browse, direct, dependencies) { AccountId = accountId };
    }
}
