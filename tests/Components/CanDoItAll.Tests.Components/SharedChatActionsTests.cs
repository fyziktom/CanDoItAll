using System.Text.Json;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.Web.Collaboration;

namespace CanDoItAll.Tests.Components.Shell;

public sealed class SharedChatActionsTests {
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
    }

    [Fact]
    public void Module_rights_and_unsupported_operations_have_distinct_messages() {
        foreach (var action in new[] { SharedActionKind.AgentTemplate, SharedActionKind.CrmChange, SharedActionKind.EditWorkflow, SharedActionKind.EditProcess }) {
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

    [Fact]
    public async Task Approval_is_single_use_and_bound_to_agent_version_and_thread() {
        var now = DateTimeOffset.UtcNow;
        var agent = new AgentDefinition(Guid.NewGuid(), "Reviewer", "", "", "", AgentLifecycleStatus.Active, null, "test",
            default, default, 0, false, false, "{}", false, "", AgentPermissionsPolicy.Default, [], [], now, now);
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
