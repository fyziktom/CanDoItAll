using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Editing.UI;

namespace CanDoItAll.AgentFramework.WorkflowAuthoring.UI;

internal sealed class WorkflowNodeWindow(WorkflowCanvasNodeDraft node) {
    public const int RoutesSection = 2;
    public WorkflowCanvasNodeDraft Node { get; } = node;
    public string Title => string.IsNullOrWhiteSpace(Node.Name) ? Node.Id.Value : Node.Name;
    public string SettingsLabel => Node.Kind switch {
        WorkflowNodeKind.LlmCall => "Prompt and model",
        WorkflowNodeKind.Executor => "Executor",
        WorkflowNodeKind.HumanInput => "Request",
        WorkflowNodeKind.AgentStep => "Agent",
        WorkflowNodeKind.Subworkflow => "Subworkflow",
        _ => "Settings"
    };
    public int Section { get; set; }
    public WorkflowRouteDraft Route { get; set; } = new();
    public bool IsEditingRoute { get; set; }
    public WorkflowCanvasEdgeDraft? EditingEdge { get; set; }
    public string TargetNodeId { get; set; } = "";
    public string RouteError { get; set; } = "";
}

internal sealed class WorkflowNodeWindowSession {
    private readonly Dictionary<WorkflowCanvasNodeDraft, WorkflowNodeWindow> pinned = [];
    public NodeSettingsWindowSet<WorkflowNodeWindow> Windows { get; } = new();
    public WorkflowNodeWindow? Find(WorkflowCanvasNodeDraft node) => pinned.GetValueOrDefault(node);

    public WorkflowNodeWindow Open(WorkflowCanvasNodeDraft node) {
        if (!pinned.TryGetValue(node, out var window)) {
            window = new(node);
            pinned.Add(node, window);
        }
        Windows.Open(window);
        return window;
    }

    public void Close(WorkflowNodeWindow window) {
        if (ReferenceEquals(Find(window.Node), window)) {
            pinned.Remove(window.Node);
            Windows.Close(window);
        }
    }

    public void Reconcile(WorkflowCanvasDocument document) {
        foreach (var window in pinned.Values.ToArray()) {
            if (!document.Nodes.Contains(window.Node)) {
                Close(window);
            } else if (window.EditingEdge is { } edge && !document.Edges.Contains(edge)) {
                window.IsEditingRoute = false;
                window.EditingEdge = null;
            }
        }
    }
}
