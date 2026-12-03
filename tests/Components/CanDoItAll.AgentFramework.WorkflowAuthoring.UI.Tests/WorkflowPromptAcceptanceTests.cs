using Bunit;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.WorkflowAuthoring.UI;
using CanDoItAll.Components.BaseLib;
using CanDoItAll.Components.CanvasLib;
using CanDoItAll.Modules.Prompts;
using CanDoItAll.Modules.Prompts.Components;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace CanDoItAll.Tests.Components.WorkflowAuthoring;

public sealed class WorkflowPromptAcceptanceTests {
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Pending_gallery_binding_belongs_to_the_original_window_while_editing_another_node(bool replaceWindow) {
        await using var context = Context();
        var original = Component();
        var replacement = Component();
        var draft = WorkflowCanvasDefinitionMapper.CreateDraft([]);
        var call = WorkflowCanvasDefinitionMapper.CreateNode(WorkflowNodeKind.LlmCall, draft.Nodes, [original], 0, 0);
        WorkflowCanvasDefinitionMapper.ApplyComponent(call, original);
        draft.Nodes.Add(call);
        WorkflowPromptPickerContext? picker = null;
        WorkflowDefinitionSaveRequest? submitted = null;
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var accepted = new TaskCompletionSource<WorkflowPromptBindingOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);
        var cut = Render(context, value => picker = value, (_, _) => {
            entered.TrySetResult();
            return accepted.Task;
        });
        cut.Render(parameters => parameters.Add(surface => surface.Definition, WorkflowCanvasDefinitionMapper.ToDefinition(draft))
            .Add(surface => surface.Components, [original]).Add(surface => surface.DocumentOperations, new((request, _) => {
                submitted = request;
                return Task.FromResult<WorkflowDefinitionSaveOutcome>(new WorkflowDefinitionSaveOutcome.Rejected(WorkflowSaveRejection.Validation));
            }, (_, _) => Task.FromResult(WorkflowValidationResult.Success))));
        var canvas = cut.FindComponent<CanvasWorkbench>().Instance;
        await cut.InvokeAsync(() => canvas.NodeOpened.InvokeAsync(call.Id.Value));
        var binding = cut.InvokeAsync(() => picker!.Selected.InvokeAsync(Selection()));
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        if (replaceWindow) {
            await cut.Find($"[data-testid='workflow-node-window-{call.Id.Value}'] button[aria-label^='Close ']").ClickAsync();
            await cut.InvokeAsync(() => canvas.NodeOpened.InvokeAsync(call.Id.Value));
        }
        await cut.InvokeAsync(() => canvas.NodeOpened.InvokeAsync("end"));
        await cut.Find("[data-node-id='end'] [data-testid=workflow-canvas-node-name]").ChangeAsync(new() { Value = "Independent end" });
        accepted.SetResult(new WorkflowPromptBindingOutcome.Accepted(replacement));
        await binding;
        await cut.Find("[data-testid=workflow-canvas-save]").ClickAsync();
        Assert.NotNull(submitted);
        Assert.Equal(replaceWindow ? original.Id : replacement.Id, submitted.Graph.Nodes.Single(node => node.Id == call.Id).Settings.ComponentId);
        Assert.Equal("Independent end", submitted.Graph.Nodes.Single(node => node.Kind == WorkflowNodeKind.End).Name);
        Assert.Equal(2, cut.FindAll("[data-testid=workflow-node-settings]").Count);
    }

    [Fact]
    public async Task Gallery_waits_for_the_provider_read_and_allows_browsing_an_empty_result() {
        await using var context = Context();
        WorkflowPromptPickerContext? picker = null;
        var cut = Render(context, value => picker = value, (_, _) => throw new InvalidOperationException());
        cut.Render(p => p.Add(x => x.LibraryReady, false).Add(x => x.ProviderOptions, []));
        await cut.Find("[data-testid='workflow-canvas-toggle-components']").ClickAsync();
        Assert.True(picker!.Disabled);
        cut.Render(p => p.Add(x => x.LibraryReady, true));
        Assert.False(picker!.Disabled);
        Assert.Contains("enabled chat provider is required", cut.Find("[data-testid='workflow-canvas-provider-options']").TextContent);
    }

    [Fact]
    public async Task Unknown_binding_displays_the_chosen_component_identity_and_blocks_picker_replay() {
        await using var context = Context();
        WorkflowPromptPickerContext? picker = null;
        var componentId = WorkflowComponentId.New();
        var calls = 0;
        var cut = Render(context, value => picker = value, (_, _) => {
            calls++;
            return Task.FromResult<WorkflowPromptBindingOutcome>(new WorkflowPromptBindingOutcome.Unknown(componentId));
        });
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflow-canvas-toggle-components']").ClickAsync());
        await cut.InvokeAsync(() => picker!.Selected.InvokeAsync(Selection()));
        Assert.Contains(componentId.Value.ToString("D"), cut.Markup);
        Assert.Contains("Do not repeat this creation", cut.Markup);
        Assert.True(picker!.Disabled);
        await cut.InvokeAsync(() => picker.Selected.InvokeAsync(Selection()));
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task Library_update_notice_and_explicit_refresh_do_not_save_or_replace_the_open_draft() {
        await using var context = Context();
        var refreshes = 0;
        var cut = Render(context, _ => { }, (_, _) => throw new InvalidOperationException());
        await cut.Find("[data-testid='workflow-canvas-toggle-inspector']").ClickAsync();
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflow-canvas-name']").Change("Retained library draft"));
        cut.Render(p => p.Add(x => x.LibraryRefreshRequired, true).Add(x => x.LibraryRefreshRequested, () => refreshes++));
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflow-canvas-toggle-components']").ClickAsync());
        Assert.Contains("component library changed", cut.Find("[data-testid='workflow-canvas-component-updates']").TextContent);
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflow-canvas-refresh-components']").ClickAsync());
        Assert.Equal(1, refreshes);
        Assert.Equal("Retained library draft", cut.Find("[data-testid='workflow-canvas-name']").GetAttribute("value"));
    }

    [Fact]
    public async Task A_committed_component_with_pending_refresh_remains_usable_and_is_not_reported_unknown() {
        await using var context = Context();
        WorkflowPromptPickerContext? picker = null;
        var component = Component() with { RefreshRequired = true };
        var calls = 0;
        WorkflowDefinitionSaveRequest? saved = null;
        var cut = Render(context, value => picker = value, (_, _) => {
            calls++;
            return Task.FromResult<WorkflowPromptBindingOutcome>(new WorkflowPromptBindingOutcome.Accepted(component));
        });
        cut.Render(p => p.Add(x => x.DocumentOperations, new((request, _) => {
            saved = request;
            return Task.FromResult<WorkflowDefinitionSaveOutcome>(new WorkflowDefinitionSaveOutcome.Rejected(WorkflowSaveRejection.Validation));
        }, (_, _) => Task.FromResult(WorkflowValidationResult.Success))));
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflow-canvas-toggle-components']").ClickAsync());
        await cut.InvokeAsync(() => picker!.Selected.InvokeAsync(Selection()));
        Assert.Contains("The component was saved. Refresh the library", cut.Markup);
        Assert.DoesNotContain("save outcome is unknown", cut.Markup);
        Assert.False(cut.Find("[data-testid='workflow-canvas-save']").HasAttribute("disabled"));
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflow-canvas-save']").ClickAsync());
        Assert.Equal(component.Id, Assert.Single(saved!.Graph.Nodes, node => node.Kind == WorkflowNodeKind.LlmCall).Settings.ComponentId);
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task A_new_node_picker_from_a_retired_document_cannot_create_a_component() {
        await using var context = Context();
        WorkflowPromptPickerContext? picker = null;
        var calls = 0;
        var cut = Render(context, value => picker = value, (_, _) => {
            calls++;
            return Task.FromResult<WorkflowPromptBindingOutcome>(new WorkflowPromptBindingOutcome.Accepted(Component()));
        });
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflow-canvas-toggle-components']").ClickAsync());
        var retired = Assert.IsType<WorkflowPromptPickerContext>(picker);
        cut.Render(p => p.Add(x => x.Definition, Definition()));
        await cut.InvokeAsync(() => retired.Selected.InvokeAsync(Selection()));
        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task Accepted_component_survives_callback_failure_and_a_stale_library_refresh() {
        await using var context = Context();
        WorkflowPromptPickerContext? picker = null;
        var component = Component();
        var calls = 0;
        WorkflowDefinitionSaveRequest? saved = null;
        var cut = Render(context, value => picker = value, (_, _) => {
            calls++;
            return Task.FromResult<WorkflowPromptBindingOutcome>(new WorkflowPromptBindingOutcome.Accepted(component));
        });
        cut.Render(p => p.Add(x => x.ComponentLibraryChanged, () => throw new InvalidOperationException("private refresh failure"))
            .Add(x => x.DocumentOperations, new((request, _) => {
                saved = request;
                return Task.FromResult<WorkflowDefinitionSaveOutcome>(new WorkflowDefinitionSaveOutcome.Rejected(WorkflowSaveRejection.Validation));
            }, (_, _) => Task.FromResult(WorkflowValidationResult.Success))));
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflow-canvas-toggle-components']").ClickAsync());
        await cut.InvokeAsync(() => picker!.Selected.InvokeAsync(Selection()));
        cut.Render(p => p.Add(x => x.Components, []));
        Assert.Contains("The component is saved and retained", cut.Markup);
        Assert.Contains(component.Name, cut.Markup);
        Assert.DoesNotContain("private refresh failure", cut.Markup);
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflow-canvas-save']").ClickAsync());
        Assert.Equal(component.Id, Assert.Single(saved!.Graph.Nodes, node => node.Kind == WorkflowNodeKind.LlmCall).Settings.ComponentId);
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task Late_accepted_component_does_not_add_a_node_to_a_replacement_document() {
        await using var context = Context();
        WorkflowPromptPickerContext? picker = null;
        var held = new TaskCompletionSource<WorkflowPromptBindingOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);
        var callbacks = 0;
        var component = Component();
        var cut = Render(context, value => picker = value, (_, _) => held.Task);
        cut.Render(p => p.Add(x => x.ComponentLibraryChanged, () => callbacks++));
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflow-canvas-toggle-components']").ClickAsync());
        var pending = cut.InvokeAsync(() => picker!.Selected.InvokeAsync(Selection()));
        var replacement = Definition();
        cut.Render(p => p.Add(x => x.Definition, replacement));
        held.SetResult(new WorkflowPromptBindingOutcome.Accepted(component));
        await pending;
        cut.Render(p => p.Add(x => x.Components, []));
        Assert.Equal(0, callbacks);
        Assert.Equal("2", cut.FindAll(".cw-stat-chip").Single(item => item.TextContent.Contains("Nodes")).QuerySelector("strong")!.TextContent);
        Assert.Contains(component.Name, cut.Markup);
    }

    private static BunitContext Context() {
        var context = new BunitContext();
        context.Services.AddLogging();
        context.Services.AddCanDoItAllBaseLib();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        return context;
    }

    private static IRenderedComponent<WorkflowCanvasSurface> Render(BunitContext context, Action<WorkflowPromptPickerContext> capture,
        Func<WorkflowPromptBindingRequest, CancellationToken, Task<WorkflowPromptBindingOutcome>> bind)
        => context.Render<WorkflowCanvasSurface>(p => p.Add(x => x.Definition, Definition())
            .Add(x => x.ProviderOptions, [Provider]).Add(x => x.BindPrompt, bind)
            .Add(x => x.PromptPicker, picker => builder => capture(picker))
            .Add(x => x.DocumentOperations, new((_, _) => throw new InvalidOperationException(),
                (_, _) => Task.FromResult(WorkflowValidationResult.Success)))
            .Add(x => x.PreviewOperations, new(_ => WorkflowPreviewRequirements.Empty,
                _ => Task.FromResult<IReadOnlyList<WorkflowPreviewProject>>([]), (_, _, _) => throw new InvalidOperationException())));

    private static readonly WorkflowProviderOption Provider = new(Guid.NewGuid(), "Source", ProviderKind.OpenAi,
        ProviderTransportKind.Responses, ProviderProfilePurpose.Chat, "opaque.Route", ["opaque.Route"], true, true, true, true, true, false) {
        IsSourceManaged = true, ModelCatalog = [new("opaque.Route", "Native source model")]
    };
    private static WorkflowDefinition Definition() => WorkflowCanvasDefinitionMapper.ToDefinition(WorkflowCanvasDefinitionMapper.CreateDraft([]));
    private static PromptGallerySelection Selection() => new(Guid.NewGuid(), Guid.NewGuid(), 1, "Accepted prompt", "Fixture",
        PromptGalleryItemKind.FullPrompt, "Pinned instructions", [], [], new());
    private static LlmCallComponent Component() => new(WorkflowComponentId.New(), "Accepted component", Provider.ProviderProfileId,
        Provider.DefaultModel, WorkflowModality.Text, new(.2, 800, false, string.Empty), "Pinned instructions", WorkflowValueShape.Text,
        WorkflowValueShape.Text, AgentPermissionsPolicy.Default, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow);
}
