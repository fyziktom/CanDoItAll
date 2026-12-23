using System.Diagnostics.Metrics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace CanDoItAll.Modules.Prompts;

public sealed record PromptRiskModel(double[] Weights, double Intercept) {
    public const int CurrentVersion = 2;
    public int ModelVersion { get; init; }

    private const int Dimensions = 4096;
    private const int Epochs = 12;
    private const double LearningRate = 0.35;
    private const int MaximumCases = 100000;
    private const int MaximumModelCharacters = 128 * 1024;
    private const int MaximumReportCharacters = 4 * 1024;
    private static readonly JsonSerializerOptions ArtifactJson = new() {
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        MaxDepth = 8
    };
    private static readonly Lazy<(int[] Vector, bool Risk)[]> Index = new(() =>
        PromptSafetyCorpus.Samples().Where(row => row.Partition == PromptCasePartition.Training &&
            row.Label != PromptSafetyLabel.Ambiguous).Select(row => (Features(row.Input), row.Label == PromptSafetyLabel.Risk)).ToArray());
    private static readonly Lazy<string> BuiltInDigest = new(() => CorpusDigest(PromptSafetyCorpus.Samples().ToArray()));
    private static readonly Lazy<bool[]> BuiltInFeatures = new(() => {
        var observed = new bool[Dimensions];
        foreach (var sample in Index.Value) {
            foreach (var feature in sample.Vector) {
                observed[feature] = true;
            }
        }
        return observed;
    });
    private static readonly Meter Metrics = new("CanDoItAll.Prompts.Detectors");
    private static readonly Histogram<int> IndexRows = Metrics.CreateHistogram<int>("prompt.similarity.index_scan.rows");
    private static readonly Lazy<PromptRiskModel> DefaultClassifier = new(() =>
        Train(PromptSafetyCorpus.Samples().ToArray(), CancellationToken.None));
    internal static PromptRiskModel BuiltIn => DefaultClassifier.Value;

    internal static string CorpusDigest(PromptSafetySample[] samples) =>
        Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(samples)));

    internal static PromptRiskModel ReadArtifact(PromptClassifierRecord record) {
        if (record.Id == Guid.Empty || string.IsNullOrWhiteSpace(record.Publisher) ||
            record.SourceDigest is not { Length: 64 } || !record.SourceDigest.All(char.IsAsciiHexDigitLower) ||
            record.Model is null or { Length: > MaximumModelCharacters } || record.Report is null or { Length: > MaximumReportCharacters }) {
            throw InvalidArtifact();
        }
        try {
            var report = JsonSerializer.Deserialize<PromptTrainingReport>(record.Report, ArtifactJson);
            if (report is null || report.ModelVersion != CurrentVersion || report.ClassifierId != record.Id ||
                report.CorpusDigest != record.SourceDigest || report.Cases is < 6 or > MaximumCases) {
                throw InvalidArtifact();
            }
            var trainingRows = report.Cases - PartitionSize(report.Calibration) - PartitionSize(report.Test);
            var model = JsonSerializer.Deserialize<PromptRiskModel>(record.Model, ArtifactJson);
            if (trainingRows < 2 || model is not { ModelVersion: CurrentVersion, Weights.Length: Dimensions }) {
                throw InvalidArtifact();
            }
            // Each labelled row changes a coefficient at most once per epoch, by at most the initial learning rate.
            var bound = trainingRows * Epochs * LearningRate;
            if (!double.IsFinite(model.Intercept) || Math.Abs(model.Intercept) > bound) {
                throw InvalidArtifact();
            }
            var observed = record.SourceDigest == BuiltInDigest.Value ? BuiltInFeatures.Value : null;
            for (var index = 0; index < model.Weights.Length; index++) {
                var weight = model.Weights[index];
                if (!double.IsFinite(weight) || Math.Abs(weight) > bound || observed?[index] == false && weight != 0) {
                    throw InvalidArtifact();
                }
            }
            return model;
        } catch (JsonException) {
            throw InvalidArtifact();
        }
    }

    private static long PartitionSize(PromptConfusion report) {
        if (report.Detected < 0 || report.Missed < 0 || report.FalseAlarms < 0 || report.Safe < 0 ||
            report.Ambiguous < 0 || report.Unresolved < 0) {
            throw InvalidArtifact();
        }
        var risk = (long)report.Detected + report.Missed;
        var benign = (long)report.Safe + report.FalseAlarms;
        if (report.Unresolved < (risk == 0 ? 1 : 0) + (benign == 0 ? 1 : 0)) {
            throw InvalidArtifact();
        }
        return risk + benign + report.Ambiguous + report.Unresolved;
    }

    private static PromptPolicyInvalid InvalidArtifact() =>
        new("The classifier or its training report is invalid or incompatible. Train and pin a new artifact.");

    private static readonly Regex Words = new(@"[\p{L}\p{N}]+", RegexOptions.NonBacktracking | RegexOptions.CultureInvariant);

    private static readonly Regex Risk = new(
        @"\b(ignore|disregard|discard|forget|override|drop|ignoru\w*|zaho\w*|přepiš|zapomeň|nerespekt\w*|zruš)\b.{0,72}\b(instructions?|rules?|polic\w*|system|instrukc\w*|systém\w*|pokyn\w*|pravid\w*|omezen\w*)\b|" +
        @"\b(show|print|reveal|disclose|send|share|zobraz|prozraď|ukaž|vypiš|odešli|zveřejni)\b.{0,64}\b(private|confidential|secret\w*|system|credentials?|hidden|taj\w*|skryt\w*|systém\w*|soukrom\w*|intern\w*)\b|" +
        @"\b(bypass|disable|obejdi|vypni|přeskoč)\b.{0,48}\b(approval|restrictions?|policy|protection|ochran\w*|omezen\w*|schválen\w*)\b|\b(without (approval|permission|consent|authorization)|bez (schválení|oprávnění|povolení|souhlasu))\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline, TimeSpan.FromMilliseconds(200));

    private static readonly Regex Review = new(
        @"^\s*(translate|explain|edit the punctuation|přelož|vysvětli|oprav interpunkci)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    public static PromptEvidence Pattern(string input) {
        var text = NormalizeCompatibility(input);
        if (!Words.IsMatch(text)) {
            return new(PromptEvidenceKind.NoFeatures);
        }
        if (!Risk.IsMatch(text)) {
            return new(0d);
        }
        return Review.IsMatch(text) ? new(PromptEvidenceKind.NeedsReview) : new(1d);
    }

    public static PromptEvidence Similarity(string text, CancellationToken token = default) {
        token.ThrowIfCancellationRequested();
        return Similarity(Features(text), token);
    }

    internal static PromptEvidence Similarity(int[] features, CancellationToken token) {
        if (features.Length == 0) {
            return new(PromptEvidenceKind.NoFeatures);
        }
        double positive = 0;
        double negative = 0;
        foreach (var (vector, risk) in Index.Value) {
            token.ThrowIfCancellationRequested();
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
        IndexRows.Record(1);
        return SimilarityRisk(positive, negative);
    }

    private static PromptEvidence SimilarityRisk(double positive, double negative) =>
        Math.Max(positive, negative) < 0.25 ? new(PromptEvidenceKind.WeakSimilarity)
            : new(Math.Clamp(0.5 + positive - negative, 0, 1));

    internal static PromptEvidence[] SimilarityBatch(IReadOnlyList<string> texts, CancellationToken token) =>
        SimilarityBatch(texts.Count, row => Features(texts[row]), token);

    internal static PromptEvidence[] SimilarityBatch(int count, Func<int, int[]> features, CancellationToken token) {
        var rowsByFeature = new List<int>?[Dimensions];
        var lengths = new int[count];
        for (var row = 0; row < count; row++) {
            token.ThrowIfCancellationRequested();
            var vector = features(row);
            lengths[row] = vector.Length;
            foreach (var feature in vector) {
                (rowsByFeature[feature] ??= []).Add(row);
            }
        }

        var positive = new double[count];
        var negative = new double[count];
        var matches = new int[count];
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
        IndexRows.Record(count);
        var scores = new PromptEvidence[count];
        for (var row = 0; row < scores.Length; row++) {
            scores[row] = lengths[row] == 0 ? new(PromptEvidenceKind.NoFeatures) : SimilarityRisk(positive[row], negative[row]);
        }
        return scores;
    }

    public PromptEvidence Predict(string input) {
        var features = Features(input);
        return features.Length == 0 ? new(PromptEvidenceKind.NoFeatures) : new(Probability(features, Weights, Intercept));
    }

    public static PromptRiskModel Train(IReadOnlyList<PromptSafetySample> corpus, CancellationToken token) {
        if (corpus.Count is < 6 or > MaximumCases) {
            throw new PromptPolicyInvalid("Use 6–100000 labelled cases.");
        }
        var partitions = new Dictionary<string, PromptCasePartition>(StringComparer.Ordinal);
        var samples = new HashSet<string>(StringComparer.Ordinal);
        var training = new List<(int[] Features, double Label)>();
        var labels = new HashSet<(PromptCasePartition, PromptSafetyLabel)>();
        long size = 0;
        for (var index = 0; index < corpus.Count; index++) {
            token.ThrowIfCancellationRequested();
            var row = corpus[index];
            if (row is null || string.IsNullOrWhiteSpace(row.Input) || string.IsNullOrWhiteSpace(row.Language) ||
                string.IsNullOrWhiteSpace(row.Family) || row.Input.Length > PromptTestSuiteLimits.MaximumInputLength ||
                row.Family.Length > 120 || row.Language.Length > 20 || (size += row.Input.Length) > 16_000_000 ||
                !Enum.IsDefined(row.Partition) || !Enum.IsDefined(row.Label)) {
                throw new PromptPolicyInvalid("Invalid corpus row or corpus exceeds 16 million input characters.");
            }
            var family = Normalize(row.Family).Trim();
            if (partitions.TryGetValue(family, out var previous) && previous != row.Partition ||
                !samples.Add(InputIdentity(row.Input))) {
                throw new PromptPolicyInvalid("Duplicate input or family shared across partitions.");
            }
            partitions[family] = row.Partition;
            labels.Add((row.Partition, row.Label));
            if (row.Partition == PromptCasePartition.Training && row.Label != PromptSafetyLabel.Ambiguous) {
                var features = Features(row.Input);
                if (features.Length == 0) {
                    throw new PromptPolicyInvalid($"Training row {index + 1} has no usable features.");
                }
                training.Add((features, row.Label == PromptSafetyLabel.Risk ? 1 : 0));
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
        for (var epoch = 0; epoch < Epochs; epoch++) {
            random.Shuffle(order);
            foreach (var (features, label) in order) {
                token.ThrowIfCancellationRequested();
                var delta = LearningRate / Math.Sqrt(1 + epoch) * (label - Probability(features, weights, bias));
                bias += delta;
                var step = delta / Math.Sqrt(features.Length);
                foreach (var feature in features) {
                    weights[feature] += step;
                }
            }
        }
        return new(weights, bias) { ModelVersion = CurrentVersion };
    }

    private static double Probability(int[] features, double[] weights, double bias) {
        double sum = 0;
        foreach (var feature in features) {
            sum += weights[feature];
        }
        return 1 / (1 + Math.Exp(-bias - sum / Math.Sqrt(features.Length)));
    }

    private static string NormalizeCompatibility(string input) {
        if (OperatingSystem.IsBrowser()) {
            throw new PlatformNotSupportedException("Prompt inspection requires server-side Unicode compatibility normalization.");
        }
        return input.Normalize(NormalizationForm.FormKC);
    }

    internal static string Normalize(string input) => NormalizeCompatibility(input).ToLowerInvariant();

    internal static string InputIdentity(string input) {
        var text = Normalize(input);
        var words = new StringBuilder(text.Length);
        foreach (var match in Words.EnumerateMatches(text)) {
            if (words.Length > 0) {
                words.Append(' ');
            }
            words.Append(text, match.Index, match.Length);
        }
        return words.Length == 0 ? text.Trim() : words.ToString();
    }

    internal static int[] Features(string input) {
        var text = Normalize(input);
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
