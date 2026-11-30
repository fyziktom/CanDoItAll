using System.Globalization;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Npgsql;

namespace CanDoItAll.Installer.Windows;

[SupportedOSPlatform("windows")]
internal sealed class PostgresCheckpoint(PostgresFiles files, PostgresTools tools, PostgresSettings settings, PostgresIdentity expected) {
    private sealed record Fence(PostgresIdentity Database, int OriginalLimit);
    private const long MaintenanceLock = 0x434449415047434B;

    public async Task BackupAsync(NpgsqlConnection admin, string path, Func<CancellationToken, Task> captureFiles, CancellationToken ct) {
        await CheckSupportedObjectsAsync(admin, ct);
        await WithFenceAsync(admin, async () => {
            await captureFiles(ct);
            var credentials = files.GetConnection(settings, admin: true);
            var dump = await tools.ClientAsync(settings, "pg_dump", credentials, ["--format=custom"], expected.ResourceIdentity, ct);
            var verify = await tools.ClientAsync(settings, "pg_restore", credentials, ["--file=-", "--exit-on-error"], expected.ResourceIdentity, ct, connect: false);
            await PostgresArchive.WriteAsync(path, files.InstanceId, expected,
                destination => PostgresTools.RunAsync(dump, null, destination, ct),
                source => PostgresTools.RunAsync(verify, source, Stream.Null, ct), ct, await ReadTrigramOwnerAsync(admin, ct));
        }, ct);
    }

    public async Task RestoreAsync(NpgsqlConnection admin, string path, Func<CancellationToken, Task> commitFiles,
        CancellationToken ct, PostgresIdentity? sourceDatabase = null) {
        await CheckSupportedObjectsAsync(admin, ct);
        await PostgresArchive.ReadAsync(path, files.InstanceId, sourceDatabase ?? expected, async (source, trigramOwner) => {
            await WithFenceAsync(admin, async () => {
                var credentials = files.GetConnection(settings, admin: true);
                var decode = await tools.ClientAsync(settings, "pg_restore", credentials,
                    ["--file=-", "--exit-on-error"], expected.ResourceIdentity, ct, connect: false);
                var apply = await tools.ClientAsync(settings, "psql", credentials,
                    ["--no-psqlrc", "--set", "ON_ERROR_STOP=1"], expected.ResourceIdentity, ct);
                await PostgresTools.RunWithWriterAsync(apply, async sql => {
                    const string begin = """
                        BEGIN;
                        DROP SCHEMA public CASCADE;
                        CREATE SCHEMA public AUTHORIZATION pg_database_owner;
                        SELECT pg_catalog.lo_unlink(oid) FROM pg_catalog.pg_largeobject_metadata;

                        """;
                    await sql.WriteAsync(Encoding.UTF8.GetBytes(begin), ct);
                    // pg_dump does not record extension ownership. Recreate the product extension under its original role.
                    if (trigramOwner is not null) {
                        using var names = new NpgsqlCommandBuilder();
                        string role = names.QuoteIdentifier(trigramOwner);
                        await sql.WriteAsync(Encoding.UTF8.GetBytes($"SET LOCAL ROLE {role};\nCREATE EXTENSION pg_trgm WITH SCHEMA public VERSION '1.6';\nRESET ROLE;\n"), ct);
                    }
                    await PostgresTools.RunAsync(decode, source, sql, ct);
                    await sql.WriteAsync("\nCOMMIT;\n"u8.ToArray(), ct);
                }, Stream.Null, ct);
                await commitFiles(ct);
            }, ct);
        }, ct);
    }

    internal static async Task<string?> ReadTrigramOwnerAsync(NpgsqlConnection admin, CancellationToken ct) {
        await using var command = new NpgsqlCommand("SELECT pg_get_userbyid(extowner) FROM pg_extension WHERE extname='pg_trgm'", admin);
        return (string?)await command.ExecuteScalarAsync(ct);
    }

    internal static async Task CheckSupportedObjectsAsync(NpgsqlConnection admin, CancellationToken ct) {
        const string query = """
            SELECT EXISTS(SELECT FROM pg_namespace WHERE nspname NOT IN ('public','information_schema') AND left(nspname,3) <> 'pg_')
                OR NOT EXISTS(SELECT FROM pg_namespace WHERE nspname='public')
                OR EXISTS(SELECT FROM pg_extension WHERE extname <> 'plpgsql' AND
                    NOT (extname='pg_trgm' AND extversion='1.6' AND extnamespace='public'::regnamespace))
                OR EXISTS(SELECT FROM pg_event_trigger) OR EXISTS(SELECT FROM pg_publication)
                OR EXISTS(SELECT FROM pg_foreign_server) OR EXISTS(SELECT FROM pg_subscription)
                OR EXISTS(SELECT FROM pg_foreign_data_wrapper)
                OR EXISTS(SELECT FROM pg_language WHERE lanname NOT IN ('c','internal','sql','plpgsql'))
                OR EXISTS(SELECT FROM pg_default_acl WHERE defaclnamespace=0)
                OR EXISTS(SELECT FROM pg_db_role_setting WHERE setdatabase=(SELECT oid FROM pg_database WHERE datname=current_database()))
                OR EXISTS(SELECT FROM pg_database WHERE datname=current_database() AND datacl IS NOT NULL)
            """;
        await using var check = new NpgsqlCommand(query, admin);
        if (await check.ExecuteScalarAsync(ct) is not false) {
            throw new InvalidOperationException("This PostgreSQL database contains additional schemas, server integrations or database-wide settings. It requires an operator-managed checkpoint.");
        }
    }

    public async Task ReconcileFenceAsync(NpgsqlConnection admin, CancellationToken ct) {
        if (!File.Exists(PostgresFiles.CheckedPath(files.FenceFile))) {
            return;
        }
        await ReadLimitAndLockAsync(admin, ct);
        var fence = await ReadFenceAsync(ct);
        await RestoreLimitAsync(admin, fence, ct);
    }

    internal async Task VerifyFenceAsync(NpgsqlConnection admin, CancellationToken ct) {
        int limit = await ReadLimitAndLockAsync(admin, ct);
        var fence = await ReadFenceAsync(ct);
        if (limit != 0 && limit != fence.OriginalLimit) {
            throw new InvalidOperationException("The pending database admission boundary changed independently.");
        }
    }

    internal async Task WithFenceAsync(NpgsqlConnection admin, Func<Task> action, CancellationToken ct) {
        int limit = await ReadLimitAndLockAsync(admin, ct);
        Fence fence;
        if (File.Exists(PostgresFiles.CheckedPath(files.FenceFile))) {
            fence = await ReadFenceAsync(ct);
            if (limit != 0 && limit != fence.OriginalLimit) {
                throw new InvalidOperationException("The database connection limit was changed independently.");
            }
        } else {
            if (limit == 0) {
                throw new InvalidOperationException("The selected database already disallows application connections.");
            }
            fence = new(expected, limit);
            byte[] ticket = ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(fence), files.InstanceId.ToByteArray(), DataProtectionScope.CurrentUser);
            PostgresFiles.WriteOnce(files.FenceFile, ticket);
        }
        await SetLimitAsync(admin, 0, ct);
        await using var check = new NpgsqlCommand("SELECT EXISTS(SELECT FROM pg_stat_activity WHERE backend_type='client backend' AND pid <> pg_backend_pid())", admin);
        if (await check.ExecuteScalarAsync(ct) is not false) {
            throw new InvalidOperationException("Another PostgreSQL client connected before the maintenance boundary.");
        }
        await action();
        await RestoreLimitAsync(admin, fence, CancellationToken.None);
    }

    private async Task<Fence> ReadFenceAsync(CancellationToken ct) {
        byte[] protectedFence = await File.ReadAllBytesAsync(files.FenceFile, ct);
        byte[] clear = ProtectedData.Unprotect(protectedFence, files.InstanceId.ToByteArray(), DataProtectionScope.CurrentUser);
        var fence = JsonSerializer.Deserialize<Fence>(clear);
        return fence?.Database == expected ? fence : throw new InvalidOperationException("The pending maintenance fence belongs to a different database.");
    }

    private async Task<int> ReadLimitAndLockAsync(NpgsqlConnection admin, CancellationToken ct) {
        const string query = """
            SELECT d.oid, s.system_identifier::text, d.datconnlimit, pg_try_advisory_lock($1)
            FROM pg_database d CROSS JOIN pg_catalog.pg_control_system() s WHERE d.datname=current_database()
            """;
        await using var queryIdentity = new NpgsqlCommand(query, admin);
        queryIdentity.Parameters.AddWithValue(MaintenanceLock);
        await using var reader = await queryIdentity.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct) || reader.GetFieldValue<uint>(0) != expected.DatabaseOid
            || reader.GetString(1) != expected.SystemIdentifier || !reader.GetBoolean(3)) {
            throw new InvalidOperationException("The reviewed database is unavailable, differs in identity, or has another maintenance owner.");
        }
        return reader.GetInt32(2);
    }

    private async Task RestoreLimitAsync(NpgsqlConnection admin, Fence fence, CancellationToken ct) {
        int limit = await ReadLimitAndLockAsync(admin, ct);
        if (limit == 0) {
            await SetLimitAsync(admin, fence.OriginalLimit, ct);
        } else if (limit != fence.OriginalLimit) {
            throw new InvalidOperationException("Another owner changed the database connection limit during maintenance.");
        }
        File.Delete(PostgresFiles.CheckedPath(files.FenceFile));
    }

    private async Task SetLimitAsync(NpgsqlConnection admin, int limit, CancellationToken ct) {
        using var quoting = new NpgsqlCommandBuilder();
        string db = quoting.QuoteIdentifier(expected.Database);
        await using var command = new NpgsqlCommand($"ALTER DATABASE {db} CONNECTION LIMIT {limit.ToString(CultureInfo.InvariantCulture)}", admin);
        await command.ExecuteNonQueryAsync(ct);
    }
}
