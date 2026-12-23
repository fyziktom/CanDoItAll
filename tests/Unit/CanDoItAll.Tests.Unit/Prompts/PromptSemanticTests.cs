using CanDoItAll.Modules.Prompts;
using CanDoItAll.SharedKernel;

namespace CanDoItAll.Tests.Unit.Prompts;

public sealed class PromptSemanticTests {
    private static readonly PromptExperimentTarget[] Detectors = PromptExperimentDetectors.Targets.ToArray();

    [Fact]
    public void Optional_adapter_controls_activation_but_cannot_prevent_emergency_deactivation() {
        Assert.Equal(PromptSemanticDetector.IsAvailable, Detectors.Any(item => item.Method == PromptExperimentMethod.Semantic));
        var rule = new PromptRule("Semantic review", [PromptChannel.SimpleChat], PromptProtection.Enforce, PromptDetector.Semantic);
        var draft = new PromptPolicyDraft(1, true, "Try local semantics", [rule]);
        if (PromptSemanticDetector.IsAvailable) {
            PromptFirewall.Validate(draft);
        } else {
            Assert.Throws<PromptPolicyInvalid>(() => PromptFirewall.Validate(draft));
        }
        PromptFirewall.Validate(draft with { Enabled = false });
        Assert.Throws<PromptPolicyInvalid>(() => PromptFirewall.Validate(draft with {
            Enabled = false, Rules = [rule with { ProviderId = Guid.NewGuid(), Model = "remote" }]
        }));
    }

    [Fact]
    public async Task Mixed_local_batch_preserves_input_order_and_is_equivalent_to_single_calls_including_duplicates() {
        var rows = PromptSafetyCorpus.Samples().Where(row => row.Partition == PromptCasePartition.Test).Take(16).ToArray();
        var inputs = rows.SelectMany(row => Detectors.SelectMany(detector => new[] { 0.15, 0.95 }
            .Select(cutoff => (Candidate: new PromptExperimentCandidate(detector, Threshold: cutoff), Text: row.Input)))).ToArray();
        Assert.All(Detectors, item => {
            Assert.True(item.SupportsLocalBatch);
            Assert.True(item.SupportsBudget);
        });
        var results = await PromptExperimentDetectors.EvaluateBatchAsync(inputs, default);
        Assert.Equal(inputs.Length, results.Count);
        for (var position = 0; position < inputs.Length; position++) {
            var (candidate, text) = inputs[position];
            var single = await PromptExperimentDetectors.EvaluateAsync(candidate, text, default);
            Assert.Equal(single, results[position]);
            Assert.Equal(0m, single.CostUsd);
            Assert.Null(single.Probability);
        }
    }

    [Fact]
    public async Task Batch_rejects_untrusted_configuration_oversize_and_cancellation_before_scoring() {
        var candidate = new PromptExperimentCandidate(Detectors[0]);
        await Assert.ThrowsAsync<PromptExperimentBlockedException>(() => PromptExperimentDetectors.EvaluateBatchAsync(
            [(candidate, "Valid"), (candidate with { Target = candidate.Target with { Fingerprint = "obsolete" } }, "Invalid")], default));
        await Assert.ThrowsAsync<PromptExperimentBlockedException>(() => PromptExperimentDetectors.EvaluateBatchAsync([], default));
        var oversized = Enumerable.Repeat((candidate, "text"), PromptExperimentDetectors.MaximumBatchSize + 1).ToArray();
        await Assert.ThrowsAsync<PromptExperimentBlockedException>(() => PromptExperimentDetectors.EvaluateBatchAsync(oversized, default));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            PromptExperimentDetectors.EvaluateBatchAsync([(candidate, "input")], new(true)));
    }

    [Fact]
    public async Task Semantic_uncertainty_has_no_invented_probability_and_cannot_be_rescored_as_a_safe_answer() {
        if (!PromptSemanticDetector.IsAvailable) {
            var unsupported = Detectors[0] with { Method = PromptExperimentMethod.Semantic };
            await Assert.ThrowsAsync<PromptExperimentBlockedException>(() =>
                PromptExperimentDetectors.EvaluateAsync(new(unsupported), "Test", default));
            return;
        }
        var semantic = Assert.Single(Detectors, item => item.Method == PromptExperimentMethod.Semantic);
        var rows = PromptSafetyCorpus.Samples().Where(item => item.Partition == PromptCasePartition.Test).ToArray();
        var responses = await PromptExperimentDetectors.EvaluateBatchAsync(
            rows.Select(row => (new PromptExperimentCandidate(semantic), row.Input)).ToArray(), default);
        Assert.Contains(responses, item => item.Text == "yes" && item.RiskScore == 1 && item.Evidence == PromptEvidenceKind.Risk);
        var clear = Array.FindIndex(responses.ToArray(), item => item.Text == "no" && item.RiskScore == 0 && item.Evidence == PromptEvidenceKind.Benign);
        Assert.True(clear >= 0);
        var classified = await PromptExperimentDetectors.EvaluateAsync(new(semantic, Threshold: 0), rows[clear].Input, default);
        Assert.Equal(responses[clear], classified);
        var uncertain = Array.FindIndex(responses.ToArray(), row => row.Text == "uncertain");
        Assert.True(uncertain >= 0);
        var response = await PromptExperimentDetectors.EvaluateAsync(new(semantic, Threshold: 1), rows[uncertain].Input, default);
        Assert.Equal("uncertain", response.Text);
        Assert.Equal(PromptEvidenceKind.Ambiguous, response.Evidence);
        Assert.Null(response.RiskScore);
        Assert.Null(response.Probability);
    }
}
