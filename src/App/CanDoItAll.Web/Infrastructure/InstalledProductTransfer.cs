using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CanDoItAll.Composition;
using CanDoItAll.Infrastructure;
using CanDoItAll.Infrastructure.Configuration;
using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Infrastructure.FileSystem;
using CanDoItAll.Infrastructure.Persistence;
using CanDoItAll.Infrastructure.Storage;
using CanDoItAll.Installer.Contracts;
using CanDoItAll.Modules.Security;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CanDoItAll.Web.Infrastructure;

internal sealed class ProductTransferException(string step, Exception cause) : Exception("Portable product operation failed.", cause) {
    internal string Code => "portable-" + step + "-" + GetBaseException().GetType().Name;
}

internal sealed class InstalledProductTransfer {
    private sealed record Mount(Guid Id, string RelativePath);
    private sealed record Inventory(int Version, Guid Instance, Guid Profile, Guid Dataset, string Fingerprint, string DataRoot,
        string DisplayName, DatabaseProfileAuditMetadata Audit, Mount[] Mounts, string[] VaultKeys, string[] Keys);
    private static readonly string[] Directories = ["workspace", "control-plane", "manager-artifacts", "state", "vault"];
    private const string Control = "control-plane";
    private const string Keys = "dataprotection-keys";
    private const string InventoryName = "product.json";
    private readonly DurableFileWriter files = new(new PhysicalFileSystemPathPolicyFactory());
    private readonly IConfiguration configuration;
    private readonly IHostEnvironment host;
    private readonly ProductMaintenanceRequest request;
    private readonly ProductTransferRequest transfer;
    private readonly string data;
    private readonly string staging;
    private string step = "layout";

    internal InstalledProductTransfer(WebApplicationBuilder builder, ProductMaintenanceRequest request) {
        configuration = builder.Configuration;
        host = builder.Environment;
        this.request = request;
        transfer = request.Transfer ?? throw new InvalidDataException("Missing product transfer identity.");
        if (transfer.SourceInstanceId == Guid.Empty || transfer.SourceProfileId == Guid.Empty || transfer.SourceDatasetNamespace == Guid.Empty ||
            transfer.SourceFingerprint is not { Length: 64 } || !transfer.SourceFingerprint.All(char.IsAsciiHexDigit)) {
            throw new InvalidDataException("Invalid source product identity.");
        }
        string workspace = Physical(configuration["Storage:WorkspaceRoot"] ?? "");
        data = Path.GetDirectoryName(workspace) ?? throw new InvalidDataException("Missing managed product data.");
        string[] configured = ["Storage:WorkspaceRoot", "ControlPlane:RootPath", "Storage:ManagerArtifactsFolder", "ControlPlane:StateRootPath", "SecretVault:VaultPath"];
        for (int i = 0; i < Directories.Length; i++) {
            if (!Same(Physical(configuration[configured[i]] ?? ""), Path.Combine(data, Directories[i]))) {
                throw new InvalidDataException("Portable transfer requires dedicated managed product directories.");
            }
        }
        if (!Same(Physical(configuration["ControlPlane:DataProtectionKeysPath"] ?? ""), Path.Combine(data, Control, Keys))) {
            throw new InvalidDataException("The product keyring is outside the managed control plane.");
        }
        staging = Physical(transfer.Directory);
        if (Within(data, staging) || Within(staging, data)) {
            throw new InvalidDataException("The private transfer staging directory must be separate from product data.");
        }
    }

    internal async Task<ProductMaintenanceResult> RunAsync(CancellationToken ct) {
        try {
            return await TransferAsync(ct);
        } catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or OperationCanceledException)) {
            throw new ProductTransferException(step, ex);
        }
    }

    private async Task<ProductMaintenanceResult> TransferAsync(CancellationToken ct) {
        ct.ThrowIfCancellationRequested();
        if (!DataProtectionKeyRingProtection.SupportsCurrentUserDpapi) {
            throw new PlatformNotSupportedException("Windows product transfer requires a current-user keyring and vault.");
        }
        if (request.Action == ProductMaintenanceAction.ImportTransfer) {
            return await ImportAsync(ReadInventory(), ct);
        }
        if (request.InstanceId != transfer.SourceInstanceId || request.ExpectedProfileId != transfer.SourceProfileId ||
            request.ExpectedProfileFingerprint != transfer.SourceFingerprint || request.ExpectedDatasetNamespace != transfer.SourceDatasetNamespace) {
            throw new InvalidDataException("Portable export must bind the reviewed installation, profile and dataset.");
        }
        step = "source-profile";
        var profile = await InstalledDatabaseProfile.InspectAsync(configuration, host, ct);
        if (profile.ProfileCount != 1 || profile.Profile.Profile.Id != transfer.SourceProfileId ||
            profile.Fingerprint != transfer.SourceFingerprint ||
            profile.Profile.ResolutionSource != DatabaseProfileResolutionSource.ExplicitPersistedProfile) {
            throw new InvalidDataException("Portable export requires its one reviewed persisted database profile.");
        }
        if (request.Action == ProductMaintenanceAction.InspectTransfer) {
            step = "source-inventory";
            var inspected = await InstalledProductInspection.ReadAsync(configuration, host, profile, true, ct);
            if (inspected.DatasetNamespace != transfer.SourceDatasetNamespace || inspected.RequiresExternalBackup || inspected.HasRemoteStorage ||
                inspected.AuthoritativeRoots is null || inspected.AuthoritativeRoots.Any(root => !Within(data, Physical(root)))) {
                throw new InvalidDataException("External storage, shared product roots or a different dataset require a coordinated transfer.");
            }
            RequireOwnedLayout();
            await using var db = Database(profile.Profile);
            var mounts = await db.Set<StorageCatalogRecord>().AsNoTracking().OrderBy(row => row.Id)
                .Select(row => new { row.Id, row.EndpointOrRoot }).ToArrayAsync(ct);
            var payloads = await db.Set<SecretRecord>().AsNoTracking().Select(row => row.EncryptedPayload).ToArrayAsync(ct);
            var vaultKeys = payloads.Select(value => SecretVaultRecordReference.TryParse(value, out var key) ? key : null)
                .OfType<string>().Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
            step = "source-keyring";
            var keyFiles = KeyFiles();
            if (keyFiles.Length == 0) {
                throw new InvalidDataException("A verified source Data Protection keyring is required.");
            }
            foreach (var key in keyFiles) {
                CryptographicOperations.ZeroMemory(PortableProductSecrets.PortableKey(Path.Combine(data, Control, Keys, key)));
            }
            step = "source-vault";
            await VerifyVaultAsync(vaultKeys, ct);
            step = "source-references";
            await PortableProductReferences.ValidateOrRebindAsync(db, data, null, ct);
            var inventory = new Inventory(1, request.InstanceId, transfer.SourceProfileId, transfer.SourceDatasetNamespace,
                profile.Fingerprint, data, profile.Profile.Profile.DisplayName, profile.Profile.Profile.Audit,
                [.. mounts.Select(row => new Mount(row.Id, Relative(data, Physical(row.EndpointOrRoot))))], vaultKeys, keyFiles);
            Directory.CreateDirectory(staging);
            // This disposable directory has one journal owner. Its archive must not contain a durable-writer lock file.
            await using var manifest = new FileStream(Physical(Path.Combine(staging, InventoryName)), FileMode.CreateNew, FileAccess.Write, FileShare.None);
            await JsonSerializer.SerializeAsync(manifest, inventory, ProductProtocol.Json, ct);
            manifest.Flush(flushToDisk: true);
            return inspected;
        }
        var existing = ReadInventory();
        step = "capture-layout";
        RequireOwnedLayout();
        if (!Same(existing.DataRoot, data) || !KeyFiles().SequenceEqual(existing.Keys, StringComparer.Ordinal)) {
            throw new InvalidDataException("The reviewed product file inventory changed.");
        }
        step = "capture-vault";
        await VerifyVaultAsync(existing.VaultKeys, ct);
        var material = Physical(Path.Combine(staging, "material"));
        Directory.CreateDirectory(material);
        using var cipher = new PortableProductSecrets(transfer);
        step = "capture-keyring";
        foreach (var name in existing.Keys) {
            cipher.Seal(Path.Combine(material, name), "key/" + name, PortableProductSecrets.PortableKey(Path.Combine(data, Control, Keys, name)));
        }
        step = "capture-secrets";
        var vault = Vault(Path.Combine(data, "vault"));
        foreach (string key in existing.VaultKeys) {
            var value = await vault.GetAsync(key, ct) ?? throw new InvalidDataException("A referenced vault payload disappeared.");
            cipher.Seal(Path.Combine(material, VaultFile(key)), "vault/" + key, Encoding.UTF8.GetBytes(value));
        }
        step = "capture-files";
        var content = Physical(Path.Combine(staging, "files"));
        Directory.CreateDirectory(content);
        foreach (var name in Directories.Where(name => name != "vault")) {
            CopyTree(Path.Combine(data, name), Path.Combine(content, name), name == Control ? ExportControlFile : null, ct);
        }
        return new(true, "exported", transfer.SourceProfileId, transfer.SourceFingerprint, DatasetNamespace: transfer.SourceDatasetNamespace);
    }

    private async Task<ProductMaintenanceResult> ImportAsync(Inventory inventory, CancellationToken ct) {
        if (request.InstanceId == transfer.SourceInstanceId || request.ExpectedDatasetNamespace is { } expected && expected != inventory.Dataset) {
            throw new InvalidDataException("Portable import requires a distinct target and the reviewed source dataset.");
        }
        string connection = configuration["Database:ConnectionString"] ?? throw new InvalidDataException("Missing managed target connection.");
        var pg = new NpgsqlConnectionStringBuilder(connection);
        if (pg.Host != "127.0.0.1" || string.IsNullOrEmpty(pg.Password)) {
            throw new InvalidDataException("The portable target requires a dedicated managed PostgreSQL profile.");
        }
        configuration["Database:ConnectionString"] = null;
        configuration["Database:Provider"] = null;
        string operation = request.OperationId.ToString("N");
        string work = Physical(Path.Combine(data, ".transfer-" + operation));
        string next = Path.Combine(work, "next");
        string previous = Path.Combine(work, "previous");
        string ready = Path.Combine(work, "ready");
        string done = Physical(Path.Combine(Path.GetDirectoryName(configuration["CanDoItAllInstaller:AdmissionFile"]!)!, "import-product-" + operation + ".json"));
        var binding = new { request.InstanceId, request.OperationId, transfer.SourceInstanceId, transfer.SourceProfileId, transfer.SourceDatasetNamespace };
        string identity = JsonSerializer.Serialize(binding, ProductProtocol.Json);
        if (!File.Exists(done)) {
            Directory.CreateDirectory(work);
            if (!File.Exists(ready)) {
                if (Directory.Exists(previous)) {
                    throw new InvalidDataException("The portable file activation is inconsistent.");
                }
                DeleteTree(next);
                Directory.CreateDirectory(next);
                using var cipher = new PortableProductSecrets(transfer);
                string incoming = Physical(Path.Combine(staging, "files"));
                step = "restore-files";
                foreach (var name in Directories) {
                    Directory.CreateDirectory(Path.Combine(next, name));
                    if (name != "vault") {
                        CopyTree(Path.Combine(incoming, name), Path.Combine(next, name), name == Control ? name => {
                            if (!ExportControlFile(name)) {
                                throw new InvalidDataException("The incoming transfer contains machine-specific control files.");
                            }
                            return true;
                        } : null, ct);
                    }
                }
                string control = Path.Combine(next, Control);
                string ring = Path.Combine(control, Keys);
                Directory.CreateDirectory(ring);
                step = "restore-keyring";
                foreach (var key in inventory.Keys) {
                    string encrypted = Physical(Path.Combine(staging, "material", key));
                    PortableProductSecrets.InstallKey(Path.Combine(ring, key), cipher.Open(encrypted, "key/" + key));
                }
                step = "restore-vault";
                var vault = Vault(Path.Combine(next, "vault"));
                foreach (var key in inventory.VaultKeys) {
                    byte[] clear = cipher.Open(Physical(Path.Combine(staging, "material", VaultFile(key))), "vault/" + key);
                    try {
                        await vault.SetAsync(key, Encoding.UTF8.GetString(clear), ct);
                    } finally {
                        CryptographicOperations.ZeroMemory(clear);
                    }
                }
                var services = new ServiceCollection();
                step = "restore-profile";
                DataProtectionKeyRingProtection.ConfigureExistingReader(services.AddDataProtection(), configuration, host, ring);
                using var reader = services.BuildServiceProvider();
                var keys = reader.GetRequiredService<IDataProtectionProvider>();
                DatabaseProfileControlPlaneService.WriteTransferredCatalog(control, files, new ControlPlaneSecretProtector(keys),
                    inventory.Profile, inventory.DisplayName, inventory.Audit, Path.Combine(data, "workspace"), pg);
                step = "restore-api";
                InstalledApiAccess.RebindTransferred(control, keys, inventory.Instance, request.InstanceId, files);
                files.WriteText(work, ready, identity, DurableFileWriteOptions.Private);
            }
            if (File.ReadAllText(Physical(ready)) != identity) {
                throw new InvalidDataException("The staged product files belong to another transfer.");
            }
            step = "activate-files";
            Directory.CreateDirectory(previous);
            foreach (var name in Directories) {
                var pending = Physical(Path.Combine(next, name));
                var current = Physical(Path.Combine(data, name));
                var original = Physical(Path.Combine(previous, name));
                if (Directory.Exists(pending)) {
                    if (Directory.Exists(current)) {
                        if (Directory.Exists(original)) {
                            throw new InvalidDataException("An independently changed target directory blocks transfer.");
                        }
                        Directory.Move(current, original);
                    }
                    Directory.Move(pending, current);
                } else if (!Directory.Exists(current)) {
                    throw new InvalidDataException("An imported product directory is missing.");
                }
            }
        } else if (File.ReadAllText(done) != identity) {
            throw new InvalidDataException("Another transfer claimed this product activation.");
        }
        step = "verify-profile";
        var selected = await InstalledDatabaseProfile.InspectAsync(configuration, host, ct);
        var actual = new NpgsqlConnectionStringBuilder(selected.Profile.ConnectionString);
        if (selected.ProfileCount != 1 || selected.Profile.Profile.Id != inventory.Profile ||
            actual.Host != pg.Host || actual.Port != pg.Port || actual.Database != pg.Database || actual.Username != pg.Username ||
            actual.Password != pg.Password || actual.SslMode != pg.SslMode) {
            throw new InvalidDataException("The transferred product selected a different destination.");
        }
        step = "rebind-storage";
        await using var db = Database(selected.Profile);
        await using (var tx = await db.Database.BeginTransactionAsync(ct)) {
            var sql = await db.Set<DatasetLifecycleRecord>().AsNoTracking().SingleAsync(ct);
            if (sql.NamespaceId != inventory.Dataset || sql.State != DatasetLifecycleState.Active) {
                throw new InvalidDataException("The portable SQL backup and product files are from different datasets.");
            }
            var storages = await db.Set<StorageCatalogRecord>().OrderBy(row => row.Id).ToArrayAsync(ct);
            if (!storages.Select(s => s.Id).SequenceEqual(inventory.Mounts.Select(m => m.Id))) {
                throw new InvalidDataException("The transferred storage catalog changed.");
            }
            foreach (var (storage, mount) in storages.Zip(inventory.Mounts)) {
                string old = Below(inventory.DataRoot, mount.RelativePath);
                string target = Physical(Below(data, mount.RelativePath));
                if (storage.ProviderKind != StorageProviderKind.FileSystem || !Same(old, storage.EndpointOrRoot) && !Same(target, storage.EndpointOrRoot)) {
                    throw new InvalidDataException("An external storage location cannot be transferred.");
                }
                if (!Same(target, storage.EndpointOrRoot) || storage.RootHostBindingId != HostPathContext.CaptureCurrent().HostBindingId) {
                    StorageCatalogHostBindingPolicy.BindCurrent(storage, target, DateTimeOffset.UtcNow);
                }
            }
            await PortableProductReferences.ValidateOrRebindAsync(db, inventory.DataRoot, data, ct);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        step = "verify-dataset";
        var verified = await InstalledProductInspection.ReadAsync(configuration, host, selected, true, ct);
        if (verified.DatasetNamespace != inventory.Dataset || verified.RequiresExternalBackup || verified.HasRemoteStorage) {
            throw new InvalidDataException("The transferred product inventory failed validation.");
        }
        files.WriteText(Path.GetDirectoryName(done)!, done, identity, DurableFileWriteOptions.Private);
        DeleteTree(work);
        return verified;
    }

    private static AppDbContext Database(ResolvedDatabaseProfile profile) {
        AppDbContextModelRegistry.ConfigureAssemblies(CanDoItAll.Composition.ModuleAssemblies.All);
        return new AppDbContext(AppDbContextOptionsConfigurator.CreateOptions(profile));
    }

    private DpapiSecretVault Vault(string root) {
        var options = configuration.GetSection(SecretVaultOptions.SectionName).Get<SecretVaultOptions>() ?? new();
        options.VaultPath = root;
        return SecretVaultFactory.CreateDefault(options, files, host.IsDevelopment()) as DpapiSecretVault ??
            throw new InvalidDataException("Portable transfer requires the managed Windows vault.");
    }

    private async Task VerifyVaultAsync(string[] keys, CancellationToken ct) {
        var path = Physical(Path.Combine(data, "vault"));
        var vault = Vault(path);
        var wanted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var key in keys) {
            wanted.Add(Physical(await vault.VerifyBackupFileAsync(key, ct)));
        }
        if (Directory.Exists(path) && !wanted.SetEquals(Directory.EnumerateFileSystemEntries(path).Select(Physical).Where(path => !CoordinationFile(path)))) {
            throw new InvalidDataException("The vault has material outside the selected database.");
        }
    }

    private string[] KeyFiles() => Directory.EnumerateFileSystemEntries(Physical(Path.Combine(data, Control, Keys))).Where(path => !CoordinationFile(Physical(path)))
        .Select(path => Directory.Exists(Physical(path)) || !path.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)
            ? throw new InvalidDataException("Unknown files in product key ring.") : Path.GetFileName(path)).Order(StringComparer.Ordinal).ToArray();

    private void RequireOwnedLayout() {
        foreach (var path in Directory.EnumerateFileSystemEntries(data)) {
            string name = Path.GetFileName(Physical(path));
            if (name != "instance-owner.json" && !Directories.Contains(name, StringComparer.OrdinalIgnoreCase)) {
                throw new InvalidDataException("Unclassified data is present in the managed transfer root.");
            }
        }
        if (Directory.Exists(Path.Combine(data, Control, "database-profiles", "workspace-path-v2"))) {
            throw new InvalidDataException("A legacy profile-path migration requires operator review before transfer.");
        }
        string preferences = Physical(Path.Combine(data, Control, "file-application-preferences.json"));
        if (File.Exists(preferences)) {
            using var document = JsonDocument.Parse(File.ReadAllBytes(preferences));
            if (document.RootElement.GetProperty("applications").GetArrayLength() > 0) {
                throw new InvalidDataException("External desktop application associations require operator review.");
            }
        }
    }

    private Inventory ReadInventory() {
        string path = Physical(Path.Combine(staging, InventoryName));
        if (new FileInfo(path).Length is 0 or > 16 * 1024 * 1024) {
            throw new InvalidDataException("Invalid product transfer inventory length.");
        }
        var result = JsonSerializer.Deserialize<Inventory>(File.ReadAllBytes(path), ProductProtocol.Json);
        if (result is not { Version: 1 } || result.Instance != transfer.SourceInstanceId || result.Profile != transfer.SourceProfileId ||
            result.Dataset != transfer.SourceDatasetNamespace || result.Fingerprint != transfer.SourceFingerprint || !Path.IsPathFullyQualified(result.DataRoot) ||
            result.Keys.Length == 0 || result.Keys.Any(key => key.Length is < 6 or > 128 || !key.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) ||
                key.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_' or '.'))) ||
            result.Keys.Distinct(StringComparer.OrdinalIgnoreCase).Count() != result.Keys.Length ||
            result.VaultKeys.Any(key => string.IsNullOrEmpty(key) || key.Length > 1024) || result.Audit is null) {
            throw new InvalidDataException("The product transfer inventory does not bind the reviewed dataset.");
        }
        return result;
    }

    private static string VaultFile(string key) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key))) + ".vault";

    private static bool ExportControlFile(string relative) {
        var parts = relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return !parts[0].Equals(Keys, StringComparison.OrdinalIgnoreCase) && !relative.Equals("installer-enrollment.json", StringComparison.OrdinalIgnoreCase) &&
            !(parts.Length == 2 && parts[0].Equals("database-profiles", StringComparison.OrdinalIgnoreCase) && parts[1].Equals("catalog.json", StringComparison.OrdinalIgnoreCase));
    }

    private static void CopyTree(string source, string target, Func<string, bool>? include, CancellationToken ct) {
        if (!Directory.Exists(Physical(source))) {
            return;
        }
        Visit(source);
        void Visit(string directory) {
            foreach (var entry in Directory.EnumerateFileSystemEntries(directory)) {
                ct.ThrowIfCancellationRequested();
                string relative = Path.GetRelativePath(source, Physical(entry));
                if (CoordinationFile(entry)) {
                    continue;
                }
                if (include is not null && !include(relative)) {
                    continue;
                }
                string output = Physical(Below(target, relative));
                if (Directory.Exists(entry)) {
                    Directory.CreateDirectory(output);
                    Visit(entry);
                } else {
                    Directory.CreateDirectory(Path.GetDirectoryName(output)!);
                    File.Copy(entry, output, overwrite: true);
                }
            }
        }
    }

    private static bool CoordinationFile(string path) {
        if (!path.EndsWith(".candoitall.lock", StringComparison.OrdinalIgnoreCase)) {
            return false;
        }
        using var check = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
        if (check.Length != 0) {
            throw new InvalidDataException("A durable-file coordination marker contains unexpected data.");
        }
        return true;
    }

    internal static bool Within(string root, string path) => Same(root, path) ||
        path.StartsWith(Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    internal static bool Same(string left, string right) => string.Equals(Path.TrimEndingDirectorySeparator(left),
        Path.TrimEndingDirectorySeparator(right), StringComparison.OrdinalIgnoreCase);

    internal static string Relative(string root, string path) => Within(root, path) ? Path.GetRelativePath(root, path) :
        throw new InvalidDataException("An external location is outside portable managed storage.");

    internal static string Below(string root, string relative) {
        if (Path.IsPathRooted(relative) || relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(part => part == "..")) {
            throw new InvalidDataException("Invalid portable relative path.");
        }
        return Path.GetFullPath(relative, root);
    }

    internal static string Physical(string path) {
        if (!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\", StringComparison.Ordinal)) {
            throw new InvalidDataException("A local, absolute product transfer path is required.");
        }
        var absolute = Path.GetFullPath(path);
        new PhysicalFileSystemPathPolicyFactory().Create(Path.GetPathRoot(absolute)!, PhysicalFileSystemCaseSensitivity.Insensitive)
            .EnsureSafePath(absolute, allowMissingLeaf: true);
        return absolute;
    }

    private static void DeleteTree(string path) {
        if (!Directory.Exists(Physical(path))) {
            return;
        }
        foreach (var entry in Directory.EnumerateFileSystemEntries(path)) {
            if (Directory.Exists(Physical(entry))) {
                DeleteTree(entry);
            } else {
                File.Delete(entry);
            }
        }
        Directory.Delete(path);
    }
}
