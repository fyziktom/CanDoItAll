using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using CanDoItAll.Modules.Projects;

namespace CanDoItAll.Modules.Workbench;

public enum SharedSubmissionKind { Project = 1, Workflow, Process, AgentTemplate }
public enum SharedFileReview { Data = 1, ExecutableOrScript, Unknown }
public sealed record SharedSubmissionFile(string Path, long Length, string Sha256);
public sealed record SharedSubmissionManifest(int Version, SharedSubmissionKind Kind, Guid SourceProfileId, Guid SourceId,
    Guid SourceRevision, string Name, SharedSubmissionFile[] Files, ProjectTransferPerson[]? People = null, string? NativeWorkflowDigest = null);
public sealed record SharedReviewedFile(string Path, long Length, string Sha256, SharedFileReview Review);
public sealed record SharedSubmissionInventory(SharedSubmissionManifest Manifest, string Digest, IReadOnlyList<SharedReviewedFile> Files);
public sealed record SharedSubmissionContent(string Path, byte[] Bytes);

public static class SharedSubmissionArchive {
    public const int MaximumBytes = 8 * 1024 * 1024;
    public const string ManifestPath = "manifest.json";
    public const int Version = 1;
    private const int MaximumFiles = 128;
    private const int MaximumManifestBytes = 64 * 1024;
    private static readonly JsonSerializerOptions Format = new(JsonSerializerDefaults.Web) {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, PropertyNameCaseInsensitive = false,
        AllowDuplicateProperties = false, MaxDepth = 12
    };

    public static async Task<byte[]> CreateAsync(SharedSubmissionKind kind, Guid profile, Guid source, Guid revision, string name,
        IReadOnlyList<SharedSubmissionContent> contents, CancellationToken token, ProjectTransferPerson[]? people = null, string? nativeWorkflowDigest = null) {
        if (contents.Count > MaximumFiles || contents.Sum(file => (long)file.Bytes.Length) > MaximumBytes - MaximumManifestBytes) {
            throw new InvalidDataException("The selected content exceeds the submission limit.");
        }
        var ordered = contents.OrderBy(file => file.Path, StringComparer.Ordinal).ToArray();
        var files = ordered.Select(file => new SharedSubmissionFile(file.Path, file.Bytes.LongLength,
            Convert.ToHexString(SHA256.HashData(file.Bytes)))).ToArray();
        using var output = new MemoryStream();
        using (var archive = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true)) {
            var manifest = new SharedSubmissionManifest(Version, kind, profile, source, revision, name, files, people, nativeWorkflowDigest);
            await AddAsync(archive, ManifestPath, JsonSerializer.SerializeToUtf8Bytes(manifest, Format), token);
            foreach (var file in ordered) {
                await AddAsync(archive, ProjectPackageArchive.NormalizePackageRelativePath(file.Path, false), file.Bytes, token);
            }
        }
        var bytes = output.ToArray();
        await InspectAsync(bytes, token);
        return bytes;
    }

    private static async Task AddAsync(ZipArchive archive, string path, byte[] bytes, CancellationToken token) {
        var entry = archive.CreateEntry(path, CompressionLevel.Fastest);
        entry.LastWriteTime = new DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.Zero);
        await using var stream = entry.Open();
        await stream.WriteAsync(bytes, token);
    }

    public static async Task<SharedSubmissionInventory> InspectAsync(byte[] archiveBytes, CancellationToken token) {
        if (archiveBytes.Length is 0 or > MaximumBytes) {
            throw new InvalidDataException("The archive exceeds the intake limit or is empty.");
        }
        using var archive = new ZipArchive(new MemoryStream(archiveBytes, writable: false), ZipArchiveMode.Read);
        if (archive.Entries.Count is 0 or > MaximumFiles + 1) {
            throw new InvalidDataException("The number of archive entries is outside the intake limit.");
        }
        var entries = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
        long total = 0;
        foreach (var entry in archive.Entries) {
            var path = ProjectPackageArchive.NormalizePackageRelativePath(entry.FullName, false);
            if (!entries.TryAdd(path, entry) || entry.Length < 0 || entry.Length > MaximumBytes - total ||
                    (entry.ExternalAttributes >> 16 & 0xf000) == 0xa000) {
                throw new InvalidDataException("The archive contains duplicate, oversized or linked entries.");
            }
            total += entry.Length;
        }
        if (!entries.Remove(ManifestPath, out var manifestEntry) || manifestEntry.FullName != ManifestPath ||
                manifestEntry.Length > MaximumManifestBytes) {
            throw new InvalidDataException("The submission manifest is missing or exceeds its limit.");
        }
        SharedSubmissionManifest manifest;
        try {
            manifest = JsonSerializer.Deserialize<SharedSubmissionManifest>(await ReadEntryAsync(manifestEntry, token), Format)
                ?? throw new InvalidDataException("The submission manifest is empty.");
        } catch (JsonException error) {
            throw new InvalidDataException("The submission manifest is invalid.", error);
        }
        if (manifest.NativeWorkflowDigest is { } digest && (manifest.Kind != SharedSubmissionKind.Workflow ||
                digest.Length != 64 || !digest.All(char.IsAsciiHexDigitUpper))) {
            throw new InvalidDataException("The native workflow digest must be an uppercase SHA-256.");
        }
        if (manifest.People is { } people && (manifest.Kind != SharedSubmissionKind.Project || people.Length > 16 ||
                people.Any(person => person is null || person.Id == Guid.Empty || string.IsNullOrWhiteSpace(person.Name) || person.Name.Length > 200 ||
                    person.Name.Any(char.IsControl) || person.PublicEmail is { } email && (email.Length > 254 || email.Any(char.IsControl)) ||
                    person.PrimaryOrganization is { } organization && (organization.Length > 200 || organization.Any(char.IsControl))) ||
                people.Select(person => person.Id).Distinct().Count() != people.Length)) {
            throw new InvalidDataException("The proposed CRM identities are invalid.");
        }
        if (manifest.Version != Version || !Enum.IsDefined(manifest.Kind) || manifest.SourceProfileId == Guid.Empty ||
                manifest.SourceId == Guid.Empty || manifest.SourceRevision == Guid.Empty || string.IsNullOrWhiteSpace(manifest.Name) ||
                manifest.Name.Length > 200 || manifest.Name.Any(char.IsControl) || manifest.Files is null || manifest.Files.Length != entries.Count) {
            throw new InvalidDataException("The submission identity, version or file inventory is invalid.");
        }
        var files = new List<SharedReviewedFile>();
        foreach (var file in manifest.Files) {
            if (file is null || string.IsNullOrWhiteSpace(file.Path) || !entries.Remove(file.Path, out var entry) ||
                    !string.Equals(file.Path, entry.FullName, StringComparison.Ordinal) || file.Length != entry.Length ||
                    file.Sha256 is not { Length: 64 }) {
                throw new InvalidDataException("The declared file does not match the archive inventory.");
            }
            var bytes = await ReadEntryAsync(entry, token);
            var hash = Convert.ToHexString(SHA256.HashData(bytes));
            if (!string.Equals(hash, file.Sha256, StringComparison.OrdinalIgnoreCase)) {
                throw new InvalidDataException("The file digest does not match the manifest.");
            }
            files.Add(new(file.Path, file.Length, hash, Classify(file.Path, bytes)));
        }
        return new(manifest, Convert.ToHexString(SHA256.HashData(archiveBytes)), files);
    }

    private static async Task<byte[]> ReadEntryAsync(ZipArchiveEntry entry, CancellationToken token) {
        var bytes = new byte[checked((int)entry.Length)];
        await using var stream = entry.Open();
        await stream.ReadExactlyAsync(bytes, token);
        if (stream.ReadByte() != -1) {
            throw new InvalidDataException("The expanded file differs from its declared length.");
        }
        return bytes;
    }

    internal static async Task<byte[]> ReadReviewedEntryAsync(byte[] bytes, string path, CancellationToken token) {
        using var archive = new ZipArchive(new MemoryStream(bytes, writable: false), ZipArchiveMode.Read);
        var entry = archive.GetEntry(path) ?? throw new InvalidDataException("The reviewed definition is missing.");
        if (entry.Length is <= 0 or > MaximumBytes) {
            throw new InvalidDataException("The reviewed definition is outside its size limit.");
        }
        return await ReadEntryAsync(entry, token);
    }

    internal static SharedFileReview Classify(string path, ReadOnlySpan<byte> bytes) {
        if (bytes.StartsWith("MZ"u8) || bytes.StartsWith("#!"u8) || bytes.StartsWith(new byte[] { 0x7f, 0x45, 0x4c, 0x46 })) {
            return SharedFileReview.ExecutableOrScript;
        }
        return Path.GetExtension(path).ToUpperInvariant() switch {
            ".PS1" or ".BAT" or ".CMD" or ".SH" or ".JS" or ".VBS" or ".PY" or ".EXE" or ".DLL" or ".MSI" or ".HTML" or ".SVG" => SharedFileReview.ExecutableOrScript,
            ".TXT" or ".MD" or ".JSON" or ".CSV" => SharedFileReview.Data,
            _ => SharedFileReview.Unknown
        };
    }
}
