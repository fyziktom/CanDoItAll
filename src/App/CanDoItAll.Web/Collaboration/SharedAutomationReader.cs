using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Workflows.Abstractions;
using CanDoItAll.Modules.Workspace.ApiAccess;
using CanDoItAll.Processes.Application;
using CanDoItAll.Processes.Projections;
using CanDoItAll.RemoteInstances;

namespace CanDoItAll.Web.Collaboration;

internal sealed record SharedAutomationRow(string Name, string Description, string Status, Guid? WorkflowId = null);
internal sealed record SharedAutomationPage(IReadOnlyList<SharedAutomationRow> Rows, int Number, int PageCount);

internal sealed class SharedAutomationReader(SharedProjectWebSession session, IWorkflowCatalogSearchService workflows,
    IWorkflowCatalogLookupService lookup, ProcessDefinitionCatalogProjectionService processes) {
    private const int PageSize = 25;

    internal async Task<SharedAutomationPage> WorkflowsAsync(int page, Guid? selection, CancellationToken token) {
        await RequireAsync(ApiAccessScopeNames.ReadWorkflows, token);
        IReadOnlyList<WorkflowCatalogItem> items;
        var pages = 1;
        if (selection is { } id) {
            items = await lookup.LookupDefinitionsAsync(new([new(id)]), token);
        } else {
            var result = await workflows.SearchDefinitionsAsync(new(status: WorkflowLifecycleStatus.Active, pageIndex: page - 1, pageSize: PageSize) {
                ApiVisibleOnly = true
            }, token);
            items = result.Items;
            pages = result.TotalPages;
        }
        await RequireAsync(ApiAccessScopeNames.ReadWorkflows, token);
        return new(items.Where(item => item.Status == WorkflowLifecycleStatus.Active && item.Tags.Contains(DefinitionSharingTags.Api))
            .Select(item => new SharedAutomationRow(item.Name, item.Description, item.Status.ToString(), item.Id.Value)).ToArray(), page, pages);
    }

    internal async Task<SharedAutomationPage> ProcessesAsync(int page, CancellationToken token) {
        await RequireAsync(ApiAccessScopeNames.ReadProcesses, token);
        var result = await processes.GetCatalogAsync(ProcessWorkspaceShellScope.Global,
            new(null, null, ProcessDefinitionCatalogScopeKind.All, PageSize) { PageNumber = page, PublishedOnly = true }, cancellationToken: token);
        await RequireAsync(ApiAccessScopeNames.ReadProcesses, token);
        return new(result.Items
            .Select(item => new SharedAutomationRow(item.Name, item.Summary, item.Status.ToString())).ToArray(), result.PageNumber, result.PageCount);
    }

    private async Task RequireAsync(string scope, CancellationToken token) {
        var account = await session.RequireAccountAsync(token);
        if (!account.IsAdministrator && !account.Scopes.Contains(scope, StringComparer.Ordinal)) {
            throw new UnauthorizedAccessException();
        }
    }
}
