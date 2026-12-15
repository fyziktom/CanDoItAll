using CanDoItAll.Components.CanvasLib;
using CanDoItAll.Modules.Workbench.CanvasAdapters;
using CanDoItAll.SharedKernel;
using Microsoft.AspNetCore.Components;

namespace CanDoItAll.Modules.Workbench.Pages;

public partial class ProjectStructurePage
{
    private sealed record ProjectStructureInspectorAction(
        string ActionId,
        string Label,
        string Icon,
        string Tone);

    private sealed record ProjectStructureNodeEditModel(
        CanvasWorkbenchAction Action,
        CanvasWorkbenchCreateActionRequest Request);

    private IReadOnlyList<ProjectStructureInspectorAction> ResolveInspectorActions(ProjectStructureNode node) =>
        BuildInspectorActions(node).Where(action => AllowsAction(action.ActionId, node)).ToArray();

    private IReadOnlyList<ProjectStructureInspectorAction> BuildInspectorActions(ProjectStructureNode node) {
        if (node.ProjectRole != ProjectStructureProjectRole.None)
        {
            return ResolveProjectInspectorActions(node);
        }

        if (IsReadOnlyProjectedFileCollection(node))
        {
            return ResolveReadOnlyFileCollectionInspectorActions(node);
        }

        var actions = new List<ProjectStructureInspectorAction>();
        if (CanEditNode(node))
        {
            actions.Add(new ProjectStructureInspectorAction(
                ProjectStructureActionCatalogAdapter.EditActionId,
                "Edit",
                "draw",
                "accent"));
        }

        if (ProjectStructureFileActions.CanBrowseFiles(node))
        {
            actions.Add(new ProjectStructureInspectorAction(
                ProjectStructureFileActions.BrowseFilesId,
                ProjectStructureFileActions.BrowseFilesLabel,
                ProjectStructureFileActions.BrowseFilesIcon,
                ProjectStructureFileActions.BrowseFilesTone));
        }

        if (HasMermaidViewer(node))
        {
            actions.Add(new ProjectStructureInspectorAction("mermaid:view", "View Mermaid", "schema", "accent"));
        }

        actions.Add(new ProjectStructureInspectorAction("copy-id", "Copy id", "copy", "ghost"));
        actions.Add(new ProjectStructureInspectorAction("copy-info", "Copy info", "copy", "primary"));
        actions.Add(new ProjectStructureInspectorAction("copy-subtree-ids", "Copy tree ids", "copy", "sky"));

        var runtimeLaunch = RuntimeLauncher.Resolve(node);
        if (RuntimeLauncher.IsAvailable && runtimeLaunch.IsSuccess)
        {
            var capabilities = runtimeLaunch.EffectiveCapabilities;
            if (capabilities.Direct.IsAvailable)
            {
                actions.Add(new ProjectStructureInspectorAction("runtime:open", "Run", "play_arrow", "accent"));
            }

            if (capabilities.Terminal.IsAvailable)
            {
                actions.Add(new ProjectStructureInspectorAction("runtime:terminal", "Open terminal", "terminal", "sky"));
            }

            if (capabilities.Elevation.IsAvailable)
            {
                actions.Add(new ProjectStructureInspectorAction("runtime:admin", "Elevated launch", "admin_panel_settings", "warn"));
            }

            if (RuntimeLauncher.IsRunning(node.Id))
            {
                actions.Add(new ProjectStructureInspectorAction("runtime:stop", "Stop", "stop_circle", "warn"));
            }
        }

        if (CanShowLocalOpen(node))
        {
            actions.Add(new ProjectStructureInspectorAction("open-local", "Show in folder", "folder_open", "primary"));
        }

        if (CanOpenIpfsNodeInNewTab(node))
        {
            actions.Add(new ProjectStructureInspectorAction("open-new-tab", "Open in New Tab", "open", "accent"));
        }

        actions.AddRange(ProjectStructureNodeHelpers.ResolveInspectorCommands(node).Select(MapCommandAction));
        actions.Add(new ProjectStructureInspectorAction(ProjectStructureActionCatalogAdapter.SummaryActionId, "Summary", "summary", "sky"));

        if (node.ObjectType == ProjectObjectType.ProcessDefinition)
        {
            actions.Add(new ProjectStructureInspectorAction("estimate-process", "Estimate", "query_stats", "sky"));
            actions.Add(new ProjectStructureInspectorAction("start-process", "Start", "play_arrow", "mint"));
        }
        else if (CanLinkExistingProcess(node))
        {
            actions.Add(new ProjectStructureInspectorAction("add-process", "Add process", "account_tree", "mint"));
        }

        if (node.ObjectType == ProjectObjectType.WorkflowDefinition)
        {
            actions.Add(new ProjectStructureInspectorAction("start-workflow", "Start workflow", "play_arrow", "mint"));
        }
        else if (CanLinkExistingWorkflow(node))
        {
            actions.Add(new ProjectStructureInspectorAction("add-workflow", "Add workflow", "flow", "accent"));
        }

        actions.Add(new ProjectStructureInspectorAction("connect", "Connect selected", "link", "ghost"));
        actions.Add(new ProjectStructureInspectorAction("reconnect", "Reconnect", "relink", "primary"));
        actions.Add(new ProjectStructureInspectorAction("disconnect", "Disconnect", "link_off", "ghost"));
        actions.Add(new ProjectStructureInspectorAction("move-descendants-to-subproject", "To subproject", "fork", "primary"));
        actions.Add(new ProjectStructureInspectorAction("export-image", "Export image", "image", "accent"));

        if (CanCreateTranscript(node))
        {
            actions.Add(new ProjectStructureInspectorAction("transcript:create", "Create transcript", "transcript", "mint"));
        }

        if (HasTranscriptActions(node))
        {
            actions.Add(new ProjectStructureInspectorAction("transcript:summarize", "Summarize", "summary", "accent"));
            actions.Add(new ProjectStructureInspectorAction("transcript:find-my-tasks", "Find my tasks", "task", "warn"));
            actions.Add(new ProjectStructureInspectorAction("transcript:find-others-deliveries", "Find others delivery to me", "people", "sky"));
        }

        if (node.ObjectType == ProjectObjectType.ProjectBlock)
        {
            actions.Add(new ProjectStructureInspectorAction("block:change-type", "Change block", "swap_horiz", "accent"));
        }

        if (node.ObjectType == ProjectObjectType.Note)
        {
            actions.Add(new ProjectStructureInspectorAction("note:convert-to-block", "Convert", "swap_horiz", "accent"));
        }

        actions.Add(new ProjectStructureInspectorAction("delete", "Delete", "delete", "danger"));
        return actions;
    }

    private IReadOnlyList<ProjectStructureInspectorAction> ResolveReadOnlyFileCollectionInspectorActions(
        ProjectStructureNode node)
    {
        var actions = new List<ProjectStructureInspectorAction>
        {
            new(
                ProjectStructureFileActions.BrowseFilesId,
                ProjectStructureFileActions.BrowseFilesLabel,
                ProjectStructureFileActions.BrowseFilesIcon,
                ProjectStructureFileActions.BrowseFilesTone),
            new("copy-id", "Copy id", "copy", "ghost"),
            new("copy-info", "Copy info", "copy", "primary")
        };

        if (CanShowLocalOpen(node))
        {
            actions.Insert(1, new ProjectStructureInspectorAction(
                "open-local",
                "Open in Explorer",
                "folder_open",
                "primary"));
        }

        return actions;
    }

    private static bool IsReadOnlyProjectedFileCollection(ProjectStructureNode node)
        => node.IsSystemManaged &&
           node.ObjectType == ProjectObjectType.File &&
           string.Equals(node.ObjectSubtype, "folder", StringComparison.OrdinalIgnoreCase) &&
           ProjectStructureFileActions.CanBrowseFiles(node);

    private static IReadOnlyList<ProjectStructureInspectorAction> ResolveProjectInspectorActions(ProjectStructureNode node)
    {
        var actions = new List<ProjectStructureInspectorAction>
        {
            new(ProjectStructureActionCatalogAdapter.EditActionId, "Edit", "draw", "accent"),
            new(InspectorOpenAction, "Open", "open", "primary"),
            new(
                ProjectStructureFileActions.BrowseFilesId,
                ProjectStructureFileActions.BrowseFilesLabel,
                ProjectStructureFileActions.BrowseFilesIcon,
                ProjectStructureFileActions.BrowseFilesTone),
            new("copy-id", "Copy id", "copy", "ghost"),
            new("copy-info", "Copy info", "copy", "primary"),
            new("copy-subtree-ids", "Copy tree ids", "copy", "sky"),
            new(ProjectStructureActionCatalogAdapter.SummaryActionId, "Summary", "summary", "sky"),
            new("connect", "Connect selected", "link", "ghost"),
            new("export-image", "Export image", "image", "accent")
        };

        if (node.ProjectRole is ProjectStructureProjectRole.Subproject or
            ProjectStructureProjectRole.ParentProject or
            ProjectStructureProjectRole.AdditionalParentProject)
        {
            actions.Insert(1, new ProjectStructureInspectorAction("project:open-structure", "Open structure tab", "open", "accent"));
        }

        if (node.ProjectRole is ProjectStructureProjectRole.ActiveProject or ProjectStructureProjectRole.Subproject)
        {
            actions.Add(new ProjectStructureInspectorAction("project:add-subproject", "Add subproject", "fork", "accent"));
        }

        if (node.ProjectRole == ProjectStructureProjectRole.Subproject)
        {
            actions.Add(new ProjectStructureInspectorAction("project:reconnect-subproject", "Reconnect parent", "relink", "primary"));
        }

        return actions;
    }

    private static ProjectStructureInspectorAction MapCommandAction(ProjectStructureCommandKind command)
        => command switch
        {
            ProjectStructureCommandKind.Open => new ProjectStructureInspectorAction(InspectorOpenAction, ProjectStructureNodeHelpers.ResolveCommandLabel(command), "open", "primary"),
            ProjectStructureCommandKind.Wizard => new ProjectStructureInspectorAction("command:wizard", ProjectStructureNodeHelpers.ResolveCommandLabel(command), "prompt", "accent"),
            ProjectStructureCommandKind.Branch => new ProjectStructureInspectorAction("command:branch", ProjectStructureNodeHelpers.ResolveCommandLabel(command), "fork", "accent"),
            ProjectStructureCommandKind.MarkUsed => new ProjectStructureInspectorAction("command:mark-used", ProjectStructureNodeHelpers.ResolveCommandLabel(command), "use", "mint"),
            ProjectStructureCommandKind.Skip => new ProjectStructureInspectorAction("command:skip", ProjectStructureNodeHelpers.ResolveCommandLabel(command), "skip", "ghost"),
            _ => new ProjectStructureInspectorAction("command:test", ProjectStructureNodeHelpers.ResolveCommandLabel(command), "test", "warn")
        };

    private IReadOnlyList<ProjectStructureSupportPanelContextAction> ResolveSupportPanelContextActions(ProjectStructureNode node)
        => ResolveInspectorActions(node)
            .Select(action => new ProjectStructureSupportPanelContextAction(
                action.ActionId,
                action.Label,
                action.Icon,
                action.Tone))
            .ToList();

    private async Task ExecuteInspectorActionAsync(ProjectStructureNode node, string actionId,
        ProjectStructureActionContext? capturedContext = null) {
        if (!AllowsAction(actionId, node)) {
            return;
        }
        var actionContext = capturedContext ?? CaptureActionContext();
        if (!IsCurrentAction(actionContext)) {
            return;
        }
        if (await TryHandleFileBrowserActionAsync(actionId, node.Id))
        {
            return;
        }

        switch (actionId)
        {
            case OpenNodeAction or InspectorOpenAction when MemberAccess is not null:
                await OpenMemberNodeAsync(node);
                break;
            case ProjectStructureActionCatalogAdapter.EditActionId:
                await OpenEditDialogAsync(node, actionContext);
                break;
            case "mermaid:view":
                await OpenMermaidViewerAsync(node);
                await InvokeAsync(StateHasChanged);
                break;
            case "runtime:open":
                await LaunchRuntimeAsync(node, ProjectStructureRuntimeLaunchMode.Direct, actionContext);
                break;
            case "runtime:terminal":
                await LaunchRuntimeAsync(node, ProjectStructureRuntimeLaunchMode.Terminal, actionContext);
                break;
            case "runtime:admin":
                await LaunchRuntimeAsync(node, ProjectStructureRuntimeLaunchMode.Elevated, actionContext);
                break;
            case "runtime:stop":
                await StopRuntimeAsync(node, CurrentRuntimeIdentity(node, actionContext), actionContext);
                break;
            case RuntimePreviewActionId:
                if (TryResolveRuntimePreviewLink(node, out var runtimePreviewLink))
                {
                    OpenWebPreviewDialog(node, runtimePreviewLink);
                    await InvokeAsync(StateHasChanged);
                }
                break;
            case "open-local":
                await OpenAttachmentLocallyAsync(node);
                break;
            case "open-new-tab":
                await OpenArtifactInNewTabAsync(node.Route);
                break;
            case InspectorOpenAction:
                await ExecuteCommandAsync(ProjectStructureCommandKind.Open, node.Id, capturedContext: actionContext);
                break;
            case "command:wizard":
                await ExecuteCommandAsync(ProjectStructureCommandKind.Wizard, node.Id, capturedContext: actionContext);
                break;
            case "command:branch":
                await ExecuteCommandAsync(ProjectStructureCommandKind.Branch, node.Id, capturedContext: actionContext);
                break;
            case "command:mark-used":
                await ExecuteCommandAsync(ProjectStructureCommandKind.MarkUsed, node.Id, capturedContext: actionContext);
                break;
            case "command:skip":
                await ExecuteCommandAsync(ProjectStructureCommandKind.Skip, node.Id, capturedContext: actionContext);
                break;
            case "command:test":
                await ExecuteCommandAsync(ProjectStructureCommandKind.Test, node.Id, capturedContext: actionContext);
                break;
            case "copy-id":
            case "copy-info":
            case "copy-subtree-ids":
                await TryHandleCopyActionAsync(actionId, node.Id);
                break;
            case ProjectStructureActionCatalogAdapter.SummaryActionId:
                await OpenSummaryAsync(node.Id, actionContext);
                break;
            case "add-process":
                await OpenAddProcessDialogAsync(node);
                break;
            case "estimate-process":
                await OpenEstimateProcessDialogAsync(node);
                break;
            case "start-process":
            case "execute-process":
                await OpenStartProcessDialogAsync(node);
                break;
            case "add-workflow":
                await OpenAddWorkflowDialogAsync(node);
                break;
            case "start-workflow":
            case "execute-workflow":
                await OpenStartWorkflowDialogAsync(node);
                break;
            case "project:open-structure":
                await OpenProjectStructureInNewTabAsync(node);
                break;
            case "project:add-subproject":
                await OpenAddSubprojectDialogAsync(node);
                break;
            case "project:reconnect-subproject":
                await OpenReconnectSubprojectDialogAsync(node);
                break;
            case "connect":
                await EnterDependencyModeAsync(node.Id);
                break;
            case "reconnect":
                await BeginReconnectAsync(node.Id);
                break;
            case "disconnect":
                await DisconnectNodeAsync(node.Id, actionContext);
                break;
            case "move-descendants-to-subproject":
                await OpenMoveDescendantsToSubprojectDialogAsync(node);
                break;
            case "export-image":
                await ExportMindmapImageAsync(node, actionContext);
                break;
            case "block:change-type":
                await OpenChangeBlockTypeDialogAsync(node);
                break;
            case "note:convert-to-block":
                await OpenNoteConversionDialogAsync(node);
                break;
            case "transcript:create":
                await CreateTranscriptFromRecordingAsync(node, actionContext);
                break;
            case "transcript:summarize":
                await OpenTranscriptActionAsync(ProjectLlmActionKind.Summarize, node.Id, actionContext);
                break;
            case "transcript:find-my-tasks":
                await OpenTranscriptActionAsync(ProjectLlmActionKind.FindMyTasks, node.Id, actionContext);
                break;
            case "transcript:find-others-deliveries":
                await OpenTranscriptActionAsync(ProjectLlmActionKind.FindOthersDeliveries, node.Id, actionContext);
                break;
            case "delete":
                await DeleteNodeAsync(node.Id, actionContext);
                break;
        }
    }

    private bool CanShowAdvancedDetails(ProjectStructureNode node)
        => SelectedNodeFacts.Count > 0 ||
            !string.IsNullOrWhiteSpace(node.ArtifactKind) ||
            !string.IsNullOrWhiteSpace(node.VisualProfile.AccentBadge);

    private static bool CanLinkExistingProcess(ProjectStructureNode node)
    {
        return node.ProjectRole == ProjectStructureProjectRole.None &&
               node.ObjectType is not (ProjectObjectType.ProcessDefinition or ProjectObjectType.ProcessRun);
    }

    private static bool CanLinkExistingWorkflow(ProjectStructureNode node)
    {
        return node.ProjectRole == ProjectStructureProjectRole.None &&
               node.ObjectType is not (
                   ProjectObjectType.ProcessDefinition or
                   ProjectObjectType.ProcessRun or
                   ProjectObjectType.WorkflowDefinition or
                   ProjectObjectType.WorkflowRun);
    }

    private bool CanEditNode(ProjectStructureNode? node)
    {
        if (node is null)
        {
            return false;
        }

        return AllowsAction(ProjectStructureActionCatalogAdapter.EditActionId, node) &&
            ((!node.IsSystemManaged && TryBuildNodeEditModel(node, out _)) || ResolveNodeAuthoringRoute(node) is not null);
    }

    private async Task OpenEditDialogAsync(ProjectStructureNode node, ProjectStructureActionContext? capturedContext = null) {
        if (node.IsSystemManaged)
        {
            await OpenNodeAuthoringSurfaceOrShowFeedbackAsync(node);
            return;
        }

        if (node.ObjectType == ProjectObjectType.SecretReference)
        {
            await OpenSecretReferenceEditDialogAsync(node, capturedContext);
            return;
        }

        if (!TryBuildNodeEditModel(node, out var model))
        {
            await OpenNodeAuthoringSurfaceOrShowFeedbackAsync(node);
            return;
        }

        if (IsCanonicalTaskNode(node))
        {
            await OpenTaskEditDialogAsync(node, model);
            return;
        }

        if (workbenchRef is null)
        {
            workflowFeedback = "The node editor is not available yet. Try the action again after the canvas finishes loading.";
            workflowFeedbackTone = "warn";
            await InvokeAsync(StateHasChanged);
            return;
        }

        await workbenchRef.OpenCreateDialogAsync(model.Action, model.Request);
    }

    private async Task OpenNodeAuthoringSurfaceOrShowFeedbackAsync(ProjectStructureNode node)
    {
        if (ResolveNodeAuthoringRoute(node) is { } route)
        {
            // A project node opens its dashboard as a dedicated Workbench tab, like the Projects dashboard command.
            Navigation.NavigateTo(route, new NavigationOptions
            {
                HistoryEntryState = node.ProjectRole != ProjectStructureProjectRole.None ? WorkbenchNavigation.OpenTabHistoryState : null
            });
            return;
        }

        workflowFeedback = node.IsSystemManaged
            ? "This projected node has no owning workspace where it can be edited."
            : "This node type does not expose an editor yet.";
        workflowFeedbackTone = "warn";
        await InvokeAsync(StateHasChanged);
    }

    private string? ResolveNodeAuthoringRoute(ProjectStructureNode node)
    {
        if (node.ProjectRole != ProjectStructureProjectRole.None)
        {
            var projectId = node.RelatedProjectId ?? ProjectId;
            return projectId == Guid.Empty
                ? null
                : CanDoItAll.Modules.Projects.Pages.ProjectsUrlCodec.Dashboard(projectId);
        }

        if (string.IsNullOrWhiteSpace(node.Route))
        {
            return null;
        }

        string route = node.Route.Trim();
        string currentStructureRoute = $"/projects/{ProjectId:D}/structure";
        return node.IsSystemManaged &&
               string.Equals(route.TrimEnd('/'), currentStructureRoute, StringComparison.OrdinalIgnoreCase)
            ? null
            : route;
    }

    private static bool IsCanonicalTaskNode(ProjectStructureNode node)
        => node.ObjectType == ProjectObjectType.WorkItem &&
           string.Equals(node.ObjectSubtype, "task", StringComparison.OrdinalIgnoreCase) &&
           !node.IsSystemManaged;

    private bool TryBuildNodeEditModel(ProjectStructureNode node, out ProjectStructureNodeEditModel model)
    {
        model = default!;
        if (!ProjectStructureCanvasCatalog.TryResolveCreateDefinition(node.ObjectType, node.ObjectSubtype, out var definition))
        {
            return false;
        }

        var baseAction = HydrateCreateAction(ProjectStructureCanvasCatalog.BuildComposerAction(definition));
        var action = new CanvasWorkbenchAction
        {
            ActionId = $"edit:{definition.ActionId}",
            Label = $"Edit {ProjectStructureCanvasCatalog.ResolveNodeLabel(node).ToLowerInvariant()}",
            Description = "Update the name and description. Open the relevant settings when you need to change them.",
            Icon = "draw",
            MenuLabel = "Edit",
            MenuSize = baseAction.MenuSize,
            SubmenuLayout = baseAction.SubmenuLayout,
            Tone = "accent",
            RequiresInput = true,
            CreateMode = "dialog",
            ObjectSubtype = baseAction.ObjectSubtype,
            TitleLabel = baseAction.TitleLabel,
            TitlePlaceholder = baseAction.TitlePlaceholder,
            SubtitleLabel = baseAction.SubtitleLabel,
            SubtitlePlaceholder = baseAction.SubtitlePlaceholder,
            NotesLabel = baseAction.NotesLabel,
            NotesPlaceholder = baseAction.NotesPlaceholder,
            ShowDefaultTextFields = baseAction.ShowDefaultTextFields,
            SubmitLabel = "Save changes",
            RequiresFile = false,
            AcceptedFileTypes = string.Empty,
            FilePrompt = "File replacement is not supported from the edit flow.",
            SupportsDragDrop = false,
            InputFields = node is { SourceFingerprint: not null, ObjectType: ProjectObjectType.File } ? [] : baseAction.InputFields
                .Where(field => ProjectStructureNodeEditor.SupportsEditingField(field.Key))
                .ToList(),
            DefaultInputValues = [],
            Children = []
        };

        model = new ProjectStructureNodeEditModel(
            action,
            new CanvasWorkbenchCreateActionRequest(
                action.ActionId,
                node.Id,
                node.X,
                node.Y,
                node.ParentId,
                node.Title,
                node.Subtitle,
                node.Notes,
                "edit",
                "dialog",
                node.ObjectSubtype,
                null,
                node is { SourceFingerprint: not null, ObjectType: ProjectObjectType.File } ? [] : ProjectStructureNodeEditor.BuildInputValues(definition, node)));
        return true;
    }

    private static bool TryResolveEditAction(string actionId, out string createActionId)
    {
        createActionId = string.Empty;
        if (!actionId.StartsWith("edit:", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        createActionId = actionId["edit:".Length..];
        return !string.IsNullOrWhiteSpace(createActionId);
    }
}
