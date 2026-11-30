using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Npgsql;

namespace CanDoItAll.Installer.Windows;

[SupportedOSPlatform("windows")]
internal sealed class PostgresFiles {
    private sealed record ManagedManifest(int SchemaVersion, string Engine, string Host, int Port, string DatabaseName, string AppUsername, string AppPasswordFile);

    private static readonly JsonSerializerOptions ManifestJson = new(JsonSerializerDefaults.Web);
    private readonly string stateDirectory;
    public string ManagedRoot { get; }
    public bool IsLegacy { get; }
    public Guid InstanceId { get; }
    public string DatabaseDirectory => Path.Combine(ManagedRoot, "runtime", "database");
    public string BinDirectory => Path.Combine(DatabaseDirectory, "native", "pgsql", "bin");
    public string ManifestPath => Path.Combine(DatabaseDirectory, "database-manifest.json");
    public string DockerEndpointFile => Path.Combine(stateDirectory, "docker-endpoint.json");
    public string FenceFile => Path.Combine(stateDirectory, "checkpoint-fence.dpapi");
    public string PurgeIntent => Path.Combine(stateDirectory, "purge.dpapi");
    public string ImportIntent => Path.Combine(stateDirectory, "portable-import.dpapi");
    private string ExternalPasswordFile => Path.Combine(stateDirectory, "external.dpapi");

    public PostgresFiles(string installRoot, Guid instanceId, string? legacyInstallRoot) {
        if (instanceId == Guid.Empty) {
            throw new ArgumentException("An instance ID is required.", nameof(instanceId));
        }
        InstanceId = instanceId;
        IsLegacy = legacyInstallRoot is not null;
        ManagedRoot = CheckedPath(legacyInstallRoot ?? installRoot);
        stateDirectory = CheckedPath(Path.Combine(installRoot, "state", "database"));
    }

    public static string CheckedPath(string path) {
        if (!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\", StringComparison.Ordinal)) {
            throw new InvalidOperationException("The installer requires an absolute path on a local Windows drive.");
        }
        string fullPath = Path.GetFullPath(path);
        for (string? current = fullPath; current is not null; current = Path.GetDirectoryName(current)) {
            try {
                if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) {
                    throw new InvalidOperationException("A database maintenance path contains a reparse point.");
                }
            } catch (FileNotFoundException) {
            } catch (DirectoryNotFoundException) {
            }
        }
        return fullPath;
    }

    private static ManagedManifest ReadManifest(string file) {
        using var stream = File.OpenRead(CheckedPath(file));
        var manifest = JsonSerializer.Deserialize<ManagedManifest>(stream, ManifestJson);
        if (manifest is not { SchemaVersion: 1, Host: "127.0.0.1", Engine: "native" or "docker", Port: >= 1024 and <= 65535 }
            || !string.Equals(manifest.AppPasswordFile, @"secrets\app-password.dpapi", StringComparison.OrdinalIgnoreCase)
            || !IsIdentifier(manifest.DatabaseName) || !IsIdentifier(manifest.AppUsername)) {
            throw new InvalidDataException("The installed database manifest is invalid or unsupported.");
        }
        return manifest;
    }

    private static bool IsIdentifier(string? value) => value is { Length: > 0 and <= 63 }
        && char.IsAsciiLetterLower(value[0]) && value.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '_');

    public static PostgresSettings ReadLegacySettings(string root) {
        var manifest = ReadManifest(Path.Combine(root, "runtime", "database", "database-manifest.json"));
        return new(manifest.Engine == "native" ? PostgresBackend.Native : PostgresBackend.Docker, manifest.Port);
    }

    public NpgsqlConnectionStringBuilder GetConnection(PostgresSettings settings, bool admin = false) {
        if (settings.Backend == PostgresBackend.External) {
            if (admin) {
                throw new InvalidOperationException("The external PostgreSQL server is administered by its owner.");
            }
            byte[] encrypted = File.ReadAllBytes(CheckedPath(ExternalPasswordFile));
            byte[] clear = ProtectedData.Unprotect(encrypted, InstanceId.ToByteArray(), DataProtectionScope.CurrentUser);
            try {
                return ParseExternal(Encoding.UTF8.GetString(clear));
            } finally {
                CryptographicOperations.ZeroMemory(clear);
            }
        }
        var manifest = ReadManifest(ManifestPath);
        if (settings.Port != manifest.Port || !Enum.TryParse(manifest.Engine, true, out PostgresBackend backend) || settings.Backend != backend) {
            throw new InvalidOperationException("The selected backend or port differs from the installed database.");
        }
        string secretFile = Path.Combine(DatabaseDirectory, "secrets", admin ? "admin-password.dpapi" : "app-password.dpapi");
        string hex = File.ReadAllText(CheckedPath(secretFile)).Trim();
        byte[] password = ProtectedData.Unprotect(Convert.FromHexString(hex), null, DataProtectionScope.CurrentUser);
        try {
            return new() {
                Host = manifest.Host, Port = manifest.Port, Database = manifest.DatabaseName,
                Username = admin ? "candoitall_admin" : manifest.AppUsername, Password = Encoding.Unicode.GetString(password),
                SslMode = SslMode.Disable, Pooling = false, Timeout = 8, ApplicationName = "CanDoItAll installer"
            };
        } finally {
            CryptographicOperations.ZeroMemory(password);
        }
    }

    public static NpgsqlConnectionStringBuilder ParseExternal(string input) {
        NpgsqlConnectionStringBuilder source;
        try {
            source = new(input);
        } catch (Exception ex) when (ex is ArgumentException or FormatException or KeyNotFoundException) {
            throw new ArgumentException("The external PostgreSQL connection string is invalid.");
        }
        string[] supported = ["Host", "Port", "Database", "Username", "Password", "SSL Mode"];
        if (source.Keys.Cast<string>().Any(key => !supported.Contains(key, StringComparer.OrdinalIgnoreCase))
            || string.IsNullOrWhiteSpace(source.Host) || source.Host.Contains(',') || Uri.CheckHostName(source.Host) == UriHostNameType.Unknown
            || source.Port is < 1 or > 65535 || string.IsNullOrWhiteSpace(source.Database)
            || string.IsNullOrWhiteSpace(source.Username) || string.IsNullOrEmpty(source.Password)) {
            throw new ArgumentException("Specify one PostgreSQL host, port, database, user, password and optional SSL Mode.");
        }
        bool local = source.Host is "localhost" || (System.Net.IPAddress.TryParse(source.Host, out var address) && System.Net.IPAddress.IsLoopback(address));
        if (!local && source.SslMode != SslMode.VerifyFull) {
            throw new ArgumentException("A remote PostgreSQL server requires SSL Mode=VerifyFull and a trusted server certificate.");
        }
        source.Pooling = false;
        source.Timeout = 8;
        source.ApplicationName = "CanDoItAll installer";
        return source;
    }

    public void SaveExternal(PostgresSettings settings, string input) {
        var connection = ParseExternal(input);
        if (File.Exists(CheckedPath(ExternalPasswordFile))) {
            if (GetConnection(settings).ConnectionString != connection.ConnectionString) {
                throw new InvalidOperationException("External connection details differ from the registered installation.");
            }
            return;
        }
        byte[] clear = Encoding.UTF8.GetBytes(input);
        try {
            WriteOnce(ExternalPasswordFile, ProtectedData.Protect(clear, InstanceId.ToByteArray(), DataProtectionScope.CurrentUser));
        } finally {
            CryptographicOperations.ZeroMemory(clear);
        }
    }

    public static void WriteOnce(string file, ReadOnlySpan<byte> data) {
        string destination = CheckedPath(file);
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        string temporary = destination + "." + Guid.NewGuid().ToString("N");
        try {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None)) {
                stream.Write(data);
                stream.Flush(true);
            }
            File.Move(temporary, destination);
        } finally {
            File.Delete(temporary);
        }
    }
}
