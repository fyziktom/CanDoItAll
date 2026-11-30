using System.Diagnostics;
using System.Net;
using System.Runtime.Versioning;
using System.Text.Json;
using CanDoItAll.Installer.Core;

namespace CanDoItAll.Installer.Cli;

[SupportedOSPlatform("windows")]
internal static class LegacyInstallation {
    public static void Inspect(string root) {
        var manifest = InstallationFiles.Physical(Path.Combine(root, "install-manifest.json"));
        using var file = File.OpenRead(manifest);
        if (file.Length is 0 or > 65536) {
            throw new InvalidDataException("The original installation manifest has an invalid size.");
        }
        using var json = JsonDocument.Parse(file);
        var value = json.RootElement;
        RequirePath("installRoot", root);
        RequirePath("appRoot", Path.Combine(root, "app"));
        RequirePath("runtimeRoot", Path.Combine(root, "runtime"));
        RequirePath("launcherPath", Path.Combine(root, "Start-CanDoItAll.ps1"));
        RequirePath("databaseManifestPath", Path.Combine(root, "runtime", "database", "database-manifest.json"));
        if (!string.Equals(value.GetProperty("runtimeIdentifier").GetString(), "win-x64", StringComparison.OrdinalIgnoreCase) ||
                !Uri.TryCreate(value.GetProperty("launchUrl").GetString(), UriKind.Absolute, out var url) ||
                !url.IsLoopback || url.Port != value.GetProperty("port").GetInt32()) {
            throw new InvalidDataException("The legacy manifest is not a supported per-user loopback Windows installation.");
        }

        void RequirePath(string field, string expected) {
            if (!string.Equals(InstallationFiles.Physical(value.GetProperty(field).GetString()!), expected, StringComparison.OrdinalIgnoreCase)) {
                throw new InvalidDataException("A legacy installation path does not match its declared owner.");
            }
        }
    }

    public static void Fence(InstanceIdentity instance, bool adopting, bool inspectOnly = false) {
        if (instance.LegacyRoot is not { } root) {
            return;
        }
        Inspect(root);
        var exe = InstallationFiles.Below(root, "app/CanDoItAll.Web.exe");
        var preserved = exe + ".before-" + instance.Id.ToString("N");
        if (File.Exists(preserved) && !File.Exists(exe)) {
            return;
        }
        if (!adopting || !File.Exists(exe) || File.Exists(preserved)) {
            throw new InvalidOperationException("The legacy application ownership has changed. Inspect the original installation.");
        }
        var pidPath = InstallationFiles.Below(root, "runtime/server.pid");
        if (File.Exists(pidPath) && int.TryParse(File.ReadAllText(pidPath), out var pid)) {
            Process? process = null;
            try {
                process = Process.GetProcessById(pid);
            } catch (ArgumentException) {
            }
            using (process) {
                if (process is not null && !process.HasExited && string.Equals(process.MainModule?.FileName, exe, StringComparison.OrdinalIgnoreCase)) {
                    throw new InvalidOperationException("Stop the original installed Web host with its launcher before adopting it.");
                }
            }
        }
        using (new FileStream(exe, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) {
        }
        if (!inspectOnly) {
            File.Move(exe, preserved);
        }
    }

    public static void ReleaseOriginal(InstanceIdentity instance) {
        var root = instance.LegacyRoot ?? throw new InvalidDataException("The original installation is missing.");
        Inspect(root);
        var exe = InstallationFiles.Below(root, "app/CanDoItAll.Web.exe");
        var preserved = InstallationFiles.Physical(exe + ".before-" + instance.Id.ToString("N"));
        if (File.Exists(exe) == File.Exists(preserved)) {
            throw new InvalidDataException("The original launcher cannot be identified uniquely.");
        }
        if (File.Exists(preserved)) {
            File.Move(preserved, exe);
        }
    }
}
