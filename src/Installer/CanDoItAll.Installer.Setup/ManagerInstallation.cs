using System.IO;
using System.Xml;
using System.Xml.Linq;
using NuGet.Versioning;

namespace CanDoItAll.Installer.Setup;

internal static class ManagerInstallation {
    internal const string PackageId = "CanDoItAll.InstanceManager";
    internal const string Manager = "CanDoItAll.Installer.Desktop.exe";
    private const int ManifestLimit = 65536;

    internal static (string? Version, bool NeedsRepair) Read(string root) {
        var folder = new DirectoryInfo(root);
        if (folder.Parent is null || root.StartsWith(@"\\", StringComparison.Ordinal)) {
            throw new InvalidDataException("Choose a local folder for Instance Manager.");
        }
        for (var ancestor = folder; ancestor is not null; ancestor = ancestor.Parent) {
            if (Attributes(ancestor.FullName) is { } attributes && !attributes.HasFlag(FileAttributes.Directory)) {
                throw Unrecognized(root);
            }
        }
        if (!folder.Exists) {
            return default;
        }

        var entries = folder.EnumerateFileSystemInfos().Take(2).ToArray();
        if (entries.Length == 0) {
            return default;
        }
        if (Attributes(Path.Combine(root, ".portable")) is not null) {
            throw new InvalidDataException("Choose a manager installation folder outside portable distributions.");
        }
        if (Attributes(Path.Combine(root, ".dead")) is { } marker) {
            if (entries.Length == 1 && !marker.HasFlag(FileAttributes.Directory)) {
                return default;
            }
            throw Unrecognized(root);
        }

        string current = Path.Combine(root, "current");
        string manifest = Path.Combine(current, "sq.version");
        if (Attributes(current) is not { } directory || !directory.HasFlag(FileAttributes.Directory)
                || Attributes(manifest) is not { } file || file.HasFlag(FileAttributes.Directory)) {
            throw Unrecognized(root);
        }
        XElement package;
        try {
            using var stream = File.OpenRead(manifest);
            if (stream.Length >= ManifestLimit) {
                throw Unrecognized(root);
            }
            using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
            package = XElement.Load(reader);
        } catch (XmlException error) {
            throw Unrecognized(root, error);
        }
        var ns = package.Name.Namespace;
        var metadata = package.Element(ns + "metadata");
        if (package.Name.LocalName != "package" || metadata?.Element(ns + "id")?.Value != PackageId
                || metadata.Element(ns + "mainExe")?.Value != Manager
                || metadata.Element(ns + "version")?.Value is not { } version || !SemanticVersion.TryParse(version, out _)) {
            throw Unrecognized(root);
        }

        bool updater = HasExecutable(Path.Combine(root, "Update.exe"));
        bool desktop = HasExecutable(Path.Combine(current, Manager));
        if (!updater && !desktop) {
            throw Unrecognized(root);
        }
        return (version, !updater || !desktop);
    }

    private static bool HasExecutable(string path) {
        if (Attributes(path) is not { } attributes) {
            return false;
        }
        if (attributes.HasFlag(FileAttributes.Directory)) {
            throw Unrecognized(path);
        }
        return new FileInfo(path).Length > 0;
    }

    private static FileAttributes? Attributes(string path) {
        try {
            var attributes = File.GetAttributes(path);
            if (attributes.HasFlag(FileAttributes.ReparsePoint)) {
                throw new InvalidDataException($"Setup cannot replace a manager through a link.\n\n{path}");
            }
            return attributes;
        } catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException) {
            return null;
        }
    }

    private static InvalidDataException Unrecognized(string root, Exception? error = null) =>
        new($"Setup cannot identify this installation safely. The folder may contain an interrupted install. " +
            $"Keep its contents and the setup log. Use the portable manager for access while you review the folder.\n\n{root}", error);
}
