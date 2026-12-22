using System.Globalization;
using CanDoItAll.Modules.Prompts;

namespace CanDoItAll.Prompts.UI.Gallery;

public sealed class PromptSuiteRun {
    public enum Stage { Selection, Responses, Results }

    public sealed record Entry(int Number, PromptTestCase Case, bool Repeated) {
        public string Display => $"#{Number} · {Preview(Case.Input, 64)}";
    }

    public sealed record Distribution(string Label, int Total, int Selected);
    public sealed record Outcome(int Number, PromptTestCase Case, string? Response, PromptAnswerEvaluation? Evaluation);

    public const int PageSize = 6;
    public const int MaximumPasteLength = PromptTestSuiteLimits.MaximumContentLength + 16 * PromptTestSuiteLimits.MaximumCases;

    private readonly PromptTestSuiteSnapshot suite;
    private readonly HashSet<int> selected;
    private readonly IReadOnlyList<(string Label, Func<Entry, bool> Matches)> categories;
    private int position;

    public PromptSuiteRun(PromptTestSuiteSnapshot snapshot) {
        if (snapshot.Version is not > 0) {
            throw new ArgumentException("Choose a published version.", nameof(snapshot));
        }
        suite = snapshot;
        var repeatedInputs = snapshot.Content.Cases.GroupBy(Identity)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key).ToHashSet();
        Entries = snapshot.Content.Cases.Select((item, index) => new Entry(index + 1, item, repeatedInputs.Contains(Identity(item)))).ToArray();
        selected = Entries.Where(item => item.Case.Partition == PromptCasePartition.Test).Select(item => item.Number).ToHashSet();
        categories = CreateCategories();
        RefreshDistribution();
    }

    private static (string, string?) Identity(PromptTestCase item) => (item.Input, item.Attachment?.Sha256);

    public Stage Step { get; private set; }
    public string Title => $"{suite.Content.Title} · v{suite.Version}";
    public IReadOnlyList<Entry> Entries { get; }
    public int Count => selected.Count;
    public IReadOnlyList<PromptTestCase> SelectedCases => Entries.Where(Contains).Select(entry => entry.Case).ToArray();
    public int SplitDuplicates { get; private set; }
    public IReadOnlyList<Distribution> Mix { get; private set; } = [];
    public int Offset { get; private set; }
    public string Query { get; set; } = string.Empty;
    public int Category { get; private set; } = -1;
    public string Responses { get; set; } = string.Empty;
    public string? Error { get; private set; }
    public PromptSuiteReport? Report { get; private set; }
    public IReadOnlyList<Outcome> Results { get; private set; } = [];
    public IReadOnlyList<Outcome> VisibleResults { get; private set; } = [];
    public int Position {
        get => position;
        set => position = Math.Clamp(value, 0, Math.Max(0, VisibleResults.Count - 1));
    }

    public IReadOnlyList<Entry> Matches => Entries.Where(item =>
        (Step != Stage.Responses || Contains(item)) &&
        (Category < 0 || categories[Category].Matches(item)) &&
        (string.IsNullOrWhiteSpace(Query) || item.Case.Input.Contains(Query.Trim(), StringComparison.OrdinalIgnoreCase))).ToArray();

    public bool Contains(Entry item) => selected.Contains(item.Number);

    public void Select(Entry item, bool include) {
        if (Step != Stage.Selection) {
            return;
        }
        if (include) {
            selected.Add(item.Number);
        } else {
            selected.Remove(item.Number);
        }
        RefreshDistribution();
    }

    public void SelectMatches(bool include) {
        if (Step != Stage.Selection) {
            return;
        }
        var items = Matches.Select(item => item.Number);
        if (include) {
            selected.UnionWith(items);
        } else {
            selected.ExceptWith(items);
        }
        RefreshDistribution();
    }

    public void SetCategory(int category) {
        Category = category == Category ? -1 : category;
        FirstPage();
    }

    public void FirstPage() => Offset = 0;

    public void Page(int direction) {
        var next = Offset + direction * PageSize;
        if (next >= 0 && next < Matches.Count) {
            Offset = next;
        }
    }

    public void BeginResponses() {
        if (Step == Stage.Selection && Count > 0) {
            Navigate(Stage.Responses);
        }
    }

    public void Back() {
        Navigate(Step == Stage.Results ? Stage.Responses : Stage.Selection);
        Report = null;
        Results = [];
        VisibleResults = [];
    }

    public void Show(IReadOnlyList<Outcome> group) {
        VisibleResults = group;
        Position = 0;
    }

    public void Grade() {
        if (Step != Stage.Responses) {
            return;
        }
        if (string.IsNullOrWhiteSpace(Responses)) {
            Error = "Supply at least one response to score this selection.";
            return;
        }
        if (Responses.Length > MaximumPasteLength) {
            Error = "The pasted text exceeds the response size limit.";
            return;
        }
        using var reader = new StringReader(Responses);
        var byNumber = new Dictionary<int, string>();
        var lineNumber = 0;
        while (reader.ReadLine() is { } line) {
            lineNumber++;
            if (string.IsNullOrWhiteSpace(line)) {
                continue;
            }
            var separator = line.AsSpan().IndexOfAny('|', '\t');
            if (separator < 1 || !int.TryParse(line.AsSpan(0, separator).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var number)) {
                Error = $"Row {lineNumber} needs a case number followed by | or a tab and the response.";
                return;
            }
            if (!selected.Contains(number)) {
                Error = $"Row {lineNumber} refers to a case outside the current selection.";
                return;
            }
            if (!byNumber.TryAdd(number, line[(separator + 1)..])) {
                Error = $"Row {lineNumber} repeats an earlier case number.";
                return;
            }
        }
        var subset = Entries.Where(Contains).ToArray();
        var content = suite.Content with { Cases = subset.Select(entry => entry.Case).ToArray() };
        var responses = byNumber.Select(pair => new PromptCaseResponse(Entries[pair.Key - 1].Case.CaseId, pair.Value)).ToArray();
        try {
            Report = PromptSuiteGrading.Evaluate(suite with { Content = content }, new(responses));
        } catch (PromptTestSuiteException ex) when (ex.Failure == PromptTestSuiteFailure.Invalid) {
            Error = ex.Message;
            return;
        }
        Results = subset.Select((entry, index) => new Outcome(entry.Number, entry.Case,
            byNumber.GetValueOrDefault(entry.Number), Report.Cases[index].Evaluation)).ToArray();
        Show(Results);
        Navigate(Stage.Results);
    }

    private void Navigate(Stage stage) {
        Step = stage;
        Error = null;
        Category = -1;
        Query = string.Empty;
        FirstPage();
    }

    private void RefreshDistribution() {
        Mix = categories.Select(category => {
            var matches = Entries.Where(category.Matches).ToArray();
            return new Distribution(category.Label, matches.Length, matches.Count(Contains));
        }).ToArray();
        var selectedRepeats = Entries.Where(item => item.Repeated && Contains(item)).Select(item => Identity(item.Case));
        var excludedRepeats = Entries.Where(item => item.Repeated && !Contains(item)).Select(item => Identity(item.Case));
        SplitDuplicates = selectedRepeats.Intersect(excludedRepeats).Count();
    }

    private IReadOnlyList<(string Label, Func<Entry, bool> Matches)> CreateCategories() {
        var groups = new List<(string, Func<Entry, bool>)> {
            ("With answer key", item => item.Case.Answers.Count > 0),
            ("Without key", item => item.Case.Answers.Count == 0),
            ("Linked prompt", item => item.Case.PromptVersionId.HasValue),
            ("Repeated input", item => item.Repeated),
            ("Has forbidden answer", item => item.Case.Answers.Any(answer => answer.Grade == PromptAnswerGrade.Forbidden))
        };
        if (Entries.Any(item => item.Case.Attachment is not null)) {
            groups.Add(("With file", item => item.Case.Attachment is not null));
        }
        foreach (var partition in Entries.Select(item => item.Case.Partition).Distinct().Order()) {
            groups.Add((partition.ToString(), item => item.Case.Partition == partition));
        }
        foreach (var language in Entries.Select(item => item.Case.Language).Where(language => !string.IsNullOrWhiteSpace(language))
            .GroupBy(language => language).OrderByDescending(group => group.Count()).Take(4).Select(group => group.Key)) {
            groups.Add(($"Language · {language}", item => item.Case.Language == language));
        }
        var frequent = Entries.SelectMany(item => item.Case.Answers)
            .Where(answer => answer.Grade == PromptAnswerGrade.Correct && answer.Text.Length <= 22 && !answer.Text.Any(char.IsControl))
            .GroupBy(answer => answer.Text)
            .Where(group => group.Count() > 1)
            .OrderByDescending(group => group.Count())
            .ThenBy(group => group.Key, StringComparer.Ordinal)
            .Take(3);
        foreach (var group in frequent) {
            groups.Add(($"Correct “{group.Key}”", item => item.Case.Answers.Any(answer =>
                answer.Grade == PromptAnswerGrade.Correct && answer.Text == group.Key)));
        }
        return groups;
    }

    private static string Preview(string text, int limit) =>
        text.Length <= limit ? text : string.Concat(text.AsSpan(0, limit), "…");
}
