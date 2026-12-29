using System.IO;

namespace CanDoItAll.Installer.Setup;

internal enum SetupPhase { Unknown, RenameBlocked, Failed, Completed }

internal static class VelopackAttempt {
    // Velopack 1.2.161 can rotate its log between the launch marker and the final result.
    internal static SetupPhase Read(string log, string marker, int processId, string executable) {
        IEnumerable<string> lines = Lines(log);
        if (!lines.Contains(marker) && File.Exists(log + ".old")) {
            lines = Lines(log + ".old").Concat(lines);
        }
        string prefix = $"[setup:{processId}] ";
        bool renaming = false;
        bool denied = false;
        var result = SetupPhase.Unknown;
        foreach (string line in lines.SkipWhile(line => line != marker).Skip(1)) {
            if (!line.StartsWith(prefix, StringComparison.Ordinal)) {
                // A file check can relaunch the same uniquely named setup under a new PID.
                if (!line.StartsWith("[setup:", StringComparison.Ordinal) || !line.Contains("[INFO]     Location: ")
                        || !line.EndsWith("\\" + executable + "\"", StringComparison.OrdinalIgnoreCase)) {
                    continue;
                }
                prefix = line.Substring(0, line.IndexOf(']') + 1) + " ";
                renaming = false;
                denied = false;
                result = SetupPhase.Unknown;
            }
            if (line.Contains("[INFO] Installation completed successfully!")) {
                return SetupPhase.Completed;
            }
            if (line.Contains("[INFO]")) {
                renaming = line.Contains("[INFO] Renaming existing directory to ");
                denied = false;
            } else if (renaming && line.Contains("[WARN] Retrying operation") &&
                       (line.Contains("code: 5,") || line.Contains("code: 32,") || line.Contains("code: 33,"))) {
                denied = true;
            } else if (line.Contains("[ERROR]")) {
                result = renaming && denied && line.Contains("Failed to remove existing application directory")
                    ? SetupPhase.RenameBlocked : SetupPhase.Failed;
            }
        }
        return result;
    }

    private static IEnumerable<string> Lines(string path) {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(file);
        while (reader.ReadLine() is { } line) {
            yield return line;
        }
    }
}
