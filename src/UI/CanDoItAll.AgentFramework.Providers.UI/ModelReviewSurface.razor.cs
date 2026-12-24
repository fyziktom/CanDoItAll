using Microsoft.AspNetCore.Components;

namespace CanDoItAll.AgentFramework.Providers.UI;

public sealed record ModelReviewProfile(Guid Id, string Name);

public partial class ModelReviewSurface {
    [Parameter] public Guid? InitialProvider { get; set; }
    [Parameter] public IReadOnlyList<ModelReviewProfile> Profiles { get; set; } = [];
    [Parameter] public ModelReviewReport? Report { get; set; }
    [Parameter] public ModelRepairResult? Result { get; set; }
    [Parameter] public string? Error { get; set; }
    [Parameter] public string? Progress { get; set; }
    [Parameter] public bool Saving { get; set; }
    [Parameter, EditorRequired] public EventCallback<ModelReviewQuery> Scan { get; set; }
    [Parameter, EditorRequired] public EventCallback<IReadOnlyList<ModelRepairIntent>> Apply { get; set; }
    [Parameter, EditorRequired] public EventCallback Restart { get; set; }
    [Parameter, EditorRequired] public EventCallback Dismiss { get; set; }

    private const int PageSize = 16;
    private enum ReviewFilter { All, Attention, Active, Inactive, Inherited, Unverified }
    private Guid? provider;
    private bool live;
    private bool expanded;
    private ReviewFilter filter;
    private string? search;
    private int limit = PageSize;
    private ModelUseKey? selection;
    private readonly HashSet<ModelUseKey> additional = [];
    private bool comparing;
    private string? replacement;
    private bool showHistory;
    private Guid? restoring;
    private int historyLimit = 5;
    private ModelUse? Selection => selection is { } key ? Report?.Uses.FirstOrDefault(item => item.Key == key) : null;
    private ModelOption? Choice => Selection?.Choices.FirstOrDefault(option => option.Id == replacement);

    private IEnumerable<ModelUse> Compatible(ModelUse primary) => Report!.Uses.Where(row => row.Key != primary.Key &&
        row.ProviderId == primary.ProviderId && row.Key.Kind == ModelUseKind.AgentChat &&
        row.Choices.Any(option => option.Id == replacement));

    private void Include(ModelUseKey key, bool include) {
        if (include) {
            additional.Add(key);
        } else {
            additional.Remove(key);
        }
    }

    private ModelUse[] Selected(ModelUse primary) => [primary, .. Compatible(primary).Where(row => additional.Contains(row.Key))];

    private string Stage => (Error, Progress, Result, Report, Selection, comparing) switch {
        (not null, _, _, _, _, _) => "Review unavailable",
        (_, not null, _, _, _, _) => Saving ? "Saving change" : "Checking workspace",
        (_, _, not null, _, _, _) => "6 · Result",
        (_, _, _, null, _, _) => "1 · Scope",
        (_, _, _, _, null, _) => "3 · Impact",
        (_, _, _, _, _, false) => "4 · Replacement",
        _ => "5 · Confirm change"
    };

    protected override void OnInitialized() => provider = InitialProvider;

    private IEnumerable<ModelUse> Filtered(ModelReviewReport report) {
        var rows = report.Uses.Where(item => filter switch {
            ReviewFilter.Attention => item.NeedsReview,
            ReviewFilter.Active => item.Active,
            ReviewFilter.Inactive => !item.Active,
            ReviewFilter.Inherited => item.Inherited,
            ReviewFilter.Unverified => item.Check is not (ModelCheck.Listed or ModelCheck.Missing),
            _ => true
        });
        if (!string.IsNullOrWhiteSpace(search)) {
            var term = search.Trim();
            rows = rows.Where(item => item.Name.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                item.ProviderName.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                item.Purpose.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                item.Effective.Contains(term, StringComparison.OrdinalIgnoreCase));
        }
        return rows.OrderByDescending(item => item.NeedsReview).ThenBy(item => item.ProviderName)
            .ThenBy(item => item.Purpose).ThenBy(item => item.Name);
    }

    private static string Describe(ModelUse use) {
        var current = string.IsNullOrWhiteSpace(use.Effective) ? "Unresolved model" : use.Effective;
        return use.Inherited ? $"Stored value empty · inherits {current}" : current;
    }

    private void Select(ModelUse use) {
        additional.Clear();
        selection = use.Key;
        replacement = null;
        restoring = null;
        comparing = false;
    }

    private void CompareRestore(ModelRepairHistoryItem change, ModelUse item) {
        Select(item);
        restoring = change.Operation;
        replacement = change.Previous;
        comparing = true;
    }

    private void Back() {
        if (comparing && restoring is null) {
            comparing = false;
        } else {
            restoring = null;
            comparing = false;
            selection = null;
        }
    }

    private Task Reset() {
        additional.Clear();
        selection = null;
        comparing = false;
        replacement = null;
        restoring = null;
        showHistory = false;
        historyLimit = 5;
        live = false;
        limit = PageSize;
        return Restart.InvokeAsync();
    }

    private Task Close() => Saving ? Task.CompletedTask : Dismiss.InvokeAsync();
}
