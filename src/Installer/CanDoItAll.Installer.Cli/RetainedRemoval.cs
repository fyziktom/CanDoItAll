using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using CanDoItAll.Installer.Core;
using CanDoItAll.Installer.Windows;

namespace CanDoItAll.Installer.Cli;

[SupportedOSPlatform("windows")]
internal sealed class RetainedRemoval(InstanceState state) {
    private sealed record Receipt(Guid Operation, Guid Instance, string Owner, string Root, string? SeparateData, Guid[] PreviousGenerations,
        DateTimeOffset Started, bool Moved = false);
    private const string Stamp = ".candoitall-removal.json";
    private static string Receipts => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "CanDoItAll", "Installer", "PendingRemovals");
    private string Record => InstallationFiles.Below(Receipts, Convert.ToHexString(SHA256.HashData(
        Encoding.UTF8.GetBytes(state.Root.ToUpperInvariant()))) + ".json");
    public bool Pending => File.Exists(Record);

    public Guid[] Check(InstanceIdentity instance, Selection selected, string? confirmation) {
        if (!selected.Removed || !string.Equals(confirmation, instance.Name, StringComparison.Ordinal)) {
            throw new InvalidOperationException("Retire the instance and type its exact display name to permanently remove it.");
        }
        if (InstallationFiles.Within(state.Root, AppContext.BaseDirectory) || InstallationFiles.Within(instance.DataRoot, AppContext.BaseDirectory) ||
            InstallationFiles.Within(state.Root, Receipts) ||
            InstallationFiles.Within(instance.DataRoot, Receipts)) {
            throw new InvalidOperationException("Open the separate Windows installer to remove this instance.");
        }
        if (instance.LegacyRoot is not null) {
            LegacyInstallation.Inspect(instance.LegacyRoot);
        } else {
            ValidateData(instance.DataRoot, instance.Id);
        }
        var generations = PreviousGenerations(instance);
        var discovered = InstanceDiscovery.Find(null);
        foreach (var other in discovered.Instances.Where(other => !string.Equals(other.Root, state.Root, StringComparison.OrdinalIgnoreCase))) {
            if (InsideRemoval(other.Root) || other.Kind != InstallationKind.Legacy && File.Exists(new InstanceState(other.Root).IdentityPath) &&
                InsideRemoval(new InstanceState(other.Root).ReadIdentity().DataRoot)) {
                throw new InvalidOperationException("Another installation uses a folder selected for removal.");
            }
        }
        return generations;

        bool InsideRemoval(string path) => InstallationFiles.Within(instance.Root, path) ||
            instance.LegacyRoot is null && (InstallationFiles.Within(instance.DataRoot, path) ||
                generations.Any(id => InstallationFiles.Within(CheckpointStore.BeforeRestore(instance.DataRoot, id), path)));
    }

    public async Task PrepareAsync(InstanceIdentity instance, Selection selected, Operation operation,
        WindowsPostgres database, CancellationToken ct) {
        using var host = new ProductHost(state, instance, database).OwnedProcess();
        if (host is not null) {
            throw new InvalidOperationException("Stop the owned application before removing the retained instance.");
        }
        using var hostLock = state.Lock(state.HostLock);
        using var bridgeLock = state.Lock(state.AdmissionPath + ".bridge");
        var separate = instance.LegacyRoot is not null || InstallationFiles.Within(state.Root, instance.DataRoot) ? null : instance.DataRoot;
        var generations = PreviousGenerations(instance);
        if (!generations.SequenceEqual(operation.RemovalGenerations ?? [])) {
            throw new InvalidDataException("The owned pre-restore directories have changed since confirmation.");
        }
        var receipt = new Receipt(operation.Id, instance.Id, InstanceState.OwnerSid, state.Root, separate, generations, DateTimeOffset.UtcNow);
        if (instance.LegacyRoot is null) {
            ValidateData(instance.DataRoot, instance.Id);
        }
        var locations = Quarantines(receipt);
        if (locations.Any(item => Directory.Exists(item.Target) || File.Exists(item.Target))) {
            throw new InvalidOperationException("A removal staging path is already occupied.");
        }
        foreach (var item in locations) {
            CheckTree(item.Source);
            var marker = InstallationFiles.Below(item.Source, Stamp);
            if (File.Exists(marker) && InstallationFiles.Read<Guid>(marker) != operation.Id) {
                throw new InvalidDataException("A directory has a different removal receipt.");
            }
            InstallationFiles.Write(marker, operation.Id);
        }
        InstanceState.SecureDirectory(Receipts, true);
        LaunchShortcut.Set(state, instance, selected);
        if (instance.LegacyRoot is not null) {
            LegacyInstallation.ReleaseOriginal(instance);
        } else if (instance.Postgres.Backend != PostgresBackend.External) {
            await database.PurgeAsync(instance.Postgres, selected.Database, ct);
        }
        InstallationFiles.Write(Record, receipt);
    }

    public InstallerReply Status() {
        var receipt = Read();
        var active = false;
        if (File.Exists(LockFile)) {
            try {
                using var check = new FileStream(LockFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            } catch (FileNotFoundException) {
            } catch (IOException exception) when (IsSharingViolation(exception)) {
                active = true;
            }
        }
        return new(active ? InstallerOutcome.Pending : InstallerOutcome.RecoveryRequired,
            active ? "Permanent removal is in progress." : "Resume permanent removal of the retired instance.", receipt.Operation, Phase.Selected.ToString()) {
            Trace = new(receipt.Operation, InstallerAction.Purge, [new(Phase.Selected, receipt.Started)])
        };
    }

    public InstallerReply Complete(Guid operation) {
        using var lease = TryLock();
        if (lease is null) {
            return new(InstallerOutcome.Pending, "Permanent removal is in progress.", operation, Phase.Selected.ToString());
        }
        var receipt = Read();
        if (receipt.Operation != operation) {
            throw new InvalidOperationException("Resume the original removal operation.");
        }
        var locations = Quarantines(receipt);
        if (!receipt.Moved) {
            foreach (var item in locations) {
                var moved = Directory.Exists(item.Target);
                var current = moved ? item.Target : item.Source;
                if (moved && Directory.Exists(item.Source) || InstallationFiles.Read<Guid>(InstallationFiles.Below(current, Stamp)) != operation) {
                    throw new InvalidDataException("The directory selected for permanent removal changed ownership.");
                }
                InstanceState.SecureDirectory(current, false);
                if (!moved) {
                    Directory.Move(current, item.Target);
                }
            }
            InstallationFiles.Write(Record, receipt with { Moved = true });
        }
        foreach (var item in locations) {
            if (!Directory.Exists(item.Target)) {
                continue;
            }
            InstanceState.SecureDirectory(item.Target, false);
            foreach (var entry in new DirectoryInfo(item.Target).EnumerateFileSystemInfos()) {
                if (entry.Name == Stamp) {
                    continue;
                }
                if (InstallationFiles.Read<Guid>(InstallationFiles.Below(item.Target, Stamp)) != operation) {
                    throw new InvalidDataException("The removal staging directory changed ownership.");
                }
                var path = InstallationFiles.Physical(entry.FullName);
                if (entry is DirectoryInfo) {
                    DeletePrivateTree(path);
                } else {
                    File.Delete(path);
                }
            }
            var marker = InstallationFiles.Below(item.Target, Stamp);
            if (File.Exists(marker) && InstallationFiles.Read<Guid>(marker) != operation) {
                throw new InvalidDataException("The removal marker identifies a different operation.");
            }
            File.Delete(marker);
            Directory.Delete(item.Target);
        }
        InstanceDiscovery.Forget(receipt.Instance, state.Root);
        File.Delete(Record);
        return new(InstallerOutcome.Completed, "Permanently removed the instance and its owned data.", operation, Phase.Finished.ToString()) {
            Trace = new(operation, InstallerAction.Purge, [new(Phase.Selected, receipt.Started), new(Phase.Finished, DateTimeOffset.UtcNow)])
        };
    }

    private FileStream? TryLock() {
        try {
            return new FileStream(LockFile, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 4096, FileOptions.DeleteOnClose);
        } catch (IOException exception) when (IsSharingViolation(exception)) {
            return null;
        }
    }

    private string LockFile => InstallationFiles.Physical(Record + ".lock");
    private static bool IsSharingViolation(IOException error) => (error.HResult & 0xffff) is 32 or 33;

    private Receipt Read() {
        InstanceState.SecureDirectory(Receipts, false);
        var receipt = InstallationFiles.Read<Receipt>(Record);
        if (receipt.Owner != InstanceState.OwnerSid || receipt.Instance == Guid.Empty || receipt.Operation == Guid.Empty ||
            !string.Equals(receipt.Root, state.Root, StringComparison.OrdinalIgnoreCase)) {
            throw new InvalidDataException("The removal receipt does not match this instance and Windows account.");
        }
        return receipt;
    }

    private static (string Source, string Target)[] Quarantines(Receipt receipt) {
        (string Source, string Target) Location(string root, string suffix) =>
            (InstallationFiles.Physical(root), InstallationFiles.Below(Path.GetDirectoryName(root)!,
                ".candoitall-removing-" + receipt.Instance.ToString("N") + suffix));
        var instance = Location(receipt.Root, "-instance");
        if (receipt.SeparateData is not { } data) {
            return [instance];
        }
        return [.. receipt.PreviousGenerations.Select(id => Location(CheckpointStore.BeforeRestore(data, id), "-before-" + id.ToString("N"))),
            Location(data, "-data"), instance];
    }

    private static Guid[] PreviousGenerations(InstanceIdentity instance) {
        if (instance.LegacyRoot is not null || InstallationFiles.Within(instance.Root, instance.DataRoot)) {
            return [];
        }
        var prefix = Path.GetFileName(instance.DataRoot) + ".before-";
        var parent = Path.GetDirectoryName(instance.DataRoot)!;
        var result = new List<Guid>();
        foreach (var entry in new DirectoryInfo(parent).EnumerateDirectories(prefix + "*")) {
            if (!entry.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || !Guid.TryParseExact(entry.Name[prefix.Length..], "N", out var operation)) {
                continue;
            }
            var marker = InstallationFiles.Below(entry.FullName, "instance-owner.json");
            if (File.Exists(marker) && InstallationFiles.Read<Guid>(marker) == instance.Id) {
                ValidateData(entry.FullName, instance.Id);
                result.Add(operation);
            }
        }
        return [.. result.Order()];
    }

    private static void ValidateData(string directory, Guid id) {
        if (!Directory.Exists(InstallationFiles.Physical(directory))) {
            throw new InvalidDataException("The recorded data folder is missing. Reconcile it before permanent removal.");
        }
        InstanceState.SecureDirectory(directory, false);
        if (InstallationFiles.Read<Guid>(InstallationFiles.Below(directory, "instance-owner.json")) != id) {
            throw new InvalidDataException("The data folder does not belong to this instance.");
        }
    }

    private static void CheckTree(string directory) {
        foreach (var item in new DirectoryInfo(InstallationFiles.Physical(directory)).EnumerateFileSystemInfos()) {
            if (item.Attributes.HasFlag(FileAttributes.ReparsePoint)) {
                throw new InvalidDataException("A directory selected for removal contains a reparse point. Resolve it before retrying.");
            }
            if (item is DirectoryInfo) {
                CheckTree(item.FullName);
            }
        }
    }

    internal static void DeletePrivateTree(string directory) {
        CheckTree(directory);
        Directory.Delete(InstallationFiles.Physical(directory), recursive: true);
    }

    public static IEnumerable<string> PendingRoots() {
        if (!Directory.Exists(InstallationFiles.Physical(Receipts))) {
            yield break;
        }
        InstanceState.SecureDirectory(Receipts, false);
        foreach (var file in Directory.EnumerateFiles(Receipts, "*.json")) {
            var receipt = InstallationFiles.Read<Receipt>(file);
            var removal = new RetainedRemoval(new(receipt.Root));
            if (string.Equals(file, removal.Record, StringComparison.OrdinalIgnoreCase)) {
                yield return removal.Read().Root;
            }
        }
    }
}
