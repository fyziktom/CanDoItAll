using CanDoItAll.Processes.Projections;
using CanDoItAll.Processes.UI;
using CanDoItAll.Web.Collaboration;

namespace CanDoItAll.Web.Components.Collaboration;

public partial class SharedAutomationCatalog : IProcessCatalogSession, IProcessCanvasSession {
    private readonly ProcessNodeSettingsState settings = new();
    ProcessNodeSettingsState IProcessCanvasSession.NodeSettings => settings;
    bool IProcessCanvasSession.EditorBusy => loading || saving;
    ProcessDefinitionEditorProjection? IProcessCanvasSession.CurrentEditor => process?.Editor;
    ProcessWorkspaceShellScope IProcessCanvasSession.ResolveScope() => ProcessWorkspaceShellScope.Global;

    Task IProcessCanvasSession.ExecuteDefinitionRoleEditorCommandAsync(ProcessDefinitionRoleEditorCommand command) =>
        SaveDraftAsync(async () => {
            var receipt = await Reader.SaveRoleAsync(processKey, command, lifetime.Token);
            return new(receipt.Status == ProcessDefinitionRoleCommandStatus.Accepted, receipt.Summary, Role: receipt);
        });

    Task IProcessCanvasSession.ExecuteDefinitionStepEditorCommandAsync(ProcessDefinitionStepEditorCommand command) =>
        SaveDraftAsync(async () => {
            var receipt = await Reader.SaveStepAsync(processKey, command, lifetime.Token);
            return new(receipt.Status == ProcessDefinitionStepCommandStatus.Accepted, receipt.Summary, Step: receipt);
        });

    private Task SaveProcessAsync(ProcessDefinitionCanvasCommand command) =>
        SaveDraftAsync(async () => {
            var receipt = await Reader.SaveProcessAsync(processKey, command, lifetime.Token);
            return new(receipt.Status == ProcessDefinitionCanvasCommandStatus.Accepted, receipt.Summary, Canvas: receipt);
        });

    private sealed record CommandResult(bool Accepted, string Summary, ProcessDefinitionCanvasCommandReceipt? Canvas = null,
        ProcessDefinitionStepCommandReceipt? Step = null, ProcessDefinitionRoleCommandReceipt? Role = null) {
        internal SharedProcessGraph Apply(SharedProcessGraph current) {
            if (current.Editor is not { } editor) {
                return current;
            }
            var canvas = current.Canvas with { LastCommandReceipt = Canvas };
            return current with {
                Canvas = canvas,
                Editor = editor with {
                    Canvas = canvas,
                    StepEditor = editor.StepEditor is { } step ? step with { LastCommandReceipt = Step } : null,
                    RoleEditor = editor.RoleEditor is { } role ? role with { LastCommandReceipt = Role } : null
                }
            };
        }
    }

    private async Task SaveDraftAsync(Func<Task<CommandResult>> save) {
        await WriteAsync(async () => {
            if (process is not { Editable: true }) {
                throw new UnauthorizedAccessException();
            }
            StateHasChanged();
            var result = await save();
            writeError = result.Accepted ? null : result.Summary;
            try {
                var current = await Reader.ProcessGraphAsync(processKey, lifetime.Token, ProjectId);
                process = current is null ? null : result.Apply(current);
            } catch (Exception error) when (error is not OperationCanceledException) {
                process = null;
                failed = true;
                Logger.LogWarning("Process command completed but reloading failed ({Failure}).", error.GetType().Name);
                writeError = result.Accepted ? "Changes saved. Reload the process to see its current revision." : result.Summary;
            }
        });
        StateHasChanged();
    }

    private ProcessDefinitionCatalogItemStatus? processStatus;
    private ProcessDefinitionCatalogScopeKind processScope = ProcessDefinitionCatalogScopeKind.All;
    private string pendingSearch = string.Empty;
    private ProcessDefinitionCatalogQueryProjection ProcessQuery => new(search, null, processScope, 25) {
        StatusFilter = processStatus, PageNumber = number
    };
    ProcessDefinitionCatalogProjection IProcessCatalogSession.DefinitionCatalog => processes!.Catalog;
    bool IProcessCatalogSession.IsBusy => loading || saving;
    string IProcessCatalogSession.PendingSearchText => pendingSearch;
    long IProcessCatalogSession.DefinitionFilterRevision => revision;
    ProcessDefinitionCatalogScopeKind IProcessCatalogSession.SelectedDefinitionScope => processScope;
    ProcessDefinitionCatalogItemStatus? IProcessCatalogSession.SelectedDefinitionStatus => processStatus;
    void IProcessCatalogSession.UpdateDefinitionSearchText(string value) => pendingSearch = value;

    Task IProcessCatalogSession.ApplyDefinitionSearchAsync() => ChangeCatalogAsync();
    Task IProcessCatalogSession.SelectDefinitionPageAsync(int page) => ChangeCatalogAsync(page);

    Task IProcessCatalogSession.SelectDefinitionScopeAsync(ProcessDefinitionCatalogScopeKind scopeKind) {
        processScope = scopeKind;
        return ChangeCatalogAsync();
    }

    Task IProcessCatalogSession.SelectDefinitionStatusAsync(ProcessDefinitionCatalogItemStatus? selected) {
        processStatus = selected;
        return ChangeCatalogAsync();
    }

    Task IProcessCatalogSession.ResetDefinitionFiltersAsync() {
        processScope = ProcessDefinitionCatalogScopeKind.All;
        processStatus = null;
        pendingSearch = string.Empty;
        return ChangeCatalogAsync();
    }

    private async Task ChangeCatalogAsync(int page = 1) {
        search = pendingSearch.Trim();
        number = page;
        await LoadAsync();
        StateHasChanged();
    }

    Task IProcessCatalogSession.SelectDefinitionAsync(ProcessDefinitionCatalogItemKey key) {
        if (processes?.Catalog.Items.Any(item => item.Key == key) == true) {
            Navigation.NavigateTo(ProcessUrl(key.Value, ProjectId));
        }
        return Task.CompletedTask;
    }
}
