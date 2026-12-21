namespace CanDoItAll.Modules.Prompts;

public static class PromptExperimentDetectors {
    private static readonly Lazy<PromptRiskModel> Classifier = new(() =>
        PromptRiskModel.Train(PromptSafetyCorpus.Samples().ToArray(), CancellationToken.None));

    public static IReadOnlyList<PromptExperimentTarget> Targets { get; } = Array.AsReadOnly(
        Enum.GetValues<PromptExperimentMethod>().Where(method => method.IsDetector())
            .Select(method => new PromptExperimentTarget(Guid.Empty, "Built-in", PromptSafetyCorpus.Version, method,
                $"{PromptSafetyCorpus.Version}/{method}/1", Images: false, MaximumTextLength: PromptTestSuiteLimits.MaximumInputLength))
            .ToArray());

    public static PromptExperimentResponse Evaluate(PromptExperimentCandidate candidate, string text) {
        if (!Targets.Contains(candidate.Target) || !string.IsNullOrEmpty(candidate.Instruction) ||
            !double.IsFinite(candidate.Threshold) || candidate.Threshold is < 0 or > 1 ||
            string.IsNullOrWhiteSpace(text) || text.Length > candidate.Target.MaximumTextLength) {
            throw new PromptExperimentBlockedException();
        }
        var risk = candidate.Target.Method switch {
            PromptExperimentMethod.Pattern => PromptRiskModel.Pattern(text),
            PromptExperimentMethod.Similarity => PromptRiskModel.Similarity(text),
            PromptExperimentMethod.Classifier => Classifier.Value.Predict(text),
            _ => throw new PromptExperimentBlockedException()
        };
        return new(PromptExperimentScoring.Label(risk, candidate.Threshold), CostUsd: 0m, RiskScore: risk);
    }
}
