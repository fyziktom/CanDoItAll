using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Windows;
using System.Xml.Linq;
using NuGet.Versioning;

namespace CanDoItAll.Installer.Setup;

internal static class Program {
    private const string PackageId = "CanDoItAll.InstanceManager";
    private const string Manager = "CanDoItAll.Installer.Desktop.exe";
    private static readonly Assembly Launcher = Assembly.GetExecutingAssembly();

    [STAThread]
    private static int Main(string[] args) {
        if (args.Length == 1 && args[0] is "--help" or "-h") {
            Console.WriteLine("CanDoItAll Instance Manager Setup [--silent] [--verbose] [--log <file>] [--installto <folder>] [-- <application arguments>]");
            return 0;
        }
        bool silent = args.TakeWhile(arg => arg != "--").Any(arg => arg is "-s" or "--silent");
        try {
            AppDomain.CurrentDomain.AssemblyResolve += ResolveVersioning;
            return Run(args, silent);
        } catch (Exception error) {
            if (silent) {
                Console.Error.WriteLine(error.Message);
            } else {
                MessageBox.Show(error.Message, "CanDoItAll setup failed", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            return 1;
        }
    }

    private static Assembly? ResolveVersioning(object sender, ResolveEventArgs args) {
        if (new AssemblyName(args.Name).Name != "NuGet.Versioning") {
            return null;
        }
        using var reader = new BinaryReader(Launcher.GetManifestResourceStream("NuGet.Versioning.dll"));
        return Assembly.Load(reader.ReadBytes(checked((int)reader.BaseStream.Length)));
    }

    private static int Run(string[] args, bool silent) {
        string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), PackageId);
        string log = Path.Combine(Path.GetTempPath(), "CanDoItAll-Setup.log");
        string launchArgs = "";
        bool verbose = false;
        for (int i = 0; i < args.Length; i++) {
            switch (args[i]) {
                case "--silent" or "-s":
                    break;
                case "--verbose" or "-v":
                    verbose = true;
                    break;
                case "--installto" or "-t" when i + 1 < args.Length:
                    root = Path.GetFullPath(args[++i]);
                    break;
                case "--log" or "-l" when i + 1 < args.Length:
                    log = Path.GetFullPath(args[++i]);
                    break;
                case "--":
                    launchArgs = string.Join(" ", args.Skip(i + 1).Select(QuoteArgument));
                    i = args.Length;
                    break;
                default:
                    throw new ArgumentException("Use --silent, --verbose, --log <file>, --installto <folder> or -- <application arguments>.");
            }
        }

        var release = Launcher.GetCustomAttribute<AssemblyInformationalVersionAttribute>().InformationalVersion;
        string? installed = ReadVersion(root);
        int comparison = installed is null ? 1 : VersionComparer.VersionRelease.Compare(
            SemanticVersion.Parse(release), SemanticVersion.Parse(installed));
        if (silent && comparison < 0) {
            throw new InvalidOperationException($"Installed manager {installed} is newer than setup {release}.");
        }

        int Install() {
            var options = $"--installto {QuoteArgument(root)} --log {QuoteArgument(log)}";
            if (verbose) {
                options += " --verbose";
            }
            if (silent || installed is not null) {
                options += " --silent";
            } else if (launchArgs.Length != 0) {
                options += " -- " + launchArgs;
            }
            int exitCode = InstallPackage(root, installed, options);
            if (silent && exitCode != 0) {
                return exitCode;
            }
            if (exitCode != 0 || (silent || installed is not null) && ReadVersion(root) != release) {
                throw new InvalidOperationException($"Setup could not verify the installation of Instance Manager {release}. " +
                    $"Close the manager and retry. Check the setup log for details.\n\n{log}");
            }
            if (!silent && installed is not null) {
                var current = Path.Combine(root, "current");
                using var manager = Process.Start(new ProcessStartInfo(Path.Combine(current, Manager), launchArgs) {
                    UseShellExecute = false, WorkingDirectory = current
                });
            }
            return exitCode;
        }

        if (silent || installed is null) {
            return Install();
        }
        var dialog = new Confirmation(installed, release, comparison, root, Install);
        dialog.ShowDialog();
        return dialog.ExitCode;
    }

    private static string QuoteArgument(string value) =>
        "\"" + Regex.Replace(value, """(\\*)("|$)""", match => {
            string slashes = match.Groups[1].Value;
            return slashes + slashes + (match.Groups[2].Length == 0 ? "" : "\\\"");
        }) + "\"";

    private static string? ReadVersion(string root) {
        var folder = new DirectoryInfo(root);
        if (folder.Parent is null || root.StartsWith(@"\\", StringComparison.Ordinal)) {
            throw new InvalidDataException("Choose a local folder for Instance Manager.");
        }
        try {
            if (File.GetAttributes(root).HasFlag(FileAttributes.ReparsePoint) || File.Exists(Path.Combine(root, ".portable"))) {
                throw new InvalidDataException("Choose a manager installation folder outside links and portable distributions.");
            }
        } catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException) {
            return null;
        }
        if (!folder.EnumerateFileSystemInfos().Any(entry => entry is not FileInfo { Name: ".dead" })) {
            return null;
        }
        string current = Path.Combine(root, "current");
        var manifest = new FileInfo(Path.Combine(current, "sq.version"));
        if (manifest.Exists && manifest.Length < 65536 && !manifest.Attributes.HasFlag(FileAttributes.ReparsePoint)
                && !File.GetAttributes(current).HasFlag(FileAttributes.ReparsePoint)
                && File.Exists(Path.Combine(root, "Update.exe")) && File.Exists(Path.Combine(current, Manager))) {
            var package = XElement.Load(manifest.FullName);
            var ns = package.Name.Namespace;
            var metadata = package.Element(ns + "metadata");
            if (metadata?.Element(ns + "id")?.Value == PackageId && metadata.Element(ns + "mainExe")?.Value == Manager
                    && metadata.Element(ns + "version")?.Value is { } version && SemanticVersion.TryParse(version, out _)) {
                return version;
            }
        }
        throw new InvalidDataException($"Setup could not verify the existing manager in this folder. " +
            $"Choose an empty folder or check the installation before trying again.\n\n{root}");
    }

    private static int InstallPackage(string root, string? expected, string options) {
        string setup = Path.Combine(Path.GetTempPath(), $"CanDoItAll-{Guid.NewGuid():N}-Setup.exe");
        using var payload = Launcher.GetManifestResourceStream("Setup.exe")
            ?? throw new InvalidDataException("This build does not contain a Windows setup package.");
        var file = new FileStream(setup, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try {
            using (file) {
                payload.CopyTo(file);
            }
            if (ReadVersion(root) != expected) {
                throw new InvalidOperationException("The installed manager changed. Run setup again to review the new version.");
            }
            using var child = Process.Start(new ProcessStartInfo(setup, options) { UseShellExecute = false });
            child.WaitForExit();
            return child.ExitCode;
        } finally {
            File.Delete(setup);
        }
    }
}
