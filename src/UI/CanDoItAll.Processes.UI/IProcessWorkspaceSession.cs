using CanDoItAll.Processes.Projections;
using Microsoft.AspNetCore.Components;

namespace CanDoItAll.Processes.UI;

public interface IProcessCatalogSession {
    Task ApplyDefinitionSearchAsync();
    Task ResetDefinitionFiltersAsync();
    ProcessDefinitionCatalogProjection DefinitionCatalog { get; }
    Task SelectDefinitionAsync(ProcessDefinitionCatalogItemKey key);
    Task SelectDefinitionScopeAsync(ProcessDefinitionCatalogScopeKind scopeKind);
    Task SelectDefinitionStatusAsync(ProcessDefinitionCatalogItemStatus? status);
    Task SelectDefinitionPageAsync(int page);
    void UpdateDefinitionSearchText(string value);
    bool IsBusy { get; }
    string PendingSearchText { get; }
    ProcessDefinitionCatalogScopeKind SelectedDefinitionScope { get; }
    ProcessDefinitionCatalogItemStatus? SelectedDefinitionStatus { get; }
    long DefinitionFilterRevision { get; }
}

public interface IProcessCanvasSession {
    Task ExecuteDefinitionRoleEditorCommandAsync(ProcessDefinitionRoleEditorCommand command);
    Task ExecuteDefinitionStepEditorCommandAsync(ProcessDefinitionStepEditorCommand command);
    ProcessWorkspaceShellScope ResolveScope();
    ProcessNodeSettingsState NodeSettings { get; }
    bool EditorBusy { get; }
    ProcessDefinitionEditorProjection? CurrentEditor { get; }
}

public interface IProcessWorkspaceSession : IProcessCatalogSession, IProcessCanvasSession {
    bool IProcessCanvasSession.EditorBusy => IsBusy;
    ProcessDefinitionEditorProjection? IProcessCanvasSession.CurrentEditor => DefinitionCatalog.SelectedEditor;
    bool AuthoringUpdatesAvailable => false;
    ProcessDefinitionComparison? DefinitionComparison => null;
    string? DefinitionComparisonError => null;
    Task CompareDefinitionAsync() => throw new NotSupportedException();
    Task ApplyDefinitionComparisonAsync() => throw new NotSupportedException();
    void CancelDefinitionComparison() => throw new NotSupportedException();
    bool CanRecoverAuthoring => false;
    bool CanRetryOriginalAuthoring => false;
    Task RecoverAuthoringAsync() => Task.CompletedTask;
    Task RetryOriginalAuthoringAsync() => Task.CompletedTask;
    string? UnavailableSelectionText => null;
    bool AgentContextDisabled { get; }
    string AgentContextTooltip { get; }
    Task ApplyTemplateCatalogQueryAsync(ProcessTemplateCatalogQueryProjection query);
    bool CanStartAnotherLaunch { get; }
    Task ChangeManagerChatHistoryWindowAsync(ChangeEventArgs args);
    Task ChangeRuntimeHistoryWindowAsync(ChangeEventArgs args);
    Task CloseEventDetailDialogAsync();
    Task CloseRunDetailDialogAsync();
    ProcessWorkspaceShellProjection CurrentShell { get; }
    string DefinitionTooltip { get; }
    string DefinitionTotalText { get; }
    IReadOnlyList<ProcessWorkspaceDetailTabDescriptor> DetailTabs { get; }
    Task ExecuteCommandAsync(ProcessWorkspaceCommandProjection command);
    Task ExecuteDefinitionCanvasCommandAsync(ProcessDefinitionCanvasCommand command);
    Task ExecuteDefinitionEditorCommandAsync(ProcessDefinitionEditorCommandKind commandKind);
    Task ExecuteTemplateImportCommandAsync(ProcessTemplateImportCommand command);
    string FormatCurrency(decimal value);
    Task HandleDetailTabChangedAsync(int index);
    Task HandleSelectedRunViewChangedAsync(int index);
    string HeaderTitle { get; }
    Task LaunchSelectedDefinitionAsync();
    string LiveRunActiveText { get; }
    string LiveRunAttentionText { get; }
    string LiveRunTooltip { get; }
    Task LoadProcessGraphsHistoryAsync();
    string ManagerChatAgentSelectValue { get; }
    string ManagerChatManagerLabel { get; }
    bool ManagerChatReloadDisabled { get; }
    Task NextRuntimeEventPageAsync();
    void OpenAgentContext();
    void OpenCatalog();
    Task OpenChildRunAsync(Guid runId);
    Task OpenEventDetailDialogAsync(ProcessTimelineEventProjection runtimeEvent);
    Task OpenManagerChatTabAsync();
    Task OpenRunDetailDialogAsync(ProcessLiveProcessSnapshot run);
    Task PreviousRuntimeEventPageAsync();
    string ProjectionStatusText { get; }
    string ProjectionTone { get; }
    string ProjectionTooltip { get; }
    Task RefreshAsync();
    Task ReloadManagerChatAsync();
    string ScopeEyebrow { get; }
    Task SelectManagerChatAgentAsync(ChangeEventArgs args);
    Task SelectRuntimeRunAsync(ChangeEventArgs args);
    Task SelectRuntimeRunAsync(Guid runId);
    string? SelectedDefinitionKey { get; }
    Task StartNewProcessLaunchAsync();
    int ActiveDetailTabIndex { get; }
    string? AgentContextNotice { get; }
    string? CatalogCommandNotice { get; }
    ProcessDefinitionDraft DefinitionDraft { get; }
    string? EditorCommandNotice { get; }
    string? ErrorMessage { get; }
    ProcessTimelineEventProjection? EventDetail { get; }
    bool EventDetailDialogOpen { get; }
    bool HasManagerChatAgent { get; }
    IReadOnlyList<ProcessManagerAgentOption> ManagerChatAgents { get; }
    string? ManagerChatErrorMessage { get; }
    ProcessRuntimeHistoryWindow ManagerChatHistoryWindow { get; }
    bool ManagerChatIsLoading { get; }
    string? PendingLaunchStorageKey { get; }
    bool ProcessGraphsHistoryLoaded { get; }
    ProcessRoleEditorState RoleEditorState { get; }
    ProcessTemplateBrowserState TemplateBrowserState { get; }
    bool RunDetailDialogOpen { get; }
    ProcessLiveProcessSnapshot? RunDetailSnapshot { get; }
    int RuntimeEventPage { get; }
    ProcessRuntimeHistoryWindow RuntimeHistoryWindow { get; }
    int SelectedRunViewIndex { get; }
    Guid? SelectedRuntimeRunId { get; }
    ProcessWorkspaceShellProjection? Shell { get; }
}

public enum ProcessCatalogView {
    Dashboard,
    Definitions
}

public enum ProcessWorkspaceDetailTabKey {
        Definition,
        Roles,
        Steps,
        Runs,
        Graphs,
        Analytics,
        Exchange,
        ManagerChat
    }


public sealed record ProcessWorkspaceDetailTabDescriptor(
        ProcessWorkspaceDetailTabKey Key,
        string Text,
        string Icon,
        string Description,
        string? BadgeText);

public sealed record ProcessManagerAgentOption(Guid Id, string Name);
