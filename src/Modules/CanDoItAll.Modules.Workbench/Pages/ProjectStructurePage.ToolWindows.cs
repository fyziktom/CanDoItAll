using CanDoItAll.Components.CanvasLib;
using CanDoItAll.FileTools.FileBrowser;
using CanDoItAll.SharedKernel;
using Microsoft.Extensions.Logging;
using CanDoItAll.Infrastructure.Editing;

namespace CanDoItAll.Modules.Workbench.Pages;

public partial class ProjectStructurePage
{
    private const string ToolboxWindowKey = "project-structure.toolbox";
    private const string ObjectIndexWindowKey = "project-structure.objectIndex";
    private string structureToolboxSearchText = string.Empty;
    private string objectIndexSearchText = string.Empty;
    private string? expandedToolboxGroupKey;
    private ProjectStructureFileCollectionRequest? fileBrowserRequest;
    private ProjectStructureFileCollectionOpening? fileBrowserOpening;
    private ProjectStructureActionContext? fileBrowserContext;
    private EditingObservation? fileBrowserAccess;
    private readonly Queue<ProjectStructureFileActionOutcome> fileActionOutcomes = new();

    internal IReadOnlyList<ProjectStructureFileActionOutcome> FileActionOutcomes => fileActionOutcomes.ToArray();

    private async Task PrepareFileBrowserOpeningAsync() {
        var request = CurrentFileBrowserRequest;
        if (fileBrowserOpening is not null && fileBrowserContext is { } current && IsCurrentAction(current) &&
            fileBrowserOpening.Request == request) {
            return;
        }
        RetireFileBrowserOpening();
        await DisposeRetiredNodeSessionsAsync();
        var context = CaptureActionContext();
        if (MemberAccess is { } member) {
            if (member.OpenFiles is null || request is not ProjectStructureProjectFileCollectionRequest ||
                member.Project != context.Admission || request.ProjectId != ProjectId) {
                throw new UnauthorizedAccessException("This file collection is not available for the assigned project.");
            }
            async Task RequireMemberAsync(CancellationToken token) {
                await member.RequireAsync(false, token);
                if (!IsCurrentAction(context) || !ReferenceEquals(MemberAccess, member) || !ReferenceEquals(fileBrowserContext, context)) {
                    throw new UnauthorizedAccessException("Reopen files in the current project.");
                }
            }
            fileBrowserContext = context;
            await RequireMemberAsync(deferredCompletionCts.Token);
            fileBrowserOpening = new(request, RequireMemberAsync) { Member = member };
            return;
        }
        var node = CurrentFileBrowserNode;
        var access = ObserveActionAccess();
        fileBrowserContext = context;
        fileBrowserAccess = access;
        async Task EnsureCurrentAsync(CancellationToken token) {
            try {
                if (!ReferenceEquals(fileBrowserAccess, access)) {
                    throw new UnauthorizedAccessException("The original file collection has retired.");
                }
                await AuthorizeActionAsync(context, access, write: false, token);
                await EnsureFileOriginAsync(context, request.ProjectId, node, token);
                await AuthorizeActionAsync(context, access, write: false, token);
                if (!ReferenceEquals(fileBrowserAccess, access)) {
                    throw new UnauthorizedAccessException("The original file collection changed during authorization.");
                }
            } catch (Exception failure) {
                Logger.LogWarning("File collection authorization failed. ProjectId={ProjectId} Collection={Collection} FailureType={FailureType}.",
                    context.Admission.ProjectId, request.Identity, failure.GetType().Name);
                throw;
            }
        }
        try {
            await access.StartAsync(_ => Task.CompletedTask, () => InvokeAsync(() => {
                if (ReferenceEquals(fileBrowserAccess, access)) {
                    RetireFileBrowserOpening();
                    workflowFeedback = "The original file collection access ended. Reopen it with current access.";
                    workflowFeedbackTone = "warn";
                    StateHasChanged();
                }
            }));
            await EnsureCurrentAsync(deferredCompletionCts.Token);
            fileBrowserOpening = new(request, EnsureCurrentAsync);
        } catch {
            RetireFileBrowserOpening();
            throw;
        }
    }

    private void RetireFileBrowserOpening() {
        fileBrowserOpening = null;
        fileBrowserContext = null;
        if (fileBrowserAccess is { } access) {
            fileBrowserAccess = null;
            access.Stop();
            retiredAuthoringSessions.Add(access);
        }
    }

    private async Task EnsureFileOriginAsync(ProjectStructureActionContext context, Guid targetProject, ProjectStructureNode? expectedNode,
        CancellationToken cancellationToken) {
        if (!IsCurrentAction(context)) {
            throw new ProjectStructureEditConflictException();
        }
        var expected = targetProject == context.Admission.ProjectId ? context.Admission
            : context.Surface.HierarchyAdmissions.GetValueOrDefault(targetProject)
                ?? throw new ProjectStructureEditConflictException();
        var original = await ProjectWorkbenchService.GetStructureAsync(context.Admission.ProjectId, cancellationToken);
        if (!IsCurrentAction(context) || original.ExpectedProjectAdmission != context.Admission) {
            throw new CanDoItAll.Modules.Projects.ProjectWriteAdmissionRejectedException(context.Admission);
        }
        if (expectedNode is not null) {
            var current = original.Nodes.SingleOrDefault(node => node.Id == expectedNode.Id);
            if (current is null || current.IsSystemManaged != expectedNode.IsSystemManaged ||
                (!current.IsSystemManaged && current.RecordId != expectedNode.RecordId) || current.ObjectType != expectedNode.ObjectType ||
                current.ObjectSubtype != expectedNode.ObjectSubtype || current.ParentId != expectedNode.ParentId ||
                current.ArtifactKind != expectedNode.ArtifactKind || current.ArtifactId != expectedNode.ArtifactId ||
                current.StorageObjectReferenceJson != expectedNode.StorageObjectReferenceJson || current.RelatedProjectId != expectedNode.RelatedProjectId ||
                current.NodeReferences?.InfrastructureStorageCatalogId != expectedNode.NodeReferences?.InfrastructureStorageCatalogId) {
                throw new ProjectStructureEditConflictException();
            }
        }
        if (targetProject != context.Admission.ProjectId) {
            var target = await ProjectWorkbenchService.GetStructureAsync(targetProject, cancellationToken);
            if (!IsCurrentAction(context) || target.ExpectedProjectAdmission != expected) {
                throw new CanDoItAll.Modules.Projects.ProjectWriteAdmissionRejectedException(expected);
            }
        }
    }

    private void RecordFileActionOutcome(ProjectStructureFileActionOutcome outcome) {
        fileActionOutcomes.Enqueue(outcome);
        while (fileActionOutcomes.Count > 16) {
            fileActionOutcomes.Dequeue();
        }
        Logger.LogInformation("File action outcome. OpeningId={OpeningId} Collection={Collection} Action={Action} Outcome={Outcome}.",
            outcome.OpeningId, outcome.Collection.Identity, outcome.Action, outcome.Kind);
    }

    private CanvasWorkbenchWindowState ToolboxWindowState => ResolveToolboxWindowState();

    private CanvasWorkbenchWindowState ObjectIndexWindowState => ResolveObjectIndexWindowState();

    private string FileBrowserWindowKey => ProjectStructureFileBrowserWindowKey.Persisted.Value;

    private CanvasWorkbenchWindowState FileBrowserWindowState => ResolveFileBrowserWindowState();

    private ProjectStructureFileCollectionRequest CurrentFileBrowserRequest
        => fileBrowserRequest ?? new ProjectStructureProjectFileCollectionRequest(
            ProjectId,
            surface?.ProjectName ?? "Project files");

    private ProjectStructureNode? CurrentFileBrowserNode
        => CurrentFileBrowserRequest is ProjectStructureNodeFileCollectionRequest nodeRequest
            ? ResolveNode(nodeRequest.NodeId)
            : null;

    private bool CanOpenCurrentFileBrowserNodeInExplorer
        => CurrentFileBrowserNode is { } node && CanShowLocalOpen(node);

    private bool IsObjectIndexWindowLoaded
        => ObjectIndexWindowState is { IsVisible: true, IsMinimized: false };

    private IReadOnlyList<ProjectStructureNode> ObjectIndexWindowNodes
        => IsObjectIndexWindowLoaded ? outlineNodes : [];

    private string ObjectIndexWindowSummary
        => IsObjectIndexWindowLoaded
            ? $"{surface?.Nodes.Count ?? 0} nodes - {selectedNodeIds.Count} selected"
            : "Paused until expanded";

    private IReadOnlyList<ProjectStructureInspectorCreateGroup> ToolboxCreateGroups
        => BuildToolboxCreateGroups();

    private string ToolboxSourceLabel
        => selectedNode is null
            ? "Canvas root"
            : selectedNode.Title;

    private bool HasToolboxSearch
        => !string.IsNullOrWhiteSpace(structureToolboxSearchText);

    private Task HandleToolboxWindowStateChangedAsync(CanvasWorkbenchWindowState state)
        => PersistWindowStateAsync(ToolboxWindowKey, state);

    private async Task HandleFileBrowserWindowStateChangedAsync(CanvasWorkbenchWindowState state) {
        if (!state.IsVisible) {
            RetireFileBrowserOpening();
        }
        await PersistWindowStateAsync(FileBrowserWindowKey, state);
    }

    private Task OpenCurrentFileBrowserNodeInExplorerAsync()
        => CurrentFileBrowserNode is { } node
            ? OpenAttachmentLocallyAsync(node)
            : Task.CompletedTask;


    private async Task OpenToolboxAsync()
    {
        var state = ResolveToolboxWindowState();
        state.IsVisible = true;
        state.IsMinimized = false;
        await PersistWindowStateAsync(ToolboxWindowKey, state);
    }

    private Task OpenProjectFileBrowserAsync()
        => TryHandleFileBrowserActionAsync(ProjectStructureFileActions.BrowseFilesId, nodeId: null);

    private async Task<bool> TryHandleFileBrowserActionAsync(string actionId, string? nodeId)
    {
        if (!ProjectStructureFileActions.IsBrowseFiles(actionId) || surface is null)
        {
            return false;
        }

        ProjectStructureNode? node = string.IsNullOrWhiteSpace(nodeId) ? null : ResolveNode(nodeId);
        if (!string.IsNullOrWhiteSpace(nodeId) && node is null)
        {
            workflowFeedback = "The selected file collection no longer exists.";
            workflowFeedbackTone = "warn";
            await InvokeAsync(StateHasChanged);
            return true;
        }

        try
        {
            RetireFileBrowserOpening();
            fileBrowserRequest = FileActionCoordinator.CreateRequest(
                ProjectId,
                surface.ProjectName,
                node);
            await PrepareFileBrowserOpeningAsync();
            CanvasWorkbenchWindowState state = ResolveFileBrowserWindowState();
            state.IsVisible = true;
            state.IsMinimized = false;
            await PersistWindowStateAsync(FileBrowserWindowKey, state);
        }
        catch (FileBrowserProviderException exception)
        {
            workflowFeedback = exception.Error.Message;
            workflowFeedbackTone = "warn";
            await InvokeAsync(StateHasChanged);
        }
        catch (UnauthorizedAccessException exception) {
            workflowFeedback = exception.Message;
            workflowFeedbackTone = "warn";
            await InvokeAsync(StateHasChanged);
        }

        return true;
    }

    private CanvasWorkbenchWindowState ResolveToolboxWindowState()
    {
        var uiState = ResolveEditableUiState();
        if (uiState.WindowStates.TryGetValue(ToolboxWindowKey, out var state))
        {
            return CanvasWorkbenchWindowState.Normalize(state);
        }

        return CanvasWorkbenchWindowState.Normalize(new CanvasWorkbenchWindowState
        {
            IsVisible = false
        });
    }

    private CanvasWorkbenchWindowState ResolveObjectIndexWindowState()
    {
        var uiState = ResolveEditableUiState();
        return uiState.WindowStates.TryGetValue(ObjectIndexWindowKey, out var state)
            ? CanvasWorkbenchWindowState.Normalize(state)
            : CanvasWorkbenchWindowState.Normalize(new CanvasWorkbenchWindowState
            {
                IsVisible = false
            });
    }

    private CanvasWorkbenchWindowState ResolveFileBrowserWindowState()
    {
        var uiState = ResolveEditableUiState();
        return uiState.WindowStates.TryGetValue(FileBrowserWindowKey, out var state)
            ? CanvasWorkbenchWindowState.Normalize(state)
            : CanvasWorkbenchWindowState.Normalize(new CanvasWorkbenchWindowState
            {
                IsVisible = false
            });
    }

    private IReadOnlyList<ProjectStructureInspectorCreateGroup> BuildToolboxCreateGroups()
    {
        var groups = BuildInspectorCreateGroups(selectedNode?.ObjectType)
            .Select(group =>
            {
                var actions = group.Actions
                    .Where(MatchesStructureToolboxSearch)
                    .ToList();

                return new ProjectStructureInspectorCreateGroup(group.Key, group.Label, group.Description, group.IsOpen, actions);
            })
            .Where(group => group.Actions.Count > 0)
            .ToList();

        if (groups.Count == 0)
        {
            expandedToolboxGroupKey = null;
            return groups;
        }

        if (HasToolboxSearch)
        {
            return groups
                .Select(group => group with { IsOpen = true })
                .ToList();
        }

        expandedToolboxGroupKey = ResolveExpandedToolboxGroupKey(groups);
        return groups
            .Select(group => group with { IsOpen = string.Equals(group.Key, expandedToolboxGroupKey, StringComparison.Ordinal) })
            .ToList();
    }

    private void ExpandToolboxGroup(string groupKey)
    {
        if (HasToolboxSearch)
        {
            return;
        }

        expandedToolboxGroupKey = groupKey;
    }

    private string ResolveExpandedToolboxGroupKey(IReadOnlyList<ProjectStructureInspectorCreateGroup> groups)
    {
        if (!string.IsNullOrWhiteSpace(expandedToolboxGroupKey) &&
            groups.Any(group => string.Equals(group.Key, expandedToolboxGroupKey, StringComparison.Ordinal)))
        {
            return expandedToolboxGroupKey;
        }

        return groups.FirstOrDefault(group => group.IsOpen)?.Key ?? groups[0].Key;
    }

    private bool MatchesStructureToolboxSearch(CanvasWorkbenchAction action)
    {
        if (!HasToolboxSearch)
        {
            return true;
        }

        var search = structureToolboxSearchText.Trim();
        return action.Label.Contains(search, StringComparison.OrdinalIgnoreCase) ||
               action.Description.Contains(search, StringComparison.OrdinalIgnoreCase) ||
               action.MenuLabel.Contains(search, StringComparison.OrdinalIgnoreCase);
    }

    private void EnsureSelectionScopedToolboxWindowState(CanvasWorkbenchUiState uiState)
    {
        if (surface is null ||
            uiState.WindowStates.ContainsKey(ToolboxWindowKey) ||
            selectedNodeIds.Count != 1)
        {
            return;
        }

        var selectedNodeId = selectedNodeIds[0];
        var sourceNode = surface.Nodes.FirstOrDefault(node => string.Equals(node.Id, selectedNodeId, StringComparison.Ordinal));
        if (sourceNode is null || sourceNode.ObjectType == ProjectObjectType.ProjectRoot)
        {
            return;
        }

        uiState.WindowStates[ToolboxWindowKey] = CanvasWorkbenchWindowState.Normalize(new CanvasWorkbenchWindowState
        {
            IsVisible = true
        });
    }
}
