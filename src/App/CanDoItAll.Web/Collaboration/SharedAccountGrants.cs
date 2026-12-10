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
internal sealed record AccountGrantTarget(Guid Id, string Name, AccountResourceRights Ceiling, AccountResourceRights Assigned);
internal sealed record AccountGrantEditor(Guid AccountId, string DisplayName, long Version, ApiUserAuthorityGeneration Generation, bool Administrator,
    IReadOnlyList<SharedProjectSummary> Projects, IReadOnlyList<AccountGrantTarget> Targets);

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
        var portfolio = kind is null ? (await projects.ListAsync(token)).Where(p => p.Role == ProjectMemberRole.Manager &&
            p.Name.Contains(search.Trim(), StringComparison.OrdinalIgnoreCase)).Take(100).ToArray() : [];
        var delegable = manager?.ResourceGrants.Where(grant => grant.ProfileId == Profile && grant.Kind == kind &&
            Rights(manager, Profile, grant.Kind, grant.ResourceId).HasFlag(AccountResourceRights.Delegate)).Select(grant => grant.ResourceId).ToHashSet();
        var candidates = kind is { } resource ? await TargetsAsync(resource, search.Trim(), delegable, token) : [];
        var recipientCeiling = kind is { } resourceKind ? ModuleRights(user.AllowedScopes, resourceKind) : AccountResourceRights.None;
        var targets = candidates.Select(row => new AccountGrantTarget(row.Id, row.Name,
                recipientCeiling & (manager is null ? All : Rights(manager, Profile, kind!.Value, row.Id)),
                user.ResourceGrants.SingleOrDefault(g => g.ProfileId == Profile && g.Kind == kind && g.ResourceId == row.Id)?.Rights ?? 0))
            .OrderBy(row => row.Name).Take(100).ToArray();
        return new(user.Id, user.DisplayName, user.Version, snapshot.Generation, actor.IsAdministrator, portfolio, targets);
    }

    internal async Task SetAsync(AccountGrantEditor loaded, AccountResourceKind kind, Guid target, AccountResourceRights rights, CancellationToken token) {
        var actor = await session.RequireAccountAsync(token);
        var snapshot = await accounts.ReadSnapshotAsync(token);
        if (snapshot.Generation != loaded.Generation) {
            throw new ApiUserConflictException("Access changed. Refresh the assignments.");
        }
        var recipient = snapshot.Users.SingleOrDefault(row => row.Id == loaded.AccountId && row.CanSignIn) ?? throw new KeyNotFoundException();
        var proposed = new AccountResourceGrant(Profile, kind, target, rights);
        var existing = recipient.ResourceGrants.SingleOrDefault(row => row.ProfileId == Profile && row.Kind == kind && row.ResourceId == target);
        if (recipient.Version != loaded.Version || rights != 0 && !proposed.IsValid || !loaded.Targets.Any(row => row.Id == target)) {
            throw new ApiUserConflictException("Refresh the assigned account and resource.");
        }
        if ((rights & ~ModuleRights(recipient.AllowedScopes, kind)) != 0) {
            throw new UnauthorizedAccessException("The requested access exceeds the account's module permissions.");
        }
        if (!actor.IsAdministrator) {
            var manager = snapshot.Users.SingleOrDefault(row => row.Id == actor.UserId && row.CanSignIn) ?? throw new UnauthorizedAccessException();
            var ceiling = Rights(manager, Profile, kind, target);
            if (actor.UserId == recipient.Id || !ceiling.HasFlag(AccountResourceRights.Delegate) || !actor.Scopes.Contains(DelegateWorkspaceAccess) ||
                    rights.HasFlag(AccountResourceRights.Delegate) || existing?.Rights.HasFlag(AccountResourceRights.Delegate) == true ||
                    ((rights | (existing?.Rights ?? 0)) & ~ceiling) != 0) {
                throw new UnauthorizedAccessException();
            }
        }
        var grants = recipient.ResourceGrants.Where(row => row != existing).ToList();
        if (rights != 0) {
            grants.Add(proposed);
        }
        var updated = recipient with { ResourceGrants = grants, UpdatedAtUtc = clock.GetUtcNow(), Version = checked(recipient.Version + 1),
            AuthenticationRevision = checked(recipient.AuthenticationRevision + 1) };
        if (await session.RequireAccountAsync(token) is not { } current || current.UserId != actor.UserId || current.IsAdministrator != actor.IsAdministrator) {
            throw new UnauthorizedAccessException();
        }
        await ((IAccountGrantStore)accounts).SaveGrantsAsync(updated, loaded.Version, snapshot.Generation, token);
        log.LogInformation("Account {Actor} assigned {Rights} for {Kind} {Object} to account {Account}.", actor.UserId, rights, kind, target, recipient.Id);
    }

    private async Task<List<(Guid Id, string Name)>> TargetsAsync(AccountResourceKind kind, string search, HashSet<Guid>? allowed, CancellationToken token) {
        List<(Guid, string)> rows = [];
        if (allowed is { Count: 0 }) { return rows; }
        if (kind == AccountResourceKind.Agent) {
            rows.AddRange((await agents.ListAgentsAsync(includeTemplates: false, token)).Where(agent => !agent.IsTemplate && (allowed == null || allowed.Contains(agent.Id)) &&
                agent.Name.Contains(search, StringComparison.OrdinalIgnoreCase)).Select(agent => (agent.Id, agent.Name)));
        } else if (kind == AccountResourceKind.Workflow) {
            var query = new WorkflowCatalogSearchQuery(search, pageSize: 100) { Audience = allowed is null ? null : new(false, allowed, []) };
            var found = await workflows.SearchDefinitionsAsync(query, token);
            rows.AddRange(found.Items.Select(item => (item.Id.Value, item.Name)));
        } else {
            for (var page = 1; ; page++) {
                var found = await processes.GetCatalogAsync(ProcessWorkspaceShellScope.Global, new(search, null, ProcessDefinitionCatalogScopeKind.All, 100) { PageNumber = page }, cancellationToken: token);
                rows.AddRange(found.Items.Select(item => (Id: ProcessDefinitionCatalogProjectionService.CreateDefinitionId(item.Key).Value, item.Name))
                    .Where(item => allowed is null || allowed.Contains(item.Id)));
                if (page >= found.PageCount || rows.Count >= 100) { break; }
            }
        }
        return rows;
    }
}
