using System.Runtime.Versioning;
using System.Security.Cryptography;
using CanDoItAll.Installer.Core;

namespace CanDoItAll.Installer.Cli;

[SupportedOSPlatform("windows")]
internal sealed class ReleaseStore(InstanceState state) {
    private const string ManifestName = "release.json";
    private static string Distribution => Directory.GetParent(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory))!.FullName;
    private static string SourceManifest => Path.Combine(Distribution, ManifestName);

    public static string Identifier(string value) {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 150 || !char.IsAsciiLetterOrDigit(value[0]) ||
                value.EndsWith('.') || value.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('.' or '-' or '_'))) {
            throw new InvalidDataException("Invalid release identifier.");
        }
        return value;
    }

    public static (ReleaseManifest Manifest, string Digest) InspectDistribution() {
        var hash = InstallationFiles.Digest(SourceManifest);
        using var catalog = typeof(ReleaseStore).Assembly.GetManifestResourceStream("CanDoItAll.Installer.Release.json")
            ?? throw new InvalidDataException("Run the recovery executable shipped in the selected Windows distribution.");
        if (hash != Convert.ToHexString(SHA256.HashData(catalog))) {
            throw new InvalidDataException("The release catalog differs from the one built into this recovery executable.");
        }
        var manifest = InstallationFiles.Read<ReleaseManifest>(SourceManifest);
        if (manifest.Version != 1 || manifest.Files is not { Length: > 0 and <= 100000 } ||
                !manifest.Files.Any(f => f.Path == "CanDoItAll.Web.exe") ||
                !manifest.Files.Any(f => f.Path == "CanDoItAll.Web.dll")) {
            throw new InvalidDataException("The distribution does not contain a supported Windows product manifest.");
        }
        Identifier(manifest.Release);
        return (manifest, hash);
    }

    public string SelectSlot(ReleaseManifest manifest, string hash, Guid operationId) {
        var stable = manifest.Release + "-" + hash[..12].ToLowerInvariant();
        var selected = state.ReadSelection();
        if (selected?.ManifestHash == hash && selected.Release == manifest.Release) {
            stable = selected.Slot;
        }
        if (!Directory.Exists(state.SlotPath(stable))) {
            return stable;
        }
        try {
            Verify(stable, hash, manifest.Release);
            var recovery = Path.Combine(state.SlotPath(stable), "recovery");
            var source = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
            if (!string.Equals(recovery, source, StringComparison.OrdinalIgnoreCase)) {
                InstallationFiles.VerifyInventory(InstallationFiles.Inventory(recovery), InstallationFiles.Inventory(source).Files);
            }
            return stable;
        } catch (Exception ex) when (ex is IOException or InvalidDataException) {
            return manifest.Release + "-" + operationId.ToString("N");
        }
    }

    public void Stage(InstanceIdentity instance, Operation job) {
        var (manifest, hash) = InspectDistribution();
        if (hash != job.ManifestHash || manifest.Release != job.TargetRelease) {
            throw new InvalidOperationException("Resume using the originally selected distribution.");
        }
        var from = InstallationFiles.Below(Distribution, "payload");
        var inventory = InstallationFiles.Inventory(from);
        InstallationFiles.VerifyInventory(inventory, manifest.Files);
        var generation = state.SlotPath(job.TargetSlot!);
        Directory.CreateDirectory(generation);
        var to = InstallationFiles.Below(generation, "payload");
        InstallationFiles.CopyVerified(from, to, inventory);
        InstallationFiles.VerifyInventory(InstallationFiles.Inventory(to), manifest.Files);
        InstallationFiles.Write(Path.Combine(generation, "installer.binding.json"), new ReleaseBinding(instance.Id, manifest.Release, state.AdmissionPath));

        var recovery = Path.Combine(generation, "recovery");
        var recoverySource = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
        if (!string.Equals(recovery, recoverySource, StringComparison.OrdinalIgnoreCase)) {
            var tools = InstallationFiles.Inventory(recoverySource);
            InstallationFiles.CopyVerified(recoverySource, recovery, tools);
            InstallationFiles.VerifyInventory(InstallationFiles.Inventory(recovery), tools.Files);
        }
        // Preserve the approved manifest bytes, including original formatting, for offline repair and verification.
        InstallationFiles.WriteBytes(Path.Combine(generation, ManifestName), File.ReadAllBytes(SourceManifest));
        if (InstallationFiles.Digest(Path.Combine(generation, ManifestName)) != hash) {
            throw new InvalidDataException("The release manifest changed during staging.");
        }
    }

    public void Verify(string slot, string hash, string release) {
        var target = state.SlotPath(slot);
        var path = Path.Combine(target, ManifestName);
        if (InstallationFiles.Digest(path) != hash) {
            throw new InvalidDataException("The selected release manifest has changed.");
        }
        var manifest = InstallationFiles.Read<ReleaseManifest>(path);
        if (manifest.Version != 1 || manifest.Release != release) {
            throw new InvalidDataException("The selected release identity has changed.");
        }
        InstallationFiles.VerifyInventory(InstallationFiles.Inventory(Path.Combine(target, "payload")), manifest.Files);
    }
}
