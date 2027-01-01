using CanDoItAll.Components.CanvasLib;
using CanDoItAll.Infrastructure.Storage;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.Workbench.CanvasAdapters;
using CanDoItAll.Modules.Workspace;
using CanDoItAll.SharedKernel;
using CanDoItAll.Workbench.Structure.UI;
using Microsoft.AspNetCore.Components;

namespace CanDoItAll.Modules.Workbench.Pages;

public partial class ProjectStructurePage {
    [CascadingParameter] public ProjectStructureMemberAccess? MemberAccess { get; set; }
    [CascadingParameter(Name = nameof(ConversationSummaryAction))]
    public RenderFragment<Guid?>? ConversationSummaryAction { get; set; }

    private RenderFragment? RenderConversationSummaryAction() {
        if (ConversationSummaryAction is null || MemberAccess is not { Active: true, Editable: true } member ||
            member.Project.ProjectId != ProjectId || surface?.ExpectedProjectAdmission != member.Project) {
            return null;
        }
        var selection = selectedNodes;
        if (selection.Count == 0 && selectedNodeIds.Count == 0 ||
            selection is [{ ObjectType: ProjectObjectType.ProjectRoot, ProjectRole: ProjectStructureProjectRole.ActiveProject }]) {
            return ConversationSummaryAction(null);
        }
        if (selection is not [{ IsSystemManaged: false, RecordId: { } parent } node] || parent == Guid.Empty ||
            node.ProjectId != ProjectId || node.ObjectType is not (ProjectObjectType.Phase or ProjectObjectType.ProjectBlock) ||
            !SharedProjectStructure.HasProjectText(node.ObjectType, node.ObjectSubtype) || string.IsNullOrWhiteSpace(node.Title)) {
            return null;
        }
        return ConversationSummaryAction(parent);
    }

    private bool CanUse(ProjectWorkspaceFeatures feature) => MemberAccess is null ||
        MemberAccess.Active && MemberAccess.Project.ProjectId == ProjectId && MemberAccess.Features.HasFlag(feature);
    private bool MayEditStructure => CanUse(ProjectWorkspaceFeatures.EditStructure);

    private async Task<IReadOnlyList<StorageCatalogSummary>> LoadStorageForStructureAsync() =>
        MemberAccess is null ? await WorkspaceService.ListStorageCatalogAsync() : [];

    private bool CanDispatch(StructureIntent intent) => intent switch {
        StructureViewIntent { Index: GanttViewIndex } => CanUse(ProjectWorkspaceFeatures.Gantt),
        StructureViewIntent { Index: ManagerSummaryViewIndex } => CanUse(ProjectWorkspaceFeatures.ManagerSummary),
        StructureViewIntent or StructureSelectionIntent or StructureStateIntent or StructureOpenIntent or StructureComposerClosedIntent => true,
        StructureToolbarIntent toolbar => toolbar.Command switch {
            StructureToolbarCommand.Select or StructureToolbarCommand.Inspector or StructureToolbarCommand.Health or StructureToolbarCommand.ObjectIndex => true,
            StructureToolbarCommand.Files => CanUse(ProjectWorkspaceFeatures.Files),
            StructureToolbarCommand.Agents => MemberAccess?.Agents == true,
            StructureToolbarCommand.Gantt => CanUse(ProjectWorkspaceFeatures.Gantt),
            StructureToolbarCommand.RetryCleanup => false,
            _ => MayEditStructure
        },
        StructureContextIntent context => AllowsAction(context.Request.ActionId, ResolveNode(context.Request.NodeId)),
        StructureCreateIntent create => MayEditStructure && (create.Request.ComposerOpeningId.HasValue ||
            AllowsAction(create.Request.ActionId, ResolveNode(create.Request.SourceNodeId))),
        _ => MayEditStructure
    };

    private bool AllowsMenuItem(CanvasWorkbenchAction action, ProjectStructureNode? node) => MemberAccess is null ||
        (action.Children.Count > 0 ? action.Children.Any(child => AllowsMenuItem(child, node)) : AllowsAction(action.ActionId, node));

    private bool AllowsAction(string id, ProjectStructureNode? node) {
        if (MemberAccess is null) {
            return true;
        }
        if (id is OpenNodeAction or InspectorOpenAction or "tool-mode:select" or ProjectStructureActionCatalogAdapter.CopyIdentifierActionId or
                ProjectStructureActionCatalogAdapter.CopyInformationActionId) {
            return true;
        }
        if (id == ProjectStructureActionCatalogAdapter.SummaryActionId) {
            return node is not null && CanUse(ProjectWorkspaceFeatures.ManagerSummary);
        }
        if (!MayEditStructure) {
            return false;
        }
        if (id is "add-workflow" or "add-process") {
            return node is not null && (!node.IsSystemManaged || node.ProjectRole == ProjectStructureProjectRole.ActiveProject);
        }
        if (ProjectStructureCanvasCatalog.TryResolveCreateDefinition(id, out var definition)) {
            return definition.ObjectType == ProjectObjectType.File
                ? CanUse(ProjectWorkspaceFeatures.Files) && SharedProjectUploads.CanAttach(definition.ObjectSubtype)
                : ProjectStructureMemberAccess.OwnsContent(definition.ObjectType, definition.ObjectSubtype);
        }
        return id switch {
            "connect" or "disconnect" or "reconnect" or "dependency:create" or CanvasWorkbenchContextActionRequest.CreateVisualLink
                or "delete-link" or "group-frame" or "group-clear-frame" or ProjectStructureActionCatalogAdapter.CopySubtreeIdentifiersActionId => true,
            _ when node is { IsSystemManaged: true } or { ObjectType: ProjectObjectType.WorkflowDefinition or ProjectObjectType.ProcessDefinition } => false,
            _ when node is { ObjectType: ProjectObjectType.File } && !CanUse(ProjectWorkspaceFeatures.Files) => false,
            ProjectStructureActionCatalogAdapter.EditActionId or ProjectStructureActionCatalogAdapter.DeleteActionId
                or "note:convert-to-block" or "block:change-type" or "priority" or "marker" or "progress" => true,
            _ => actionCatalog.TryResolveProgressAction(id, out _, out _) || actionCatalog.TryResolvePriorityAction(id, out _) ||
                actionCatalog.TryResolveMarkerAction(id, out _, out _, out _)
        };
    }

    private Task NavigateToAssigned(string route) {
        Navigation.NavigateTo(route);
        return Task.CompletedTask;
    }

    private const string OpenNodeAction = "open";
    private const string InspectorOpenAction = "command:open";

    private async Task OpenMemberNodeAsync(ProjectStructureNode node) {
        if (node.ObjectType == ProjectObjectType.File && node.RecordId.HasValue && CanUse(ProjectWorkspaceFeatures.Files)) {
            await OpenAttachmentPreviewAsync(node);
            return;
        }
        if (node.ObjectType is ProjectObjectType.WorkflowDefinition or ProjectObjectType.ProcessDefinition &&
            !string.IsNullOrEmpty(node.Route)) {
            await NavigateToAssigned(node.Route);
            return;
        }
        await SelectNodeAsync(node.Id);
        if (!SelectionWindowState.IsVisible) {
            await ToggleSelectionWindowAsync();
        }
    }
}
