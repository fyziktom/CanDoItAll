using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Workflows.Definitions;
using CanDoItAll.Components.OverlayLib;
using CanDoItAll.Components.CanvasLib;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;

namespace CanDoItAll.AgentFramework.WorkflowAuthoring.UI;

public partial class WorkflowCanvasSurface {
    private readonly string setupWindowId = $"workflow-setup-{Guid.NewGuid():N}";
    private const int InferenceWidth = 672;
    private const int InferenceHeight = 408;
    private const int PickerWidth = 544;
    private const int PickerHeight = 216;
    private CanvasWorkbenchWindowState setupWindow = new();
    private InsertionChoice? insertionChoice;
    private NativeSetup? nativeSetup;

    private sealed record NativeSetup(string ActionId, Insertion Placement);
    private static string DecisionPath(CallWizardOwner wizard) {
        if (wizard.Insertion?.Source?.Kind == WorkflowNodeKind.Start &&
            wizard.Document.Baseline?.InputParameters is [{ Kind: WorkflowInputParameterKind.Text } input]) {
            return string.IsNullOrWhiteSpace(input.JsonPath) ? $"$.{input.Key}" : input.JsonPath.Trim();
        }
        return "$.prompt";
    }

    private sealed record Insertion(WorkflowCanvasDocument Document, WorkflowCanvasNodeDraft? Source, WorkflowCanvasEdgeDraft? Edge,
        string Caption) {
        private readonly long? edgeRevision = Edge?.Changes.Revision;

        public bool Matches(WorkflowCanvasDocument current) =>
            ReferenceEquals(Document, current) && (Source is null || current.Nodes.Contains(Source) &&
                (Edge is null ? current.Edges.All(edge => edge.SourceNodeId != Source.Id) :
                    current.Edges.Contains(Edge) && Edge.Changes.Revision == edgeRevision && Edge.SourceNodeId == Source.Id &&
                    current.Nodes.Any(node => node.Id == Edge.TargetNodeId)));
    }

    private sealed record InsertionChoice(WorkflowCanvasDocument Document, CanvasWorkbenchCreateActionRequest Request,
        WorkflowCanvasNodeDraft? Anchor, WorkflowCanvasEdgeDraft[] Routes, bool Large, LlmCallComponent? Bound) {
        public bool PickExecutor => Request.ActionId == WorkflowCanvasDefinitionMapper.BuildCreateActionId(WorkflowNodeKind.Executor);
        public string RouteId { get; set; } = Routes.Length == 1 ? Routes[0].Id.Value : string.Empty;
        public string ExecutorId { get; set; } = string.Empty;
        public bool Ready => (Routes.Length == 0 || RouteId.Length > 0) && (!PickExecutor || ExecutorId.Length > 0);
        public string Caption => Anchor is null ? "On canvas" :
            Anchor.Kind == WorkflowNodeKind.End ? $"Before {Anchor.Name}" : $"After {Anchor.Name}";
    }

    private static string ConnectionName(InsertionChoice choice, WorkflowCanvasEdgeDraft edge) {
        var target = choice.Anchor?.Kind == WorkflowNodeKind.End ? edge.SourceNodeId : edge.TargetNodeId;
        var name = choice.Document.Nodes.FirstOrDefault(node => node.Id == target)?.Name ?? target.Value;
        return $"{WorkflowCanvasDefinitionMapper.ResolveRouteLabel(edge)} → {name}";
    }

    private CanvasWorkbenchWindowState SetupAt(CanvasWorkbenchCreateActionRequest request, double width, double height) =>
        new() {
            Width = width,
            Height = height,
            Left = Math.Max(1, request.X * canvasUiState.Zoom + canvasUiState.PanX - width / 2),
            Top = Math.Max(1, request.Y * canvasUiState.Zoom + canvasUiState.PanY + 24)
        };

    private void ChangeSetupWindow(CanvasWorkbenchWindowState state) {
        if (state.IsVisible) {
            setupWindow = CanvasWorkbenchWindowState.Normalize(state);
        } else if (!isBusy) {
            insertionChoice = null;
            callWizard = null;
        }
    }

    private Task OpenLargeCallAsync() =>
        OpenCreateComposerAsync(WorkflowCanvasDefinitionMapper.BuildCreateActionId(WorkflowNodeKind.LlmCall), large: true);

    private async Task BeginInsertionAsync(CanvasWorkbenchCreateActionRequest request, bool large = false, LlmCallComponent? bound = null) {
        if (!IsCurrent || isBusy || editingAccessRetired) {
            return;
        }
        if (callWizard is { } open && Owns(open.Document)) {
            setupWindow.IsMinimized = false;
            NotificationService.Warning("Finish the open inference", "Apply or cancel the current setup before adding another node.");
            return;
        }
        var anchor = document.Nodes.FirstOrDefault(node => node.Id.Value == request.SourceNodeId);
        if (anchor is null && !string.IsNullOrEmpty(request.SourceNodeId)) {
            ReportMissingConnection();
            return;
        }
        var routes = anchor is null ? [] : document.Edges.Where(edge => anchor.Kind == WorkflowNodeKind.End
            ? edge.TargetNodeId == anchor.Id : edge.SourceNodeId == anchor.Id).ToArray();
        if (anchor?.Kind == WorkflowNodeKind.End && routes.Length == 0) {
            NotificationService.Warning("End has no input", "Choose the preceding step to add a node.");
            return;
        }
        nativeSetup = null;
        var choice = new InsertionChoice(document, request, anchor, routes, large, bound);
        insertionChoice = choice;
        if (choice.Ready) {
            await ContinueInsertionAsync(choice);
        } else {
            setupWindow = SetupAt(request, PickerWidth, PickerHeight);
        }
    }

    private async Task ContinueInsertionAsync(InsertionChoice choice) {
        if (!ReferenceEquals(choice, insertionChoice) || !Owns(choice.Document) || isBusy || editingAccessRetired || !choice.Ready) {
            return;
        }
        var request = choice.Request;
        var edge = choice.Routes.FirstOrDefault(item => item.Id.Value == choice.RouteId);
        var source = choice.Anchor?.Kind == WorkflowNodeKind.End
            ? document.Nodes.FirstOrDefault(node => node.Id == edge?.SourceNodeId) : choice.Anchor;
        var placement = new Insertion(document, source, edge, choice.Caption);
        insertionChoice = null;
        if (!placement.Matches(document) || edge is null && choice.Routes.Length > 0 ||
            source is null && choice.Anchor is not null) {
            ReportMissingConnection();
            return;
        }
        if (choice.Bound is { } component) {
            var position = ResolveCreatePosition(request);
            var node = WorkflowCanvasDefinitionMapper.CreateNode(
                WorkflowNodeKind.LlmCall, document.Nodes, componentOptions, position.X, position.Y);
            WorkflowCanvasDefinitionMapper.ApplyComponent(node, component);
            node.Name = component.Name;
            InsertNode(node, placement);
            await SelectNodeAsync(node.Id.Value);
            SyncEdgeDefaults();
            return;
        }
        if (choice.PickExecutor) {
            var executor = executorDescriptors.FirstOrDefault(item => item.Id.Value == choice.ExecutorId && item.CanExecute);
            if (executor is null) {
                NotificationService.Warning("Executor unavailable", "Refresh the catalog and choose a current executor.");
                return;
            }
            request = request with { ActionId = WorkflowExecutorCanvasCatalog.BuildCreateActionId(executor.Id) };
        }
        if (request.ActionId == WorkflowCanvasDefinitionMapper.BuildCreateActionId(WorkflowNodeKind.LlmCall)) {
            setupWindow = SetupAt(request, InferenceWidth, InferenceHeight);
            OpenCallWizard(component: ResolveRequestedComponent(request), request: request, insertion: placement, floating: !choice.Large);
            return;
        }
        await OpenNodeSetupAsync(request, placement);
    }

    private async Task OpenNodeSetupAsync(CanvasWorkbenchCreateActionRequest request, Insertion placement) {
        CanvasWorkbenchAction action;
        if (WorkflowCanvasDecisionCatalog.TryParseCreateActionId(request.ActionId, out var decision)) {
            action = WorkflowCanvasDecisionCatalog.BuildCreateAction(decision);
        } else if (WorkflowCanvasDefinitionMapper.TryParseCreateActionId(request.ActionId, out var kind) &&
            WorkflowCanvasDefinitionMapper.CreatableNodeKinds.Contains(kind)) {
            if (await ResolveNodeSetupAsync(kind, placement) is not { } setup) {
                return;
            }
            action = setup;
        } else if (WorkflowExecutorCanvasCatalog.TryParseCreateActionId(request.ActionId, out var id) &&
            TryResolveExecutorDescriptor(id, out var executor) && executor.CanExecute) {
            action = WorkflowExecutorCanvasCatalog.BuildCreateAction(executor, secretPickerItems);
            if (!action.RequiresInput) {
                action.RequiresInput = true;
                action.InputFields.Clear();
                action.SubmitLabel = "Add and configure";
                action.Description = $"{executor.Name} · Name the step, then configure it in its dedicated editor.";
            }
        } else {
            NotificationService.Warning("Node unavailable", "Refresh the workflow catalog and choose a current step.");
            return;
        }
        if (workbenchRef is null) {
            errorMessage = "The workflow canvas is not ready.";
            return;
        }
        AddStepFields(action, request);
        nativeSetup = new(action.ActionId, placement);
        await workbenchRef.OpenCreateDialogAsync(action, request with {
            CreateMode = WorkflowCanvasDefinitionMapper.SubmitSetup,
            Title = string.IsNullOrWhiteSpace(request.Title) ? action.Label : request.Title,
            ObjectSubtype = action.ObjectSubtype,
            InputValues = action.DefaultInputValues
        });
    }

    private const string StepName = "workflow.step.name";
    private const string StepNotes = "workflow.step.instructions";

    private static void AddStepFields(CanvasWorkbenchAction action, CanvasWorkbenchCreateActionRequest request) {
        var title = string.IsNullOrWhiteSpace(request.Title) ? action.Label : request.Title;
        action.ShowDefaultTextFields = false;
        action.InputFields.InsertRange(0, [
            new CanvasWorkbenchInputField {
                Key = StepName, Label = "Node name", SectionKey = "step", SectionTitle = "Step",
                Placeholder = action.Label, IsRequired = true
            },
            new CanvasWorkbenchInputField {
                Key = StepNotes, Label = string.IsNullOrWhiteSpace(action.NotesLabel) ? "Instructions" : action.NotesLabel,
                SectionKey = "step", SectionTitle = "Step", InputMode = "textarea", Placeholder = action.NotesPlaceholder
            }
        ]);
        action.DefaultInputValues.Add(new() { Key = StepName, Value = title });
        action.DefaultInputValues.Add(new() { Key = StepNotes, Value = request.Notes });
    }

    private void ReportMissingConnection() {
        errorMessage = "The selected connection changed. Choose the insertion point again.";
        NotificationService.Warning("Step not inserted", errorMessage);
    }

    private void InsertNode(WorkflowCanvasNodeDraft node, Insertion placement) {
        if (placement.Source is { } source) {
            node.CanvasX = source.CanvasX + StepSpacing;
            node.CanvasY = source.CanvasY;
        }
        var edge = placement.Edge;
        if (document.DefinitionId is null && document.Nodes.Count == 2 && edge is not null &&
            document.Nodes.FirstOrDefault(n => n.Id == edge.TargetNodeId && n.Kind == WorkflowNodeKind.End) is { } end) {
            end.CanvasX = Math.Max(end.CanvasX, node.CanvasX + StepSpacing);
        }
        PlaceWithoutOverlap(node);
        document.Nodes.Add(node);
        if (edge is not null) {
            var continuation = new WorkflowCanvasEdgeDraft(CreateEdgeId(node.Id, edge.TargetNodeId), node.Id, edge.TargetNodeId) {
                TargetPortId = edge.TargetPortId
            };
            edge.TargetNodeId = node.Id;
            edge.TargetPortId = new(WorkflowCanvasDefinitionMapper.InputPortId);
            document.Edges.Add(continuation);
        } else if (placement.Source is { } previous) {
            document.Edges.Add(new WorkflowCanvasEdgeDraft(CreateEdgeId(previous.Id, node.Id), previous.Id, node.Id));
        }
    }

    private const double StepSpacing = 360;
    private const double LaneSpacing = 230;

    private void PlaceWithoutOverlap(WorkflowCanvasNodeDraft node) {
        var top = node.CanvasY;
        var nearby = document.Nodes.Where(other => Math.Abs(other.CanvasX - node.CanvasX) < StepSpacing - 20).ToArray();
        for (var offset = 1; nearby.Any(other => Math.Abs(other.CanvasY - node.CanvasY) < LaneSpacing - 10); offset++) {
            node.CanvasY = top + (offset % 2 == 1 ? 1 : -1) * ((offset + 1) / 2) * LaneSpacing;
        }
    }

    [Parameter] public WorkflowNodeBindingLookup? LoadNodeBindings { get; set; }

    private async Task<CanvasWorkbenchAction?> ResolveNodeSetupAsync(WorkflowNodeKind kind, Insertion placement) {
        if (kind is not (WorkflowNodeKind.AgentStep or WorkflowNodeKind.Subworkflow) || LoadNodeBindings is null) {
            return WorkflowCanvasDefinitionMapper.NodeSetup(kind);
        }
        isBusy = true;
        try {
            var choices = await LoadNodeBindings(kind, OwnerToken);
            if (!Owns(placement.Document) || editingAccessRetired) {
                return null;
            }
            if (!placement.Matches(document)) {
                ReportMissingConnection();
                return null;
            }
            return WorkflowCanvasDefinitionMapper.NodeSetup(kind, choices);
        } catch (OperationCanceledException) when (!Owns(placement.Document)) {
            return null;
        } catch (Exception error) {
            if (Owns(placement.Document)) {
                Logger.LogWarning("Workflow {Kind} binding list unavailable: {FailureType}", kind, error.GetType().Name);
                NotificationService.Warning("Cannot load step choices", error is UnauthorizedAccessException
                    ? "Check your access to this catalog and reopen the editor." : "Try adding the step again.");
            }
            return null;
        } finally {
            if (Owns(placement.Document)) {
                isBusy = false;
            }
        }
    }
}
