using CanDoItAll.AppComponents;
using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Modules.AgentFramework;
using CanDoItAll.Modules.Workspace.ApiAccess;
using CanDoItAll.Processes.Application;
using CanDoItAll.Processes.Persistence;
using CanDoItAll.Processes.Projections;
using Microsoft.Extensions.Options;

namespace CanDoItAll.Web.Collaboration;

internal sealed class SharedAutomationActivity(SharedProjectWebSession session, SharedResourceAuthorization access,
    IOptions<WorkspaceHostingOptions> hosting, WorkflowActivityReader workflows, ProcessAccountActivityReader processes,
    ProcessDefinitionCatalogProjectionService catalog, TimeProvider clock) {
    internal async Task<bool> VisibleAsync(AccountResourceKind kind, Guid? definition, CancellationToken token) {
        var grants = await access.ReadAsync(kind, token, directOnly: true);
        return grants.Direct.Any(pair => (!definition.HasValue || pair.Key == definition) && pair.Value.HasFlag(AccountResourceRights.Read));
    }

    internal async Task<RunActivityPage> ReadAsync(AccountResourceKind kind, Guid? definition, RunActivityQuery request,
        CancellationToken token, Guid? run = null, bool standaloneOnly = false) {
        if (request.Days is not (1 or 7 or 30) || request.Search.Length > 128 || kind is not (AccountResourceKind.Workflow or AccountResourceKind.Process)) {
            throw new ArgumentException("Invalid activity request.");
        }
        var actor = await session.RequireAccountAsync(token);
        var account = actor.UserId ?? throw new UnauthorizedAccessException();
        var profile = access.ProfileId;
        var instance = hosting.Value.InstanceId;
        if (hosting.Value.ProfileId != profile) {
            throw new UnauthorizedAccessException();
        }
        var canOperate = actor.Scopes.Contains(ApiAccessScopeNames.OperateSharedWorkspace);
        var grants = await access.ReadAsync(kind, token, directOnly: true);
        var ids = grants.Direct.Keys.Where(id => (!definition.HasValue || definition == id) && grants.Has(id, AccountResourceRights.Read)).ToHashSet();
        var since = clock.GetUtcNow().AddDays(-request.Days);
        IEnumerable<RunActivityItem> items;
        if (kind == AccountResourceKind.Workflow) {
            var parents = await access.ReadAsync(AccountResourceKind.Process, token, directOnly: true);
            var allowed = new WorkflowActivityAudience(instance, profile, account, canOperate, ids,
                parents.Direct.Keys.Where(id => parents.Has(id, AccountResourceRights.Read)).ToHashSet()) { StandaloneOnly = standaloneOnly };
            var rows = await workflows.ReadAssignedAsync(since, allowed, run, token);
            items = rows.Select(row => new RunActivityItem(row.Id, row.Workflow, row.Name, row.State.ToString(),
                row.Updated, row.Tokens, row.Cost, Incomplete: row.Incomplete));
        } else {
            var rows = await processes.ReadAsync(instance, profile, account, canOperate, ids, since, run, token);
            var observed = rows.Select(row => row.Definition).ToHashSet();
            var names = observed.Count == 0 ? new Dictionary<Guid, string>()
                : (await catalog.GetCompleteCatalogItemsAsync(ProcessWorkspaceShellScope.Global, cancellationToken: token))
                    .Select(item => (Id: ProcessDefinitionCatalogProjectionService.CreateDefinitionId(item.Key).Value, item.Name))
                    .Where(item => observed.Contains(item.Id)).ToDictionary(item => item.Id, item => item.Name);
            items = rows.Where(row => names.ContainsKey(row.Definition)).Select(row => new RunActivityItem(row.RunId, row.Definition,
                names[row.Definition], row.State.ToString(), row.Updated, row.Tokens, row.ActualCost));
        }
        var current = await session.RequireAccountAsync(token);
        if (profile != access.ProfileId || current.UserId != account || !current.Scopes.SequenceEqual(actor.Scopes)) {
            throw new UnauthorizedAccessException();
        }
        var scope = canOperate ? "Account runs for your assigned definitions" : "Your runs for assigned definitions";
        return RunActivityPage.From(items, request, $"{scope} · Global definitions · Inputs and outputs are private.");
    }

    internal async Task<RunActivityPage> DashboardAsync(AccountResourceKind kind, int days, CancellationToken token) {
        var actor = await session.RequireAccountAsync(token);
        var query = new RunActivityQuery(string.Empty, days, 1, false);
        if (!actor.IsAdministrator) {
            return await VisibleAsync(kind, null, token)
                ? await ReadAsync(kind, null, query, token, standaloneOnly: true)
                : RunActivityPage.From([], query, string.Empty);
        }
        var host = hosting.Value;
        var end = clock.GetUtcNow();
        var start = end.AddDays(-days);
        IEnumerable<RunActivityItem> rows = kind switch {
            AccountResourceKind.Workflow => (await workflows.ReadWorkspaceAccountChargesAsync(host.InstanceId, host.ProfileId, start, end, token))
                .Select(row => new RunActivityItem(row.Id, row.Workflow, string.Empty, string.Empty, row.Updated, row.Tokens, row.Cost, Incomplete: row.Incomplete)),
            AccountResourceKind.Process => (await processes.ReadWorkspaceAccountChargesAsync(host.InstanceId, host.ProfileId, start, end, token))
                .Select(row => new RunActivityItem(row.RunId, row.Definition, string.Empty, string.Empty, row.Updated, row.Tokens, row.ActualCost)),
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
        if (!(await session.RequireAccountAsync(token)).IsAdministrator || access.ProfileId != host.ProfileId) {
            throw new UnauthorizedAccessException();
        }
        return RunActivityPage.From(rows, query, string.Empty);
    }

    internal async Task<RunActivityItem> RequireRunAsync(AccountResourceKind kind, Guid definition, Guid run, CancellationToken token) =>
        (await ReadAsync(kind, definition, new(string.Empty, 30, 1, false), token, run)).Items.SingleOrDefault()
            ?? throw new UnauthorizedAccessException();
}
