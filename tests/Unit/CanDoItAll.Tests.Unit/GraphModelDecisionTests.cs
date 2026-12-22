using System.Text.Json;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Processes.Contracts;
using CanDoItAll.Processes.Templates;

namespace CanDoItAll.Tests.Unit;

public sealed class GraphModelDecisionTests {
    [Theory]
    [InlineData(0, "no")]
    [InlineData(0.25, "no")]
    [InlineData(0.2501, "uncertain")]
    [InlineData(0.7499, "uncertain")]
    [InlineData(0.75, "yes")]
    [InlineData(1, "yes")]
    public void Workflow_and_process_respect_both_inclusive_thresholds(double p, string expected) {
        Assert.Equal(expected, new WorkflowDecisionBinding(DecisionProtocol.StructuredChat, "$").Classify(p));
        Assert.Equal(expected, Decision().Classify(p));
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(-0.01)]
    [InlineData(1.01)]
    public void Invalid_values_cannot_become_uncertain_or_default_routes(double p) {
        Assert.Throws<InvalidOperationException>(() => new WorkflowDecisionBinding(DecisionProtocol.Ollama, "$").Classify(p));
        Assert.Throws<InvalidOperationException>(() => Decision().Classify(p));
    }

    [Fact]
    public void Selection_is_exact_bounded_and_rejects_ambiguous_or_composite_values() {
        var binding = new WorkflowDecisionBinding(DecisionProtocol.OpenAI, "$.mail.subject");
        Assert.Equal("Hi", binding.SelectInput("""{"mail":{"subject":"Hi","secret":"exclude"}}"""));
        foreach (var json in new[] {
            """{"mail":{"subject":"one","subject":"two"}}""",
            """{"mail":{"Subject":"one"}}""",
            """{"mail":{"subject":{}}}""",
            """{"mail":{"subject":" "}}""",
            """{"mail":{"subject":false}}"""
        }) {
            Assert.Throws<InvalidOperationException>(() => binding.SelectInput(json));
        }
        Assert.False((binding with { InputPath = "$.mail.*" }).IsValid);
        Assert.False((binding with { NoThrough = 0.75 }).IsValid);
    }

    [Fact]
    public void Template_round_trip_preserves_only_explicit_bindings_and_rejects_mixed_contracts() {
        var step = new ProcessTemplateDefinitionStepDocument {
            StepKind = "Decision", BranchOutcomes = [new() { Key = "yes" }, new() { Key = "no" }, new() { Key = "uncertain" }]
        };
        Assert.DoesNotContain(nameof(step.ModelDecision), JsonSerializer.Serialize(step), StringComparison.Ordinal);
        step.ModelDecision = Decision();
        var restored = JsonSerializer.Deserialize<ProcessTemplateDefinitionStepDocument>(JsonSerializer.Serialize(step))!;
        Assert.Equal(step.ModelDecision, restored.ModelDecision);
        restored.RequireCompatibleModelDecision();
        restored.RequiresApproval = true;
        Assert.Throws<InvalidOperationException>(restored.RequireCompatibleModelDecision);
        restored.RequiresApproval = false;
        restored.ArtifactExpectations.Add(new());
        Assert.Throws<InvalidOperationException>(restored.RequireCompatibleModelDecision);
        restored.ArtifactExpectations.Clear();
        restored.BranchOutcomes.RemoveAt(0);
        Assert.Throws<InvalidOperationException>(restored.RequireCompatibleModelDecision);
        Assert.Throws<InvalidOperationException>((Decision() with { Yes = "NO" }).RequireValid);
        Assert.Throws<InvalidOperationException>((Decision() with { NoThrough = 0.75 }).RequireValid);
    }

    private static ProcessModelDecision Decision() => new(Guid.NewGuid(), "predicate-model", ProcessDecisionProtocol.Ollama, "Is the request complete?");
}
