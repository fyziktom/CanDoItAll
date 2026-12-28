using CanDoItAll.AgentFramework.WorkflowAuthoring.UI;
using CanDoItAll.Editing;
using CanDoItAll.Infrastructure.Editing;
using CanDoItAll.Modules.AgentFramework.Pages.Authoring;
using CanDoItAll.AgentFramework.UI.Chat;
using Microsoft.Extensions.Logging;
using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Workflows.Abstractions;
using CanDoItAll.AgentFramework.Workflows.Templates;
using CanDoItAll.Components.BaseLib;
using CanDoItAll.Components.CanvasLib;
using CanDoItAll.Modules.AgentFramework.Pages.Components;
using CanDoItAll.Modules.Security;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.SharedKernel;
using Microsoft.AspNetCore.Components;
using System.Text.Json;
using System.Collections.Immutable;
using CanDoItAll.AgentFramework.Workflows.UI;
using CanDoItAll.AppComponents.Navigation;
using CanDoItAll.Modules.AgentFramework.Pages.Navigation;

namespace CanDoItAll.Modules.AgentFramework.Pages;

public partial class WorkflowsPage : IDisposable, IAsyncDisposable {
    [CascadingParameter] public CanDoItAll.AppComponents.WorkbenchDraftSlot? DraftSlot { get; set; }

    private const int HistoryRunPageSize = 8;
    private const int HistoryEventPageSize = 8;
    private const int DashboardTabIndex = 0;
    private const int WorkflowsTabIndex = 1;
    private const int EditorTabIndex = 2;
    private const int HistoryTabIndex = 3;
    private const int AnalyticsTabIndex = 4;
    private static readonly string[] RunResultPreviewPropertyNames =
    [
        "summary",
        "markdown",
        "notes",
        "message"
    ];

    [Inject]
    public IWorkflowCatalogService CatalogService { get; set; } = default!;

    [Inject] public WorkflowCatalogReader CatalogReader { get; set; } = default!;
    [Inject] public WorkflowChanges Changes { get; set; } = default!;
    [Inject] public EditingChangeFeed ChangeFeed { get; set; } = default!;
    [Inject] public IEditingUiAccess EditingAccess { get; set; } = default!;
    [Inject] public ILogger<EditingObservation> ObservationLogger { get; set; } = default!;

    [Inject]
    public IWorkflowComponentLibraryService ComponentLibrary { get; set; } = default!;

    [Inject]
    public IWorkflowExecutorCatalog ExecutorCatalog { get; set; } = default!;

    [Inject]
    public IWorkflowSettingsService SettingsService { get; set; } = default!;

    [Inject]
    public IWorkflowTestRunner TestRunner { get; set; } = default!;

    [Inject]
    public IWorkflowStructureAuthorityFactory StructureAuthority { get; set; } = default!;

    [Inject]
    public WorkflowExampleCatalogSeedService ExampleCatalogSeedService { get; set; } = default!;

    [Inject]
    public WorkflowTemplatePackLoader TemplatePackLoader { get; set; } = default!;

    [Inject]
    public WorkflowTemplateDraftService TemplateDrafts { get; set; } = default!;

    [Inject]
    public IWorkflowRuntimeManager RuntimeManager { get; set; } = default!;

    [Inject]
    public IWorkflowExternalResponseService ExternalResponseService { get; set; } = default!;

    [Inject]
    public IWorkflowExternalResponsePageActorContextProvider ExternalResponseActorContextProvider { get; set; } = default!;

    [Inject]
    public IWorkflowRunStore RunStore { get; set; } = default!;

    [Inject]
    public IWorkflowAnalyticsQueryService AnalyticsQueryService { get; set; } = default!;

    [Inject]
    public IWorkflowOverviewQueryService OverviewQueryService { get; set; } = default!;

    [Inject]
    public IProjectStructureRuntimeGateway ProjectStructureGateway { get; set; } = default!;

    [Inject]
    public NavigationManager Navigation { get; set; } = default!;

    [Inject]
    public ILogger<WorkflowsPage> Logger { get; set; } = default!;

    [Inject]
    public NotificationService NotificationService { get; set; } = default!;

    [Inject]
    public IAgentChatLauncher AgentChatLauncher { get; set; } = default!;

    [Inject]
    public IAgentFrameworkWorkspaceService AgentWorkspaceService { get; set; } = default!;

    [Inject]
    private IAppNavigationHistory NavigationHistory { get; set; } = default!;

    private IReadOnlyList<WorkflowCatalogItem> definitions = [];
    private WorkflowCatalogItem? selectedCatalogItem;
    private WorkflowHeadObservation? headObservation;
    private WorkflowCatalogSearchQuery catalogQuery = new();
    private long catalogFilterRevision;
    private static readonly ImmutableArray<WorkflowCatalogOption> CatalogStatuses = Enum.GetValues<WorkflowLifecycleStatus>()
        .Select(value => new WorkflowCatalogOption((int)value, value.ToString())).ToImmutableArray();
    private static readonly ImmutableArray<WorkflowCatalogOption> CatalogBackends = Enum.GetValues<WorkflowRuntimeBackendKind>()
        .Select(value => new WorkflowCatalogOption((int)value, WorkflowBackendDisplay.Label(value))).ToImmutableArray();
    private int catalogTotalCount;
    private int catalogTotalPages;
    private long catalogReadGeneration;
    private readonly CancellationTokenSource catalogLifetime = new();
    private CancellationTokenSource catalogReadCancellation = new();
    private string? catalogPrincipalStamp;
    private EditingObservation? catalogObservation;
    private Task? catalogObservationStart;
    private bool catalogRefreshPending;
    private bool catalogObservationRetired;
    private EditingObservation? componentObservation;
    private Task? componentObservationStart;
    private long componentChangeGeneration;
    private bool componentLibraryRefreshRequired;
    private string catalogReadError = string.Empty;
    private WorkflowDraftInspection? draftInspection;
    private string draftInspectionError = string.Empty;
    private IReadOnlyList<LlmCallComponent> components = [];
    private IReadOnlyList<WorkflowProviderOption> providerOptions = [];
    private IReadOnlyList<WorkflowRunSnapshot> runs = [];
    private IReadOnlyList<WorkflowEventRecord> runEvents = [];
    private IReadOnlyList<WorkflowArtifactRecord> artifacts = [];
    private IReadOnlyList<WorkflowExternalRequestRecord> pendingRequests = [];
    private IReadOnlyList<WorkflowValidationIssue> validationIssues = [];
    private AgentDefinition? workflowCuratorAgent;
    private WorkflowTemplatePack? templatePack;
    private WorkflowTemplateDefinition? selectedTemplate;
    private WorkflowTemplateDefinition? templatePreviewTemplate;
    private WorkflowDefinition? templatePreviewDefinition;
    private LlmCallComponent? templatePreviewComponent;
    private WorkflowSettings settings = WorkflowSettings.Default;
    private WorkflowId? selectedDefinitionId;
    private WorkflowDefinition? selectedDefinition;
    private WorkflowRunSnapshot? selectedRun;
    private WorkflowAgentChatProjectSelection? selectedRouteProject;
    private WorkflowAgentChatNodeSelection? selectedCanvasNode;
    private WorkflowRunSnapshot? runDetail;
    private WorkflowEventRecord? eventDetail;
    private IReadOnlyList<WorkflowEventRecord> runDetailEvents = [];
    private IReadOnlyList<WorkflowArtifactRecord> runDetailArtifacts = [];
    private WorkflowTestRunResult? testResult;
    private string testInputJson = WorkflowPreviewInputSupport.DefaultInputJson;
    private bool hasEditedTestInput;
    private WorkflowPreviewInputState previewInputState = new();
    private IReadOnlyList<WorkflowPreviewProject> previewProjectOptions = [];
    private string previewInputErrorMessage = string.Empty;
    private string templateSearchText = string.Empty;
    private string templateCatalogueErrorMessage = string.Empty;
    private string templatePreviewErrorMessage = string.Empty;
    private WorkflowDraftCreationUnknownException? draftCreationUnknown;
    private string errorMessage = string.Empty;
    private int activeWorkflowTabIndex;
    private int historyRunPageIndex;
    private int historyRunTotalCount;
    private int historyEventPageIndex;
    private int historyEventTotalCount;
    private bool isLoading = true;
    private bool isBusy;
    private bool isOpeningWorkflowCurator;
    private bool isRunningTest;
    private bool isPreparingTest;
    private Task? definitionLoadTask;
    private ImmutableArray<WorkflowStarterProvider> starterProviders = [];
    private bool isPreviewInputDialogOpen;
    private bool isTemplateCatalogueDialogOpen;
    private bool isTemplateCatalogueLoading;
    private bool isTemplatePreviewDialogOpen;
    private bool componentLibraryLoaded;
    private bool historyLoaded;
    private bool selectedDefinitionDetailLoaded;
    private bool selectedDefinitionDetailUnavailable;
    private bool isDefinitionSelectionLoading;
    private bool isRunsPageLoading;
    private bool isRunSelectionLoading;
    private bool hasRouteIdentityFailure;
    private long selectedDefinitionGeneration;
    private long runPageGeneration;
    private long selectedRunGeneration;
    private WorkflowRunId? selectedRunRequestId;
    private long analyticsRefreshVersion;
    private long pageLoadGeneration;
    private UrlStateBinding<WorkflowsUrlState> url = default!;
    private AgentChatNavigationIdentity routeIdentity;
    private AgentChatNavigationIdentity selectedDefinitionNavigation;
    private Task? componentLibraryLoadTask;
    private Task? workflowCuratorResolutionTask;

    private AgentChatContextSurface AgentChatSurface
        => AgentFrameworkWorkflowsChatContextBuilder.Build(
            AgentFrameworkWorkflowsChatContextBuilder.ResolveView(activeWorkflowTabIndex),
            definitions.Count,
            CurrentDefinitionId,
            SelectedDefinitionSummary,
            selectedDefinition,
            selectedRun,
            historyLoaded,
            historyRunTotalCount,
            pendingRequests.Count,
            artifacts.Count,
            validationIssues.Count,
            selectedCanvasNode,
            selectedRouteProject);

    private WorkflowsUrlState route => url.State;

    private AgentChatNavigationIdentity ChatNavigationIdentity => !routeIdentity.IsEmpty && CreateRouteIdentity(route) == routeIdentity
        ? AgentChatNavigationIdentity.CreateForLocation(Navigation.BaseUri, Navigation.Uri, boundCodec.OwnedValues(route))
        : default;

    private AgentChatNavigationIdentity CreateRouteIdentity(WorkflowsUrlState state)
        => AgentChatNavigationIdentity.CreateForLocation(
            Navigation.BaseUri,
            new Uri(Navigation.Uri).GetLeftPart(UriPartial.Path),
            [
                new(WorkflowsUrlCodec.ProjectKey, state.ProjectId?.ToString("D")),
                new(WorkflowsUrlCodec.WorkflowKey, boundCodec.DefinitionId.HasValue ? null : state.WorkflowId?.ToString("D")),
                new(WorkflowsUrlCodec.RunKey, state.RunId?.ToString("D"))
            ]);

    private Task HandleCanvasSelectedNodeChangedAsync(WorkflowAgentChatNodeSelection? selection) {
        selectedCanvasNode = selection;
        return Task.CompletedTask;
    }

    private AgentChatContextAccessState AgentChatAccessState
        => hasRouteIdentityFailure || IsAgentChatSelectedDefinitionDetailUnavailable
            ? AgentChatContextAccessState.Failed
            : isLoading || IsAgentChatSelectedDefinitionDetailPending || isDefinitionSelectionLoading || isRunsPageLoading || isRunSelectionLoading || isBusy
                ? AgentChatContextAccessState.Loading
                : AgentChatContextAccessState.Ready;

    private WorkflowId? CurrentDefinitionId => selectedDefinition?.Id ?? selectedDefinitionId;

    private WorkflowCatalogItem? SelectedDefinitionSummary
        => CurrentDefinitionId is { } definitionId
            ? definitions.FirstOrDefault(definition => definition.Id == definitionId)
                ?? (selectedCatalogItem?.Id == definitionId ? selectedCatalogItem : null)
            : null;

    private string WorkflowCuratorDisplayName
        => workflowCuratorAgent?.Name ?? WorkflowCuratorAgentIdentity.DefaultDisplayName;

    private string WorkflowCuratorAvatarImageUrl
        => workflowCuratorAgent?.AvatarImageUrl ?? WorkflowCuratorAgentIdentity.DefaultAvatarImageUrl;

    private string SelectedDefinitionTitle => selectedDefinition?.Name ?? SelectedDefinitionSummary?.Name ?? "Workflow detail";

    private bool IsSelectedDefinitionDetailPending
        => CurrentDefinitionId.HasValue && !selectedDefinitionDetailLoaded && !selectedDefinitionDetailUnavailable;

    private bool IsSelectedDefinitionDetailUnavailable
        => CurrentDefinitionId.HasValue && selectedDefinition is null && selectedDefinitionDetailUnavailable;

    private bool IsAgentChatSelectedDefinitionDetailPending
        => WorkflowTabRequiresDefinitionDetail(activeWorkflowTabIndex) && IsSelectedDefinitionDetailPending;

    private bool IsAgentChatSelectedDefinitionDetailUnavailable
        => WorkflowTabRequiresDefinitionDetail(activeWorkflowTabIndex) && IsSelectedDefinitionDetailUnavailable;

    private long EditorDefinitionKey => targetGeneration;

    private string ComponentCountText => componentLibraryLoaded ? components.Count.ToString() : "-";

    private bool ShowCatalogHistory => !IsDefinitionWorkspace && route.WorkflowId is null && route.RunId is null;
    private string HistoryRunCountText => historyLoaded ? historyRunTotalCount.ToString() : "-";

    private string PendingRequestCountText => historyLoaded ? pendingRequests.Count.ToString() : "-";

    private IReadOnlyList<WorkflowTemplateDefinition> WorkflowTemplates => templatePack?.Workflows ?? [];

    private string WorkflowTemplateSeedText => templatePack?.Manifest.SeedVersion ?? "-";

    private IReadOnlyList<WorkflowTemplateDefinition> FilteredWorkflowTemplates {
        get {
            if (templatePack is null) {
                return [];
            }

            if (string.IsNullOrWhiteSpace(templateSearchText)) {
                return templatePack.Workflows;
            }

            var query = templateSearchText.Trim();
            return templatePack.Workflows
                .Where(template => WorkflowTemplateMatchesSearch(template, query))
                .ToArray();
        }
    }

    private WorkflowTemplateDefinition? SelectedWorkflowTemplate {
        get {
            var templates = FilteredWorkflowTemplates;
            if (selectedTemplate is not null &&
                templates.Any(template => IsSameWorkflowTemplate(template, selectedTemplate))) {
                return selectedTemplate;
            }

            return templates.FirstOrDefault();
        }
    }

    private string ValidationText
        => selectedDefinitionDetailUnavailable
            ? "Unavailable"
            : selectedDefinitionId.HasValue && !selectedDefinitionDetailLoaded
            ? "Deferred"
            : validationIssues.Count == 0 ? "Valid" : $"{validationIssues.Count} issue(s)";

    private string ValidationTone
        => selectedDefinitionDetailUnavailable
            ? "warning"
            : selectedDefinitionId.HasValue && !selectedDefinitionDetailLoaded
            ? "neutral"
            : validationIssues.Count == 0 ? "success" : "warning";

    private string RunText => !historyLoaded ? "History deferred" : selectedRun is null ? "No run selected" : selectedRun.State.ToString();

    private string RunTone => !historyLoaded || selectedRun is null ? "neutral" : ResolveRunTone(selectedRun.State);

    private long presentationRevision;
    private bool disposed;
    private long tabGeneration;
    private bool editorVisited;
    private long targetGeneration;
    private long overlayGeneration;
    private long templateGeneration;
    private long effectSequence;
    private long? activeTestOperation;
    private bool previewAdmissionUnknown;
    public WorkflowRunSnapshot? AcceptedPreviewRun { get; private set; }
    public WorkflowRunId? UnconfirmedPreviewRunId { get; private set; }
    private CancellationTokenSource pageReadCancellation = new();
    private CancellationTokenSource selectionReadCancellation = new();
    private CancellationTokenSource runReadCancellation = new();
    private CancellationTokenSource overlayReadCancellation = new();
    private readonly CancellationTokenSource lifetimeCancellation = new();
    private CancellationTokenSource editorCancellation = new();
    private bool runUnavailable;
    private readonly Dictionary<(WorkflowExternalRequestId Id, WorkflowExternalRequestVersion Version), string> responseDrafts = [];
    private readonly HashSet<(WorkflowExternalRequestId Id, WorkflowExternalRequestVersion Version)> respondingRequests = [];

    private WorkflowShellPresentation ShellPresentation => new() {
        StarterProviders = starterProviders,
        Revision = presentationRevision,
        ActiveTab = (WorkflowTab)activeWorkflowTabIndex,
        IsWorkspace = IsDefinitionWorkspace,
        IsNewDraft = boundCodec.IsNewDraft,
        IsLoading = isLoading,
        IsBusy = isBusy || isLoading,
        CreationBlocked = draftCreationUnknown is not null,
        Recovery = draftCreationUnknown is { } unconfirmed ? new(unconfirmed.WorkflowId.Value, unconfirmed.ComponentId.Value,
            draftInspection?.Definition?.VersionId.Value, draftInspection?.Definition?.Name, draftInspection?.Component?.Name,
            draftInspection is not null, draftInspectionError) : null,
        ErrorMessage = draftCreationUnknown is { } unknown ? $"{errorMessage} {unknown.Message}".Trim() : errorMessage,
        DefinitionCount = catalogTotalCount.ToString(),
        ComponentCount = ComponentCountText,
        RunCount = HistoryRunCountText,
        PendingCount = PendingRequestCountText,
        Backend = WorkflowBackendDisplay.Label(settings.DefaultRuntimePolicy.PreferredBackend),
        EditorTitle = SelectedDefinitionTitle,
        EditorLoading = IsSelectedDefinitionDetailPending,
        EditorUnavailable = hasRouteIdentityFailure || IsSelectedDefinitionDetailUnavailable
    };

    private WorkflowCatalogPresentation CatalogPresentation => new() {
        Revision = presentationRevision,
        FilterRevision = catalogFilterRevision,
        IsBusy = isBusy || isLoading,
        DefinitionCount = catalogTotalCount,
        Search = catalogQuery.Text ?? string.Empty,
        Status = new((int?)catalogQuery.Status, CatalogStatuses),
        Backend = new((int?)catalogQuery.PreferredBackend, CatalogBackends),
        Cards = definitions.Select(item => new WorkflowCatalogCard(item.Id.Value, item.Name, item.Description,
            new(item.Status.ToString(), WorkflowLifecycleDisplay.Tone(item.Status)), WorkflowBackendDisplay.Label(item.PreferredBackend),
            FormatDate(item.UpdatedAtUtc), item.Tags.ToImmutableArray())).ToImmutableArray(),
        Page = new(catalogQuery.PageIndex, catalogTotalPages, catalogTotalCount,
            $"Page {catalogQuery.PageIndex + 1} of {Math.Max(1, catalogTotalPages)} · {catalogTotalCount} workflows"),
        ReadError = catalogReadError,
        ShowDetails = route.Tab == WorkflowTab.Catalog && route.WorkflowId.HasValue,
        Tree = WorkflowDefinitionTreeNodes.Select(MapTreeEntry).ToImmutableArray(),
        Definition = selectedDefinition is { } definition
            ? new(definition.Id.Value, definition.Name, definition.Description, definition.Status.ToString(),
                WorkflowBackendDisplay.Label(definition.RuntimePolicy.PreferredBackend), definition.Graph.Nodes.Count,
                definition.Graph.Edges.Count, definition.Status == WorkflowLifecycleStatus.Draft) { Tags = SelectedDefinitionSummary?.Tags.ToImmutableArray() ?? [] }
            : SelectedDefinitionSummary is { } summary
                ? new(summary.Id.Value, summary.Name, summary.Description, summary.Status.ToString(),
                    WorkflowBackendDisplay.Label(summary.PreferredBackend), 0, 0, false) { Tags = summary.Tags.ToImmutableArray() }
                : null,
        DetailLoading = IsSelectedDefinitionDetailPending,
        DetailUnavailable = hasRouteIdentityFailure || IsSelectedDefinitionDetailUnavailable,
        ValidationText = ValidationText,
        ValidationTone = ValidationTone,
        Issues = validationIssues.Select(issue => new WorkflowValidationView(issue.Code.ToString(), FormatWorkflowMessage(issue.Message))).ToImmutableArray(),
        SettingsSummary = BuildSettingsSummary()
    };

    private WorkflowHistoryPresentation HistoryPresentation => new() {
        Revision = presentationRevision,
        IsBusy = isBusy || isLoading,
        IsLoading = isRunsPageLoading || isRunSelectionLoading,
        RunUnavailable = runUnavailable,
        CanTest = !previewAdmissionUnknown && CurrentDefinitionId.HasValue && !selectedDefinitionDetailUnavailable && !hasRouteIdentityFailure && !isBusy && !isLoading,
        IsRunningTest = isRunningTest || isPreparingTest,
        TestInputJson = testInputJson,
        TestSucceeded = testResult?.Succeeded,
        TestMessage = testResult is null ? "" : FormatWorkflowMessage(testResult.ErrorMessage),
        RunText = RunText,
        RunTone = RunTone,
        SelectedRun = selectedRun is null ? null : MapRun(selectedRun),
        Runs = runs.Select(MapRun).ToImmutableArray(),
        Events = runEvents.Select(item => new WorkflowEventView(item.Id, item.Kind.ToString(),
            ResolveEventTone(item.Kind), FormatDate(item.CreatedAtUtc), Truncate(ResolveEventDisplayMessage(item), 140))).ToImmutableArray(),
        Artifacts = artifacts.Select(item => new WorkflowArtifactView(item.Name, item.Kind.ToString(), item.ContentType,
            FormatWorkflowMessage(item.Summary))).ToImmutableArray(),
        Requests = pendingRequests.Select(item => new WorkflowRequestView(item.Id.Value, item.Kind.ToString(), item.EventName,
            WorkflowEventPresentationPolicy.Bound(item.RequestJson), ResponseDraft(item), respondingRequests.Contains((item.Id, item.Version)))).ToImmutableArray(),
        RunPage = new(historyRunPageIndex, HistoryRunTotalPages, historyRunTotalCount,
            FormatPageLabel(historyRunPageIndex, HistoryRunTotalPages, historyRunTotalCount, "runs")),
        EventPage = new(historyEventPageIndex, HistoryEventTotalPages, historyEventTotalCount,
            FormatPageLabel(historyEventPageIndex, HistoryEventTotalPages, historyEventTotalCount, "events"))
    };

    private WorkflowTemplatePresentation TemplatePresentation => new() {
        Revision = presentationRevision,
        IsLoading = isTemplateCatalogueLoading,
        ErrorMessage = templateCatalogueErrorMessage,
        Search = templateSearchText,
        Seed = WorkflowTemplateSeedText,
        TotalCount = WorkflowTemplates.Count,
        Templates = FilteredWorkflowTemplates.Select(MapTemplate).ToImmutableArray(),
        Selected = SelectedWorkflowTemplate is { } template ? MapTemplate(template) : null
    };

    private static WorkflowTreeEntry MapTreeEntry(TreeViewNode node) => new(new(node.Id), node.Text, node.Icon,
        node.IsExpanded, node.IsSelected, node.Children.Select(MapTreeEntry).ToImmutableArray(), node.Tooltip,
        node.IsDisabled, node.IsSelectable, node.BadgeText, node.DataTestId, node.ChildrenDataTestId);

    private WorkflowRunView MapRun(WorkflowRunSnapshot run) => new(run.RunId.Value, run.State.ToString(),
        ResolveRunTone(run.State), WorkflowBackendDisplay.Label(run.Backend), FormatDate(run.UpdatedAtUtc), Truncate(ResolveRunDisplaySummary(run), 120),
        selectedRun?.RunId == run.RunId, !IsTerminalRun(run));

    private WorkflowTemplateView MapTemplate(WorkflowTemplateDefinition template) => new(new(template.Key), template.Name,
        template.Description, BuildTemplateNodeKindSummary(template), template.Graph.Nodes.Count, template.Graph.Edges.Count,
        template.InputParameters.Count, templatePack is null ? "-" : WorkflowBackendDisplay.Label(templatePack.RuntimePolicy.PreferredBackend),
        template.InputParameters.Take(4).Select(input => new WorkflowTemplateInput(input.Label, input.Description,
            input.Key, input.Kind.ToString(), input.Required)).ToImmutableArray(),
        SelectedWorkflowTemplate is { } selected && IsSameWorkflowTemplate(template, selected));

    private string ResponseDraft(WorkflowExternalRequestRecord request)
        => responseDrafts.GetValueOrDefault((request.Id, request.Version), "{\"approved\":true}");

    private async Task HandleIntentAsync(WorkflowIntent intent) {
        if (disposed || intent.Action != WorkflowAction.ChangeTab && intent.Revision != presentationRevision) {
            return;
        }

        switch (intent.Action) {
            case WorkflowAction.InspectUnconfirmedDraft:
                await InspectUnconfirmedDraftAsync();
                break;
            case WorkflowAction.OpenInspectedDraft:
                await OpenInspectedDraftAsync();
                break;
            case WorkflowAction.Refresh:
                await RefreshAsync();
                break;
            case WorkflowAction.CatalogSearch:
                await ApplyCatalogQueryAsync(new(intent.Text, catalogQuery.Status, pageSize: catalogQuery.PageSize, preferredBackend: catalogQuery.PreferredBackend));
                break;
            case WorkflowAction.CatalogStatus when !intent.FilterOption.HasValue || CatalogStatuses.Any(option => option.Id == intent.FilterOption):
                await ApplyCatalogQueryAsync(new(intent.Text, (WorkflowLifecycleStatus?)intent.FilterOption, pageSize: catalogQuery.PageSize, preferredBackend: catalogQuery.PreferredBackend));
                break;
            case WorkflowAction.CatalogBackend when !intent.FilterOption.HasValue || CatalogBackends.Any(option => option.Id == intent.FilterOption):
                await ApplyCatalogQueryAsync(new(intent.Text, catalogQuery.Status, pageSize: catalogQuery.PageSize, preferredBackend: (WorkflowRuntimeBackendKind?)intent.FilterOption));
                break;
            case WorkflowAction.ClearCatalogFilters:
                await ApplyCatalogQueryAsync(new(pageSize: catalogQuery.PageSize));
                break;
            case WorkflowAction.CatalogPage when intent.Delta is -1 or 1:
                var nextPage = catalogQuery.PageIndex + intent.Delta;
                if (nextPage >= 0 && nextPage < catalogTotalPages) {
                    await ApplyCatalogQueryAsync(catalogQuery.WithPage(nextPage));
                }
                break;
            case WorkflowAction.CancelStarter:
                starterProviders = [];
                break;
            case WorkflowAction.SelectStarterProvider when intent.TargetId is { } id && starterProviders.Any(choice => choice.Id == id):
                starterProviders = [];
                await CreateStarterWorkflowAsync(id);
                break;
            case WorkflowAction.CreateStarter:
                await CreateStarterWorkflowAsync(null);
                break;
            case WorkflowAction.OpenAgents:
                OpenAgents();
                break;
            case WorkflowAction.ChangeTab:
                await HandleWorkflowTabChangedAsync((int)intent.Tab);
                break;
            case WorkflowAction.SelectDefinition when intent.TreeKey is { } key:
                await HandleWorkflowTreeSelectAsync(key.Value);
                break;
            case WorkflowAction.SelectDefinition when intent.TargetId is { } detailId && definitions.Any(item => item.Id.Value == detailId):
                await SelectCatalogItemAsync(new(detailId));
                break;
            case WorkflowAction.OpenTemplates:
                await OpenTemplateCatalogueDialogAsync();
                break;
            case WorkflowAction.OpenDefinition when intent.TargetId is { } target && !hasRouteIdentityFailure &&
                (target == CurrentDefinitionId?.Value || definitions.Any(item => item.Id.Value == target)):
                var context = route with { Tab = WorkflowTab.Editor, ProjectId = target == CurrentDefinitionId?.Value ? route.ProjectId : null, RunId = null, Dialog = null };
                OpenWorkspace(new WorkflowsUrlCodec(target).Href(WorkflowsUrlCodec.DefinitionPath(target), context));
                break;
            case WorkflowAction.NewDraft:
                OpenWorkspace(WorkflowsUrlCodec.NewPath);
                break;
            case WorkflowAction.CloseDefinition:
                url.Navigate(route with { WorkflowId = null, ProjectId = null, RunId = null, Dialog = null }, UrlHistoryMode.Replace);
                routeIdentity = CreateRouteIdentity(route);
                ClearSelectedDefinitionState();
                break;
            case WorkflowAction.Publish when intent.TargetId == CurrentDefinitionId?.Value:
                await PublishSelectedDefinitionAsync();
                break;
            case WorkflowAction.TestInputChanged:
                testInputJson = intent.Text ?? "";
                hasEditedTestInput = true;
                break;
            case WorkflowAction.RunTest:
                await RunSelectedWorkflowAsync();
                break;
            case WorkflowAction.CancelRun when intent.TargetId == selectedRun?.RunId.Value:
                await CancelSelectedRunAsync();
                break;
            case WorkflowAction.SelectRun when runs.FirstOrDefault(run => run.RunId.Value == intent.TargetId) is { } run:
                await SelectRunFromIntentAsync(run);
                break;
            case WorkflowAction.RunDetails when runs.FirstOrDefault(run => run.RunId.Value == intent.TargetId) is { } run:
                await OpenRunDetailsAsync(run);
                break;
            case WorkflowAction.EventDetails when runEvents.FirstOrDefault(item => item.Id == intent.TargetId) is { } item:
                OpenEventDetailDialog(item);
                break;
            case WorkflowAction.RunPage:
                await ChangeRunPageAsync(intent.Delta);
                break;
            case WorkflowAction.EventPage:
                await ChangeEventPageAsync(intent.Delta);
                break;
            case WorkflowAction.ResponseChanged when pendingRequests.FirstOrDefault(request => request.Id.Value == intent.TargetId) is { } request:
                if (intent.Text?.Length > WorkflowRequestView.MaximumJsonLength) {
                    errorMessage = "The response is too long. Limit response JSON to 16,384 characters.";
                    break;
                }
                responseDrafts[(request.Id, request.Version)] = intent.Text ?? "";
                break;
            case WorkflowAction.Respond when pendingRequests.FirstOrDefault(request => request.Id.Value == intent.TargetId) is { } request:
                await RespondToRequestAsync(request);
                break;
            case WorkflowAction.TemplateSearch:
                HandleWorkflowTemplateSearchChanged(new() { Value = intent.Text });
                break;
            case WorkflowAction.SelectTemplate when WorkflowTemplates.FirstOrDefault(item => item.Key == intent.TemplateKey?.Value) is { } template:
                SelectWorkflowTemplate(template);
                break;
            case WorkflowAction.PreviewTemplate when WorkflowTemplates.FirstOrDefault(item => item.Key == intent.TemplateKey?.Value) is { } template:
                await OpenTemplatePreviewDialogAsync(template);
                break;
        }
    }

    private IReadOnlyList<TreeViewNode> WorkflowDefinitionTreeNodes
        => WorkflowDefinitionTreeNodeBuilder.Build(
            definitions,
            CurrentDefinitionId);

    private int HistoryRunTotalPages => CalculateTotalPages(historyRunTotalCount, HistoryRunPageSize);

    private int HistoryEventTotalPages => CalculateTotalPages(historyEventTotalCount, HistoryEventPageSize);

    protected override void OnInitialized() => BindLocation();

    private Task EnsureCatalogObservationAsync() => catalogObservationStart ??= StartCatalogObservationAsync();

    private async Task StartCatalogObservationAsync() {
        var observation = new EditingObservation(ChangeFeed, EditingAccess,
            new(Changes.Scope, EditingOwner.WorkflowDefinition), ObservationLogger);
        catalogObservation = observation;
        try {
            await observation.StartAsync(_ => InvokeAsync(async () => {
                await Task.Delay(TimeSpan.FromMilliseconds(150), observation.Lifetime);
                if (isLoading) {
                    catalogRefreshPending = true;
                    return;
                }
                await RefreshVisibleCatalogAsync();
                StateHasChanged();
            }), () => InvokeAsync(() => {
                catalogObservationRetired = true;
                DraftSlot?.Clear();
                catalogReadError = "Workflow updates are unavailable. Reopen this workspace with current access.";
                StateHasChanged();
            }), catalog: true);
            catalogPrincipalStamp = observation.PrincipalStamp;
        } catch (Exception error) {
            catalogObservationRetired = true;
            catalogReadError = "Workflow updates are unavailable. Reopen this workspace with current access.";
            Logger.LogWarning("Workflow catalog observation unavailable for activation {ActivationGeneration}: {FailureType}",
                Changes.Scope.ActivationGeneration, error.GetType().Name);
            throw;
        }
    }

    private void ApplyCatalog(WorkflowCatalogRead read, WorkflowId? observedId) {
        definitions = read.Page.Items.ToImmutableArray();
        selectedCatalogItem = read.Selected;
        headObservation = observedId is { } id ? new(id, read.Selected?.VersionId) : null;
        catalogTotalCount = read.Page.TotalCount;
        catalogTotalPages = read.Page.TotalPages;
        if (catalogQuery.PageIndex != read.Page.PageIndex) {
            SetCatalogQuery(catalogQuery.WithPage(read.Page.PageIndex));
            url.Navigate(route with { CatalogQuery = catalogQuery }, UrlHistoryMode.Replace);
        }
    }

    private bool SetCatalogQuery(WorkflowCatalogSearchQuery query) {
        if (query == catalogQuery) {
            return false;
        }
        catalogQuery = query;
        catalogFilterRevision++;
        return true;
    }

    private async Task ApplyCatalogQueryAsync(WorkflowCatalogSearchQuery query) {
        if (route.Tab == WorkflowTab.Catalog && SetCatalogQuery(query)) {
            url.Navigate(route with { CatalogQuery = query });
            await RefreshVisibleCatalogAsync();
        }
    }

    private async Task RefreshVisibleCatalogAsync() {
        if (disposed || catalogObservationRetired) {
            return;
        }
        var generation = ++catalogReadGeneration;
        RenewRead(ref catalogReadCancellation);
        using var request = CancellationTokenSource.CreateLinkedTokenSource(catalogReadCancellation.Token, catalogLifetime.Token);
        var owner = CaptureOwner();
        var query = catalogQuery;
        try {
            if (catalogObservation is { } observation) {
                await observation.AuthorizeAsync(write: false, request.Token);
            }
            var read = await CatalogReader.ReadAsync(query, owner.DefinitionId, request.Token, ReadAvailableAgentsAsync);
            if (catalogObservation is { } current) {
                await current.AuthorizeAsync(write: false, request.Token);
            }
            if (generation == catalogReadGeneration && Owns(owner)) {
                ApplyCatalog(read, owner.DefinitionId);
                catalogReadError = string.Empty;
            }
        } catch (OperationCanceledException) when (disposed || request.IsCancellationRequested) {
        } catch (Exception error) {
            if (generation == catalogReadGeneration && Owns(owner)) {
                catalogReadError = "The workflow catalog could not be refreshed. Your open workflow is retained.";
                Logger.LogWarning("Workflow catalog read failed for page {PageIndex}, activation {ActivationGeneration}: {FailureType}",
                    query.PageIndex, Changes.Scope.ActivationGeneration, error.GetType().Name);
            }
        }
    }

    protected override async Task OnParametersSetAsync() {
        BindLocation();
        if (RendererInfo.IsInteractive && MoveLegacyWorkspace()) {
            BindLocation();
            if (!IsDefinitionWorkspace) {
                return;
            }
        }
        var change = url.Apply(canonicalize: RendererInfo.IsInteractive);
        if (!change.IsChanged) {
            return;
        }
        var filtersChanged = SetCatalogQuery(change.Current.CatalogQuery);
        if (!RendererInfo.IsInteractive) {
            routeIdentity = CreateRouteIdentity(change.Current);
            activeWorkflowTabIndex = (int)change.Current.Tab;
            return;
        }

        if (!change.IsInitial && change.Previous.SameSelection(change.Current) && !(isLoading && filtersChanged)) {
            if (change.Current.Tab != change.Previous.Tab) {
                await ShowTabAsync((int)change.Current.Tab);
            }
            if (filtersChanged) {
                await RefreshVisibleCatalogAsync();
            }

            await ReconcileRunDetailAsync();
            return;
        }

        routeIdentity = CreateRouteIdentity(change.Current);
        activeWorkflowTabIndex = (int)change.Current.Tab;
        editorVisited = activeWorkflowTabIndex == EditorTabIndex;
        presentationRevision++;
        var navigation = routeIdentity;
        tabGeneration++;
        var current = await RefreshRouteAsync(WorkflowRouteRequest.Create(
            change.Current.ProjectId,
            change.Current.WorkflowId,
            change.Current.RunId), navigation);
        if (!current || hasRouteIdentityFailure) {
            return;
        }

        await EnsureTabRequirementsAsync(activeWorkflowTabIndex, tabGeneration);
        if (!disposed && navigation == routeIdentity) {
            await ReconcileRunDetailAsync();
        }
    }

    private async Task RefreshAsync() {
        if (isBusy) {
            return;
        }
        var owner = CaptureOwner();
        await RefreshVisibleCatalogAsync();
        if (!Owns(owner) || catalogObservationRetired) {
            return;
        }
        if (componentLibraryLoaded) {
            await RefreshComponentLibraryAsync();
            if (!Owns(owner) || catalogObservationRetired) {
                return;
            }
        }
        analyticsRefreshVersion++;
        await EnsureWorkflowCuratorAgentAsync();
        if (activeWorkflowTabIndex == HistoryTabIndex && !ShowCatalogHistory && !hasRouteIdentityFailure) {
            await LoadRunsPageAsync(CurrentDefinitionId, historyRunPageIndex, selectedRun?.RunId);
            await ReconcileRunDetailAsync();
        }
    }

    private async Task<IReadOnlyList<AgentDefinition>> ReadAvailableAgentsAsync(CancellationToken token) {
        try {
            using var grant = await EditingAccess.OpenAsync(new(Changes.Scope, EditingOwner.AgentDefinition), token);
            if (grant.PrincipalStamp != catalogPrincipalStamp) {
                return [];
            }
            await EditingAccess.ValidateAsync(grant, false, token);
            var agents = await AgentWorkspaceService.ListAgentsAsync(includeTemplates: false, cancellationToken: token);
            await EditingAccess.ValidateAsync(grant, false, token);
            return grant.Lifetime.IsCancellationRequested ? [] : agents;
        } catch (UnauthorizedAccessException) {
            return [];
        }
    }

    private async Task<IReadOnlyList<WorkflowNodeBindingOption>> ReadNodeBindingsAsync(WorkflowNodeKind kind, CancellationToken token) {
        var owner = CaptureOwner();
        await AuthorizeCanvasAsync(false, token);
        using var grant = kind == WorkflowNodeKind.AgentStep
            ? await EditingAccess.OpenAsync(new(Changes.Scope, EditingOwner.AgentDefinition), token) : null;
        IReadOnlyList<WorkflowNodeBindingOption> bindings;
        if (grant is not null) {
            if (grant.PrincipalStamp != catalogPrincipalStamp) {
                throw new UnauthorizedAccessException("Reopen the workflow with current agent access.");
            }
            await EditingAccess.ValidateAsync(grant, false, token);
            var agents = await AgentWorkspaceService.ListAgentsAsync(includeTemplates: false, cancellationToken: token);
            bindings = agents.Where(agent => !agent.IsTemplate && agent.Status is AgentLifecycleStatus.Active or AgentLifecycleStatus.Draft)
                .Select(agent => new WorkflowNodeBindingOption(agent.Id, agent.Name)).ToArray();
        } else if (kind == WorkflowNodeKind.Subworkflow) {
            var workflows = await CatalogService.ListDefinitionsAsync(token);
            bindings = workflows.Where(item => item.Id != owner.DefinitionId && item.Status is WorkflowLifecycleStatus.Active or WorkflowLifecycleStatus.Draft)
                .Select(item => new WorkflowNodeBindingOption(item.Id.Value, item.Name)).ToArray();
        } else {
            throw new ArgumentOutOfRangeException(nameof(kind));
        }
        await AuthorizeCanvasAsync(false, token);
        if (grant is not null) {
            await EditingAccess.ValidateAsync(grant, false, token);
        }
        token.ThrowIfCancellationRequested();
        if (!Owns(owner) || grant?.Lifetime.IsCancellationRequested == true) {
            throw new UnauthorizedAccessException("The workflow binding selection is no longer current.");
        }
        return bindings;
    }

    private ValueTask AuthorizeCanvasAsync(bool write, CancellationToken cancellationToken) {
        if (disposed || catalogObservationRetired || catalogObservation is not { } observation) {
            return ValueTask.FromException(new UnauthorizedAccessException("Current native workflow editing access is required."));
        }
        return observation.AuthorizeAsync(write, cancellationToken);
    }

    private async Task<Guid> ImportWorkflowAsync(EditingObservation original, Func<CancellationToken, Task<Guid>> write, CancellationToken token) {
        await original.AuthorizeAsync(true, token);
        await EnsureComponentObservationAsync();
        var componentAuthority = componentObservation ?? throw new UnauthorizedAccessException("Current workflow component access is required.");
        async ValueTask Authorize(CancellationToken cancellation) {
            if (disposed || catalogObservationRetired || !ReferenceEquals(catalogObservation, original)) {
                throw new UnauthorizedAccessException("Reopen the workflow catalog with current access.");
            }
            await original.AuthorizeAsync(true, cancellation);
            await componentAuthority.AuthorizeAsync(true, cancellation);
        }
        await Authorize(token);
        using var admission = Changes.EnterUiWrite(Authorize);
        using var operation = Changes.Enter(new(Guid.NewGuid(), Guid.NewGuid()));
        return await write(token);
    }

    private async Task<bool> RefreshRouteAsync(
        WorkflowRouteRequest route,
        AgentChatNavigationIdentity navigation) {
        var generation = BeginPageLoad(clearSelection: true);
        await ExecutePageLoadAsync(
            route.WorkflowId,
            route.RunId,
            route.HasExplicitSelection ? route : null,
            generation,
            navigation);
        return IsCurrentPageLoad(generation, navigation);
    }

    private long BeginPageLoad(bool clearSelection) {
        var generation = ++pageLoadGeneration;
        RenewRead(ref pageReadCancellation);
        InvalidateSelectionEffects();
        isBusy = true;
        isLoading = true;
        errorMessage = string.Empty;
        hasRouteIdentityFailure = false;
        selectedRouteProject = null;
        if (clearSelection) {
            ClearSelectedDefinitionState();
            ClearHistoryState(markLoaded: false);
        }

        return generation;
    }

    private async Task ExecutePageLoadAsync(
        WorkflowId? preferredDefinitionId,
        WorkflowRunId? preferredRunId,
        WorkflowRouteRequest? requiredRoute,
        long generation,
        AgentChatNavigationIdentity navigation) {
        var pageLoadCompleted = false;
        try {
            await LoadPageCoreAsync(
                preferredDefinitionId,
                preferredRunId,
                requiredRoute,
                generation,
                navigation);
            pageLoadCompleted = true;
        } catch (Exception exception) {
            if (!IsCurrentPageLoad(generation, navigation)) {
                return;
            }

            errorMessage = FormatWorkflowException(exception);
            if (requiredRoute is not null) {
                FailRouteIdentity(errorMessage);
            }

            NotificationService.Error("Workflow refresh failed", errorMessage);
        } finally {
            if (IsCurrentPageLoad(generation, navigation)) {
                isLoading = false;
                isBusy = false;
            }
        }

        if (!pageLoadCompleted || !IsCurrentPageLoad(generation, navigation)) {
            return;
        }

        if (catalogRefreshPending) {
            catalogRefreshPending = false;
            await RefreshVisibleCatalogAsync();
        }

        StateHasChanged();
        await EnsureWorkflowCuratorAgentAsync();
    }

    private async Task LoadPageAsync(
        WorkflowId? preferredDefinitionId = null,
        WorkflowRunId? preferredRunId = null) {
        var navigation = routeIdentity;
        var generation = ++pageLoadGeneration;
        var targetDefinition = preferredDefinitionId ?? CurrentDefinitionId;
        var route = selectedRouteProject is { } project && targetDefinition == CurrentDefinitionId
            ? WorkflowRouteRequest.Create(project.ProjectId, targetDefinition?.Value, preferredRunId?.Value)
            : null;
        await LoadPageCoreAsync(
            targetDefinition,
            preferredRunId,
            requiredRoute: route,
            generation,
            navigation);
        // A tab opened while this load was selecting found nothing to prepare, so prepare the loaded selection for it.
        if (IsCurrentPageLoad(generation, navigation)) {
            await EnsureTabRequirementsAsync(activeWorkflowTabIndex, tabGeneration);
        }
    }

    private async Task LoadPageCoreAsync(
        WorkflowId? preferredDefinitionId,
        WorkflowRunId? preferredRunId,
        WorkflowRouteRequest? requiredRoute,
        long generation,
        AgentChatNavigationIdentity navigation) {
        analyticsRefreshVersion++;
        using var request = CancellationTokenSource.CreateLinkedTokenSource(pageReadCancellation.Token);
        var cancellation = request.Token;
        await EnsureCatalogObservationAsync();
        await AuthorizeCanvasAsync(false, cancellation);
        var settingsTask = SettingsService.GetSettingsAsync(cancellation);
        var definitionsTask = CatalogReader.ReadAsync(catalogQuery, preferredDefinitionId, cancellation, ReadAvailableAgentsAsync);
        await Task.WhenAll(settingsTask, definitionsTask);
        await AuthorizeCanvasAsync(false, cancellation);

        if (!IsCurrentPageLoad(generation, navigation)) {
            return;
        }

        var loadedSettings = await settingsTask;
        var loadedCatalog = await definitionsTask;
        var loadedDefinitions = loadedCatalog.Page.Items;
        WorkflowAgentChatProjectSelection? routeProject = null;
        var routeError = requiredRoute?.ValidationError ?? string.Empty;
        if (string.IsNullOrEmpty(routeError) &&
            requiredRoute?.WorkflowId is { } requiredDefinitionId &&
            loadedDefinitions.All(definition => definition.Id != requiredDefinitionId) && loadedCatalog.Selected?.Id != requiredDefinitionId) {
            routeError = $"Workflow definition '{requiredDefinitionId}' was not found.";
        }

        if (string.IsNullOrEmpty(routeError) &&
            requiredRoute is { ProjectId: { } projectId, WorkflowId: { } workflowId }) {
            var projectValidation = await ValidateProjectWorkflowRelationAsync(projectId, workflowId, cancellation);
            if (!IsCurrentPageLoad(generation, navigation)) {
                return;
            }

            routeProject = projectValidation.Project;
            routeError = projectValidation.ErrorMessage;
        }

        settings = loadedSettings;
        ApplyCatalog(loadedCatalog, preferredDefinitionId);
        if (!string.IsNullOrEmpty(routeError)) {
            FailRouteIdentity(routeError);
            return;
        }

        selectedRouteProject = routeProject;

        var definitionId = requiredRoute?.WorkflowId ??
                           preferredDefinitionId ??
                           CurrentDefinitionId;
        if (definitionId.HasValue) {
            SetSelectedDefinitionPlaceholder(definitionId.Value);
        } else {
            ClearSelectedDefinitionState();
        }

        if (requiredRoute?.WorkflowId.HasValue == true) {
            await EnsureSelectedDefinitionLoadedAsync();
            if (!IsCurrentPageLoad(generation, navigation)) {
                return;
            }

            if (selectedDefinition?.Id != definitionId) {
                FailRouteIdentity(errorMessage.Length > 0
                    ? errorMessage
                    : $"Workflow definition '{definitionId}' could not be loaded.");
                return;
            }
        }

        if (IsDefinitionWorkspace && selectedDefinition is { } saved && DraftSlot is { } slot) {
            await slot.SetTitleAsync(saved.Name);
            if (!IsCurrentPageLoad(generation, navigation)) {
                return;
            }
        }

        if (ShouldLoadHistory(preferredRunId)) {
            var definitionGeneration = selectedDefinitionGeneration;
            await EnsureSelectedDefinitionLoadedAsync();
            await LoadRunsPageAsync(
                definitionId,
                pageIndex: 0,
                preferredRunId,
                definitionGeneration);
            if (!IsCurrentPageLoad(generation, navigation)) {
                return;
            }

            if (requiredRoute?.RunId is { } requiredRunId && selectedRun?.RunId != requiredRunId) {
                FailRouteIdentity(
                    $"Workflow run '{requiredRunId}' was not found for workflow '{definitionId}'.");
                return;
            }
        } else {
            ClearHistoryState(markLoaded: false);
        }

        if (componentLibraryLoaded) {
            await RefreshComponentLibraryAsync();
        }
    }

    private async Task SelectDefinitionAsync(WorkflowId definitionId) {
        var projectId = selectedRouteProject?.ProjectId;
        selectedRouteProject = null;
        errorMessage = string.Empty;
        SetSelectedDefinitionPlaceholder(definitionId);
        var selectionGeneration = selectedDefinitionGeneration;
        using var request = CancellationTokenSource.CreateLinkedTokenSource(selectionReadCancellation.Token);
        isDefinitionSelectionLoading = true;
        StateHasChanged();
        try {
            if (projectId.HasValue) {
                var relation = await ValidateProjectWorkflowRelationAsync(projectId.Value, definitionId, request.Token);
                if (!IsCurrentDefinitionSelection(definitionId, selectionGeneration)) {
                    return;
                }

                if (relation.Project is null) {
                    FailRouteIdentity(relation.ErrorMessage);
                    return;
                }

                selectedRouteProject = relation.Project;
            }

            await EnsureSelectedDefinitionLoadedAsync();
            if (!IsCurrentDefinitionSelection(definitionId, selectionGeneration)) {
                return;
            }

            if (historyLoaded || WorkflowTabRequiresHistory(activeWorkflowTabIndex)) {
                await LoadRunsPageAsync(
                    definitionId,
                    pageIndex: 0,
                    expectedDefinitionGeneration: selectionGeneration);
            } else {
                ClearHistoryState(markLoaded: false);
            }
        } catch (Exception exception) {
            if (IsCurrentDefinitionSelection(definitionId, selectionGeneration)) {
                FailRouteIdentity(FormatWorkflowException(exception));
            }
        } finally {
            if (IsCurrentDefinitionSelection(definitionId, selectionGeneration)) {
                isDefinitionSelectionLoading = false;
                StateHasChanged();
            }
        }
    }

    private Task HandleWorkflowTreeSelectAsync(string nodeId)
        => WorkflowDefinitionTreeNodeBuilder.TryReadDefinitionId(nodeId, out var id) && definitions.Any(item => item.Id == id)
            ? SelectCatalogItemAsync(id) : Task.CompletedTask;

    private async Task SelectCatalogItemAsync(WorkflowId definitionId) {
        url.Navigate(route with {
            ProjectId = selectedRouteProject?.ProjectId,
            WorkflowId = definitionId.Value,
            RunId = null,
            Dialog = null
        });
        routeIdentity = CreateRouteIdentity(route);
        await SelectDefinitionAsync(definitionId);
    }

    private async Task SelectRunFromIntentAsync(WorkflowRunSnapshot run) {
        url.Navigate(route with {
            ProjectId = selectedRouteProject?.ProjectId,
            WorkflowId = run.WorkflowId.Value,
            RunId = run.RunId.Value,
            Dialog = null
        });
        await SelectRunAsync(run.RunId);
    }

    private async Task OpenRunDetailsAsync(WorkflowRunSnapshot run) {
        if (CurrentDefinitionId != run.WorkflowId) {
            await OpenRunDetailDialogAsync(run);
            return;
        }

        url.OpenOverlay(route with {
            ProjectId = selectedRouteProject?.ProjectId,
            WorkflowId = run.WorkflowId.Value,
            RunId = run.RunId.Value,
            Dialog = WorkflowsPageDialog.RunDetails
        });
        if (selectedRun?.RunId != run.RunId) {
            await SelectRunAsync(run.RunId);
        }

        if (!disposed && route.Dialog == WorkflowsPageDialog.RunDetails && route.RunId == run.RunId.Value) {
            await OpenRunDetailDialogAsync(selectedRun?.RunId == run.RunId ? selectedRun : run);
        }
    }

    private async Task CloseRunDetailFromUserAsync() {
        CloseRunDetailDialog();
        if (route.Dialog == WorkflowsPageDialog.RunDetails) {
            await url.CloseOverlayAsync(route with { Dialog = null });
        }
    }

    private async Task ReconcileRunDetailAsync() {
        var requested = route.Dialog == WorkflowsPageDialog.RunDetails ? route.RunId : null;
        if (requested is null) {
            if (runDetail is not null) {
                CloseRunDetailDialog();
            }

            return;
        }

        if (runDetail?.RunId.Value == requested || selectedRun is not { } run || run.RunId.Value != requested) {
            return;
        }

        await OpenRunDetailDialogAsync(run);
    }

    private async Task OpenTemplateCatalogueDialogAsync() {
        if (isTemplateCatalogueLoading) {
            return;
        }

        isTemplateCatalogueDialogOpen = true;
        templateCatalogueErrorMessage = string.Empty;

        if (templatePack is not null) {
            SelectDefaultWorkflowTemplate();
            return;
        }

        isTemplateCatalogueLoading = true;
        try {
            await EnsureTemplatePackLoadedAsync();
            SelectDefaultWorkflowTemplate();
        } catch (Exception exception) {
            templateCatalogueErrorMessage = FormatWorkflowException(exception);
            NotificationService.Error("Template catalogue failed", templateCatalogueErrorMessage);
        } finally {
            isTemplateCatalogueLoading = false;
        }
    }

    private void CloseTemplateCatalogueDialog() {
        templateGeneration++;
        isTemplateCatalogueDialogOpen = false;
        templateCatalogueErrorMessage = string.Empty;
    }

    private void SelectWorkflowTemplate(WorkflowTemplateDefinition template) {
        presentationRevision++;
        templateGeneration++;
        selectedTemplate = template;
    }

    private void HandleWorkflowTemplateSearchChanged(ChangeEventArgs args) {
        presentationRevision++;
        templateGeneration++;
        templateSearchText = args.Value?.ToString() ?? string.Empty;
        SelectDefaultWorkflowTemplate();
    }

    private void SelectDefaultWorkflowTemplate() {
        selectedTemplate = SelectedWorkflowTemplate ?? FilteredWorkflowTemplates.FirstOrDefault();
    }

    private async Task OpenTemplatePreviewDialogAsync(WorkflowTemplateDefinition template) {
        var owner = CaptureOwner();
        var generation = ++templateGeneration;
        presentationRevision++;
        selectedTemplate = template;
        templatePreviewErrorMessage = string.Empty;

        try {
            await EnsureTemplatePackLoadedAsync();
            if (!Owns(owner) || generation != templateGeneration || templatePack is null) {
                return;
            }

            var component = CreateTransientTemplateComponent(templatePack, template);
            var definition = CreateTemplateWorkflowDefinition(
                templatePack,
                template,
                component,
                NormalizeTemplateDraftBaseName(template.Name),
                WorkflowLifecycleStatus.Draft);
            templatePreviewTemplate = template;
            templatePreviewComponent = component;
            templatePreviewDefinition = definition;
            isTemplatePreviewDialogOpen = true;
        } catch (Exception exception) {
            if (!Owns(owner) || generation != templateGeneration) {
                return;
            }

            templatePreviewErrorMessage = FormatWorkflowException(exception);
            NotificationService.Error("Template preview failed", templatePreviewErrorMessage);
        }
    }

    private void CloseTemplatePreviewDialog() {
        templateGeneration++;
        isTemplatePreviewDialogOpen = false;
        templatePreviewErrorMessage = string.Empty;
        templatePreviewTemplate = null;
        templatePreviewDefinition = null;
        templatePreviewComponent = null;
    }

    private async Task AddSelectedTemplateToDraftsAsync() {
        if (isBusy || draftCreationUnknown is not null ||
            templatePack is null ||
            templatePreviewTemplate is null) {
            return;
        }

        var owner = CaptureOwner();
        var generation = templateGeneration;
        var template = templatePreviewTemplate;
        var committed = false;
        isBusy = true;
        templatePreviewErrorMessage = string.Empty;

        try {
            await EnsureComponentLibraryLoadedAsync();
            if (!componentLibraryLoaded || !Owns(owner) || generation != templateGeneration) {
                return;
            }
            var authority = catalogObservation ?? throw new UnauthorizedAccessException("Current workflow editing access is required.");
            await authority.AuthorizeAsync(true, editorCancellation.Token);
            using var admission = Changes.EnterUiWrite(token => authority.AuthorizeAsync(true, token));
            using var operation = Changes.Enter(new(Guid.NewGuid(), Guid.NewGuid()));
            var saved = await TemplateDrafts.CreateAsync(template.Key);
            committed = true;

            if (!Owns(owner) || generation != templateGeneration) {
                return;
            }

            NotificationService.Success("Template added to drafts", saved.Name);
            CloseTemplatePreviewDialog();
            CloseTemplateCatalogueDialog();
            isBusy = false;
            OpenCreatedDefinition(saved.Id);
        } catch (WorkflowDraftCreationUnknownException exception) {
            if (!Owns(owner)) {
                return;
            }
            draftCreationUnknown = exception;
            if (generation != templateGeneration) {
                return;
            }
            templatePreviewErrorMessage = exception.Message;
            NotificationService.Warning("Draft outcome unknown", exception.Message);
        } catch (Exception exception) {
            if (!Owns(owner) || generation != templateGeneration) {
                return;
            }

            templatePreviewErrorMessage = FormatWorkflowException(exception);
            NotificationService.Error(committed ? "Draft saved; refresh failed" : "Template add failed", templatePreviewErrorMessage);
        } finally {
            if (Owns(owner)) {
                isBusy = false;
            }
        }
    }

    private async Task LoadDefinitionAsync(
        WorkflowId definitionId,
        long selectionGeneration) {
        using var request = CancellationTokenSource.CreateLinkedTokenSource(selectionReadCancellation.Token);
        WorkflowDefinitionDetail? detail;
        try {
            detail = await CatalogService.GetDefinitionAsync(definitionId, cancellationToken: request.Token);
        } catch (Exception exception) {
            if (!IsCurrentDefinitionSelection(definitionId, selectionGeneration)) {
                return;
            }

            selectedDefinition = null;
            validationIssues = [];
            selectedDefinitionDetailLoaded = false;
            selectedDefinitionDetailUnavailable = true;
            errorMessage = FormatWorkflowException(exception);
            NotificationService.Error("Workflow detail failed", errorMessage);
            return;
        }

        if (!IsCurrentDefinitionSelection(definitionId, selectionGeneration)) {
            return;
        }

        if (detail is null || detail.Definition.Id != definitionId) {
            selectedDefinitionId = definitionId;
            selectedDefinition = null;
            validationIssues = [];
            selectedDefinitionDetailLoaded = false;
            selectedDefinitionDetailUnavailable = true;
            errorMessage = $"Workflow definition '{definitionId}' was not found.";
            return;
        }

        selectedDefinition = FreezeDefinition(detail.Definition);
        PreparePreviewInput(selectedDefinition);
        validationIssues = detail.Validation.Issues.ToImmutableArray();
        selectedDefinitionId = detail.Definition.Id;
        selectedDefinitionDetailLoaded = true;
        selectedDefinitionDetailUnavailable = false;
    }

    private async Task InspectUnconfirmedDraftAsync() {
        if (isBusy || draftCreationUnknown is not { } unconfirmed) {
            return;
        }
        var owner = CaptureOwner();
        var authority = catalogObservation ?? throw new UnauthorizedAccessException("Current workflow access is required.");
        isBusy = true;
        draftInspection = null;
        draftInspectionError = string.Empty;
        try {
            await authority.AuthorizeAsync(false, editorCancellation.Token);
            await EnsureComponentObservationAsync();
            var componentAccess = componentObservation ?? throw new UnauthorizedAccessException("Current component access is required.");
            await componentAccess.AuthorizeAsync(false, editorCancellation.Token);
            var inspection = await TemplateDrafts.InspectAsync(unconfirmed.WorkflowId, unconfirmed.ComponentId, editorCancellation.Token);
            await authority.AuthorizeAsync(false, editorCancellation.Token);
            await componentAccess.AuthorizeAsync(false, editorCancellation.Token);
            if (Owns(owner) && ReferenceEquals(unconfirmed, draftCreationUnknown)) {
                draftInspection = inspection;
            }
        } catch (Exception error) {
            if (Owns(owner) && ReferenceEquals(unconfirmed, draftCreationUnknown)) {
                draftInspectionError = "Saved resources could not be inspected. The creation outcome remains unconfirmed.";
                Logger.LogWarning("Unconfirmed draft inspection failed for workflow {WorkflowId}, component {ComponentId}: {FailureType}",
                    unconfirmed.WorkflowId.Value, unconfirmed.ComponentId.Value, error.GetType().Name);
            }
        } finally {
            if (Owns(owner)) {
                isBusy = false;
            }
        }
    }

    private async Task OpenInspectedDraftAsync() {
        if (isBusy || draftCreationUnknown is not { } unconfirmed || draftInspection?.Definition is not { } inspected ||
            inspected.Id != unconfirmed.WorkflowId) {
            return;
        }
        var owner = CaptureOwner();
        try {
            var authority = catalogObservation ?? throw new UnauthorizedAccessException("Current workflow access is required.");
            await authority.AuthorizeAsync(false, editorCancellation.Token);
            if (!Owns(owner)) {
                return;
            }
            CloseTemplatePreviewDialog();
            CloseTemplateCatalogueDialog();
            ClearSelectedDefinitionState();
            await LoadPageAsync(preferredDefinitionId: inspected.Id);
            if (CurrentDefinitionId == inspected.Id) {
                await EnsureSelectedDefinitionLoadedAsync();
            }
            await authority.AuthorizeAsync(false, catalogLifetime.Token);
            if (!disposed && ReferenceEquals(unconfirmed, draftCreationUnknown) && selectedDefinition?.Id == inspected.Id &&
                selectedDefinitionDetailLoaded && !selectedDefinitionDetailUnavailable) {
                draftCreationUnknown = null;
                draftInspection = null;
                draftInspectionError = string.Empty;
                OpenCreatedDefinition(inspected.Id);
            }
        } catch (Exception error) {
            if (!disposed && ReferenceEquals(unconfirmed, draftCreationUnknown)) {
                draftInspectionError = "The saved workflow could not be opened. The creation outcome remains unconfirmed.";
                Logger.LogWarning("Unconfirmed workflow {WorkflowId} could not be opened: {FailureType}",
                    unconfirmed.WorkflowId.Value, error.GetType().Name);
            }
        }
    }

    private async Task CreateStarterWorkflowAsync(Guid? providerId) {
        if (isBusy || IsDefinitionWorkspace || draftCreationUnknown is not null) {
            return;
        }

        var owner = CaptureOwner();
        isBusy = true;
        errorMessage = string.Empty;

        try {
            await EnsureComponentLibraryLoadedAsync();
            if (!componentLibraryLoaded || !Owns(owner)) {
                return;
            }
            var available = providerOptions.Where(option => option.IsEnabled && option.Purpose == ProviderProfilePurpose.Chat &&
                !string.IsNullOrWhiteSpace(option.DefaultModel)).ToArray();
            if (available.Length == 0) {
                errorMessage = "Configure an enabled chat provider with a default model before creating a starter.";
                return;
            }
            if (providerId is null) {
                starterProviders = [.. available.Select(option => {
                    var label = option.ModelCatalog.FirstOrDefault(item => item.Id == option.DefaultModel)?.DisplayName ?? option.DefaultModel;
                    return new WorkflowStarterProvider(option.ProviderProfileId, $"{option.Name} · {label}");
                })];
                return;
            }
            var providerOption = available.SingleOrDefault(option => option.ProviderProfileId == providerId);
            if (providerOption is null) {
                errorMessage = "The selected provider is no longer available. Select a provider again.";
                return;
            }
            var now = DateTimeOffset.UtcNow;
            var component = new LlmCallComponent(WorkflowComponentId.New(), $"Starter LLM call {now:HHmmss}",
                providerOption.ProviderProfileId, providerOption.DefaultModel, WorkflowModality.Text,
                new(0.2, 800, false, string.Empty), "Summarize the workflow input and return a concise result.",
                WorkflowValueShape.Text, WorkflowValueShape.Text, AgentPermissionsPolicy.Default, now, now);
            var prepared = new WorkflowDefinition(WorkflowId.New(), WorkflowVersionId.New(), $"Starter workflow {now:HHmmss}",
                "Starter workflow with one prepared LLM Call Component and in-process preview policy.", WorkflowLifecycleStatus.Draft,
                CreateStarterGraph(component), new(WorkflowRuntimeBackendKind.InProcess,
                    AllowInProcessPreviewRuns: true, RequireDurableProductionRuns: false,
                    ExposeAzureFunctionsStatusEndpoint: false, ExposeAzureFunctionsMcpTool: false), now, now);
            var authority = catalogObservation ?? throw new UnauthorizedAccessException("Current workflow editing access is required.");
            await authority.AuthorizeAsync(true, editorCancellation.Token);
            using var admission = Changes.EnterUiWrite(token => authority.AuthorizeAsync(true, token));
            using var operation = Changes.Enter(new(Guid.NewGuid(), Guid.NewGuid()));
            var definition = await TemplateDrafts.SavePreparedDraftAsync(component, prepared);

            if (!Owns(owner)) {
                return;
            }

            isBusy = false;
            NotificationService.Success("Workflow created", "Starter workflow and LLM component were created.");
            OpenCreatedDefinition(definition.Id);
        } catch (WorkflowDraftCreationUnknownException exception) {
            if (Owns(owner)) {
                draftCreationUnknown = exception;
                NotificationService.Warning("Draft outcome unknown", exception.Message);
            }
        } catch (Exception exception) {
            if (!Owns(owner)) {
                return;
            }

            errorMessage = FormatWorkflowException(exception);
            NotificationService.Error("Workflow create failed", errorMessage);
        } finally {
            if (Owns(owner)) {
                isBusy = false;
            }
        }
    }

    private async Task PublishSelectedDefinitionAsync() {
        if (isBusy || selectedDefinition is not { Status: WorkflowLifecycleStatus.Draft } draft) {
            return;
        }

        var owner = CaptureOwner();
        isBusy = true;
        errorMessage = string.Empty;

        try {
            var published = await CatalogService.ChangeDefinitionStatusAsync(
                new WorkflowDefinitionStatusChangeRequest(
                    draft.Id,
                    draft.VersionId,
                    WorkflowLifecycleStatus.Active));

            if (!Owns(owner)) {
                return;
            }

            isBusy = false;
            NotificationService.Success(
                "Workflow published",
                $"{published.Name} is ready for production runs.");
            selectedDefinitionDetailLoaded = false;
            await LoadPageAsync(preferredDefinitionId: published.Id);
            if (!disposed && CurrentDefinitionId == published.Id) {
                await EnsureSelectedDefinitionLoadedAsync();
            }
        } catch (Exception exception) {
            if (!Owns(owner)) {
                return;
            }

            errorMessage = FormatWorkflowException(exception);
            NotificationService.Error("Workflow publish failed", errorMessage);
        } finally {
            if (Owns(owner)) {
                isBusy = false;
            }
        }
    }

    private async Task RunSelectedWorkflowAsync() {
        if (disposed || previewAdmissionUnknown || isRunningTest || isPreparingTest) {
            return;
        }

        var owner = CaptureOwner();
        isPreparingTest = true;
        try {
            await EnsureSelectedDefinitionLoadedAsync();
            if (!Owns(owner) || selectedDefinition is null) {
                return;
            }

            var requirements = WorkflowPreviewPreparation.Analyze(selectedDefinition, ExecutorCatalog.ListExecutors());
            if (requirements.NeedsPreviewDialog) {
                await OpenSelectedWorkflowPreviewInputDialogAsync(requirements);
                return;
            }

            await RunSelectedWorkflowCoreAsync(testInputJson, draftDefinition: null, WorkflowPreviewSimulationPlan.Empty);
        } catch (Exception error) {
            if (Owns(owner)) {
                errorMessage = "Preview preparation is unavailable. Review the workflow configuration. No run was submitted.";
                Logger.LogWarning("Workflow preview preparation failed: {FailureType}", error.GetType().Name);
            }
        } finally {
            if (Owns(owner)) {
                isPreparingTest = false;
            }
        }
    }

    private Task OpenSelectedWorkflowPreviewInputDialogAsync(WorkflowPreviewRequirements requirements) {
        previewInputState = new WorkflowPreviewInputState {
            InputJson = testInputJson,
            ProjectId = WorkflowPreviewInputSupport.TryReadJsonString(testInputJson, "$.projectId") ??
                        WorkflowPreviewInputSupport.TryReadJsonString(testInputJson, "$.project.id") ??
                        string.Empty,
            ParentNodeId = WorkflowPreviewInputSupport.TryReadJsonString(testInputJson, "$.nodeId") ??
                           WorkflowPreviewInputSupport.TryReadJsonString(testInputJson, "$.runContext.workflowNodeId") ??
                           string.Empty,
            Requirements = requirements
        };
        previewInputErrorMessage = string.Empty;
        previewProjectOptions = [];
        isPreviewInputDialogOpen = true;
        _ = LoadPreviewProjectOptionsAsync();
        return Task.CompletedTask;
    }

    private async Task LoadPreviewProjectOptionsAsync() {
        var state = previewInputState;
        var owner = CaptureOwner();
        using var request = CancellationTokenSource.CreateLinkedTokenSource(selectionReadCancellation.Token);
        try {
            var projects = await ProjectStructureGateway.ListProjectsAsync(request.Token);
            if (!Owns(owner) || !isPreviewInputDialogOpen || !ReferenceEquals(state, previewInputState)) {
                return;
            }

            previewProjectOptions = projects.Select(project => new WorkflowPreviewProject(project.Id, project.Name)).ToImmutableArray();
            if (string.IsNullOrWhiteSpace(previewInputState.ProjectId) &&
                previewProjectOptions.Count == 1) {
                previewInputState.ProjectId = previewProjectOptions[0].Id.ToString("D");
            }
        } catch (Exception exception) {
            if (Owns(owner) && isPreviewInputDialogOpen && ReferenceEquals(state, previewInputState)) {
                previewInputState.ProjectLoadError = FormatWorkflowException(exception);
            }
        } finally {
            if (Owns(owner) && isPreviewInputDialogOpen && ReferenceEquals(state, previewInputState)) {
                await InvokeAsync(StateHasChanged);
            }
        }
    }

    private async Task StartSelectedWorkflowPreviewFromDialogAsync() {
        if (selectedDefinition is null) {
            return;
        }

        if (!WorkflowPreviewInputSupport.TryBuildInputJson(previewInputState, out var inputJson, out var inputError)) {
            previewInputErrorMessage = inputError;
            NotificationService.Error("Preview input needs attention", inputError);
            return;
        }

        testInputJson = inputJson;
        hasEditedTestInput = true;
        var simulationPlan = WorkflowPreviewInputSupport.BuildSimulationPlan(previewInputState);
        isPreviewInputDialogOpen = false;
        await RunSelectedWorkflowCoreAsync(inputJson, draftDefinition: null, simulationPlan);
    }

    private void ClosePreviewInputDialog() {
        isPreviewInputDialogOpen = false;
        previewInputErrorMessage = string.Empty;
    }

    private async Task RunSelectedWorkflowCoreAsync(
        string inputJson,
        WorkflowDefinition? draftDefinition,
        WorkflowPreviewSimulationPlan simulationPlan) {
        if (disposed || previewAdmissionUnknown || selectedDefinition is not { } definition || isRunningTest) {
            return;
        }

        var owner = CaptureOwner();
        var previewTab = tabGeneration;
        var operation = ++effectSequence;
        activeTestOperation = operation;
        isRunningTest = true;
        errorMessage = string.Empty;
        var request = new WorkflowTestRunRequest(definition.Id, definition.VersionId,
            DraftDefinition: draftDefinition is null ? null : FreezeDefinition(draftDefinition),
            InputJson: inputJson, RequestedBackend: WorkflowRuntimeBackendKind.InProcess, ValidateOnly: false) {
            PreviewSimulationPlan = simulationPlan with { Steps = simulationPlan.Steps.ToImmutableArray() }
        };
        var dispatched = false;
        var accepted = false;
        using var admission = CancellationTokenSource.CreateLinkedTokenSource(editorCancellation.Token);
        try {
            request = request with {
                StructureAuthority = await StructureAuthority.CaptureLocalOperatorAsync(WorkflowStructureOperatorSurface.UserInterface, admission.Token)
            };
            if (!Owns(owner) || admission.IsCancellationRequested) {
                return;
            }
            dispatched = true;
            var result = await TestRunner.RunAsync(request, CancellationToken.None);
            AcceptedPreviewRun = result.Run;
            accepted = result.Run is not null;
            if (!Owns(owner) || activeTestOperation != operation) {
                return;
            }

            testResult = result;
            if (!result.DetailsComplete) {
                NotificationService.Warning("Workflow run recorded", "The run is recorded. Its detailed status is not available yet.");
            } else if (!result.Succeeded) {
                errorMessage = WorkflowFailureDisplayFormatter.ToUserMessage(result.ErrorMessage);
                NotificationService.Error("Workflow test failed", errorMessage);
            } else {
                NotificationService.Success("Workflow test completed", FormatWorkflowMessage(result.Run?.Summary ?? "Workflow run completed."));
            }

            if (result.Run is { } run && run.WorkflowId != definition.Id) {
                errorMessage = "The test returned a run for a different workflow.";
                return;
            }

            analyticsRefreshVersion++;
            if (previewTab != tabGeneration) {
                if (activeWorkflowTabIndex != HistoryTabIndex) {
                    historyLoaded = false;
                }
                return;
            }
            await LoadRunsPageAsync(definition.Id, pageIndex: 0, preferredRunId: result.Run?.RunId,
                expectedDefinitionGeneration: selectedDefinitionGeneration);
            if (Owns(owner) && previewTab == tabGeneration && activeTestOperation == operation && result.Run is { } completed) {
                await OpenRunDetailsAsync(selectedRun ?? completed);
            }
        } catch (Exception exception) {
            if (Owns(owner) && activeTestOperation == operation) {
                previewAdmissionUnknown = dispatched && !accepted;
                UnconfirmedPreviewRunId = (exception as WorkflowLaunchAdmissionObservationException)?.ReservedRunId;
                errorMessage = accepted
                    ? "The preview run is recorded. Its details could not be refreshed; open the accepted run in History."
                    : previewAdmissionUnknown
                        ? "Preview admission is unconfirmed. Inspect the native run store before another attempt."
                        : "Preview authority could not be captured. No run was submitted.";
                NotificationService.Warning("Workflow preview needs attention", errorMessage);
                Logger.LogWarning("Workflow preview failed at {Phase}, reserved run {RunId}: {FailureType}",
                    accepted ? "detail read" : dispatched ? "admission acknowledgement" : "authority capture",
                    UnconfirmedPreviewRunId, exception.GetType().Name);
            }
        } finally {
            if (activeTestOperation == operation) {
                activeTestOperation = null;
                isRunningTest = false;
            }
        }
    }

    private async Task SelectRunAsync(
        WorkflowRunId runId,
        bool resetEventPage = true,
        WorkflowId? expectedDefinitionId = null,
        long? expectedDefinitionGeneration = null,
        int? requestedEventPage = null) {
        var definitionId = expectedDefinitionId ?? CurrentDefinitionId;
        var definitionGeneration = expectedDefinitionGeneration ?? selectedDefinitionGeneration;
        if (!IsCurrentDefinitionSelection(definitionId, definitionGeneration)) {
            return;
        }

        RenewRead(ref runReadCancellation);
        using var request = CancellationTokenSource.CreateLinkedTokenSource(runReadCancellation.Token);
        var cancellation = request.Token;
        if (selectedRun?.RunId != runId) {
            ClearSelectedRunState();
        }

        presentationRevision++;
        runUnavailable = false;
        var runGeneration = ++selectedRunGeneration;
        selectedRunRequestId = runId;
        isRunSelectionLoading = true;
        StateHasChanged();

        try {
            var run = await RuntimeManager.GetRunAsync(runId, cancellation);
            if (!IsCurrentRunSelection(definitionId, definitionGeneration, runId, runGeneration)) {
                return;
            }

            if (run is null || run.RunId != runId || definitionId.HasValue && run.WorkflowId != definitionId.Value) {
                ClearSelectedRunState();
                runUnavailable = true;
                errorMessage = $"Workflow run '{runId}' was not found for the selected workflow.";
                return;
            }

            var eventPageIndex = requestedEventPage ?? (resetEventPage ? 0 : historyEventPageIndex);
            var eventsTask = RunStore.ListEventPageAsync(new WorkflowEventPageRequest(
                runId,
                eventPageIndex,
                HistoryEventPageSize), cancellation);
            var artifactsTask = RunStore.ListArtifactsAsync(runId, cancellation);
            var pendingRequestsTask = RunStore.ListPendingExternalRequestsAsync(runId, cancellation);
            await Task.WhenAll(eventsTask, artifactsTask, pendingRequestsTask);

            if (!IsCurrentRunSelection(definitionId, definitionGeneration, runId, runGeneration)) {
                return;
            }

            var eventPage = await eventsTask;
            selectedRun = run;
            runEvents = eventPage.Items.Where(item => item.RunId == runId).ToImmutableArray();
            historyEventPageIndex = eventPage.PageIndex;
            historyEventTotalCount = eventPage.TotalCount;
            artifacts = (await artifactsTask).Where(item => item.RunId == runId).ToImmutableArray();
            pendingRequests = (await pendingRequestsTask).Where(item => item.RunId == runId).ToImmutableArray();
            presentationRevision++;
        } catch (Exception exception) {
            if (IsCurrentRunSelection(definitionId, definitionGeneration, runId, runGeneration)) {
                if (selectedRun?.RunId != runId) {
                    ClearSelectedRunState();
                    runUnavailable = true;
                }

                errorMessage = FormatWorkflowException(exception);
                NotificationService.Error("Workflow run failed", errorMessage);
            }
        } finally {
            if (IsCurrentRunSelection(definitionId, definitionGeneration, runId, runGeneration)) {
                isRunSelectionLoading = false;
                StateHasChanged();
            }
        }
    }

    private async Task LoadRunsPageAsync(
        WorkflowId? workflowId,
        int pageIndex,
        WorkflowRunId? preferredRunId = null,
        long? expectedDefinitionGeneration = null) {
        var definitionGeneration = expectedDefinitionGeneration ?? selectedDefinitionGeneration;
        var pageGeneration = ++runPageGeneration;
        if (!IsCurrentDefinitionSelection(workflowId, definitionGeneration)) {
            return;
        }

        selectedRunGeneration++;
        selectedRunRequestId = null;
        isRunSelectionLoading = false;
        isRunsPageLoading = true;
        using var request = CancellationTokenSource.CreateLinkedTokenSource(selectionReadCancellation.Token);
        StateHasChanged();

        try {
            var runPage = await RunStore.ListRunPageAsync(new WorkflowRunPageRequest(
                workflowId,
                null,
                null,
                string.Empty,
                pageIndex,
                HistoryRunPageSize), request.Token);

            if (!IsCurrentRunsPage(workflowId, definitionGeneration, pageGeneration)) {
                return;
            }

            runs = runPage.Items.Where(run => !workflowId.HasValue || run.WorkflowId == workflowId).ToImmutableArray();
            historyRunPageIndex = runPage.PageIndex;
            historyRunTotalCount = runPage.TotalCount;
            historyLoaded = true;

            WorkflowRunId? retainedRunId = selectedRun is not null && selectedRun.WorkflowId == workflowId
                ? selectedRun.RunId
                : null;
            var runId = preferredRunId ??
                        retainedRunId ??
                        runs.FirstOrDefault()?.RunId;
            if (runId.HasValue) {
                await SelectRunAsync(
                    runId.Value,
                    expectedDefinitionId: workflowId,
                    expectedDefinitionGeneration: definitionGeneration);
                return;
            }

            ClearSelectedRunState();
        } catch (Exception exception) {
            if (IsCurrentRunsPage(workflowId, definitionGeneration, pageGeneration)) {
                errorMessage = FormatWorkflowException(exception);
                NotificationService.Error("Workflow history failed", errorMessage);
            }
        } finally {
            if (IsCurrentRunsPage(workflowId, definitionGeneration, pageGeneration)) {
                isRunsPageLoading = false;
                StateHasChanged();
            }
        }
    }

    private async Task ChangeRunPageAsync(int delta) {
        var nextPage = Math.Clamp(historyRunPageIndex + delta, 0, Math.Max(0, HistoryRunTotalPages - 1));
        if (nextPage == historyRunPageIndex) {
            return;
        }

        await LoadRunsPageAsync(CurrentDefinitionId, nextPage);
    }

    private async Task ChangeEventPageAsync(int delta) {
        if (selectedRun is null) {
            return;
        }

        var nextPage = Math.Clamp(historyEventPageIndex + delta, 0, Math.Max(0, HistoryEventTotalPages - 1));
        if (nextPage == historyEventPageIndex) {
            return;
        }

        await SelectRunAsync(selectedRun.RunId, resetEventPage: false, requestedEventPage: nextPage);
    }

    private async Task OpenRunDetailDialogAsync(WorkflowRunSnapshot run) {
        var owner = CaptureOwner();
        var generation = ++overlayGeneration;
        RenewRead(ref overlayReadCancellation);
        using var request = CancellationTokenSource.CreateLinkedTokenSource(overlayReadCancellation.Token);
        var cancellation = request.Token;
        runDetail = run;
        runDetailEvents = [];
        runDetailArtifacts = [];
        try {
            var eventsTask = RuntimeManager.ListEventsAsync(run.RunId, cancellation);
            var artifactsTask = RunStore.ListArtifactsAsync(run.RunId, cancellation);
            await Task.WhenAll(eventsTask, artifactsTask);
            if (!Owns(owner) || generation != overlayGeneration || runDetail?.RunId != run.RunId) {
                return;
            }

            runDetailEvents = (await eventsTask).Where(item => item.RunId == run.RunId).ToImmutableArray();
            runDetailArtifacts = (await artifactsTask).Where(item => item.RunId == run.RunId).ToImmutableArray();
        } catch (Exception exception) {
            if (Owns(owner) && generation == overlayGeneration) {
                errorMessage = FormatWorkflowException(exception);
                NotificationService.Error("Workflow details failed", errorMessage);
            }
        }
    }

    private void CloseRunDetailDialog() {
        overlayGeneration++;
        if (!disposed) {
            RenewRead(ref overlayReadCancellation);
        }

        runDetail = null;
        runDetailEvents = [];
        runDetailArtifacts = [];
    }

    private void OpenEventDetailDialog(WorkflowEventRecord workflowEvent) {
        eventDetail = workflowEvent;
    }

    private void CloseEventDetailDialog() {
        eventDetail = null;
    }

    private async Task CancelSelectedRunAsync() {
        if (disposed || isBusy || selectedRun is not { } run || IsTerminalRun(run)) {
            return;
        }

        var owner = CaptureOwner();
        var runGeneration = selectedRunGeneration;
        isBusy = true;
        try {
            var cancelled = await RuntimeManager.CancelAsync(run.RunId);
            if (!Owns(owner) || runGeneration != selectedRunGeneration) {
                return;
            }

            if (cancelled.RunId != run.RunId || cancelled.WorkflowId != run.WorkflowId) {
                errorMessage = "Cancellation returned a different workflow run.";
                return;
            }

            NotificationService.Success("Workflow run cancelled", FormatWorkflowMessage(cancelled.Summary));
            await LoadRunsPageAsync(run.WorkflowId, historyRunPageIndex, run.RunId, selectedDefinitionGeneration);
        } catch (Exception exception) {
            if (Owns(owner) && runGeneration == selectedRunGeneration) {
                errorMessage = FormatWorkflowException(exception);
                NotificationService.Error("Workflow cancel failed", errorMessage);
            }
        } finally {
            if (Owns(owner)) {
                isBusy = false;
            }
        }
    }

    private async Task RespondToRequestAsync(WorkflowExternalRequestRecord request) {
        var key = (request.Id, request.Version);
        if (disposed || selectedRun?.RunId != request.RunId || !respondingRequests.Add(key)) {
            return;
        }

        var owner = CaptureOwner();
        var runGeneration = selectedRunGeneration;
        var responseJson = ResponseDraft(request);
        try {
            using var responseDocument = JsonDocument.Parse(responseJson);
            var actorContext = await ExternalResponseActorContextProvider.GetCurrentAsync();
            var result = await ExternalResponseService.SubmitAsync(new WorkflowExternalResponseCommand(
                actorContext, request.Id, request.Version, responseDocument.RootElement.Clone(),
                WorkflowExternalResponseCallerRequestFactory.CreateUiIdempotencyKey(request.Id, request.Version),
                WorkflowExternalResponseCallerRequestFactory.CreateUiCorrelationId(request.Id, request.Version)));
            if (!Owns(owner) || runGeneration != selectedRunGeneration || selectedRun?.RunId != request.RunId) {
                return;
            }

            if (!IsAcceptedExternalResponseOutcome(result.Outcome)) {
                errorMessage = FormatWorkflowMessage(result.SafeMessage);
                NotificationService.Error("Workflow response failed", errorMessage);
                return;
            }

            if (result.Run is { } run && (run.RunId != request.RunId || run.WorkflowId != owner.DefinitionId)) {
                errorMessage = "The response returned a different workflow run.";
                return;
            }

            NotificationService.Success("Workflow request answered", FormatWorkflowMessage(result.SafeMessage));
            await LoadPageAsync(preferredDefinitionId: owner.DefinitionId, preferredRunId: request.RunId);
        } catch (Exception exception) {
            if (Owns(owner) && runGeneration == selectedRunGeneration) {
                errorMessage = FormatWorkflowException(exception);
                NotificationService.Error("Workflow response failed", errorMessage);
            }
        } finally {
            respondingRequests.Remove(key);
        }
    }

    private static bool IsAcceptedExternalResponseOutcome(
        WorkflowExternalResponseServiceOutcome outcome)
        => outcome is WorkflowExternalResponseServiceOutcome.Completed or
            WorkflowExternalResponseServiceOutcome.WaitingAgain or
            WorkflowExternalResponseServiceOutcome.Denied or
            WorkflowExternalResponseServiceOutcome.Resuming;

    private async Task HandleCanvasDefinitionAcceptedAsync(WorkflowDefinition definition) {
        if (disposed || CurrentDefinitionId is { } current && current != definition.Id) {
            return;
        }
        if (CurrentDefinitionId is null) {
            var destination = Navigation.ToAbsoluteUri(WorkflowsUrlCodec.DefinitionPath(definition.Id.Value));
            DraftSlot?.MoveTo(destination);
            Navigation.NavigateTo(destination.AbsoluteUri, replace: true);
            return;
        }
        selectedDefinitionId = definition.Id;
        selectedDefinition = FreezeDefinition(definition);
        PreparePreviewInput(selectedDefinition);
        selectedDefinitionDetailLoaded = true;
        selectedDefinitionDetailUnavailable = false;
        selectedDefinitionNavigation = routeIdentity;
        presentationRevision++;
        analyticsRefreshVersion++;
        if (DraftSlot is { } slot) {
            await slot.SetTitleAsync(definition.Name);
        }
        await RefreshVisibleCatalogAsync();
    }

    private void StartCanvasDraft() => OpenWorkspace(WorkflowsUrlCodec.NewPath);

    private async Task HandleCanvasPreviewRunCompletedAsync(WorkflowRunSnapshot run) {
        var owner = CaptureOwner();
        if (disposed || owner.DefinitionId.HasValue && run.WorkflowId != owner.DefinitionId) {
            return;
        }

        analyticsRefreshVersion++;
        if (activeWorkflowTabIndex != EditorTabIndex) {
            return;
        }
        var previewTab = tabGeneration;
        if (owner.DefinitionId.HasValue) {
            await LoadRunsPageAsync(run.WorkflowId, pageIndex: 0, preferredRunId: run.RunId);
        }

        if (Owns(owner) && previewTab == tabGeneration) {
            await OpenRunDetailsAsync(selectedRun ?? run);
        }
    }

    private void OpenCreatedDefinition(WorkflowId definitionId)
        => OpenWorkspace(WorkflowsUrlCodec.DefinitionPath(definitionId.Value));

    private void OpenWorkspace(string path)
        => Navigation.NavigateTo(path, new NavigationOptions { HistoryEntryState = WorkbenchNavigation.OpenTabHistoryState });

    private async Task HandleWorkflowTabChangedAsync(int index) {
        var tab = (WorkflowTab)index;
        if (IsDefinitionWorkspace && tab is not (WorkflowTab.Editor or WorkflowTab.History or WorkflowTab.Analytics)
            || !IsDefinitionWorkspace && tab is not (WorkflowTab.Catalog or WorkflowTab.Dashboard or WorkflowTab.Analytics or WorkflowTab.History)) {
            return;
        }
        if (disposed || index == activeWorkflowTabIndex || !Enum.IsDefined((WorkflowTab)index)) {
            return;
        }

        url.Navigate(route with { Tab = (WorkflowTab)index, Dialog = null });
        if (SetCatalogQuery(route.CatalogQuery)) {
            await RefreshVisibleCatalogAsync();
        }
        await ShowTabAsync(index);
    }

    private async Task ShowTabAsync(int index) {
        if (disposed || index == activeWorkflowTabIndex || !Enum.IsDefined((WorkflowTab)index)) {
            return;
        }

        activeWorkflowTabIndex = index;
        editorVisited |= index == EditorTabIndex;
        presentationRevision++;
        var generation = ++tabGeneration;
        if (isLoading) {
            return;
        }
        RenewRead(ref runReadCancellation);
        runPageGeneration++;
        selectedRunGeneration++;
        selectedRunRequestId = null;
        isRunsPageLoading = false;
        isRunSelectionLoading = false;
        await EnsureTabRequirementsAsync(index, generation);
    }

    private async Task EnsureTabRequirementsAsync(int index, long generation) {
        if (WorkflowTabRequiresDefinitionDetail(index)) {
            await EnsureSelectedDefinitionLoadedAsync();
        }

        if (disposed || generation != tabGeneration) {
            return;
        }

        if (WorkflowTabRequiresComponentLibrary(index)) {
            await EnsureComponentLibraryLoadedAsync();
        }

        if (disposed || generation != tabGeneration) {
            return;
        }

        if (WorkflowTabRequiresHistory(index)) {
            await EnsureHistoryLoadedAsync();
        }
    }

    private async Task EnsureHistoryLoadedAsync() {
        if (historyLoaded) {
            return;
        }

        if (CurrentDefinitionId is null) {
            ClearHistoryState(markLoaded: true);
            return;
        }

        await LoadRunsPageAsync(CurrentDefinitionId, pageIndex: 0);
    }

    private Task EnsureComponentLibraryLoadedAsync() {
        if (disposed || componentLibraryLoaded) {
            return Task.CompletedTask;
        }

        return componentLibraryLoadTask is { IsCompleted: false } pending ? pending : componentLibraryLoadTask = LoadComponentLibraryAsync();
    }

    private Task EnsureComponentObservationAsync() => componentObservationStart ??= StartComponentObservationAsync();

    private async Task StartComponentObservationAsync() {
        var observation = new EditingObservation(ChangeFeed, EditingAccess,
            new(Changes.Scope, EditingOwner.WorkflowComponent), ObservationLogger);
        componentObservation = observation;
        await observation.StartAsync(_ => InvokeAsync(() => {
            componentChangeGeneration++;
            componentLibraryRefreshRequired = true;
            StateHasChanged();
        }), () => InvokeAsync(() => {
            catalogObservationRetired = true;
            components = [];
            providerOptions = [];
            catalogReadError = "Component updates are unavailable. Reopen this workspace with current access.";
            StateHasChanged();
        }), catalog: true);
    }

    private async Task RefreshComponentLibraryAsync() {
        if (disposed) {
            return;
        }

        var pending = componentLibraryLoadTask;
        if (pending is not null) {
            await pending;
        }

        if (!disposed) {
            componentLibraryLoaded = false;
            componentLibraryLoadTask = LoadComponentLibraryAsync();
            await componentLibraryLoadTask;
        }
    }

    private async Task LoadComponentLibraryAsync() {
        var owner = CaptureOwner();
        using var request = CancellationTokenSource.CreateLinkedTokenSource(selectionReadCancellation.Token);
        var cancellation = request.Token;
        try {
            await EnsureComponentObservationAsync();
            var observation = componentObservation ?? throw new UnauthorizedAccessException("Current component library access is required.");
            await observation.AuthorizeAsync(false, cancellation);
            var observedGeneration = componentChangeGeneration;
            var loadedComponents = await ComponentLibrary.ListComponentsAsync(cancellation);
            await observation.AuthorizeAsync(false, cancellation);
            var loadedProviders = await ComponentLibrary.ListProviderOptionsAsync(cancellation);
            await observation.AuthorizeAsync(false, cancellation);
            if (!Owns(owner) || cancellation.IsCancellationRequested || catalogObservationRetired) {
                return;
            }

            components = loadedComponents.ToImmutableArray();
            providerOptions = loadedProviders.ToImmutableArray();
            componentLibraryLoaded = true;
            componentLibraryRefreshRequired = observedGeneration != componentChangeGeneration;
        } catch (Exception exception) {
            if (Owns(owner) && !cancellation.IsCancellationRequested) {
                errorMessage = FormatWorkflowException(exception);
                NotificationService.Error("Workflow library failed", errorMessage);
            }
        } finally {
            if (Owns(owner)) {
                componentLibraryLoadTask = null;
            }
        }
    }

    private Task EnsureTemplatePackLoadedAsync() {
        templatePack ??= TemplatePackLoader.Load();
        return Task.CompletedTask;
    }

    private static bool WorkflowTabRequiresComponentLibrary(int index)
        => index == EditorTabIndex;

    private bool WorkflowTabRequiresHistory(int index)
        => index == HistoryTabIndex && !ShowCatalogHistory;

    private bool WorkflowTabRequiresDefinitionDetail(int index)
        => index is WorkflowsTabIndex or EditorTabIndex || WorkflowTabRequiresHistory(index);

    private bool ShouldLoadHistory(WorkflowRunId? preferredRunId)
        => preferredRunId.HasValue ||
           historyLoaded ||
           WorkflowTabRequiresHistory(activeWorkflowTabIndex);

    private async Task EnsureSelectedDefinitionLoadedAsync() {
        if (selectedDefinitionDetailLoaded ||
            selectedDefinitionDetailUnavailable ||
            CurrentDefinitionId is not { } definitionId) {
            return;
        }

        var selectionGeneration = selectedDefinitionGeneration;
        var load = definitionLoadTask ??= LoadDefinitionAsync(definitionId, selectionGeneration);
        await load;
        if (IsCurrentDefinitionSelection(definitionId, selectionGeneration)) {
            StateHasChanged();
        }
    }

    private void PreparePreviewInput(WorkflowDefinition definition) {
        if (hasEditedTestInput) {
            return;
        }
        testInputJson = WorkflowPreviewInputSupport.BuildDefaultInputJson(definition.InputParameters, out var error);
        if (error.Length > 0) {
            errorMessage = error;
        }
    }

    private void SetSelectedDefinitionPlaceholder(WorkflowId definitionId) {
        InvalidateSelectionEffects();
        RenewRead(ref selectionReadCancellation);
        RenewRead(ref runReadCancellation);
        selectedDefinitionGeneration++;
        selectedDefinitionNavigation = routeIdentity;
        runPageGeneration++;
        selectedRunGeneration++;
        selectedRunRequestId = null;
        isDefinitionSelectionLoading = false;
        isRunsPageLoading = false;
        isRunSelectionLoading = false;
        if (selectedDefinition?.Id == definitionId && selectedDefinitionDetailLoaded) {
            PreparePreviewInput(selectedDefinition);
            selectedDefinitionId = definitionId;
            return;
        }

        ClearHistoryState(markLoaded: historyLoaded);
        selectedDefinitionId = definitionId;
        selectedDefinition = null;
        validationIssues = [];
        selectedDefinitionDetailLoaded = false;
        selectedDefinitionDetailUnavailable = false;
    }

    private void ClearSelectedDefinitionState() {
        InvalidateSelectionEffects();
        RenewRead(ref selectionReadCancellation);
        RenewRead(ref runReadCancellation);
        selectedDefinitionGeneration++;
        selectedDefinitionNavigation = default;
        runPageGeneration++;
        selectedRunGeneration++;
        selectedRunRequestId = null;
        isDefinitionSelectionLoading = false;
        isRunsPageLoading = false;
        isRunSelectionLoading = false;
        selectedDefinitionId = null;
        selectedDefinition = null;
        validationIssues = [];
        selectedDefinitionDetailLoaded = false;
        selectedDefinitionDetailUnavailable = false;
    }

    private bool IsCurrentDefinitionSelection(
        WorkflowId? definitionId,
        long selectionGeneration)
        => !disposed && selectedDefinitionGeneration == selectionGeneration &&
           selectedDefinitionNavigation == routeIdentity &&
           CurrentDefinitionId == definitionId;

    private bool IsCurrentPageLoad(
        long generation,
        AgentChatNavigationIdentity navigation)
        => !disposed && pageLoadGeneration == generation &&
           navigation == routeIdentity;

    private bool IsCurrentRunsPage(
        WorkflowId? definitionId,
        long definitionGeneration,
        long pageGeneration)
        => runPageGeneration == pageGeneration &&
           IsCurrentDefinitionSelection(definitionId, definitionGeneration);

    private bool IsCurrentRunSelection(
        WorkflowId? definitionId,
        long definitionGeneration,
        WorkflowRunId runId,
        long runGeneration)
        => selectedRunGeneration == runGeneration &&
           selectedRunRequestId == runId &&
           IsCurrentDefinitionSelection(definitionId, definitionGeneration);

    private void ClearHistoryState(bool markLoaded) {
        runPageGeneration++;
        isRunsPageLoading = false;
        runs = [];
        historyRunPageIndex = 0;
        historyRunTotalCount = 0;
        ClearSelectedRunState();
        historyLoaded = markLoaded;
    }

    private void ClearSelectedRunState() {
        presentationRevision++;
        CloseRunDetailDialog();
        CloseEventDetailDialog();
        selectedRunGeneration++;
        selectedRunRequestId = null;
        isRunSelectionLoading = false;
        runUnavailable = false;
        responseDrafts.Clear();
        selectedRun = null;
        runEvents = [];
        artifacts = [];
        pendingRequests = [];
        historyEventPageIndex = 0;
        historyEventTotalCount = 0;
    }

    private void FailRouteIdentity(string message) {
        hasRouteIdentityFailure = true;
        errorMessage = message;
        selectedRouteProject = null;
        ClearSelectedDefinitionState();
        ClearHistoryState(markLoaded: false);
    }

    private async Task<ProjectWorkflowRouteValidation> ValidateProjectWorkflowRelationAsync(
        Guid projectId,
        WorkflowId workflowId,
        CancellationToken cancellation) {
        var projectsTask = ProjectStructureGateway.ListProjectsAsync(cancellation);
        var structureTask = ProjectStructureGateway.ReadStructureAsync(
            projectId,
            new ProjectStructureRuntimeReadRequest(
                ObjectTypes: [ProjectObjectType.WorkflowDefinition],
                IncludeMetadata: true), cancellation);
        await Task.WhenAll(projectsTask, structureTask);

        var projects = await projectsTask;
        var project = projects.FirstOrDefault(item => item.Id == projectId);
        if (project is null) {
            return ProjectWorkflowRouteValidation.Failed(
                $"Project '{projectId:D}' was not found.");
        }

        var structure = await structureTask;
        if (structure.ProjectId != projectId) {
            return ProjectWorkflowRouteValidation.Failed(
                $"Project structure returned project '{structure.ProjectId:D}' for requested project '{projectId:D}'.");
        }

        if (!structure.Nodes.Any(node => IsWorkflowNodeForDefinition(node, workflowId))) {
            return ProjectWorkflowRouteValidation.Failed(
                $"Workflow '{workflowId}' is not attached to project '{projectId:D}'.");
        }

        return ProjectWorkflowRouteValidation.Succeeded(new WorkflowAgentChatProjectSelection(
            project.Id,
            project.Name));
    }

    private static bool IsWorkflowNodeForDefinition(
        ProjectStructureRuntimeNodeSummary node,
        WorkflowId workflowId) {
        if (node.ObjectType != ProjectObjectType.WorkflowDefinition) {
            return false;
        }

        try {
            return ProjectObjectMetadataSerializer.Parse(node.MetadataJson).Workflow?.WorkflowId == workflowId;
        } catch (InvalidOperationException) {
            return false;
        }
    }

    private static bool IsTerminalRun(WorkflowRunSnapshot? run) {
        return run?.State is WorkflowRunState.Completed or WorkflowRunState.Failed or WorkflowRunState.Cancelled;
    }

    private string BuildSettingsSummary() {
        var artifactPolicy = settings.ArtifactPolicy.CaptureNodeOutputs
            ? $"captures node outputs up to {settings.ArtifactPolicy.MaxInlinePayloadCharacters:N0} characters"
            : "does not capture node outputs";
        var humanPolicy = settings.HumanInLoopPolicy.AllowHumanInputNodes
            ? $"allows human input with {settings.HumanInLoopPolicy.DefaultRequestTimeoutMinutes} minute timeout"
            : "disables human input nodes";
        return $"Default backend is {WorkflowBackendDisplay.Label(settings.DefaultRuntimePolicy.PreferredBackend)}. Artifact policy {artifactPolicy}. Human-in-loop policy {humanPolicy}.";
    }

    private static bool WorkflowTemplateMatchesSearch(WorkflowTemplateDefinition template, string query)
        => template.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
           template.Description.Contains(query, StringComparison.OrdinalIgnoreCase) ||
           template.Key.Contains(query, StringComparison.OrdinalIgnoreCase);

    private static bool IsSameWorkflowTemplate(
        WorkflowTemplateDefinition left,
        WorkflowTemplateDefinition right)
        => string.Equals(left.Key, right.Key, StringComparison.OrdinalIgnoreCase);

    private static string BuildTemplateNodeKindSummary(WorkflowTemplateDefinition template) {
        if (template.Graph.Nodes.Count == 0) {
            return "No nodes";
        }

        return string.Join(
            ", ",
            template.Graph.Nodes
                .GroupBy(node => string.IsNullOrWhiteSpace(node.Kind) ? "Unknown" : node.Kind)
                .OrderBy(group => group.Key, StringComparer.OrdinalIgnoreCase)
                .Select(group => $"{group.Count()} {group.Key}"));
    }

    private static WorkflowDefinition CreateTemplateWorkflowDefinition(
        WorkflowTemplatePack templatePack,
        WorkflowTemplateDefinition template,
        LlmCallComponent component,
        string name,
        WorkflowLifecycleStatus status) {
        var definition = templatePack.CreateDefinition(template, component);
        return definition with {
            Name = name,
            Description = template.Description,
            Status = status,
            RuntimePolicy = templatePack.RuntimePolicy,
            InputParameters = templatePack.CreateInputParameters(template)
        };
    }

    private static LlmCallComponent CreateTransientTemplateComponent(
        WorkflowTemplatePack templatePack,
        WorkflowTemplateDefinition template) {
        var now = DateTimeOffset.UtcNow;
        return new LlmCallComponent(
            WorkflowComponentId.New(),
            $"Preview LLM: {NormalizeTemplateDraftBaseName(template.Name)}",
            ProviderProfileId: null,
            Model: ManagedSeedProviderFallbacks.OpenAiDefaultModel,
            Modality: WorkflowModality.Text,
            ModelSettings: templatePack.CreateModelSettings(),
            Instructions: templatePack.CreateComponentInstructions(template),
            InputShape: templatePack.JsonShape,
            ResultShape: templatePack.JsonShape,
            Permissions: CreateTemplateComponentPermissions(),
            CreatedAtUtc: now,
            UpdatedAtUtc: now);
    }

    private static AgentPermissionsPolicy CreateTemplateComponentPermissions()
        => WorkflowTemplateDraftService.ComponentPermissions;

    private static string NormalizeTemplateDraftBaseName(string name) {
        var trimmed = name.Trim();
        if (string.IsNullOrWhiteSpace(trimmed)) {
            throw new InvalidOperationException("Workflow template name is required before it can be added to drafts.");
        }

        return trimmed;
    }

    private static WorkflowGraph CreateStarterGraph(LlmCallComponent component) {
        var start = new WorkflowNodeId("start");
        var llm = new WorkflowNodeId("llm");
        var end = new WorkflowNodeId("end");
        var call = CreateNode(llm, WorkflowNodeKind.LlmCall, component.Id, inputShape: WorkflowValueShape.Text, resultShape: WorkflowValueShape.Text);
        call = call with { Settings = call.Settings with {
            Instructions = component.Instructions,
            ProviderProfileId = component.ProviderProfileId,
            Model = component.Model
        } };
        return new WorkflowGraph(
            start,
            [
                CreateNode(start, WorkflowNodeKind.Start, resultShape: WorkflowValueShape.Text),
                call,
                CreateNode(end, WorkflowNodeKind.End, inputShape: WorkflowValueShape.Text)
            ],
            [
                new WorkflowEdge(
                    new WorkflowEdgeId("start-to-llm"),
                    start,
                    SourcePortId: null,
                    llm,
                    TargetPortId: null,
                    WorkflowEdgeKind.Direct,
                    ConditionExpression: string.Empty),
                new WorkflowEdge(
                    new WorkflowEdgeId("llm-to-end"),
                    llm,
                    SourcePortId: null,
                    end,
                    TargetPortId: null,
                    WorkflowEdgeKind.Direct,
                    ConditionExpression: string.Empty)
            ]);
    }

    private static WorkflowNode CreateNode(
        WorkflowNodeId id,
        WorkflowNodeKind kind,
        WorkflowComponentId? componentId = null,
        WorkflowValueShape? inputShape = null,
        WorkflowValueShape? resultShape = null) {
        return new WorkflowNode(
            id,
            kind,
            id.Value,
            [],
            new WorkflowNodeSettings(
                componentId,
                AgentId: null,
                SubworkflowId: null,
                ExternalRequestKind: null,
                Instructions: string.Empty,
                InputShape: inputShape ?? WorkflowValueShape.Text,
                ResultShape: resultShape ?? WorkflowValueShape.Text));
    }

    private static string ResolveRunTone(WorkflowRunState state) {
        return state switch {
            WorkflowRunState.Completed => "success",
            WorkflowRunState.Failed => "danger",
            WorkflowRunState.Cancelled => "neutral",
            WorkflowRunState.WaitingForInput => "warning",
            WorkflowRunState.Running => "info",
            _ => "secondary"
        };
    }

    private static string ResolveEventTone(WorkflowEventKind kind) {
        return kind switch {
            WorkflowEventKind.Completed or WorkflowEventKind.Output or WorkflowEventKind.ExecutorCompleted => "success",
            WorkflowEventKind.Error or WorkflowEventKind.ExecutorFailed => "danger",
            WorkflowEventKind.WaitingForInput => "warning",
            WorkflowEventKind.Started or WorkflowEventKind.ExecutorInvoked => "info",
            _ => "neutral"
        };
    }

    private static string FormatDate(DateTimeOffset value) {
        return WorkflowPresentationTime.Format(value);
    }

    private static string FormatFullDate(DateTimeOffset value) {
        return WorkflowPresentationTime.Format(value);
    }

    private WorkflowRunDetailPresentation BuildRunDetailPresentation(WorkflowRunSnapshot run)
        => new(run, ResolveRunDisplaySummary(run), ResolveRunResultPreview(ResolveRunResultPayload(runDetailEvents)),
            runDetailEvents.Select(BuildEventDetailPresentation).ToImmutableArray(),
            runDetailArtifacts.Select(artifact => new WorkflowArtifactDetailPresentation(
                new(WorkflowEventPresentationPolicy.PublicText(artifact.Name, 256), artifact.Kind.ToString(),
                    WorkflowEventPresentationPolicy.PublicText(artifact.ContentType, 128),
                    WorkflowEventPresentationPolicy.PublicText(artifact.Summary, 2048)), artifact.NodeId,
                RelativeAttachmentPath.TryNormalize(artifact.StoragePath, out var path) ? path.ToString() : null)).ToImmutableArray());

    private static WorkflowEventDetailPresentation BuildEventDetailPresentation(WorkflowEventRecord record) {
        var safe = WorkflowEventPresentationPolicy.Map(record);
        return new(new(record.Id, record.Kind.ToString(), ResolveEventTone(record.Kind),
            WorkflowPresentationTime.Format(record.CreatedAtUtc), safe.Summary), record.RunId, record.NodeId,
            safe.Summary, safe.Payload, safe.TechnicalDetail);
    }

    private static string ResolveRunResultPayload(IReadOnlyList<WorkflowEventRecord> events)
        => events.Reverse().Select(WorkflowEventPresentationPolicy.Map)
            .FirstOrDefault(item => item.Kind == WorkflowEventContentKind.Output && item.Payload.Length > 0)?.Payload ?? string.Empty;

    private static string ResolveRunResultPreview(string payloadJson) {
        if (string.IsNullOrWhiteSpace(payloadJson)) {
            return string.Empty;
        }

        try {
            using var document = JsonDocument.Parse(payloadJson);
            if (TryFindResultPreviewText(document.RootElement, out var value)) {
                return TruncatePreservingWhitespace(value, 3000);
            }
        } catch (JsonException) {
            return TruncatePreservingWhitespace(payloadJson, 3000);
        }

        return TruncatePreservingWhitespace(payloadJson, 3000);
    }

    private static bool TryFindResultPreviewText(JsonElement element, out string value) {
        value = string.Empty;
        if (element.ValueKind == JsonValueKind.Object) {
            foreach (var propertyName in RunResultPreviewPropertyNames) {
                if (element.TryGetProperty(propertyName, out var property) &&
                    property.ValueKind == JsonValueKind.String &&
                    !string.IsNullOrWhiteSpace(property.GetString())) {
                    value = property.GetString()!;
                    return true;
                }
            }

            foreach (var property in element.EnumerateObject()) {
                if (TryFindResultPreviewText(property.Value, out value)) {
                    return true;
                }
            }
        }

        if (element.ValueKind == JsonValueKind.Array) {
            foreach (var item in element.EnumerateArray()) {
                if (TryFindResultPreviewText(item, out value)) {
                    return true;
                }
            }
        }

        return false;
    }

    private static string TruncatePreservingWhitespace(string value, int maxLength) {
        if (string.IsNullOrWhiteSpace(value)) {
            return string.Empty;
        }

        var trimmed = value.Trim();
        return trimmed.Length <= maxLength
            ? trimmed
            : $"{trimmed[..Math.Max(0, maxLength - 3)]}...";
    }

    private static int CalculateTotalPages(int totalCount, int pageSize) {
        return totalCount <= 0 ? 0 : (int)Math.Ceiling(totalCount / (double)pageSize);
    }

    private static string FormatPageLabel(int pageIndex, int totalPages, int totalCount, string noun) {
        if (totalCount == 0) {
            return $"0 {noun}";
        }

        return $"Page {pageIndex + 1} of {totalPages} - {totalCount:N0} {noun}";
    }

    private static string Truncate(string value, int maxLength) {
        if (string.IsNullOrWhiteSpace(value)) {
            return "No message.";
        }

        var normalized = string.Join(" ", value.Split(['\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries)).Trim();
        return normalized.Length <= maxLength
            ? normalized
            : $"{normalized[..Math.Max(0, maxLength - 3)]}...";
    }

    private static string FormatWorkflowMessage(string message)
        => WorkflowFailureDisplayFormatter.ToUserMessage(message);

    private static string ResolveRunDisplaySummary(WorkflowRunSnapshot run)
        => WorkflowEventPresentationPolicy.RunSummary(run.State, run.Summary);

    private static string ResolveEventDisplayMessage(WorkflowEventRecord workflowEvent)
        => WorkflowEventPresentationPolicy.Map(workflowEvent).Summary;

    private sealed record WorkflowRouteRequest(
        Guid? ProjectId,
        WorkflowId? WorkflowId,
        WorkflowRunId? RunId,
        bool HasExplicitSelection,
        string ValidationError) {
        public static WorkflowRouteRequest Create(
            Guid? projectId,
            Guid? workflowId,
            Guid? runId) {
            var hasExplicitSelection = projectId.HasValue || workflowId.HasValue || runId.HasValue;
            if (!hasExplicitSelection) {
                return new WorkflowRouteRequest(null, null, null, false, string.Empty);
            }

            if (projectId == Guid.Empty) {
                return Invalid("The projectId query value cannot be empty.");
            }

            if (workflowId == Guid.Empty) {
                return Invalid("The workflowId query value cannot be empty.");
            }

            if (runId == Guid.Empty) {
                return Invalid("The runId query value cannot be empty.");
            }

            if (!workflowId.HasValue && projectId.HasValue) {
                return Invalid("A projectId workflow route also requires workflowId.");
            }

            if (!workflowId.HasValue && runId.HasValue) {
                return Invalid("A runId workflow route also requires workflowId.");
            }

            return new WorkflowRouteRequest(
                projectId,
                workflowId.HasValue ? new WorkflowId(workflowId.Value) : null,
                runId.HasValue ? new WorkflowRunId(runId.Value) : null,
                true,
                string.Empty);

            static WorkflowRouteRequest Invalid(string message)
                => new(null, null, null, true, message);
        }
    }

    private sealed record ProjectWorkflowRouteValidation(
        WorkflowAgentChatProjectSelection? Project,
        string ErrorMessage) {
        public static ProjectWorkflowRouteValidation Succeeded(WorkflowAgentChatProjectSelection project)
            => new(project, string.Empty);

        public static ProjectWorkflowRouteValidation Failed(string errorMessage)
            => new(null, errorMessage);
    }

    private string FormatWorkflowException(Exception exception) {
        Logger.LogWarning("Workflow operation failed for workflow {WorkflowId}, run {RunId}, page generation {PageGeneration}, and failure type {FailureType}.",
            CurrentDefinitionId?.Value, selectedRun?.RunId.Value, pageLoadGeneration, exception.GetBaseException().GetType().Name);
        return exception is JsonException ? "Enter valid JSON and try again."
            : "The workflow operation could not be completed. Refresh the workspace and try again.";
    }

    private static string FormatShortId(Guid value) {
        return value.ToString("N")[..8];
    }

    private void OpenAgents() {
        Navigation.NavigateTo(AgentsUrlCodec.Path);
    }

    private async Task OpenWorkflowCuratorAsync() {
        if (isOpeningWorkflowCurator ||
            workflowCuratorAgent is null ||
            !WorkflowCuratorAgentIdentity.Matches(workflowCuratorAgent) ||
            AgentChatAccessState != AgentChatContextAccessState.Ready) {
            return;
        }

        var owner = CaptureOwner();
        var curatorId = workflowCuratorAgent.Id;
        isOpeningWorkflowCurator = true;
        try {
            await AgentChatLauncher.StartNewChatAsync(curatorId);
            if (!Owns(owner)) {
                return;
            }

            NotificationService.Success("Workflow Curator ready", "Opened a new managed workflow chat.");
        } catch (Exception exception) {
            if (Owns(owner)) {
                NotificationService.Error("Unable to open Workflow Curator", FormatWorkflowException(exception));
            }
        } finally {
            isOpeningWorkflowCurator = false;
        }
    }

    private async Task<(AgentDefinition? Agent, string? ErrorMessage)> TryResolveWorkflowCuratorAgentAsync() {
        using var request = CancellationTokenSource.CreateLinkedTokenSource(lifetimeCancellation.Token);
        try {
            var agents = await AgentWorkspaceService.ListAgentsAsync(includeTemplates: false, cancellationToken: request.Token);
            var agent = agents.SingleOrDefault(WorkflowCuratorAgentIdentity.Matches);
            return agent is null
                ? (null, $"The managed agent '{WorkflowCuratorAgentIdentity.AgentId:D}' is not available.")
                : (agent, null);
        } catch (OperationCanceledException) when (disposed && request.IsCancellationRequested) {
            return (null, null);
        } catch (Exception exception) {
            return (null, FormatWorkflowException(exception));
        }
    }

    private async Task EnsureWorkflowCuratorAgentAsync() {
        if (workflowCuratorAgent is not null) {
            return;
        }

        var resolutionTask = workflowCuratorResolutionTask;
        if (resolutionTask is null) {
            resolutionTask = ResolveWorkflowCuratorAgentAsync();
            workflowCuratorResolutionTask = resolutionTask;
        }

        try {
            await resolutionTask;
        } finally {
            if (ReferenceEquals(workflowCuratorResolutionTask, resolutionTask)) {
                workflowCuratorResolutionTask = null;
            }
        }
    }

    private async Task ResolveWorkflowCuratorAgentAsync() {
        var resolution = await TryResolveWorkflowCuratorAgentAsync();
        if (disposed) {
            return;
        }

        workflowCuratorAgent = resolution.Agent;
        if (resolution.ErrorMessage is { } curatorError) {
            NotificationService.Warning("Workflow Curator unavailable", curatorError);
        }
    }

    private Task HandleAgentChatExecutionCompletedAsync(AgentChatExecutionCompleted notification) {
        ArgumentNullException.ThrowIfNull(notification);
        return RefreshAsync();
    }

    private readonly record struct PageOwner(long PageGeneration, long TargetGeneration,
        WorkflowId? DefinitionId, AgentChatNavigationIdentity Navigation);

    private PageOwner CaptureOwner() => new(pageLoadGeneration, targetGeneration, CurrentDefinitionId, routeIdentity);

    private bool Owns(PageOwner owner) => !disposed && owner.PageGeneration == pageLoadGeneration
        && owner.TargetGeneration == targetGeneration && owner.DefinitionId == CurrentDefinitionId
        && owner.Navigation == routeIdentity;

    private void InvalidateSelectionEffects() {
        RenewRead(ref catalogReadCancellation);
        RenewRead(ref editorCancellation);
        targetGeneration++;
        presentationRevision++;
        activeTestOperation = null;
        isRunningTest = false;
        isPreparingTest = false;
        definitionLoadTask = null;
        testResult = null;
        hasEditedTestInput = false;
        testInputJson = WorkflowPreviewInputSupport.DefaultInputJson;
        isBusy = false;
        componentLibraryLoadTask = null;
        starterProviders = [];
        CloseRunDetailDialog();
        CloseEventDetailDialog();
        ClosePreviewInputDialog();
        CloseTemplatePreviewDialog();
        CloseTemplateCatalogueDialog();
    }

    private static void RenewRead(ref CancellationTokenSource source) {
        var previous = source;
        source = new();
        previous.Cancel();
        previous.Dispose();
    }

    private static WorkflowDefinition FreezeDefinition(WorkflowDefinition definition) => definition with {
        Graph = definition.Graph with {
            Nodes = definition.Graph.Nodes.Select(node => node with { Ports = node.Ports.ToImmutableArray() }).ToImmutableArray(),
            Edges = definition.Graph.Edges.ToImmutableArray()
        },
        InputParameters = definition.InputParameters.ToImmutableArray()
    };

    public void Dispose() {
        if (disposed) {
            return;
        }

        disposed = true;
        catalogLifetime.Cancel();
        catalogObservation?.Stop();
        componentObservation?.Stop();
        InvalidateSelectionEffects();
        foreach (var cancellation in new[] { pageReadCancellation, selectionReadCancellation, runReadCancellation,
            overlayReadCancellation, lifetimeCancellation, editorCancellation, catalogReadCancellation }) {
            cancellation.Cancel();
            cancellation.Dispose();
        }

        responseDrafts.Clear();
        GC.SuppressFinalize(this);
    }

    public async ValueTask DisposeAsync() {
        Dispose();
        if (catalogObservation is { } observation) {
            await observation.DisposeAsync();
        }
        if (componentObservation is { } componentsObservation) {
            await componentsObservation.DisposeAsync();
        }
        catalogLifetime.Dispose();
    }
}
