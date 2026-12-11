using CanDoItAll.Modules.AgentFramework;
using CanDoItAll.Modules.Processes;
using CanDoItAll.Modules.AgentFramework.Pages.Authoring;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Workflows.UI;
using CanDoItAll.AgentFramework.WorkflowAuthoring.UI;
using CanDoItAll.Components.CanvasLib;
using CanDoItAll.AgentFramework.Workflows.Abstractions;
using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Processes.Application;
using CanDoItAll.Processes.Projections;
using CanDoItAll.RemoteInstances;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace CanDoItAll.Web.Collaboration;

internal sealed record SharedAutomationRow(string Name, string Description, string Status, Guid? WorkflowId = null, string? ProcessKey = null);
internal sealed record SharedAutomationPage(IReadOnlyList<SharedAutomationRow> Rows, int Number, int PageCount);

internal sealed record SharedWorkflowPort(string Name, WorkflowPortDirection Direction, WorkflowValueShapeKind Shape, bool Required);
internal enum SharedWorkflowCommand { Inspect, Edit }

internal sealed record SharedWorkflowGraph(WorkflowCatalogItem Item, CanvasWorkbenchSurface Canvas,
    IReadOnlyDictionary<string, SharedWorkflowPort[]> Ports, bool Editable, bool Executable, WorkflowDefinition? AuthoringDefinition);
internal sealed record SharedProcessGraph(ProcessDefinitionCanvasEditorProjection Canvas, bool Editable, bool Executable);

internal sealed class SharedAutomationReader(SharedResourceAuthorization authorization, IWorkflowCatalogSearchService workflows,
    IWorkflowCatalogLookupService lookup, ProcessDefinitionCatalogProjectionService processes, IWorkflowCatalogService definitions, ProcessCanvasAuthoringAdapter processCanvas, ProcessExecutableDefinitionResolver processKeys, WorkflowChanges changes, ILogger<SharedAutomationReader> logger,
    SharedProjectWebSession session, IProcessWorkspaceProjectionClient processClient) {
    private const int PageSize = 25;

    internal async Task<WorkflowCatalogPresentation> WorkflowCatalogAsync(int page, string search, WorkflowRuntimeBackendKind? backend, CancellationToken token) {
        var allowed = await authorization.ReadAsync(AccountResourceKind.Workflow, token);
        var result = await workflows.SearchDefinitionsAsync(new(search, null, page - 1, PageSize, backend) {
            Audience = new(allowed.PublishedCatalog, allowed.Direct.Keys.ToArray(), allowed.Dependencies.Select(row => row.Version!.Value).ToArray())
        }, token);
        var current = await authorization.ReadAsync(AccountResourceKind.Workflow, token);
        if (result.Items.Any(item => !Visible(current, item))) {
            throw new UnauthorizedAccessException();
        }
        var cards = result.Items.Select(item => new WorkflowCatalogCard(item.Id.Value, item.Name, item.Description,
            new(item.Status.ToString(), item.Status == WorkflowLifecycleStatus.Active ? "success" : "warning"), item.PreferredBackend.ToString(), item.UpdatedAtUtc.ToString("u"), [..item.Tags])).ToArray();
        return new() {
            Search = search, Cards = [..cards], DefinitionCount = result.TotalCount,
            Backend = new((int?)backend, [..Enum.GetValues<WorkflowRuntimeBackendKind>().Select(value => new WorkflowCatalogOption((int)value, value.ToString()))]),
            Page = new(result.PageIndex, result.TotalPages, result.TotalCount, $"Page {page} of {Math.Max(1, result.TotalPages)}"),
            Tree = [..cards.Select(card => new WorkflowTreeEntry(new(card.Id.ToString("D")), card.Name, "account_tree", false, false, []))]
        };
    }

    internal async Task<SharedWorkflowGraph?> WorkflowGraphAsync(Guid id, Guid? version, CancellationToken token) {
        var allowed = await authorization.ReadAsync(AccountResourceKind.Workflow, token);
        var head = (await lookup.LookupDefinitionsAsync(new([new(id)]), token)).SingleOrDefault();
        if (head is null) { return null; }
        var pins = allowed.Dependencies.Where(row => row.Definition == id && row.Version.HasValue).Select(row => row.Version!.Value).ToHashSet();
        var selected = version ?? (Visible(allowed, head) ? head.VersionId.Value : (Guid?)null);
        if (selected is { } requested && requested != head.VersionId.Value && !pins.Contains(requested) && !allowed.Has(id, AccountResourceRights.Read)) { return null; }
        WorkflowDefinitionDetail? detail = null;
        if (selected is { } exact && (allowed.Has(id, AccountResourceRights.Read) || allowed.CanReadPublication(id, exact))) {
            detail = await definitions.GetDefinitionAsync(head.Id, new(exact), token);
        } else if (selected is null) {
            foreach (var pin in pins.Order()) {
                var candidate = await definitions.GetDefinitionAsync(head.Id, new(pin), token);
                if (candidate?.Definition is { Status: WorkflowLifecycleStatus.Active } pinned && candidate.Tags.Contains(DefinitionSharingTags.Api) &&
                        (detail is null || pinned.UpdatedAtUtc > detail.Definition.UpdatedAtUtc)) {
                    detail = candidate;
                }
            }
        }
        if (detail?.Definition is not { } definition) { return null; }
        var item = new WorkflowCatalogItem(definition.Id, definition.VersionId, definition.Name, definition.Description, definition.Status,
            definition.RuntimePolicy.PreferredBackend, definition.UpdatedAtUtc) { Tags = detail.Tags };
        var current = await authorization.ReadAsync(AccountResourceKind.Workflow, token);
        if (!Visible(current, item)) { return null; }
        var editable = head.VersionId == item.VersionId && current.Has(id, AccountResourceRights.Edit);
        var document = WorkflowCanvasDefinitionMapper.FromDefinition(definition, []);
        var full = WorkflowCanvasDefinitionMapper.BuildSurface(document, [], [], [], [], new(), null);
        var canvas = new CanvasWorkbenchSurface {
            SurfaceId = full.SurfaceId, DependencySourceId = full.DependencySourceId, RootNodeId = definition.Graph.StartNodeId.Value,
            Nodes = [..full.Nodes.Select(n => new CanvasWorkbenchNode { Id = n.Id, Title = n.Title, Kind = n.Kind, Icon = n.Icon,
                Family = n.Family, AccentColor = n.AccentColor, X = n.X, Y = n.Y, IsReadOnly = !editable, ContextActions = WorkflowActions(editable) })],
            Links = [..full.Links.Select(link => new CanvasWorkbenchLink { SourceId = link.SourceId, TargetId = link.TargetId, Kind = link.Kind })]
        };
        canvas.Chrome.ShowQuickCreateRail = false;
        var ports = definition.Graph.Nodes.ToDictionary(node => node.Id.Value, node => node.Ports.Select(port =>
            new SharedWorkflowPort(port.Name, port.Direction, port.Shape.Kind, port.Required)).ToArray(), StringComparer.Ordinal);
        return new(item, canvas, ports, editable,
            current.Has(id, AccountResourceRights.Execute) && SharedWorkflowExecution.IsSupported(definition), editable ? definition : null);
    }

    private static List<CanvasWorkbenchAction> WorkflowActions(bool editable) {
        var actions = new List<CanvasWorkbenchAction> {
            new() { ActionId = nameof(SharedWorkflowCommand.Inspect), Label = "Node details", MenuLabel = "Node details", Icon = "info" }
        };
        if (editable) {
            actions.Add(new() { ActionId = nameof(SharedWorkflowCommand.Edit), Label = "Edit definition", MenuLabel = "Edit definition", Icon = "edit" });
        }
        return actions;
    }

    internal async Task<WorkflowHeadObservation?> ObserveEditAsync(WorkflowId id, CancellationToken token) {
        if (!(await authorization.ReadAsync(AccountResourceKind.Workflow, token)).Has(id.Value, AccountResourceRights.Edit)) { return null; }
        var head = (await lookup.LookupDefinitionsAsync(new([id]), token)).SingleOrDefault();
        return head is null ? null : new(id, head.VersionId);
    }

    private static bool Visible(SharedResourceAccess access, WorkflowCatalogItem item) =>
        access.Has(item.Id.Value, AccountResourceRights.Read) || item.Status == WorkflowLifecycleStatus.Active && item.Tags.Contains(DefinitionSharingTags.Api) &&
        access.CanReadPublication(item.Id.Value, item.VersionId.Value);

    internal WorkflowDocumentOperations OpenEditor(WorkflowDefinition opened) {
        async ValueTask Authorize(bool write, CancellationToken token) {
            var access = await authorization.ReadAsync(AccountResourceKind.Workflow, token);
            if (!access.Has(opened.Id.Value, write ? AccountResourceRights.Edit : AccountResourceRights.Read)) {
                throw new UnauthorizedAccessException();
            }
        }
        var owner = new WorkflowDocumentOwner(definitions, logger, changes, Authorize).Operations;
        return new(async (request, token) => {
            if (request.Id != opened.Id || request.ExpectedVersionId is not { } version) {
                return new WorkflowDefinitionSaveOutcome.Rejected(WorkflowSaveRejection.Access);
            }
            await Authorize(true, token);
            var original = (await definitions.GetDefinitionAsync(opened.Id, version, token))?.Definition;
            if (original is null) { return new WorkflowDefinitionSaveOutcome.Rejected(WorkflowSaveRejection.Conflict); }
            if (!KeepsAuthorizedBindings(original.Graph, request.Graph)) {
                return new WorkflowDefinitionSaveOutcome.Rejected(WorkflowSaveRejection.Access);
            }
            return await owner.Save(request with { Status = WorkflowLifecycleStatus.Draft, RuntimePolicy = original.RuntimePolicy,
                ExternalKey = original.ExternalKey, ExternalNamespace = original.ExternalNamespace }, token);
        }, async (definition, token) => {
            await Authorize(false, token);
            if (definition.Id != opened.Id || !KeepsAuthorizedBindings(opened.Graph, definition.Graph)) { throw new UnauthorizedAccessException(); }
            return await owner.Validate(definition, token);
        }) {
            ReadCurrent = async (id, token) => id == opened.Id ? await owner.ReadCurrent!(id, token) : throw new UnauthorizedAccessException()
        };
    }

    private static bool KeepsAuthorizedBindings(WorkflowGraph original, WorkflowGraph proposed) {
        var previous = original.Nodes.ToDictionary(node => node.Id);
        return proposed.Nodes.Where(HasBinding).All(node =>
            previous.TryGetValue(node.Id, out var before) && before.Kind == node.Kind &&
            JsonNode.DeepEquals(JsonSerializer.SerializeToNode(before.Settings), JsonSerializer.SerializeToNode(node.Settings)));
    }

    private static bool HasBinding(WorkflowNode node) => node.Settings is not { AgentId: null, ComponentId: null, ProviderProfileId: null,
        SubworkflowId: null, ExecutorId: null, ExternalRequestKind: null } || node.Settings.ExecutorSettingsJson.Length != 0 ||
        node.Kind is WorkflowNodeKind.Executor or WorkflowNodeKind.Subworkflow or WorkflowNodeKind.AgentStep or WorkflowNodeKind.Artifact;

    internal async Task SaveWorkflowAsync(WorkflowCatalogItem opened, string name, string description, string? nodeId, string nodeName, CancellationToken token,
        IReadOnlyList<CanvasWorkbenchNodePositionChange>? moves = null) {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 200 || description.Length > 8000 ||
            nodeId is not null && (string.IsNullOrWhiteSpace(nodeName) || nodeName.Length > 200)) {
            throw new ArgumentException("Provide a name and valid node label.");
        }
        async ValueTask RequireEditAsync(CancellationToken observation) {
            if (!(await authorization.ReadAsync(AccountResourceKind.Workflow, observation)).Has(opened.Id.Value, AccountResourceRights.Edit)) {
                throw new UnauthorizedAccessException();
            }
        }
        await RequireEditAsync(token);
        var detail = await definitions.GetDefinitionAsync(opened.Id, opened.VersionId, token) ?? throw new KeyNotFoundException();
        var original = detail.Definition;
        var graph = original.Graph;
        if (nodeId is not null) {
            if (!graph.Nodes.Any(node => node.Id.Value == nodeId)) {
                throw new ArgumentException("Select an existing workflow node.");
            }
            graph = graph with { Nodes = graph.Nodes.Select(node => node.Id.Value == nodeId ? node with { Name = nodeName.Trim() } : node).ToArray() };
        }
        if (moves is { Count: > 0 }) {
            var positions = moves.ToDictionary(move => move.NodeId, StringComparer.Ordinal);
            if (positions.Count > graph.Nodes.Count || positions.Values.Any(move => !double.IsFinite(move.X) || !double.IsFinite(move.Y)) ||
                    positions.Keys.Except(graph.Nodes.Select(node => node.Id.Value), StringComparer.Ordinal).Any()) {
                throw new ArgumentException("Select existing nodes and finite canvas coordinates.", nameof(moves));
            }
            graph = graph with { Nodes = graph.Nodes.Select(node => positions.TryGetValue(node.Id.Value, out var point)
                ? node with { CanvasX = point.X, CanvasY = point.Y } : node).ToArray() };
        }
        await RequireEditAsync(token);
        using var admission = changes.EnterUiWrite(RequireEditAsync);
        await definitions.SaveDefinitionAsync(new(opened.Id, opened.VersionId, name, description, WorkflowLifecycleStatus.Draft, graph, original.RuntimePolicy) {
            InputParameters = original.InputParameters, ExternalNamespace = original.ExternalNamespace, ExternalKey = original.ExternalKey
        }, token);
    }

    internal async Task<string?> ResolveProcessKeyAsync(Guid id, CancellationToken token) {
        if (!(await authorization.ReadAsync(AccountResourceKind.Process, token)).CanReadPublication(id, null)) { return null; }
        return await processKeys.ResolveKeyAsync(ProcessWorkspaceShellScope.Global, new(id), token);
    }

    internal async Task<SharedProcessGraph?> ProcessGraphAsync(string key, CancellationToken token) {
        if (string.IsNullOrWhiteSpace(key) || key.Length > 200) {
            return null;
        }
        ProcessDefinitionCatalogItemKey address = new(key);
        var id = ProcessDefinitionCatalogProjectionService.CreateDefinitionId(address).Value;
        var access = await authorization.ReadAsync(AccountResourceKind.Process, token);
        if (!access.CanReadPublication(id, null)) {
            return null;
        }
        var direct = access.Has(id, AccountResourceRights.Read);
        var canvas = direct ? await processCanvas.ReadAsync(ProcessWorkspaceShellScope.Global, address, token) : await processCanvas.ReadPublishedAsync(address, token);
        var current = await authorization.ReadAsync(AccountResourceKind.Process, token);
        return canvas is not null && current.CanReadPublication(id, null) && (!direct || current.Has(id, AccountResourceRights.Read))
            ? new(canvas, current.Has(id, AccountResourceRights.Edit), current.Has(id, AccountResourceRights.Execute)) : null;
    }

    internal async Task<SharedProcessGraph> SaveProcessAsync(string openedKey, ProcessDefinitionCanvasCommand command, CancellationToken token) {
        var id = ProcessDefinitionCatalogProjectionService.CreateDefinitionId(command.DefinitionKey).Value;
        if (command.DefinitionKey.Value != openedKey || command.Scope != ProcessWorkspaceShellScope.Global ||
                !(await authorization.ReadAsync(AccountResourceKind.Process, token)).Has(id, AccountResourceRights.Edit)) {
            throw new UnauthorizedAccessException();
        }
        var (user, _) = await session.RequireBrowserBindingAsync(token);
        async ValueTask RequireAsync(bool write, CancellationToken current) {
            if ((await session.RequireAccountAsync(current)).UserId != user ||
                    !(await authorization.ReadAsync(AccountResourceKind.Process, current)).Has(id, write ? AccountResourceRights.Edit : AccountResourceRights.Read)) {
                throw new UnauthorizedAccessException();
            }
        }
        var client = processClient.WithUiAuthority(new(changes.Scope, null, command.OperationId, user.ToString("D"), RequireAsync));
        var result = await client.ExecuteDefinitionCanvasCommandAsync(command, token);
        var access = await authorization.ReadAsync(AccountResourceKind.Process, token);
        if (!access.Has(id, AccountResourceRights.Edit)) { throw new UnauthorizedAccessException(); }
        return new(result.Projection, true, access.Has(id, AccountResourceRights.Execute));
    }

    internal async Task<SharedAutomationPage> ProcessesAsync(int page, string search, CancellationToken token) {
        var access = await authorization.ReadAsync(AccountResourceKind.Process, token);
        var source = await processes.GetCompleteCatalogItemsAsync(ProcessWorkspaceShellScope.Global, cancellationToken: token);
        var rows = new List<(Guid Id, bool Direct, SharedAutomationRow Row)>();
        foreach (var item in source) {
            var id = ProcessDefinitionCatalogProjectionService.CreateDefinitionId(item.Key).Value;
            var direct = access.Has(id, AccountResourceRights.Read);
            if (!direct && (!item.CanLaunch || !access.CanReadPublication(id, null))) { continue; }
            var name = item.Name;
            var description = item.Summary;
            var status = item.Status.ToString();
            if (!direct && item.HasDraft) {
                if (await processCanvas.ReadPublicationSummaryAsync(item.Key, token) is not { } published) { continue; }
                (name, description) = published;
                status = nameof(ProcessAuthoringLifecycle.Published);
            }
            if (name.Contains(search, StringComparison.OrdinalIgnoreCase) || description.Contains(search, StringComparison.OrdinalIgnoreCase)) {
                rows.Add((id, direct, new(name, description, status, ProcessKey: item.Key.Value)));
            }
        }
        var current = await authorization.ReadAsync(AccountResourceKind.Process, token);
        var visible = rows.Where(row => row.Direct ? current.Has(row.Id, AccountResourceRights.Read) : current.CanReadPublication(row.Id, null))
            .Select(row => row.Row).OrderBy(row => row.Name, StringComparer.OrdinalIgnoreCase).ThenBy(row => row.ProcessKey, StringComparer.Ordinal).ToArray();
        var pages = Math.Max(1, (visible.Length + PageSize - 1) / PageSize);
        var number = Math.Clamp(page, 1, pages);
        return new(visible.Skip((number - 1) * PageSize).Take(PageSize).ToArray(), number, pages);
    }
}
