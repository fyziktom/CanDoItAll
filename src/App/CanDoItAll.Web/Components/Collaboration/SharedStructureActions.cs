using CanDoItAll.Components.CanvasLib;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.SharedKernel;
using CanDoItAll.Modules.Workbench.CanvasAdapters;

namespace CanDoItAll.Web.Components.Collaboration;

internal enum SharedStructureCommand { Inspect, Edit, Add, Connect, Files, OpenDefinition, Gantt, Summary }

internal sealed class SharedStructureActions(SharedStructureGraph graph) {
    private readonly bool hasLinkTargets = graph.Editable && graph.Nodes.Where(node => node.Signals is not null).Skip(1).Any();
    internal List<CanvasWorkbenchAction> Signals { get; } = graph.Editable ? ProjectStructureActionCatalogAdapter.BuildSignalActions() : [];

    internal List<CanvasWorkbenchAction> ForNode(SharedStructureItem? node) {
        var actions = new List<CanvasWorkbenchAction>();
        if (node is not null) {
            actions.Add(graph.Editable && SharedProjectStructure.HasProjectText(node.Kind)
                ? Action(SharedStructureCommand.Edit, "Edit node", "edit") : Action(SharedStructureCommand.Inspect, "Node details", "info"));
            if (graph.Editable && node.Signals is not null) {
                actions.AddRange(Signals);
                if (hasLinkTargets) {
                    actions.Add(Action(SharedStructureCommand.Connect, "Link nodes", "link"));
                }
            }
            if (node.Definition is not null) {
                actions.Add(Action(SharedStructureCommand.OpenDefinition, "Open definition", "open_in_new"));
            }
        }
        if (graph.Editable && (node is null || SharedProjectStructure.HasProjectText(node.Kind))) {
            actions.Add(Action(SharedStructureCommand.Add, node is null ? "Add node" : "Add child", "note_add"));
        }
        if ((node is null || node.Kind == ProjectObjectType.File) && graph.Features.HasFlag(ProjectWorkspaceFeatures.Files)) {
            actions.Add(Action(SharedStructureCommand.Files, "Project files", "folder_open"));
        }
        if (node is null) {
            if (graph.Features.HasFlag(ProjectWorkspaceFeatures.Gantt)) {
                actions.Add(Action(SharedStructureCommand.Gantt, "Gantt", "view_timeline"));
            }
            if (graph.Features.HasFlag(ProjectWorkspaceFeatures.ManagerSummary)) {
                actions.Add(Action(SharedStructureCommand.Summary, "Manager Summary", "monitoring"));
            }
        }
        return actions;
    }

    private static CanvasWorkbenchAction Action(SharedStructureCommand command, string label, string icon) =>
        new() { ActionId = command.ToString(), Label = label, MenuLabel = label, Icon = icon };
}
