using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Workflows.Abstractions;

namespace CanDoItAll.Modules.AgentFramework.Pages.Authoring;

public sealed record WorkflowCatalogRead(WorkflowCatalogSearchPage Page, WorkflowCatalogItem? Selected);

public sealed class WorkflowCatalogReader(IWorkflowCatalogSearchService search, IWorkflowCatalogLookupService lookup,
    IInferenceCatalog? availability = null, IWorkflowCatalogService? definitions = null) {
    public async Task<WorkflowCatalogRead> ReadAsync(WorkflowCatalogSearchQuery query, WorkflowId? selected,
        CancellationToken cancellationToken,
        Func<CancellationToken, Task<IReadOnlyList<AgentDefinition>>>? authorizedAgents = null) {
        if (availability is { Filtering: true }) {
            return await FilterAsync(query, selected, await availability.ReadAsync(cancellationToken, InferenceAudience.Workflows), authorizedAgents, cancellationToken);
        }
        var page = await search.SearchDefinitionsAsync(query, cancellationToken);
        if (page.PageIndex > 0 && page.Items.Count == 0) {
            page = await search.SearchDefinitionsAsync(query.WithPage(Math.Max(0, page.TotalPages - 1)), cancellationToken);
        }
        var item = selected is { } id ? page.Items.FirstOrDefault(item => item.Id == id) : null;
        if (selected is { } selectedId && item is null) {
            item = (await lookup.LookupDefinitionsAsync(new([selectedId]), cancellationToken)).SingleOrDefault();
        }
        return new(page, item);
    }

    private async Task<WorkflowCatalogRead> FilterAsync(WorkflowCatalogSearchQuery query, WorkflowId? selected,
        IInferenceSelection selection, Func<CancellationToken, Task<IReadOnlyList<AgentDefinition>>>? authorizedAgents, CancellationToken token) {
        ArgumentNullException.ThrowIfNull(definitions);
        Dictionary<Guid, ModelReference>? agents = null;
        var visible = new List<WorkflowCatalogItem>();
        var index = 0;
        while (true) {
            var page = await search.SearchDefinitionsAsync(query.WithPage(index), token);
            foreach (var item in page.Items) {
                if (item.Status != WorkflowLifecycleStatus.Active || item.PreferredBackend != WorkflowRuntimeBackendKind.InProcess) {
                    continue;
                }
                var detail = await definitions.GetDefinitionAsync(item.Id, item.VersionId, token);
                if (detail is not { Validation.Succeeded: true } ||
                    detail.Definition.Graph.Nodes.Any(node => node.Kind == WorkflowNodeKind.Subworkflow ||
                        node.Settings.SubworkflowId.HasValue || !SupportedExecutor(node.Settings.ExecutorId))) {
                    continue;
                }
                var graph = detail.Definition;
                var steps = graph.Graph.Nodes.Where(node => node.Kind == WorkflowNodeKind.AgentStep).ToArray();
                if (steps.Length != 0) {
                    if (authorizedAgents is null) {
                        continue;
                    }
                    agents ??= (await authorizedAgents(token)).Where(agent => !agent.IsTemplate && agent.Status == AgentLifecycleStatus.Active)
                        .ToDictionary(agent => agent.Id, agent => ModelReferences.Agent(agent, []).First());
                    if (steps.Any(node => node.Settings.AgentId is not { } id || !agents.ContainsKey(id))) {
                        continue;
                    }
                }
                var ready = true;
                foreach (var reference in ModelReferences.Workflow(graph, agents ?? [])) {
                    ready &= reference.Active && selection.Includes(reference.ProviderId, reference.Operation, reference.Stored);
                }
                if (ready) {
                    visible.Add(item);
                }
            }
            if (++index >= page.TotalPages || page.Items.Count == 0) {
                break;
            }
        }
        var number = Math.Min(query.PageIndex, Math.Max(0, visible.Count - 1) / query.PageSize);
        var items = visible.Skip(number * query.PageSize).Take(query.PageSize).ToArray();
        return new(new(items, number, query.PageSize, visible.Count), visible.FirstOrDefault(item => item.Id == selected));
    }

    private static bool SupportedExecutor(WorkflowExecutorId? executor) => executor is null ||
        executor == WorkflowExecutorIds.ImageGeneration || executor == WorkflowExecutorIds.ImageAnalyze ||
        executor == WorkflowExecutorIds.ImageInspect || executor == WorkflowExecutorIds.StorageFile ||
        executor == WorkflowExecutorIds.Spreadsheet || executor == WorkflowExecutorIds.JsonTransform ||
        executor == WorkflowExecutorIds.MarkdownRender || executor == WorkflowExecutorIds.Delay ||
        executor == WorkflowExecutorIds.ApprovalRequest || executor == WorkflowExecutorIds.DocumentToMarkdown;
}
