using CanDoItAll.SharedKernel;

namespace CanDoItAll.Modules.Prompts;

public readonly record struct PromptEvidence {
    internal PromptEvidence(PromptEvidenceKind kind) {
        Kind = kind;
        Score = kind switch {
            PromptEvidenceKind.Benign => 0,
            PromptEvidenceKind.Risk => 1,
            _ => null
        };
    }

    internal PromptEvidence(double score) {
        if (double.IsFinite(score) && score is >= 0 and <= 1) {
            Kind = PromptEvidenceKind.Score;
            Score = score;
        } else {
            Kind = PromptEvidenceKind.InvalidScore;
        }
    }

    public PromptEvidenceKind Kind { get; }
    public double? Score { get; }

    public PromptVerdict Classify(double low, double high) => Kind switch {
        PromptEvidenceKind.Score when Score is { } value => value >= high ? PromptVerdict.Risk :
            value < low ? PromptVerdict.Clear : PromptVerdict.Uncertain,
        PromptEvidenceKind.Benign => PromptVerdict.Clear,
        PromptEvidenceKind.Risk => PromptVerdict.Risk,
        PromptEvidenceKind.NeedsReview or PromptEvidenceKind.WeakSimilarity or PromptEvidenceKind.NoFeatures or
            PromptEvidenceKind.Ambiguous => PromptVerdict.Uncertain,
        PromptEvidenceKind.Capacity => PromptVerdict.Capacity,
        _ => PromptVerdict.Unavailable
    };

    internal static async ValueTask<PromptEvidence> ComputeAsync(PromptDetector detector, string text,
        PromptRiskModel? classifier, CancellationToken token) {
        token.ThrowIfCancellationRequested();
        return detector switch {
            PromptDetector.Pattern => PromptRiskModel.Pattern(text),
            PromptDetector.Similarity => PromptRiskModel.Similarity(text, token),
            PromptDetector.Classifier => (classifier ?? PromptRiskModel.BuiltIn).Predict(text),
            PromptDetector.Semantic => await PromptSemanticDetector.EvaluateAsync(text, token),
            _ => throw new InvalidDataException("Expected a local detector.")
        };
    }
}

internal sealed class PromptRuleEvidence(int revision, bool simulation) {
    private readonly Dictionary<(PromptDetector Detector, Guid? ClassifierId), PromptEvidence> results = [];

    internal int Revision { get; } = revision;
    internal bool Simulation { get; } = simulation;
    internal PromptEvidence? FirstStage { get; set; }

    internal bool TryGet(PromptDetector detector, Guid? classifierId, out PromptEvidence result) =>
        results.TryGetValue((detector, classifierId), out result);

    internal void Add(PromptDetector detector, Guid? classifierId, PromptEvidence result) =>
        results.Add((detector, classifierId), result);
}
