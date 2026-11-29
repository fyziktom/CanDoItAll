using CanDoItAll.Installer.Core;

namespace CanDoItAll.Installer.Ui;

public partial class InstallerWizard {
    private enum Page { Instance, Storage, Workspace, Review, Operation }
    private enum StatusPhase { Unknown, Absent, Running, Stopped, Removed, Original }

    private static readonly InstallerAction[] Maintenance = [
        InstallerAction.Configure, InstallerAction.Repair, InstallerAction.Backup,
        InstallerAction.Restore, InstallerAction.Update, InstallerAction.Uninstall
    ];

    private WizardDraft draft = new();
    private Page page;
    private InstallerReply? status;
    private InstallerReply? preview;
    private InstallerReply? result;
    private Guid operationId;
    private string? error;
    private string progress = "";
    private bool busy;
    private bool disposed;
    private IReadOnlyList<InstallerAction> AvailableActions {
        get {
            var phase = Enum.TryParse<StatusPhase>(status?.Phase, out var reported) ? reported : StatusPhase.Unknown;
            return (status?.Outcome, phase) switch {
                (InstallerOutcome.Pending, _) or (InstallerOutcome.Refused, _) => [],
                (InstallerOutcome.RecoveryRequired, _) when status?.OperationId is null => [],
                (InstallerOutcome.RecoveryRequired, _) when status?.CanRollback == true =>
                    [InstallerAction.Resume, InstallerAction.Rollback],
                (InstallerOutcome.RecoveryRequired, _) => [InstallerAction.Resume],
                (_, StatusPhase.Removed) => [InstallerAction.Repair],
                (_, StatusPhase.Original) => [InstallerAction.Adopt],
                (InstallerOutcome.Ready, _) => [InstallerAction.Stop, .. Maintenance],
                (_, StatusPhase.Stopped) => [InstallerAction.Start, .. Maintenance],
                _ => [InstallerAction.Install, InstallerAction.Adopt]
            };
        }
    }

    protected override async Task OnInitializedAsync() {
        draft.InstanceRoot = Client.LastInstanceRoot;
        await InspectAsync(false);
    }

    private void ForgetStatus() {
        status = null;
        SelectAction(InstallerAction.Install);
    }

    private void SelectAction(InstallerAction action) {
        draft = new() { InstanceRoot = draft.InstanceRoot, Action = action };
        preview = null;
        error = null;
    }

    private Task InspectAsync() => InspectAsync(true);

    private async Task InspectAsync(bool remember) {
        await RunAsync(async () => {
            if (!Path.IsPathFullyQualified(draft.InstanceRoot)) {
                throw new ArgumentException("Enter an absolute instance folder.");
            }
            status = await Client.SendAsync(new() { Action = InstallerAction.Inspect, InstanceRoot = draft.InstanceRoot });
            var actions = AvailableActions;
            if (actions.Count > 0 && !actions.Contains(draft.Action)) {
                SelectAction(actions[0]);
            }
            if (remember) {
                Client.RememberInstance(draft.InstanceRoot);
            }
        });
    }

    private async Task NextAsync() {
        if (page == Page.Instance && draft.Action == InstallerAction.Install) {
            page = Page.Storage;
            error = null;
            return;
        }
        if (page != Page.Workspace && draft.HasOnboarding) {
            page = Page.Workspace;
            error = null;
            return;
        }

        await RunAsync(async () => {
            var pendingAction = draft.Action is InstallerAction.Resume or InstallerAction.Rollback;
            if (pendingAction && status?.OperationId is null) {
                throw new ArgumentException("Check this instance's status to identify the pending operation.");
            }
            operationId = pendingAction ? status!.OperationId!.Value : Guid.NewGuid();
            var request = draft.CreateRequest(preview: true, operationId);
            preview = await Client.SendAsync(request);
            Client.RememberInstance(request.InstanceRoot);
            page = Page.Review;
        });
    }

    private async Task ApplyAsync() {
        await RunAsync(async () => {
            var request = draft.CreateRequest(preview: false, operationId, preview?.PlanToken);
            page = Page.Operation;
            result = null;
            progress = "Contacting the maintenance worker.";
            StateHasChanged();
            try {
                var worker = Client.SendAsync(request);
                while (!disposed && await Task.WhenAny(worker, Task.Delay(TimeSpan.FromSeconds(3))) != worker) {
                    if (disposed) {
                        break;
                    }
                    try {
                        var observed = await Client.SendAsync(new() { Action = InstallerAction.Inspect, InstanceRoot = request.InstanceRoot });
                        if (observed.OperationId == request.OperationId) {
                            progress = observed.Phase is null ? observed.Message : $"{observed.Phase}. {observed.Message}";
                        }
                    } catch (Exception ex) when (ex is IOException or InvalidOperationException or System.Text.Json.JsonException) {
                        progress = "Live status is unavailable. Waiting for the worker's result.";
                    }
                    if (!disposed) {
                        StateHasChanged();
                    }
                }
                result = await worker;
            } finally {
                draft.ApiKey = "";
                draft.ExternalConnectionString = "";
                draft.ApiAdminPassword = "";
            }
        });
    }

    private async Task ReturnAsync() {
        page = Page.Instance;
        result = null;
        ForgetStatus();
        await InspectAsync();
    }

    private void Back() {
        page = page switch {
            Page.Review when draft.HasOnboarding => Page.Workspace,
            Page.Workspace when draft.Action == InstallerAction.Install => Page.Storage,
            _ => Page.Instance
        };
        error = null;
        preview = null;
    }

    private static Uri? VerifiedApplicationUri(InstallerReply? reply) {
        if (reply?.Outcome is not (InstallerOutcome.Ready or InstallerOutcome.Completed)
                || !Uri.TryCreate(reply.ApplicationUrl, UriKind.Absolute, out var uri)
                || uri.Scheme != Uri.UriSchemeHttp || !uri.IsLoopback || uri.UserInfo.Length != 0
                || uri.Query.Length != 0 || uri.Fragment.Length != 0 || uri.AbsolutePath != "/") {
            return null;
        }
        return uri;
    }

    private Task OpenApplicationAsync(Uri application) => RunAsync(() => Client.OpenApplicationAsync(application));

    private async Task RunAsync(Func<Task> action) {
        if (busy || disposed) {
            return;
        }
        error = null;
        busy = true;
        try {
            await action();
        } catch (ArgumentException ex) {
            error = ex.Message;
        } catch (InvalidOperationException ex) {
            error = ex.Message;
        } catch (Exception) {
            error = "The maintenance worker could not confirm the operation. Check the instance status before retrying.";
        } finally {
            busy = false;
        }
    }

    private static string ActionLabel(InstallerAction action) => action switch {
        InstallerAction.Install => "Install a new instance",
        InstallerAction.Adopt => "Adopt an existing installation",
        InstallerAction.Start => "Start CanDoItAll",
        InstallerAction.Stop => "Stop CanDoItAll",
        InstallerAction.Configure => "Configure workspace and AI",
        InstallerAction.Repair => "Repair or reinstall application files",
        InstallerAction.Backup => "Create a checkpoint",
        InstallerAction.Restore => "Restore a checkpoint",
        InstallerAction.Update => "Update from this package",
        InstallerAction.Uninstall => "Uninstall and retain data",
        InstallerAction.Resume => "Resume interrupted maintenance",
        InstallerAction.Rollback => "Recover the previous release before activation",
        _ => throw new ArgumentOutOfRangeException(nameof(action))
    };

    public void Dispose() {
        disposed = true;
        draft.ApiKey = "";
        draft.ExternalConnectionString = "";
        draft.ApiAdminPassword = "";
    }
}
