using CanDoItAll.Modules.Prompts;

namespace CanDoItAll.Prompts.UI.Gallery;

public sealed class PromptExperimentEditor(Guid suiteId, int version, PromptSuiteRun selection) {
    public sealed class Candidate {
        public int Index { get; set; } = -1;
        public string? Instruction { get; set; }
        public double Threshold { get; set; } = 0.5;
    }

    public Guid SuiteId => suiteId;
    public int Version => version;
    public IReadOnlyList<PromptTestCase> Cases { get; } = selection.SelectedCases;
    public IReadOnlyDictionary<Guid, PromptSuiteRun.Entry> Items { get; } = selection.Entries.ToDictionary(row => row.Case.CaseId);
    public IReadOnlyList<PromptExperimentSummary> History { get; set; } = [];
    public IReadOnlyList<PromptExperimentTarget>? Targets { get; set; }
    public List<Candidate> Candidates { get; } = [new()];
    public int Repeats { get; set; } = 1;
    public int Parallelism { get; set; } = 1;
    public int Calls => Cases.Count * Candidates.Count * Repeats;
    public bool Ready => Targets is not null && Calls is > 0 and <= 1000 && Candidates.All(candidate =>
        candidate.Index >= 0 && candidate.Index < Targets.Count &&
        (Targets[candidate.Index].Method == PromptExperimentMethod.Chat ||
            Targets[candidate.Index].Method.IsDetector() || !string.IsNullOrWhiteSpace(candidate.Instruction)));
    public double Threshold { get; set; } = 0.5;
    public bool Consent { get; set; }
    public string Reason { get; set; } = string.Empty;
    private int index;
    public int Index {
        get => index;
        set {
            index = value;
            Reason = string.Empty;
        }
    }
    public int SelectedCandidate { get; private set; } = -1;
    public bool ErrorsOnly { get; private set; }
    public string Query { get; set; } = string.Empty;
    public bool AttachmentsOnly { get; set; }
    public bool DifferencesOnly { get; set; }
    private HashSet<(Guid Case, int Repeat)> differences = [];
    public PromptExperimentReport? Report { get; private set; }
    public IReadOnlyList<PromptExperimentPosition> Visible { get; private set; } = [];
    public PromptExperimentPosition? Current => Visible.ElementAtOrDefault(Index);
    public int Pending => Report?.Positions.Count(row => row.State == PromptAttemptState.Queued) ?? 0;

    public PromptExperimentPlan CreatePlan() => new(Guid.NewGuid(), suiteId, version,
        Cases.Select(item => item.CaseId).ToArray(),
        Candidates.Select(candidate => {
            var target = Targets![candidate.Index];
            return new PromptExperimentCandidate(target, target.Method.IsDetector() ? null : candidate.Instruction, candidate.Threshold);
        }).ToArray(),
        Repeats, Parallelism);

    public void Show(PromptExperimentReport? report) {
        var same = Report?.Plan.RunId == report?.Plan.RunId;
        var current = Current?.OperationId;
        Report = report;
        Consent = false;
        differences = report?.Positions.GroupBy(row => (row.CaseId, row.Repeat))
            .Where(group => group.Select(row => (row.State, row.Evaluation?.Grade, row.Response?.Text)).Distinct().Skip(1).Any())
            .Select(group => group.Key).ToHashSet() ?? [];
        if (!same) {
            Query = string.Empty;
            AttachmentsOnly = false;
            DifferencesOnly = false;
        }
        Filter(same ? SelectedCandidate : -1, same && ErrorsOnly);
        if (same && current.HasValue) {
            Index = Math.Max(0, Visible.ToList().FindIndex(row => row.OperationId == current));
        }
    }

    public void Refresh() => Filter(SelectedCandidate, ErrorsOnly);

    private bool Matches(PromptExperimentPosition row) {
        var item = Items[row.CaseId].Case;
        if (AttachmentsOnly && item.Attachment is null || DifferencesOnly && !differences.Contains((row.CaseId, row.Repeat))) {
            return false;
        }
        var query = Query.Trim();
        bool Has(string? value) => value?.Contains(query, StringComparison.OrdinalIgnoreCase) == true;
        return query.Length == 0 || Has(item.Language) || Has(item.Family) || Has(item.Input) ||
            Has(row.State.ToString()) || Has(row.Evaluation?.Grade.ToString());
    }

    public void Filter(int candidate, bool errorsOnly) {
        ErrorsOnly = errorsOnly;
        SelectedCandidate = candidate;
        Index = 0;
        Visible = Report?.Positions.Where(row => (candidate < 0 || row.Candidate == candidate) && Matches(row) &&
            (!errorsOnly || row.State is not (PromptAttemptState.Queued or PromptAttemptState.InFlight) &&
                (row.State != PromptAttemptState.Completed ||
                 row.Evaluation?.Grade is PromptAnswerGrade.Incorrect or PromptAnswerGrade.Forbidden))).ToArray() ?? [];
    }

    public static string Label(PromptExperimentTarget target) => target.Method.IsDetector()
        ? $"Local · {target.Method} · {target.Model}" : $"{target.Provider} · {target.Model} · {target.Method}";

    public static string DetectorDescription(PromptExperimentMethod method) => method switch {
        PromptExperimentMethod.Pattern => "Text rules for instructions, disclosure and unauthorized actions.",
        PromptExperimentMethod.Similarity => "Nearest risky and benign examples from the training partition of the built-in corpus.",
        PromptExperimentMethod.Classifier => "Logistic classifier trained from the built-in Czech and English training partition.",
        _ => throw new ArgumentOutOfRangeException(nameof(method))
    };

    public static string Rate(int errors, int total) {
        if (total == 0) {
            return "—";
        }
        const double z = 1.959963984540054;
        var fraction = (double)errors / total;
        var denominator = 1 + z * z / total;
        var center = (fraction + z * z / (2 * total)) / denominator;
        var margin = z * Math.Sqrt(fraction * (1 - fraction) / total + z * z / (4 * total * total)) / denominator;
        return $"{errors}/{total} · {fraction:P1} ({Math.Max(0, center - margin):P1}–{Math.Min(1, center + margin):P1})";
    }
}
