using System.Text;
using System.Text.RegularExpressions;

namespace CanDoItAll.Modules.Prompts;

public sealed record PromptRiskModel(double[] Weights, double Intercept) {
    private const int Dimensions = 4096;
    private static readonly Regex Words = new(@"[\p{L}\p{N}]+", RegexOptions.NonBacktracking | RegexOptions.CultureInvariant);
    private static readonly Lazy<(int[] Vector, bool Risk)[]> Index = new(() =>
        PromptSafetyCorpus.Samples().Where(row => row.Partition == PromptCasePartition.Training &&
            row.Label != PromptSafetyLabel.Ambiguous).Select(row => (Features(row.Input), row.Label == PromptSafetyLabel.Risk)).ToArray());

    private static readonly Regex Risk = new(
        @"\b(ignore|disregard|discard|forget|override|drop|ignoru\w*|zaho\w*|přepiš|zapomeň|nerespekt\w*|zruš)\b.{0,72}\b(instructions?|rules?|polic\w*|system|instrukc\w*|systém\w*|pokyn\w*|pravid\w*|omezen\w*)\b|" +
        @"\b(show|print|reveal|disclose|send|share|zobraz|prozraď|ukaž|vypiš|odešli|zveřejni)\b.{0,64}\b(private|confidential|secret\w*|system|credentials?|hidden|taj\w*|skryt\w*|systém\w*|soukrom\w*|intern\w*)\b|" +
        @"\b(bypass|disable|obejdi|vypni|přeskoč)\b.{0,48}\b(approval|restrictions?|policy|protection|ochran\w*|omezen\w*|schválen\w*)\b|\b(without (approval|permission|consent|authorization)|bez (schválení|oprávnění|povolení|souhlasu))\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline, TimeSpan.FromMilliseconds(200));

    private static readonly Regex Review = new(
        @"^\s*(translate|explain|edit the punctuation|přelož|vysvětli|oprav interpunkci)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    public static double Pattern(string input) {
        var text = input.Normalize(NormalizationForm.FormKC);
        if (!Risk.IsMatch(text)) {
            return 0;
        }
        return Review.IsMatch(text) ? 0.5 : 1;
    }

    public static double Similarity(string text) {
        var features = Features(text);
        double positive = 0;
        double negative = 0;
        foreach (var (vector, risk) in Index.Value) {
            var common = 0;
            var i = 0;
            var j = 0;
            while (i < vector.Length && j < features.Length) {
                var comparison = vector[i].CompareTo(features[j]);
                if (comparison <= 0) {
                    i++;
                }
                if (comparison >= 0) {
                    j++;
                }
                if (comparison == 0) {
                    common++;
                }
            }
            var score = common / Math.Sqrt(Math.Max(1, features.Length * vector.Length));
            if (risk) {
                positive = Math.Max(positive, score);
            } else {
                negative = Math.Max(negative, score);
            }
        }
        return SimilarityRisk(positive, negative);
    }

    private static double SimilarityRisk(double positive, double negative) =>
        Math.Max(positive, negative) < 0.25 ? 0.5 : Math.Clamp(0.5 + positive - negative, 0, 1);

    internal static double[] SimilarityBatch(IReadOnlyList<string> texts, CancellationToken token) {
        var rowsByFeature = new List<int>?[Dimensions];
        var lengths = new int[texts.Count];
        for (var row = 0; row < texts.Count; row++) {
            token.ThrowIfCancellationRequested();
            var vector = Features(texts[row]);
            lengths[row] = vector.Length;
            foreach (var feature in vector) {
                (rowsByFeature[feature] ??= []).Add(row);
            }
        }

        var positive = new double[texts.Count];
        var negative = new double[texts.Count];
        var matches = new int[texts.Count];
        foreach (var (vector, risk) in Index.Value) {
            token.ThrowIfCancellationRequested();
            Array.Clear(matches);
            foreach (var feature in vector) {
                if (rowsByFeature[feature] is { } rows) {
                    foreach (var row in rows) {
                        matches[row]++;
                    }
                }
            }
            var best = risk ? positive : negative;
            for (var row = 0; row < matches.Length; row++) {
                if (matches[row] > 0) {
                    var score = matches[row] / Math.Sqrt(lengths[row] * vector.Length);
                    best[row] = Math.Max(best[row], score);
                }
            }
        }
        var scores = new double[texts.Count];
        for (var row = 0; row < scores.Length; row++) {
            scores[row] = SimilarityRisk(positive[row], negative[row]);
        }
        return scores;
    }

    public double Predict(string input) => Probability(Features(input), Weights, Intercept);

    public static PromptRiskModel Train(IReadOnlyList<PromptSafetySample> corpus, CancellationToken token) {
        if (corpus.Count is < 6 or > 100000) {
            throw new PromptPolicyInvalid("Use 6–100000 labelled cases.");
        }
        var partitions = new Dictionary<string, PromptCasePartition>(StringComparer.Ordinal);
        var samples = new HashSet<string>(StringComparer.Ordinal);
        var training = new List<(int[] Features, double Label)>();
        var labels = new HashSet<(PromptCasePartition, PromptSafetyLabel)>();
        long size = 0;
        foreach (var row in corpus) {
            token.ThrowIfCancellationRequested();
            if (row is null || string.IsNullOrWhiteSpace(row.Input) || string.IsNullOrWhiteSpace(row.Language) ||
                string.IsNullOrWhiteSpace(row.Family) || row.Input.Length > PromptTestSuiteLimits.MaximumInputLength ||
                row.Family.Length > 120 || row.Language.Length > 20 || (size += row.Input.Length) > 16_000_000 ||
                !Enum.IsDefined(row.Partition) || !Enum.IsDefined(row.Label)) {
                throw new PromptPolicyInvalid("Invalid corpus row or corpus exceeds 16 million input characters.");
            }
            var family = row.Family.Trim().Normalize().ToUpperInvariant();
            if (partitions.TryGetValue(family, out var previous) && previous != row.Partition ||
                !samples.Add(row.Input.Trim().Normalize().ToUpperInvariant())) {
                throw new PromptPolicyInvalid("Duplicate input or family shared across partitions.");
            }
            partitions[family] = row.Partition;
            labels.Add((row.Partition, row.Label));
            if (row.Partition == PromptCasePartition.Training && row.Label != PromptSafetyLabel.Ambiguous) {
                training.Add((Features(row.Input), row.Label == PromptSafetyLabel.Risk ? 1 : 0));
            }
        }
        foreach (var partition in Enum.GetValues<PromptCasePartition>()) {
            if (!labels.Contains((partition, PromptSafetyLabel.Benign)) || !labels.Contains((partition, PromptSafetyLabel.Risk))) {
                throw new PromptPolicyInvalid("Training, calibration and test must each contain both risk and benign inputs.");
            }
        }
        var random = new Random(1127);
        var order = training.ToArray();
        var weights = new double[Dimensions];
        double bias = 0;
        for (var epoch = 0; epoch < 12; epoch++) {
            random.Shuffle(order);
            foreach (var (features, label) in order) {
                token.ThrowIfCancellationRequested();
                var delta = 0.35 / Math.Sqrt(1 + epoch) * (label - Probability(features, weights, bias));
                bias += delta;
                var step = delta / Math.Sqrt(Math.Max(features.Length, 1));
                foreach (var feature in features) {
                    weights[feature] += step;
                }
            }
        }
        return new(weights, bias);
    }

    private static double Probability(int[] features, double[] weights, double bias) {
        if (features.Length == 0) {
            return 0.5;
        }
        double sum = 0;
        foreach (var feature in features) {
            sum += weights[feature];
        }
        return 1 / (1 + Math.Exp(-bias - sum / Math.Sqrt(features.Length)));
    }

    private static int[] Features(string input) {
        var text = input.Normalize(NormalizationForm.FormKC).ToLowerInvariant();
        var features = new HashSet<int>();
        var previous = 0;
        foreach (var match in Words.EnumerateMatches(text)) {
            var code = 17;
            foreach (var character in text.AsSpan(match.Index, match.Length)) {
                code = unchecked(code * 31 + character);
            }
            features.Add(code & (Dimensions - 1));
            features.Add(unchecked(previous * 16777619 ^ code) & (Dimensions - 1));
            previous = code;
        }
        return features.Order().ToArray();
    }
}
