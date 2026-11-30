using System.Net;
using System.Net.Sockets;
using System.Runtime.Versioning;
using System.Text.Json;
using CanDoItAll.Installer.Windows;
using Npgsql;
using Xunit;

namespace CanDoItAll.Installer.Database.Tests;

[SupportedOSPlatform("windows")]
public class WindowsPostgresTests {
    [WindowsDatabaseFact]
    public void ReadsExistingLegacyChoiceWithoutOpeningTheServer() {
        using var tree = new TestTree();
        string db = Directory.CreateDirectory(Path.Combine(tree.Root, "runtime", "database")).FullName;
        File.WriteAllText(Path.Combine(db, "database-manifest.json"), """
            {"schemaVersion":1,"engine":"docker","host":"127.0.0.1","port":57132,"databaseName":"user_db","appUsername":"db_app","appPasswordFile":"secrets\\app-password.dpapi"}
            """);
        Assert.Equal(new(PostgresBackend.Docker, 57132), WindowsPostgres.ReadLegacySettings(tree.Root));
        Assert.Single(Directory.GetFileSystemEntries(db));
    }

    [WindowsDatabaseFact]
    public async Task RefusesUnregisteredStateBeforeDatabaseSetup() {
        using var tree = new TestTree();
        string db = Directory.CreateDirectory(Path.Combine(tree.Root, "runtime", "database")).FullName;
        string marker = Path.Combine(db, "database-engine.pending");
        await File.WriteAllTextAsync(marker, "existing protected state");
        var driver = new WindowsPostgres(tree.Root, Guid.NewGuid());
        await Assert.ThrowsAsync<InvalidOperationException>(() => driver.PrepareAsync(new(PostgresBackend.Native), null, default));
        Assert.Equal("existing protected state", await File.ReadAllTextAsync(marker));
        Assert.Single(Directory.GetFileSystemEntries(db));
    }

    [WindowsDatabaseFact]
    public async Task RejectsUnsafeExternalConnectionOptionsWithoutPersistingCredentials() {
        using var tree = new TestTree();
        var driver = new WindowsPostgres(tree.Root, Guid.NewGuid());
        await Assert.ThrowsAsync<ArgumentException>(() => driver.PrepareAsync(new(PostgresBackend.External),
            "Host=storage.example;Database=workspace;Username=app;Password=synthetic;SSL Mode=Disable", default));
        Assert.Empty(Directory.GetFileSystemEntries(tree.Root));
    }

    [WindowsDatabaseFact]
    public async Task MissingAdoptionManifestDoesNotCreateAReplacement() {
        using var tree = new TestTree();
        var driver = new WindowsPostgres(tree.Root, Guid.NewGuid(), tree.Root);
        await Assert.ThrowsAsync<InvalidOperationException>(() => driver.PrepareAsync(new(PostgresBackend.Native), null, default));
        Assert.Empty(Directory.GetFileSystemEntries(tree.Root));
    }

    [WindowsDatabaseFact("native")]
    public Task NativeCheckpointRoundTrip() => CheckpointRoundTripAsync(PostgresBackend.Native);

    [WindowsDatabaseFact("docker")]
    public Task DockerCheckpointRoundTrip() => CheckpointRoundTripAsync(PostgresBackend.Docker);

    [WindowsDatabaseFact("docker")]
    public async Task PortableRowsPreserveHistoryAndCanResumeBeforeOwnedPurge() {
        using var tree = new TestTree();
        Guid instance = Guid.NewGuid(), source = Guid.NewGuid(), target = Guid.NewGuid(), operation = Guid.NewGuid();
        var settings = new PostgresSettings(PostgresBackend.Docker, FreePort());
        tree.Record(instance, settings);
        var driver = new WindowsPostgres(tree.Root, instance);
        using var budget = new CancellationTokenSource(TimeSpan.FromMinutes(8));
        var ct = budget.Token;
        try {
            var identity = await driver.PrepareAsync(settings, null, ct);
            var configuration = new NpgsqlConnectionStringBuilder(driver.GetProductEnvironment(settings)["Database__ConnectionString"]) { Pooling = false };
            async Task<object?> Sql(string sql) {
                await using var db = new NpgsqlConnection(configuration.ConnectionString);
                await db.OpenAsync(ct);
                await using var command = new NpgsqlCommand(sql, db);
                return await command.ExecuteScalarAsync(ct);
            }
            await Sql($"""
                CREATE TABLE "Infrastructure_DatasetLifecycle"("Id" int PRIMARY KEY,"NamespaceId" uuid NOT NULL,"State" int NOT NULL);
                INSERT INTO "Infrastructure_DatasetLifecycle" VALUES (1,'{source:D}',1);
                CREATE TABLE witness(id serial PRIMARY KEY, parent_id int REFERENCES witness(id), payload text);
                INSERT INTO witness(payload) VALUES ('preserved');
                INSERT INTO witness(parent_id,payload) VALUES (1,'history');
                SELECT lo_from_bytea(33000,'material'::bytea);
                """);
            using var archive = new MemoryStream();
            await driver.ExportPortableAsync(settings, identity, archive, async _ => {
                var blocked = await Assert.ThrowsAsync<PostgresException>(() => Sql("SELECT 1"));
                Assert.Equal(PostgresErrorCodes.TooManyConnections, blocked.SqlState);
            }, ct);
            await Sql($"""UPDATE "Infrastructure_DatasetLifecycle" SET "NamespaceId"='{target:D}'; DELETE FROM witness; SELECT lo_unlink(33000);""");
            var damaged = archive.ToArray();
            damaged[40] ^= 1;
            await Assert.ThrowsAsync<InvalidDataException>(() => driver.ImportPortableAsync(settings, identity, new MemoryStream(damaged), operation, target, source, ct));
            await driver.StopAsync(settings, identity, ct);
            await driver.StartAsync(settings, identity, ct);
            Assert.Equal(target, await Sql("""SELECT "NamespaceId" FROM "Infrastructure_DatasetLifecycle" """));
            archive.Position = 0;
            await driver.ImportPortableAsync(settings, identity, archive, operation, target, source, ct);
            archive.Position = 0;
            await driver.ImportPortableAsync(settings, identity, archive, operation, target, source, ct);
            Assert.Equal("history", await Sql("SELECT payload FROM witness WHERE parent_id=1"));
            Assert.Equal("material", await Sql("SELECT convert_from(lo_get(33000), 'UTF8')"));
            Assert.Equal(3L, await Sql("SELECT nextval('witness_id_seq')"));
            await driver.StopAsync(settings, identity, ct);
            await driver.PurgeAsync(settings, identity, ct);
            await driver.PurgeAsync(settings, identity, ct);
        } finally {
            await tree.RemoveBackendAsync(instance, PostgresBackend.Docker);
        }
    }

    private static async Task CheckpointRoundTripAsync(PostgresBackend backend) {
        using var tree = new TestTree();
        var instance = Guid.NewGuid();
        var settings = new PostgresSettings(backend, FreePort());
        tree.Record(instance, settings);
        if (backend == PostgresBackend.Native && Environment.GetEnvironmentVariable("CANDOITALL_INSTALLER_POSTGRES_ARCHIVE") is { Length: > 0 } cachedArchive) {
            var cache = Directory.CreateDirectory(Path.Combine(tree.Root, "runtime", "database", "downloads"));
            File.Copy(cachedArchive, Path.Combine(cache.FullName, "postgresql-18.6-4-windows-x64-binaries.zip"));
        }
        var driver = new WindowsPostgres(tree.Root, instance);
        using var budget = new CancellationTokenSource(TimeSpan.FromMinutes(15));
        var ct = budget.Token;
        PostgresIdentity? identity = null;
        try {
            identity = await driver.PrepareAsync(settings, null, ct);
            var config = new NpgsqlConnectionStringBuilder(driver.GetProductEnvironment(settings)["Database__ConnectionString"]) { Pooling = false };
            async Task<object?> SqlAsync(string sql) {
                await using var db = new NpgsqlConnection(config.ConnectionString);
                await db.OpenAsync(ct);
                await using var command = new NpgsqlCommand(sql, db);
                return await command.ExecuteScalarAsync(ct);
            }
            await SqlAsync("CREATE EXTENSION pg_trgm; CREATE TABLE recovery_probe(id integer PRIMARY KEY, payload text); INSERT INTO recovery_probe VALUES (1,'retained')");
            string archive = Path.Combine(tree.Root, "checkpoint.bin");
            await SqlAsync("CREATE SCHEMA outside_product");
            await Assert.ThrowsAsync<InvalidOperationException>(() => driver.BackupAsync(settings, identity, archive, ct));
            Assert.False(File.Exists(archive));
            await SqlAsync("DROP SCHEMA outside_product");
            var fileSnapshot = Path.Combine(tree.Root, "captured-file");
            await driver.BackupAsync(settings, identity, archive, async token => {
                var rejected = await Assert.ThrowsAsync<PostgresException>(() => SqlAsync("SELECT 1"));
                Assert.Equal(PostgresErrorCodes.TooManyConnections, rejected.SqlState);
                await File.WriteAllTextAsync(fileSnapshot, "captured", token);
            }, ct);
            Assert.Equal("captured", await File.ReadAllTextAsync(fileSnapshot, ct));
            await SqlAsync("UPDATE recovery_probe SET payload='new version'; CREATE TABLE added_after_checkpoint(id int)");
            string corrupt = Path.Combine(tree.Root, "corrupt.bin");
            File.Copy(archive, corrupt);
            using (var damaged = File.Open(corrupt, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) {
                int old = damaged.ReadByte();
                damaged.Position = 0;
                damaged.WriteByte((byte)(old ^ 1));
            }
            await Assert.ThrowsAsync<InvalidDataException>(() => driver.RestoreAsync(settings, identity, corrupt, ct));
            Assert.Equal("new version", await SqlAsync("SELECT payload FROM recovery_probe WHERE id=1"));
            await Assert.ThrowsAsync<IOException>(() => driver.RestoreAsync(settings, identity, archive,
                _ => throw new IOException("Fixture interrupted during file cutover."), ct));
            var stillFenced = await Assert.ThrowsAsync<PostgresException>(() => SqlAsync("SELECT 1"));
            Assert.Equal(PostgresErrorCodes.TooManyConnections, stillFenced.SqlState);
            await driver.RestoreAsync(settings, identity, archive, token => File.WriteAllTextAsync(fileSnapshot, "restored", token), ct);
            Assert.Equal("restored", await File.ReadAllTextAsync(fileSnapshot, ct));
            await driver.StopAsync(settings, identity, ct);
            await driver.StartAsync(settings, identity, ct);
            await driver.RepairAsync(settings, identity, ct);
            Assert.Equal("retained", await SqlAsync("SELECT payload FROM recovery_probe WHERE id=1"));
            Assert.True((bool?)await SqlAsync("SELECT similarity('retained','retained')=1"));
            Assert.True((bool?)await SqlAsync("SELECT pg_get_userbyid(extowner)=current_user FROM pg_extension WHERE extname='pg_trgm'"));
            Assert.True((bool?)await SqlAsync("SELECT to_regclass('public.added_after_checkpoint') IS NULL"));
            Assert.Equal(identity, await driver.InspectAsync(settings, ct));
            if (backend == PostgresBackend.Native) {
                using var adoptedRoot = new TestTree();
                var adopted = new WindowsPostgres(adoptedRoot.Root, Guid.NewGuid(), tree.Root);
                Assert.Equal(identity, await adopted.PrepareAsync(WindowsPostgres.ReadLegacySettings(tree.Root), null, ct));
                var adminConfig = new NpgsqlConnectionStringBuilder(config.ConnectionString) {
                    Username = "candoitall_admin", Password = FixtureAdminPassword(tree.Root)
                };
                await using (var admin = new NpgsqlConnection(adminConfig.ConnectionString)) {
                    await admin.OpenAsync(ct);
                    await using var grant = new NpgsqlCommand("GRANT EXECUTE ON FUNCTION pg_catalog.pg_control_system() TO candoitall_app", admin);
                    await grant.ExecuteNonQueryAsync(ct);
                }
                using var externalRoot = new TestTree();
                var external = new WindowsPostgres(externalRoot.Root, Guid.NewGuid());
                var externalSettings = new PostgresSettings(PostgresBackend.External, settings.Port, AllowExternalSchemaChanges: true);
                config.Remove("Pooling");
                config.Remove("Timeout");
                config.Remove("Application Name");
                var externalIdentity = await external.PrepareAsync(externalSettings, config.ConnectionString, ct);
                Assert.Equal(identity.SystemIdentifier, externalIdentity.SystemIdentifier);
                Assert.Equal(identity.DatabaseOid, externalIdentity.DatabaseOid);
                Assert.Equal(config.SslMode.ToString(), externalIdentity.ResourceIdentity);
                Assert.Equal(externalIdentity, await external.PrepareAsync(externalSettings, null, ct));
                await Assert.ThrowsAsync<InvalidOperationException>(() => external.RestoreAsync(externalSettings, externalIdentity, archive, ct));
                await external.StopAsync(externalSettings, externalIdentity, ct);
                Assert.Equal("retained", await SqlAsync("SELECT payload FROM recovery_probe WHERE id=1"));
                NpgsqlConnection.ClearAllPools();
            }
        } finally {
            if (identity is not null) {
                await driver.StopAsync(settings, identity, CancellationToken.None);
            }
            await tree.RemoveBackendAsync(instance, backend);
        }
    }

    internal static string FixtureAdminPassword(string root) {
        string protectedFile = Path.Combine(root, "runtime", "database", "secrets", "admin-password.dpapi");
        byte[] clear = System.Security.Cryptography.ProtectedData.Unprotect(Convert.FromHexString(File.ReadAllText(protectedFile).Trim()), null,
            System.Security.Cryptography.DataProtectionScope.CurrentUser);
        try {
            return System.Text.Encoding.Unicode.GetString(clear);
        } finally {
            System.Security.Cryptography.CryptographicOperations.ZeroMemory(clear);
        }
    }

    internal static int FreePort() {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    internal sealed class TestTree : IDisposable {
        private readonly string id = Guid.NewGuid().ToString("N");
        public string Root { get; }
        private readonly string inventory;

        public TestTree() {
            Root = Path.Combine(Path.GetTempPath(), "cdi-" + id[..12]);
            inventory = Root + ".owner.json";
            File.WriteAllText(inventory, JsonSerializer.Serialize(new { Root }));
            Directory.CreateDirectory(Root);
        }

        public void Record(Guid instance, PostgresSettings settings) =>
            File.WriteAllText(inventory, JsonSerializer.Serialize(new { Root, InstanceId = instance, settings }));

        public async Task RemoveBackendAsync(Guid instance, PostgresBackend backend) {
            if (backend == PostgresBackend.Docker) {
                string name = $"candoitall-{instance:N}-db";
                string owner = $"{System.Security.Principal.WindowsIdentity.GetCurrent().User!.Value}/{instance:N}";
                string containers = await DockerAsync("ps", "-aq", "--filter", $"label=com.candoitall.owner={owner}");
                foreach (string id in containers.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)) {
                    Assert.All(id, c => Assert.True(char.IsAsciiHexDigit(c)));
                    await DockerAsync("rm", "-f", id);
                }
                string volume = await DockerAsync("volume", "ls", "-q", "--filter", $"label=com.candoitall.owner={owner}");
                if (volume.Length != 0) {
                    Assert.Equal(name + "-data", volume);
                    await DockerAsync("volume", "rm", volume);
                }
                Assert.Empty(await DockerAsync("ps", "-aq", "--filter", $"label=com.candoitall.owner={owner}"));
                Assert.Empty(await DockerAsync("volume", "ls", "-q", "--filter", $"label=com.candoitall.owner={owner}"));
            }
        }

        private static async Task<string> DockerAsync(params string[] args) {
            var start = new System.Diagnostics.ProcessStartInfo("docker.exe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
            foreach (string arg in args) {
                start.ArgumentList.Add(arg);
            }
            using var docker = System.Diagnostics.Process.Start(start)!;
            string output = await docker.StandardOutput.ReadToEndAsync();
            await docker.WaitForExitAsync();
            Assert.Equal(0, docker.ExitCode);
            return output.Trim();
        }

        public void Dispose() {
            Assert.Equal(Path.GetFullPath(Path.Combine(Path.GetTempPath(), "cdi-" + id[..12])), Path.GetFullPath(Root));
            Assert.False(File.Exists(Path.Combine(Root, "runtime", "database", "native", "data", "postmaster.pid")),
                $"A fixture postmaster is still running. Ownership is recorded in {inventory}.");
            var pending = new Stack<DirectoryInfo>();
            pending.Push(new(Root));
            while (pending.TryPop(out var directory)) {
                foreach (var entry in directory.EnumerateFileSystemInfos()) {
                    Assert.False(entry.Attributes.HasFlag(FileAttributes.ReparsePoint));
                    if (entry is DirectoryInfo child) {
                        pending.Push(child);
                    }
                }
            }
            Directory.Delete(Root, recursive: true);
            File.Delete(inventory);
        }
    }
}

internal sealed class WindowsDatabaseFactAttribute : FactAttribute {
    public WindowsDatabaseFactAttribute(string? backend = null) {
        if (!OperatingSystem.IsWindows()) {
            Skip = "This PostgreSQL adapter uses Windows user protection and process controls.";
        } else if (backend is not null && Environment.GetEnvironmentVariable("CANDOITALL_INSTALLER_DATABASE_TEST") != backend) {
            Skip = $"Select the isolated {backend} installer fixture explicitly.";
        }
    }
}
