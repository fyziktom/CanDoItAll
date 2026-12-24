using System.Net;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CanDoItAll.Installer.Contracts;
using CanDoItAll.Installer.Core;
using CanDoItAll.Installer.Windows;

namespace CanDoItAll.Installer.Cli;

[SupportedOSPlatform("windows")]
internal sealed class InstallerCoordinator(InstanceState state) {
    private readonly RetainedRemoval removal = new(state);

    public InstallerReply Status() {
        if (removal.Pending) {
            return removal.Status();
        }
        if (!File.Exists(state.IdentityPath)) {
            return new(InstallerOutcome.Completed, "No managed instance is registered at this location.", Phase: "Absent");
        }
        var instance = state.ReadIdentity();
        var job = state.ReadOperation();
        var selected = state.ReadSelection();
        if (job is { Phase: not Phase.Finished }) {
            bool running;
            try {
                using var check = File.Open(InstallationFiles.Physical(state.JournalLock), FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                running = false;
            } catch (IOException) {
                running = true;
            }
            return new InstallerReply(running ? InstallerOutcome.Pending : InstallerOutcome.RecoveryRequired,
                running ? $"The {job.Action} worker is active." : $"Resume the interrupted {job.Action} operation.",
                job.Id, job.Phase.ToString(), CheckpointPath: job.Checkpoint) {
                CanRollback = !running && job.CanRecoverPrevious(), Trace = OperationDiagnostics.Read(state, job), Shell = state.ShellOptions(),
                InstanceName = instance.Name, InstalledVersion = selected?.Release
            };
        }
        if (selected is null && job is { RecoverPrevious: true, Action: InstallerAction.Adopt }) {
            return new(InstallerOutcome.Completed, "The original script installation is available. Adoption can be reviewed again.", job.Id, "Original");
        }
        using var proc = Host(instance).OwnedProcess();
        var ready = proc is not null && selected is { Removed: false } &&
            File.Exists(state.AdmissionPath + ".ready") && File.ReadAllText(state.AdmissionPath + ".ready").Trim() == proc.Id.ToString();
        return new(ready ? InstallerOutcome.Ready : InstallerOutcome.Completed,
            ready ? "CanDoItAll is running." : selected?.Removed == true ? "The installation is retired. Its data and recovery tools are retained." :
            selected is null ? "Setup is incomplete." : "The instance is stopped.", job?.Id, ready ? "Running" : selected?.Removed == true ? "Removed" : "Stopped",
            ready ? Host(instance).Address.ToString() : null, job?.Checkpoint) {
            Trace = job is null ? null : OperationDiagnostics.Read(state, job), Shell = state.ShellOptions(), InstanceName = instance.Name,
            InstalledVersion = selected?.Release, IpfsControlUrl = ready ? instance.LocalIpfs?.ControlAddress.AbsoluteUri : null
        };
    }

    private WindowsPostgres Database(InstanceIdentity instance) => new(state.Root, instance.Id, instance.LegacyRoot);
    private ProductHost Host(InstanceIdentity instance) => new(state, instance, Database(instance));

    private InstanceIdentity CreateIdentity(InstallerRequest req) {
        var name = string.IsNullOrWhiteSpace(req.DisplayName) ? "CanDoItAll" : req.DisplayName.Trim();
        if (name.Length > 64 || name.Any(c => !char.IsLetterOrDigit(c) && c is not (' ' or '-' or '_' or '.')) || name.EndsWith('.')) {
            throw new InvalidDataException("Use a short instance name containing letters, digits, spaces, dots, underscores or hyphens.");
        }
        var dataRoot = InstallationFiles.Physical(req.DataRoot ?? Path.Combine(state.Root, "data"));
        var defaultData = string.Equals(dataRoot, Path.Combine(state.Root, "data"), StringComparison.OrdinalIgnoreCase);
        if (!defaultData && (InstallationFiles.Within(state.Root, dataRoot) || InstallationFiles.Within(dataRoot, state.Root))) {
            throw new InvalidDataException("Choose the instance data folder or a separate, dedicated data directory.");
        }
        if (req.WebPort is < 1 or > 65535 || req.DatabasePort is < 1 or > 65535 ||
            req.WebPort == req.DatabasePort && req.DatabaseMode != PostgresMode.External) {
            throw new InvalidDataException("Choose distinct valid application and PostgreSQL ports.");
        }
        if (req.Action == InstallerAction.Install && req.DatabaseMode != PostgresMode.External && req.DatabasePort < 1024) {
            throw new InvalidDataException("Choose a managed PostgreSQL port between 1024 and 65535.");
        }
        string? legacy = null;
        var database = new PostgresSettings(req.DatabaseMode switch {
            PostgresMode.Native => PostgresBackend.Native, PostgresMode.Docker => PostgresBackend.Docker,
            PostgresMode.External => PostgresBackend.External, _ => throw new InvalidDataException("Unsupported database mode.")
        }, req.DatabasePort, req.AllowExternalSchemaChanges);
        if (req.Action == InstallerAction.Adopt) {
            legacy = InstallationFiles.Physical(req.LegacyInstallRoot ?? throw new InvalidDataException("Choose the existing script installation."));
            if (InstallationFiles.Within(legacy, state.Root) || InstallationFiles.Within(state.Root, legacy) ||
                    InstallationFiles.Within(legacy, dataRoot) || InstallationFiles.Within(dataRoot, legacy)) {
                throw new InvalidDataException("Use a separate management directory for the adopted installation.");
            }
            LegacyInstallation.Inspect(legacy);
            database = WindowsPostgres.ReadLegacySettings(legacy);
        } else if (req.DatabaseMode == PostgresMode.External && string.IsNullOrWhiteSpace(req.ExternalConnectionString)) {
            throw new InvalidDataException("An external connection string is required.");
        }
        if (Directory.Exists(dataRoot) && Directory.EnumerateFileSystemEntries(dataRoot).Any()) {
            throw new InvalidDataException("New installations require an empty dedicated data location. Use Adopt to preserve an existing installation.");
        }
        req.Shell?.Api?.Validate(req.WebPort, database.Backend == PostgresBackend.External ? null : database.Port);
        req.LocalIpfs?.Validate(req.WebPort, database.Backend == PostgresBackend.External ? null : database.Port, req.Shell?.Api?.Port);
        var endpoint = req.LocalIpfs?.ApiAddress ?? ValidateEndpoint(req.IpfsEndpoint);
        return new(1, Guid.NewGuid(), InstanceState.OwnerSid, state.Root, name, dataRoot, req.WebPort, database, legacy, endpoint?.AbsoluteUri, req.LocalIpfs);
    }

    public async Task<InstallerReply> PlanAsync(InstallerRequest request, CancellationToken ct) {
        if (removal.Pending) {
            var pending = removal.Status();
            return (request.PlannedAction ?? request.Action) == InstallerAction.Resume && pending.OperationId == request.OperationId
                ? new(InstallerOutcome.Completed, "Finish permanent removal of the retained instance.", request.OperationId) : pending;
        }
        return (await ReviewAsync(request, ct)).Reply;
    }

    private async Task<(InstallerReply Reply, PostgresIdentity? External, string? PortableFingerprint, Guid[]? RemovalGenerations)> ReviewAsync(InstallerRequest req, CancellationToken ct) {
        var action = req.Action == InstallerAction.Plan ? req.PlannedAction ?? throw new InvalidDataException("Choose an action for this plan.") : req.Action;
        if (req.LocalIpfs is not null && (action != InstallerAction.Install || !string.IsNullOrWhiteSpace(req.IpfsEndpoint) || req.PortablePath is not null)) {
            throw new InvalidDataException("Select either a new local IPFS installation or an existing endpoint during fresh setup.");
        }
        var instance = File.Exists(state.IdentityPath) ? state.ReadIdentity() : null;
        var previous = instance is null ? null : state.ReadSelection();
        var job = instance is null ? null : state.ReadOperation();
        if (job is { Phase: not Phase.Finished } && req.OperationId != job.Id) {
            throw new InvalidOperationException("An unfinished operation must be reconciled first.");
        }
        if (action is InstallerAction.Resume or InstallerAction.Rollback) {
            if (job is null || job.Phase == Phase.Finished || req.OperationId != job.Id) {
                throw new InvalidOperationException("The selected operation is no longer pending.");
            }
            if (action == InstallerAction.Rollback && !job.CanRecoverPrevious()) {
                throw new InvalidOperationException("Recovery of the previous release is unavailable at this phase.");
            }
            return (new(InstallerOutcome.Completed, action == InstallerAction.Resume ? "Resume the recorded operation." :
                "Recover the previous release before write admission.", job.Id, job.Phase.ToString()), null, null, null);
        }
        if (action is InstallerAction.Install or InstallerAction.Adopt) {
            var releasedAdoption = action == InstallerAction.Adopt && job is
                { Action: InstallerAction.Adopt, RecoverPrevious: true, Phase: Phase.Finished } && previous is null &&
                req.LegacyInstallRoot is not null && string.Equals(instance?.LegacyRoot, InstallationFiles.Physical(req.LegacyInstallRoot), StringComparison.OrdinalIgnoreCase);
            if (instance is not null && !releasedAdoption && (previous is not null || job is not null)) {
                throw new InvalidOperationException("This location already identifies an installation. Choose repair, configure or resume.");
            }
            var desired = CreateIdentity(req with { Action = action });
            CheckAvailablePort(IPAddress.Loopback, desired.WebPort);
            if (desired.LocalIpfs is { } local) {
                CheckAvailablePort(IPAddress.Loopback, local.ApiPort);
                CheckAvailablePort(IPAddress.Loopback, local.ControlPort);
            }
            if (req.Shell?.Api is { } listener) {
                CheckAvailablePort(listener.Address == ProductApiAddress.Loopback ? IPAddress.Loopback : IPAddress.Any, listener.Port);
            }
            if (instance is not null && desired with { Id = instance.Id } != instance) {
                throw new InvalidOperationException("Use the originally registered name, locations and backend to resume setup.");
            }
            instance ??= desired;
        } else if (previous is null) {
            throw new InvalidOperationException("This action requires a registered installation.");
        }
        if (previous?.Removed == true && action is not (InstallerAction.Repair or InstallerAction.Inspect or InstallerAction.Purge or InstallerAction.ExportPortable)) {
            throw new InvalidOperationException("Repair the retained instance before running this operation.");
        }
        var portable = ReviewTransfer(req, action, instance!, previous);
        var previousGenerations = action == InstallerAction.Purge ? removal.Check(instance!, previous!, req.ConfirmInstanceName) : null;
        if (instance?.Postgres.Backend == PostgresBackend.External && action is InstallerAction.Backup or InstallerAction.Restore) {
            throw new InvalidOperationException("Database backups and restoration require coordination with the external PostgreSQL administrator.");
        }
        if (req.Shell is not null && action is not (InstallerAction.Install or InstallerAction.Adopt)) {
            throw new InvalidDataException("Choose launcher and API listener settings during installation or adoption.");
        }
        if (action is InstallerAction.Install or InstallerAction.Configure && req.Onboarding is { } onboarding) {
            onboarding.ValidateStarterSelection();
            if (onboarding.Provider is { } provider) {
                await ProductModelCatalog.RequireAvailableAsync(provider, req.ProviderApiKey, ct);
            }
        }
        if (req.IpfsEndpoint is { Length: > 0 } ipfs && action is InstallerAction.Install or InstallerAction.Configure) {
            await VerifyIpfsAsync(ipfs, ct);
        }
        var external = action == InstallerAction.Install && req.DatabaseMode == PostgresMode.External ?
            await WindowsPostgres.ProbeExternalAsync(req.ExternalConnectionString!, ct) : null;
        var package = NeedsDistribution(action) ? ReleaseStore.InspectDistribution() : ((ReleaseManifest Manifest, string Digest)?)null;
        if (package is { } distribution) {
            if (previous is not null) {
                ReleaseVersion.ValidateTransition(action, previous.Release, previous.ManifestHash, distribution.Manifest, distribution.Digest);
            }
            if (instance!.LocalIpfs is not null && distribution.Manifest.IpfsFiles is not { Length: > 0 }) {
                throw new InvalidDataException("The selected distribution does not include CanDoItAll.IPFS.");
            }
        }
        var restore = action == InstallerAction.Restore
            ? new CheckpointStore(state, instance!, Database(instance!)).Verify(req.CheckpointPath ??
                throw new InvalidDataException("Choose an existing same-account checkpoint.")) : null;
        if (restore is not null && (restore.Selection.Database != previous!.Database ||
            restore.Selection.ProfileId != previous.ProfileId || previous.RequireApiAccess && !restore.Selection.RequireApiAccess)) {
            throw new InvalidOperationException("This checkpoint does not match the selected protected instance.");
        }
        var capture = new {
            action, req.InstanceRoot, req.DisplayName, req.DataRoot, req.WebPort, req.DatabaseMode, req.DatabasePort,
            req.LegacyInstallRoot, req.CheckpointPath, req.IpfsEndpoint, req.LocalIpfs, req.AllowExternalSchemaChanges, req.Onboarding, req.NativePostgresArchive,
            req.Shell, req.PortablePath, portable, req.ConfirmInstanceName, previousGenerations,
            existingInstance = previous is null ? (Guid?)null : instance!.Id, previous, package = package?.Digest, external, restoreOperation = restore?.OperationId
        };
        var token = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(capture, InstallerJson.Options)));
        var message = action switch {
            InstallerAction.Restore => $"Restore profile {restore!.Selection.ProfileId} to {restore.CreatedUtc:yyyy-MM-dd HH:mm:ss} UTC. " +
                "A new checkpoint first preserves current files and database writes. Remote effects cannot be undone.",
            InstallerAction.Backup => "Stop the verified application and capture its database, workspace, keys and vault for this Windows account. External storage is excluded.",
            InstallerAction.Uninstall => "Retire the launcher and stop the owned application and database. Retain data, checkpoints and the recovery executable.",
            InstallerAction.Purge when instance!.LegacyRoot is not null => $"Remove management of {instance.Name} and delete the private manager folder {state.Root}. " +
                "Hand the original launcher back to the script installation. Its database and files stay with that installation.",
            InstallerAction.Purge => $"Permanently remove {instance!.Name}, its owned data at {instance.DataRoot}, and checkpoints inside {state.Root}. " +
                (previousGenerations is { Length: > 0 } ? $"Also remove {previousGenerations.Length} owned file generations from earlier restores. " : "") +
                (instance.Postgres.Backend == PostgresBackend.External ? "The external database remains with its administrator." : "The dedicated database will be deleted."),
            InstallerAction.ExportPortable => "Temporarily start the retained database, export its workspace and database to a passphrase-protected transfer ZIP, then stop it again.",
            InstallerAction.Install when portable is not null => "Create a new instance and import the authenticated workspace, database and API policy. Keep the transfer ZIP.",
            InstallerAction.Adopt => "Verify the legacy installation and database, retire the old launcher and preserve the original profile and data.",
            InstallerAction.Update when instance!.Postgres.Backend == PostgresBackend.External =>
                "Verify the candidate against the existing external schema and profile. This application-only update requires a compatible schema.",
            InstallerAction.Update => "CanDoItAll will stop while the installer backs up your data, applies the update and checks the new version.",
            InstallerAction.Repair => "Reinstall verified immutable application files and repair the recorded backend. Retain data, keys and provider settings.",
            _ => $"{action} instance {instance!.Name} at {instance.Root}."
        };
        return (new InstallerReply(InstallerOutcome.Completed, message, req.OperationId, "Planned") {
            PlanToken = token, InstanceName = instance!.Name, InstalledVersion = previous?.Release
        }, external, portable, previousGenerations);
    }

    private static string? ReviewTransfer(InstallerRequest request, InstallerAction action, InstanceIdentity instance, Selection? previous) {
        if (action != InstallerAction.ExportPortable && request.PortablePath is null && request.ArchivePassword is null) {
            return null;
        }
        if (action is not (InstallerAction.ExportPortable or InstallerAction.Install) || instance.Postgres.Backend == PostgresBackend.External ||
            action == InstallerAction.ExportPortable && previous?.Removed != true) {
            throw new InvalidOperationException("Export a retired, dedicated database or import into a new dedicated database.");
        }
        PortableArchive.ValidatePassphrase(request.ArchivePassword);
        var path = InstallationFiles.Physical(request.PortablePath ?? throw new InvalidDataException("Choose a transfer ZIP file."));
        if (!string.Equals(Path.GetExtension(path), ".zip", StringComparison.OrdinalIgnoreCase) ||
            InstallationFiles.Within(instance.Root, path) || InstallationFiles.Within(instance.DataRoot, path) ||
            instance.LegacyRoot is { } legacy && InstallationFiles.Within(legacy, path) || !Directory.Exists(Path.GetDirectoryName(path))) {
            throw new InvalidDataException("Choose a ZIP in an existing folder outside the installation and its data.");
        }
        if (action == InstallerAction.ExportPortable) {
            if (File.Exists(path) || Directory.Exists(path)) {
                throw new InvalidOperationException("Choose a new transfer ZIP filename. An export cannot overwrite an existing file.");
            }
            return null;
        }
        if (request.Onboarding is not null || request.ProviderApiKey is not null || request.ApiAdminPassword is not null) {
            throw new InvalidDataException("An imported workspace already contains onboarding settings. Configure changes after import.");
        }
        return PortableArchive.Inspect(path, request.ArchivePassword!).Fingerprint;
    }

    public async Task<InstallerReply> ExecuteAsync(InstallerRequest request, CancellationToken ct) {
        if (request.Version != 1 || request.OperationId == Guid.Empty) {
            throw new InvalidDataException("Supply protocol version 1 and a nonempty operation ID.");
        }
        if (request.Action == InstallerAction.Inspect) {
            return Status();
        }
        if (request.Action == InstallerAction.Plan) {
            return await PlanAsync(request, ct);
        }
        if (removal.Pending) {
            return request.Action is InstallerAction.Resume or InstallerAction.Purge ? removal.Complete(request.OperationId) : removal.Status();
        }
        var fresh = !File.Exists(state.IdentityPath);
        if (fresh && request.Action is not (InstallerAction.Install or InstallerAction.Adopt)) {
            throw new InvalidOperationException("The requested instance does not exist.");
        }
        InstanceIdentity? provisional = null;
        if (fresh) {
            provisional = CreateIdentity(request);
            if (request.PortablePath is not null) {
                ReviewTransfer(request, request.Action, provisional, null);
            }
            state.PrepareRoot();
        } else {
            _ = state.ReadIdentity();
        }
        using var writer = state.Lock(state.JournalLock);
        var instance = File.Exists(state.IdentityPath) ? state.ReadIdentity() : provisional!;
        var pending = state.ReadOperation();
        if (pending is { Phase: Phase.Finished } && request.OperationId == pending.Id) {
            if (request.Action != pending.Action && request.Action != InstallerAction.Resume) {
                throw new InvalidOperationException("This operation ID already identifies a different action.");
            }
            return Status();
        }
        if (pending is { Phase: not Phase.Finished }) {
            if (request.OperationId != pending.Id || (request.Action is not (InstallerAction.Resume or InstallerAction.Rollback) && request.Action != pending.Action)) {
                throw new InvalidOperationException("Resume the recorded pending operation before requesting another action.");
            }
            if (request.Action == InstallerAction.Rollback && !pending.RecoverPrevious) {
                if (!pending.CanRecoverPrevious()) {
                    throw new InvalidOperationException("The previous release cannot be recovered automatically at this phase. Resume forward or use an explicit restore after admission.");
                }
                pending = pending with { RecoverPrevious = true, RecoveryId = Guid.NewGuid() };
                state.Save(pending);
            }
            request = state.ReadIntent(pending.Id, instance.Id);
        } else {
            if (request.Action == InstallerAction.Resume) {
                throw new InvalidOperationException("No operation requires resumption.");
            }
            var (plan, reviewedExternal, portableFingerprint, generations) = await ReviewAsync(request, ct);
            if ((request.PlanToken is not null || request.Action == InstallerAction.Purge) && request.PlanToken != plan.PlanToken) {
                throw new InvalidOperationException("The reviewed installation plan has changed. Review a new plan.");
            }
            if (request.Action == InstallerAction.Restore && (!request.ConfirmRestore || string.IsNullOrWhiteSpace(request.CheckpointPath))) {
                throw new InvalidOperationException("Select a checkpoint and confirm that later writes may be replaced.");
            }
            if (request.Action == InstallerAction.Configure && request.Onboarding is null && request.IpfsEndpoint is null) {
                throw new InvalidDataException("Choose settings to configure.");
            }
            if (!File.Exists(state.IdentityPath)) {
                InstallationFiles.Write(state.IdentityPath, instance);
            }
            (ReleaseManifest Manifest, string Digest)? package = NeedsDistribution(request.Action) ? ReleaseStore.InspectDistribution() : null;
            var previous = state.ReadSelection();
            using var process = Host(instance).OwnedProcess();
            pending = new(1, request.OperationId, request.Action, Phase.Planned, previous,
                package?.Manifest.Release ?? previous?.Release,
                package.HasValue ? new ReleaseStore(state).SelectSlot(package.Value.Manifest, package.Value.Digest, request.OperationId) : previous?.Slot,
                package?.Digest ?? previous?.ManifestHash, previous?.Database, ProfileId: previous?.ProfileId,
                ProfileFingerprint: previous?.ProfileFingerprint, DatasetNamespace: previous?.DatasetNamespace, WasRunning: process is not null,
                RestoreSource: request.Action == InstallerAction.Restore ? InstallationFiles.Physical(request.CheckpointPath!) : null,
                ReviewedExternal: reviewedExternal, PortableFingerprint: portableFingerprint, RemovalGenerations: generations);
            state.SaveIntent(request, instance.Id);
            state.Save(pending);
        }
        var database = Database(instance);
        var operation = new LifecycleOperation(state, instance, request, pending, database);
        try {
            if (pending.Action == InstallerAction.Purge) {
                await database.WithOriginalLeaseAsync(async token => {
                    await removal.PrepareAsync(instance, pending.Previous!, pending, database, token);
                    return true;
                }, ct);
                writer.Dispose();
                return removal.Complete(pending.Id);
            }
            if (request.Action is InstallerAction.Install or InstallerAction.Adopt && request.Shell is not null) {
                state.SaveShell(request.Shell);
            }
            var registered = request.Action is not (InstallerAction.Install or InstallerAction.Adopt or InstallerAction.Update or InstallerAction.Repair)
                || InstanceDiscovery.TryRemember(instance);
            OperationDiagnostics.Observe(state, pending);
            var result = await database.WithOriginalLeaseAsync(operation.RunAsync, ct);
            return result with {
                Message = registered ? result.Message : result.Message + " Windows could not save the discovery record. Open this instance by folder.",
                Trace = OperationDiagnostics.Read(state, state.ReadOperation()!), Shell = state.ShellOptions()
            };
        } catch (Exception error) when (error is not OutOfMemoryException) {
            if (!removal.Pending) {
                OperationDiagnostics.Fail(state, state.ReadOperation()!, error);
            }
            throw;
        }
    }

    private static void CheckAvailablePort(IPAddress address, int port) {
        using var socket = new System.Net.Sockets.Socket(System.Net.Sockets.AddressFamily.InterNetwork,
            System.Net.Sockets.SocketType.Stream, System.Net.Sockets.ProtocolType.Tcp) { ExclusiveAddressUse = true };
        try {
            socket.Bind(new IPEndPoint(address, port));
        } catch (System.Net.Sockets.SocketException error) {
            throw new InvalidOperationException($"Windows could not reserve port {port} on {address}. Choose another free port.", error);
        }
    }

    private static bool NeedsDistribution(InstallerAction action) => action is
        InstallerAction.Install or InstallerAction.Adopt or InstallerAction.Repair or InstallerAction.Update or InstallerAction.ExportPortable;

    private static Uri? ValidateEndpoint(string? address) {
        if (string.IsNullOrWhiteSpace(address)) {
            return null;
        }
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.UserInfo.Length != 0 || uri.Query.Length != 0 ||
            uri.Fragment.Length != 0 || (uri.Scheme != Uri.UriSchemeHttps && !(uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback))) {
            throw new InvalidDataException("Use an HTTPS IPFS API endpoint or an HTTP loopback endpoint without embedded credentials.");
        }
        return uri;
    }

    private static async Task VerifyIpfsAsync(string address, CancellationToken ct) {
        var uri = ValidateEndpoint(address)!;
        var root = uri.AbsolutePath.TrimEnd('/').EndsWith("/api/v0", StringComparison.Ordinal) ? uri.AbsoluteUri.TrimEnd('/') :
            uri.AbsoluteUri.TrimEnd('/') + "/api/v0";
        using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(8) };
        using var response = await client.GetAsync(new Uri(root + "/version"), HttpCompletionOption.ResponseHeadersRead, ct);
        if (response.StatusCode != HttpStatusCode.OK) {
            throw new InvalidOperationException("The selected IPFS API did not confirm version discovery.");
        }
        await response.Content.LoadIntoBufferAsync(64 * 1024, ct);
        using var json = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(ct));
        if (!json.RootElement.EnumerateObject().Any(p => string.Equals(p.Name, "Version", StringComparison.OrdinalIgnoreCase) &&
                p.Value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(p.Value.GetString()))) {
            throw new InvalidDataException("The IPFS endpoint did not return a version response.");
        }
    }
}
