using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using CanDoItAll.Installer.Core;

namespace CanDoItAll.Installer.Cli;

[SupportedOSPlatform("windows")]
internal static class LaunchShortcut {
    public static void Set(InstanceState state, InstanceIdentity instance, Selection selected) {
        var choices = state.ShellOptions();
        var cli = InstallationFiles.Below(state.SlotPath(selected.Slot), "recovery/CanDoItAll.Installer.Cli.exe");
        var icon = InstallationFiles.Below(state.State, "CanDoItAll.ico");
        if (!selected.Removed && (choices.DesktopShortcut || choices.StartMenuShortcut)) {
            using var source = typeof(LaunchShortcut).Assembly.GetManifestResourceStream("CanDoItAll.InstanceIcon")!;
            using var bytes = new MemoryStream();
            source.CopyTo(bytes);
            InstallationFiles.WriteBytes(icon, bytes.ToArray());
        }
        var name = $"{instance.Name} ({instance.Id.ToString("N")[..8]}).lnk";
        var arguments = $"launch \"{state.Root}\"";
        SetLink(Environment.SpecialFolder.Programs, Path.Combine("CanDoItAll", name), choices.StartMenuShortcut && !selected.Removed);
        SetLink(Environment.SpecialFolder.DesktopDirectory, name, choices.DesktopShortcut && !selected.Removed);

        void SetLink(Environment.SpecialFolder folder, string relative, bool wanted) {
            var known = Environment.GetFolderPath(folder, Environment.SpecialFolderOption.DoNotVerify);
            if (string.IsNullOrEmpty(known)) {
                if (wanted) {
                    throw new InvalidOperationException($"Windows could not resolve the requested {folder} shortcut location.");
                }
                return;
            }
            var path = Path.Combine(known, relative);
            var exists = File.Exists(path);
            if (!wanted && !exists) {
                return;
            }
            if (exists && new FileInfo(path).LinkTarget is not null) {
                throw new InvalidOperationException("The shortcut path is a filesystem link.");
            }
            var parent = Path.GetDirectoryName(path)!;
            if (folder == Environment.SpecialFolder.Programs && Directory.Exists(parent) && new DirectoryInfo(parent).LinkTarget is not null) {
                throw new InvalidOperationException("The shortcut folder is a filesystem link.");
            }
            if (wanted) {
                Directory.CreateDirectory(parent);
            }
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", throwOnError: true)!)!;
            try {
                dynamic link = shell.CreateShortcut(path);
                try {
                    if (exists) {
                        string target = link.TargetPath;
                        if (!Path.IsPathFullyQualified(target) || !InstallationFiles.Within(state.Releases, target) ||
                                !string.Equals(Path.GetFileName(target), Path.GetFileName(cli), StringComparison.OrdinalIgnoreCase) ||
                                !string.Equals((string)link.Arguments, arguments, StringComparison.OrdinalIgnoreCase)) {
                            if (wanted) {
                                throw new InvalidOperationException("An existing shortcut belongs to another application.");
                            }
                            return;
                        }
                    }
                    if (!wanted) {
                        File.Delete(path);
                        return;
                    }
                    link.TargetPath = cli;
                    link.Arguments = arguments;
                    link.WorkingDirectory = Path.GetDirectoryName(cli);
                    link.IconLocation = icon + ",0";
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
}
