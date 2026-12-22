using System.Diagnostics;
using CanDoItAll.PromptSemantics;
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
    var phrases = development.Select(row => row.Input.Trim().Normalize()).ToHashSet(StringComparer.OrdinalIgnoreCase);
    var families = development.Select(row => row.Family).ToHashSet(StringComparer.OrdinalIgnoreCase);
    if (cases.Any(row => phrases.Contains(row.Item.Input.Trim().Normalize()) ||
        row.Item.Family is { } family && families.Contains(family.Trim().Normalize()))) {
        throw new InvalidDataException("Test data overlaps the built-in training inputs or families.");
    }

    var model = await PromptSemanticClassifier.CreateAsync(calibrate);
    if (model.Calibrated is { } result) {
        Console.Error.WriteLine($"Calibration cohort {result.Count}, correctly resolved {result.Resolved}, class margin {result.Margin:F2}, minimum score {result.Cutoff:F2}.");
    }
    var start = Stopwatch.GetTimestamp();
    var unresolved = 0;
    var responses = new List<string>();
    foreach (var (item, number) in cases) {
        var label = await model.ClassifyAsync(item.Input);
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
