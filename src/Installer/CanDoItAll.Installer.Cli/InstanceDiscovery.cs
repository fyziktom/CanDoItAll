using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using CanDoItAll.Installer.Core;

namespace CanDoItAll.Installer.Cli;

[SupportedOSPlatform("windows")]
internal static class InstanceDiscovery {
    private static string Home => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CanDoItAll");
    private static string Index => Path.Combine(Home, "Installer", "RegisteredInstances");

    public static void Forget(Guid id, string root) {
        var pointer = InstallationFiles.Below(Index, id.ToString("N") + ".json");
        if (File.Exists(pointer)) {
            InstanceState.SecureDirectory(Index, false);
            if (string.Equals(InstallationFiles.Read<string>(pointer), root, StringComparison.OrdinalIgnoreCase)) {
                File.Delete(pointer);
            }
        }
    }

    public static bool TryRemember(InstanceIdentity instance) {
        try {
            InstanceState.SecureDirectory(Index, true);
            var pointer = InstallationFiles.Below(Index, instance.Id.ToString("N") + ".json");
            if (File.Exists(pointer)) {
                return string.Equals(InstallationFiles.Read<string>(pointer), instance.Root, StringComparison.OrdinalIgnoreCase);
            }
            InstallationFiles.Write(pointer, instance.Root);
            return true;
        } catch (Exception error) when (error is IOException or InvalidDataException or JsonException
                or InvalidOperationException or UnauthorizedAccessException) {
            return false;
        }
    }

    public static DiscoveryResult Find(string? lastRoot) {
        var found = new Dictionary<string, FoundInstallation>(StringComparer.OrdinalIgnoreCase);
        var adopted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var unreadable = 0;
        Try(() => {
            foreach (var root in RetainedRemoval.PendingRoots()) {
                found.TryAdd(root, new(root, Path.GetFileName(root), InstallationKind.Interrupted));
            }
        });
        Try(() => Inspect(Path.Combine(Home, "WebApp")));
        if (!string.IsNullOrWhiteSpace(lastRoot)) {
            Try(() => Inspect(lastRoot));
        }
        var standard = Path.Combine(Home, "Instances");
        Try(() => {
            if (Directory.Exists(InstallationFiles.Physical(standard))) {
                foreach (var child in new DirectoryInfo(standard).EnumerateDirectories()) {
                    Try(() => Inspect(child.FullName));
                }
            }
        });
        Try(() => {
            if (!Directory.Exists(InstallationFiles.Physical(Index))) {
                return;
            }
            InstanceState.SecureDirectory(Index, false);
            foreach (var file in new DirectoryInfo(Index).EnumerateFiles("*.json")) {
                Try(() => {
                    if (Guid.TryParseExact(Path.GetFileNameWithoutExtension(file.Name), "N", out var id)) {
                        Inspect(InstallationFiles.Read<string>(file.FullName), id);
                    }
                });
            }
        });
        return new(found.Values.Where(value => value.Kind != InstallationKind.Legacy || !adopted.Contains(value.Root))
            .OrderBy(value => value.Name, StringComparer.OrdinalIgnoreCase).ThenBy(value => value.Root, StringComparer.OrdinalIgnoreCase).ToArray(),
            unreadable, ReadBundledVersion());

        void Inspect(string root, Guid? expectedId = null) {
            var state = new InstanceState(root);
            if (found.ContainsKey(state.Root) || !Directory.Exists(state.Root)) {
                return;
            }
            if (File.Exists(state.IdentityPath)) {
                var identity = state.ReadIdentity();
                if (expectedId.HasValue && expectedId != identity.Id) {
                    throw new InvalidDataException("The registered identity has changed.");
                }
                var selected = state.ReadSelection();
                var operation = state.ReadOperation();
                var kind = operation is { Phase: not Phase.Finished } ? InstallationKind.Interrupted :
                    selected?.Removed == true ? InstallationKind.Retained : InstallationKind.Managed;
                found.Add(state.Root, new(state.Root, identity.Name, kind, selected?.Release));
                if (identity.LegacyRoot is { } legacy && !(selected is null && operation is { RecoverPrevious: true, Phase: Phase.Finished })) {
                    adopted.Add(legacy);
                }
            } else if (expectedId is null && File.Exists(InstallationFiles.Below(state.Root, "install-manifest.json"))) {
                var owner = new DirectoryInfo(state.Root).GetAccessControl(AccessControlSections.Owner).GetOwner(typeof(SecurityIdentifier));
                if (owner?.Value != InstanceState.OwnerSid) {
                    throw new InvalidDataException("The original installation has a different Windows owner.");
                }
                LegacyInstallation.Inspect(state.Root);
                if (File.Exists(InstallationFiles.Below(state.Root, "app/CanDoItAll.Web.exe"))) {
                    found.Add(state.Root, new(state.Root, "CanDoItAll Web App", InstallationKind.Legacy));
                }
            }
        }

        void Try(Action read) {
            try {
                read();
            } catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException
                    or InvalidDataException or JsonException or KeyNotFoundException or ArgumentException or FormatException) {
                unreadable++;
            }
        }
    }

    private static string? ReadBundledVersion() {
        try {
            var manifest = ReleaseStore.InspectDistribution().Manifest;
            return manifest.Version == 2 ? manifest.Release : null;
        } catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or JsonException) {
            Console.Error.WriteLine($"Cannot verify the bundled version ({error.GetType().Name}, 0x{error.HResult:X8}). Reopen the complete distribution.");
            return null;
        }
    }
}
