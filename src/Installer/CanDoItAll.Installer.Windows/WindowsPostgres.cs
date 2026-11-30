using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text.Json;
using Npgsql;

namespace CanDoItAll.Installer.Windows;

[SupportedOSPlatform("windows")]
public sealed class WindowsPostgres {
    private readonly PostgresFiles files;
    private readonly PostgresTools tools;

    public WindowsPostgres(string installRoot, Guid instanceId, string? legacyInstallRoot = null) {
        files = new(installRoot, instanceId, legacyInstallRoot);
        tools = new(files);
    }

    public static PostgresSettings ReadLegacySettings(string legacyInstallRoot) => PostgresFiles.ReadLegacySettings(legacyInstallRoot);

    public Task<T> WithOriginalLeaseAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken ct) =>
        tools.WithOriginalLeaseAsync(action, ct);

    public static Task<PostgresIdentity> ProbeExternalAsync(string externalConnectionString, CancellationToken ct) {
        var connection = PostgresFiles.ParseExternal(externalConnectionString);
        return ReadIdentityAsync(new(PostgresBackend.External, connection.Port), connection, connection, connection.SslMode.ToString(), ct);
    }

    public async Task<PostgresIdentity> PrepareAsync(PostgresSettings settings, string? externalConnectionString, CancellationToken ct) {
        if (settings.Backend == PostgresBackend.External) {
            if (files.IsLegacy || File.Exists(PostgresFiles.CheckedPath(files.ManifestPath))) {
                throw new InvalidOperationException("An existing managed database cannot be replaced with an external profile.");
            }
            if (externalConnectionString is not null) {
                await ProbeExternalAsync(externalConnectionString, ct);
                files.SaveExternal(settings, externalConnectionString);
            }
            return await InspectAsync(settings, ct);
        }
        if (externalConnectionString is not null || settings.Port is < 1024 or > 65535) {
            throw new ArgumentException("Select a valid managed port without external credentials.");
        }
        if (!files.IsLegacy) {
            string intentPath = PostgresFiles.CheckedPath(Path.Combine(files.DatabaseDirectory, "installation-owner.json"));
            byte[] intent = JsonSerializer.SerializeToUtf8Bytes(new { files.InstanceId, settings.Backend, settings.Port });
            if (!File.Exists(intentPath)) {
                if (Directory.Exists(files.DatabaseDirectory) && Directory.EnumerateFileSystemEntries(files.DatabaseDirectory)
                    .Any(path => !string.Equals(Path.GetFileName(path), "downloads", StringComparison.OrdinalIgnoreCase))) {
                    throw new InvalidOperationException("Existing database state has no matching installer ownership record. Use adoption or recovery.");
                }
                PostgresFiles.WriteOnce(intentPath, intent);
            } else if (!File.ReadAllBytes(intentPath).SequenceEqual(intent)) {
                throw new InvalidOperationException("A different installation or backend owns this database path.");
            }
        }
        if (!File.Exists(PostgresFiles.CheckedPath(files.ManifestPath))) {
            if (files.IsLegacy) {
                throw new InvalidOperationException("The legacy database manifest is missing. Adoption cannot create a new database.");
            }
            await tools.ManagedAsync(settings, PostgresTools.Operation.Setup, null, true, ct);
        }
        string resource = await tools.ManagedAsync(settings, PostgresTools.Operation.Inspect, null, true, ct);
        _ = files.GetConnection(settings, admin: true);
        _ = files.GetConnection(settings);
        await tools.ManagedAsync(settings, PostgresTools.Operation.Start, resource, false, ct);
        return await InspectAsync(settings, ct);
    }

    public async Task<PostgresIdentity> InspectAsync(PostgresSettings settings, CancellationToken ct) {
        var app = files.GetConnection(settings);
        string resource = settings.Backend == PostgresBackend.External ? app.SslMode.ToString()
            : await tools.ManagedAsync(settings, PostgresTools.Operation.Inspect, null, false, ct);
        var inspector = settings.Backend == PostgresBackend.External ? app : files.GetConnection(settings, admin: true);
        return await ReadIdentityAsync(settings, app, inspector, resource, ct);
    }

    private static async Task<PostgresIdentity> ReadIdentityAsync(PostgresSettings settings, NpgsqlConnectionStringBuilder app,
        NpgsqlConnectionStringBuilder inspector, string resource, CancellationToken ct) {
        try {
            await using var connection = new NpgsqlConnection(app.ConnectionString);
            await connection.OpenAsync(ct);
            string? role;
            uint databaseOid;
            int major;
            const string query = """
                SELECT current_user, d.oid, current_setting('server_version_num')::int / 10000,
                       r.rolsuper OR r.rolcreatedb OR r.rolcreaterole OR r.rolreplication OR r.rolbypassrls,
                       pg_is_in_recovery()
                FROM pg_database d JOIN pg_roles r ON r.rolname = current_user WHERE d.datname = current_database()
                """;
            await using (var cmd = new NpgsqlCommand(query, connection))
            await using (var reader = await cmd.ExecuteReaderAsync(ct)) {
                if (!await reader.ReadAsync(ct)) {
                    throw new InvalidDataException("PostgreSQL returned no database identity.");
                }
                role = reader.GetString(0);
                databaseOid = reader.GetFieldValue<uint>(1);
                major = reader.GetInt32(2);
                if (role != app.Username || reader.GetBoolean(3) || reader.GetBoolean(4) || major != 18) {
                    throw new InvalidOperationException("The product requires a non-privileged application role on a writable PostgreSQL 18 primary.");
                }
            }
            await using var management = new NpgsqlConnection(inspector.ConnectionString);
            await management.OpenAsync(ct);
            await using var identity = new NpgsqlCommand("SELECT system_identifier::text FROM pg_catalog.pg_control_system()", management);
            string systemId = (string?)await identity.ExecuteScalarAsync(ct) ?? throw new InvalidDataException("Missing PostgreSQL cluster identity.");
            if (settings.Backend == PostgresBackend.Native && systemId != resource) {
                throw new InvalidOperationException("The PostgreSQL endpoint differs from the cluster in the registered native data directory.");
            }
            return new(settings.Backend, app.Host!, app.Port, app.Database!, role, systemId, databaseOid, major, resource);
        } catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.InsufficientPrivilege && settings.Backend == PostgresBackend.External) {
            throw new InvalidOperationException("External PostgreSQL requires the application role to be granted EXECUTE on pg_catalog.pg_control_system() for cluster identification.");
        } catch (NpgsqlException ex) {
            throw new InvalidOperationException($"PostgreSQL authentication or inspection failed (SQLSTATE {ex.SqlState ?? "unavailable"}). Verify the selected server and access.");
        }
    }

    public async Task StartAsync(PostgresSettings settings, PostgresIdentity expected, CancellationToken ct) {
        if (settings.Backend != PostgresBackend.External) {
            await tools.ManagedAsync(settings, PostgresTools.Operation.Start, expected.ResourceIdentity, false, ct);
            await RecoverFenceAsync(settings, expected, ct);
        }
        await RequireIdentityAsync(settings, expected, ct);
    }

    public async Task StopAsync(PostgresSettings settings, PostgresIdentity expected, CancellationToken ct) {
        if (settings.Backend == PostgresBackend.External) {
            return;
        }
        if (!await IsRunningAsync(settings, expected, ct)) {
            return;
        }
        bool fenced = File.Exists(PostgresFiles.CheckedPath(files.FenceFile));
        if (!fenced) {
            await RequireIdentityAsync(settings, expected, ct);
        }
        await using var admin = await OpenExclusiveInventoryAsync(settings, ct);
        if (fenced) {
            await new PostgresCheckpoint(files, tools, settings, expected).VerifyFenceAsync(admin, ct);
        }
        await admin.CloseAsync();
        await tools.ManagedAsync(settings, PostgresTools.Operation.Stop, expected.ResourceIdentity, false, ct);
    }

    public async Task RepairAsync(PostgresSettings settings, PostgresIdentity expected, CancellationToken ct) {
        if (settings.Backend == PostgresBackend.External) {
            await RequireIdentityAsync(settings, expected, ct);
            return;
        }
        if (await IsRunningAsync(settings, expected, ct)) {
            await RecoverFenceAsync(settings, expected, ct);
            await RequireIdentityAsync(settings, expected, ct);
            await using var admin = await OpenExclusiveInventoryAsync(settings, ct);
        }
        await tools.ManagedAsync(settings, PostgresTools.Operation.Repair, expected.ResourceIdentity, false, ct);
        await RequireIdentityAsync(settings, expected, ct);
    }

    public IReadOnlyDictionary<string, string> GetProductEnvironment(PostgresSettings settings) {
        var app = files.GetConnection(settings);
        app.Pooling = true;
        app.ApplicationName = "CanDoItAll";
        return new Dictionary<string, string>(StringComparer.Ordinal) {
            ["Database__Provider"] = "PostgreSql",
            ["Database__ConnectionString"] = app.ConnectionString
        };
    }

    private async Task RequireIdentityAsync(PostgresSettings settings, PostgresIdentity expected, CancellationToken ct) {
        if (await InspectAsync(settings, ct) != expected) {
            throw new InvalidOperationException("PostgreSQL cluster, database or physical resource identity differs from the registered installation.");
        }
    }

    private async Task<bool> IsRunningAsync(PostgresSettings settings, PostgresIdentity expected, CancellationToken ct) =>
        (await tools.ManagedAsync(settings, PostgresTools.Operation.Status, expected.ResourceIdentity, false, ct)) switch {
            "Running" => true,
            "Stopped" => false,
            _ => throw new InvalidDataException("The managed PostgreSQL process returned an unknown status.")
        };

    internal async Task<NpgsqlConnection> OpenExclusiveInventoryAsync(PostgresSettings settings, CancellationToken ct) {
        var config = files.GetConnection(settings, admin: true);
        var connection = new NpgsqlConnection(config.ConnectionString);
        try {
            await connection.OpenAsync(ct);
            const string inventory = """
                SELECT EXISTS(SELECT FROM pg_database WHERE NOT datistemplate AND datname NOT IN ('postgres',current_database()))
                    OR EXISTS(SELECT FROM pg_stat_activity WHERE backend_type='client backend' AND pid <> pg_backend_pid())
                    OR EXISTS(SELECT FROM pg_prepared_xacts) OR EXISTS(SELECT FROM pg_replication_slots)
                    OR EXISTS(SELECT FROM pg_subscription)
                    OR EXISTS(SELECT FROM pg_roles WHERE rolcanlogin AND rolname NOT IN
                        (current_user,(SELECT pg_get_userbyid(datdba) FROM pg_database WHERE datname=current_database())))
                """;
            await using var check = new NpgsqlCommand(inventory, connection);
            if (await check.ExecuteScalarAsync(ct) is not false) {
                throw new InvalidOperationException("The managed cluster has another database, a connected client, prepared work or replication. Stop all writers and review the affected profiles.");
            }
            return connection;
        } catch {
            await connection.DisposeAsync();
            throw;
        }
    }

    public Task BackupAsync(PostgresSettings settings, PostgresIdentity expected, string dumpPath, CancellationToken ct) =>
        BackupAsync(settings, expected, dumpPath, _ => Task.CompletedTask, ct);

    public async Task BackupAsync(PostgresSettings settings, PostgresIdentity expected, string dumpPath, Func<CancellationToken, Task> captureFiles, CancellationToken ct) {
        RequireManagedCheckpoint(settings);
        await RequireCheckpointIdentityAsync(settings, expected, ct);
        await using var admin = await OpenExclusiveInventoryAsync(settings, ct);
        var checkpoint = new PostgresCheckpoint(files, tools, settings, expected);
        await checkpoint.BackupAsync(admin, dumpPath, captureFiles, ct);
    }

    public Task RestoreAsync(PostgresSettings settings, PostgresIdentity expected, string dumpPath, CancellationToken ct) =>
        RestoreAsync(settings, expected, dumpPath, _ => Task.CompletedTask, ct);

    public async Task RestoreAsync(PostgresSettings settings, PostgresIdentity expected, string dumpPath, Func<CancellationToken, Task> commitFiles, CancellationToken ct) {
        RequireManagedCheckpoint(settings);
        await RequireCheckpointIdentityAsync(settings, expected, ct);
        await using var admin = await OpenExclusiveInventoryAsync(settings, ct);
        var checkpoint = new PostgresCheckpoint(files, tools, settings, expected);
        await checkpoint.RestoreAsync(admin, dumpPath, commitFiles, ct);
        await admin.CloseAsync();
        await RequireIdentityAsync(settings, expected, ct);
    }

    private static void RequireManagedCheckpoint(PostgresSettings settings) {
        if (settings.Backend == PostgresBackend.External) {
            throw new InvalidOperationException("The external database owner must coordinate its backup and restore. The installer cannot fence other clients or replace server-owned data.");
        }
    }

    public async Task PurgeAsync(PostgresSettings settings, PostgresIdentity expected, CancellationToken ct) {
        if (settings.Backend != expected.Backend || files.IsLegacy) {
            throw new InvalidOperationException("Purging requires an installer-owned database registration.");
        }
        if (settings.Backend == PostgresBackend.External) {
            return;
        }
        string ownerPath = PostgresFiles.CheckedPath(Path.Combine(files.DatabaseDirectory, "installation-owner.json"));
        if (!File.ReadAllBytes(ownerPath).SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(new { files.InstanceId, settings.Backend, settings.Port }))) {
            throw new InvalidOperationException("The retained database directory belongs to a different installation.");
        }
        byte[] ticket = JsonSerializer.SerializeToUtf8Bytes(expected);
        string verified = PostgresFiles.CheckedPath(files.PurgeIntent + ".verified");
        if (!File.Exists(PostgresFiles.CheckedPath(files.PurgeIntent))) {
            if (await IsRunningAsync(settings, expected, ct)) {
                throw new InvalidOperationException("Stop the registered PostgreSQL instance before purging.");
            }
            PostgresFiles.WriteOnce(files.PurgeIntent, ProtectedData.Protect(ticket, files.InstanceId.ToByteArray(), DataProtectionScope.CurrentUser));
        }
        var proof = ProtectedData.Unprotect(await File.ReadAllBytesAsync(PostgresFiles.CheckedPath(files.PurgeIntent), ct),
            files.InstanceId.ToByteArray(), DataProtectionScope.CurrentUser);
        if (!proof.SequenceEqual(ticket)) {
            throw new InvalidDataException("The pending purge belongs to another database.");
        }
        if (!File.Exists(verified)) {
            try {
                await StartAsync(settings, expected, ct);
                await using var exclusive = await OpenExclusiveInventoryAsync(settings, ct);
                await PostgresCheckpoint.CheckSupportedObjectsAsync(exclusive, ct);
            } finally {
                await tools.ManagedAsync(settings, PostgresTools.Operation.Stop, expected.ResourceIdentity, false, CancellationToken.None);
            }
            PostgresFiles.WriteOnce(verified, ProtectedData.Protect(ticket, files.InstanceId.ToByteArray(), DataProtectionScope.CurrentUser));
        }
        if (!ProtectedData.Unprotect(await File.ReadAllBytesAsync(verified, ct), files.InstanceId.ToByteArray(), DataProtectionScope.CurrentUser).SequenceEqual(ticket)) {
            throw new InvalidDataException("The physical purge verification changed.");
        }
        if (settings.Backend == PostgresBackend.Docker) {
            await tools.ManagedAsync(settings, PostgresTools.Operation.PurgeDocker, expected.ResourceIdentity, false, ct);
        } else if (await IsRunningAsync(settings, expected, ct)) {
            throw new InvalidOperationException("The native database was restarted after its purge verification.");
        }
    }

    private sealed record ImportIntent(Guid OperationId, Guid EmptyDataset, Guid SourceDataset, PostgresIdentity Database);

    public async Task ExportPortableAsync(PostgresSettings settings, PostgresIdentity expected, Stream destination,
        Func<CancellationToken, Task> captureFiles, CancellationToken ct) {
        RequireManagedCheckpoint(settings);
        await RequireCheckpointIdentityAsync(settings, expected, ct);
        await using var db = await OpenExclusiveInventoryAsync(settings, ct);
        var checkpoint = new PostgresCheckpoint(files, tools, settings, expected);
        try {
            await checkpoint.WithFenceAsync(db, async () => {
                await captureFiles(ct);
                await PortablePostgresData.ExportAsync(db, await SchemaDumpAsync(settings, expected, ct), destination, ct);
            }, ct);
        } catch {
            // Export never changes source data. Release its own authenticated connection fence so the source can be stopped.
            await checkpoint.ReconcileFenceAsync(db, CancellationToken.None);
            throw;
        }
    }

    public async Task ImportPortableAsync(PostgresSettings settings, PostgresIdentity expected, Stream source,
        Guid operationId, Guid expectedTargetDataset, Guid sourceDataset, CancellationToken ct) {
        RequireManagedCheckpoint(settings);
        if (files.IsLegacy || operationId == Guid.Empty || expectedTargetDataset == Guid.Empty ||
            sourceDataset == Guid.Empty || expectedTargetDataset == sourceDataset) {
            throw new InvalidDataException("Import requires a new installation and distinct, reviewed dataset identities.");
        }
        await RequireCheckpointIdentityAsync(settings, expected, ct);
        await using var db = await OpenExclusiveInventoryAsync(settings, ct);
        var checkpoint = new PostgresCheckpoint(files, tools, settings, expected);
        await checkpoint.WithFenceAsync(db, async () => {
            var observed = await PortablePostgresData.DatasetAsync(db, ct);
            var intent = new ImportIntent(operationId, expectedTargetDataset, sourceDataset, expected);
            var intentPath = PostgresFiles.CheckedPath(files.ImportIntent);
            if (File.Exists(intentPath)) {
                var record = ProtectedData.Unprotect(await File.ReadAllBytesAsync(intentPath, ct), files.InstanceId.ToByteArray(), DataProtectionScope.CurrentUser);
                if (JsonSerializer.Deserialize<ImportIntent>(record) != intent) {
                    throw new InvalidOperationException("This portable import belongs to another operation or database.");
                }
                if (observed == sourceDataset) {
                    return;
                }
            } else if (observed == expectedTargetDataset) {
                var record = ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(intent), files.InstanceId.ToByteArray(), DataProtectionScope.CurrentUser);
                PostgresFiles.WriteOnce(intentPath, record);
            }
            if (observed != expectedTargetDataset) {
                throw new InvalidOperationException("The import target no longer contains its freshly initialized dataset.");
            }
            await PortablePostgresData.ImportAsync(db, await SchemaDumpAsync(settings, expected, ct), source, sourceDataset, ct);
        }, ct);
    }

    private Task<System.Diagnostics.ProcessStartInfo> SchemaDumpAsync(PostgresSettings settings, PostgresIdentity expected, CancellationToken ct) =>
        tools.ClientAsync(settings, "pg_dump", files.GetConnection(settings, admin: true),
            ["--schema-only", "--restrict-key=CanDoItAllSchemaFingerprintV1", "--encoding=UTF8"], expected.ResourceIdentity, ct);

    private async Task RequireCheckpointIdentityAsync(PostgresSettings settings, PostgresIdentity expected, CancellationToken ct) {
        if (!File.Exists(PostgresFiles.CheckedPath(files.FenceFile))) {
            await RequireIdentityAsync(settings, expected, ct);
            return;
        }
        if (await tools.ManagedAsync(settings, PostgresTools.Operation.Inspect, expected.ResourceIdentity, false, ct) != expected.ResourceIdentity) {
            throw new InvalidOperationException("The pending operation belongs to another PostgreSQL resource.");
        }
    }

    private async Task RecoverFenceAsync(PostgresSettings settings, PostgresIdentity expected, CancellationToken ct) {
        if (File.Exists(PostgresFiles.CheckedPath(files.FenceFile))) {
            string physical = await tools.ManagedAsync(settings, PostgresTools.Operation.Inspect, expected.ResourceIdentity, false, ct);
            if (physical != expected.ResourceIdentity) {
                throw new InvalidOperationException("The PostgreSQL resource differs from the operation to recover.");
            }
            await using var admin = await OpenExclusiveInventoryAsync(settings, ct);
            await new PostgresCheckpoint(files, tools, settings, expected).ReconcileFenceAsync(admin, ct);
        }
    }
}
