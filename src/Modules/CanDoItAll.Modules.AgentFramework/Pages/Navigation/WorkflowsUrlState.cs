using CanDoItAll.AgentFramework.Workflows.UI;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Workflows.Abstractions;
using CanDoItAll.AppComponents.Navigation;
using CanDoItAll.SharedKernel;

namespace CanDoItAll.Modules.AgentFramework.Pages.Navigation;

public enum WorkflowsPageDialog {
    RunDetails
}

public sealed record WorkflowsUrlState {
    public WorkflowTab Tab { get; init; } = WorkflowTab.Dashboard;
    public Guid? ProjectId { get; init; }
    public Guid? WorkflowId { get; init; }
    public Guid? RunId { get; init; }
    public WorkflowsPageDialog? Dialog { get; init; }
    public WorkflowCatalogSearchQuery CatalogQuery { get; init; } = new();

    public bool SameSelection(WorkflowsUrlState other)
        => ProjectId == other.ProjectId && WorkflowId == other.WorkflowId && RunId == other.RunId;
}

public sealed class WorkflowsUrlCodec : IUrlStateCodec<WorkflowsUrlState> {
    public const string Path = WorkflowWorkspaceRoute.Catalog;
    public const string TabKey = "tab";
    public const string ProjectKey = WorkflowWorkspaceRoute.ProjectKey;
    public const string WorkflowKey = "workflowId";
    public const string RunKey = WorkflowWorkspaceRoute.RunKey;
    public const string DialogKey = "dialog";
    public const string SearchKey = "q";
    public const string StatusKey = "status";
    public const string BackendKey = "backend";
    public const string CatalogPageKey = "catalogPage";

    public const string NewPath = Path + "/new";
    public static WorkflowsUrlCodec Instance { get; } = new();
    public static WorkflowsUrlCodec NewDraft { get; } = new(null, true);

    public WorkflowsUrlCodec(Guid? definitionId = null, bool newDraft = false) {
        DefinitionId = definitionId;
        IsNewDraft = newDraft;
    }

    public Guid? DefinitionId { get; }
    public bool IsNewDraft { get; }
    public bool IsWorkspace => DefinitionId.HasValue || IsNewDraft;
    public string CanonicalPath => DefinitionId is { } id ? DefinitionPath(id) : IsNewDraft ? NewPath : Path;
    public static string DefinitionPath(Guid id) => WorkflowWorkspaceRoute.ForDefinition(id);

    public static WorkflowsUrlCodec? ForPath(string path) {
        var normalized = path.TrimEnd('/');
        if (normalized.Equals(Path, StringComparison.OrdinalIgnoreCase)) {
            return Instance;
        }
        if (normalized.Equals(NewPath, StringComparison.OrdinalIgnoreCase)) {
            return NewDraft;
        }
        return normalized.StartsWith(Path + "/", StringComparison.OrdinalIgnoreCase)
            && Guid.TryParse(normalized.AsSpan(Path.Length + 1), out var id) ? new(id) : null;
    }

    public static WorkflowsUrlCodec? ForLegacyWorkspace(WorkflowsUrlState state) => state switch {
        { WorkflowId: { } id, Tab: not WorkflowTab.Catalog } => new(id),
        { WorkflowId: null, ProjectId: null, RunId: null, Tab: WorkflowTab.Editor } => NewDraft,
        _ => null
    };

    private WorkflowTab DefaultSection(Guid? runId)
        => runId.HasValue ? WorkflowTab.History : IsWorkspace ? WorkflowTab.Editor : WorkflowTab.Dashboard;

    public static UrlTokenMap<WorkflowTab> Tabs { get; } = new UrlTokenMap<WorkflowTab>(
        (WorkflowTab.Dashboard, "dashboard"),
        (WorkflowTab.Catalog, "workflows"),
        (WorkflowTab.Editor, "editor"),
        (WorkflowTab.History, "history"),
        (WorkflowTab.Analytics, "analytics")).WithAliases(("catalog", WorkflowTab.Catalog));

    public static UrlTokenMap<WorkflowsPageDialog> Dialogs { get; } = new((WorkflowsPageDialog.RunDetails, "run-details"));
    private static readonly UrlTokenMap<WorkflowLifecycleStatus> Statuses = new((WorkflowLifecycleStatus.Draft, "draft"),
        (WorkflowLifecycleStatus.Active, "active"), (WorkflowLifecycleStatus.Suspended, "suspended"), (WorkflowLifecycleStatus.Archived, "archived"));
    private static readonly UrlTokenMap<WorkflowRuntimeBackendKind> Backends = new((WorkflowRuntimeBackendKind.InProcess, "in-process"),
        (WorkflowRuntimeBackendKind.DurableTask, "durable-task"), (WorkflowRuntimeBackendKind.AzureFunctions, "azure-functions"));
    public IReadOnlyList<string> Keys { get; } = [TabKey, ProjectKey, WorkflowKey, RunKey, DialogKey, SearchKey, StatusKey, BackendKey, CatalogPageKey];

    public WorkflowsUrlState Read(UrlQuery query) {
        ArgumentNullException.ThrowIfNull(query);
        var runId = IsNewDraft ? null : query.GetId(RunKey);
        var tab = NormalizeTab(query.GetToken(TabKey, Tabs, DefaultSection(runId)));
        return new() {
            Tab = tab,
            CatalogQuery = !IsWorkspace && tab == WorkflowTab.Catalog
                ? new(query.GetText(SearchKey, WorkflowCatalogPresentation.MaximumSearchLength), query.GetToken(StatusKey, Statuses),
                    query.GetPage(CatalogPageKey) - 1, preferredBackend: query.GetToken(BackendKey, Backends)) : new(),
            ProjectId = IsNewDraft ? null : query.GetId(ProjectKey),
            WorkflowId = IsNewDraft ? null : DefinitionId ?? query.GetId(WorkflowKey),
            RunId = runId,
            Dialog = runId is null ? null : query.GetToken(DialogKey, Dialogs)
        };
    }

    public void Write(WorkflowsUrlState state, UrlQueryWriter query) {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(query);
        query.Token(TabKey, NormalizeTab(state.Tab), Tabs, DefaultSection(state.RunId));
        query.Id(ProjectKey, state.ProjectId);
        if (!DefinitionId.HasValue && !IsNewDraft) {
            query.Id(WorkflowKey, state.WorkflowId);
        }
        query.Id(RunKey, state.RunId);
        if (state.RunId is not null) {
            query.Token(DialogKey, state.Dialog, Dialogs);
        }
        if (!IsWorkspace && state.Tab == WorkflowTab.Catalog) {
            query.Text(SearchKey, state.CatalogQuery.Text);
            query.Token(StatusKey, state.CatalogQuery.Status, Statuses);
            query.Token(BackendKey, state.CatalogQuery.PreferredBackend, Backends);
            query.Page(CatalogPageKey, state.CatalogQuery.PageIndex + 1);
        }
    }
    private WorkflowTab NormalizeTab(WorkflowTab tab)
        => IsNewDraft || DefinitionId.HasValue && tab is WorkflowTab.Dashboard or WorkflowTab.Catalog ? WorkflowTab.Editor : tab;
}
