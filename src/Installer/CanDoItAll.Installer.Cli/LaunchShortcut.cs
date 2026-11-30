using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using CanDoItAll.Installer.Core;

namespace CanDoItAll.Installer.Cli;

[SupportedOSPlatform("windows")]
internal static class LaunchShortcut {
    private const string Launcher = "CanDoItAll.Installer.Cli.exe";

    public static void Set(InstanceState state, InstanceIdentity instance, Selection selected) {
        var choices = state.ShellOptions();
        var cli = InstallationFiles.Below(state.SlotPath(selected.Slot), "recovery/" + Launcher);
        var icon = InstallationFiles.Below(state.State, "CanDoItAll.ico");
        if (!selected.Removed && (choices.DesktopShortcut || choices.StartMenuShortcut)) {
            using var source = typeof(LaunchShortcut).Assembly.GetManifestResourceStream("CanDoItAll.InstanceIcon")!;
            using var bytes = new MemoryStream();
            source.CopyTo(bytes);
            InstallationFiles.WriteBytes(icon, bytes.ToArray());
        }
        var name = instance.Name;
        if (string.IsNullOrWhiteSpace(name) || name.Length > 64 || name.Trim() != name || name.EndsWith('.') ||
                name.Any(c => !char.IsLetterOrDigit(c) && c is not (' ' or '-' or '_' or '.'))) {
            throw new InvalidDataException("The instance name cannot be used in a Windows shortcut.");
        }
        // An existing instance can be named after a reserved Windows device (for example COM1).
        var stem = name;
        try {
            InstallationFiles.Below(state.State, stem + ".lnk");
        } catch (InvalidDataException) {
            stem = "CanDoItAll " + name;
        }
        var legacy = $"{name} ({instance.Id.ToString("N")[..8]}).lnk";
        var arguments = $"launch \"{state.Root}\"";
        SetFolder(Environment.SpecialFolder.Programs, choices.StartMenuShortcut && !selected.Removed);
        SetFolder(Environment.SpecialFolder.DesktopDirectory, choices.DesktopShortcut && !selected.Removed);

        void SetFolder(Environment.SpecialFolder kind, bool wanted) {
            var known = Environment.GetFolderPath(kind, Environment.SpecialFolderOption.DoNotVerify);
            if (known.Length == 0) {
                if (wanted) {
                    throw new InvalidOperationException($"Windows could not resolve the requested {kind} shortcut location.");
                }
                return;
            }
            var folder = InstallationFiles.Physical(kind == Environment.SpecialFolder.Programs ? Path.Combine(known, "CanDoItAll") : known);
            if (!Directory.Exists(folder)) {
                if (!wanted) {
                    return;
                }
                Directory.CreateDirectory(folder);
            }
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", throwOnError: true)!)!;
            try {
                var owned = new List<(string Path, int Rank)>();
                foreach (var path in Directory.EnumerateFiles(folder, "*.lnk")) {
                    var file = Path.GetFileName(path);
                    var rank = file.Equals(legacy, StringComparison.OrdinalIgnoreCase) ? int.MaxValue : Rank(file, stem);
                    if (rank != 0 && BelongsToInstance(path)) {
                        owned.Add((path, rank));
                    }
                }
                string? keep = null;
                if (wanted) {
                    // Retain an existing numbered name when another instance releases the preferred name.
                    keep = owned.Where(link => link.Rank != int.MaxValue).OrderBy(link => link.Rank).FirstOrDefault().Path;
                    var temp = InstallationFiles.Below(folder, $".candoitall-{Guid.NewGuid():N}.lnk");
                    try {
                        WriteLink(temp);
                        for (var number = 1; ; number++) {
                            if (keep is not null && BelongsToInstance(keep)) {
                                File.Replace(temp, keep, null);
                                break;
                            }
                            var suffix = number == 1 ? "" : $" ({number.ToString(CultureInfo.InvariantCulture)})";
                            keep = Path.Combine(folder, stem + suffix + ".lnk");
                            try {
                                File.Move(temp, keep);
                                break;
                            } catch (IOException) when (Path.Exists(keep) || new FileInfo(keep).LinkTarget is not null) {
                                keep = null;
                            }
                        }
                    } finally {
                        File.Delete(temp);
                    }
                }
                foreach (var entry in owned) {
                    if (!StringComparer.OrdinalIgnoreCase.Equals(entry.Path, keep) && BelongsToInstance(entry.Path)) {
                        File.Delete(entry.Path);
                    }
                }
            } finally {
                Marshal.FinalReleaseComObject(shell);
            }

            bool BelongsToInstance(string file) {
                var info = new FileInfo(file);
                if (!info.Exists || (info.Attributes & FileAttributes.ReparsePoint) != 0) {
                    return false;
                }
                dynamic? link = null;
                try {
                    link = shell.CreateShortcut(file);
                    string target = link.TargetPath;
                    if (!Path.IsPathFullyQualified(target) || !StringComparer.OrdinalIgnoreCase.Equals((string)link.Arguments, arguments)) {
                        return false;
                    }
                    var segments = Path.GetRelativePath(state.Releases, target).Split(Path.DirectorySeparatorChar);
                    return segments.Length == 3 && ReleaseStore.Identifier(segments[0]) == segments[0] &&
                        segments[1].Equals("recovery", StringComparison.OrdinalIgnoreCase) &&
                        segments[2].Equals(Launcher, StringComparison.OrdinalIgnoreCase);
                } catch (Exception ex) when (ex is COMException or InvalidDataException or ArgumentException) {
                    return false;
                } finally {
                    if (link is not null) {
                        Marshal.FinalReleaseComObject(link);
                    }
                }
            }

            void WriteLink(string file) {
                dynamic link = shell.CreateShortcut(file);
                try {
                    link.TargetPath = cli;
                    link.Arguments = arguments;
                    link.WorkingDirectory = Path.GetDirectoryName(cli);
                    link.IconLocation = icon + ",0";
                    link.Description = name;
                    link.Save();
                } finally {
                    Marshal.FinalReleaseComObject(link);
                }
            }
        }
    }

    private static int Rank(string file, string stem) {
        var name = Path.GetFileNameWithoutExtension(file);
        if (name.Equals(stem, StringComparison.OrdinalIgnoreCase)) {
            return 1;
        }
        var prefix = stem + " (";
        return name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && name.EndsWith(')') &&
            int.TryParse(name.AsSpan(prefix.Length, name.Length - prefix.Length - 1), NumberStyles.None, CultureInfo.InvariantCulture, out var rank) &&
            rank is >= 2 and < int.MaxValue && name[prefix.Length] != '0' ? rank : 0;
    }
}
