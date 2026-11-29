using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using System.Text.Json.Serialization;
using Npgsql;

namespace CanDoItAll.Installer.Windows;

public sealed record PostgresMigrationRequest(int Version, Guid OperationId, string SourceInstallRoot, string TargetInstallRoot,
    int TargetPort, bool WritersStopped);
public sealed record PostgresMigrationResult(Guid OperationId, PostgresIdentity Source, PostgresIdentity Target,
    string DataSha256, string Checkpoint, string Message);

[SupportedOSPlatform("windows")]
public static class WindowsPostgresMigration {
    private sealed record Journal(PostgresMigrationRequest Request, PostgresIdentity Source, string SourceDigest,
        PostgresIdentity? Target = null, string? EmptyTargetDigest = null, bool Validated = false);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    public static async Task<PostgresMigrationResult> RunAsync(Stream input, CancellationToken ct) {
        var request = await JsonSerializer.DeserializeAsync<PostgresMigrationRequest>(input, Json, ct)
            ?? throw new InvalidDataException("A PostgreSQL migration request is required.");
        if (request.Version != 1 || request.OperationId == Guid.Empty || !request.WritersStopped || request.TargetPort is < 1024 or > 65535) {
            throw new InvalidDataException("Supply version 1, an operation ID, a dedicated target port, and a quiesced source.");
        }
        string sourceRoot = Path.TrimEndingDirectorySeparator(PostgresFiles.CheckedPath(request.SourceInstallRoot));
        string targetRoot = Path.TrimEndingDirectorySeparator(PostgresFiles.CheckedPath(request.TargetInstallRoot));
        if (sourceRoot.Length <= Path.GetPathRoot(sourceRoot)!.Length || targetRoot.Length <= Path.GetPathRoot(targetRoot)!.Length
            || IsWithin(sourceRoot, targetRoot) || IsWithin(targetRoot, sourceRoot)) {
            throw new InvalidDataException("The source and staging roots must be separate local directories.");
        }
        request = request with { SourceInstallRoot = sourceRoot, TargetInstallRoot = targetRoot };
        var sourceSettings = PostgresFiles.ReadLegacySettings(sourceRoot);
        if (sourceSettings.Backend != PostgresBackend.Native || sourceSettings.Port == request.TargetPort) {
            throw new InvalidDataException("This upgrade edge requires a legacy native PostgreSQL 16 source and a separate native 18 target port.");
        }
        var sourceFiles = new PostgresFiles(sourceRoot, request.OperationId, sourceRoot);
        using (var manifest = JsonDocument.Parse(await File.ReadAllBytesAsync(PostgresFiles.CheckedPath(sourceFiles.ManifestPath), ct))) {
            var native = manifest.RootElement.GetProperty("native");
            if (native.GetProperty("binPath").GetString() != @"native\pgsql\bin"
                || native.GetProperty("dataPath").GetString() != @"native\data"
                || native.GetProperty("logPath").GetString() != @"native\logs\postgresql.log") {
                throw new InvalidDataException("The legacy source manifest redirects a native PostgreSQL resource.");
            }
        }
        var sourceAdmin = sourceFiles.GetConnection(sourceSettings, admin: true);
        var app = sourceFiles.GetConnection(sourceSettings);
        await using var source = new NpgsqlConnection(sourceAdmin.ConnectionString);
        await source.OpenAsync(ct);
        var sourceIdentity = await InspectSourceAsync(sourceFiles, app, source, ct);
        await PostgresCheckpoint.CheckSupportedObjectsAsync(source, ct);
        var targetFiles = new PostgresFiles(targetRoot, request.OperationId, null);
        var tools = new PostgresTools(targetFiles);
        var settings = new PostgresSettings(PostgresBackend.Native, request.TargetPort);
        var target = new WindowsPostgres(targetRoot, request.OperationId);
        string state = PostgresFiles.CheckedPath(Path.Combine(targetRoot, "state", "postgres-upgrade"));
        string journalPath = PostgresFiles.CheckedPath(Path.Combine(state, "journal.json"));
        if (!File.Exists(journalPath)) {
            if (Directory.Exists(targetRoot) && !IsNewStagingRoot(targetFiles, state)) {
                throw new InvalidOperationException("Choose an empty target root or resume its existing PostgreSQL upgrade journal.");
            }
            SecureRoot(targetRoot);
        }
        Directory.CreateDirectory(state);
        using var lease = new FileStream(PostgresFiles.CheckedPath(Path.Combine(state, "upgrade.lock")), FileMode.OpenOrCreate,
            FileAccess.ReadWrite, FileShare.None);
        var sourceDigest = await PostgresDataFingerprint.ReadAsync(source, ct);
        Journal job;
        if (File.Exists(journalPath)) {
            job = JsonSerializer.Deserialize<Journal>(await File.ReadAllBytesAsync(journalPath, ct), Json)
                ?? throw new InvalidDataException("The database upgrade journal is invalid.");
            if (job.Request != request || job.Source != sourceIdentity || job.SourceDigest != sourceDigest) {
                throw new InvalidOperationException("The source data, request or cluster identity changed after this migration was planned.");
            }
        } else {
            job = new(request, sourceIdentity, sourceDigest);
            PostgresFiles.WriteOnce(journalPath, JsonSerializer.SerializeToUtf8Bytes(job, Json));
        }
        string archive = Path.Combine(state, "postgres16.checkpoint");
        if (!job.Validated) {
            var targetIdentity = job.Target;
            if (targetIdentity is null) {
                targetIdentity = await target.PrepareAsync(settings, null, ct);
                await using var initial = await target.OpenExclusiveInventoryAsync(settings, ct);
                await RequireEmptyStagingAsync(initial, ct);
                job = job with { Target = targetIdentity, EmptyTargetDigest = await PostgresDataFingerprint.ReadAsync(initial, ct) };
                Store(journalPath, job);
            } else {
                await target.StartAsync(settings, targetIdentity, ct);
            }
            var decode = await tools.ClientAsync(settings, "pg_restore", sourceAdmin, ["--file=-", "--exit-on-error"], targetIdentity.ResourceIdentity, ct, connect: false);
            if (!File.Exists(PostgresFiles.CheckedPath(archive))) {
                var dump = await tools.ClientAsync(settings, "pg_dump", sourceAdmin, ["--format=custom"], targetIdentity.ResourceIdentity, ct);
                await PostgresArchive.WriteAsync(archive, request.OperationId, sourceIdentity,
                    sink => PostgresTools.RunAsync(dump, null, sink, ct), src => PostgresTools.RunAsync(decode, src, Stream.Null, ct), ct,
                    await PostgresCheckpoint.ReadTrigramOwnerAsync(source, ct));
            }
            await using (var destination = await target.OpenExclusiveInventoryAsync(settings, ct)) {
                var observed = await PostgresDataFingerprint.ReadAsync(destination, ct);
                if (observed != job.SourceDigest || observed == job.EmptyTargetDigest) {
                    if (observed != job.EmptyTargetDigest) {
                        throw new InvalidOperationException("The staged database acquired independent writes. It will not be overwritten.");
                    }
                    await RequireEmptyStagingAsync(destination, ct);
                    await new PostgresCheckpoint(targetFiles, tools, settings, targetIdentity).RestoreAsync(destination, archive, _ => Task.CompletedTask, ct, sourceIdentity);
                }
                if (await PostgresDataFingerprint.ReadAsync(destination, ct) != job.SourceDigest
                    || await PostgresDataFingerprint.ReadAsync(source, ct) != job.SourceDigest) {
                    throw new InvalidOperationException("Staged tables, sequences or large objects differ from the reviewed source.");
                }
            }
            await target.StopAsync(settings, targetIdentity, ct);
            job = job with { Validated = true };
            Store(journalPath, job);
        }
        return new(request.OperationId, job.Source, job.Target!, job.SourceDigest, archive,
            "Staged and stopped a verified PostgreSQL 18 database. Keep the PostgreSQL 16 source fenced. Coordinate product profile, storage, vault, activation and application release selection before enabling writers.");
    }

    private static bool IsWithin(string parent, string child) =>
        string.Equals(parent, child, StringComparison.OrdinalIgnoreCase)
        || child.StartsWith(parent + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    private static async Task RequireEmptyStagingAsync(NpgsqlConnection connection, CancellationToken ct) {
        await using var objects = new NpgsqlCommand("""
            SELECT EXISTS(SELECT FROM pg_depend WHERE refclassid='pg_namespace'::regclass AND refobjid='public'::regnamespace)
                OR EXISTS(SELECT FROM pg_largeobject_metadata)
            """, connection);
        if (await objects.ExecuteScalarAsync(ct) is not false) {
            throw new InvalidOperationException("The staging database already contains objects. A migration cannot replace existing data.");
        }
    }

    private static bool IsNewStagingRoot(PostgresFiles files, string state) {
        string stateParent = Path.GetDirectoryName(state)!;
        if (Directory.EnumerateFileSystemEntries(files.ManagedRoot).Select(Path.GetFileName).Any(entry => entry is not ("runtime" or "state"))) {
            return false;
        }
        if (Directory.Exists(stateParent)
            && (Directory.EnumerateFileSystemEntries(stateParent).Any(item => !item.Equals(state, StringComparison.OrdinalIgnoreCase))
                || (Directory.Exists(state) && Directory.EnumerateFileSystemEntries(state).Select(Path.GetFileName).Any(entry => entry != "upgrade.lock")))) {
            return false;
        }
        var runtime = PostgresFiles.CheckedPath(Path.Combine(files.ManagedRoot, "runtime"));
        if (!Directory.Exists(runtime)) {
            return true;
        }
        return Directory.EnumerateFileSystemEntries(runtime).Select(Path.GetFileName).SequenceEqual(["database"])
            && Directory.Exists(PostgresFiles.CheckedPath(files.DatabaseDirectory))
            && Directory.EnumerateFileSystemEntries(files.DatabaseDirectory).Select(Path.GetFileName).SequenceEqual(["downloads"]);
    }

    private static void SecureRoot(string root) {
        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(true, false);
        var owner = WindowsIdentity.GetCurrent().User ?? throw new InvalidOperationException("The Windows owner SID could not be identified.");
        security.SetOwner(owner);
        security.AddAccessRule(new(owner, FileSystemRights.FullControl, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
            PropagationFlags.None, AccessControlType.Allow));
        var directory = new DirectoryInfo(root);
        if (directory.Exists) {
            directory.SetAccessControl(security);
        } else {
            directory.Create(security);
        }
    }

    private static async Task<PostgresIdentity> InspectSourceAsync(PostgresFiles files, NpgsqlConnectionStringBuilder app,
        NpgsqlConnection source, CancellationToken ct) {
        const string query = """
            SELECT d.oid,d.datconnlimit,s.system_identifier::text,current_setting('data_directory'),current_setting('server_version_num')::int / 10000,
                   r.rolname::text,r.rolsuper OR r.rolcreatedb OR r.rolcreaterole OR r.rolreplication OR r.rolbypassrls,
                   EXISTS(SELECT FROM pg_database WHERE NOT datistemplate AND datname NOT IN ('postgres',current_database()))
                   OR EXISTS(SELECT FROM pg_stat_activity WHERE backend_type='client backend' AND pid <> pg_backend_pid())
                   OR EXISTS(SELECT FROM pg_prepared_xacts) OR EXISTS(SELECT FROM pg_replication_slots)
                   OR EXISTS(SELECT FROM pg_roles WHERE rolcanlogin AND rolname NOT IN (current_user,r.rolname))
            FROM pg_database d JOIN pg_roles r ON r.oid=d.datdba CROSS JOIN pg_catalog.pg_control_system() s WHERE d.datname=current_database()
            """;
        string data = PostgresFiles.CheckedPath(Path.Combine(files.DatabaseDirectory, "native", "data"));
        string version = (await File.ReadAllTextAsync(PostgresFiles.CheckedPath(Path.Combine(data, "PG_VERSION")), ct)).Trim();
        await using var command = new NpgsqlCommand(query, source);
        await using var row = await command.ExecuteReaderAsync(ct);
        if (!await row.ReadAsync(ct) || row.GetInt32(4) != 16 || version != "16" || app.Database != "candoitall"
            || app.Username != "candoitall_app" || app.Username != row.GetString(5) || row.GetBoolean(6) || row.GetBoolean(7)
            || !string.Equals(Path.GetFullPath(row.GetString(3)), data, StringComparison.OrdinalIgnoreCase)) {
            throw new InvalidOperationException("The source must be the identified single-database, legacy native PostgreSQL 16 installation with the standard non-privileged owner and all client writers stopped.");
        }
        if (row.GetInt32(1) != 0) {
            throw new InvalidOperationException("The source owner must set CONNECTION LIMIT 0 on the reviewed PostgreSQL 16 database and stop the web host before staging. The installer leaves this source fence in place.");
        }
        await using var control = File.Open(PostgresFiles.CheckedPath(Path.Combine(data, "global", "pg_control")), FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var header = new BinaryReader(control);
        string system = header.ReadUInt64().ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (row.GetString(2) != system) {
            throw new InvalidOperationException("Source endpoint and native cluster control identity do not match.");
        }
        return new(PostgresBackend.Native, app.Host!, app.Port, app.Database!, app.Username!, system, row.GetFieldValue<uint>(0), 16, system);
    }

    private static void Store(string path, Journal journal) {
        string next = path + "." + Guid.NewGuid().ToString("N");
        try {
            PostgresFiles.WriteOnce(next, JsonSerializer.SerializeToUtf8Bytes(journal, Json));
            File.Move(next, path, overwrite: true);
        } finally {
            File.Delete(next);
        }
    }
}
