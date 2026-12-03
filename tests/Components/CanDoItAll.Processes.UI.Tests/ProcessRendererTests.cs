using Bunit;
using CanDoItAll.Components.BaseLib;
using CanDoItAll.Components.CanvasLib;
using CanDoItAll.FileTools.FileInteraction.Components;
using CanDoItAll.FileTools.FileInteraction.Markdown;
using CanDoItAll.Processes.Projections;
using CanDoItAll.Processes.UI;
using CanDoItAll.Processes.UiSandbox;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;

namespace CanDoItAll.Tests.Components.ProcessesUI;

public sealed class ProcessRendererTests {
    [Fact]
    public async Task Showing_or_hiding_inspection_preserves_the_clients_canvas_state_and_context_menu() {
        using var context = Context();
        var session = new ProcessScenarioSession();
        var cut = context.Render<ProcessWorkspaceSurface>(p => p.Add(c => c.Session, session));
        var canvas = cut.FindComponent<CanvasWorkbench>().Instance;
        var original = canvas.Surface.UiState.ToJson();
        const string role = "role:solution-architect";
        await cut.InvokeAsync(() => canvas.SelectionChanged.InvokeAsync(new(role, [role])));
        Assert.Contains("Solution architect", cut.Find("[data-testid='processes-canvas-selection']").TextContent, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(original, canvas.Surface.UiState.ToJson());
        var committed = CanvasWorkbenchUiState.Parse(original);
        committed.SelectedNodeIds = [role];
        await cut.InvokeAsync(() => canvas.StateChanged.InvokeAsync(committed.ToJson()));
        cut.Find("[data-testid='processes-canvas-toggle-selection']").Click();
        Assert.Empty(cut.FindAll("[data-testid='processes-canvas-selection']"));
        Assert.Equal(committed.ToJson(), canvas.Surface.UiState.ToJson());
    }

    [Theory]
    [InlineData("branch:architecture-decision", "routes")]
    [InlineData("artifact:architecture-decision:adr", "artifacts")]
    public async Task Related_canvas_nodes_open_only_their_settings_for_the_producing_step(string node, string tab) {
        using var context = Context();
        var session = new ProcessScenarioSession();
        var cut = context.Render<ProcessWorkspaceSurface>(p => p.Add(c => c.Session, session));
        var canvas = cut.FindComponent<CanvasWorkbench>().Instance;
        await cut.InvokeAsync(() => canvas.NodeOpened.InvokeAsync(node));
        var window = cut.Find($"[data-testid='processes-node-window-{node}']");
        Assert.Single(window.QuerySelectorAll("[role=tab]"));
        Assert.NotNull(window.QuerySelector($"[data-testid='processes-settings-tab-{tab}']"));
        Assert.Null(window.QuerySelector("[data-testid='processes-step-title']"));
        var related = session.NodeSettings.Target(new(node));
        Assert.Equal(new ProcessDefinitionStepKey("architecture-decision"), related.Step);
        await cut.InvokeAsync(() => canvas.NodeOpened.InvokeAsync("role:solution-architect"));
        Assert.NotNull(cut.Find("[data-testid='processes-node-window-role:solution-architect'] [data-testid='processes-role-display-name']"));
        Assert.Equal(2, session.NodeSettings.Windows.Count);
        await cut.InvokeAsync(() => canvas.NodeOpened.InvokeAsync(node));
        Assert.Equal(2, session.NodeSettings.Windows.Count);
    }

    [Fact]
    public void Separate_step_drafts_rebase_only_if_their_owner_is_unchanged_and_retire_deleted_objects() {
        var session = new ProcessScenarioSession();
        var editor = session.DefinitionCatalog.SelectedEditor!;
        var node = editor.Canvas!.Nodes.First(item => item.Kind == ProcessDefinitionCanvasNodeKind.Step);
        var step = editor.StepEditor!.StepDrafts.Single(item => item.Basic.StepKey == node.StepKey);
        var next = step with { Basic = step.Basic with { StepKey = new("second-step") } };
        var second = node with { NodeKey = new("other-visual"), StepKey = next.Basic.StepKey };
        editor = editor with { Canvas = editor.Canvas with { Nodes = [node, second] },
            StepEditor = editor.StepEditor with { StepDrafts = [step, next] } };
        var settings = session.NodeSettings;
        settings.Open(node, editor, session.Scope);
        settings.Open(second, editor, session.Scope);
        var state = settings.Step(next.Basic.StepKey);
        state.StepTitle = "Draft B";
        var refreshed = editor.StepEditor with { VersionToken = new("revision-two"),
            StepDrafts = [step with { Basic = step.Basic with { Title = "Saved A" } }, next] };
        settings.Reconcile(editor with { StepEditor = refreshed }, session.Scope);
        Assert.False(state.HasConflict);
        Assert.Equal(refreshed.VersionToken, state.SyncedVersionToken);
        Assert.Equal("Draft B", state.StepTitle);
        settings.Reconcile(editor with { StepEditor = refreshed with { VersionToken = new("revision-three"),
            StepDrafts = [step, next with { Basic = next.Basic with { Title = "Saved B elsewhere" } }] } }, session.Scope);
        Assert.True(state.HasConflict);
        Assert.Equal("Draft B", state.StepTitle);
        settings.Reconcile(editor with { Canvas = editor.Canvas with { Nodes = [node] }, StepEditor = refreshed with { StepDrafts = [step] } }, session.Scope);
        Assert.False(settings.Windows.Contains(second.NodeKey));
        Assert.True(settings.Windows.Contains(node.NodeKey));
    }

    [Fact]
    public async Task Unsubmitted_template_search_and_target_survive_server_tab_unmount_and_preview_change() {
        using var context = Context();
        var session = new ProcessScenarioSession();
        var cut = context.Render<ProcessWorkspaceSurface>(p => p.Add(c => c.Session, session));
        await cut.Find("[data-testid='processes-detail-tab-exchange']").ClickAsync(new MouseEventArgs());
        await cut.Find("[data-testid='processes-template-library-search']").InputAsync(new ChangeEventArgs { Value = "Unsubmitted search" });
        var target = session.TemplateBrowserState.SelectedTargetStepKey;
        await cut.Find("[data-testid='processes-detail-tab-runs']").ClickAsync(new MouseEventArgs());
        await cut.Find("[data-testid='processes-detail-tab-exchange']").ClickAsync(new MouseEventArgs());
        await cut.Find("[data-testid='processes-template-library-preview-tab-markdown']").ClickAsync(new MouseEventArgs());
        Assert.Equal("Unsubmitted search", cut.Find("[data-testid='processes-template-library-search']").GetAttribute("value"));
        Assert.Equal(target, session.TemplateBrowserState.SelectedTargetStepKey);
        Assert.Null(session.DefinitionCatalog.SelectedEditor!.TemplateCatalog!.LastImportReceipt);
    }

    [Theory]
    [InlineData(1, "processes-definition-editor-name")]
    [InlineData(2, "processes-definition-role-editor")]
    [InlineData(0, "processes-definition-canvas")]
    [InlineData(3, "processes-runs-tab-shell")]
    [InlineData(4, "processes-process-graphs-tab")]
    [InlineData(5, "processes-analytics-tab")]
    [InlineData(6, "processes-template-library")]
    [InlineData(7, "processes-manager-chat-tab")]
    public async Task Every_workspace_tab_renders_its_actual_children(int tab, string expected) {
        using var context = Context();
        var session = new ProcessScenarioSession();
        await session.HandleDetailTabChangedAsync(tab);
        var cut = context.Render<ProcessWorkspaceSurface>(p => p.Add(c => c.Session, session));
        Assert.Single(cut.FindAll($"[data-testid='{expected}']"));
        Assert.DoesNotContain("Unable to", cut.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Role_invalid_guid_and_allocation_survive_actual_server_tab_unmount() {
        using var context = Context();
        var session = new ProcessScenarioSession();
        var cut = context.Render<ProcessWorkspaceSurface>(p => p.Add(c => c.Session, session));
        await cut.Find("[data-testid='processes-detail-tab-roles']").ClickAsync(new MouseEventArgs());
        await cut.Find("[data-testid='processes-role-solution-architect']").ClickAsync(new MouseEventArgs());
        await cut.Find("[data-testid='processes-role-executor-kind']").ChangeAsync(new ChangeEventArgs { Value = "Workflow" });
        await cut.Find("[data-testid='processes-role-workflow-id']").ChangeAsync(new ChangeEventArgs { Value = "invalid-guid" });
        await cut.Find("[data-testid='processes-role-allocation']").InputAsync(new ChangeEventArgs { Value = "101" });
        await cut.Find("[data-testid='processes-detail-tab-runs']").ClickAsync(new MouseEventArgs());
        Assert.Empty(cut.FindAll("[data-testid='processes-role-workflow-id']"));
        await cut.Find("[data-testid='processes-detail-tab-roles']").ClickAsync(new MouseEventArgs());
        Assert.Equal("invalid-guid", cut.Find("[data-testid='processes-role-workflow-id']").GetAttribute("value"));
        Assert.Equal("101", cut.Find("[data-testid='processes-role-allocation']").GetAttribute("value"));
        Assert.True(cut.Find("[data-testid='processes-role-save']").HasAttribute("disabled"));
        Assert.True(session.RoleEditorState.IsDirty);
        Assert.Null(session.DefinitionCatalog.SelectedEditor!.RoleEditor!.LastCommandReceipt);
    }

    [Fact]
    public async Task Step_raw_input_survives_echo_conflicts_explicit_discard_and_tab_unmount() {
        using var context = Context();
        var session = new ProcessScenarioSession();
        var cut = context.Render<ProcessWorkspaceSurface>(p => p.Add(c => c.Session, session));
        await cut.Find("[data-testid='processes-detail-tab-steps']").ClickAsync(new MouseEventArgs());
        await cut.Find("[data-testid='processes-canvas-node-step-architecture-decision']").ClickAsync(new MouseEventArgs());
        await cut.Find("[data-testid='processes-canvas-open-editor-window']").ClickAsync(new MouseEventArgs());
        await cut.Find("[data-testid='processes-step-target-lead-hours']").InputAsync(new ChangeEventArgs { Value = "-1" });
        await cut.Find("[data-testid='processes-detail-tab-runs']").ClickAsync(new MouseEventArgs());
        await cut.Find("[data-testid='processes-detail-tab-steps']").ClickAsync(new MouseEventArgs());
        Assert.Equal("-1", cut.Find("[data-testid='processes-step-target-lead-hours']").GetAttribute("value"));
        var state = session.NodeSettings.Step(new("architecture-decision"));
        var previous = state.SyncedVersionToken;
        var saved = state.StepEditor.SelectedStep!;
        var changed = saved with { Basic = saved.Basic with { Title = "External change" } };
        state.StepEditor = state.StepEditor with { VersionToken = new("new-authoritative-version"), SelectedStep = changed,
            StepDrafts = state.StepEditor.StepDrafts.Select(row => row.Basic.StepKey == saved.Basic.StepKey ? changed : row).ToArray() };
        state.Observe();
        Assert.True(state.HasConflict);
        Assert.Equal(previous, state.SyncedVersionToken);
        state.Discard();
        Assert.False(state.IsDirty);
        Assert.False(state.HasInputErrors);
        Assert.Equal(new("new-authoritative-version"), state.SyncedVersionToken);
    }

    [Fact]
    public async Task Step_submission_is_a_snapshot_and_later_row_edit_merges_with_accepted_addition() {
        var state = new ProcessStepEditorState { StepEditor = ProcessScenarioData.CreateStepEditor(new("blazor-app-delivery")), Scope = ProcessWorkspaceShellScope.Global };
        state.Observe();
        ProcessDefinitionStepEditorCommand? sent = null;
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        state.ExecuteCommand = EventCallback.Factory.Create<ProcessDefinitionStepEditorCommand>(new object(), async command => {
            sent = command;
            await completion.Task;
        });
        var row = state.BranchOutcomes[0];
        var running = state.ExecuteAsync(ProcessDefinitionStepCommandKind.AddBranchOutcome);
        state.UpdateBranchTitle(row.OutcomeKey, new() { Value = "Typed after send" });
        Assert.Equal(row.Title, sent!.Draft.BranchOutcomes[0].Title);
        var accepted = ProcessScenarioData.CreateStepEditor(sent.DefinitionKey, sent.Draft, new("accepted"), new([]), null, sent.CommandKind);
        state.Accept(accepted);
        completion.SetResult();
        await running;
        Assert.Equal(2, state.BranchOutcomes.Count);
        Assert.Equal("Typed after send", state.BranchOutcomes.Single(candidate => candidate.OutcomeKey == row.OutcomeKey).Title);
        Assert.True(state.IsDirty);
        state.BranchOutcomes.Reverse();
        state.UpdateBranchLoopBudget(row.OutcomeKey, new() { Value = "9" });
        Assert.Equal(9, state.BranchOutcomes.Single(candidate => candidate.OutcomeKey == row.OutcomeKey).LoopBudget.MaximumRepeats);
        Assert.Equal(0, state.BranchOutcomes.Single(candidate => candidate.OutcomeKey != row.OutcomeKey).LoopBudget.MaximumRepeats);
    }

    [Fact]
    public async Task Two_canvases_have_distinct_floating_and_surface_identities() {
        using var context = Context();
        var canvas = ProcessScenarioData.CreateCanvas(new("blazor-app-delivery"));
        var a = context.Render<ProcessDefinitionCanvasPanel>(p => p.Add(c => c.Canvas, canvas).Add(c => c.Scope, ProcessWorkspaceShellScope.Global));
        var b = context.Render<ProcessDefinitionCanvasPanel>(p => p.Add(c => c.Canvas, canvas).Add(c => c.Scope, ProcessWorkspaceShellScope.Global));
        Assert.Empty(a.FindComponents<CanvasFloatingWindow>());
        Assert.Empty(b.FindComponents<CanvasFloatingWindow>());
        Assert.Empty(a.FindComponent<CanvasWorkbench>().Instance.Surface.UiState.SelectedNodeIds);
        a.Find("[data-testid='processes-canvas-toggle-toolbox']").Click();
        b.Find("[data-testid='processes-canvas-toggle-toolbox']").Click();
        var first = a.FindComponents<CanvasFloatingWindow>().Select(c => c.Instance.WindowId).ToArray();
        var second = b.FindComponents<CanvasFloatingWindow>().Select(c => c.Instance.WindowId).ToArray();
        Assert.NotEmpty(first);
        Assert.Empty(first.Intersect(second));
        Assert.All(a.FindComponent<CanvasWorkbench>().Instance.Surface.Nodes, node => Assert.Empty(node.ToolbarActions));
        await a.InvokeAsync(a.Dispose);
        Assert.NotEmpty(b.FindComponents<CanvasFloatingWindow>());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task Live_tabs_keep_real_runtime_content_and_scope(int tab) {
        using var context = Context();
        var session = new ProcessScenarioSession();
        await session.HandleTabChangedAsync(tab);
        var cut = context.Render<LiveProcessesSurface>(p => p.Add(c => c.Session, session));
        Assert.Contains("live-processes-dashboard", cut.Markup, StringComparison.Ordinal);
        Assert.NotEmpty(session.CurrentShell.Runtime.Runs);
        await session.InjectReadFailureAsync();
        cut.Render();
        Assert.Contains("last accepted projection", cut.Markup, StringComparison.Ordinal);
        Assert.NotEmpty(cut.FindAll("[data-testid='live-processes-refresh-button']"));
    }

    [Fact]
    public async Task Files_activate_real_markdown_and_return_to_current_listing() {
        using var context = Context();
        await using var files = new ProcessFileScenario(Guid.NewGuid());
        var cut = context.Render<ProcessRunFilesSurface>(p => p.Add(c => c.IsOpen, true).Add(c => c.View, files.View)
            .Add(c => c.InteractionComposition, context.Services.GetRequiredService<FileInteractionComponentComposition>())
            .Add(c => c.ActivateAsync, files.ActivateAsync).Add(c => c.RefreshAsync, files.RefreshAsync));
        cut.WaitForAssertion(() => Assert.Contains("evidence.md", cut.Markup, StringComparison.Ordinal));
        var browser = cut.FindComponent<CanDoItAll.FileTools.FileBrowser.Components.FileBrowser>();
        var snapshot = browser.Instance.Session!.Snapshot;
        var item = snapshot.Items.Single();
        await cut.InvokeAsync(() => files.ActivateAsync(new(item, CanDoItAll.FileTools.FileBrowser.Components.FileBrowserInvocationKind.Keyboard)));
        cut.Render(p => p.Add(c => c.View, files.View));
        cut.WaitForAssertion(() => Assert.Contains("Process evidence", cut.Find("[data-testid='interaction-markdown-view']").TextContent, StringComparison.Ordinal));
        await cut.Find("[data-testid='process-run-files-back']").ClickAsync(new MouseEventArgs());
        cut.Render(p => p.Add(c => c.View, files.View));
        cut.WaitForAssertion(() => Assert.Contains("evidence.md", cut.Markup, StringComparison.Ordinal));
    }

    private static BunitContext Context() {
        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddLogging();
        context.Services.AddCanDoItAllBaseLib();
        context.Services.AddSingleton(new FileInteractionComponentBuilder().AddBuiltIns().AddMarkdown().Build());
        return context;
    }
}
