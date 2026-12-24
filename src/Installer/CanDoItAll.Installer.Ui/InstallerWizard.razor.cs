using CanDoItAll.Installer.Core;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace CanDoItAll.Installer.Ui;

public partial class InstallerWizard {
    private enum Page { Instance, Storage, Workspace, Review, Operation }
    private enum StatusPhase { Unknown, Absent, Running, Stopped, Removed, Original }

    private static readonly InstallerAction[] Maintenance = [
        InstallerAction.Configure, InstallerAction.Repair, InstallerAction.Backup,
        InstallerAction.Restore, InstallerAction.Uninstall
    ];

    private WizardDraft draft = new();
    private Page page;
    private ElementReference stepHeading;
    private ElementReference selectionHeading;
    private bool focusSelection;
    private bool focusStep;
    [Inject] private IJSRuntime JavaScript { get; set; } = null!;
    private string Heading => page switch {
        Page.Instance => "Choose an instance",
        Page.Storage => "Instance and storage",
        Page.Workspace => "Workspace and AI",
        Page.Review when draft.Action == InstallerAction.Install => "Review installation",
        Page.Review when draft.Action == InstallerAction.Update => "Review update",
        Page.Review => $"Review {ActionLabel(draft.Action).ToLowerInvariant()}",
        _ => OperationHeading
    };
    private InstallerReply? status;
    private InstallerReply? preview;
    private InstallerReply? result;
    private Guid operationId;
    private string? error;
    private InstallerReply? live;
    private DiscoveryResult found = new([], 0);
    private string? discoveryError;
    private string? monitorMessage;
    private string? exportMessage;
    private bool discovering = true;
    private bool exporting;
    private readonly CancellationTokenSource lifetime = new();
    private bool Succeeded => result?.Outcome is InstallerOutcome.Completed or InstallerOutcome.Ready;
    private bool NeedsAttention => !Succeeded && (result is not null || !busy);
    private bool Resuming => draft.Action is InstallerAction.Resume or InstallerAction.Rollback;
    private bool CanApply => preview?.Outcome == InstallerOutcome.Completed && (Resuming
        ? preview.OperationId == operationId && status?.OperationId == operationId
        : !string.IsNullOrWhiteSpace(preview.PlanToken));
    private bool UpdateAvailable => ReleaseVersion.IsNewer(status?.InstalledVersion, found.BundledVersion);
    private string SelectionTitle => draft.Action switch {
        InstallerAction.Adopt => "Adopt an installation",
        InstallerAction.Install when status?.Phase == nameof(StatusPhase.Absent) => "New instance",
        _ when status?.InstanceName is { } name => $"Selected instance · {name}",
        _ => "Instance details"
    };
    private string OperationHeading => result?.Outcome switch {
        InstallerOutcome.Completed or InstallerOutcome.Ready when draft.Action == InstallerAction.Install => "Installation complete",
        InstallerOutcome.Completed or InstallerOutcome.Ready when draft.Action == InstallerAction.Update => "Update complete",
        InstallerOutcome.Completed or InstallerOutcome.Ready => "Operation complete",
        InstallerOutcome.RecoveryRequired => "Recovery required",
        InstallerOutcome.Refused => "Operation could not proceed",
        _ when !busy => "Check the operation status",
        _ when draft.Action == InstallerAction.Install => "Installing CanDoItAll",
        _ when draft.Action == InstallerAction.Adopt => "Adopting your installation",
        _ => ActionLabel(draft.Action)
    };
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
                (_, StatusPhase.Removed) => [InstallerAction.Repair, InstallerAction.ExportPortable, InstallerAction.Purge],
                (_, StatusPhase.Original) => [InstallerAction.Adopt],
                (InstallerOutcome.Ready, _) => MaintenanceActions(InstallerAction.Stop),
                (_, StatusPhase.Stopped) => MaintenanceActions(InstallerAction.Start),
                _ => [InstallerAction.Install, InstallerAction.Adopt]
            };
        }
    }

    private InstallerAction[] MaintenanceActions(InstallerAction first) => UpdateAvailable
        ? [first, InstallerAction.Update, .. Maintenance]
        : [first, .. Maintenance];

    private void NavigateTo(Page target) {
        if (target != page) {
            page = target;
            focusStep = true;
        }
    }

    protected override async Task OnAfterRenderAsync(bool firstRender) {
        if (!focusStep && !focusSelection) {
            return;
        }
        var selection = focusSelection && page == Page.Instance && !discovering;
        focusSelection = false;
        focusStep = false;
        var expected = page;
        try {
            await using var module = await JavaScript.InvokeAsync<IJSObjectReference>("import", "./_content/CanDoItAll.Installer.Ui/wizard-navigation.js");
            if (!disposed && page == expected) {
                await module.InvokeVoidAsync("focusStep", selection ? selectionHeading : stepHeading, selection);
            }
        } catch (JSDisconnectedException) {
            // The window closed during navigation.
        }
    }

    protected override async Task OnInitializedAsync() {
        draft.InstanceRoot = Client.LastInstanceRoot;
        await DiscoverAsync();
        var selected = found.Instances.FirstOrDefault(i => SameRoot(i.Root, draft.InstanceRoot)) ??
            (found.Instances.Length == 1 ? found.Instances[0] : null);
        if (selected is not null) {
            await ChooseAsync(selected, focus: false);
        } else {
            await InspectAsync(false);
        }
    }

    private async Task DiscoverAsync() {
        discovering = true;
        discoveryError = null;
        try {
            found = await Client.DiscoverAsync();
        } catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or InvalidOperationException or UnauthorizedAccessException) {
            found = new([], 0);
            discoveryError = "Automatic discovery could not finish. Select an instance folder or try Find instances again.";
        } finally {
            discovering = false;
        }
    }

    private bool SameRoot(string first, string second) =>
        Client.PathComparer.Equals(Path.TrimEndingDirectorySeparator(first), Path.TrimEndingDirectorySeparator(second));

    private static string KindLabel(InstallationKind kind) => kind switch {
        InstallationKind.Retained => "Uninstalled · data retained",
        InstallationKind.Interrupted => "Maintenance in progress or interrupted",
        InstallationKind.Legacy => "Original script installation",
        _ => "Managed instance"
    };

    private string NewRoot() {
        var initial = Client.DefaultInstanceRoot;
        var candidate = initial;
        for (var number = 2; found.Instances.Any(item => SameRoot(item.Root, candidate)); number++) {
            candidate = initial + "-" + number.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        return candidate;
    }

    private async Task ChooseAsync(FoundInstallation item, bool update = false, bool focus = true) {
        if (busy || discovering || disposed) {
            return;
        }
        draft.InstanceRoot = item.Kind == InstallationKind.Legacy ? NewRoot() : item.Root;
        ForgetStatus();
        await InspectAsync(false);
        if (disposed || page != Page.Instance || error is not null) {
            return;
        }
        focusSelection = focus;
        if (item.Kind == InstallationKind.Legacy) {
            SelectAction(InstallerAction.Adopt);
            draft.LegacyInstallRoot = item.Root;
        } else {
            Client.RememberInstance(item.Root);
            if (update) {
                if (!AvailableActions.Contains(InstallerAction.Update)) {
                    error = "This instance can no longer be updated from this installer. Check its current status.";
                    return;
                }
                SelectAction(InstallerAction.Update);
                await NextAsync();
            }
        }
    }

    private async Task NewInstanceAsync() {
        draft.InstanceRoot = NewRoot();
        ForgetStatus();
        await InspectAsync(false);
        focusSelection = true;
    }

    private async Task RefreshAsync() {
        await DiscoverAsync();
        await InspectAsync(false);
    }

    private void ForgetStatus() {
        status = null;
        exportMessage = null;
        SelectAction(InstallerAction.Install);
    }

    private void SelectAction(InstallerAction action) {
        draft = new() { InstanceRoot = draft.InstanceRoot, Action = action };
        preview = null;
        error = null;
    }

    private void ImportChanged() {
        if (draft.ImportPortable && draft.DatabaseMode == PostgresMode.External) {
            draft.DatabaseMode = PostgresMode.Native;
            draft.ExternalConnectionString = "";
            draft.AllowExternalSchemaChanges = false;
        }
        if (!draft.ImportPortable) {
            draft.PortablePath = "";
            draft.ArchivePassword = "";
        }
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
            if (status is { Outcome: InstallerOutcome.Pending, OperationId: { } id }) {
                operationId = id;
                draft.Action = status.Trace?.Action ?? InstallerAction.Resume;
                live = status;
                result = null;
                NavigateTo(Page.Operation);
                StateHasChanged();
                await MonitorAsync(draft.InstanceRoot, null);
            }
        });
    }

    private async Task NextAsync() {
        if (page == Page.Instance && draft.Action == InstallerAction.Install) {
            NavigateTo(Page.Storage);
            error = null;
            return;
        }
        if (page != Page.Workspace && draft.HasOnboarding) {
            NavigateTo(Page.Workspace);
            error = null;
            return;
        }

        await RunAsync(async () => {
            if (Resuming && status?.OperationId is null) {
                throw new ArgumentException("Check this instance's status to identify the pending operation.");
            }
            operationId = Resuming ? status!.OperationId!.Value : Guid.NewGuid();
            var request = draft.CreateRequest(preview: true, operationId);
            preview = await Client.SendAsync(request);
            Client.RememberInstance(request.InstanceRoot);
            NavigateTo(Page.Review);
        });
    }

    private async Task ApplyAsync() {
        if (page != Page.Review || !CanApply) {
            return;
        }
        await RunAsync(async () => {
            var request = draft.CreateRequest(preview: false, operationId, preview?.PlanToken);
            NavigateTo(Page.Operation);
            live = null;
            result = null;
            exportMessage = null;
            monitorMessage = null;
            StateHasChanged();
            try {
                await MonitorAsync(request.InstanceRoot, Client.SendAsync(request));
            } finally {
                draft.ApiKey = "";
                draft.ExternalConnectionString = "";
                draft.ApiAdminPassword = "";
                draft.ArchivePassword = "";
            }
        });
    }

    private async Task MonitorAsync(string root, Task<InstallerReply>? worker) {
        while (!disposed) {
            var tick = Task.Delay(TimeSpan.FromSeconds(1.5), lifetime.Token);
            if (worker is not null && await Task.WhenAny(worker, tick) == worker) {
                try {
                    result = await worker;
                    if (result.Outcome != InstallerOutcome.Pending) {
                        monitorMessage = null;
                        return;
                    }
                    live = result;
                    result = null;
                } catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or InvalidOperationException) {
                    monitorMessage = "The worker connection ended. Checking the recorded operation.";
                }
                worker = null;
            } else {
                await tick;
            }
            if (disposed) {
                return;
            }
            try {
                var observed = await Client.SendAsync(new() { Action = InstallerAction.Inspect, InstanceRoot = root });
                if (observed.OperationId == operationId) {
                    live = observed;
                    monitorMessage = null;
                    if (worker is null && observed.Outcome != InstallerOutcome.Pending) {
                        result = observed;
                        return;
                    }
                } else if (worker is null) {
                    monitorMessage = "The selected operation is no longer current. Check the instance before starting another operation.";
                    return;
                }
            } catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or InvalidOperationException) {
                monitorMessage = "Live status is unavailable. The last confirmed stage is shown.";
                if (worker is null) {
                    return;
                }
            }
            if (!disposed) {
                StateHasChanged();
            }
        }
    }

    private async Task ExportAsync(InstallerReply? reply) {
        if (exporting) {
            return;
        }
        exporting = true;
        try {
            var id = reply?.OperationId ?? operationId;
            var action = reply?.Trace?.Action ?? draft.Action;
            var diagnostic = new InstallerDiagnostic(1, DateTimeOffset.UtcNow, id, action, reply?.Outcome ?? InstallerOutcome.Pending,
                action == InstallerAction.Install && preview is not null ? draft.DatabaseMode : null, reply?.Trace,
                found.BundledVersion ?? typeof(InstallerWizard).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
                    .OfType<System.Reflection.AssemblyInformationalVersionAttribute>().SingleOrDefault()?.InformationalVersion ?? "unknown",
                Environment.OSVersion.VersionString);
            exportMessage = await Client.SaveDiagnosticAsync(diagnostic) ? "Installation log saved." : null;
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or System.Runtime.InteropServices.COMException) {
            exportMessage = "Windows could not save the log. Choose another local folder and try again.";
        } finally {
            exporting = false;
        }
    }

    private async Task ReturnAsync() {
        NavigateTo(Page.Instance);
        result = null;
        live = null;
        monitorMessage = null;
        ForgetStatus();
        await DiscoverAsync();
        await InspectAsync();
    }

    private void Back() {
        NavigateTo(page switch {
            Page.Review when draft.HasOnboarding => Page.Workspace,
            Page.Review when draft.Action == InstallerAction.Install => Page.Storage,
            Page.Workspace when draft.Action == InstallerAction.Install => Page.Storage,
            _ => Page.Instance
        });
        error = null;
        preview = null;
    }

    private static Uri? VerifiedApplicationUri(InstallerReply? reply, bool ipfs = false) {
        if (reply?.Outcome is not (InstallerOutcome.Ready or InstallerOutcome.Completed)
                || !Uri.TryCreate(ipfs ? reply.IpfsControlUrl : reply.ApplicationUrl, UriKind.Absolute, out var uri)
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
        } catch (OperationCanceledException) when (disposed) {
        } catch (InvalidDataException ex) {
            error = ex.Message;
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
        InstallerAction.ExportPortable => "Export retained data to a portable ZIP",
        InstallerAction.Purge => "Permanently delete the retained instance",
        InstallerAction.Resume => "Resume interrupted maintenance",
        InstallerAction.Rollback => "Recover the previous release before activation",
        _ => throw new ArgumentOutOfRangeException(nameof(action))
    };

    public void Dispose() {
        disposed = true;
        lifetime.Cancel();
        lifetime.Dispose();
        draft.ApiKey = "";
        draft.ExternalConnectionString = "";
        draft.ApiAdminPassword = "";
        draft.ArchivePassword = "";
    }
}
