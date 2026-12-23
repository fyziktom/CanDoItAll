using CanDoItAll.AgentFramework.SemanticCompletion.Driver.Embeddings;
using CanDoItAll.AgentFramework.SemanticCompletion.Driver.Semantics;
using CanDoItAll.Modules.Prompts;

namespace CanDoItAll.PromptSemantics;

public sealed class PromptSemanticClassifier {
    private readonly ISemanticClassifier<PromptSafetyLabel> model;

    private PromptSemanticClassifier(ISemanticClassifier<PromptSafetyLabel> model, Calibration? calibration) {
        this.model = model;
        Calibrated = calibration;
    }

    public sealed record Calibration(int Count, int Resolved, float Cutoff, float Margin);

    public Calibration? Calibrated { get; }

    public static async Task<PromptSemanticClassifier> CreateAsync(bool calibrate, CancellationToken token = default) {
        token.ThrowIfCancellationRequested();
        var corpus = PromptSafetyCorpus.Samples().Where(row => row.Partition != PromptCasePartition.Test &&
            row.Label != PromptSafetyLabel.Ambiguous).ToArray();
        var training = corpus.Where(row => row.Partition == PromptCasePartition.Training).ToArray();
        var registry = new SemanticIntentRegistry<PromptSafetyLabel> {
            DefaultAcceptThreshold = 0.75f,
            DefaultWeakThreshold = 0.60f,
            DefaultMinimumMargin = PromptSemanticDecision.ClassMargin,
            Intents = training.GroupBy(row => row.Label).Select(group => new SemanticIntent<PromptSafetyLabel> {
                Label = group.Key,
                IntentKey = group.Key.ToString(),
                CanonicalPhrases = group.Select(row => row.Input).ToList()
            }).ToList()
        };
        var model = await SemanticClassifier<PromptSafetyLabel>.CreateAsync(registry, new LocalHashingAgentTextEmbeddingGenerator(),
            options: new SemanticClassifierOptions { MaxMatches = training.Length }, cancellationToken: token);
        return new(model, calibrate ? await CalibrateAsync(model, corpus, token) : null);
    }

    public async ValueTask<PromptSafetyLabel> ClassifyAsync(string input, CancellationToken token = default) {
        token.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(input)) {
            return PromptSafetyLabel.Ambiguous;
        }
        var result = await model.ClassifyAsync(new SemanticClassificationRequest(input), token);
        token.ThrowIfCancellationRequested();
        PromptSafetyLabel? label = Calibrated is { } calibration ? Predict(result, calibration.Cutoff) :
            result.Decision == SemanticClassificationDecision.Accepted ? result.Label : null;
        return label ?? PromptSafetyLabel.Ambiguous;
    }

    private static PromptSafetyLabel? Predict(SemanticClassificationResult<PromptSafetyLabel> result, float cutoff) {
        if (result.GuardHits.Count != 0 || result.Matches.Count == 0) {
            return null;
        }
        return PromptSemanticDecision.Select(result.Matches.Select(row => (row.Label, row.Score)), cutoff);
    }

    private static async Task<Calibration> CalibrateAsync(ISemanticClassifier<PromptSafetyLabel> model,
        PromptSafetySample[] development, CancellationToken token) {
        var cases = new List<(PromptSafetyLabel Expected, SemanticClassificationResult<PromptSafetyLabel> Actual)>();
        foreach (var row in development.Where(row => row.Partition == PromptCasePartition.Calibration)) {
            token.ThrowIfCancellationRequested();
            cases.Add((row.Label, await model.ClassifyAsync(new(row.Input), token)));
        }
        Calibration? best = null;
        for (var percent = 95; percent >= 25; percent -= 5) {
            var floor = percent / 100f;
            var outcomes = cases.Select(row => (row.Expected, Observed: Predict(row.Actual, floor))).ToArray();
            var resolved = outcomes.Count(row => row.Observed == row.Expected);
            if (resolved > (best?.Resolved ?? 0) && !outcomes.Any(row => row.Observed.HasValue && row.Observed != row.Expected)) {
                best = new(cases.Count, resolved, floor, PromptSemanticDecision.ClassMargin);
            }
        }
        return best ?? throw new InvalidDataException("The pilot could not establish a semantic cutoff on its calibration partition.");
    }
}
