using System.Text.Json;
using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Llm.Abstractions;
using CanDoItAll.SharedKernel;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Modules.AgentFramework;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.Web.Collaboration;

namespace CanDoItAll.Tests.Components.Shell;

public sealed class SharedChatActionsTests {
    [Fact]
    public void A_single_milestone_time_is_an_instant_and_does_not_add_the_phase_default() {
        var start = new DateTimeOffset(2026, 12, 21, 16, 0, 0, TimeSpan.Zero);
        var input = new ProjectStructureNodeCreateInput(ProjectObjectType.Milestone, "Handover", "", "", null, StartUtc: start);
        var point = ProjectAgentInput.WithMilestoneTime(input);
        Assert.Equal(start, point.EndUtc);
        Assert.Equal(0, point.DurationSeconds);
        Assert.Equal(point, ProjectAgentInput.WithMilestoneTime(input with { DurationSeconds = 0 }));
        Assert.Equal(point, ProjectAgentInput.WithMilestoneTime(input with { EndUtc = start }));
        var window = input with { EndUtc = start.AddHours(2) };
        Assert.Same(window, ProjectAgentInput.WithMilestoneTime(window));
        var phase = input with { ObjectType = ProjectObjectType.Phase };
        Assert.Same(phase, ProjectAgentInput.WithMilestoneTime(phase));
        var undated = input with { StartUtc = null };
        Assert.Same(undated, ProjectAgentInput.WithMilestoneTime(undated));
    }

    [Fact]
    public void Copy_requires_one_unambiguous_upload_from_the_current_turn() {
        var plan = new LlmAttachment("plan.txt", "text/plain", new byte[] { 1 });
        var other = new LlmAttachment("novy-plan.txt", "text/plain", new byte[] { 2 });
        Assert.Same(plan, SharedChatActions.SelectUpload([plan], null, "Ulož přílohu."));
        Assert.Null(SharedChatActions.SelectUpload([], "plan.txt", "Ulož plan.txt."));
        Assert.Null(SharedChatActions.SelectUpload([plan], "other.txt", "Ulož other.txt."));
        Assert.Null(SharedChatActions.SelectUpload([plan, other], null, "Ulož přílohu."));
        Assert.Null(SharedChatActions.SelectUpload([plan, other], plan.Name, "Ulož novy-plan.txt."));
        Assert.Null(SharedChatActions.SelectUpload([plan, other], plan.Name, "Ulož plan.txt a novy-plan.txt."));
        Assert.Null(SharedChatActions.SelectUpload([plan, plan], plan.Name, "Ulož plan.txt."));
        Assert.Same(other, SharedChatActions.SelectUpload([plan, other], other.Name, "Ulož „NOVY-plan.txt“."));
        Assert.Same(plan, SharedChatActions.SelectUpload([plan, other], plan.Name, "Ulož plan.txt."));
    }

    [Theory]
    [InlineData(ProjectObjectType.Note)]
    [InlineData(ProjectObjectType.Decision)]
    [InlineData(ProjectObjectType.TestPlan)]
    [InlineData(ProjectObjectType.TestEvidence)]
    [InlineData(ProjectObjectType.Phase)]
    [InlineData(ProjectObjectType.Milestone)]
    [InlineData(ProjectObjectType.ProjectBlock)]
    public void A_short_title_can_come_from_the_first_line_of_a_description(ProjectObjectType kind) {
        Assert.Equal("Nářadí", ProjectAgentInput.TitleFromNotes(kind, "  Nářadí \r\nKladivo a pila"));
        Assert.Null(ProjectAgentInput.TitleFromNotes(kind, "  "));
        var first = new string('x', 79);
        Assert.Equal(first, ProjectAgentInput.TitleFromNotes(kind, first + "🧰"));
        Assert.Null(ProjectAgentInput.TitleFromNotes(ProjectObjectType.File, "not a file"));
    }

    [Fact]
    public void Reader_ceiling_precedes_the_agent_and_does_not_diagnose_a_missing_tool() {
        var features = ProjectWorkspaceAccess.Ceiling(ProjectMemberRole.Reader);
        var reason = SharedProjectEdits.Check(features, new() { CanRead = true, CanWrite = true }, true, true);
        Assert.Equal(ProjectEditBlock.UserStructure, reason);
        var message = SharedChatActions.Explain(reason, true);
        Assert.Contains("Nemáte oprávnění", message);
        Assert.Contains("správce", message);
        Assert.DoesNotContain("nástroj", message);
    }

    [Theory]
    [InlineData(true, true, false, false, ProjectEditBlock.None)]
    [InlineData(false, true, false, true, ProjectEditBlock.None)]
    [InlineData(false, false, true, true, ProjectEditBlock.AgentTasks)]
    [InlineData(false, true, false, false, ProjectEditBlock.AgentStructure)]
    [InlineData(false, false, true, false, ProjectEditBlock.None)]
    public void General_and_granular_writes_are_distinct(bool general, bool task, bool node, bool editingTasks, ProjectEditBlock expected) {
        Assert.Equal(expected, SharedProjectEdits.Check(ProjectWorkspaceAccess.All,
            new() { CanRead = true, CanWrite = general, CanWriteTasks = task, CanWriteNonTaskStructure = node }, editingTasks, editingTasks));
    }

    [Fact]
    public void Schedule_edits_require_an_additional_grant_even_for_a_general_writer() {
        var writer = new AgentProjectStructureAccessSettings { CanRead = true, CanWrite = true };
        var features = ProjectWorkspaceFeatures.EditStructure | ProjectWorkspaceFeatures.Gantt;
        Assert.Equal(ProjectEditBlock.UserGantt, SharedProjectEdits.Check(ProjectWorkspaceFeatures.EditStructure, writer, true, true));
        Assert.Equal(ProjectEditBlock.UserSchedule, SharedProjectEdits.Check(features, writer, true, true));
        Assert.Equal(ProjectEditBlock.None, SharedProjectEdits.Check(features, writer, true, false));
        Assert.Equal(ProjectEditBlock.None, SharedProjectEdits.Check(features, writer, false, false));
        Assert.Equal(ProjectEditBlock.UserSchedule, SharedProjectEdits.Check(features, writer, false, true));
    }

    [Fact]
    public void Module_rights_and_unsupported_operations_have_distinct_messages() {
        foreach (var action in new[] { SharedActionKind.CapabilityChange, SharedActionKind.AgentTemplate, SharedActionKind.CrmChange, SharedActionKind.EditWorkflow, SharedActionKind.EditProcess }) {
            var scope = SharedChatActions.ScopeFor(action);
            Assert.Contains("Nemáte oprávnění", SharedChatActions.ExplainModule(action, [], true));
            Assert.Contains("nepodporuje", SharedChatActions.ExplainModule(action, [scope], true));
            Assert.DoesNotContain("administrator", SharedChatActions.ExplainModule(action, [scope], false));
        }
    }

    [Fact]
    public void Preview_keeps_literal_markdown_inside_the_review() {
        const string changes = "Keep `values`\n```\n**text**";
        Assert.Equal($"Review\n\n````\nPlan\n{changes}\n````", SharedChatActions.Preview("Review", "Plan", changes));
    }

    [Fact]
    public void Model_cannot_address_a_project_by_id_or_name_an_arbitrary_command() {
        const string proposal = """
            {"action":"ProjectEdit","language":"cs","answer":"","edits":[
            {"kind":"AddTask","row":null,"after":4,"title":"Příprava","notes":null,"startUtc":null,"minutes":480,"progress":null},
            {"kind":"AddTask","row":null,"after":-1,"title":"Revize","notes":null,"startUtc":null,"minutes":480,"progress":null}],
            "name":null,"input":null,"instructionsText":null}
            """;
        var request = SharedActionRequest.Parse(proposal);
        Assert.Equal(-1, request.Edits[1].After);
        Assert.Throws<JsonException>(() => SharedActionRequest.Parse(proposal.Replace("\"name\":", "\"projectId\":42,\"name\":")));
        Assert.Throws<JsonException>(() => SharedActionRequest.Parse(proposal.Replace("\"row\":null", "\"row\":1,\"row\":null")));
        Assert.Throws<JsonException>(() => SharedActionRequest.Parse(proposal.Replace("AddTask", "All")));
        Assert.Throws<JsonException>(() => SharedActionRequest.Parse(proposal.Replace("\"ProjectEdit\"", "1")));
        Assert.Throws<JsonException>(() => SharedActionRequest.Parse(proposal.Replace("\"ProjectEdit\"", "\"Answer\"")));
    }

    private static AgentDefinition Reviewer() {
        var now = DateTimeOffset.UtcNow;
        return new(Guid.NewGuid(), "Reviewer", "", "", "", AgentLifecycleStatus.Active, null, "test",
            default, default, 0, false, false, "{}", false, "", AgentPermissionsPolicy.Default, [], [], now, now);
    }

    [Fact]
    public void Typed_commands_cannot_smuggle_an_unrelated_rename_or_credential() {
        const string request = """
            {"action":"RenameProcessStep","language":"en","answer":"","name":"Intake","input":null,"instructionsText":null,
             "edits":[],"rename":{"step":"Prepare","newTitle":"Prepare documents"}}
            """;
        Assert.Equal("Prepare documents", SharedActionRequest.Parse(request).Rename?.NewTitle);
        Assert.Throws<JsonException>(() => SharedActionRequest.Parse(request.Replace("RenameProcessStep", "RunProcess")));
        Assert.Throws<JsonException>(() => SharedActionRequest.Parse(request.Replace("\"step\":", "\"secret\":1,\"step\":")));
    }

    [Fact]
    public void Template_is_a_private_draft_with_no_executable_authority() {
        var draft = SharedAgentAutomation.NewTemplate("Review", "Check prices");
        Assert.True(draft.IsTemplate);
        Assert.False(draft.SharedTemplate);
        Assert.Equal(AgentLifecycleStatus.Draft, draft.Status);
        Assert.False(draft.ApiAvailable);
        Assert.False(draft.Permissions.CanUseTools);
        Assert.False(draft.Permissions.CanScheduleWork);
        Assert.True(draft.Permissions.RequiresApprovalForExternalCalls);
        Assert.NotNull(draft.Permissions.AllowedSecrets);
        Assert.Empty(draft.Permissions.AllowedSecrets);
    }

    [Fact]
    public void Reviewed_chain_preserves_order_and_validates_as_a_native_workflow() {
        var draft = new SharedTextWorkflow("Estimate", "", [new("Extract", "Read"), new("Total", "Add"), new("Check", "Compare")]);
        var steps = draft.CreateComponents(Reviewer(), DateTimeOffset.UtcNow);
        Assert.NotNull(steps);
        var definition = RemoteWorkflowCatalog.CreateReviewDefinition(draft.Name, steps);
        Assert.True(new WorkflowDefinitionValidator().Validate(definition, steps).Succeeded);
        var graph = definition.Graph;
        Assert.Equal(new[] { "Extract", "Total", "Check" }, graph.Nodes.Where(node => node.Kind == WorkflowNodeKind.LlmCall).Select(node => node.Name));
        Assert.Equal(graph.Nodes.SkipLast(1).Select(node => node.Id), graph.Edges.Select(edge => edge.SourceNodeId));
        Assert.Equal(graph.Nodes.Skip(1).Select(node => node.Id), graph.Edges.Select(edge => edge.TargetNodeId));
    }

    [Fact]
    public void Legacy_single_step_is_supported_and_ambiguous_sequences_are_rejected() {
        var draft = new SharedTextWorkflow("Review", "Check totals");
        var agent = Reviewer();
        var now = agent.UpdatedAtUtc;
        Assert.Single(draft.CreateComponents(agent, now)!);
        var duplicate = draft with { Instructions = "", Steps = [new("Read", "A"), new(" Read ", "B")] };
        Assert.Null(duplicate.CreateComponents(agent, now));
        Assert.Null((draft with { Steps = [new("Read", "A"), new("Write", "B")] }).CreateComponents(agent, now));
        Assert.Null((duplicate with { Steps = [] }).CreateComponents(agent, now));
        Assert.Null((duplicate with { Steps = [new("Read", "A"), new("Test", new string('b', 4001))] }).CreateComponents(agent, now));
    }

    [Fact]
    public async Task Test_forwards_each_result_and_totals_usage_across_steps() {
        var chain = new SharedTextWorkflow("Estimate", "", [new("Read", "A"), new("Check", "B")]);
        var steps = chain.CreateComponents(Reviewer(), DateTimeOffset.UtcNow)!;
        var receipt = await SharedTextWorkflow.TryStepsAsync(steps, "value", false, _ => ValueTask.CompletedTask,
            (instruction, input, _) => Task.FromResult(new SharedModelReply(input + instruction, new(3, 0.25m))), CancellationToken.None);
        Assert.True(receipt.Succeeded);
        Assert.Contains("valueAB", receipt.Message);
        Assert.Equal(new SharedTurnUsage(6, 0.5m), receipt.Usage);
        var proof = Assert.IsType<SharedWorkflowTestReceipt>(receipt.WorkflowTest);
        Assert.Equal(receipt.Usage, proof.Usage);
        Assert.Equal(2, proof.CompletedSteps);
        Assert.Contains("USD 0.50", receipt.Message);
        var turn = new SharedAssistantTurn("test", receipt.Message) { WorkflowTest = proof };
        var stored = System.Text.Json.JsonSerializer.Serialize(turn);
        Assert.Equal(proof, System.Text.Json.JsonSerializer.Deserialize<SharedAssistantTurn>(stored)!.WorkflowTest);
        Assert.Null(System.Text.Json.JsonSerializer.Deserialize<SharedAssistantTurn>("""{"Question":"before","Answer":"yes"}""")!.WorkflowTest);
    }

    [Fact]
    public async Task Failed_test_separates_completed_steps_and_unknown_price_from_free_calls() {
        var chain = new SharedTextWorkflow("Estimate", "", [new("Read", "A"), new("Check", "B")]);
        var steps = chain.CreateComponents(Reviewer(), DateTimeOffset.UtcNow)!;
        var receipt = await SharedTextWorkflow.TryStepsAsync(steps, "value", true, _ => ValueTask.CompletedTask,
            (instruction, input, _) => instruction == "A" ? Task.FromResult(new SharedModelReply(input, new(6, null)))
                : throw new SharedProjectAssistant.PromptRejectedException("Rejected"), CancellationToken.None);
        Assert.False(receipt.Succeeded);
        Assert.Contains("1/2", receipt.Message);
        Assert.Contains("cena nezjištěna", receipt.Message);
        Assert.Equal(new SharedTurnUsage(6, null), receipt.WorkflowTest!.Usage);
    }

    [Fact]
    public async Task Losing_access_during_a_test_prevents_the_next_model_call() {
        var chain = new SharedTextWorkflow("Estimate", "", [new("Read", "A"), new("Check", "B")]);
        var steps = chain.CreateComponents(Reviewer(), DateTimeOffset.UtcNow)!;
        var calls = 0;
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => SharedTextWorkflow.TryStepsAsync(steps, "value", false,
            _ => calls == 0 ? ValueTask.CompletedTask : throw new UnauthorizedAccessException(),
            (_, input, _) => {
                calls++;
                return Task.FromResult(new SharedModelReply(input, new(3, 0.25m)));
            }, CancellationToken.None));
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task Approval_is_single_use_and_bound_to_agent_version_and_thread() {
        var agent = Reviewer();
        var now = agent.UpdatedAtUtc;
        var thread = Guid.NewGuid();
        var effects = 0;
        var review = new SharedChatReview(thread, agent, true, _ => {
            effects++;
            return Task.FromResult(new SharedActionReceipt("Saved"));
        });
        await Assert.ThrowsAsync<ProjectEditRefusedException>(() => review.ApplyAsync(Guid.NewGuid(), agent, CancellationToken.None));
        await Assert.ThrowsAsync<ProjectEditRefusedException>(() => review.ApplyAsync(thread, agent with { UpdatedAtUtc = now.AddMinutes(1) }, CancellationToken.None));
        Assert.Equal(0, effects);
        Assert.Equal("Saved", (await review.ApplyAsync(thread, agent, CancellationToken.None)).Message);
        await Assert.ThrowsAsync<ProjectEditRefusedException>(() => review.ApplyAsync(thread, agent, CancellationToken.None));
        Assert.Equal(1, effects);
    }
}
