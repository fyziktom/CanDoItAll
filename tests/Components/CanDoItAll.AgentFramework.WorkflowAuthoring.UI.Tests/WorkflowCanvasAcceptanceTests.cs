using Bunit;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.WorkflowAuthoring.UI;
using CanDoItAll.Components.BaseLib;
using CanDoItAll.Components.CanvasLib;
using Microsoft.Extensions.DependencyInjection;

namespace CanDoItAll.Tests.Components.WorkflowAuthoring;

public sealed class WorkflowCanvasAcceptanceTests {
    [Fact]
    public async Task Graph_settings_work_without_a_selected_node_and_boundary_payloads_follow_their_direction() {
        await using var context = CreateContext();
        var definition = Definition();
        var cut = Render(context, definition, new((_, _) => throw new InvalidOperationException(), Valid));
        var canvas = cut.FindComponent<CanvasWorkbench>().Instance;
        await cut.InvokeAsync(() => canvas.SelectionChanged.InvokeAsync(new(null, [])));
        Assert.True(cut.Find("[data-testid=workflow-canvas-open-selected-node-details]").HasAttribute("disabled"));
        await cut.Find("[data-testid=workflow-canvas-toggle-inspector]").ClickAsync();
        Assert.Equal(definition.Name, cut.Find("[data-testid=workflow-canvas-name]").GetAttribute("value"));
        await cut.Find("[data-testid=workflow-canvas-tab-routes]").ClickAsync();
        Assert.Single(cut.FindAll("[data-testid=workflow-canvas-edge-editor]"));
        foreach (var key in new[] { "start", "end" }) {
            await cut.InvokeAsync(() => canvas.NodeOpened.InvokeAsync(key));
            var window = cut.Find($"[data-node-id='{key}']");
            Assert.True(window.QuerySelector("[data-testid=workflow-canvas-node-kind]")!.HasAttribute("disabled"));
            await window.QuerySelector("[data-testid=workflow-node-tab-payload]")!.ClickAsync();
        }
        Assert.Single(cut.FindAll("[data-node-id='start'] [data-testid=workflow-canvas-node-result-shape]"));
        Assert.Empty(cut.FindAll("[data-node-id='start'] [data-testid=workflow-canvas-node-input-shape]"));
        Assert.Single(cut.FindAll("[data-node-id='end'] [data-testid=workflow-canvas-node-input-shape]"));
        Assert.Empty(cut.FindAll("[data-node-id='end'] [data-testid=workflow-canvas-node-result-shape], [data-node-id='end'] [data-testid=workflow-node-tab-routes]"));
    }

    [Fact]
    public async Task Changing_node_kind_retires_invalid_executor_fields_without_changing_another_node() {
        await using var context = CreateContext();
        var draft = WorkflowCanvasDefinitionMapper.CreateDraft([]);
        var executor = WorkflowCanvasDefinitionMapper.CreateNode(WorkflowNodeKind.Executor, draft.Nodes, [], 0, 0);
        draft.Nodes.Insert(1, executor);
        WorkflowDefinitionSaveRequest? submitted = null;
        var cut = Render(context, WorkflowCanvasDefinitionMapper.ToDefinition(draft), new((request, _) => {
            submitted = request;
            return Task.FromResult<WorkflowDefinitionSaveOutcome>(new WorkflowDefinitionSaveOutcome.Rejected(WorkflowSaveRejection.Validation));
        }, Valid));
        var canvas = cut.FindComponent<CanvasWorkbench>().Instance;
        await cut.InvokeAsync(() => canvas.NodeOpened.InvokeAsync(executor.Id.Value));
        await cut.Find("[data-testid=workflow-canvas-executor-timeout]").ChangeAsync(new() { Value = "-1" });
        await cut.Find("[data-testid=workflow-node-tab-json]").ClickAsync();
        await cut.Find("[data-testid=workflow-canvas-node-settings-json]").ChangeAsync(new() { Value = "{incomplete" });
        await cut.Find("[data-testid=workflow-canvas-save]").ClickAsync();
        Assert.Null(submitted);
        await cut.Find("[data-testid=workflow-node-tab-settings]").ClickAsync();
        await cut.Find("[data-testid=workflow-canvas-node-kind]").ChangeAsync(new() { Value = nameof(WorkflowNodeKind.HumanInput) });
        Assert.Empty(cut.FindAll("[data-testid=workflow-node-tab-json]"));
        await cut.Find("[data-testid=workflow-canvas-save]").ClickAsync();
        Assert.NotNull(submitted);
        var saved = submitted.Graph.Nodes.Single(node => node.Id == executor.Id);
        Assert.Equal(WorkflowNodeKind.HumanInput, saved.Kind);
        Assert.Equal(WorkflowExternalRequestKind.HumanInput, saved.Settings.ExternalRequestKind);
        Assert.Null(saved.Settings.ExecutorId);
        Assert.Null(saved.Settings.ExecutionPolicy);
        Assert.Equal(WorkflowNodeKind.Start, submitted.Graph.Nodes.Single(node => node.Id == draft.StartNodeId).Kind);
    }

    [Fact]
    public async Task Two_decision_windows_edit_distinct_outgoing_routes_and_keep_their_sections() {
        await using var context = CreateContext();
        var draft = WorkflowCanvasDefinitionMapper.CreateDraft([]);
        var first = WorkflowCanvasDefinitionMapper.CreateNode(WorkflowNodeKind.Triage, draft.Nodes, [], 50, 50);
        draft.Nodes.Add(first);
        var second = WorkflowCanvasDefinitionMapper.CreateNode(WorkflowNodeKind.Triage, draft.Nodes, [], 100, 50);
        draft.Nodes.Add(second);
        WorkflowDefinitionSaveRequest? submitted = null;
        var cut = Render(context, WorkflowCanvasDefinitionMapper.ToDefinition(draft), new((request, _) => {
            submitted = request;
            return Task.FromResult<WorkflowDefinitionSaveOutcome>(new WorkflowDefinitionSaveOutcome.Rejected(WorkflowSaveRejection.Validation));
        }, Valid));
        Assert.Empty(cut.FindAll("[data-testid=workflow-canvas-graph-settings], [data-testid=workflow-node-settings]"));
        var canvas = cut.FindComponent<CanvasWorkbench>().Instance;
        foreach (var node in new[] { first, second }) {
            await cut.InvokeAsync(() => canvas.NodeOpened.InvokeAsync(node.Id.Value));
            await cut.Find($"[data-node-id='{node.Id.Value}'] [data-testid=workflow-node-tab-routes]").ClickAsync();
            await cut.Find($"[data-node-id='{node.Id.Value}'] [data-testid=workflow-canvas-decision-add-route]").ClickAsync();
            await cut.Find($"[data-node-id='{node.Id.Value}'] [data-testid=workflow-canvas-decision-route-label]").ChangeAsync(new() { Value = $"Route {node.Id.Value}" });
        }
        await cut.InvokeAsync(() => canvas.NodeOpened.InvokeAsync(first.Id.Value));
        Assert.Equal(2, cut.FindAll("[data-testid=workflow-node-settings]").Count);
        foreach (var node in new[] { second, first }) {
            await cut.Find($"[data-node-id='{node.Id.Value}'] [data-testid=workflow-canvas-decision-save-route]").ClickAsync();
        }
        await cut.Find("[data-testid=workflow-canvas-save]").ClickAsync();
        Assert.NotNull(submitted);
        Assert.All(new[] { first, second }, node =>
            Assert.Equal($"Route {node.Id.Value}", Assert.Single(submitted.Graph.Edges, edge => edge.SourceNodeId == node.Id).Routing.Label));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task Editing_a_global_route_preserves_legacy_semantics_and_only_releases_ports_on_changed_endpoints(bool changeSource, bool changeTarget) {
        await using var context = CreateContext();
        var draft = WorkflowCanvasDefinitionMapper.CreateDraft([]);
        var reviewer = WorkflowCanvasDefinitionMapper.CreateNode(WorkflowNodeKind.HumanInput, draft.Nodes, [], 0, 0);
        draft.Nodes.Insert(1, reviewer);
        var original = Assert.Single(draft.Edges);
        original.Kind = WorkflowEdgeKind.Conditional;
        original.ConditionExpression = "approved == true";
        original.Routing = original.Routing with { RoutingLanguage = WorkflowRoutingLanguages.LegacyConditionExpression };
        WorkflowDefinitionSaveRequest? submitted = null;
        var definition = WorkflowCanvasDefinitionMapper.ToDefinition(draft);
        var cut = Render(context, definition, new((request, _) => {
            submitted = request;
            return Task.FromResult<WorkflowDefinitionSaveOutcome>(new WorkflowDefinitionSaveOutcome.Accepted(Accept(definition, request)));
        }, Valid));
        await cut.Find("[data-testid=workflow-canvas-toggle-inspector]").ClickAsync();
        await cut.Find("[data-testid=workflow-canvas-tab-routes]").ClickAsync();
        await cut.Find("[data-testid=workflow-canvas-edit-edge]").ClickAsync();
        if (changeSource) {
            await cut.Find("[data-testid=workflow-canvas-edge-source]").ChangeAsync(new() { Value = reviewer.Id.Value });
        }
        if (changeTarget) {
            await cut.Find("[data-testid=workflow-canvas-edge-target]").ChangeAsync(new() { Value = reviewer.Id.Value });
        }
        await cut.Find("[data-testid=workflow-canvas-edge-route-label]").ChangeAsync(new() { Value = "Approved purchases" });
        await cut.Find("[data-testid=workflow-canvas-add-edge]").ClickAsync();
        await cut.Find("[data-testid=workflow-canvas-save]").ClickAsync();
        var saved = Assert.Single(Assert.IsType<WorkflowDefinitionSaveRequest>(submitted).Graph.Edges);
        Assert.Equal(original.Id, saved.Id);
        Assert.Equal(WorkflowEdgeKind.Conditional, saved.Kind);
        Assert.Equal(original.ConditionExpression, saved.ConditionExpression);
        Assert.Equal(original.Routing.RoutingLanguage, saved.Routing.RoutingLanguage);
        Assert.Equal("Approved purchases", saved.Routing.Label);
        Assert.Equal(changeSource ? reviewer.Id : original.SourceNodeId, saved.SourceNodeId);
        Assert.Equal(changeTarget ? reviewer.Id : original.TargetNodeId, saved.TargetNodeId);
        Assert.Equal(changeSource ? null : original.SourcePortId, saved.SourcePortId);
        Assert.Equal(changeTarget ? null : original.TargetPortId, saved.TargetPortId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Removing_a_review_node_keeps_a_single_legacy_rule_and_requires_manual_routing_for_two_rules(bool guardIncoming) {
        await using var context = CreateContext();
        var dialogs = context.Render<DialogHost>();
        var draft = WorkflowCanvasDefinitionMapper.CreateDraft([]);
        var reviewer = WorkflowCanvasDefinitionMapper.CreateNode(WorkflowNodeKind.HumanInput, draft.Nodes, [], 0, 0);
        draft.Nodes.Insert(1, reviewer);
        var incoming = Assert.Single(draft.Edges);
        var end = incoming.TargetNodeId;
        incoming.TargetNodeId = reviewer.Id;
        if (guardIncoming) {
            incoming.Kind = WorkflowEdgeKind.Conditional;
            incoming.Routing = WorkflowEdgeRouting.Predicate("$.amount", WorkflowRouteOperator.GreaterThan, "10000", WorkflowRouteValueKind.Number);
        }
        draft.Edges.Add(new(new("release"), reviewer.Id, end) {
            Kind = WorkflowEdgeKind.Conditional,
            ConditionExpression = "approved == true"
        });
        var definition = WorkflowCanvasDefinitionMapper.ToDefinition(draft);
        WorkflowDefinitionSaveRequest? submitted = null;
        var cut = Render(context, definition, new((request, _) => {
            submitted = request;
            return Task.FromResult<WorkflowDefinitionSaveOutcome>(new WorkflowDefinitionSaveOutcome.Accepted(Accept(definition, request)));
        }, Valid));
        var canvas = cut.FindComponent<CanvasWorkbench>().Instance;
        await cut.InvokeAsync(() => canvas.NodeOpened.InvokeAsync(reviewer.Id.Value));
        var pending = cut.InvokeAsync(() => cut.Find("[data-testid=workflow-canvas-remove-node]").ClickAsync());
        await dialogs.WaitForElement("[data-testid=confirm-link-removal]").ClickAsync();
        await pending;
        await cut.Find("[data-testid=workflow-canvas-save]").ClickAsync();
        var graph = Assert.IsType<WorkflowDefinitionSaveRequest>(submitted).Graph;
        Assert.DoesNotContain(graph.Nodes, node => node.Id == reviewer.Id);
        if (guardIncoming) {
            Assert.Empty(graph.Edges);
        } else {
            var remaining = Assert.Single(graph.Edges);
            Assert.Equal(incoming.SourceNodeId, remaining.SourceNodeId);
            Assert.Equal(end, remaining.TargetNodeId);
            Assert.Equal(WorkflowEdgeKind.Conditional, remaining.Kind);
            Assert.Equal("approved == true", remaining.ConditionExpression);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Removing_a_canvas_connection_requires_an_explicit_decision(bool confirm) {
        await using var context = CreateContext();
        var dialogs = context.Render<DialogHost>();
        var draft = WorkflowCanvasDefinitionMapper.CreateDraft([]);
        var edge = Assert.Single(draft.Edges);
        var cut = Render(context, WorkflowCanvasDefinitionMapper.ToDefinition(draft),
            new((_, _) => throw new InvalidOperationException(), Valid));
        var canvas = cut.FindComponent<CanvasWorkbench>();
        var intent = new CanvasWorkbenchContextActionRequest(null, "delete-link", 0, 0, "link", edge.SourceNodeId.Value, edge.TargetNodeId.Value);
        var pending = cut.InvokeAsync(() => canvas.Instance.ContextActionRequested.InvokeAsync(intent));
        var remove = dialogs.WaitForElement("[data-testid='confirm-link-removal']");
        Assert.Single(canvas.Instance.Surface.Links);
        if (confirm) {
            await remove.ClickAsync(new());
        } else {
            await dialogs.FindAll("button").Single(button => button.TextContent.Trim() == "Cancel").ClickAsync(new());
        }
        await pending;
        Assert.Equal(confirm ? 0 : 1, canvas.Instance.Surface.Links.Count);
    }

    [Fact]
    public async Task Editing_a_scalar_does_not_enumerate_unrelated_hidden_input_parameters() {
        await using var context = CreateContext();
        var inputs = new ObservedInputs([
            new("message", "Message", WorkflowInputParameterKind.Text, false, "Hidden original input", "$.message",
                "Retained input", WorkflowInputParameterOptionSource.None, null, null, "Message")
        ]);
        var cut = Render(context, Definition() with { InputParameters = inputs },
            new((_, _) => throw new InvalidOperationException(), Valid));
        await cut.Find("[data-testid='workflow-canvas-toggle-inspector']").ClickAsync();
        var before = inputs.Enumerations;
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflow-canvas-name']").Change("Scalar edit"));
        Assert.Equal("Scalar edit", cut.Find("[data-testid='workflow-canvas-name']").GetAttribute("value"));
        Assert.Equal(before, inputs.Enumerations);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Held_save_adopts_untouched_accepted_fields_and_preserves_the_later_field(bool laterName) {
        await using var context = CreateContext();
        var original = Definition();
        var held = new TaskCompletionSource<WorkflowDefinitionSaveOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);
        var requests = new List<WorkflowDefinitionSaveRequest>();
        var cut = Render(context, original, new(async (request, _) => {
            requests.Add(request);
            return requests.Count == 1 ? await held.Task : new WorkflowDefinitionSaveOutcome.Accepted(Accept(original, request));
        }, Valid));
        await cut.Find("[data-testid='workflow-canvas-toggle-inspector']").ClickAsync();
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflow-canvas-name']").Change(" Submitted name "));
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflow-canvas-description']").Change(" Submitted description "));
        var save = cut.InvokeAsync(() => cut.Find("[data-testid='workflow-canvas-save']").ClickAsync());
        cut.WaitForAssertion(() => Assert.Single(requests));
        await cut.InvokeAsync(() => cut.Find(laterName ? "[data-testid='workflow-canvas-name']" : "[data-testid='workflow-canvas-description']")
            .Change(laterName ? "Later name" : "Later description"));
        var accepted = Accept(original, requests[0]) with {
            Name = requests[0].Name.Trim(), Description = requests[0].Description.Trim()
        };
        held.SetResult(new WorkflowDefinitionSaveOutcome.Accepted(accepted));
        await save;
        Assert.Equal(laterName ? "Later name" : accepted.Name, cut.Find("[data-testid='workflow-canvas-name']").GetAttribute("value"));
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflow-canvas-save']").ClickAsync());
        Assert.Equal(2, requests.Count);
        Assert.Equal(accepted.VersionId, requests[1].ExpectedVersionId);
        Assert.Equal(laterName ? "Later name" : accepted.Name, requests[1].Name);
        Assert.Equal(laterName ? accepted.Description : "Later description", requests[1].Description);
    }

    [Fact]
    public async Task Failed_validation_is_reported_without_certifying_or_discarding_the_draft() {
        await using var context = CreateContext();
        var cut = Render(context, Definition(), new((_, _) => throw new InvalidOperationException(),
            (_, _) => throw new InvalidOperationException("private validation failure")));
        await cut.Find("[data-testid='workflow-canvas-toggle-inspector']").ClickAsync();
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflow-canvas-name']").Change("Retained draft"));
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflow-canvas-validate']").ClickAsync());
        Assert.Equal("Retained draft", cut.Find("[data-testid='workflow-canvas-name']").GetAttribute("value"));
        Assert.DoesNotContain("private validation failure", cut.Markup);
        Assert.Equal("Not validated", cut.FindAll(".cw-stat-chip").Single(item => item.TextContent.Contains("Validation")).QuerySelector("strong")!.TextContent);
        Assert.Contains("Validation is unavailable", cut.Markup);
    }

    [Fact]
    public async Task Failed_preview_preparation_does_not_dispatch_or_break_the_editor() {
        await using var context = CreateContext();
        var calls = 0;
        var preview = new WorkflowPreviewOperations(_ => throw new InvalidOperationException("private configuration failure"),
            _ => Task.FromResult<IReadOnlyList<WorkflowPreviewProject>>([]), (_, _, _) => {
                calls++;
                return Task.FromResult<WorkflowPreviewOutcome>(new WorkflowPreviewOutcome.Rejected("Unused"));
            });
        var cut = Render(context, Definition(), new((_, _) => throw new InvalidOperationException(), Valid), preview: preview);
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflow-canvas-run-preview']").ClickAsync());
        Assert.Equal(0, calls);
        Assert.DoesNotContain("private configuration failure", cut.Markup);
        Assert.Contains("Preview preparation is unavailable", cut.Markup);
    }

    [Fact]
    public async Task Held_save_adopts_accepted_version_and_keeps_later_edits_for_the_next_save() {
        await using var context = CreateContext();
        var original = Definition();
        var held = new TaskCompletionSource<WorkflowDefinitionSaveOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);
        var requests = new List<WorkflowDefinitionSaveRequest>();
        var cut = Render(context, original, new(async (request, _) => {
            requests.Add(request);
            return requests.Count == 1 ? await held.Task : new WorkflowDefinitionSaveOutcome.Accepted(Accept(original, request));
        }, Valid));
        await cut.Find("[data-testid='workflow-canvas-toggle-inspector']").ClickAsync();
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflow-canvas-name']").Change("Submitted"));
        var save = cut.InvokeAsync(() => cut.Find("[data-testid='workflow-canvas-save']").ClickAsync());
        cut.WaitForAssertion(() => Assert.Single(requests));
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflow-canvas-name']").Change("Later edit"));
        var accepted = Accept(original, requests[0]);
        held.SetResult(new WorkflowDefinitionSaveOutcome.Accepted(accepted));
        await save;
        Assert.Equal(accepted.VersionId, cut.Instance.AcceptedDefinition?.VersionId);
        Assert.Equal("Later edit", cut.Find("[data-testid='workflow-canvas-name']").GetAttribute("value"));
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflow-canvas-save']").ClickAsync());
        Assert.Equal(2, requests.Count);
        Assert.Equal(accepted.VersionId, requests[1].ExpectedVersionId);
        Assert.Equal("Later edit", requests[1].Name);
    }

    [Fact]
    public async Task Accepted_save_survives_a_failed_parent_refresh() {
        await using var context = CreateContext();
        var original = Definition();
        var requests = new List<WorkflowDefinitionSaveRequest>();
        var cut = Render(context, original, new((request, _) => {
            requests.Add(request);
            return Task.FromResult<WorkflowDefinitionSaveOutcome>(new WorkflowDefinitionSaveOutcome.Accepted(Accept(original, request)));
        }, Valid), () => throw new InvalidOperationException("Private refresh failure"));
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflow-canvas-save']").ClickAsync());
        var accepted = Assert.IsType<WorkflowDefinition>(cut.Instance.AcceptedDefinition);
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflow-canvas-save']").ClickAsync());
        Assert.Equal(2, requests.Count);
        Assert.Equal(accepted.Id, requests[1].Id);
        Assert.Equal(accepted.VersionId, requests[1].ExpectedVersionId);
        Assert.DoesNotContain("Private refresh failure", cut.Markup);
    }

    [Fact]
    public async Task Unknown_save_blocks_replay_while_a_conflict_keeps_its_original_expected_version() {
        await using var context = CreateContext();
        var original = Definition();
        var requests = new List<WorkflowDefinitionSaveRequest>();
        var cut = Render(context, original, new((request, _) => {
            requests.Add(request);
            return Task.FromResult<WorkflowDefinitionSaveOutcome>(requests.Count == 1
                ? new WorkflowDefinitionSaveOutcome.Rejected(WorkflowSaveRejection.Conflict)
                : new WorkflowDefinitionSaveOutcome.Unknown());
        }, Valid));
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflow-canvas-save']").ClickAsync());
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflow-canvas-save']").ClickAsync());
        Assert.Equal(original.VersionId, requests[1].ExpectedVersionId);
        Assert.True(cut.Find("[data-testid='workflow-canvas-save']").HasAttribute("disabled"));
        Assert.Null(cut.Instance.AcceptedDefinition);
    }

    [Fact]
    public async Task Validation_does_not_certify_an_A_to_B_to_A_edit_sequence() {
        await using var context = CreateContext();
        var original = Definition();
        var held = new TaskCompletionSource<WorkflowValidationResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var cut = Render(context, original, new((_, _) => throw new InvalidOperationException(), (_, _) => held.Task));
        var validation = cut.InvokeAsync(() => cut.Find("[data-testid='workflow-canvas-validate']").ClickAsync());
        await cut.Find("[data-testid='workflow-canvas-toggle-inspector']").ClickAsync();
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflow-canvas-name']").Change("B"));
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflow-canvas-name']").Change(original.Name));
        held.SetResult(WorkflowValidationResult.Success);
        await validation;
        Assert.DoesNotContain(context.Services.GetRequiredService<NotificationService>().Messages,
            message => message.Summary == "Workflow canvas valid");
    }

    [Fact]
    public async Task Independent_editors_of_the_same_workflow_have_distinct_canvas_instances() {
        await using var context = CreateContext();
        var definition = Definition();
        var operations = new WorkflowDocumentOperations((_, _) => throw new InvalidOperationException(), Valid);
        var first = Render(context, definition, operations);
        var second = Render(context, definition, operations);
        Assert.NotEqual(first.FindComponent<CanvasWorkbench>().Instance.Surface.SurfaceId,
            second.FindComponent<CanvasWorkbench>().Instance.Surface.SurfaceId);
        await first.Find("[data-testid='workflow-canvas-toggle-inspector']").ClickAsync();
        await first.InvokeAsync(() => first.Find("[data-testid='workflow-canvas-name']").Change("Only first"));
        await second.Find("[data-testid='workflow-canvas-toggle-inspector']").ClickAsync();
        Assert.Equal(definition.Name, second.Find("[data-testid='workflow-canvas-name']").GetAttribute("value"));
    }

    [Fact]
    public async Task Accepted_save_does_not_replace_a_later_A_to_B_to_A_edit_with_normalization() {
        await using var context = CreateContext();
        var original = Definition() with { Name = " A " };
        var held = new TaskCompletionSource<WorkflowDefinitionSaveOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);
        var cut = Render(context, original, new((_, _) => held.Task, Valid));
        var save = cut.InvokeAsync(() => cut.Find("[data-testid='workflow-canvas-save']").ClickAsync());
        await cut.Find("[data-testid='workflow-canvas-toggle-inspector']").ClickAsync();
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflow-canvas-name']").Change("B"));
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflow-canvas-name']").Change(" A "));
        var accepted = original with { Name = "A", VersionId = WorkflowVersionId.New() };
        held.SetResult(new WorkflowDefinitionSaveOutcome.Accepted(accepted));
        await save;
        Assert.Equal(" A ", cut.Find("[data-testid='workflow-canvas-name']").GetAttribute("value"));
        Assert.Equal(accepted.VersionId, cut.Instance.AcceptedDefinition?.VersionId);
    }

    [Fact]
    public async Task Preview_shows_declared_defaults_before_submitting_the_edited_input() {
        await using var context = CreateContext();
        var original = Definition() with {
            InputParameters = [
                new("message", "Message", WorkflowInputParameterKind.Text, true, "", "$.request.message",
                    "Schůzka", WorkflowInputParameterOptionSource.None, null, null, ""),
                new("count", "Count", WorkflowInputParameterKind.Integer, true, "", "",
                    "12", WorkflowInputParameterOptionSource.None, null, null, "")
            ]
        };
        WorkflowPreviewSubmission? submitted = null;
        var preview = new WorkflowPreviewOperations(_ => WorkflowPreviewRequirements.Empty,
            _ => throw new InvalidOperationException("No project read needed."), (request, _, _) => {
                submitted = request;
                return Task.FromResult<WorkflowPreviewOutcome>(new WorkflowPreviewOutcome.Completed(
                    WorkflowValidationResult.Success, null, true, true, "Fixture complete"));
            });
        var cut = Render(context, original, new((_, _) => throw new InvalidOperationException(), Valid), preview: preview);
        await cut.Find("[data-testid='workflow-canvas-run-preview']").ClickAsync();
        Assert.Null(submitted);
        Assert.Empty(cut.FindAll("[data-testid='workflow-canvas-preview-project-id']"));
        Assert.Empty(cut.FindAll("[data-testid='workflow-canvas-preview-node-id']"));
        var input = cut.Find("[data-testid='workflow-canvas-preview-input-json']");
        Assert.Equal("""{"request":{"message":"Schůzka"},"count":12}""", input.GetAttribute("value"));
        const string edited = """{"request":{"message":"Kontrola"},"count":2}""";
        await cut.InvokeAsync(() => input.Change(edited));
        await cut.Find("[data-testid='workflow-canvas-preview-input-run']").ClickAsync();
        var body = Assert.IsType<WorkflowPreviewSubmission>(submitted).InputJson;
        Assert.Equal("Kontrola", WorkflowPreviewInputSupport.TryReadJsonString(body, "$.request.message"));
        Assert.Equal("2", WorkflowPreviewInputSupport.TryReadJsonString(body, "$.count"));
    }

    [Fact]
    public void Preview_preserves_the_original_input_for_no_parameters_and_reports_unsupported_paths() {
        Assert.Equal(WorkflowPreviewInputSupport.DefaultInputJson, WorkflowPreviewInputSupport.BuildDefaultInputJson([], out var error));
        Assert.Empty(error);
        var manual = WorkflowPreviewInputSupport.BuildDefaultInputJson([
            new("line", "Line", WorkflowInputParameterKind.Text, true, "", "$.lines[0]",
                "one", WorkflowInputParameterOptionSource.None, null, null, "")
        ], out error);
        Assert.Equal("{}", manual);
        Assert.Contains("manually", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Preview_submits_the_dialog_snapshot_and_does_not_certify_later_edits() {
        await using var context = CreateContext();
        var original = Definition();
        WorkflowPreviewSubmission? submitted = null;
        var preview = new WorkflowPreviewOperations(_ => new([], [
            new(new("start"), "Start", WorkflowExecutorIds.ImageGeneration, "Fixture simulation", "{}")
        ]), _ => Task.FromResult<IReadOnlyList<WorkflowPreviewProject>>([]), (request, _, _) => {
            submitted = request;
            return Task.FromResult<WorkflowPreviewOutcome>(new WorkflowPreviewOutcome.Completed(
                WorkflowValidationResult.Success, null, true, true, "Fixture complete"));
        });
        var cut = Render(context, original, new((_, _) => throw new InvalidOperationException(), Valid), preview: preview);
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflow-canvas-run-preview']").ClickAsync());
        await cut.Find("[data-testid='workflow-canvas-toggle-inspector']").ClickAsync();
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflow-canvas-name']").Change("Later draft"));
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflow-canvas-preview-input-json']").Change("{\"input\":42}"));
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflow-canvas-preview-input-run']").ClickAsync());
        Assert.Equal(original.Name, Assert.IsType<WorkflowPreviewSubmission>(submitted).Definition.Name);
        Assert.Equal("{\"input\":42}", submitted.InputJson);
        Assert.Equal("Not validated", cut.FindAll(".cw-stat-chip").Single(item => item.TextContent.Contains("Validation")).QuerySelector("strong")!.TextContent);
    }

    [Fact]
    public async Task Late_project_read_cannot_fill_a_reopened_preview_dialog() {
        await using var context = CreateContext();
        var first = new TaskCompletionSource<IReadOnlyList<WorkflowPreviewProject>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var count = 0;
        var preview = new WorkflowPreviewOperations(_ => new([], [
            new(new("start"), "Start", WorkflowExecutorIds.ImageGeneration, "Fixture simulation", "{}")
        ]), _ => ++count == 1 ? first.Task : Task.FromResult<IReadOnlyList<WorkflowPreviewProject>>([]),
            (_, _, _) => throw new InvalidOperationException());
        var cut = Render(context, Definition(), new((_, _) => throw new InvalidOperationException(), Valid), preview: preview);
        var opening = cut.InvokeAsync(() => cut.Find("[data-testid='workflow-canvas-run-preview']").ClickAsync());
        cut.WaitForElement("[data-testid='workflow-canvas-preview-input-dialog']");
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflow-canvas-preview-input-cancel']").ClickAsync());
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflow-canvas-run-preview']").ClickAsync());
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflow-canvas-preview-project-id']").Change("later raw value"));
        first.SetResult([new(Guid.NewGuid(), "Retired project")]);
        await opening;
        Assert.DoesNotContain("Retired project", cut.Markup);
        Assert.Equal("later raw value", cut.Find("[data-testid='workflow-canvas-preview-project-id']").GetAttribute("value"));
    }

    [Fact]
    public async Task Unknown_preview_retains_reserved_identity_and_blocks_another_dispatch() {
        await using var context = CreateContext();
        var reserved = WorkflowRunId.New();
        var calls = 0;
        var preview = new WorkflowPreviewOperations(_ => WorkflowPreviewRequirements.Empty,
            _ => Task.FromResult<IReadOnlyList<WorkflowPreviewProject>>([]), (_, _, _) => {
                calls++;
                return Task.FromResult<WorkflowPreviewOutcome>(new WorkflowPreviewOutcome.Unknown(reserved));
            });
        var cut = Render(context, Definition(), new((_, _) => throw new InvalidOperationException(), Valid), preview: preview);
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflow-canvas-run-preview']").ClickAsync());
        Assert.Equal(reserved, cut.Instance.AcceptedPreviewRunId);
        Assert.True(cut.Find("[data-testid='workflow-canvas-run-preview']").HasAttribute("disabled"));
        Assert.Equal(1, calls);
    }

    [Theory]
    [InlineData(WorkflowNodeKind.AgentStep, "workflow-canvas-node-agent-id")]
    [InlineData(WorkflowNodeKind.Subworkflow, "workflow-canvas-node-subworkflow-id")]
    public async Task Invalid_native_identity_input_is_retained_and_blocks_save(WorkflowNodeKind kind, string testId) {
        await using var context = CreateContext();
        var draft = WorkflowCanvasDefinitionMapper.CreateDraft([]);
        var node = WorkflowCanvasDefinitionMapper.CreateNode(kind, draft.Nodes, [], 0, 0);
        draft.Nodes.Insert(1, node);
        var calls = 0;
        var cut = Render(context, WorkflowCanvasDefinitionMapper.ToDefinition(draft), new((_, _) => {
            calls++;
            return Task.FromResult<WorkflowDefinitionSaveOutcome>(new WorkflowDefinitionSaveOutcome.Unknown());
        }, Valid));
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflow-canvas-toggle-selection']").ClickAsync());
        await cut.InvokeAsync(() => cut.FindAll("[data-testid='workflow-canvas-select-node']")[1].ClickAsync());
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflow-canvas-open-selected-node-details']").ClickAsync());
        await cut.InvokeAsync(() => cut.Find($"[data-testid='{testId}']").Change("invalid original identity"));
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflow-canvas-save']").ClickAsync());
        Assert.Equal(0, calls);
        Assert.Equal("invalid original identity", cut.Find($"[data-testid='{testId}']").GetAttribute("value"));
    }

    [Fact]
    public async Task Invalid_policy_input_is_retained_across_window_sections_and_blocks_save() {
        await using var context = CreateContext();
        var draft = WorkflowCanvasDefinitionMapper.CreateDraft([]);
        var node = WorkflowCanvasDefinitionMapper.CreateNode(WorkflowNodeKind.Executor, draft.Nodes, [], 0, 0);
        draft.Nodes.Insert(1, node);
        var calls = 0;
        var cut = Render(context, WorkflowCanvasDefinitionMapper.ToDefinition(draft), new((_, _) => {
            calls++;
            return Task.FromResult<WorkflowDefinitionSaveOutcome>(new WorkflowDefinitionSaveOutcome.Unknown());
        }, Valid));
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflow-canvas-toggle-selection']").ClickAsync());
        await cut.InvokeAsync(() => cut.FindAll("[data-testid='workflow-canvas-select-node']")[1].ClickAsync());
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflow-canvas-open-selected-node-details']").ClickAsync());
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflow-canvas-executor-timeout']").Change("99999999999999999999"));
        await cut.Find("[data-testid='workflow-node-tab-payload']").ClickAsync();
        await cut.Find("[data-testid='workflow-node-tab-settings']").ClickAsync();
        Assert.Equal("99999999999999999999", cut.Find("[data-testid='workflow-canvas-executor-timeout']").GetAttribute("value"));
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflow-canvas-save']").ClickAsync());
        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task Parent_metadata_rerender_after_new_save_retains_the_accepted_identity_and_draft() {
        await using var context = CreateContext();
        var original = Definition();
        var requests = new List<WorkflowDefinitionSaveRequest>();
        var cut = Render(context, null, new((request, _) => {
            requests.Add(request);
            return Task.FromResult<WorkflowDefinitionSaveOutcome>(new WorkflowDefinitionSaveOutcome.Accepted(Accept(original, request)));
        }, Valid), () => throw new InvalidOperationException("Fixture refresh failure"));
        await cut.Find("[data-testid='workflow-canvas-toggle-inspector']").ClickAsync();
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflow-canvas-name']").Change("Kept new draft"));
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflow-canvas-save']").ClickAsync());
        var accepted = Assert.IsType<WorkflowDefinition>(cut.Instance.AcceptedDefinition);
        cut.Render(p => p.Add(x => x.Components, []));
        Assert.Equal("Kept new draft", cut.Find("[data-testid='workflow-canvas-name']").GetAttribute("value"));
        await cut.InvokeAsync(() => cut.Find("[data-testid='workflow-canvas-save']").ClickAsync());
        Assert.Equal(accepted.Id, requests[1].Id);
        Assert.Equal(accepted.VersionId, requests[1].ExpectedVersionId);
    }

    [Fact]
    public async Task A_replacement_document_is_not_blocked_or_overwritten_by_a_retired_save() {
        await using var context = CreateContext();
        var first = Definition();
        var next = Definition() with { Name = "Replacement" };
        var held = new TaskCompletionSource<WorkflowDefinitionSaveOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);
        var cut = Render(context, first, new((_, _) => held.Task, Valid));
        var save = cut.InvokeAsync(() => cut.Find("[data-testid='workflow-canvas-save']").ClickAsync());
        cut.Render(p => p.Add(x => x.Definition, next));
        Assert.False(cut.Find("[data-testid='workflow-canvas-save']").HasAttribute("disabled"));
        held.SetResult(new WorkflowDefinitionSaveOutcome.Accepted(first with { VersionId = WorkflowVersionId.New() }));
        await save;
        await cut.Find("[data-testid='workflow-canvas-toggle-inspector']").ClickAsync();
        Assert.Equal("Replacement", cut.Find("[data-testid='workflow-canvas-name']").GetAttribute("value"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Toolbox_call_creates_a_new_prompt_only_after_review_and_reopens_with_its_mapping(bool decision) {
        await using var context = CreateContext();
        var profile = Guid.NewGuid();
        var provider = new WorkflowProviderOption(profile, "Local", ProviderKind.Ollama, ProviderTransportKind.ChatCompletions,
            ProviderProfilePurpose.Chat, "ordinary", ["ordinary"], true, false, false, true, false, false) {
            DecisionTargets = [new(profile, "judge", DecisionProtocol.Ollama)]
        };
        WorkflowDefinition? validated = null;
        var requests = new List<WorkflowPromptBindingRequest>();
        var cut = context.Render<WorkflowCanvasSurface>(p => p
            .Add(x => x.DocumentOperations, new WorkflowDocumentOperations((_, _) => throw new InvalidOperationException(), (definition, token) => {
                validated = definition;
                return Valid(definition, token);
            }))
            .Add(x => x.Components, [])
            .Add(x => x.LibraryReady, false)
            .Add(x => x.BindPrompt, (request, _) => {
                requests.Add(request);
                var create = request.Create!;
                var component = new LlmCallComponent(WorkflowComponentId.New(), create.Name, profile, request.Model,
                    WorkflowModality.Text, create.Settings, create.Instructions, create.Input, create.Result,
                    AgentPermissionsPolicy.Default, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch);
                return Task.FromResult<WorkflowPromptBindingOutcome>(new WorkflowPromptBindingOutcome.Accepted(component));
            }));

        await cut.Find("[data-testid=workflow-canvas-toggle-toolbox]").ClickAsync();
        await cut.Find("[data-testid=workflow-toolbox-group-workflow-nodes]").ClickAsync();
        await cut.Find("[data-testid=workflow-toolbox-node-LlmCall]").ClickAsync();
        Assert.NotNull(cut.Find("[data-testid=workflow-wizard-loading]"));
        cut.Render(p => p.Add(x => x.LibraryReady, true).Add(x => x.ProviderOptions, [provider]));
        await cut.Find(decision ? "[data-testid=workflow-wizard-decision]" : "[data-testid=workflow-wizard-standard]").ClickAsync();
        await cut.Find("[data-testid=workflow-wizard-name]").InputAsync(new() { Value = "Review" });
        await cut.Find(decision ? "[data-testid=workflow-wizard-target]" : "[data-testid=workflow-wizard-provider]").ChangeAsync(new() { Value = "0" });
        await cut.Find("[data-testid=workflow-wizard-next]").ClickAsync();
        var prompt = decision ? "Does the customer request a refund?" : "Summarize this request.";
        var promptId = decision ? "[data-testid=workflow-wizard-question]" : "[data-testid=workflow-wizard-system]";
        await cut.Find(promptId).InputAsync(new() { Value = prompt });
        await cut.Find("[data-testid=workflow-wizard-path]").InputAsync(new() { Value = "$.missing..text" });
        Assert.True(cut.Find("[data-testid=workflow-wizard-next]").HasAttribute("disabled"));
        await cut.Find("[data-testid=workflow-wizard-path]").InputAsync(new() { Value = "$.request.text" });
        if (decision) {
            await cut.Find("[data-testid=workflow-wizard-no]").ChangeAsync(new() { Value = "80" });
            Assert.True(cut.Find("[data-testid=workflow-wizard-next]").HasAttribute("disabled"));
            await cut.Find("[data-testid=workflow-wizard-no]").ChangeAsync(new() { Value = "20" });
        } else {
            await cut.Find("[data-testid=workflow-wizard-user]").InputAsync(new() { Value = "One sentence" });
            Assert.Empty(cut.FindAll("[data-testid=workflow-wizard-tokens]"));
            await cut.Find("[data-testid=workflow-wizard-next]").ClickAsync();
            await cut.Find("[data-testid=workflow-wizard-back]").ClickAsync();
            Assert.Equal("$.request.text", cut.Find("[data-testid=workflow-wizard-path]").GetAttribute("value"));
            await cut.Find("[data-testid=workflow-wizard-next]").ClickAsync();
            await cut.Find("[data-testid=workflow-wizard-tokens]").ChangeAsync(new() { Value = "120" });
        }
        await cut.Find("[data-testid=workflow-wizard-next]").ClickAsync();
        Assert.Empty(requests);
        await cut.Find("[data-testid=workflow-wizard-apply]").ClickAsync();
        var saved = Assert.Single(requests);
        Assert.Equal(profile, saved.Provider.ProviderProfileId);
        Assert.Equal(decision ? "judge" : "ordinary", saved.Model);
        Assert.Equal(prompt, saved.Create!.Instructions);
        Assert.Equal(WorkflowValueShapeKind.Json, saved.Create.Input.Kind);
        await cut.Find("[data-testid=workflow-canvas-validate]").ClickAsync();
        var node = Assert.Single(validated!.Graph.Nodes, item => item.Kind == WorkflowNodeKind.LlmCall);
        Assert.Equal("Review", node.Name);
        Assert.Equal(prompt, node.Settings.Instructions);
        Assert.Equal(saved.Model, node.Settings.Model);
        if (decision) {
            Assert.Equal(DecisionProtocol.Ollama, saved.Create.Settings.DecisionOnly);
            Assert.Equal(new WorkflowDecisionBinding(DecisionProtocol.Ollama, "$.request.text", 0.2), node.Settings.Decision);
            Assert.Equal(3, validated.Graph.Edges.Count(edge => edge.SourceNodeId == node.Id));
        } else {
            Assert.Null(node.Settings.Decision);
            Assert.Equal("One sentence", saved.Create.Settings.UserPrompt);
            Assert.Equal("$.request.text", saved.Create.Settings.InputPath);
            Assert.Equal(120, saved.Create.Settings.MaxOutputTokens);
        }
        await cut.InvokeAsync(() => cut.FindComponent<CanvasWorkbench>().Instance.NodeOpened.InvokeAsync(node.Id.Value));
        await cut.Find("[data-testid=workflow-edit-call]").ClickAsync();
        await cut.Find("[data-testid=workflow-wizard-next]").ClickAsync();
        Assert.Equal("$.request.text", cut.Find("[data-testid=workflow-wizard-path]").GetAttribute("value"));
        await cut.Find("[data-testid=workflow-wizard-next]").ClickAsync();
        await cut.Find("[data-testid=workflow-wizard-apply]").ClickAsync();
        Assert.Single(requests);
    }

    [Fact]
    public async Task Decision_wizard_keeps_the_draft_private_until_review_and_adds_three_routes() {
        await using var context = CreateContext();
        var profile = Guid.NewGuid();
        var component = new LlmCallComponent(WorkflowComponentId.New(), "Review", profile, "ordinary", WorkflowModality.Text,
            new WorkflowModelSettings(null, 100, false, string.Empty), "Is this actionable?", WorkflowValueShape.Text, WorkflowValueShape.Text,
            AgentPermissionsPolicy.Default, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch);
        var provider = new WorkflowProviderOption(profile, "Local", ProviderKind.OpenAi, ProviderTransportKind.ChatCompletions,
            ProviderProfilePurpose.Chat, "ordinary", ["ordinary", "judge"], true, false, false, true, false, false) {
            DecisionTargets = [new(profile, "judge", DecisionProtocol.StructuredChat)]
        };
        WorkflowDefinition? validated = null;
        var cut = context.Render<WorkflowCanvasSurface>(p => p
            .Add(x => x.DocumentOperations, new WorkflowDocumentOperations((_, _) => throw new InvalidOperationException(), (definition, token) => {
                validated = definition;
                return Valid(definition, token);
            }))
            .Add(x => x.Components, [component])
            .Add(x => x.ProviderOptions, [provider])
            .Add(x => x.BindPrompt, (_, _) => throw new InvalidOperationException()));
        await cut.Find("[data-testid=workflow-call-wizard-open]").ClickAsync();
        await cut.Find("[data-testid=workflow-wizard-decision]").ClickAsync();
        await cut.Find("[data-testid=workflow-wizard-component]").ChangeAsync(new() { Value = "0" });
        await cut.Find("[data-testid=workflow-wizard-target]").ChangeAsync(new() { Value = "0" });
        await cut.Find("[data-testid=workflow-wizard-next]").ClickAsync();
        await cut.Find("[data-testid=workflow-wizard-next]").ClickAsync();
        Assert.Null(validated);
        await cut.Find("[data-testid=workflow-wizard-apply]").ClickAsync();
        await cut.Find("[data-testid=workflow-canvas-validate]").ClickAsync();
        var node = Assert.Single(validated!.Graph.Nodes, node => node.Settings.Decision is not null);
        Assert.Equal("judge", node.Settings.Model);
        Assert.Equal(component.Instructions, node.Settings.Instructions);
        var cases = validated.Graph.Edges.Where(edge => edge.SourceNodeId == node.Id).Select(edge => edge.Routing!.ExpectedValueJson).Order().ToArray();
        Assert.Equal(["\"no\"", "\"uncertain\"", "\"yes\""], cases);
    }

    [Fact]
    public async Task Floating_setup_projects_the_creation_point_and_uses_the_single_start_input_for_a_decision() {
        await using var context = CreateContext();
        var definition = Definition() with {
            InputParameters = [
                new("message", "Message", WorkflowInputParameterKind.Text, true, "", "$.request.message",
                    "Meeting", WorkflowInputParameterOptionSource.None, null, null, "")
            ]
        };
        var cut = Render(context, definition, new((_, _) => throw new InvalidOperationException(), Valid));
        var canvas = cut.FindComponent<CanvasWorkbench>().Instance;
        var action = canvas.Surface.Chrome.QuickCreateActions.Single(item =>
            item.ActionId == WorkflowCanvasDefinitionMapper.BuildCreateActionId(WorkflowNodeKind.LlmCall));
        await cut.InvokeAsync(() => canvas.StateChanged.InvokeAsync("""{"zoom":1.5,"panX":40,"panY":10}"""));
        await cut.InvokeAsync(() => canvas.CreateActionInvoked.InvokeAsync(new(
            action.ActionId, "start", 360, 100, "start", "", "", "", "child", action.CreateMode, "", null)));

        var floating = cut.FindComponent<CanvasFloatingWindow>();
        Assert.Equal(580d, floating.Instance.State.Left + floating.Instance.State.Width / 2);
        Assert.Equal(184d, floating.Instance.State.Top);
        Assert.Equal("$.request.message", cut.FindComponent<WorkflowCallWizard>().Instance.InitialDecisionPath);
        Assert.Empty(cut.FindComponents<Steps>());

        await cut.InvokeAsync(() => canvas.StateChanged.InvokeAsync("""{"zoom":1,"panX":100,"panY":50}"""));
        Assert.Equal(460d, floating.Instance.State.Left + floating.Instance.State.Width / 2);
        Assert.Equal(174d, floating.Instance.State.Top);
        await cut.Find("[data-testid=workflow-wizard-cancel]").ClickAsync();
        Assert.Empty(cut.FindComponents<WorkflowCallWizard>());

        await cut.InvokeAsync(() => canvas.CreateActionInvoked.InvokeAsync(new(
            action.ActionId, null, -10, 0, null, "", "", "", "canvas", action.CreateMode, "", null)));
        var next = cut.FindComponent<CanvasFloatingWindow>().Instance;
        Assert.True(next.State.Left > 0 && next.State.Left < 90);
        Assert.Equal(74d, next.State.Top);
        Assert.Equal("$.prompt", cut.FindComponent<WorkflowCallWizard>().Instance.InitialDecisionPath);
    }

    [Fact]
    public async Task Every_creatable_kind_opens_setup_from_both_canvas_menus_and_end_cannot_append() {
        await using var context = CreateContext();
        var cut = Render(context, Definition(), new((_, _) => throw new InvalidOperationException(), Valid));
        var surface = cut.FindComponent<CanvasWorkbench>().Instance.Surface;
        var start = surface.Nodes.Single(node => node.Id == "start");
        var end = surface.Nodes.Single(node => node.Id == "end");
        var after = Assert.Single(start.ContextActions, action => action.ActionId == WorkflowCanvasDefinitionMapper.AddAfterActionId);
        Assert.DoesNotContain(end.ContextActions, action => action.ActionId == WorkflowCanvasDefinitionMapper.AddAfterActionId);
        foreach (var kind in WorkflowCanvasDefinitionMapper.CreatableNodeKinds) {
            var id = WorkflowCanvasDefinitionMapper.BuildCreateActionId(kind);
            var plus = Assert.Single(surface.Chrome.QuickCreateActions, item => item.ActionId == id);
            var child = Assert.Single(after.Children, item => item.ActionId == id);
            Assert.Equal(plus.CreateMode, child.CreateMode);
            Assert.NotEqual("command", plus.CreateMode);
            Assert.NotEmpty(plus.CreateMode);
            Assert.Empty(child.InputFields);
        }
    }

    [Fact]
    public async Task Choosing_a_route_splices_only_that_connection_and_preserves_custom_ports_and_legacy_predicate() {
        await using var context = CreateContext();
        var draft = WorkflowCanvasDefinitionMapper.CreateDraft([]);
        var untouched = Assert.Single(draft.Edges);
        var reviewer = WorkflowCanvasDefinitionMapper.CreateNode(WorkflowNodeKind.HumanInput, draft.Nodes, [], 480, 220);
        draft.Nodes.Insert(1, reviewer);
        var selected = new WorkflowCanvasEdgeDraft(new("review"), draft.StartNodeId, reviewer.Id) {
            SourcePortId = new("approved-output"), TargetPortId = new("review-input"),
            Kind = WorkflowEdgeKind.Conditional, ConditionExpression = "approved == true",
            Routing = WorkflowEdgeRouting.Always with { RoutingLanguage = WorkflowRoutingLanguages.LegacyConditionExpression }
        };
        draft.Edges.Add(selected);
        WorkflowDefinition? validated = null;
        var cut = Render(context, WorkflowCanvasDefinitionMapper.ToDefinition(draft),
            new((_, _) => throw new InvalidOperationException(), (definition, token) => {
                validated = definition;
                return Valid(definition, token);
            }));
        var canvas = cut.FindComponent<CanvasWorkbench>().Instance;
        var action = canvas.Surface.Chrome.QuickCreateActions.Single(item =>
            item.ActionId == WorkflowCanvasDefinitionMapper.BuildCreateActionId(WorkflowNodeKind.StrictLogic));
        Task OpenAsync() => cut.InvokeAsync(() => canvas.CreateActionInvoked.InvokeAsync(new(
            action.ActionId, "start", 0, 0, "start", "", "", "", "child", action.CreateMode, "", null)));
        await OpenAsync();
        Assert.True(cut.Find("[data-testid=workflow-insert-continue]").HasAttribute("disabled"));
        await cut.Find("[data-testid=workflow-insert-cancel]").ClickAsync();
        Assert.Equal(3, canvas.Surface.Nodes.Count);
        await OpenAsync();
        await cut.Find("[data-testid=workflow-insert-route]").ChangeAsync(new() { Value = selected.Id.Value });
        await cut.Find("[data-testid=workflow-insert-continue]").ClickAsync();
        await cut.Find("[data-testid=workflow-canvas-validate]").ClickAsync();
        var graph = Assert.IsType<WorkflowDefinition>(validated).Graph;
        var inserted = Assert.Single(graph.Nodes, node => node.Kind == WorkflowNodeKind.StrictLogic);
        Assert.Equal(3, graph.Edges.Count);
        Assert.Equal(untouched.TargetNodeId, graph.Edges.Single(edge => edge.Id == untouched.Id).TargetNodeId);
        var before = graph.Edges.Single(edge => edge.Id == selected.Id);
        Assert.Equal(selected.SourcePortId, before.SourcePortId);
        Assert.Equal(selected.ConditionExpression, before.ConditionExpression);
        Assert.Equal(selected.Routing.RoutingLanguage, before.Routing.RoutingLanguage);
        Assert.Equal(inserted.Id, before.TargetNodeId);
        var after = graph.Edges.Single(edge => edge.SourceNodeId == inserted.Id);
        Assert.Equal(selected.TargetPortId, after.TargetPortId);
        Assert.Equal(reviewer.Id, after.TargetNodeId);
        Assert.Equal(WorkflowEdgeKind.Direct, after.Kind);
    }

    internal static BunitContext CreateContext() {
        var context = new BunitContext();
        context.Services.AddLogging();
        context.Services.AddCanDoItAllBaseLib();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        return context;
    }

    private sealed class ObservedInputs(IReadOnlyList<WorkflowInputParameterDescriptor> values) : IReadOnlyList<WorkflowInputParameterDescriptor> {
        public int Enumerations { get; private set; }
        public int Count => values.Count;
        public WorkflowInputParameterDescriptor this[int index] => values[index];

        public IEnumerator<WorkflowInputParameterDescriptor> GetEnumerator() {
            Enumerations++;
            return values.GetEnumerator();
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    internal static IRenderedComponent<WorkflowCanvasSurface> Render(BunitContext context, WorkflowDefinition? definition,
        WorkflowDocumentOperations operations, Action? accepted = null, WorkflowPreviewOperations? preview = null)
        => context.Render<WorkflowCanvasSurface>(p => p.Add(x => x.Definition, definition)
            .Add(x => x.DocumentOperations, operations)
            .Add(x => x.BindPrompt, (_, _) => Task.FromResult<WorkflowPromptBindingOutcome>(new WorkflowPromptBindingOutcome.Rejected("Not used")))
            .Add(x => x.PreviewOperations, preview ?? new(_ => WorkflowPreviewRequirements.Empty,
                _ => Task.FromResult<IReadOnlyList<WorkflowPreviewProject>>([]),
                (_, _, _) => Task.FromResult<WorkflowPreviewOutcome>(new WorkflowPreviewOutcome.Rejected("Not used"))))
            .Add(x => x.DefinitionSaved, _ => accepted?.Invoke()));

    internal static Task<WorkflowValidationResult> Valid(WorkflowDefinition _, CancellationToken token)
        => Task.FromResult(WorkflowValidationResult.Success);

    internal static WorkflowDefinition Definition()
        => WorkflowCanvasDefinitionMapper.ToDefinition(WorkflowCanvasDefinitionMapper.CreateDraft([]));

    internal static WorkflowDefinition Accept(WorkflowDefinition original, WorkflowDefinitionSaveRequest request)
        => original with { VersionId = WorkflowVersionId.New(), Name = request.Name, Description = request.Description,
            Graph = request.Graph, RuntimePolicy = request.RuntimePolicy, UpdatedAtUtc = DateTimeOffset.UtcNow };
}
