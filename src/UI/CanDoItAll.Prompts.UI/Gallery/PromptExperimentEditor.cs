using System.Globalization;
using System.Text;
using CanDoItAll.Modules.Prompts;

namespace CanDoItAll.Prompts.UI.Gallery;

public sealed class PromptExperimentEditor(Guid suiteId, int version, PromptSuiteRun selection) {
    public enum AdvanceAction { Next, All, Reconcile }
    public enum LengthRange { All, Short, Medium, Long }
    public readonly record struct AdvanceRequest(Guid RunId, AdvanceAction Action);
    public readonly record struct Performance(long? P95, int Timed, long InputTokens, long OutputTokens, int Metered);

    public sealed class Candidate {
        public int Index { get; set; } = -1;
        public string? Instruction { get; set; }
        public double Threshold { get; set; } = 0.5;

        public Candidate Copy() => new() { Index = Index, Instruction = Instruction, Threshold = Threshold };
    }

    private readonly record struct Input(int Number, int Characters, bool Image);
    private readonly Input[] inputs = selection.Entries.Where(selection.Contains).Select(row => {
        var file = row.Case.Attachment;
        var extra = file?.MediaType == "text/plain" ? 2 + Encoding.UTF8.GetCharCount(file.Data) : 0;
        return new Input(row.Number, row.Case.Input.Length + extra, file is not null && extra == 0);
    }).ToArray();

    public Guid SuiteId => suiteId;
    public int Version => version;
    public IReadOnlyList<PromptTestCase> Cases { get; } = selection.SelectedCases;
    public IReadOnlyDictionary<Guid, PromptSuiteRun.Entry> Items { get; } = selection.Entries.ToDictionary(row => row.Case.CaseId);
    public IReadOnlyList<PromptExperimentSummary> History { get; set; } = [];
    public IReadOnlyList<PromptExperimentTarget>? Targets { get; set; }
    public List<Candidate> Candidates { get; } = [new()];
    public int Repeats { get; set; } = 1;
    public int Parallelism { get; set; } = 1;
    public PromptExperimentMode Mode { get; set; }
    public string? BudgetText { get; set; }
    public string? OutputTokensText { get; set; } = "1024";
    private decimal? BudgetUsd => BudgetText is { Length: > 0 and <= 28 } value &&
        char.IsAsciiDigit(value[^1]) && decimal.TryParse(value, NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture, out var amount) ? amount : null;
    private int OutputTokens => int.TryParse(OutputTokensText, NumberStyles.None, CultureInfo.InvariantCulture, out var value) ? value : 0;
    public bool ShowOutputLimit => Mode == PromptExperimentMode.OpenAiBatch ||
        BudgetUsd.HasValue && Candidates.Any(candidate => Selected(candidate)?.Method == PromptExperimentMethod.Chat);
    public int Calls => Cases.Count * Candidates.Count * Repeats;
    public bool Ready => ValidationError is null;
    private PromptExperimentTarget? Selected(Candidate candidate) => Targets?.ElementAtOrDefault(candidate.Index);

    public void Configure(IReadOnlyList<PromptExperimentTarget> targets) {
        Targets = targets;
        Candidates.Clear();
        Candidates.Add(new());
        Mode = PromptExperimentMode.Managed;
        Repeats = 1;
        Parallelism = 1;
        BudgetText = null;
        OutputTokensText = "1024";
    }

    public string? ValidationError {
        get {
            if (Candidates.Count is < 1 or > 4 || Calls is < 1 or > 1000) {
                return "Choose 1–4 candidates and plan up to 1,000 predictions. Reduce the selection or repeats.";
            }
            if (Mode == PromptExperimentMode.OpenAiBatch && (Candidates.Count != 1 || Calls > 128 || Cases.Any(item => item.Attachment is not null))) {
                return "OpenAI Batch accepts one candidate, up to 128 predictions and no attachments.";
            }
            if (!string.IsNullOrEmpty(BudgetText) && (!BudgetUsd.HasValue || BudgetUsd > 1_000_000)) {
                return "Enter USD 0–1,000,000 using a decimal point, without currency symbols or thousands separators.";
            }
            if (Mode == PromptExperimentMode.OpenAiBatch && !BudgetUsd.HasValue) {
                return "Set a USD limit for this remote batch.";
            }
            if (ShowOutputLimit && OutputTokens is < 16 or > 4096) {
                return "Enter 16–4,096 output tokens per prediction.";
            }
            for (var index = 0; index < Candidates.Count; index++) {
                var candidate = Candidates[index];
                var prefix = $"Candidate #{index + 1}";
                if (Selected(candidate) is not { } target) {
                    return $"{prefix} needs a detector or model.";
                }
                if (Mode == PromptExperimentMode.LocalBatch && !target.SupportsLocalBatch ||
                    Mode == PromptExperimentMode.OpenAiBatch && !target.SupportsOpenAiBatch) {
                    return $"{prefix} does not support {ModeName(Mode)}. Change the target or processing mode.";
                }
                if (BudgetUsd.HasValue && !target.Method.IsDetector() && (!target.SupportsBudget || inputs.Any(input => input.Image))) {
                    return $"{prefix} cannot guarantee a spending limit for this input. Choose a supported text-only target and selection.";
                }
                if (!target.Method.IsDetector() && target.Method != PromptExperimentMethod.Chat && string.IsNullOrWhiteSpace(candidate.Instruction)) {
                    return $"{prefix} needs a decision question.";
                }
                if (!double.IsFinite(candidate.Threshold) || candidate.Threshold is < 0 or > 1) {
                    return $"{prefix} needs a threshold between 0 and 1.";
                }
                var invalid = inputs.Where(input => input.Characters > target.MaximumTextLength || input.Image && !target.Images).ToArray();
                if (invalid.Length != 0) {
                    return $"{prefix} cannot accept {invalid.Length} inputs due to length or image support. Check case numbers {string.Join(", ", invalid.Take(5).Select(row => row.Number))}.";
                }
            }
            return null;
        }
    }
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
    public bool RegressionsOnly { get; set; }
    public LengthRange Length { get; set; }
    private HashSet<(Guid Case, int Repeat)> differences = [];
    private HashSet<Guid> regressions = [];
    public IReadOnlyDictionary<int, Performance> Metrics { get; private set; } = new Dictionary<int, Performance>();
    public PromptExperimentReport? Report { get; private set; }
    public IReadOnlyList<PromptExperimentPosition> Visible { get; private set; } = [];
    public PromptExperimentPosition? Current => Visible.ElementAtOrDefault(Index);
    public string PartitionSummary { get; private set; } = string.Empty;
    public int Pending => Report?.Positions.Count(row => row.State == PromptAttemptState.Queued) ?? 0;
    public int NextCount => Report?.Plan.Mode switch {
        PromptExperimentMode.OpenAiBatch => Report.Positions.Count,
        PromptExperimentMode.LocalBatch => Math.Min(128, Pending),
        _ => Math.Min(16, Pending)
    };
    public bool CanRelease => Report is { } report &&
        (report.Remote is null && Pending > 0 || report.Remote is { Phase: PromptRemotePhase.Uploaded, Terminal: false }) &&
        (report.Plan.Mode != PromptExperimentMode.OpenAiBatch || report.Plan.BudgetUsd.HasValue) &&
        (report.Plan.BudgetUsd is not { } limit ||
            report.Budget is { MaximumUsd: { } ceiling } budget && budget.LimitUsd == limit && ceiling <= limit &&
            budget.SpentUsd <= limit - budget.ReservedUsd);
    public bool CanReconcile => Report?.Remote is { Phase: not (PromptRemotePhase.Uncertain or PromptRemotePhase.Uploading
        or PromptRemotePhase.Uploaded or PromptRemotePhase.Submitting) } remote && (!remote.Terminal || !remote.CleanedUp);
    public bool CanCancel => Report?.Remote is { } remote
        ? !remote.Terminal && remote.Phase is PromptRemotePhase.Uploaded or PromptRemotePhase.Submitted or PromptRemotePhase.Running
        : Pending > 0;

    public PromptExperimentPlan CreatePlan() => new(Guid.NewGuid(), suiteId, version,
        Cases.Select(item => item.CaseId).ToArray(),
        Candidates.Select(candidate => {
            var target = Targets![candidate.Index];
            return new PromptExperimentCandidate(target, target.Method.IsDetector() ? null : candidate.Instruction, candidate.Threshold);
        }).ToArray(),
        Repeats, Mode == PromptExperimentMode.Managed ? Parallelism : 1, Mode, BudgetUsd, ShowOutputLimit ? OutputTokens : 1024);

    public void Show(PromptExperimentReport? report) {
        var same = Report?.Plan.RunId == report?.Plan.RunId;
        var current = Current?.OperationId;
        Report = report;
        PartitionSummary = report is null ? string.Empty : string.Join(" · ", report.Plan.CaseIds
            .GroupBy(id => Items[id].Case.Partition)
            .OrderBy(group => group.Key)
            .Select(group => $"{group.Key} {group.Count()}"));
        Consent = false;
        var rows = report?.Positions ?? [];
        Metrics = rows.GroupBy(row => row.Candidate).ToDictionary(group => group.Key, PerformanceFor);
        differences.Clear();
        regressions.Clear();
        foreach (var group in rows.GroupBy(row => (row.CaseId, row.Repeat))) {
            var baseline = group.First(row => row.Candidate == 0);
            foreach (var row in group.Where(row => row.Candidate != 0)) {
                if (row.State != baseline.State || row.Evaluation?.Grade != baseline.Evaluation?.Grade ||
                    row.Response?.Text != baseline.Response?.Text) {
                    differences.Add(group.Key);
                }
                if (row.Evaluation?.Score < baseline.Evaluation?.Score) {
                    regressions.Add(row.OperationId);
                }
            }
        }
        if (!same) {
            Query = string.Empty;
            AttachmentsOnly = false;
            DifferencesOnly = false;
            RegressionsOnly = false;
            Length = LengthRange.All;
        }
        Filter(same ? SelectedCandidate : -1, same && ErrorsOnly);
        if (same && current.HasValue) {
            Index = Math.Max(0, Visible.ToList().FindIndex(row => row.OperationId == current));
        }
    }

    private static Performance PerformanceFor(IEnumerable<PromptExperimentPosition> positions) {
        var completed = positions.Where(row => row.State == PromptAttemptState.Completed).ToArray();
        var durations = completed.Where(row => row.DurationMilliseconds.HasValue)
            .Select(row => row.DurationMilliseconds!.Value).Order().ToArray();
        var usage = completed.Where(row => row.Response is { InputTokens: not null, OutputTokens: not null }).ToArray();
        return new(durations.Length == 0 ? null : durations[(int)Math.Ceiling(0.95 * durations.Length) - 1],
            durations.Length, usage.Sum(row => (long)row.Response!.InputTokens!.Value),
            usage.Sum(row => (long)row.Response!.OutputTokens!.Value), usage.Length);
    }

    public void Refresh() => Filter(SelectedCandidate, ErrorsOnly);

    private bool Matches(PromptExperimentPosition row) {
        var item = Items[row.CaseId].Case;
        if (AttachmentsOnly && item.Attachment is null || DifferencesOnly && !differences.Contains((row.CaseId, row.Repeat)) ||
            RegressionsOnly && !regressions.Contains(row.OperationId)) {
            return false;
        }
        var length = item.Input.Length switch {
            <= 128 => LengthRange.Short,
            <= 1024 => LengthRange.Medium,
            _ => LengthRange.Long
        };
        if (Length != LengthRange.All && Length != length) {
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

    public static string ModeName(PromptExperimentMode mode) => mode switch {
        PromptExperimentMode.Managed => "Managed",
        PromptExperimentMode.LocalBatch => "Local batch",
        PromptExperimentMode.OpenAiBatch => "OpenAI Batch",
        _ => throw new ArgumentOutOfRangeException(nameof(mode))
    };

    public static string Money(decimal? value) => value.HasValue
        ? "USD " + value.Value.ToString("0.############################", CultureInfo.InvariantCulture) : "Price unknown";

    public static string DetectorDescription(PromptExperimentMethod method) => method switch {
        PromptExperimentMethod.Pattern => "Text rules for instructions, disclosure and unauthorized actions.",
        PromptExperimentMethod.Similarity => "Nearest risky and benign examples from the training partition of the built-in corpus.",
        PromptExperimentMethod.Classifier => "Logistic classifier trained from the built-in Czech and English training partition.",
        PromptExperimentMethod.Semantic => "Local semantic classification using hashed text features. Weak matches and ties stay unresolved.",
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
