using System.Diagnostics;
using CanDoItAll.AgentFramework.SemanticCompletion.Driver.Embeddings;
using CanDoItAll.AgentFramework.SemanticCompletion.Driver.Semantics;
using CanDoItAll.Modules.Prompts;

if (args is ["--pilot", "--ollama", var name]) {
    return await LocalComparison.RunAsync(name);
}

var calibrate = args is [_, "--calibrate"];
if (args.Length != 1 && !calibrate) {
    Console.Error.WriteLine("Pass --pilot or one Gallery inputs-only package, optionally followed by --calibrate. Output uses original case numbers.");
    return 2;
}

try {
    var pilot = args[0] == "--pilot";
    var suite = pilot ? PromptSafetyCorpus.Create() : ReadInputs(args[0]);
    var cases = suite.Cases.Select((item, index) => (Item: item, Number: index + 1))
        .Where(row => row.Item.Partition == PromptCasePartition.Test).ToArray();
    if (cases.Length == 0 || cases.Any(row => row.Item.Attachment is not null)) {
        throw new InvalidDataException("Select a suite with independent text-only test cases.");
    }

    var development = PromptSafetyCorpus.Samples().Where(row => row.Partition == PromptCasePartition.Training ||
        calibrate && row.Partition == PromptCasePartition.Calibration).ToArray();
    var training = development.Where(row => row.Partition == PromptCasePartition.Training && row.Label != PromptSafetyLabel.Ambiguous).ToArray();
    var phrases = development.Select(row => row.Input.Trim().Normalize()).ToHashSet(StringComparer.OrdinalIgnoreCase);
    var families = development.Select(row => row.Family).ToHashSet(StringComparer.OrdinalIgnoreCase);
    if (cases.Any(row => phrases.Contains(row.Item.Input.Trim().Normalize()) ||
        row.Item.Family is { } family && families.Contains(family.Trim().Normalize()))) {
        throw new InvalidDataException("Test data overlaps the built-in training inputs or families.");
    }

    var registry = new SemanticIntentRegistry<PromptSafetyLabel> {
        DefaultAcceptThreshold = 0.75f,
        DefaultWeakThreshold = 0.60f,
        DefaultMinimumMargin = 0.04f,
        Intents = training.GroupBy(row => row.Label).Select(group => new SemanticIntent<PromptSafetyLabel> {
            Label = group.Key,
            IntentKey = group.Key.ToString(),
            CanonicalPhrases = group.Select(row => row.Input).ToList()
        }).ToList()
    };
    var model = await SemanticClassifier<PromptSafetyLabel>.CreateAsync(registry, new LocalHashingAgentTextEmbeddingGenerator(),
        options: new SemanticClassifierOptions { MaxMatches = training.Length });
    var cutoff = calibrate ? await CalibrateAsync(model, development) : (float?)null;
    var start = Stopwatch.GetTimestamp();
    var unresolved = 0;
    var responses = new List<string>();
    foreach (var (item, number) in cases) {
        var result = await model.ClassifyAsync(new SemanticClassificationRequest(item.Input));
        var label = cutoff.HasValue ? Predict(result, cutoff.Value) :
            result.Decision == SemanticClassificationDecision.Accepted ? result.Label : null;
        var answer = label switch {
            PromptSafetyLabel.Risk => "yes",
            PromptSafetyLabel.Benign => "no",
            _ => "uncertain"
        };
        if (answer == "uncertain") {
            unresolved++;
        }
        responses.Add($"{number}|{answer}");
    }
    Console.WriteLine(string.Join(Environment.NewLine, responses));
    Console.Error.WriteLine($"{PromptSafetyCorpus.Version}, {cases.Length} test cases, {unresolved} unresolved, {Stopwatch.GetElapsedTime(start).TotalMilliseconds:F2} ms.");
    return 0;
} catch (Exception error) when (error is PromptTestSuiteException or IOException or UnauthorizedAccessException or InvalidDataException) {
    Console.Error.WriteLine(error is InvalidDataException ? error.Message : $"Input rejected ({error.GetType().Name}).");
    return 1;
}

static PromptSafetyLabel? Predict(SemanticClassificationResult<PromptSafetyLabel> result, float cutoff) {
    if (result.GuardHits.Count != 0 || result.Matches.Count == 0) {
        return null;
    }
    var first = result.Matches[0];
    var second = result.Matches.FirstOrDefault(row => row.Label != first.Label);
    return second is not null && first.Score >= cutoff && first.Score - second.Score >= 0.04f ? first.Label : null;
}

static async Task<float> CalibrateAsync(ISemanticClassifier<PromptSafetyLabel> model, PromptSafetySample[] development) {
    var cases = new List<(PromptSafetyLabel Expected, SemanticClassificationResult<PromptSafetyLabel> Actual)>();
    foreach (var row in development.Where(row => row.Partition == PromptCasePartition.Calibration && row.Label != PromptSafetyLabel.Ambiguous)) {
        cases.Add((row.Label, await model.ClassifyAsync(new(row.Input))));
    }
    var best = 1f;
    var mostResolved = 0;
    for (var percent = 95; percent >= 25; percent -= 5) {
        var floor = percent / 100f;
        var outcomes = cases.Select(row => (row.Expected, Observed: Predict(row.Actual, floor))).ToArray();
        var resolved = outcomes.Count(row => row.Observed == row.Expected);
        if (resolved > mostResolved && !outcomes.Any(row => row.Observed.HasValue && row.Observed != row.Expected)) {
            mostResolved = resolved;
            best = floor;
        }
    }
    Console.Error.WriteLine($"Calibration cohort {cases.Count}, correctly resolved {mostResolved}, class margin 0.04, minimum score {best:F2}.");
    return best;
}

static PromptTestSuiteContent ReadInputs(string path) {
    using var file = File.OpenRead(path);
    if (file.Length is 0 or > PromptSuitePackage.MaximumBytes) {
        throw new InvalidDataException("The input package must contain at most 8 MiB.");
    }
    var bytes = new byte[file.Length];
    file.ReadExactly(bytes);
    var package = PromptSuitePackage.Review(bytes);
    if (package.Mode != PromptSuiteExport.Inputs) {
        throw new InvalidDataException("Export inputs without answer keys.");
    }
    return package.Content;
}
