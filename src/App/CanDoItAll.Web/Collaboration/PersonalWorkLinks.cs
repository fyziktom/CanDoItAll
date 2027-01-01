using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Workflows.Abstractions;
using CanDoItAll.AppComponents.Navigation;
using CanDoItAll.Modules.Collaboration;
using CanDoItAll.Modules.CrmHr;
using CanDoItAll.Modules.CrmHr.Pages;
using CanDoItAll.Modules.Processes.Pages;
using CanDoItAll.Processes.Application;
using CanDoItAll.Processes.Projections;
using CanDoItAll.SharedKernel;
using Microsoft.AspNetCore.WebUtilities;

namespace CanDoItAll.Web.Collaboration;

internal sealed class PersonalWorkLinks(PersonalConversationAccounts accounts, IPartyRecordQueryService directory, CrmService crm,
    IWorkflowCatalogSearchService workflows, IWorkflowCatalogLookupService lookup, IWorkflowRunStore runs,
    IServiceScopeFactory scopes, TimeProvider clock) : IConversationWorkLinks {
    private const int Size = CollaborationListWindow.Size;

    private async Task RequireAsync(Guid user, CancellationToken token) {
        if ((await accounts.RequireCurrentAsync(token)).UserId != user) {
            throw new UnauthorizedAccessException();
        }
    }

    public async Task<IReadOnlyList<ConversationLink>> SearchAsync(WorkSearch query, Guid user, CancellationToken token) {
        await RequireAsync(user, token);
        if (query.Term.Length > 100) {
            throw new ConversationRejectedException("Use a shorter search term.");
        }
        IReadOnlyList<ConversationLink> result;
        switch (query.Kind) {
            case ConversationTargetKind.CrmAccount or ConversationTargetKind.CrmOpportunity or ConversationTargetKind.CrmInteraction:
                var records = await crm.FindLinkTargetsAsync(SharedWorkLinks.CrmKind(query.Kind), query.Term, null, token);
                result = records.Select(row => SharedWorkLinks.Crm(query.Kind, row)).ToArray();
                break;
            case ConversationTargetKind.Contact:
                var contacts = await directory.SearchAsync(new(query.Term, Scope: PartyRecordScope.People, PageSize: Size), token);
                result = contacts.Items.Where(SharedWorkLinks.Visible).Select(Contact).ToArray();
                break;
            case ConversationTargetKind.WorkflowDefinition:
                var definitions = await workflows.SearchDefinitionsAsync(new(query.Term, pageSize: Size), token);
                result = definitions.Items.Select(row => SharedWorkLinks.Workflow(row.Id.Value, row.VersionId.Value, row.Name)).ToArray();
                break;
            case ConversationTargetKind.WorkflowExecution:
                var executions = await runs.ListRunPageAsync(new(Search: query.Term, PageSize: Size, IncludeTotalCount: false), token);
                result = await WorkflowRunsAsync(executions.Items, token);
                break;
            case ConversationTargetKind.ProcessDefinition:
                await using (var scope = scopes.CreateAsyncScope()) {
                    var catalog = scope.ServiceProvider.GetRequiredService<ProcessDefinitionCatalogProjectionService>();
                    var page = await catalog.GetCatalogAsync(ProcessWorkspaceShellScope.Global,
                        new(query.Term, null, ProcessDefinitionCatalogScopeKind.All, Size), cancellationToken: token);
                    result = page.Items.Select(row => SharedWorkLinks.Process(row.Key, row.Name)).ToArray();
                }
                break;
            case ConversationTargetKind.ProcessExecution:
                await using (var scope = scopes.CreateAsyncScope()) {
                    var runtime = scope.ServiceProvider.GetRequiredService<ProcessRuntimeProjectionQueryService>();
                    var active = await runtime.GetLiveProcessesAsync(new(clock.GetUtcNow(), TimeSpan.FromDays(30),
                        Size, ProcessLiveProcessesLoadOptions.SnapshotOnly), token);
                    result = active.Runs.Where(row => row.ProjectId is null)
                        .Select(row => ProcessRun(row.RunId.Value, row.Status, row.LastEventAtUtc, row.ProcessName))
                        .Where(row => row.Label.Contains(query.Term, StringComparison.OrdinalIgnoreCase)).ToArray();
                }
                break;
            default:
                return [];
        }
        await RequireAsync(user, token);
        return result;
    }

    public async Task<ConversationLink?> ResolveAsync(ConversationReference target, Guid user, CancellationToken token) {
        await RequireAsync(user, token);
        if (target.Id == Guid.Empty || target.ProjectId.HasValue || !SharedWorkLinks.Supports(target.Kind)) {
            return null;
        }
        var result = await FindAsync(target, token);
        await RequireAsync(user, token);
        return result?.Reference == target ? result : null;
    }

    private async Task<ConversationLink?> FindAsync(ConversationReference target, CancellationToken token) {
        switch (target.Kind) {
            case ConversationTargetKind.CrmAccount or ConversationTargetKind.CrmOpportunity or ConversationTargetKind.CrmInteraction:
                var records = await crm.FindLinkTargetsAsync(SharedWorkLinks.CrmKind(target.Kind), "", target.Id, token);
                return records is [var row] ? SharedWorkLinks.Crm(target.Kind, row) : null;
            case ConversationTargetKind.Contact:
                var person = await directory.GetAsync(target.Id, cancellationToken: token);
                return person is not null && SharedWorkLinks.Visible(person) ? Contact(person) : null;
            case ConversationTargetKind.WorkflowDefinition:
                var current = (await lookup.LookupDefinitionsAsync(new([new(target.Id)]), token)).SingleOrDefault();
                return current is null ? null : SharedWorkLinks.Workflow(current.Id.Value, current.VersionId.Value, current.Name);
            case ConversationTargetKind.WorkflowExecution:
                var run = await runs.GetRunAsync(new(target.Id), token);
                return run is null ? null : (await WorkflowRunsAsync([run], token)).SingleOrDefault();
            case ConversationTargetKind.ProcessDefinition:
                await using (var scope = scopes.CreateAsyncScope()) {
                    var catalog = scope.ServiceProvider.GetRequiredService<ProcessDefinitionCatalogProjectionService>();
                    var definitions = await catalog.GetCompleteCatalogItemsAsync(ProcessWorkspaceShellScope.Global, cancellationToken: token);
                    var definition = definitions.SingleOrDefault(item =>
                        ProcessDefinitionCatalogProjectionService.CreateDefinitionId(item.Key).Value == target.Id);
                    return definition is null ? null : SharedWorkLinks.Process(definition.Key, definition.Name);
                }
            case ConversationTargetKind.ProcessExecution:
                await using (var scope = scopes.CreateAsyncScope()) {
                    var runtime = scope.ServiceProvider.GetRequiredService<ProcessRuntimeProjectionQueryService>();
                    var execution = await runtime.GetRunDetailAsync(new(new(target.Id)), token);
                    return execution is null ? null :
                        ProcessRun(execution.RunId.Value, execution.Status, execution.LastEventAtUtc, "Process run");
                }
            default:
                return null;
        }
    }

    internal static ConversationLink Contact(PartyRecordQueryItem person) =>
        new(new(ConversationTargetKind.Contact, person.Id), person.DisplayName,
            QueryHelpers.AddQueryString(SharedWorkLinks.DirectoryPath, DirectoryUrlCodec.PartyKey, person.Id.ToString("D")));

    private async Task<ConversationLink[]> WorkflowRunsAsync(IReadOnlyList<WorkflowRunSnapshot> page, CancellationToken token) {
        if (page.Count == 0) {
            return [];
        }
        var names = (await lookup.LookupDefinitionsAsync(new(page.Select(item => item.WorkflowId).Distinct().ToArray()), token))
            .ToDictionary(item => item.Id, item => item.Name);
        return page.Where(item => names.ContainsKey(item.WorkflowId))
            .Select(item => new ConversationLink(new(ConversationTargetKind.WorkflowExecution, item.RunId.Value),
                $"{names[item.WorkflowId]} · {item.State} · {item.UpdatedAtUtc:u}",
                WorkflowWorkspaceRoute.ForDefinition(item.WorkflowId.Value, runId: item.RunId.Value))).ToArray();
    }

    private static ConversationLink ProcessRun(Guid id, ProcessProjectedRunStatus status, DateTimeOffset updated, string name) =>
        new(new(ConversationTargetKind.ProcessExecution, id), $"{name} · {status} · {updated:u}",
            ProcessWorkspaceUrlCodec.Instance.Href(ProcessWorkspaceUrlCodec.CatalogPath(null), new(RunId: id)));
}
