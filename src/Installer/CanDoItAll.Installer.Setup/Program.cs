using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Windows;
using NuGet.Versioning;
using static CanDoItAll.Installer.Setup.ManagerInstallation;

namespace CanDoItAll.Installer.Setup;

internal static class Program {
    private const int MaximumAttempts = 4;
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
        root = new DirectoryInfo(root).FullName;
        var installed = Read(root);
        string temp = Path.GetFullPath(Path.GetTempPath());
        string prefix = root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (new[] { log, temp, Launcher.Location }.Any(path => path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                || path.Equals(prefix.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))) {
            throw new InvalidOperationException("Run setup from Downloads. The setup file, TEMP and log must be outside the manager folder.");
        }
        // A working directory inside the manager prevents Windows from renaming it for rollback.
        Environment.CurrentDirectory = Environment.SystemDirectory;
        int comparison = installed.Version is null ? 1 : VersionComparer.VersionRelease.Compare(
            SemanticVersion.Parse(release), SemanticVersion.Parse(installed.Version));
        if (silent && comparison < 0) {
            throw new InvalidOperationException($"Installed manager {installed.Version} is newer than setup {release}.");
        }

        int Install(Action<string> progress) {
            using var gate = new Mutex(false, @"Local\CanDoItAll.InstanceManager.Setup");
            try {
                if (!gate.WaitOne(0)) {
                    throw new InvalidOperationException("Another Instance Manager setup is running. Wait for it to finish.");
                }
            } catch (AbandonedMutexException) {
                progress("Checking the manager after an interrupted setup…");
            }
            try {
                string options = $"--installto {QuoteArgument(root)} --log {QuoteArgument(log)}";
                if (verbose) {
                    options += " --verbose";
                }
                if (silent || installed.Version is not null) {
                    options += " --silent";
                } else if (launchArgs.Length != 0) {
                    options += " -- " + launchArgs;
                }
                int exitCode = InstallPackage(root, installed, options, log, release, silent, progress);
                if (!silent && exitCode == 0 && installed.Version is not null) {
                    string current = Path.Combine(root, "current");
                    using var manager = Process.Start(new ProcessStartInfo(Path.Combine(current, Manager), launchArgs) {
                        UseShellExecute = false, WorkingDirectory = current
                    });
                }
                return exitCode;
            } finally {
                gate.ReleaseMutex();
            }
        }

        if (silent || installed.Version is null) {
            return Install(Console.Error.WriteLine);
        }
        var dialog = new Confirmation(installed.Version, release, comparison, installed.NeedsRepair, root, Install);
        dialog.ShowDialog();
        return dialog.ExitCode;
    }

    private static string QuoteArgument(string value) =>
        "\"" + Regex.Replace(value, """(\\*)("|$)""", match => {
            string slashes = match.Groups[1].Value;
            return slashes + slashes + (match.Groups[2].Length == 0 ? "" : "\\\"");
        }) + "\"";

    private static int InstallPackage(string root, (string? Version, bool NeedsRepair) expected, string options,
            string log, string release, bool silent, Action<string> progress) {
        string setup = Path.Combine(Path.GetTempPath(), $"CanDoItAll-{Guid.NewGuid():N}-Setup.exe");
        using var payload = Launcher.GetManifestResourceStream("Setup.exe")
            ?? throw new InvalidDataException("This build does not contain a Windows setup package.");
        var file = new FileStream(setup, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try {
            using (file) {
                payload.CopyTo(file);
            }
            Directory.CreateDirectory(Path.GetDirectoryName(log));
            void Report(string message) => File.AppendAllText(log, $"[launcher] {DateTimeOffset.Now:O} {message}\r\n");

            for (int attempt = 1; ; attempt++) {
                if (Read(root) != expected) {
                    throw new InvalidOperationException("The installed manager changed. Run setup again to review the new version.");
                }
                string marker = $"[launcher] Installing {release}. Attempt {attempt}. Repair: {expected.NeedsRepair}. {Guid.NewGuid():N}";
                File.AppendAllText(log, $"\r\n{marker}\r\n");
                using var child = Process.Start(new ProcessStartInfo(setup, options) {
                    UseShellExecute = false, WorkingDirectory = Environment.SystemDirectory
                });
                child.WaitForExit();
                var phase = VelopackAttempt.Read(log, marker, child.Id, Path.GetFileName(setup));
                bool replacing = expected.Version is not null;
                if (child.ExitCode == 0 && phase == SetupPhase.Unknown && (silent || replacing)) {
                    progress("Waiting for Windows to finish checking the installer…");
                    var waiting = Stopwatch.StartNew();
                    while (phase == SetupPhase.Unknown && waiting.Elapsed < TimeSpan.FromSeconds(30)) {
                        Thread.Sleep(TimeSpan.FromSeconds(1));
                        phase = VelopackAttempt.Read(log, marker, child.Id, Path.GetFileName(setup));
                    }
                }
                Report($"Velopack PID {child.Id}, exit {child.ExitCode}, phase {phase}.");
                bool blocked = replacing && phase == SetupPhase.RenameBlocked;
                if (blocked && attempt < MaximumAttempts) {
                    Report("Manager directory busy; retrying before replacement.");
                    progress("Windows is holding the manager folder open. Close windows or terminals using it. Setup will retry automatically.");
                    Thread.Sleep(TimeSpan.FromSeconds(2));
                    continue;
                }

                if (child.ExitCode == 0 && phase is not (SetupPhase.Failed or SetupPhase.RenameBlocked)) {
                    // The native first-install UI also returns zero when the user cancels.
                    if (!silent && !replacing) {
                        return 0;
                    }
                    if (phase == SetupPhase.Completed && Read(root) == (release, false)) {
                        return 0;
                    }
                }
                string detail = blocked
                    ? "Windows blocked the folder rename before replacement. Close any terminals using the manager folder. " +
                      "For older installations with local PostgreSQL, use Stop CanDoItAll in the old manager, close it and retry. " +
                      "Or restart Windows and run setup before opening any instance. Check folder permissions if it persists."
                    : $"Setup could not confirm Instance Manager {release} (exit {child.ExitCode}). " +
                      "Wait for any file checks to finish, then run setup again. Keep the existing folder and log.";
                Report(detail);
                if (silent && child.ExitCode != 0) {
                    return child.ExitCode;
                }
                throw new InvalidOperationException($"{detail}\n\n{root}\n\n{log}");
            }
        } finally {
            try {
                File.Delete(setup);
            } catch (Exception error) when (error is IOException or UnauthorizedAccessException) {
                Console.Error.WriteLine($"Could not remove the temporary setup file {setup} (0x{error.HResult:X8}).");
            }
        }
    }
}
