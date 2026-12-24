namespace CanDoItAll.Modules.Prompts;

public static class PromptExperimentDetectors {
    public const int MaximumBatchSize = 128;

    public static IReadOnlyList<PromptExperimentTarget> Targets { get; } = Array.AsReadOnly(
        Enum.GetValues<PromptExperimentMethod>().Where(method => method.IsDetector() &&
            (method != PromptExperimentMethod.Semantic || PromptSemanticDetector.IsAvailable))
            .Select(method => new PromptExperimentTarget(Guid.Empty, "Built-in", PromptSafetyCorpus.Version, method,
                $"{PromptSafetyCorpus.Version}/{method}/{PromptRiskModel.CurrentVersion}", Images: false, MaximumTextLength: PromptTestSuiteLimits.MaximumInputLength,
                SupportsLocalBatch: true, SupportsBudget: true))
            .ToArray());

    public static Task<PromptExperimentResponse> EvaluateAsync(PromptExperimentCandidate candidate, string text, CancellationToken token) {
        Validate(candidate, text);
        return Task.Run(async () => {
            var risk = await RiskAsync(candidate.Target.Method, text, token);
            token.ThrowIfCancellationRequested();
            return Response(candidate, risk);
        }, token);
    }

    public static async Task<IReadOnlyList<PromptExperimentResponse>> EvaluateBatchAsync(
        IReadOnlyList<(PromptExperimentCandidate Candidate, string Text)> inputs, CancellationToken token) {
        token.ThrowIfCancellationRequested();
        if (inputs.Count is < 1 or > MaximumBatchSize) {
            throw new PromptExperimentBlockedException();
        }
        var batch = inputs.ToArray();
        foreach (var (candidate, text) in batch) {
            Validate(candidate, text);
        }
        return await Task.Run(async () => {
            var responses = new PromptExperimentResponse[batch.Length];
            var methods = Enumerable.Range(0, batch.Length).GroupBy(index => batch[index].Candidate.Target.Method);
            foreach (var method in methods) {
                token.ThrowIfCancellationRequested();
                var groups = method.GroupBy(index => batch[index].Text, StringComparer.Ordinal).ToArray();
                var texts = groups.Select(group => group.Key).ToArray();
                var similarities = method.Key == PromptExperimentMethod.Similarity
                    ? PromptRiskModel.SimilarityBatch(texts, token)
                    : null;
                for (var row = 0; row < texts.Length; row++) {
                    token.ThrowIfCancellationRequested();
                    var risk = similarities is null ? await RiskAsync(method.Key, texts[row], token) : similarities[row];
                    foreach (var index in groups[row]) {
                        responses[index] = Response(batch[index].Candidate, risk);
                    }
                }
            }
            token.ThrowIfCancellationRequested();
            return responses;
        }, token);
    }

    private static void Validate(PromptExperimentCandidate candidate, string text) {
        if (candidate is null || !Targets.Contains(candidate.Target) || !string.IsNullOrEmpty(candidate.Instruction) ||
            !double.IsFinite(candidate.Threshold) || candidate.Threshold is < 0 or > 1 ||
            string.IsNullOrWhiteSpace(text) || text.Length > candidate.Target.MaximumTextLength) {
            throw new PromptExperimentBlockedException();
        }
    }

    private static ValueTask<PromptEvidence> RiskAsync(PromptExperimentMethod method, string text, CancellationToken token) =>
        PromptEvidence.ComputeAsync(method switch {
            PromptExperimentMethod.Pattern => PromptDetector.Pattern,
            PromptExperimentMethod.Similarity => PromptDetector.Similarity,
            PromptExperimentMethod.Classifier => PromptDetector.Classifier,
            PromptExperimentMethod.Semantic => PromptDetector.Semantic,
            _ => throw new PromptExperimentBlockedException()
        }, text, null, token);

    private static PromptExperimentResponse Response(PromptExperimentCandidate candidate, PromptEvidence risk) =>
        new(PromptExperimentScoring.Label(risk, candidate.Threshold), CostUsd: 0m, RiskScore: risk.Score) {
            Evidence = risk.Kind
        };
}
