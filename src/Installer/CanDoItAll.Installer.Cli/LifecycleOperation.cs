using System.Runtime.Versioning;
using CanDoItAll.Installer.Contracts;
using CanDoItAll.Installer.Core;
using CanDoItAll.Installer.Windows;

namespace CanDoItAll.Installer.Cli;

[SupportedOSPlatform("windows")]
internal sealed class LifecycleOperation(InstanceState state, InstanceIdentity instance, InstallerRequest request,
    Operation pending, WindowsPostgres db) {
    private Operation job = pending;
    private readonly ProductHost host = new(state, instance, db);
    private readonly ReleaseStore releases = new(state);
    private readonly CheckpointStore checkpoints = new(state, instance, db);

    public async Task<InstallerReply> RunAsync(CancellationToken ct) {
        if (job.Action == InstallerAction.ExportPortable) {
            return await ExportRetainedAsync(ct);
        }
        if (job.RecoverPrevious) {
            return await RecoverPreviousAsync(ct);
        }
        var interruptedCapture = job.Phase == Phase.DatabaseReady && job.Database is not null &&
            job.Action is InstallerAction.Backup or InstallerAction.Update or InstallerAction.Restore or InstallerAction.Adopt;
        if (job.Phase < Phase.WritesEnabled) {
            if (job.Phase == Phase.Planned) {
                if (job.Action == InstallerAction.Adopt) {
                    LegacyDeployment.Capture(state, instance);
                }
                if (job.Action == InstallerAction.Restore) {
                    var source = checkpoints.Verify(job.RestoreSource!);
                    if (source.Selection.Database != job.Previous!.Database || source.Selection.ProfileId != job.Previous.ProfileId ||
                        job.Previous.RequireApiAccess && !source.Selection.RequireApiAccess) {
                        throw new InvalidOperationException("The restore source does not match the current database and profile.");
                    }
                    releases.Verify(source.Selection.Slot, source.Selection.ManifestHash, source.Selection.Release);
                }
                if (job.Action == InstallerAction.Backup && !string.IsNullOrWhiteSpace(request.CheckpointPath)) {
                    checkpoints.ValidateLocation(request.CheckpointPath);
                }
            }
            if (job.Action != InstallerAction.Start || !job.WasRunning) {
                state.Gate(instance, job.Previous?.Release, false);
                await host.StopAsync(ct);
            } else {
                await host.StartAsync(job.Previous!, ct);
                Advance(Phase.Finished);
                return Finish();
            }
            using (state.Lock(state.HostLock)) {
                // A previous worker's product subprocess can outlive the worker. Refuse until it releases ownership.
                using (state.Lock(state.AdmissionPath + ".bridge")) {
                }
                if (interruptedCapture || request.PortablePath is not null && job.Phase >= Phase.DatabaseReady && job.Database is not null) {
                    await db.StartAsync(instance.Postgres, job.Database!, ct);
                }
                var adopting = job.Action == InstallerAction.Adopt;
                LegacyInstallation.Fence(instance, adopting, inspectOnly: adopting && job.Phase < Phase.CheckpointReady);
                if (job.Phase < Phase.Closed) {
                    Advance(Phase.Closed);
                }
                await PrepareReleaseAsync(ct);
                await PrepareDatabaseAsync(ct);
                if (job.Action is InstallerAction.Stop or InstallerAction.Uninstall) {
                    if (instance.Postgres.Backend != PostgresBackend.External) {
                        await db.StopAsync(instance.Postgres, job.Database!, ct);
                    }
                    if (job.Action == InstallerAction.Uninstall) {
                        var retired = job.Previous! with { Removed = true };
                        InstallationFiles.Write(state.SelectionPath, retired);
                        LaunchShortcut.Set(state, instance, retired);
                    }
                    Advance(Phase.Finished);
                    return Finish();
                }
                await CaptureBeforeAsync(ct);
                await ApplyAsync(ct);
                if (job.Phase < Phase.Validated) {
                    var verified = await BridgeAsync(ProductMaintenanceAction.Validate, ct);
                    RequireIdentity(verified);
                    Advance(Phase.Validated);
                }
                if (job.Phase < Phase.Selected) {
                    var selection = TargetSelection();
                    InstallationFiles.Write(state.SelectionPath, selection);
                    LaunchShortcut.Set(state, instance, selection);
                    Advance(Phase.Selected);
                }
                // Persist this conservative boundary before opening admission or starting any normal worker.
                Advance(Phase.WritesEnabled);
            }
        }
        var selected = state.ReadSelection() ?? throw new InvalidDataException("The committed release is missing.");
        var start = ShouldRun();
        if (start) {
            state.Gate(instance, selected.Release, true);
            await host.StartAsync(selected, ct);
        }
        Advance(Phase.Finished);
        return Finish();
    }

    private Task PrepareReleaseAsync(CancellationToken ct) {
        ct.ThrowIfCancellationRequested();
        if (job.Phase >= Phase.Staged) {
            return Task.CompletedTask;
        }
        if (job.Action is InstallerAction.Install or InstallerAction.Adopt or InstallerAction.Repair or InstallerAction.Update or InstallerAction.ExportPortable) {
            releases.Stage(instance, job);
        } else if (job.Action is not (InstallerAction.Stop or InstallerAction.Uninstall)) {
            releases.Verify(job.TargetSlot!, job.ManifestHash!, job.TargetRelease!);
        }
        if (instance.LegacyRoot is null && job.Action == InstallerAction.Install) {
            InstanceState.SecureDirectory(instance.DataRoot, true);
            var markerPath = Path.Combine(instance.DataRoot, "instance-owner.json");
            if (File.Exists(markerPath)) {
                if (InstallationFiles.Read<Guid>(markerPath) != instance.Id) {
                    throw new InvalidDataException("The data directory belongs to another installation.");
                }
            } else {
                if (Directory.EnumerateFileSystemEntries(instance.DataRoot).Any()) {
                    throw new InvalidDataException("Refusing to claim a populated data directory.");
                }
                InstallationFiles.Write(markerPath, instance.Id);
            }
        }
        Advance(Phase.Staged);
        return Task.CompletedTask;
    }

    private async Task PrepareDatabaseAsync(CancellationToken ct) {
        if (job.Phase >= Phase.DatabaseReady) {
            return;
        }
        var identity = job.Database;
        if (identity is null) {
            if (job.Action == InstallerAction.Install && instance.Postgres.Backend == PostgresBackend.Native &&
                    !string.IsNullOrWhiteSpace(request.NativePostgresArchive)) {
                const string archiveName = "postgresql-18.6-4-windows-x64-binaries.zip";
                var archive = InstallationFiles.Physical(request.NativePostgresArchive);
                var cache = InstallationFiles.Below(state.Root, "runtime/database/downloads/" + archiveName);
                Directory.CreateDirectory(Path.GetDirectoryName(cache)!);
                if (!File.Exists(cache)) {
                    var temp = InstallationFiles.Physical(cache + ".partial");
                    File.Copy(archive, temp, overwrite: true);
                    File.Move(temp, cache);
                }
            }
            identity = await db.PrepareAsync(instance.Postgres, request.ExternalConnectionString, ct);
            if (job.ReviewedExternal is not null && identity != job.ReviewedExternal) {
                throw new InvalidOperationException("The external database changed after review. Reconcile the requested connection.");
            }
        } else if (job.Action == InstallerAction.Repair) {
            await db.RepairAsync(instance.Postgres, identity, ct);
        } else if (job.Action is not (InstallerAction.Stop or InstallerAction.Uninstall)) {
            await db.StartAsync(instance.Postgres, identity, ct);
        }
        job = job with { Database = identity };
        Advance(Phase.DatabaseReady);
    }

    private async Task CaptureBeforeAsync(CancellationToken ct) {
        if (job.Phase >= Phase.CheckpointReady) {
            return;
        }
        var takeBackup = job.Action is InstallerAction.Backup or InstallerAction.Update or InstallerAction.Restore or InstallerAction.Adopt;
        if (takeBackup && !job.IsExternalApplicationUpdate()) {
            var selected = job.Previous;
            var usePrevious = selected is not null;
            var observed = await BridgeAsync(ProductMaintenanceAction.Inspect, ct, usePrevious: usePrevious);
            RequireIdentity(observed);
            selected ??= TargetSelection();
            if (job.Action == InstallerAction.Adopt) {
                LegacyInstallation.Fence(instance, adopting: true);
            }
            var destination = job.Action == InstallerAction.Backup && request.CheckpointPath is { Length: > 0 } location ?
                location : Path.Combine(state.Checkpoints, job.Id.ToString("N"));
            await checkpoints.CaptureAsync(destination, job.Id, selected, observed, ct);
            job = job with { Checkpoint = InstallationFiles.Physical(destination) };
        }
        Advance(Phase.CheckpointReady);
    }

    private async Task ApplyAsync(CancellationToken ct) {
        if (job.Phase >= Phase.Applied) {
            return;
        }
        switch (job.Action) {
            case InstallerAction.Install when request.PortablePath is not null:
                await ImportAsync(ct);
                break;
            case InstallerAction.Install:
                RequireIdentity(await BridgeAsync(ProductMaintenanceAction.Initialize, ct));
                state.Save(job);
                RequireIdentity(await BridgeAsync(ProductMaintenanceAction.ApplyOnboarding, ct,
                    request.Onboarding ?? new ProductOnboarding(instance.Name, "USD", "en-US", "Markdown", [])));
                break;
            case InstallerAction.Adopt:
            case InstallerAction.Update when !job.IsExternalApplicationUpdate():
                RequireIdentity(await BridgeAsync(ProductMaintenanceAction.Migrate, ct));
                break;
            case InstallerAction.Restore:
                var backup = checkpoints.Verify(job.RestoreSource!);
                if (job.Phase < Phase.DataRestored) {
                    await checkpoints.RestoreAsync(job.RestoreSource!, backup, job.Id, job.Previous!, ct);
                    job = job with { TargetSlot = backup.Selection.Slot, TargetRelease = backup.Selection.Release,
                        ManifestHash = backup.Selection.ManifestHash, ProfileId = backup.Selection.ProfileId,
                        DatasetNamespace = backup.Selection.DatasetNamespace, ProfileFingerprint = backup.Selection.ProfileFingerprint };
                    Advance(Phase.DataRestored);
                }
                RequireIdentity(await BridgeAsync(ProductMaintenanceAction.Reactivate, ct), allowNamespaceChange: true);
                break;
            case InstallerAction.Configure:
                RequireIdentity(await BridgeAsync(ProductMaintenanceAction.ApplyOnboarding, ct, request.Onboarding));
                break;
        }
        Advance(Phase.Applied);
    }

    private async Task<InstallerReply> ExportRetainedAsync(CancellationToken ct) {
        var selected = job.Previous!;
        state.Gate(instance, selected.Release, false);
        using var hostLock = state.Lock(state.HostLock);
        using (state.Lock(state.AdmissionPath + ".bridge")) {
        }
        using var transfer = new PortableTransfer(state, instance, job, request, db);
        if (!job.RecoverPrevious && job.Phase < Phase.Applied) {
            if (job.Phase < Phase.Closed) {
                Advance(Phase.Closed);
            }
            await PrepareReleaseAsync(ct);
            try {
                await db.StartAsync(instance.Postgres, selected.Database, ct);
                Advance(Phase.DatabaseReady);
                await transfer.ExportAsync((action, descriptor, token) => BridgeAsync(action, token, transfer: descriptor), ct);
                job = job with { Checkpoint = InstallationFiles.Physical(request.PortablePath!) };
                Advance(Phase.Applied);
            } finally {
                await db.StopAsync(instance.Postgres, selected.Database, ct);
            }
        } else {
            await db.StopAsync(instance.Postgres, selected.Database, ct);
        }
        state.Gate(instance, selected.Release, false);
        Advance(Phase.Finished);
        File.Delete(InstallationFiles.Physical(state.IntentPath(job.Id)));
        return new(InstallerOutcome.Completed, job.RecoverPrevious ? "Export ended. The source remains retired." :
            "The transfer ZIP is ready. Keep its passphrase separately. The source remains retired.", job.Id, job.Phase.ToString(), CheckpointPath: job.Checkpoint);
    }

    private async Task ImportAsync(CancellationToken ct) {
        using var transfer = new PortableTransfer(state, instance, job, request, db);
        var source = transfer.OpenImport();
        if (job.Phase < Phase.DataRestored) {
            if (job.ProfileId is null) {
                RequireIdentity(await BridgeAsync(ProductMaintenanceAction.Initialize, ct));
                state.Save(job);
            }
            await transfer.ImportDatabaseAsync(source, job.DatasetNamespace ?? throw new InvalidDataException("The target dataset is missing."), ct);
            Advance(Phase.DataRestored);
        }
        var restored = await BridgeAsync(ProductMaintenanceAction.ImportTransfer, ct, transfer: transfer.Descriptor(source));
        if (restored.ProfileId != source.Profile || restored.DatasetNamespace != source.Dataset ||
            string.IsNullOrEmpty(restored.ProfileFingerprint) || source.RequireApiAccess && !restored.ApiAccountsConfigured) {
            throw new InvalidDataException("The import did not confirm the source profile, history namespace and API account policy.");
        }
        job = job with { ProfileId = restored.ProfileId, DatasetNamespace = restored.DatasetNamespace, ProfileFingerprint = restored.ProfileFingerprint,
            RequireApiAccess = restored.ApiAccountsConfigured || source.RequireApiAccess };
    }

    private async Task<InstallerReply> RecoverPreviousAsync(CancellationToken ct) {
        if (job.Previous is null && job.Action == InstallerAction.Adopt && job.Phase < Phase.CheckpointReady) {
            state.Gate(instance, job.TargetRelease, false);
            using var lockFile = state.Lock(state.HostLock);
            using var bridgeLock = state.Lock(state.AdmissionPath + ".bridge");
            if (job.Database is not null) {
                await db.StartAsync(instance.Postgres, job.Database, ct);
            }
            LegacyInstallation.ReleaseOriginal(instance);
            Advance(Phase.Finished);
            File.Delete(InstallationFiles.Physical(state.IntentPath(job.Id)));
            return new(InstallerOutcome.Completed, "The original script launcher is available again. Its data was preserved.", job.Id, "Original");
        }
        var previous = job.Previous ?? throw new InvalidOperationException("No previous release is recorded.");
        if (job.Phase < Phase.WritesEnabled) {
            state.Gate(instance, previous.Release, false);
            await host.StopAsync(ct);
            using (state.Lock(state.HostLock)) {
                using (state.Lock(state.AdmissionPath + ".bridge")) {
                }
                releases.Verify(previous.Slot, previous.ManifestHash, previous.Release);
                await db.StartAsync(instance.Postgres, previous.Database, ct);
                if (job.Checkpoint is { } path) {
                    var backup = checkpoints.Verify(path);
                    if (job.RecoveryId is not { } recoveryId) {
                        throw new InvalidDataException("The rollback journal does not identify its restore operation.");
                    }
                    if (!job.PreviousRestored) {
                        await checkpoints.RestoreAsync(path, backup, recoveryId, previous, ct, interruptedCutover: job.Id);
                        job = job with { TargetSlot = previous.Slot, TargetRelease = previous.Release, ManifestHash = previous.ManifestHash,
                            ProfileId = previous.ProfileId, ProfileFingerprint = previous.ProfileFingerprint,
                            DatasetNamespace = previous.DatasetNamespace, PreviousRestored = true };
                        state.Save(job);
                    }
                    if (!job.PreviousReactivated) {
                        RequireIdentity(await BridgeAsync(ProductMaintenanceAction.Reactivate, ct), allowNamespaceChange: true);
                        job = job with { PreviousReactivated = true };
                        state.Save(job);
                    }
                    previous = previous with { DatasetNamespace = job.DatasetNamespace };
                }
                job = job with { TargetSlot = previous.Slot, TargetRelease = previous.Release, ManifestHash = previous.ManifestHash,
                    Database = previous.Database, ProfileId = previous.ProfileId, ProfileFingerprint = previous.ProfileFingerprint,
                    DatasetNamespace = previous.DatasetNamespace };
                RequireIdentity(await BridgeAsync(ProductMaintenanceAction.Validate, ct));
                InstallationFiles.Write(state.SelectionPath, previous);
                LaunchShortcut.Set(state, instance, previous);
                Advance(Phase.WritesEnabled);
            }
        }
        if (job.WasRunning) {
            state.Gate(instance, previous.Release, true);
            await host.StartAsync(state.ReadSelection()!, ct);
        }
        Advance(Phase.Finished);
        return Finish();
    }

    private Task<ProductMaintenanceResult> BridgeAsync(ProductMaintenanceAction action, CancellationToken ct,
        ProductOnboarding? onboarding = null, bool usePrevious = false, ProductTransferRequest? transfer = null) {
        var previous = usePrevious ? job.Previous : null;
        var importing = action == ProductMaintenanceAction.ImportTransfer;
        var message = new ProductMaintenanceRequest(ProductProtocol.Version, action, instance.Id, job.RecoveryId ?? job.Id, onboarding,
            action == ProductMaintenanceAction.ApplyOnboarding ? request.ProviderApiKey : null,
            importing ? null : job.ProfileId, importing ? null : job.ProfileFingerprint, importing ? transfer!.SourceDatasetNamespace : job.DatasetNamespace,
            action == ProductMaintenanceAction.ApplyOnboarding ? request.IpfsEndpoint ?? instance.LocalIpfs?.ApiAddress.AbsoluteUri : null,
            AllowSchemaChanges: instance.Postgres.Backend != PostgresBackend.External || instance.Postgres.AllowExternalSchemaChanges,
            ApiAdminPassword: action == ProductMaintenanceAction.ApplyOnboarding ? request.ApiAdminPassword : null, Transfer: transfer);
        var release = previous?.Release ?? job.TargetRelease!;
        state.Gate(instance, release, false);
        return host.BridgeAsync(previous?.Slot ?? job.TargetSlot!, release, message, ct);
    }

    private void RequireIdentity(ProductMaintenanceResult result, bool allowNamespaceChange = false) {
        if (result.ProfileId is null || result.ProfileId == Guid.Empty || string.IsNullOrEmpty(result.ProfileFingerprint) ||
            (job.ProfileId.HasValue && result.ProfileId != job.ProfileId) ||
            (!allowNamespaceChange && job.DatasetNamespace.HasValue && result.DatasetNamespace != job.DatasetNamespace)) {
            throw new InvalidDataException("Maintenance did not confirm the recorded product database profile and dataset.");
        }
        job = job with { ProfileId = result.ProfileId, ProfileFingerprint = result.ProfileFingerprint, DatasetNamespace = result.DatasetNamespace,
            RequireApiAccess = job.RequireApiAccess || result.ApiAccountsConfigured };
    }

    private Selection TargetSelection() => new(job.TargetRelease!, job.TargetSlot!, job.ManifestHash!, job.Database!,
        job.ProfileId!.Value, job.ProfileFingerprint!, job.DatasetNamespace,
        RequireApiAccess: job.RequireApiAccess || job.Previous?.RequireApiAccess == true);

    private bool ShouldRun() => job.Action is InstallerAction.Install or InstallerAction.Adopt or InstallerAction.Start ||
        job.WasRunning || (job.Action == InstallerAction.Repair && job.Previous?.Removed == true);

    private void Advance(Phase phase) {
        job = job with { Phase = phase };
        state.Save(job);
    }

    private InstallerReply Finish() {
        File.Delete(InstallationFiles.Physical(state.IntentPath(job.Id)));
        var ready = !job.RecoverPrevious && ShouldRun() && job.Action is not (InstallerAction.Stop or InstallerAction.Uninstall) ||
            job.RecoverPrevious && job.WasRunning;
        var installed = state.ReadSelection()?.Release;
        var message = job.RecoverPrevious ? "The previous release was verified and recovered." : job.Action switch {
            InstallerAction.Install or InstallerAction.Update when ready => $"{instance.Name} {installed} is ready to open in your browser.",
            InstallerAction.Update => $"{instance.Name} was updated to {installed}. Start the instance when you are ready.",
            InstallerAction.Backup => "The verified same-account database and file checkpoint is complete. External content is excluded.",
            InstallerAction.Restore => "The checkpoint was restored and the dataset reactivated. The pre-restore checkpoint is retained.",
            InstallerAction.Uninstall => "The application is retired. Data, keys, checkpoints and the recovery executable are retained.",
            _ => $"{job.Action} completed."
        };
        return new(ready ? InstallerOutcome.Ready : InstallerOutcome.Completed, message, job.Id, job.Phase.ToString(),
            ready ? host.Address.ToString() : null, job.Checkpoint) {
            InstalledVersion = installed,
            IpfsControlUrl = ready ? instance.LocalIpfs?.ControlAddress.AbsoluteUri : null
        };
    }
}
