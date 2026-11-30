using System.Runtime.Versioning;
using System.Security.Cryptography;
using CanDoItAll.Installer.Contracts;
using CanDoItAll.Installer.Core;
using CanDoItAll.Installer.Windows;

namespace CanDoItAll.Installer.Cli;

internal sealed record PortableManifest(int Version, Guid Instance, Guid Profile, Guid Dataset, string Fingerprint, bool RequireApiAccess, byte[] MaterialSalt);

[SupportedOSPlatform("windows")]
internal sealed class PortableTransfer(InstanceState state, InstanceIdentity instance, Operation job, InstallerRequest request, WindowsPostgres database) : IDisposable {
    private const string Manifest = "transfer.json";
    private const string Dump = "database.bin";
    private string Staging => InstallationFiles.Below(state.State, "transfer-" + job.Id.ToString("N"));
    private string Product => InstallationFiles.Below(Staging, "product");
    private string Archive => InstallationFiles.Physical(request.PortablePath!);
    private string Passphrase => request.ArchivePassword!;

    public async Task ExportAsync(Func<ProductMaintenanceAction, ProductTransferRequest, CancellationToken, Task<ProductMaintenanceResult>> bridge,
        CancellationToken ct) {
        if (File.Exists(Archive)) {
            var published = PortableArchive.Inspect(Archive, Passphrase);
            if (published.Instance != instance.Id || published.Operation != job.Id) {
                throw new InvalidDataException("The transfer destination now belongs to another export.");
            }
            return;
        }
        PrepareStaging();
        var source = job.Previous!;
        var manifest = new PortableManifest(1, instance.Id, source.ProfileId, source.DatasetNamespace ??
            throw new InvalidDataException("The retained workspace is missing its dataset identity."), source.ProfileFingerprint, source.RequireApiAccess,
            RandomNumberGenerator.GetBytes(16));
        var descriptor = Descriptor(manifest);
        InstanceState.SecureDirectory(Product, true);
        var inspected = await bridge(ProductMaintenanceAction.InspectTransfer, descriptor, ct);
        if (inspected.ProfileId != manifest.Profile || inspected.ProfileFingerprint != manifest.Fingerprint || inspected.DatasetNamespace != manifest.Dataset) {
            throw new InvalidDataException("The product did not confirm the recorded workspace for transfer.");
        }
        InstallationFiles.Write(InstallationFiles.Below(Staging, Manifest), manifest with { RequireApiAccess = manifest.RequireApiAccess || inspected.ApiAccountsConfigured });
        await using (var output = new FileStream(InstallationFiles.Below(Staging, Dump), FileMode.CreateNew, FileAccess.Write, FileShare.None)) {
            await database.ExportPortableAsync(instance.Postgres, source.Database, output,
                token => bridge(ProductMaintenanceAction.ExportTransfer, descriptor, token), ct);
            output.Flush(true);
        }
        PortableArchive.Write(Archive, Staging, job.Id, instance.Id, Passphrase);
    }

    public PortableManifest OpenImport() {
        PrepareStaging();
        var verified = PortableArchive.Extract(Archive, Passphrase, job.PortableFingerprint!, Staging);
        var manifest = InstallationFiles.Read<PortableManifest>(InstallationFiles.Below(Staging, Manifest));
        if (manifest.Version != 1 || manifest.Instance == Guid.Empty || manifest.Instance != verified.Instance ||
            manifest.Profile == Guid.Empty || manifest.Dataset == Guid.Empty ||
            manifest.MaterialSalt is not { Length: 16 } || string.IsNullOrEmpty(manifest.Fingerprint) ||
            !Directory.Exists(Product) || !File.Exists(InstallationFiles.Below(Staging, Dump))) {
            throw new InvalidDataException("The transfer does not contain a complete product workspace and database.");
        }
        return manifest;
    }

    public ProductTransferRequest Descriptor(PortableManifest manifest) {
        byte[] salt = [.. "CanDoItAll/portable-material/v1/"u8, .. manifest.MaterialSalt];
        var key = Rfc2898DeriveBytes.Pbkdf2(Passphrase, salt, 600_000, HashAlgorithmName.SHA256, 32);
        try {
            return new(Product, manifest.Instance, manifest.Profile, manifest.Dataset, manifest.Fingerprint, Convert.ToBase64String(key));
        } finally {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    public async Task ImportDatabaseAsync(PortableManifest source, Guid targetDataset, CancellationToken ct) {
        await using var input = File.OpenRead(InstallationFiles.Below(Staging, Dump));
        await database.ImportPortableAsync(instance.Postgres, job.Database!, input, job.Id, targetDataset, source.Dataset, ct);
    }

    private void PrepareStaging() {
        Dispose();
        InstanceState.SecureDirectory(Staging, true);
    }

    public void Dispose() {
        if (Directory.Exists(Staging)) {
            InstanceState.SecureDirectory(Staging, false);
            RetainedRemoval.DeletePrivateTree(Staging);
        }
    }
}
