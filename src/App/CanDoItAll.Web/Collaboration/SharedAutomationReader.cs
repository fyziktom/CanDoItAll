using CanDoItAll.Modules.AgentFramework;
using CanDoItAll.Modules.Processes;
using CanDoItAll.Modules.AgentFramework.Pages.Authoring;
using CanDoItAll.Modules.AgentFramework.Pages.Components;
using CanDoItAll.Modules.Prompts;
using CanDoItAll.Modules.Workspace.ApiAccess;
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

internal sealed record SharedAutomationPage(ProcessDefinitionCatalogProjection Catalog,
    IReadOnlySet<ProcessDefinitionCatalogItemKey> Direct, IReadOnlySet<ProcessDefinitionCatalogItemKey> Editable);

internal sealed record SharedWorkflowPort(string Name, WorkflowPortDirection Direction, WorkflowValueShapeKind Shape, bool Required);
internal enum SharedWorkflowCommand { Inspect }

internal sealed record SharedWorkflowGraph(WorkflowCatalogItem Item, CanvasWorkbenchSurface Canvas,
    IReadOnlyDictionary<string, SharedWorkflowPort[]> Ports, bool Editable, bool Supported, WorkflowDefinition? AuthoringDefinition, WorkflowEditorScope? Editor) {
    public bool CanEditCurrent { get; init; }
    public bool IsCurrent { get; init; }
    public bool CanOperate { get; init; }
    public bool SupportsActivation { get; init; }
    public bool IsPrivate => !Item.Tags.Any(DefinitionSharingTags.IsManaged);
    public bool CanActivate => IsCurrent && CanOperate && CanEditCurrent && CanExecute && IsPrivate && SupportsActivation;
    public bool CanExecute { get; init; }
    public bool Executable => CanExecute && Supported;
}
internal enum SharedProcessLaunch { NotGranted, Unsupported, Unavailable, Ready }

internal sealed record SharedProcessGraph(ProcessDefinitionCanvasEditorProjection Canvas, ProcessDefinitionEditorProjection? Editor, SharedProcessLaunch Launch) {
    public bool Executable => Launch == SharedProcessLaunch.Ready;
    public bool Editable => Editor is not null;
    public AccountResourceRights DefinitionRights { get; init; }
}

internal sealed class SharedAutomationReader(SharedResourceAuthorization authorization, IWorkflowCatalogSearchService workflows,
    IWorkflowCatalogLookupService lookup, ProcessDefinitionCatalogProjectionService processes, IWorkflowCatalogService definitions, ProcessCanvasAuthoringAdapter processCanvas, ProcessExecutableDefinitionResolver processKeys, WorkflowChanges changes, ILogger<SharedAutomationReader> logger,
    IWorkflowComponentLibraryService components, IPromptGalleryService gallery,
    SharedProjectWebSession session, IProcessWorkspaceProjectionClient processClient,
    ProcessDefinitionAuthoringAdapter processEditor, ProcessStepAuthoringAdapter steps, ProcessRoleAuthoringAdapter roles) {
    private const int PageSize = 25;

    internal async Task<WorkflowCatalogPresentation> WorkflowCatalogAsync(int page, string search, WorkflowRuntimeBackendKind? backend, WorkflowLifecycleStatus? status, CancellationToken token) {
        var allowed = await authorization.ReadAsync(AccountResourceKind.Workflow, token);
        var result = await workflows.SearchDefinitionsAsync(new(search, status, page - 1, PageSize, backend) {
            Audience = new(allowed.PublishedCatalog, allowed.Direct.Keys.ToArray(), allowed.Dependencies.Select(row => row.Version!.Value).ToArray())
        }, token);
        var current = await authorization.ReadAsync(AccountResourceKind.Workflow, token);
        if (result.Items.Any(item => !Visible(current, item))) {
            throw new UnauthorizedAccessException();
        }
        var cards = result.Items.Select(item => new WorkflowCatalogCard(item.Id.Value, item.Name, item.Description,
            new(item.Status.ToString(), item.Status == WorkflowLifecycleStatus.Active ? "success" : "warning"), item.PreferredBackend.ToString(), item.UpdatedAtUtc.ToString("u"), [..item.Tags]) {
                Target = new(item.VersionId.Value, current.Has(item.Id.Value, AccountResourceRights.Edit))
            }).ToArray();
        return new() {
            Search = search, Cards = [..cards], DefinitionCount = result.TotalCount,
            Status = new((int?)status, [..Enum.GetValues<WorkflowLifecycleStatus>().Select(value => new WorkflowCatalogOption((int)value, value.ToString()))]),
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
        } else if (selected is null && pins.Count == 1) {
            detail = await definitions.GetDefinitionAsync(head.Id, new(pins.Single()), token);
        }
        if (detail?.Definition is not { } definition) { return null; }
        var item = new WorkflowCatalogItem(definition.Id, definition.VersionId, definition.Name, definition.Description, definition.Status,
            definition.RuntimePolicy.PreferredBackend, definition.UpdatedAtUtc) { Tags = detail.Tags };
        var current = await authorization.ReadAsync(AccountResourceKind.Workflow, token);
        if (!Visible(current, item)) { return null; }
        var editable = version is null && head.VersionId == item.VersionId && current.Has(id, AccountResourceRights.Edit);
        var document = WorkflowCanvasDefinitionMapper.FromDefinition(definition, []);
        var full = WorkflowCanvasDefinitionMapper.BuildSurface(document, [], [], [], [], new(), null);
        var canvas = new CanvasWorkbenchSurface {
            SurfaceId = full.SurfaceId, DependencySourceId = full.DependencySourceId, RootNodeId = definition.Graph.StartNodeId.Value,
            Nodes = [..full.Nodes.Select(n => new CanvasWorkbenchNode { Id = n.Id, Title = n.Title, Kind = n.Kind, Icon = n.Icon,
                Family = n.Family, AccentColor = n.AccentColor, X = n.X, Y = n.Y, IsReadOnly = true,
                ContextActions = [new() { ActionId = nameof(SharedWorkflowCommand.Inspect), Label = "Node details", MenuLabel = "Node details", Icon = "info" }] })],
            Links = [..full.Links.Select(link => new CanvasWorkbenchLink { SourceId = link.SourceId, TargetId = link.TargetId, Kind = link.Kind })]
        };
        canvas.Chrome.ShowQuickCreateRail = false;
        var ports = definition.Graph.Nodes.ToDictionary(node => node.Id.Value, node => node.Ports.Select(port =>
            new SharedWorkflowPort(port.Name, port.Direction, port.Shape.Kind, port.Required)).ToArray(), StringComparer.Ordinal);
        return new(item, canvas, ports, editable,
            SharedWorkflowExecution.IsSupported(definition), editable ? definition : null,
            editable ? await OpenEditorAsync(definition, token) : null) {
                CanEditCurrent = current.Has(id, AccountResourceRights.Edit),
                IsCurrent = head.VersionId == item.VersionId,
                CanOperate = (await session.RequireAccountAsync(token)).Scopes.Contains(ApiAccessScopeNames.OperateSharedWorkspace),
                SupportsActivation = SupportsActivation(definition),
                CanExecute = current.Has(id, AccountResourceRights.Execute)
            };
    }

    internal static bool SupportsActivation(WorkflowDefinition definition) =>
        definition.Status == WorkflowLifecycleStatus.Draft &&
        SharedWorkflowExecution.IsSupported(definition with { Status = WorkflowLifecycleStatus.Active });

    internal async Task<WorkflowDefinitionSaveOutcome> ActivateAsync(WorkflowCatalogItem selected, CancellationToken token) {
        var account = await session.RequireAccountAsync(token);
        var scope = changes.Scope;
        var id = selected.Id;
        var version = selected.VersionId;
        async ValueTask Authorize(bool write, CancellationToken cancellation) {
            var current = await session.RequireAccountAsync(cancellation);
            var access = await authorization.ReadAsync(AccountResourceKind.Workflow, cancellation, directOnly: true);
            var head = (await lookup.LookupDefinitionsAsync(new([id]), cancellation)).SingleOrDefault();
            if (head is null || head.Tags.Any(DefinitionSharingTags.IsManaged) ||
                scope != changes.Scope || account.UserId != current.UserId || access.AccountId != current.UserId ||
                !current.Scopes.Contains(ApiAccessScopeNames.OperateSharedWorkspace) ||
                !access.Has(id.Value, AccountResourceRights.Read | AccountResourceRights.Edit | AccountResourceRights.Execute)) {
                throw new UnauthorizedAccessException();
            }
        }
        await Authorize(true, token);
        var detail = await definitions.GetDefinitionAsync(id, version, token);
        if (detail is null || !SupportsActivation(detail.Definition) || detail.Tags.Any(DefinitionSharingTags.IsManaged)) {
            throw new UnauthorizedAccessException();
        }
        var saved = detail.Definition;
        var owner = new WorkflowDocumentOwner(definitions, logger, changes, Authorize);
        return await owner.Operations.Save(new(id, version, saved.Name, saved.Description, WorkflowLifecycleStatus.Active,
            saved.Graph, saved.RuntimePolicy) {
                InputParameters = saved.InputParameters, ExternalKey = saved.ExternalKey, ExternalNamespace = saved.ExternalNamespace
            }, token);
    }

    internal async Task<(WorkflowHeadObservation? Head, bool CanExecute)> ObserveEditAsync(WorkflowId id, CancellationToken token) {
        var access = await authorization.ReadAsync(AccountResourceKind.Workflow, token);
        if (!access.Has(id.Value, AccountResourceRights.Edit)) {
            return default;
        }
        var head = (await lookup.LookupDefinitionsAsync(new([id]), token)).SingleOrDefault();
        return (head is null ? null : new(id, head.VersionId), access.Has(id.Value, AccountResourceRights.Execute));
    }

    private static bool Visible(SharedResourceAccess access, WorkflowCatalogItem item) =>
        access.Has(item.Id.Value, AccountResourceRights.Read) || item.Status == WorkflowLifecycleStatus.Active && item.Tags.Contains(DefinitionSharingTags.Api) &&
        access.CanReadPublication(item.Id.Value, item.VersionId.Value);

    private async Task<WorkflowEditorScope> OpenEditorAsync(WorkflowDefinition opened, CancellationToken cancellationToken) {
        var account = await session.RequireAccountAsync(cancellationToken);
        var scope = changes.Scope;
        var allowPrompts = account.Scopes.Contains(ApiAccessScopeNames.ReadPrompts);
        var providers = allowPrompts ? (await components.ListProviderOptionsAsync(cancellationToken)).Where(item => item.IsEnabled).ToArray() : Array.Empty<WorkflowProviderOption>();
        async ValueTask Authorize(bool write, CancellationToken token) {
            var access = await authorization.ReadAsync(AccountResourceKind.Workflow, token);
            var current = await session.RequireAccountAsync(token);
            if (current.UserId != account.UserId || scope != changes.Scope ||
                !access.Has(opened.Id.Value, write ? AccountResourceRights.Edit : AccountResourceRights.Read)) {
                throw new UnauthorizedAccessException();
            }
        }
        var document = new WorkflowDocumentOwner(definitions, logger, changes, Authorize);
        async ValueTask AuthorizePrompt(bool write, CancellationToken token) {
            await Authorize(write, token);
            if (!(await session.RequireAccountAsync(token)).Scopes.Contains(ApiAccessScopeNames.ReadPrompts) ||
                (await ObserveEditAsync(opened.Id, token)).Head?.VersionId != (document.Accepted ?? opened).VersionId) {
                throw new UnauthorizedAccessException();
            }
        }
        await Authorize(true, cancellationToken);
        async ValueTask AuthorizeNewPrompt(CancellationToken token) {
            if (!(await session.RequireAccountAsync(token)).Scopes.Contains(ApiAccessScopeNames.WritePrompts)) {
                throw new UnauthorizedAccessException();
            }
        }
        WorkflowPromptBindingOwner? bindings = allowPrompts ? new(gallery, components, logger, changes, AuthorizePrompt, AuthorizeNewPrompt) : null;
        var owner = document.Operations;
        var operations = new WorkflowDocumentOperations(async (request, token) => {
            if (request.Id != opened.Id || request.ExpectedVersionId is not { } version) {
                return new WorkflowDefinitionSaveOutcome.Rejected(WorkflowSaveRejection.Access);
            }
            await Authorize(true, token);
            var original = (await definitions.GetDefinitionAsync(opened.Id, version, token))?.Definition;
            if (original is null) { return new WorkflowDefinitionSaveOutcome.Rejected(WorkflowSaveRejection.Conflict); }
            if (request.Graph.Nodes.Any(node => IsAcceptedPrompt(node, bindings))) {
                await AuthorizePrompt(true, token);
            }
            if (!KeepsAuthorizedBindings(original.Graph, request.Graph, bindings)) {
                return new WorkflowDefinitionSaveOutcome.Rejected(WorkflowSaveRejection.Access);
            }
            return await owner.Save(request with { Status = WorkflowLifecycleStatus.Draft, RuntimePolicy = original.RuntimePolicy,
                ExternalKey = original.ExternalKey, ExternalNamespace = original.ExternalNamespace }, token);
        }, async (definition, token) => {
            await Authorize(false, token);
            if (definition.Id != opened.Id || !KeepsAuthorizedBindings((document.Accepted ?? opened).Graph, definition.Graph, bindings)) { throw new UnauthorizedAccessException(); }
            return await owner.Validate(definition, token);
        }) {
            ReadCurrent = async (id, token) => id == opened.Id ? await owner.ReadCurrent!(id, token) : throw new UnauthorizedAccessException()
        };
        return new(operations, Authorize, bindings, account.Scopes.Contains(ApiAccessScopeNames.WritePrompts), providers);
    }

    private static bool KeepsAuthorizedBindings(WorkflowGraph original, WorkflowGraph proposed, WorkflowPromptBindingOwner? bindings) {
        var previous = original.Nodes.ToDictionary(node => node.Id);
        return proposed.Nodes.Where(HasBinding).All(node =>
            IsAcceptedPrompt(node, bindings) || previous.TryGetValue(node.Id, out var before) && before.Kind == node.Kind &&
            JsonNode.DeepEquals(JsonSerializer.SerializeToNode(before.Settings), JsonSerializer.SerializeToNode(node.Settings)));
    }

    private static bool IsAcceptedPrompt(WorkflowNode node, WorkflowPromptBindingOwner? bindings) =>
        node.Kind == WorkflowNodeKind.LlmCall && node.Settings is { ComponentId: { } id, AgentId: null, SubworkflowId: null,
            ExternalRequestKind: null, ExecutorId: null, ExecutorSettingsJson.Length: 0, ExecutionPolicy: null, Decision: null } &&
        bindings?.Accepted.Any(component => component.Id == id && component.ProviderProfileId == node.Settings.ProviderProfileId &&
            component.Model == node.Settings.Model && component.Instructions == node.Settings.Instructions) == true;

    private static bool HasBinding(WorkflowNode node) => node.Settings is not { AgentId: null, ComponentId: null, ProviderProfileId: null,
        SubworkflowId: null, ExecutorId: null, ExternalRequestKind: null, Decision: null } || node.Settings.ExecutorSettingsJson.Length != 0 ||
        node.Kind is WorkflowNodeKind.Executor or WorkflowNodeKind.Subworkflow or WorkflowNodeKind.AgentStep or WorkflowNodeKind.Artifact;

    internal async Task<string?> ResolveProcessKeyAsync(Guid id, CancellationToken token, Guid? projectId = null) {
        if (!(await authorization.ReadAsync(AccountResourceKind.Process, token, projectId)).CanReadPublication(id, null)) { return null; }
        return await processKeys.ResolveKeyAsync(ProcessWorkspaceShellScope.Global, new(id), token);
    }

    internal async Task<SharedProcessGraph?> ProcessGraphAsync(string key, CancellationToken token, Guid? projectId = null,
        SharedProcessGraph? previous = null) {
        if (string.IsNullOrWhiteSpace(key) || key.Length > 200) {
            return null;
        }
        ProcessDefinitionCatalogItemKey address = new(key);
        var id = ProcessDefinitionCatalogProjectionService.CreateDefinitionId(address).Value;
        var access = await authorization.ReadAsync(AccountResourceKind.Process, token, projectId);
        if (!access.CanReadPublication(id, null)) {
            return null;
        }
        var direct = access.Has(id, AccountResourceRights.Read);
        var canvas = direct ? await processCanvas.ReadAsync(ProcessWorkspaceShellScope.Global, address, token) : await processCanvas.ReadPublishedAsync(address, token);
        ProcessDefinitionEditorProjection? editor = null;
        if (canvas is not null && direct && access.Has(id, AccountResourceRights.Edit)) {
            var scope = ProcessWorkspaceShellScope.Global;
            var definition = await processEditor.ReadAsync(scope, address, token);
            var step = await steps.ReadAsync(scope, address, token);
            var role = await roles.ReadAsync(scope, address, token);
            if (canvas.Observation is null || definition.Observation != canvas.Observation ||
                step.Observation != canvas.Observation || role.Observation != canvas.Observation) {
                throw new InvalidOperationException("The process changed while its editors were loading. Reopen the current revision.");
            }
            editor = definition with {
                Canvas = canvas, RoleEditor = role,
                StepEditor = step with {
                    SubprocessOptions = step.SubprocessOptions.Where(o => access.Has(
                        ProcessDefinitionCatalogProjectionService.CreateDefinitionId(o.DefinitionKey).Value, AccountResourceRights.Read)).ToArray()
                }
            };
        }
        var launch = SharedProcessLaunch.NotGranted;
        if (canvas?.Observation is { } observed && access.Has(id, AccountResourceRights.Execute)) {
            launch = previous is { Launch: SharedProcessLaunch.Ready or SharedProcessLaunch.Unsupported } && previous.Canvas.Observation == observed
                ? previous.Launch
                : await CheckLaunchAsync(observed, token);
        }
        var current = await authorization.ReadAsync(AccountResourceKind.Process, token, projectId);
        return canvas is not null && current.CanReadPublication(id, null) && (!direct || current.Has(id, AccountResourceRights.Read))
            ? new(canvas, current.Has(id, AccountResourceRights.Edit) ? editor : null,
                current.Has(id, AccountResourceRights.Execute) ? launch : SharedProcessLaunch.NotGranted) {
                DefinitionRights = current.LinkedGrants?.GetValueOrDefault(id) ?? default
            }
            : null;
    }

    private async Task<SharedProcessLaunch> CheckLaunchAsync(ProcessAuthoringObservation observed, CancellationToken token) {
        try {
            var publication = await processKeys.ResolveObservedGlobalAsync(observed, token);
            if (publication is null) {
                return SharedProcessLaunch.Unavailable;
            }
            return SharedProcessExecution.IsSupported(publication) ? SharedProcessLaunch.Ready : SharedProcessLaunch.Unsupported;
        } catch (InvalidOperationException error) {
            logger.LogWarning("Cannot resolve the process publication for shared launch ({DefinitionKey}, {Failure}).",
                observed.DefinitionKey.Value, error.GetType().Name);
            return SharedProcessLaunch.Unavailable;
        }
    }

    private async Task<IProcessWorkspaceProjectionClient> ProcessWriterAsync(string openedKey, ProcessDefinitionCatalogItemKey key,
        ProcessWorkspaceShellScope scope, Guid operationId, CancellationToken token,
        Func<CancellationToken, ValueTask>? revalidateAgent = null) {
        var id = ProcessDefinitionCatalogProjectionService.CreateDefinitionId(key).Value;
        if (key.Value != openedKey || scope != ProcessWorkspaceShellScope.Global || operationId == Guid.Empty) {
            throw new UnauthorizedAccessException();
        }
        var (user, _) = await session.RequireBrowserBindingAsync(token);
        async ValueTask RequireAsync(bool write, CancellationToken current) {
            if (write && revalidateAgent is not null) {
                await revalidateAgent(current);
            }
            if ((await session.RequireAccountAsync(current)).UserId != user ||
                    !(await authorization.ReadAsync(AccountResourceKind.Process, current)).Has(id, write ? AccountResourceRights.Edit : AccountResourceRights.Read)) {
                throw new UnauthorizedAccessException();
            }
        }
        await RequireAsync(true, token);
        return processClient.WithUiAuthority(new(changes.Scope, null, operationId, user.ToString("D"), RequireAsync));
    }

    internal async Task<ProcessDefinitionCanvasCommandReceipt> SaveProcessAsync(string openedKey, ProcessDefinitionCanvasCommand command, CancellationToken token) {
        if (command.ModelDecision is not null) {
            throw new UnauthorizedAccessException("Shared process editing does not grant access to local decision targets.");
        }
        var client = await ProcessWriterAsync(openedKey, command.DefinitionKey, command.Scope, command.OperationId, token);
        var result = await client.ExecuteDefinitionCanvasCommandAsync(command, token);
        return result.Receipt;
    }

    internal async Task<ProcessDefinitionRoleCommandReceipt> SaveRoleAsync(string openedKey, ProcessDefinitionRoleEditorCommand command, CancellationToken token) {
        var client = await ProcessWriterAsync(openedKey, command.DefinitionKey, command.Scope, command.OperationId, token);
        var result = await client.ExecuteDefinitionRoleEditorCommandAsync(command, token);
        return result.Receipt;
    }

    internal async Task<ProcessAuthoringOutcome> RenameStepAsync(ProcessStepTitleChange change, Func<CancellationToken, ValueTask> revalidateAgent,
        CancellationToken token) {
        var client = await ProcessWriterAsync(change.DefinitionKey.Value, change.DefinitionKey, ProcessWorkspaceShellScope.Global,
            change.OperationId, token, revalidateAgent);
        return await client.RenameStepAsync(change, token);
    }

    internal async Task<ProcessDefinitionStepCommandReceipt> SaveStepAsync(string openedKey, ProcessDefinitionStepEditorCommand command, CancellationToken token) {
        if (command.Draft.ModelDecision is not null) {
            throw new UnauthorizedAccessException("Shared process editing does not grant access to local decision targets.");
        }
        var client = await ProcessWriterAsync(openedKey, command.DefinitionKey, command.Scope, command.OperationId, token);
        var child = command.Draft.SubprocessMapping.ProcessKey;
        if (!string.IsNullOrWhiteSpace(child)) {
            var dependency = ProcessDefinitionCatalogProjectionService.CreateDefinitionId(new(child)).Value;
            var allowed = await authorization.ReadAsync(AccountResourceKind.Process, token);
            if (!allowed.Has(dependency, AccountResourceRights.Read)) {
                throw new UnauthorizedAccessException();
            }
        }
        var result = await client.ExecuteDefinitionStepEditorCommandAsync(command, token);
        return result.Receipt;
    }

    internal async Task<SharedAutomationPage> ProcessesAsync(ProcessDefinitionCatalogQueryProjection query, CancellationToken token, Guid? projectId = null) {
        var access = await authorization.ReadAsync(AccountResourceKind.Process, token, projectId);
        var source = await processes.GetCompleteCatalogItemsAsync(ProcessWorkspaceShellScope.Global, cancellationToken: token);
        var rows = new List<(Guid Id, bool Direct, ProcessDefinitionCatalogItemProjection Item)>();
        foreach (var item in source) {
            var id = ProcessDefinitionCatalogProjectionService.CreateDefinitionId(item.Key).Value;
            var direct = access.Has(id, AccountResourceRights.Read);
            if (!direct && (!item.CanLaunch || !access.CanReadPublication(id, null))) {
                continue;
            }
            var visible = item;
            if (!direct && item.HasDraft) {
                if (await processCanvas.ReadPublicationSummaryAsync(item.Key, token) is not { } published) {
                    continue;
                }
                var (name, description) = published;
                visible = new(item.Key, item.ScopeKind, name, description, ProcessDefinitionCatalogItemStatus.Published,
                    string.Empty, string.Empty, default, 0);
            }
            rows.Add((id, direct, visible));
        }
        var current = await authorization.ReadAsync(AccountResourceKind.Process, token, projectId);
        var allowed = rows.Where(row => row.Direct ? current.Has(row.Id, AccountResourceRights.Read) : current.CanReadPublication(row.Id, null))
            .OrderBy(row => row.Item.Name, StringComparer.OrdinalIgnoreCase).ThenBy(row => row.Item.Key.Value, StringComparer.Ordinal).ToArray();
        var catalog = processes.ProjectItems(ProcessWorkspaceShellScope.Global, query, allowed.Select(r => r.Item).ToArray());
        return new(catalog, allowed.Where(r => r.Direct).Select(r => r.Item.Key).ToHashSet(),
            allowed.Where(r => r.Direct && current.Has(r.Id, AccountResourceRights.Edit)).Select(r => r.Item.Key).ToHashSet());
    }
}
