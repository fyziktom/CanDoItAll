using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Workflows.Abstractions;
using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.Workspace.ApiAccess;
using CanDoItAll.Processes.Application;
using CanDoItAll.Processes.Projections;
using static CanDoItAll.Modules.Workspace.ApiAccess.ApiAccessScopeNames;

namespace CanDoItAll.Web.Collaboration;

internal sealed record WorkforceAccountChoice(Guid Person, string Name, string UserName, bool External);
internal sealed record AccountGrantTarget(Guid Id, string Name, AccountResourceRights Ceiling, AccountResourceRights Assigned,
    string? Description = null, string? Advisory = null);
internal sealed record AgentGrantGroup(Guid? TeamId, string Name, IReadOnlySet<Guid> Members, IReadOnlySet<Guid> Snapshot);
internal sealed record AccountGrantEditor(Guid AccountId, string DisplayName, long Version, ApiUserAuthorityGeneration Generation, bool Administrator,
    Guid Profile, AccountResourceKind? Kind, ProjectWorkspaceFeatures ProjectCeiling, IReadOnlyList<SharedProjectSummary> Projects,
    IReadOnlyDictionary<Guid, ProjectMemberRole> Memberships, IReadOnlyList<AccountGrantTarget> Targets, IReadOnlyList<AgentGrantGroup> Groups, AccountResourceRights RecipientRights);

internal sealed class SharedAccountGrants(IApiUserStore accounts, SharedProjectWebSession session, SharedProjectPortfolio projects,
    ICanonicalRuntimeDatabase database, IWorkflowCatalogSearchService workflows, ProcessDefinitionCatalogProjectionService processes,
    IAgentFrameworkWorkspaceService agents, TimeProvider clock, ILogger<SharedAccountGrants> log) {
    private const AccountResourceRights All = AccountResourceRights.Read | AccountResourceRights.Edit | AccountResourceRights.Execute | AccountResourceRights.Delegate;
    internal Guid Profile => database.Profile.Profile.Id;

    internal static AccountResourceRights ModuleRights(IReadOnlyList<string> scopes, AccountResourceKind kind) {
        var (read, write, execute) = kind switch {
            AccountResourceKind.Agent => (ReadAgents, WriteAgents, ExecuteAgents),
            AccountResourceKind.Process => (ReadProcesses, WriteProcesses, ExecuteProcesses),
            AccountResourceKind.Workflow => (ReadWorkflows, WriteWorkflows, ExecuteWorkflows),
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
        return !scopes.Contains(read) ? AccountResourceRights.None : AccountResourceRights.Read |
            (scopes.Contains(write) ? AccountResourceRights.Edit : 0) | (scopes.Contains(execute) ? AccountResourceRights.Execute : 0) |
            (scopes.Contains(DelegateWorkspaceAccess) ? AccountResourceRights.Delegate : 0);
    }

    internal static AccountResourceRights Rights(ApiUserRecord user, Guid profile, AccountResourceKind kind, Guid id) =>
        (user.ResourceGrants.SingleOrDefault(row => row.ProfileId == profile && row.Kind == kind && row.ResourceId == id)?.Rights ?? 0) &
        ModuleRights(user.AllowedScopes, kind);

    internal async Task<IReadOnlyList<WorkforceAccountChoice>> FindWorkforceAsync(string search, int offset, CancellationToken token) {
        var actor = await session.RequireAccountAsync(token);
        if (!actor.Scopes.Contains(DelegateWorkspaceAccess) || search.Length > 128 || offset < 0) {
            throw new UnauthorizedAccessException();
        }
        var users = await accounts.ReadAsync(token);
        return users.Where(user => user.CanSignIn && user.Id != actor.UserId && user.WorkforcePartyId.HasValue &&
                (user.DisplayName.Contains(search, StringComparison.OrdinalIgnoreCase) || user.UserName.Contains(search, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(user => user.DisplayName, StringComparer.OrdinalIgnoreCase).ThenBy(user => user.Id).Skip(offset).Take(25)
            .Select(user => new WorkforceAccountChoice(user.WorkforcePartyId!.Value, user.DisplayName, user.UserName, user.ExternalWorkforce)).ToArray();
    }

    internal async Task<AccountGrantEditor> OpenAsync(Guid id, bool byParty, AccountResourceKind? kind, string search, CancellationToken token) {
        var actor = await session.RequireAccountAsync(token);
        if (!actor.IsAdministrator && !actor.Scopes.Contains(DelegateWorkspaceAccess)) {
            throw new UnauthorizedAccessException();
        }
        var snapshot = await accounts.ReadSnapshotAsync(token);
        var user = snapshot.Users.SingleOrDefault(row => byParty ? row.WorkforcePartyId == id && !row.WorkforcePending : row.Id == id)
            ?? throw new KeyNotFoundException();
        var manager = actor.IsAdministrator ? null : snapshot.Users.Single(row => row.Id == actor.UserId && row.CanSignIn);
        if (!user.CanSignIn || manager?.Id == user.Id || search.Length > 200) {
            throw new UnauthorizedAccessException();
        }
        var profile = Profile;
        var portfolio = kind is null or AccountResourceKind.Agent ? await projects.FindManageableAsync(kind is null ? search : string.Empty, token) : [];
        var memberships = portfolio.Count > 0 ? await projects.AssignedProjectsAsync(user.Id, token) : new Dictionary<Guid, ProjectMemberRole>();
        var ceiling = kind is { } resource ? ModuleRights(user.AllowedScopes, resource) : AccountResourceRights.None;
        var assigned = user.ResourceGrants.Where(g => g.ProfileId == profile && g.Kind == kind).ToDictionary(g => g.ResourceId, g => g.Rights);
        var delegates = manager?.ResourceGrants.Where(g => g.ProfileId == profile && g.Kind == kind && g.Rights.HasFlag(AccountResourceRights.Delegate))
            .ToDictionary(g => g.ResourceId, g => g.Rights & ModuleRights(manager.AllowedScopes, g.Kind));
        List<AgentGrantGroup> groups = [];
        List<AccountGrantTarget> targets = [];
        void Add(Guid key, string name, string? description = null, string? advisory = null) {
            var allowed = delegates?.GetValueOrDefault(key) ?? All;
            if (!allowed.HasFlag(AccountResourceRights.Delegate)) {
                return;
            }
            var current = assigned.GetValueOrDefault(key);
            var available = ceiling & allowed;
            if (manager is not null && (current.HasFlag(AccountResourceRights.Delegate) || (current & ~allowed) != 0)) {
                return;
            }
            targets.Add(new(key, name, available, current, description, advisory));
        }
        var filter = search.Trim();
        switch (kind) {
            case AccountResourceKind.Agent:
                var readable = user.AllowedScopes.Contains(ReadProjects);
                var global = user.AllowedScopes.Contains(OperateAcrossProjects) && user.AllowedScopes.Contains(WriteProjects);
                var shared = portfolio.Where(project => readable && (global || memberships.ContainsKey(project.Id))).ToArray();
                var catalog = await agents.ListAgentsAsync(includeTemplates: false, token);
                foreach (var agent in catalog) {
                    if (!agent.IsTemplate && (delegates is null || delegates.ContainsKey(agent.Id)) &&
                        (agent.Name.Contains(filter, StringComparison.OrdinalIgnoreCase) || agent.RoleTitle.Contains(filter, StringComparison.OrdinalIgnoreCase))) {
                        var description = string.IsNullOrWhiteSpace(agent.RoleTitle) ? agent.Status.ToString() : $"{agent.RoleTitle} · {agent.Status}";
                        Add(agent.Id, agent.Name, description, ExplainAgent(agent, shared, profile));
                    }
                }
                var visible = targets.Select(row => row.Id).ToHashSet();
                foreach (var team in await agents.ListAgentTeamsAsync(token)) {
                    var members = team.AgentIds.Where(visible.Contains).ToHashSet();
                    if (members.Count > 0) {
                        groups.Add(new(team.Id, team.Name, members, team.AgentIds.ToHashSet()));
                    }
                }
                foreach (var tag in Tags(catalog)) {
                    var members = tag.Value.Where(visible.Contains).ToHashSet();
                    if (members.Count > 0) {
                        groups.Add(new(null, tag.Key, members, tag.Value));
                    }
                }
                break;
            case AccountResourceKind.Workflow:
                for (var page = 0; ; page++) {
                    var query = new WorkflowCatalogSearchQuery(filter, pageIndex: page, pageSize: WorkflowCatalogSearchQuery.MaximumPageSize) {
                        Audience = delegates is null ? null : new(false, delegates.Keys.ToHashSet(), [])
                    };
                    var found = await workflows.SearchDefinitionsAsync(query, token);
                    foreach (var item in found.Items) {
                        Add(item.Id.Value, item.Name);
                    }
                    if (page + 1 >= found.TotalPages || found.Items.Count == 0) {
                        break;
                    }
                }
                break;
            case AccountResourceKind.Process:
                for (var page = 1; ; page++) {
                    var found = await processes.GetCatalogAsync(ProcessWorkspaceShellScope.Global,
                        new(filter, null, ProcessDefinitionCatalogScopeKind.All, 100) { PageNumber = page }, cancellationToken: token);
                    foreach (var item in found.Items) {
                        Add(ProcessDefinitionCatalogProjectionService.CreateDefinitionId(item.Key).Value, item.Name);
                    }
                    if (page >= found.PageCount || found.Items.Count == 0) {
                        break;
                    }
                }
                break;
        }
        if (profile != Profile || await session.RequireAccountAsync(token) is not { } currentActor || currentActor.UserId != actor.UserId) {
            throw new UnauthorizedAccessException();
        }
        return new(user.Id, user.DisplayName, user.Version, snapshot.Generation, actor.IsAdministrator, profile, kind,
            SharedProjectWebSession.ProjectFeatures(user.AllowedScopes), portfolio, memberships,
            targets.OrderBy(row => row.Name).ThenBy(row => row.Id).ToArray(), groups.OrderBy(group => group.Name, StringComparer.OrdinalIgnoreCase).ToArray(), ceiling);
    }

    private static Dictionary<string, HashSet<Guid>> Tags(IEnumerable<AgentDefinition> catalog) =>
        catalog.Where(agent => !agent.IsTemplate)
            .SelectMany(agent => AgentSpecialTags.NormalizeCustom(agent.Tags).Where(tag => !AgentSpecialTags.IsFavorite(tag))
                .Select(tag => (Tag: tag, agent.Id)))
            .GroupBy(row => row.Tag, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.Select(row => row.Id).ToHashSet(), StringComparer.OrdinalIgnoreCase);

    private static string? ExplainAgent(AgentDefinition agent, IReadOnlyList<SharedProjectSummary> shared, Guid profile) {
        List<string> notes = [];
        if (agent.Status != AgentLifecycleStatus.Active) {
            notes.Add("Inactive. Activate this agent before use.");
        }
        if (agent.ProviderProfileId is null || string.IsNullOrWhiteSpace(agent.Model)) {
            notes.Add("Configure a provider and model.");
        }
        var policy = AgentProjectStructureAccessMetadata.Read(agent.ConfigurationJson);
        if (!agent.Permissions.CanUseTools || !policy.CanRead) {
            notes.Add("This agent cannot read project structure.");
        } else if (!shared.Any(p => SharedProjectAssistant.Permits(agent, policy, p.Id, p.LifetimeId, profile))) {
            notes.Add("No common project in your scope. Check the user's projects and the agent's project access.");
        }
        var workspace = AgentWorkspaceToolAccessMetadata.Read(agent.ConfigurationJson);
        if (agent.Permissions.CanUseTools && (workspace.AllowedStorageCatalogIds.Count > 0 || workspace.AllowedExternalTargetAliases.Count > 0 ||
                workspace.CanReadStorage || workspace.CanWriteStorage || workspace.CanManageWorkspacePaths)) {
            notes.Add("Workspace or storage access requires separate authorization.");
        }
        return notes.Count > 0 ? string.Join(" ", notes) : null;
    }

    internal async Task SetAsync(AccountGrantEditor loaded, IReadOnlySet<Guid> selection, AgentGrantGroup? group, AccountResourceRights rights, CancellationToken token) {
        var actor = await session.RequireAccountAsync(token);
        var snapshot = await accounts.ReadSnapshotAsync(token);
        if (snapshot.Generation != loaded.Generation || Profile != loaded.Profile || loaded.Kind is not { } kind ||
            selection.Count == 0 || selection.Count > AccountResourceGrant.MaximumPerAccount) {
            throw new ApiUserConflictException("Access changed. Refresh the assignments.");
        }
        var recipient = snapshot.Users.SingleOrDefault(row => row.Id == loaded.AccountId && row.CanSignIn) ?? throw new KeyNotFoundException();
        var manager = actor.IsAdministrator ? null : snapshot.Users.SingleOrDefault(row => row.Id == actor.UserId && row.CanSignIn);
        if (!actor.IsAdministrator && (manager is null || actor.UserId == recipient.Id || !actor.Scopes.Contains(DelegateWorkspaceAccess))) {
            throw new UnauthorizedAccessException();
        }
        if (group is not null) {
            if (kind != AccountResourceKind.Agent || !loaded.Groups.Contains(group) || !selection.IsSubsetOf(group.Members)) {
                throw new UnauthorizedAccessException();
            }
            var current = group.TeamId is { } teamId
                ? (await agents.ListAgentTeamsAsync(token)).SingleOrDefault(row => row.Id == teamId)?.AgentIds.ToHashSet()
                : Tags(await agents.ListAgentsAsync(includeTemplates: false, token)).GetValueOrDefault(group.Name);
            if (current is null || !group.Snapshot.SetEquals(current)) {
                throw new ApiUserConflictException("Agent group changed. Refresh the assignments.");
            }
        }
        var targets = loaded.Targets.ToDictionary(row => row.Id);
        var grants = recipient.ResourceGrants.ToDictionary(row => (row.ProfileId, row.Kind, row.ResourceId));
        var changed = 0;
        foreach (var target in selection) {
            var key = (loaded.Profile, kind, target);
            var prior = grants.GetValueOrDefault(key)?.Rights ?? AccountResourceRights.None;
            var next = selection.Count > 1 ? prior | rights : rights;
            var grant = new AccountResourceGrant(loaded.Profile, kind, target, next);
            if (recipient.Version != loaded.Version || !targets.TryGetValue(target, out var row) || row.Assigned != prior ||
                next != 0 && !grant.IsValid || selection.Count > 1 && rights == 0) {
                throw new ApiUserConflictException("Refresh the assigned account and resource.");
            }
            if ((next & ~ModuleRights(recipient.AllowedScopes, kind)) != 0) {
                throw new UnauthorizedAccessException();
            }
            if (manager is not null) {
                var ceiling = Rights(manager, loaded.Profile, kind, target);
                if (!ceiling.HasFlag(AccountResourceRights.Delegate) || (next | prior).HasFlag(AccountResourceRights.Delegate) ||
                    ((next | prior) & ~ceiling) != 0) {
                    throw new UnauthorizedAccessException();
                }
            }
            if (next != prior) {
                changed++;
                if (next == 0) {
                    grants.Remove(key);
                } else {
                    grants[key] = grant;
                }
            }
        }
        if (changed == 0) {
            return;
        }
        if (grants.Count > AccountResourceGrant.MaximumPerAccount) {
            throw new ArgumentException("Reduce the selection. The account assignment limit would be exceeded.");
        }
        var updated = recipient with { ResourceGrants = grants.Values.ToArray(), UpdatedAtUtc = clock.GetUtcNow(), Version = checked(recipient.Version + 1),
            AuthenticationRevision = checked(recipient.AuthenticationRevision + 1) };
        var verified = await session.RequireAccountAsync(token);
        if (Profile != loaded.Profile || verified.UserId != actor.UserId || verified.IsAdministrator != actor.IsAdministrator) {
            throw new UnauthorizedAccessException();
        }
        await ((IAccountGrantStore)accounts).SaveGrantsAsync(updated, loaded.Version, snapshot.Generation, token);
        log.LogInformation("Account {Actor} updated {Count} {Kind} grants for account {Account} on profile {Profile} from team {Team}.",
            actor.UserId, changed, kind, recipient.Id, loaded.Profile, group?.TeamId);
    }
}
