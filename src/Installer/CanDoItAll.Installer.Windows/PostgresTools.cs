using System.Diagnostics;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Npgsql;

namespace CanDoItAll.Installer.Windows;

[SupportedOSPlatform("windows")]
internal sealed class PostgresTools(PostgresFiles files) {
    private sealed record DockerEndpoint(string Host, string Engine);
    private LegacyScriptSession? original;
    private static string Shell => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe");
    private static string SetupScript => PostgresFiles.CheckedPath(Path.Combine(AppContext.BaseDirectory, "scripts", "Install-CanDoItAllWebAppDatabase.ps1"));

    public async Task<T> WithOriginalLeaseAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken ct) {
        if (!files.IsLegacy) {
            return await operation(ct);
        }
        await using var lease = await LegacyScriptSession.OpenAsync(Shell, SetupScript, files.ManagedRoot, ct);
        original = lease;
        try {
            return await operation(lease.Token);
        } finally {
            original = null;
        }
    }

    internal enum Operation {
        Setup,
        Inspect,
        Status,
        Start,
        Stop,
        Repair,
        PurgeDocker
    }

    private static ProcessStartInfo Command(string executable, IEnumerable<string> arguments) {
        var info = new ProcessStartInfo(executable) {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (string argument in arguments) {
            info.ArgumentList.Add(argument);
        }
        return info;
    }

    private static async Task<string> OutputAsync(ProcessStartInfo command, CancellationToken ct) {
        using var output = new MemoryStream();
        await RunAsync(command, null, output, ct);
        return Encoding.UTF8.GetString(output.ToArray()).Trim();
    }

    internal static Task RunAsync(ProcessStartInfo info, Stream? input, Stream output, CancellationToken ct) =>
        RunWithWriterAsync(info, input is null ? null : destination => input.CopyToAsync(destination, ct), output, ct);

    internal static async Task RunWithWriterAsync(ProcessStartInfo info, Func<Stream, Task>? writer, Stream output, CancellationToken ct) {
        info.RedirectStandardInput = writer is not null;
        using var process = Process.Start(info) ?? throw new InvalidOperationException("The PostgreSQL maintenance process could not start.");
        using var cancellation = ct.Register(() => {
            try {
                if (!process.HasExited) {
                    process.Kill(entireProcessTree: true);
                }
            } catch (InvalidOperationException) {
            }
        });
        Task stdout = process.StandardOutput.BaseStream.CopyToAsync(output, ct);
        Task stderr = process.StandardError.BaseStream.CopyToAsync(Stream.Null, ct);
        try {
            if (writer is not null) {
                try {
                    await writer(process.StandardInput.BaseStream);
                } finally {
                    process.StandardInput.Close();
                }
            }
            await Task.WhenAll(stdout, stderr, process.WaitForExitAsync(ct));
        } finally {
            if (!process.HasExited) {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync(CancellationToken.None);
            }
        }
        if (process.ExitCode != 0) {
            throw new InvalidOperationException($"{Path.GetFileName(info.FileName)} exited with code {process.ExitCode}. Check the selected PostgreSQL resource, credentials and server availability.");
        }
    }

    private async Task<DockerEndpoint> GetDockerAsync(bool register, CancellationToken ct) {
        DockerEndpoint endpoint;
        if (File.Exists(PostgresFiles.CheckedPath(files.DockerEndpointFile))) {
            endpoint = JsonSerializer.Deserialize<DockerEndpoint>(await File.ReadAllBytesAsync(files.DockerEndpointFile, ct))
                ?? throw new InvalidDataException("The registered Docker endpoint is invalid.");
        } else {
            if (!register) {
                throw new InvalidOperationException("The installation has no registered Docker engine.");
            }
            string? selectedHost = Environment.GetEnvironmentVariable("DOCKER_HOST");
            if (string.IsNullOrWhiteSpace(selectedHost) || !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("DOCKER_CONTEXT"))) {
                selectedHost = await OutputAsync(Command("docker.exe", ["context", "inspect", "--format", "{{.Endpoints.docker.Host}}"]), ct);
            }
            endpoint = new(selectedHost, "");
        }
        if (!endpoint.Host.StartsWith("npipe:////./pipe/", StringComparison.OrdinalIgnoreCase)) {
            throw new InvalidOperationException("Managed Docker requires a local Windows named-pipe connection to a Linux engine.");
        }
        ProcessStartInfo probe = DockerCommand(endpoint.Host, ["info", "--format", "{{.OSType}}/{{.ID}}"]);
        string observed = await OutputAsync(probe, ct);
        if (!observed.StartsWith("linux/", StringComparison.Ordinal) || !Guid.TryParse(observed[6..], out _)) {
            throw new InvalidOperationException("The selected Docker daemon did not return a Linux engine identity.");
        }
        if (endpoint.Engine.Length == 0 && register) {
            endpoint = endpoint with { Engine = observed };
            PostgresFiles.WriteOnce(files.DockerEndpointFile, JsonSerializer.SerializeToUtf8Bytes(endpoint));
        } else if (endpoint.Engine != observed) {
            throw new InvalidOperationException("The selected Docker daemon differs from the registered engine.");
        }
        return endpoint;
    }

    private static void UseDockerEndpoint(ProcessStartInfo info, string host) {
        info.Environment.Remove("DOCKER_CONTEXT");
        info.Environment["DOCKER_HOST"] = host;
    }

    private static ProcessStartInfo DockerCommand(string host, IEnumerable<string> arguments) {
        var info = Command("docker.exe", arguments);
        UseDockerEndpoint(info, host);
        return info;
    }

    public async Task<string> ManagedAsync(PostgresSettings settings, Operation operation, string? expected, bool registerDocker, CancellationToken ct) {
        string script = SetupScript;
        using var expectedScript = typeof(PostgresTools).Assembly.GetManifestResourceStream("CanDoItAll.Database.Setup.ps1")
            ?? throw new InvalidDataException("The installed recovery assembly has no database script trust anchor.");
        await using var onDisk = File.Open(script, FileMode.Open, FileAccess.Read, FileShare.Read);
        byte[] trustedHash = await SHA256.HashDataAsync(expectedScript, ct);
        byte[] actualHash = await SHA256.HashDataAsync(onDisk, ct);
        if (!CryptographicOperations.FixedTimeEquals(trustedHash, actualHash)) {
            throw new InvalidDataException("The database script differs from the version distributed with this recovery executable.");
        }
        string engine = settings.Backend switch {
            PostgresBackend.Native => "Native",
            PostgresBackend.Docker => "Docker",
            _ => throw new InvalidOperationException("External PostgreSQL is not an installer-managed server.")
        };
        List<string> args = ["-NoLogo", "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", script, "-InstallRoot", files.ManagedRoot,
            "-EngineChoice", engine, "-Operation", operation.ToString(), "-Port", settings.Port.ToString(System.Globalization.CultureInfo.InvariantCulture)];
        if (!files.IsLegacy) {
            args.AddRange(["-InstanceId", files.InstanceId.ToString("D")]);
        }
        if (!string.IsNullOrWhiteSpace(expected)) {
            args.AddRange(["-ExpectedResource", expected]);
        }
        var command = Command(Shell, args);
        command.Environment.Remove("PSModulePath");
        if (settings.Backend == PostgresBackend.Docker) {
            var endpoint = await GetDockerAsync(registerDocker, ct);
            UseDockerEndpoint(command, endpoint.Host);
        }
        try {
            if (original is not null) {
                return await original.ExecuteAsync(engine, operation, settings.Port, expected,
                    settings.Backend == PostgresBackend.Docker ? command.Environment["DOCKER_HOST"] : null, ct);
            }
            return await OutputAsync(command, ct);
        } catch (InvalidOperationException ex) {
            throw new InvalidOperationException($"PostgreSQL {operation} failed for {engine} at {files.ManagedRoot}. {ex.Message}");
        }
    }

    public async Task<ProcessStartInfo> ClientAsync(PostgresSettings settings, string program, NpgsqlConnectionStringBuilder connection,
        IReadOnlyList<string> options, string resourceIdentity, CancellationToken ct, bool connect = true) {
        List<string> args = [.. options];
        if (connect) {
            args.AddRange(["--no-password", "--host", connection.Host!, "--port",
                (settings.Backend == PostgresBackend.Docker ? 5432 : connection.Port).ToString(System.Globalization.CultureInfo.InvariantCulture),
                "--username", connection.Username!, "--dbname", connection.Database!]);
        }
        ProcessStartInfo info;
        if (settings.Backend == PostgresBackend.Docker) {
            var endpoint = await GetDockerAsync(false, ct);
            string[] identity = resourceIdentity.Split('/');
            if (identity.Length != 4 || identity[1].Length != 64 || !identity[1].All(char.IsAsciiHexDigit)) {
                throw new InvalidDataException("The registered PostgreSQL container ID is invalid.");
            }
            info = DockerCommand(endpoint.Host, ["exec", "-i", "--env", "PGPASSWORD", "--env", "PGAPPNAME", identity[1], program, .. args]);
        } else {
            info = Command(PostgresFiles.CheckedPath(Path.Combine(files.BinDirectory, program + ".exe")), args);
        }
        if (connect) {
            info.Environment["PGPASSWORD"] = connection.Password;
        } else {
            info.Environment.Remove("PGPASSWORD");
        }
        info.Environment["PGAPPNAME"] = $"CanDoItAll maintenance {files.InstanceId:N}";
        return info;
    }
}
