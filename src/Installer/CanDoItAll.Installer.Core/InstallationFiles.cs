using System.Security.Cryptography;
using System.Text.Json;

namespace CanDoItAll.Installer.Core;

public sealed record StoredFile(string Path, long Length, string Sha256);
public sealed record ReleaseManifest(int Version, string Release, StoredFile[] Files,
    string? SourceCommit = null, StoredFile[]? IpfsFiles = null);
public sealed record TreeInventory(string[] Directories, StoredFile[] Files);

public static class InstallationFiles {
    public static string Physical(string path) {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path) ||
                path.StartsWith(@"\\", StringComparison.Ordinal) || path.Contains('\0')) {
            throw new InvalidDataException("Choose an absolute local directory.");
        }
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        if (string.Equals(full, Path.GetPathRoot(full), StringComparison.OrdinalIgnoreCase)) {
            throw new InvalidDataException("Choose a dedicated directory below the drive root.");
        }
        if (OperatingSystem.IsWindows()) {
            foreach (var part in full[Path.GetPathRoot(full)!.Length..].Split(Path.DirectorySeparatorChar)) {
                ValidateSegment(part);
            }
        }
        for (var current = full; current is not null; current = Path.GetDirectoryName(current)) {
            try {
                if (File.GetAttributes(current).HasFlag(FileAttributes.ReparsePoint)) {
                    throw new InvalidDataException("A managed path crosses a link or reparse point.");
                }
            } catch (FileNotFoundException) {
            } catch (DirectoryNotFoundException) {
            }
        }
        return full;
    }

    public static bool Within(string root, string path) =>
        Path.GetRelativePath(root, path) is var relative && !Path.IsPathRooted(relative) &&
        relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);

    public static string Below(string root, string relative) {
        if (string.IsNullOrEmpty(relative) || relative.Contains('\\') || relative.Length > 900) {
            throw new InvalidDataException("Invalid relative file name.");
        }
        foreach (var part in relative.Split('/')) {
            ValidateSegment(part);
        }
        return Physical(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));
    }

    private static void ValidateSegment(string part) {
        if (part.Length is 0 or > 255 || part.EndsWith('.') || part.EndsWith(' ') ||
                part.Any(c => c < ' ' || "<>:\"/\\|?*".Contains(c))) {
            throw new InvalidDataException("A path has an invalid or ambiguous file name.");
        }
        var name = part.Split('.')[0].TrimEnd().ToUpperInvariant();
        if (name is "CON" or "NUL" or "AUX" or "PRN" or "CONIN$" or "CONOUT$" ||
                (name.Length == 4 && (name.StartsWith("COM", StringComparison.Ordinal) || name.StartsWith("LPT", StringComparison.Ordinal)) &&
                 "123456789¹²³".Contains(name[3]))) {
            throw new InvalidDataException("A path contains a reserved device name.");
        }
    }

    public static T Read<T>(string path) {
        using var file = new FileStream(Physical(path), FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        if (file.Length > 64L * 1024 * 1024) {
            throw new InvalidDataException("The manifest exceeds its supported size.");
        }
        return JsonSerializer.Deserialize<T>(file, InstallerJson.Options) ?? throw new InvalidDataException("Empty manifest.");
    }

    public static void Write<T>(string path, T value) => WriteBytes(path, JsonSerializer.SerializeToUtf8Bytes(value, InstallerJson.Options));

    public static void WriteBytes(string path, ReadOnlySpan<byte> bytes) {
        var target = Physical(path);
        var temp = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None)) {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }
            if (!File.Exists(target)) {
                try {
                    File.Move(temp, target);
                    return;
                } catch (IOException) when (File.Exists(target)) {
                    // Another writer published the first revision.
                }
            }
            File.Replace(temp, target, destinationBackupFileName: null);
        } finally {
            File.Delete(temp);
        }
    }

    public static string Digest(string file) {
        using var stream = File.OpenRead(Physical(file));
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    public static TreeInventory Inventory(string root) {
        var dirs = new List<string>();
        var files = new List<StoredFile>();
        Walk(Physical(root));
        return new(dirs.Order(StringComparer.Ordinal).ToArray(), files.OrderBy(f => f.Path, StringComparer.Ordinal).ToArray());

        void Walk(string here) {
            foreach (var entry in new DirectoryInfo(here).EnumerateFileSystemInfos()) {
                var relative = Path.GetRelativePath(root, entry.FullName).Replace(Path.DirectorySeparatorChar, '/');
                var path = Below(root, relative);
                if (entry is DirectoryInfo) {
                    dirs.Add(relative);
                    Walk(path);
                } else {
                    using var stream = File.OpenRead(path);
                    files.Add(new(relative, stream.Length, Convert.ToHexString(SHA256.HashData(stream))));
                }
            }
        }
    }

    public static void CopyVerified(string source, string target, TreeInventory expected) {
        Directory.CreateDirectory(Physical(target));
        var transfer = Physical(Path.Combine(Path.GetDirectoryName(target)!, ".transfer"));
        Directory.CreateDirectory(transfer);
        foreach (var dir in expected.Directories) {
            Directory.CreateDirectory(Below(target, dir));
        }
        foreach (var file in expected.Files) {
            var from = Below(source, file.Path);
            var to = Below(target, file.Path);
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            if (File.Exists(to)) {
                if (Matches(to, file)) {
                    continue;
                }
                throw new InvalidDataException("A staged file differs from its verified inventory.");
            }
            var temp = Physical(Path.Combine(transfer, file.Sha256 + ".partial"));
            try {
                using (var input = File.OpenRead(from))
                using (var output = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None)) {
                    input.CopyTo(output);
                    output.Flush(true);
                }
                if (!Matches(temp, file)) {
                    throw new InvalidDataException("A file changed during verified copying.");
                }
                File.Move(temp, to);
            } finally {
                File.Delete(temp);
            }
        }
    }

    public static bool Matches(string path, StoredFile file) =>
        new FileInfo(path).Length == file.Length && string.Equals(Digest(path), file.Sha256, StringComparison.OrdinalIgnoreCase);

    public static void VerifyInventory(TreeInventory actual, IReadOnlyCollection<StoredFile> expected) {
        var table = new Dictionary<string, StoredFile>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in expected) {
            if (file is null || file.Length < 0 || file.Sha256?.Length != 64 ||
                !file.Sha256.All(char.IsAsciiHexDigit) || !table.TryAdd(file.Path, file)) {
                throw new InvalidDataException("Invalid or duplicate file inventory entry.");
            }
        }
        if (actual.Files.Length != table.Count || actual.Files.Any(file => !table.TryGetValue(file.Path, out var recorded) ||
                file.Path != recorded.Path || file.Length != recorded.Length ||
                !string.Equals(file.Sha256, recorded.Sha256, StringComparison.OrdinalIgnoreCase))) {
            throw new InvalidDataException("The file tree differs from the release or checkpoint manifest.");
        }
    }
}
