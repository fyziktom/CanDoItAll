using System.Diagnostics;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CanDoItAll.Installer.Windows;
using Npgsql;
using Xunit;

namespace CanDoItAll.Installer.Database.Tests;

[SupportedOSPlatform("windows")]
public sealed class PostgresMajorMigrationTests {
    [WindowsDatabaseFact("migration")]
    public async Task StagesFencedNative16In18AndReplaysTheValidatedReceipt() {
        string bin = Environment.GetEnvironmentVariable("CANDOITALL_INSTALLER_PG16_TEST_BIN")
            ?? throw new InvalidOperationException("Select the PostgreSQL 16 fixture bin directory.");
        using var source = new WindowsPostgresTests.TestTree();
        using var target = new WindowsPostgresTests.TestTree();
        int sourcePort = WindowsPostgresTests.FreePort();
        int targetPort = WindowsPostgresTests.FreePort();
        Assert.NotEqual(sourcePort, targetPort);
        var operation = Guid.NewGuid();
        source.Record(operation, new(PostgresBackend.Native, sourcePort));
        target.Record(operation, new(PostgresBackend.Native, targetPort));
        string dbRoot = Directory.CreateDirectory(Path.Combine(source.Root, "runtime", "database")).FullName;
        string data = Directory.CreateDirectory(Path.Combine(dbRoot, "native", "data")).FullName;
        string secrets = Directory.CreateDirectory(Path.Combine(dbRoot, "secrets")).FullName;
        string appPassword = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
        string adminPassword = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
        void Protect(string name, string password) {
            byte[] clear = Encoding.Unicode.GetBytes(password);
            try {
                File.WriteAllText(Path.Combine(secrets, name), Convert.ToHexString(ProtectedData.Protect(clear, null, DataProtectionScope.CurrentUser)));
            } finally {
                CryptographicOperations.ZeroMemory(clear);
            }
        }
        Protect("app-password.dpapi", appPassword);
        Protect("admin-password.dpapi", adminPassword);
        string pwFile = Path.Combine(secrets, "init.txt");
        File.WriteAllText(pwFile, adminPassword + "\n");
        try {
            await ToolAsync(Path.Combine(bin, "initdb.exe"), "-D", data, "-U", "candoitall_admin", "--pwfile=" + pwFile,
                "--auth-host=scram-sha-256", "--auth-local=scram-sha-256", "--encoding=UTF8");
        } finally {
            File.Delete(pwFile);
        }
        string control = Path.Combine(bin, "pg_ctl.exe");
        bool started = false;
        var settings = new PostgresSettings(PostgresBackend.Native, targetPort);
        var candidate = new WindowsPostgres(target.Root, operation);
        PostgresIdentity? staged = null;
        try {
            await ToolAsync(control, "start", "-D", data, "-l", Path.Combine(dbRoot, "server.log"), "-o",
                $"-p {sourcePort} -h 127.0.0.1", "-w", "-t", "90");
            started = true;
            var admin = new NpgsqlConnectionStringBuilder {
                Host = "127.0.0.1", Port = sourcePort, Database = "postgres", Username = "candoitall_admin", Password = adminPassword,
                SslMode = SslMode.Disable, Pooling = false
            };
            async Task<object?> SqlAsync(string sql, NpgsqlConnectionStringBuilder config) {
                await using var db = new NpgsqlConnection(config.ConnectionString);
                await db.OpenAsync();
                await using var cmd = new NpgsqlCommand(sql, db);
                return await cmd.ExecuteScalarAsync();
            }
            await SqlAsync($"CREATE ROLE candoitall_app LOGIN PASSWORD '{appPassword}'", admin);
            await SqlAsync("CREATE DATABASE candoitall OWNER candoitall_app", admin);
            admin.Database = "candoitall";
            await SqlAsync("SET ROLE candoitall_app; CREATE EXTENSION pg_trgm; CREATE TABLE upgrade_probe(id serial PRIMARY KEY,payload text); INSERT INTO upgrade_probe(payload) VALUES ('original')", admin);
            var manifest = new { schemaVersion = 1, engine = "native", host = "127.0.0.1", port = sourcePort, databaseName = "candoitall",
                appUsername = "candoitall_app", appPasswordFile = @"secrets\app-password.dpapi",
                native = new { binPath = @"native\pgsql\bin", dataPath = @"native\data", logPath = @"native\logs\postgresql.log" } };
            await File.WriteAllTextAsync(Path.Combine(dbRoot, "database-manifest.json"), JsonSerializer.Serialize(manifest));
            if (Environment.GetEnvironmentVariable("CANDOITALL_INSTALLER_POSTGRES_ARCHIVE") is { Length: > 0 } package) {
                string cache = Directory.CreateDirectory(Path.Combine(target.Root, "runtime", "database", "downloads")).FullName;
                File.Copy(package, Path.Combine(cache, "postgresql-18.6-4-windows-x64-binaries.zip"));
            }
            var request = new PostgresMigrationRequest(1, operation, source.Root, target.Root, targetPort, true);
            async Task<PostgresMigrationResult> RunAsync() {
                using var input = new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(request, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
                return await WindowsPostgresMigration.RunAsync(input, CancellationToken.None);
            }
            await Assert.ThrowsAsync<InvalidOperationException>(RunAsync);
            await SqlAsync("ALTER DATABASE candoitall CONNECTION LIMIT 0", admin);
            var result = await RunAsync();
            staged = result.Target;
            Assert.Equal(16, result.Source.MajorVersion);
            Assert.Equal(18, staged.MajorVersion);
            Assert.NotEqual(result.Source.SystemIdentifier, staged.SystemIdentifier);
            Assert.Equal(result, await RunAsync());
            Assert.Equal(0, await SqlAsync("SELECT datconnlimit FROM pg_database WHERE datname=current_database()", admin));
            await candidate.StartAsync(settings, staged, default);
            var restored = new NpgsqlConnectionStringBuilder(candidate.GetProductEnvironment(settings)["Database__ConnectionString"]) { Pooling = false };
            Assert.Equal("original", await SqlAsync("SELECT payload FROM upgrade_probe WHERE id=1", restored));
            Assert.Equal("candoitall_app", await SqlAsync("SELECT pg_get_userbyid(extowner) FROM pg_extension WHERE extname='pg_trgm' AND extversion='1.6'", restored));
            Assert.Equal(2, await SqlAsync("INSERT INTO upgrade_probe(payload) VALUES ('target only') RETURNING id", restored));
            Assert.Equal(1L, await SqlAsync("SELECT count(*) FROM upgrade_probe", admin));
        } finally {
            if (staged is not null) {
                await candidate.StopAsync(settings, staged, default);
            } else {
                string stagedData = Path.Combine(target.Root, "runtime", "database", "native", "data");
                if (File.Exists(Path.Combine(stagedData, "postmaster.pid"))) {
                    await ToolAsync(Path.Combine(target.Root, "runtime", "database", "native", "pgsql", "bin", "pg_ctl.exe"),
                        "stop", "-D", stagedData, "-w", "-m", "fast");
                }
            }
            if (started) {
                await ToolAsync(control, "stop", "-D", data, "-m", "fast", "-w");
            }
        }
    }

    private static async Task ToolAsync(string path, params string[] arguments) {
        bool startsServer = arguments[0] == "start";
        var command = new ProcessStartInfo(path) { UseShellExecute = startsServer, WindowStyle = ProcessWindowStyle.Hidden,
            CreateNoWindow = !startsServer, RedirectStandardOutput = !startsServer, RedirectStandardError = !startsServer };
        foreach (string argument in arguments) {
            command.ArgumentList.Add(argument);
        }
        using var process = Process.Start(command)!;
        if (startsServer) {
            await process.WaitForExitAsync();
        } else {
            await Task.WhenAll(process.StandardOutput.BaseStream.CopyToAsync(Stream.Null), process.StandardError.BaseStream.CopyToAsync(Stream.Null), process.WaitForExitAsync());
        }
        Assert.Equal(0, process.ExitCode);
    }
}
