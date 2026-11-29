using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using CanDoItAll.Installer.Core;

namespace CanDoItAll.Installer.Cli;

[SupportedOSPlatform("windows")]
internal static class LaunchShortcut {
    public static void Set(InstanceState state, InstanceIdentity instance, Selection selected) {
        var programs = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
        if (string.IsNullOrEmpty(programs)) {
            return;
        }
        var dir = InstallationFiles.Physical(Path.Combine(programs, "CanDoItAll"));
        Directory.CreateDirectory(dir);
        var path = InstallationFiles.Below(dir, $"{instance.Name} ({instance.Id.ToString("N")[..8]}).lnk");
        var cli = InstallationFiles.Below(state.SlotPath(selected.Slot), "recovery/CanDoItAll.Installer.Cli.exe");
        var type = Type.GetTypeFromProgID("WScript.Shell", throwOnError: true)!;
        dynamic shell = Activator.CreateInstance(type)!;
        try {
            dynamic link = shell.CreateShortcut(path);
            try {
                if (File.Exists(path) && !InstallationFiles.Within(state.Releases, (string)link.TargetPath)) {
                    throw new InvalidOperationException("The Start menu shortcut belongs to another application.");
                }
                if (selected.Removed) {
                    File.Delete(path);
                    return;
                }
                link.TargetPath = cli;
                link.Arguments = $"launch \"{state.Root}\"";
                link.WorkingDirectory = Path.GetDirectoryName(cli);
                link.Description = instance.Name;
                link.Save();
            } finally {
                Marshal.FinalReleaseComObject(link);
            }
        } finally {
            Marshal.FinalReleaseComObject(shell);
        }
    }
}
