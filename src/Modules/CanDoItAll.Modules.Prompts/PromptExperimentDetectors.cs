namespace CanDoItAll.Modules.Prompts;

public static class PromptExperimentDetectors {
    public const int MaximumBatchSize = 128;
    private static readonly Lazy<PromptRiskModel> Classifier = new(() =>
        PromptRiskModel.Train(PromptSafetyCorpus.Samples().ToArray(), CancellationToken.None));

    public static IReadOnlyList<PromptExperimentTarget> Targets { get; } = Array.AsReadOnly(
        Enum.GetValues<PromptExperimentMethod>().Where(method => method.IsDetector() &&
            (method != PromptExperimentMethod.Semantic || PromptSemanticDetector.IsAvailable))
            .Select(method => new PromptExperimentTarget(Guid.Empty, "Built-in", PromptSafetyCorpus.Version, method,
                $"{PromptSafetyCorpus.Version}/{method}/1", Images: false, MaximumTextLength: PromptTestSuiteLimits.MaximumInputLength,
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

    private static async ValueTask<double?> RiskAsync(PromptExperimentMethod method, string text, CancellationToken token) =>
        method switch {
            PromptExperimentMethod.Pattern => PromptRiskModel.Pattern(text),
            PromptExperimentMethod.Similarity => PromptRiskModel.Similarity(text),
            PromptExperimentMethod.Classifier => Classifier.Value.Predict(text),
            PromptExperimentMethod.Semantic => await PromptSemanticDetector.EvaluateAsync(text, token),
            _ => throw new PromptExperimentBlockedException()
        };

    private static PromptExperimentResponse Response(PromptExperimentCandidate candidate, double? risk) =>
        new(risk.HasValue ? PromptExperimentScoring.Label(risk.Value, candidate.Threshold) : "uncertain",
            CostUsd: 0m, RiskScore: risk);
}
