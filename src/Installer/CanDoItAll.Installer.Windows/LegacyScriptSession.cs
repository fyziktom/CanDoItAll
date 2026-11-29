using System.Diagnostics;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;

namespace CanDoItAll.Installer.Windows;

[SupportedOSPlatform("windows")]
internal sealed class LegacyScriptSession : IAsyncDisposable {
    // Windows mutex ownership is thread-affine. Run each verified legacy script on the same
    // synchronous PowerShell thread that acquired the original launcher's mutex.
    private const string Worker = """
        $ErrorActionPreference = 'Stop'
        $ProgressPreference = 'SilentlyContinue'
        [Console]::InputEncoding = [Text.UTF8Encoding]::new($false)
        [Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
        $gate = [Threading.Mutex]::new($false, 'Global\CanDoItAll.WebApp.Install.v1')
        $held = $false
        try {
            try { $held = $gate.WaitOne(0) }
            catch [Threading.AbandonedMutexException] { $held = $true }
            if (!$held) { [Console]::WriteLine('busy'); return }
            [Console]::WriteLine('ready')
            while ($null -ne ($line = [Console]::ReadLine())) {
                try {
                    $call = ConvertFrom-Json -InputObject $line
                    $parameters = @{
                        InstallRoot = $env:CANDOITALL_LEGACY_ROOT
                        Operation = $call.Operation
                        Port = $call.Port
                        EngineChoice = $call.Engine
                        ExpectedResource = $call.Expected
                    }
                    if ($call.Endpoint) {
                        $env:DOCKER_CONTEXT = $null
                        $env:DOCKER_HOST = $call.Endpoint
                    }
                    $result = @(& $env:CANDOITALL_LEGACY_DB_SCRIPT @parameters 3>$null 4>$null 5>$null 6>$null)
                    $value = if ($call.Operation -in 'Inspect','Status') { [string]($result | Select-Object -Last 1) } else { '' }
                    [Console]::WriteLine((ConvertTo-Json -InputObject @{ Succeeded = $true; Value = $value } -Compress))
                } catch {
                    [Console]::WriteLine('{"Succeeded":false,"Value":""}')
                }
            }
        } finally {
            if ($held) { $gate.ReleaseMutex() }
            $gate.Dispose()
        }
        """;
    private static readonly Encoding WireEncoding = new UTF8Encoding(false);
    private sealed record Reply(bool Succeeded, string Value);
    private readonly Process worker;
    private readonly Task errors;
    private readonly CancellationTokenSource lifetime;
    internal CancellationToken Token => lifetime.Token;

    private LegacyScriptSession(Process process, CancellationToken ct) {
        worker = process;
        lifetime = CancellationTokenSource.CreateLinkedTokenSource(ct);
        worker.Exited += OnExit;
        worker.EnableRaisingEvents = true;
        errors = worker.StandardError.BaseStream.CopyToAsync(Stream.Null);
    }

    private void OnExit(object? sender, EventArgs args) => lifetime.Cancel();

    public static async Task<LegacyScriptSession> OpenAsync(string shell, string script, string root, CancellationToken ct) {
        var info = new ProcessStartInfo(shell) {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true,
            RedirectStandardError = true, StandardInputEncoding = WireEncoding, StandardOutputEncoding = WireEncoding
        };
        foreach (var arg in new[] { "-NoProfile", "-NonInteractive", "-NoLogo", "-ExecutionPolicy", "Bypass", "-EncodedCommand",
                Convert.ToBase64String(Encoding.Unicode.GetBytes(Worker)) }) {
            info.ArgumentList.Add(arg);
        }
        info.Environment.Remove("PSModulePath");
        info.Environment["CANDOITALL_LEGACY_DB_SCRIPT"] = script;
        info.Environment["CANDOITALL_LEGACY_ROOT"] = root;
        var process = Process.Start(info) ?? throw new InvalidOperationException("The original installation lock worker did not start.");
        var session = new LegacyScriptSession(process, ct);
        try {
            if (await process.StandardOutput.ReadLineAsync(ct).AsTask().WaitAsync(TimeSpan.FromSeconds(20), ct) != "ready") {
                throw new InvalidOperationException("The original installer or launcher is active, or its lock could not be acquired.");
            }
            return session;
        } catch {
            await session.DisposeAsync();
            throw;
        }
    }

    public async Task<string> ExecuteAsync(string engine, PostgresTools.Operation operation, int port, string? expected,
        string? endpoint, CancellationToken ct) {
        var call = JsonSerializer.Serialize(new { Engine = engine, Operation = operation.ToString(), Port = port, Expected = expected, Endpoint = endpoint });
        await worker.StandardInput.WriteLineAsync(call.AsMemory(), ct);
        await worker.StandardInput.FlushAsync(ct);
        var line = await worker.StandardOutput.ReadLineAsync(ct);
        if (line is null || line.Length > 32 * 1024 || JsonSerializer.Deserialize<Reply>(line) is not { Succeeded: true } reply) {
            throw new InvalidOperationException($"The original installation rejected PostgreSQL {operation}. Inspect its manifest, engine and ownership.");
        }
        return reply.Value;
    }

    public async ValueTask DisposeAsync() {
        worker.Exited -= OnExit;
        try {
            worker.StandardInput.Close();
            try {
                await worker.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(15));
            } catch (TimeoutException) {
                worker.Kill(entireProcessTree: false);
                await worker.WaitForExitAsync();
            }
            await errors;
        } finally {
            worker.Dispose();
            lifetime.Dispose();
        }
    }
}
