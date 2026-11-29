using System.Buffers.Binary;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text.Json;
using CanDoItAll.Installer.Contracts;
using CanDoItAll.Installer.Core;
using CanDoItAll.Installer.Windows;

namespace CanDoItAll.Installer.Cli;

internal sealed record CapturedRoot(string Path, TreeInventory Inventory);
internal sealed record BoundFile(string Location, StoredFile File);
internal sealed record Checkpoint(int Version, Guid InstanceId, Guid OperationId, string OwnerSid, DateTimeOffset CreatedUtc,
    Selection Selection, CapturedRoot[] Roots, BoundFile[] BoundFiles, StoredFile DatabaseDump, string[] Exclusions);

[SupportedOSPlatform("windows")]
internal sealed class CheckpointStore(InstanceState state, InstanceIdentity instance, WindowsPostgres db) {
    private const string Seal = "checkpoint.dpapi";
    private const string Dump = "database.cdibak";
    private const int BlockSize = 512 * 1024;

    private string[] Roots(ProductMaintenanceResult product) {
        if (product.ProfileCount != 1 || product.ProfileId is null || product.AuthoritativeRoots is null || product.RequiresExternalBackup) {
            throw new InvalidOperationException("A complete checkpoint requires one verified profile and its authoritative roots.");
        }
        if (instance.LegacyRoot is null) {
            var data = InstallationFiles.Physical(instance.DataRoot);
            if (product.AuthoritativeRoots.Any(path => !InstallationFiles.Within(data, InstallationFiles.Physical(path)))) {
                throw new InvalidOperationException("The profile references storage outside the owned data directory. Reconcile its backup scope first.");
            }
            return [data];
        }
        var roots = ProductRoots.For(instance);
        var included = new[] { roots.Control, roots.Workspace, roots.Manager }.Where(Directory.Exists)
            .Select(InstallationFiles.Physical).ToArray();
        if (product.AuthoritativeRoots.Where(Directory.Exists).Any(path => !included.Any(root =>
                InstallationFiles.Within(root, InstallationFiles.Physical(path))))) {
            throw new InvalidOperationException("The adopted profile uses shared or external authoritative data. It needs a coordinated checkpoint.");
        }
        return included;
    }

    public async Task<Checkpoint> CaptureAsync(string destination, Guid id, Selection selected, ProductMaintenanceResult inventory, CancellationToken ct) {
        if (instance.Postgres.Backend == PostgresBackend.External) {
            throw new InvalidOperationException("The external PostgreSQL administrator owns database backups and restore.");
        }
        var target = ValidateLocation(destination);
        var roots = Roots(inventory);
        if (File.Exists(Path.Combine(target, Seal))) {
            var completed = Verify(target);
            if (completed.OperationId != id || completed.Selection != selected) {
                throw new InvalidOperationException("This checkpoint destination is already occupied.");
            }
            return completed;
        }
        var working = target + ".pending-" + id.ToString("N");
        if (Directory.Exists(target) || File.Exists(target)) {
            throw new InvalidOperationException("Choose a new checkpoint directory.");
        }
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        InstanceState.SecureDirectory(working, true);
        CapturedRoot[] contents = [];
        BoundFile[] bound = [];
        var blobs = Path.Combine(working, "files");
        Directory.CreateDirectory(blobs);
        var dump = Path.Combine(working, Dump);
        // A pending dump has no commit record. It can be recreated while the host remains stopped.
        File.Delete(InstallationFiles.Physical(dump));
        await db.BackupAsync(instance.Postgres, selected.Database, dump, token => {
            contents = roots.Select(path => new CapturedRoot(path, InstallationFiles.Inventory(path))).ToArray();
            var requiredBytes = contents.Sum(root => root.Inventory.Files.Sum(file => checked(file.Length + 1024L + file.Length / 100)));
            if (new DriveInfo(Path.GetPathRoot(target)!).AvailableFreeSpace < requiredBytes) {
                throw new IOException("The checkpoint drive has insufficient free space for the selected files.");
            }
            foreach (var root in contents) {
                foreach (var file in root.Inventory.Files) {
                    token.ThrowIfCancellationRequested();
                    WriteBlob(InstallationFiles.Below(root.Path, file.Path), Blob(blobs, file), id, file);
                }
            }
            var dbRoot = Path.Combine(instance.LegacyRoot ?? state.Root, "runtime", "database");
            var files = new List<string> { InstallationFiles.Below(dbRoot, "secrets/app-password.dpapi"),
                InstallationFiles.Below(dbRoot, "secrets/admin-password.dpapi"), InstallationFiles.Below(dbRoot, "database-manifest.json") };
            if (instance.LegacyRoot is not null) {
                files.Add(LegacyDeployment.FileName(state));
            }
            if (inventory.ReferencedSecretFiles is not null) {
                files.AddRange(inventory.ReferencedSecretFiles.Where(f => !roots.Any(r => InstallationFiles.Within(r, f))));
            }
            bound = files.Distinct(StringComparer.OrdinalIgnoreCase).Select(path => {
                var file = new FileInfo(InstallationFiles.Physical(path));
                var descriptor = new StoredFile(file.Name, file.Length, InstallationFiles.Digest(file.FullName));
                WriteBlob(file.FullName, Blob(blobs, descriptor), id, descriptor);
                return new BoundFile(file.FullName, descriptor);
            }).ToArray();
            return Task.CompletedTask;
        }, ct);
        var capture = new Checkpoint(1, instance.Id, id, InstanceState.OwnerSid, DateTimeOffset.UtcNow, selected,
            contents, bound, new(Dump, new FileInfo(dump).Length, InstallationFiles.Digest(dump)),
            ["External storage content, including IPFS pins and remote files", "Rebuildable release binaries, logs and temporary files"]);
        var metadata = JsonSerializer.SerializeToUtf8Bytes(capture, InstallerJson.Options);
        InstallationFiles.WriteBytes(Path.Combine(working, Seal), Protect(metadata, instance.Id));
        VerifyContents(working, capture);
        Directory.Move(working, target);
        return capture;
    }

    public Checkpoint Verify(string path) {
        var target = ValidateLocation(path);
        if (!Directory.Exists(target)) {
            throw new InvalidOperationException("The selected recovery checkpoint does not exist.");
        }
        InstanceState.SecureDirectory(target, false);
        var seal = InstallationFiles.Physical(Path.Combine(target, Seal));
        if (new FileInfo(seal).Length > 128L * 1024 * 1024) {
            throw new InvalidDataException("Invalid checkpoint metadata size.");
        }
        var plain = ProtectedData.Unprotect(File.ReadAllBytes(seal), instance.Id.ToByteArray(), DataProtectionScope.CurrentUser);
        var capture = JsonSerializer.Deserialize<Checkpoint>(plain, InstallerJson.Options) ?? throw new InvalidDataException("Invalid recovery checkpoint.");
        if (capture.Version != 1 || capture.InstanceId != instance.Id || capture.OwnerSid != InstanceState.OwnerSid) {
            throw new InvalidDataException("This recovery checkpoint belongs to another instance or Windows account.");
        }
        VerifyContents(target, capture);
        return capture;
    }

    private static void VerifyContents(string target, Checkpoint capture) {
        if (!InstallationFiles.Matches(InstallationFiles.Below(target, Dump), capture.DatabaseDump)) {
            throw new InvalidDataException("The checkpoint database digest does not match.");
        }
        var unique = capture.Roots.SelectMany(r => r.Inventory.Files).Concat(capture.BoundFiles.Select(b => b.File)).DistinctBy(f => f.Sha256);
        foreach (var file in unique) {
            ReadBlob(Blob(Path.Combine(target, "files"), file), Stream.Null, capture.OperationId, file);
        }
    }

    public async Task RestoreAsync(string source, Checkpoint backup, Guid operationId, Selection current, CancellationToken ct,
        Guid? interruptedCutover = null) {
        if (!Equals(current.Database, backup.Selection.Database) || current.ProfileId != backup.Selection.ProfileId) {
            throw new InvalidOperationException("The checkpoint no longer matches the selected PostgreSQL database and profile.");
        }
        foreach (var item in backup.BoundFiles) {
            var path = InstallationFiles.Physical(item.Location);
            if (!File.Exists(path) || !InstallationFiles.Matches(path, item.File)) {
                throw new InvalidOperationException("A shared vault payload or dependency credential has changed since capture. Reconcile it with its owner before restore.");
            }
        }
        var roots = ProductRoots.For(instance);
        var allowed = instance.LegacyRoot is null ? new[] { instance.DataRoot } : [roots.Control, roots.Workspace, roots.Manager];
        foreach (var root in backup.Roots) {
            if (!allowed.Contains(InstallationFiles.Physical(root.Path), StringComparer.OrdinalIgnoreCase)) {
                throw new InvalidOperationException("A checkpoint target is outside this instance's authoritative roots.");
            }
            var staged = InstallationFiles.Physical(root.Path + ".restore-" + operationId.ToString("N"));
            var previous = BeforeRestore(root.Path, operationId);
            if (Directory.Exists(previous) && Directory.Exists(root.Path)) {
                InstallationFiles.VerifyInventory(InstallationFiles.Inventory(root.Path), root.Inventory.Files);
                continue;
            }
            InstanceState.SecureDirectory(staged, true);
            foreach (var dir in root.Inventory.Directories) {
                Directory.CreateDirectory(InstallationFiles.Below(staged, dir));
            }
            foreach (var file in root.Inventory.Files) {
                ct.ThrowIfCancellationRequested();
                var to = InstallationFiles.Below(staged, file.Path);
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                using var output = new FileStream(to, FileMode.Create, FileAccess.Write, FileShare.None);
                ReadBlob(Blob(Path.Combine(source, "files"), file), output, backup.OperationId, file);
                output.Flush(true);
            }
            InstallationFiles.VerifyInventory(InstallationFiles.Inventory(staged), root.Inventory.Files);
        }
        await db.RestoreAsync(instance.Postgres, current.Database, InstallationFiles.Below(source, Dump), _ => {
            foreach (var root in backup.Roots) {
                var previous = BeforeRestore(root.Path, operationId);
                var interruptedMove = interruptedCutover is { } id && !Directory.Exists(root.Path) && Directory.Exists(BeforeRestore(root.Path, id));
                if (!Directory.Exists(previous) && !interruptedMove) {
                    Directory.Move(InstallationFiles.Physical(root.Path), previous);
                }
                if (!Directory.Exists(root.Path)) {
                    Directory.Move(InstallationFiles.Physical(root.Path + ".restore-" + operationId.ToString("N")), root.Path);
                }
            }
            return Task.CompletedTask;
        }, ct);
    }

    public static string BeforeRestore(string root, Guid operation) =>
        InstallationFiles.Physical(root + ".before-" + operation.ToString("N"));

    public string ValidateLocation(string path) {
        var full = InstallationFiles.Physical(path);
        if (InstallationFiles.Within(instance.DataRoot, full) || InstallationFiles.Within(full, instance.DataRoot) ||
            (InstallationFiles.Within(state.Root, full) && !InstallationFiles.Within(state.Checkpoints, full)) ||
            string.Equals(full, state.Checkpoints, StringComparison.OrdinalIgnoreCase) ||
            (instance.LegacyRoot is { } legacy && (InstallationFiles.Within(legacy, full) || InstallationFiles.Within(full, legacy)))) {
            throw new InvalidDataException("The checkpoint must be separate from the installation, authoritative data and release directories.");
        }
        return full;
    }

    private static string Blob(string root, StoredFile file) => InstallationFiles.Below(root, file.Sha256 + ".dpapi");
    private static byte[] Protect(byte[] data, Guid id) => ProtectedData.Protect(data, id.ToByteArray(), DataProtectionScope.CurrentUser);

    private static void WriteBlob(string source, string path, Guid id, StoredFile expected) {
        if (File.Exists(path)) {
            ReadBlob(path, Stream.Null, id, expected);
            return;
        }
        using var input = File.OpenRead(source);
        var buffer = new byte[BlockSize];
        var partial = path + ".partial";
        try {
            using (var output = new FileStream(InstallationFiles.Physical(partial), FileMode.Create, FileAccess.Write, FileShare.None)) {
                Span<byte> length = stackalloc byte[sizeof(int)];
                int count;
                while ((count = input.ReadAtLeast(buffer, 1, false)) > 0) {
                    var plain = buffer.AsSpan(0, count).ToArray();
                    try {
                        var cipher = Protect(plain, id);
                        BinaryPrimitives.WriteInt32LittleEndian(length, cipher.Length);
                        output.Write(length);
                        output.Write(cipher);
                    } finally {
                        CryptographicOperations.ZeroMemory(plain);
                    }
                }
                output.Flush(true);
            }
            ReadBlob(partial, Stream.Null, id, expected);
            File.Move(partial, path);
        } finally {
            CryptographicOperations.ZeroMemory(buffer);
            File.Delete(partial);
        }
    }

    private static void ReadBlob(string path, Stream output, Guid id, StoredFile expected) {
        using var input = File.OpenRead(InstallationFiles.Physical(path));
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Span<byte> length = stackalloc byte[sizeof(int)];
        long total = 0;
        while (input.Position < input.Length) {
            input.ReadExactly(length);
            var size = BinaryPrimitives.ReadInt32LittleEndian(length);
            if (size is <= 0 or > BlockSize + 32768 || size > input.Length - input.Position) {
                throw new InvalidDataException("Invalid protected checkpoint block.");
            }
            var cipher = new byte[size];
            input.ReadExactly(cipher);
            var plain = ProtectedData.Unprotect(cipher, id.ToByteArray(), DataProtectionScope.CurrentUser);
            try {
                total = checked(total + plain.Length);
                if (total > expected.Length) {
                    throw new InvalidDataException("Invalid checkpoint file length.");
                }
                hash.AppendData(plain);
                output.Write(plain);
            } finally {
                CryptographicOperations.ZeroMemory(plain);
            }
        }
        if (total != expected.Length || !string.Equals(Convert.ToHexString(hash.GetHashAndReset()), expected.Sha256, StringComparison.OrdinalIgnoreCase)) {
            throw new InvalidDataException("Checkpoint file integrity verification failed.");
        }
    }
}
