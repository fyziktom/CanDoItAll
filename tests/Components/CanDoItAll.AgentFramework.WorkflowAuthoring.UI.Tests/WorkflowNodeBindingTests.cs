using Bunit;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.WorkflowAuthoring.UI;
using CanDoItAll.Components.CanvasLib;
using static CanDoItAll.Tests.Components.WorkflowAuthoring.WorkflowCanvasAcceptanceTests;

namespace CanDoItAll.Tests.Components.WorkflowAuthoring;

public sealed class WorkflowNodeBindingTests {
    [Theory]
    [InlineData(WorkflowNodeKind.AgentStep, "agentId")]
    [InlineData(WorkflowNodeKind.Subworkflow, "subworkflowId")]
    public async Task Name_picker_reads_only_on_open_and_submits_the_selected_id(WorkflowNodeKind kind, string key) {
        await using var context = CreateCanvasContext();
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var reads = new List<WorkflowNodeKind>();
        WorkflowDefinition? validated = null;
        var cut = context.Render<WorkflowCanvasSurface>(p => p
            .Add(x => x.DocumentOperations, new WorkflowDocumentOperations((_, _) => throw new InvalidOperationException(), (definition, token) => {
                validated = definition;
                return Valid(definition, token);
            }))
            .Add(x => x.LoadNodeBindings, (requested, _) => {
                reads.Add(requested);
                return Task.FromResult<IReadOnlyList<WorkflowNodeBindingOption>>([new(first, "Reviewer"), new(second, "Reviewer")]);
            }));
        Assert.Empty(reads);
        var (action, request) = await OpenSetupAsync(context, cut, kind);
        Assert.Equal(kind, Assert.Single(reads));
        var field = Assert.Single(action.InputFields, field => field.Key == key);
        Assert.Equal("select", field.InputMode);
        Assert.Equal(2, field.Options.Select(option => option.Label).Distinct().Count());
        var selected = Assert.Single(field.Options, option => option.Value == second.ToString("D"));
        Assert.Contains("Reviewer", selected.Label, StringComparison.Ordinal);
        var canvas = cut.FindComponent<CanvasWorkbench>().Instance;
        await cut.InvokeAsync(() => canvas.CreateActionInvoked.InvokeAsync(request with {
            InputValues = [.. action.DefaultInputValues, new CanvasWorkbenchInputValue { Key = key, Value = selected.Value }]
        }));
        await cut.Find("[data-testid=workflow-canvas-validate]").ClickAsync();
        var node = Assert.Single(validated!.Graph.Nodes, node => node.Kind == kind);
        Assert.Equal(second, kind == WorkflowNodeKind.AgentStep ? node.Settings.AgentId : node.Settings.SubworkflowId?.Value);
    }

    [Fact]
    public async Task Without_a_directory_the_draft_binding_stays_optional_and_accepts_manual_ids() {
        await using var context = CreateCanvasContext();
        var cut = Render(context, null, new((_, _) => throw new InvalidOperationException(), Valid));
        var (action, _) = await OpenSetupAsync(context, cut, WorkflowNodeKind.AgentStep);
        var field = Assert.Single(action.InputFields, field => field.Key == "agentId");
        Assert.False(field.IsRequired);
        Assert.Equal("text", field.InputMode);
        Assert.Empty(field.Options);
    }

    private static BunitContext CreateCanvasContext() {
        var context = CreateContext();
        context.JSInterop.Setup<bool>("CanDoItAll.canvasWorkbench.create", _ => true).SetResult(true);
        context.JSInterop.Setup<bool>("CanDoItAll.canvasWorkbench.update", _ => true).SetResult(true);
        return context;
    }

    private static async Task<(CanvasWorkbenchAction, CanvasWorkbenchCreateActionRequest)> OpenSetupAsync(
        BunitContext context, IRenderedComponent<WorkflowCanvasSurface> cut, WorkflowNodeKind kind) {
        await cut.Find("[data-testid=workflow-canvas-toggle-toolbox]").ClickAsync();
        await cut.Find("[data-testid=workflow-toolbox-group-workflow-nodes]").ClickAsync();
        await cut.Find($"[data-testid=workflow-toolbox-node-{kind}]").ClickAsync();
        var call = Assert.Single(context.JSInterop.Invocations["CanDoItAll.canvasWorkbench.openCreateComposer"]);
        return (Assert.IsType<CanvasWorkbenchAction>(call.Arguments[1]), Assert.IsType<CanvasWorkbenchCreateActionRequest>(call.Arguments[2]));
    }
}
