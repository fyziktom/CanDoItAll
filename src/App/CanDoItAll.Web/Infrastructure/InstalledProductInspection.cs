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
using Microsoft.Extensions.Options;

namespace CanDoItAll.Web.Infrastructure;

internal static class InstalledProductInspection {
    internal static async Task<ProductMaintenanceResult> ReadAsync(IConfiguration configuration, IHostEnvironment host,
        InstalledDatabaseProfile selection, bool requireCurrent, CancellationToken token, bool includeInventory = true) {
        var profile = selection.Profile;
        if (!Guid.TryParse(configuration[$"{InstalledHostAdmission.Config}:InstanceId"], out var instanceId)) {
            throw new InvalidDataException("The installed instance has no identity.");
        }
        bool hasApiAccounts = InstalledApiAccess.Load(configuration, host, instanceId);
        var configured = configuration.GetSection("ControlPlane").Get<ControlPlaneOptions>() ?? new();
        var policies = new PhysicalFileSystemPathPolicyFactory();
        var workspace = profile.Profile.Storage.WorkspaceRoot;
        policies.Create(workspace, PhysicalFileSystemCaseSensitivity.Sensitive).EnsureSafePath(workspace);
        if ((File.GetAttributes(workspace) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != FileAttributes.Directory) {
            throw new InvalidDataException("The selected workspace directory is unavailable.");
        }
        var files = new DurableFileWriter(policies);
        var paths = new ControlPlanePathResolver(Options.Create(configured), host, files);
        var activations = new DatasetActivationService(paths, files, policies);
        var local = (await activations.ObserveActiveBindingAsync(profile.Profile.Id, token)).Record.Plan.Binding;
        AppDbContextModelRegistry.ConfigureAssemblies(CanDoItAll.Composition.ModuleAssemblies.All);
        await using var db = new AppDbContext(AppDbContextOptionsConfigurator.CreateOptions(profile));
        await db.Database.OpenConnectionAsync(token);
        var sql = await db.Set<DatasetLifecycleRecord>().AsNoTracking().SingleAsync(token);
        if (sql.State != DatasetLifecycleState.Active || sql.NamespaceId != local.Namespace.Value ||
            sql.MaintenanceId != local.MaintenanceId || sql.SchemaVersion != local.SchemaVersion ||
            sql.GuardProtocol != local.GuardProtocol) {
            throw new InvalidDataException("The selected profile and SQL activation identities differ.");
        }
        var applied = (await db.Database.GetAppliedMigrationsAsync(token)).ToHashSet(StringComparer.Ordinal);
        var known = db.Database.GetMigrations().ToHashSet(StringComparer.Ordinal);
        if (applied.Except(known).Any() || requireCurrent && !applied.SetEquals(known)) {
            throw new InvalidDataException("The product schema does not match the selected release.");
        }

        if (!includeInventory) {
            return new(true, "verified", profile.Profile.Id, selection.Fingerprint, DatasetNamespace: local.Namespace.Value);
        }
        var roots = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal) {
            profile.Profile.Storage.WorkspaceRoot, paths.ResolveRootPathForRead(),
            ControlPlanePathDefaults.ResolveDataProtectionKeysPath(host, configured)
        };
        var storagePaths = configuration.GetSection("Storage").Get<StorageOptions>() ?? new();
        foreach (string folder in new[] { storagePaths.ManagedFilesFolder, storagePaths.ExportsFolder, storagePaths.EvidenceFolder }) {
            if (string.IsNullOrWhiteSpace(folder)) {
                throw new InvalidDataException("Invalid workspace storage directory.");
            }
            PhysicalPathSyntaxPolicy.EnsureNativeOrRelative(folder, "workspace storage directory");
            roots.Add(Path.GetFullPath(folder, profile.Profile.Storage.WorkspaceRoot));
        }
        if (!string.IsNullOrWhiteSpace(configured.StateRootPath)) {
            roots.Add(ControlPlanePathDefaults.ResolveConfiguredPath(host.ContentRootPath, configured.StateRootPath));
        }
        string manager = string.IsNullOrWhiteSpace(storagePaths.ManagerArtifactsFolder)
            ? Path.Combine(ApplicationPurposeRootPolicy.ResolveCurrent().StateRoot, "manager-artifacts")
            : ControlPlanePathDefaults.ResolveConfiguredPath(host.ContentRootPath, storagePaths.ManagerArtifactsFolder);
        if (!string.IsNullOrWhiteSpace(storagePaths.ManagerArtifactsFolder) || Directory.Exists(manager)) {
            roots.Add(manager);
        }
        if (configuration["SecretVault:VaultPath"] is { Length: > 0 } vaultPath) {
            if (!Path.IsPathFullyQualified(vaultPath)) {
                throw new InvalidDataException("The vault path must be absolute.");
            }
            roots.Add(Path.GetFullPath(vaultPath));
        }
        bool external = false;
        bool remote = false;
        var storages = await db.Set<StorageCatalogRecord>().AsNoTracking()
            .Select(item => new { item.Id, item.ProviderKind, item.EndpointOrRoot, item.RootPathState, item.IsReadOnly }).ToArrayAsync(token);
        foreach (var storage in storages) {
            if (storage.ProviderKind == StorageProviderKind.FileSystem) {
                if (!Path.IsPathFullyQualified(storage.EndpointOrRoot) || storage.RootPathState != HostBoundPathState.Active) {
                    external = true;
                } else {
                    roots.Add(Path.GetFullPath(storage.EndpointOrRoot));
                }
            } else {
                remote = true;
                external |= storage.ProviderKind != StorageProviderKind.Ipfs || !storage.IsReadOnly ||
                    storage.Id != InstalledProductOnboarding.IpfsStorageId(instanceId);
            }
        }
        var referencedFiles = new List<string>();
        string[] encrypted = await db.Set<SecretRecord>().AsNoTracking().Select(row => row.EncryptedPayload).ToArrayAsync(token);
        if (encrypted.Length > 0) {
            var vaultOptions = configuration.GetSection(SecretVaultOptions.SectionName).Get<SecretVaultOptions>() ?? new();
            var vault = SecretVaultFactory.CreateDefault(vaultOptions, files, host.IsDevelopment());
            var readerServices = new ServiceCollection();
            DataProtectionKeyRingProtection.ConfigureExistingReader(readerServices.AddDataProtection(), configuration, host,
                ControlPlanePathDefaults.ResolveDataProtectionKeysPath(host, configured));
            await using var reader = readerServices.BuildServiceProvider();
            var protector = new DataProtectionSecretProtector(reader.GetRequiredService<IDataProtectionProvider>());
            foreach (string payload in encrypted) {
                if (!SecretVaultRecordReference.TryParse(payload, out string? key)) {
                    _ = protector.Unprotect(payload);
                } else if (vault is DpapiSecretVault dpapi) {
                    referencedFiles.Add(await dpapi.VerifyBackupFileAsync(key, token));
                } else {
                    external = true;
                }
            }
        }
        return new(true, "verified", profile.Profile.Id, selection.Fingerprint, profile.Profile.Storage.WorkspaceRoot,
            DatasetNamespace: local.Namespace.Value, AuthoritativeRoots: [.. roots.Order(StringComparer.Ordinal)],
            ProfileCount: selection.ProfileCount, ReferencedSecretFiles: [.. referencedFiles], RequiresExternalBackup: external, ApiAccountsConfigured: hasApiAccounts, HasRemoteStorage: remote);
    }
}
