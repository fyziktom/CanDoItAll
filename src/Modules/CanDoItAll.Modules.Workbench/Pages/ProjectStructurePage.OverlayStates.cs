using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.Workspace;
using CanDoItAll.Processes.Application;
using CanDoItAll.Processes.Runtime;
using CanDoItAll.SharedKernel;

namespace CanDoItAll.Modules.Workbench.Pages;

public enum ProjectStructureProjectHierarchyDialogMode
{
    AddSubproject,
    ReconnectSubproject
}

public sealed record ProjectStructureProjectHierarchyDialogState(
    ProjectStructureProjectHierarchyDialogMode Mode,
    Guid SubjectProjectId,
    string SubjectProjectTitle,
    Guid? CurrentParentProjectId,
    string CurrentParentProjectTitle,
    IReadOnlyList<ProjectSummary> AvailableProjects,
    Guid? SelectedProjectId,
    string Error)
{
    public Guid OpeningId { get; init; }
    public bool IsBusy { get; init; }
    public bool RequiresObservation { get; init; }
    internal IReadOnlyDictionary<Guid, ProjectWriteAdmission> Admissions { get; init; } = new Dictionary<Guid, ProjectWriteAdmission>();
    internal ProjectLifecycleWriteContext? LifecycleContext { get; init; }
    internal ProjectHierarchyEdgeExpectation? OriginalEdge { get; init; }

    public string Title => Mode switch
    {
        ProjectStructureProjectHierarchyDialogMode.AddSubproject => $"Add subproject under {SubjectProjectTitle}",
        _ => $"Reconnect {SubjectProjectTitle}"
    };

    public string Copy => Mode switch
    {
        ProjectStructureProjectHierarchyDialogMode.AddSubproject =>
            "Choose an existing project to attach beneath the selected project node.",
        _ => $"Choose the new parent project for {SubjectProjectTitle}."
    };

    public string SubmitLabel => Mode switch
    {
        ProjectStructureProjectHierarchyDialogMode.AddSubproject => "Add subproject",
        _ => "Reconnect project"
    };
}

public enum ProjectStructureBlockMutationDialogMode
{
    ChangeBlockType,
    ConvertNoteToBlock
}

public sealed record ProjectStructureBlockMutationDialogState(
    ProjectStructureBlockMutationDialogMode Mode,
    string NodeId,
    string NodeTitle,
    IReadOnlyList<ProjectStructureMutationTypeOption> Options,
    string SelectedActionId,
    string Error)
{
    public Guid OpeningId { get; init; }
    public bool IsBusy { get; init; }
    public bool RequiresObservation { get; init; }

    public string Title => Mode switch
    {
        ProjectStructureBlockMutationDialogMode.ChangeBlockType => $"Change block type for {NodeTitle}",
        _ => $"Convert {NodeTitle}"
    };

    public string Copy => Mode switch
    {
        ProjectStructureBlockMutationDialogMode.ChangeBlockType =>
            "Choose the common block type that should replace the current block subtype.",
        _ =>
            "Choose the typed node kind that should replace this note while keeping its text."
    };

    public string SubmitLabel => Mode switch
    {
        ProjectStructureBlockMutationDialogMode.ChangeBlockType => "Change block type",
        _ => "Convert"
    };

    public string SelectionLabel => Mode switch
    {
        ProjectStructureBlockMutationDialogMode.ChangeBlockType => "Block type",
        _ => "Target kind"
    };
}

public sealed record ProjectStructureSubprojectTransferDialogState(
    string SourceNodeId,
    string SourceNodeTitle,
    int DescendantCount,
    string ProjectName,
    string Error)
{
    public Guid OpeningId { get; init; }
    public bool IsBusy { get; init; }
    public bool RequiresObservation { get; init; }

    public string Title => $"Move descendants from {SourceNodeTitle}";

    public string Copy => DescendantCount == 1
        ? "Create a new subproject and move the single descendant under this node into it."
        : $"Create a new subproject and move {DescendantCount} descendants under this node into it.";

    public string SubmitLabel => "Create subproject";
}

public sealed record ProjectStructureProcessLinkDialogState(
    string SourceNodeId,
    string SourceNodeTitle,
    IReadOnlyList<ProjectStructureProcessLinkOption> Options,
    Guid? SelectedDefinitionId,
    string Error)
{
    internal ProjectStructurePage.ProjectStructureActionContext? Context { get; init; }
    internal bool RequiresObservation { get; init; }
    internal bool IsLinked { get; init; }
    public ProjectStructureSurface? OpenedSurface { get; init; }
    public ProjectStructureAgentContext? MutationOwner { get; init; }

    internal Guid ProjectId { get; init; }

    internal Guid DialogId { get; init; }

    internal AgentChatNavigationIdentity NavigationIdentity { get; init; }

    internal bool IsBusy { get; init; }

    public string Title => $"Add process for {SourceNodeTitle}";

    public string Copy => "Choose an existing process definition to link to this node. The link stays explicit in the project structure and does not create a new process.";

    public string SubmitLabel => RequiresObservation ? "Observe original link" : "Add process";
}

public sealed record ProjectStructureWorkflowAddDialogState(
    string ParentNodeId,
    string ParentNodeTitle,
    IReadOnlyList<ProjectStructureWorkflowDefinitionOption> Options,
    WorkflowId? SelectedWorkflowId,
    WorkflowVersionId? SelectedVersionId,
    ProjectStructureWorkflowInputSettings InputSettings,
    ProjectStructureWorkflowInputPreview Preview,
    string Error)
{
    public ProjectStructureSurface? OpenedSurface { get; init; }
    public Guid OpeningId { get; init; }
    public bool IsBusy { get; init; }
    public bool RequiresObservation { get; init; }
    public ProjectStructureAgentContext? MutationOwner { get; init; }

    public string Title => $"Add workflow for {ParentNodeTitle}";

    public string Copy => "Choose an active workflow and review the project, parent node, and optional sources that will be sent as input.";

    public string SubmitLabel => "Add workflow";
}

public sealed record ProjectStructureWorkflowStartDialogState(
    string NodeId,
    string NodeTitle,
    ProjectStructureWorkflowRunStatus? Status,
    IReadOnlyList<ProjectStructureWorkflowPreviewSimulationOption> SimulationOptions,
    WorkflowRuntimeBackendKind PreferredBackend,
    WorkflowRuntimeBackendKind RequestedBackend,
    IReadOnlyList<ProjectStructureWorkflowStartBackendOption> BackendOptions,
    string BackendWarning,
    IReadOnlyList<string> SimulatedNodeIds,
    bool IsBusy,
    string Error)
{
    public Guid ProjectId { get; init; }
    public Guid IntentId { get; init; }
    public Guid OpeningId { get; init; }
    public bool RequiresObservation { get; init; }
    internal ProjectStructureWorkflowNodeStartResult? AcceptedStart { get; init; }
    public ProjectStructureAgentContext? MutationOwner { get; init; }

    public string Title => $"Start {NodeTitle}";

    public string Copy => "Confirm the workflow start. The workflow definition owns its execution settings, so this starts directly without resource matching.";

    public string SubmitLabel => RequiresObservation ? "Observe original start" : "Start workflow";
}

public sealed record ProjectStructureWorkflowStartSimulationChange(
    string NodeId,
    bool IsEnabled);

public sealed record ProjectStructureProcessStartDialogState(
    Guid ProjectId,
    Guid ProcessDefinitionId,
    string DefinitionKey,
    string NodeId,
    string NodeTitle,
    string? ParentNodeId,
    string ParentNodeTitle,
    Guid? LaunchPlanId,
    ProjectStructureProcessStartStage Stage,
    bool IsBusy,
    bool ConfirmHrManagerMatch,
    string StatusMessage,
    IReadOnlyList<ProjectStructureProcessStartRoleState> Roles,
    string HrManagerName,
    DateTimeOffset StageActivatedAtUtc,
    bool AssignmentsReviewed,
    string Error)
{
    internal ProjectStructurePage.ProjectStructureActionContext? Context { get; init; }
    public string Title => Stage switch
    {
        ProjectStructureProcessStartStage.Staffing when EstimateOnlyMode => $"Estimate {NodeTitle}",
        ProjectStructureProcessStartStage.Staffing => $"Review launch team for {NodeTitle}",
        _ when EstimateOnlyMode => $"Estimate {NodeTitle}",
        _ => $"Start {NodeTitle}"
    };

    public string Copy => Stage switch
    {
        ProjectStructureProcessStartStage.Staffing when EstimateOnlyMode =>
            $"Review the team and estimated cost for {TargetNodeTitle}. You can close this estimate or prepare a launch.",
        ProjectStructureProcessStartStage.Staffing when HasHrCandidates =>
            $"Review the team for {TargetNodeTitle}. Reuse a previous team, choose an agent for each step or ask HR to assess the candidates.",
        ProjectStructureProcessStartStage.Staffing =>
            $"Review the assignments and estimated cost for {TargetNodeTitle}.",
        _ when EstimateOnlyMode =>
            "This prepares a launch plan and estimate for the selected project node without approving, provisioning, or starting the process.",
        _ =>
            "Prepare a launch plan for this project node. You can review the team and estimated cost before starting the process."
    };

    public string SubmitLabel => Stage switch
    {
        ProjectStructureProcessStartStage.Staffing => "Start",
        _ => "Retry team review"
    };

    public string TargetNodeId => string.IsNullOrWhiteSpace(ParentNodeId) ? NodeId : ParentNodeId!;

    public string TargetNodeTitle => string.IsNullOrWhiteSpace(ParentNodeTitle) ? NodeTitle : ParentNodeTitle;

    public int ResolvedRoleCount => Roles.Count(item => item.IsResolved);

    public int RequiredGapCount => Roles.Count(item => item.HasBlockingGap);

    public bool CanStart => Stage != ProjectStructureProcessStartStage.Staffing || IsAccepted || (RequiredGapCount == 0 && AssignmentsReviewed);

    public bool EstimateOnlyMode { get; init; }

    public ProjectStructureProcessEstimateSummary? Estimate { get; init; }

    internal Guid DialogId { get; init; } = Guid.NewGuid();

    internal AgentChatNavigationIdentity NavigationIdentity { get; init; }

    internal IReadOnlyDictionary<string, string>? LaunchVariables { get; init; }

    internal ProcessLaunchSourceSnapshot? SourceSnapshot { get; init; }

    internal bool LinkStartedRun { get; init; }

    internal ProcessLaunchIntentId LaunchIntentId { get; init; } = new(Guid.NewGuid());

    internal ProcessLaunchAuthority? LaunchAuthority { get; init; }

    internal ProcessLaunchLinkTarget? LaunchLinkTarget { get; init; }

    internal ProcessLaunchRequest? PreparedRequest { get; init; }
    internal CanDoItAll.Processes.Builder.ProcessExecutableDefinitionClosure? ReviewedDefinitions { get; init; }
    internal Guid? PreviousTeamRunId { get; init; }
    internal IReadOnlyList<ProcessPreviousTeam> PreviousTeams { get; init; } = [];
    internal bool TeamHistoryLoaded { get; init; }
    internal CanDoItAll.Processes.Projections.ProcessRunRecordCursor? NextTeamPage { get; init; }
    internal ProcessStaffingHrReview? HrReview { get; init; }
    internal bool HasHrCandidates => Roles.Any(role => role.DirectoryCandidates.Any(candidate => candidate.TechnicalAgentId.HasValue));

    internal string? IntentStorageKey { get; init; }

    internal ProcessLaunchObservation? LaunchObservation { get; init; }

    internal string PreviousLaunchNotice { get; init; } = string.Empty;

    internal bool IsAccepted => LaunchObservation?.AcceptedRunId is not null;
}

public sealed record ProjectStructureQuickActionDialogState(
    string NodeId,
    string Title,
    string NodeLabel,
    string Copy,
    string Notes,
    ProjectStructureQuickActionButton EditAction,
    ProjectStructureQuickActionButton PrimaryAction,
    IReadOnlyList<ProjectStructureQuickActionButton> SecondaryActions)
{
    public Guid OpeningId { get; init; } = Guid.NewGuid();
    internal ProjectStructurePage.ProjectStructureActionContext? Context { get; init; }
    internal ProjectStructureNode? OriginalNode { get; init; }
    internal long SelectionRevision { get; init; }
    internal WorkspaceOwnedProcessIdentity? RuntimeIdentity { get; init; }
    public IReadOnlyList<ProjectStructureQuickActionButton> Actions => [EditAction, PrimaryAction, .. SecondaryActions];
}

public sealed record ProjectStructureWebPreviewDialogState(
    string NodeId,
    string Title,
    string SourceLabel,
    Uri Url,
    string Notes,
    bool CanEmbed,
    string EmbedUnavailableReason,
    bool CanStopRuntime = false,
    string RuntimeStopError = "") {
    public Guid OpeningId { get; init; } = Guid.NewGuid();
    public bool IsBusy { get; init; }
    internal ProjectStructurePage.ProjectStructureActionContext? Context { get; init; }
    internal ProjectStructureNode? OriginalNode { get; init; }
    internal WorkspaceOwnedProcessIdentity? RuntimeIdentity { get; init; }
}

public sealed record ProjectStructureQuickActionButton(
    ProjectStructureQuickActionExecutionKind ExecutionKind,
    string Label,
    string Description,
    string Icon,
    string Tone,
    string ActionId = "",
    ProjectStructureCommandKind? CommandKind = null,
    bool IsDisabled = false);

public enum ProjectStructureQuickActionExecutionKind
{
    Edit,
    InspectorAction,
    CommandInNewTab
}

public sealed record ProjectStructureDeletePrompt(
    string NodeId,
    string Title,
    int DescendantCount,
    bool RequiresConfirmation,
    string ImpactCopy,
    int ManagedAttachmentCount = 0)
{
    public IReadOnlyList<string> NodeIds { get; init; } = string.IsNullOrWhiteSpace(NodeId) ? [] : [NodeId];

    public bool IsBulk => NodeIds.Count > 1;
}

public sealed record ProjectStructureDeleteConfirmation(ProjectStructureDeletePrompt Prompt, ProjectStructureManagedStorageDisposition Disposition);

public sealed record ProjectStructureSummaryDialogState(
    string RootNodeId,
    string RootTitle,
    ProjectStructureSummary Summary) {
    public IReadOnlySet<string>? EditableNodeIds { get; init; }
    public bool CanExportWorkbook { get; init; } = true;
    public bool CanExportGantt { get; init; } = true;
    public Guid OpeningId { get; init; }
    public bool IsBusy { get; init; }
    public bool RequiresObservation { get; init; }
    public string Message { get; init; } = string.Empty;
    public TimeZoneInfo DisplayTimeZone { get; init; } = TimeZoneInfo.Local;
}

public sealed record ProjectStructureTranscriptActionDialogState(
    string NodeId,
    string NodeTitle,
    ProjectLlmActionKind ActionKind,
    Guid? SelectedProviderId,
    string LastProviderName,
    IReadOnlyList<ProviderProfile> Providers,
    string Error) {
    public Guid OpeningId { get; init; }
    public CanDoItAll.Workbench.Content.UI.Analysis.ContentConfirmationPhase Phase { get; init; }
        = CanDoItAll.Workbench.Content.UI.Analysis.ContentConfirmationPhase.Ready;
}
