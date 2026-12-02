using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Runtime.Versioning;
using System.Text.Json;
using CanDoItAll.Installer.Contracts;
using CanDoItAll.Installer.Core;
using CanDoItAll.Installer.Windows;

namespace CanDoItAll.Installer.Cli;

internal sealed record HostIdentity(int ProcessId, DateTimeOffset StartedUtc, string ExecutablePath, Guid InstanceId, string Release);

[SupportedOSPlatform("windows")]
internal sealed class ProductHost(InstanceState state, InstanceIdentity instance, WindowsPostgres database) {
    private ManagedIpfs? Companion => instance.LocalIpfs is { } ports ? new(state, instance, ports) : null;

    internal static void SetHostEnvironment(ProcessStartInfo info) {
        // Do not inherit developer overrides, hosting-startup hooks or plaintext provider credentials.
        var machineVariables = new[] { "SystemRoot", "WINDIR", "SystemDrive", "ComSpec", "TEMP", "TMP", "USERPROFILE",
            "LOCALAPPDATA", "APPDATA", "HOMEDRIVE", "HOMEPATH", "USERNAME", "USERDOMAIN", "COMPUTERNAME", "ProgramData", "ProgramFiles", "ProgramFiles(x86)" };
        info.Environment.Clear();
        foreach (var key in machineVariables) {
            if (Environment.GetEnvironmentVariable(key) is { } value) {
                info.Environment[key] = value;
            }
        }
        info.Environment["PATH"] = Environment.SystemDirectory;
        info.Environment["DOTNET_ENVIRONMENT"] = "Production";
        info.Environment["ASPNETCORE_ENVIRONMENT"] = "Production";
    }

    public Uri Address => new($"http://127.0.0.1:{instance.WebPort}/");
    private string IdentityFile => state.AdmissionPath + ".process";
    private string StopFile => state.AdmissionPath + ".stop";

    public Process? OwnedProcess() {
        if (!File.Exists(IdentityFile)) {
            return null;
        }
        var token = InstallationFiles.Read<HostIdentity>(IdentityFile);
        if (token.InstanceId != instance.Id || !InstallationFiles.Within(state.Releases, token.ExecutablePath)) {
            throw new InvalidOperationException("The recorded process is outside this installation.");
        }
        Process process;
        try {
            process = Process.GetProcessById(token.ProcessId);
        } catch (ArgumentException) {
            return null;
        }
        try {
            if (process.HasExited || process.StartTime.ToUniversalTime() != token.StartedUtc.UtcDateTime ||
                    !string.Equals(process.MainModule?.FileName, token.ExecutablePath, StringComparison.OrdinalIgnoreCase)) {
                process.Dispose();
                return null;
            }
            return process;
        } catch {
            process.Dispose();
            throw;
        }
    }

    public async Task StopAsync(CancellationToken ct) {
        InstallationFiles.Write(StopFile, instance.Id);
        using var process = OwnedProcess();
        if (process is not null) {
            await StopProductAsync(process, ct);
        }
        if (Companion is { } companion) {
            await companion.StopAsync(ct);
        }
    }

    private async Task StopProductAsync(Process process, CancellationToken ct) {
        try {
            await process.WaitForExitAsync(ct).WaitAsync(TimeSpan.FromSeconds(25), ct);
        } catch (TimeoutException) {
            using var verified = OwnedProcess();
            if (verified is not null) {
                verified.Kill(entireProcessTree: false);
                await verified.WaitForExitAsync(ct).WaitAsync(TimeSpan.FromSeconds(15), ct);
            }
        }
    }

    public async Task StartAsync(Selection selected, CancellationToken ct) {
        if (Companion is { } companion) {
            await companion.StartAsync(selected, ct);
        }
        File.Delete(InstallationFiles.Physical(StopFile));
        using var running = OwnedProcess();
        if (running is not null) {
            await WaitReadyAsync(running, ct);
            return;
        }
        using (var port = new TcpListener(IPAddress.Loopback, instance.WebPort)) {
            port.Server.ExclusiveAddressUse = true;
            port.Start();
        }
        using var process = WindowsHostProcess.Start(StartInfo(selected.Slot, selected.Release, selected.ProfileId,
            selected.ProfileFingerprint, selected.DatasetNamespace, initialize: false), Path.Combine(state.Root, "logs"));
        await WaitReadyAsync(process, ct);
    }

    private async Task WaitReadyAsync(Process process, CancellationToken ct) {
        using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false }) { Timeout = TimeSpan.FromSeconds(3) };
        var watch = Stopwatch.StartNew();
        while (watch.Elapsed < TimeSpan.FromMinutes(3)) {
            ct.ThrowIfCancellationRequested();
            if (process.HasExited) {
                throw new InvalidOperationException("The installed Web host exited during startup. Inspect its product diagnostics.");
            }
            using var owned = OwnedProcess();
            if (owned?.Id == process.Id && File.Exists(state.AdmissionPath + ".ready") &&
                File.ReadAllText(state.AdmissionPath + ".ready").Trim() == process.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)) {
                try {
                    using var response = await client.GetAsync(new Uri(Address, "health"), ct);
                    if (response.StatusCode == HttpStatusCode.OK) {
                        return;
                    }
                } catch (HttpRequestException) {
                } catch (OperationCanceledException) when (!ct.IsCancellationRequested) {
                }
            }
            await Task.Delay(400, ct);
        }
        throw new InvalidOperationException("The owned Web host did not confirm readiness before the startup deadline.");
    }

    public async Task<ProductMaintenanceResult> BridgeAsync(string slot, string release, ProductMaintenanceRequest request, CancellationToken ct) {
        var info = StartInfo(slot, release, request.ExpectedProfileId, request.ExpectedProfileFingerprint, request.ExpectedDatasetNamespace,
            request.Action is ProductMaintenanceAction.Initialize or ProductMaintenanceAction.ImportTransfer || instance.LegacyRoot is not null);
        info.ArgumentList.Add("--installer-maintenance");
        info.RedirectStandardInput = true;
        info.RedirectStandardOutput = true;
        info.RedirectStandardError = true;
        using var child = Process.Start(info) ?? throw new InvalidOperationException("The product maintenance process did not start.");
        var output = ReadResultAsync(child.StandardOutput, ct);
        var errors = child.StandardError.BaseStream.CopyToAsync(Stream.Null, ct);
        await JsonSerializer.SerializeAsync(child.StandardInput.BaseStream, request, ProductProtocol.Json, ct);
        child.StandardInput.Close();
        await child.WaitForExitAsync(ct);
        await errors;
        var result = await output;
        if (result is null || !result.Succeeded || child.ExitCode != 0) {
            var diagnostic = result?.Code;
            if (diagnostic is null || diagnostic.Length > 80 || diagnostic.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_' or '.'))) {
                diagnostic = "no-confirmed-outcome";
            }
            throw new InvalidOperationException($"Product {request.Action} did not confirm completion ({diagnostic}).");
        }
        return result;
    }

    private static async Task<ProductMaintenanceResult?> ReadResultAsync(StreamReader reader, CancellationToken ct) {
        string? last = null;
        while (await reader.ReadLineAsync(ct) is { } line) {
            if (!string.IsNullOrWhiteSpace(line)) {
                last = line.Length <= 1024 * 1024 ? line : null;
            }
        }
        if (last is null) {
            return null;
        }
        try {
            return JsonSerializer.Deserialize<ProductMaintenanceResult>(last, ProductProtocol.Json);
        } catch (JsonException) {
            return null;
        }
    }

    private ProcessStartInfo StartInfo(string slot, string release, Guid? profileId, string? fingerprint, Guid? dataset, bool initialize) {
        var exe = state.Executable(slot);
        var info = new ProcessStartInfo(exe) {
            WorkingDirectory = Path.GetDirectoryName(exe)!, UseShellExecute = false, CreateNoWindow = true
        };
        SetHostEnvironment(info);
        info.Environment["ASPNETCORE_URLS"] = Address.ToString().TrimEnd('/');
        if (state.ShellOptions().Api is { } api) {
            api.Validate(instance.WebPort, instance.Postgres.Backend == PostgresBackend.External ? null : instance.Postgres.Port);
            info.Environment[ProductApiListener.AddressSetting.Replace(":", "__")] = api.Address.ToString();
            info.Environment[ProductApiListener.PortSetting.Replace(":", "__")] = api.Port.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        info.Environment["CanDoItAllInstaller__AdmissionFile"] = state.AdmissionPath;
        info.Environment["CanDoItAllInstaller__InstanceId"] = instance.Id.ToString("D");
        info.Environment["CanDoItAllInstaller__Release"] = release;
        if (state.ReadSelection()?.RequireApiAccess == true) {
            info.Environment["CanDoItAllInstaller__RequireApiAccess"] = "true";
        }
        if (profileId.HasValue) {
            info.Environment["CanDoItAllInstaller__ProfileId"] = profileId.Value.ToString("D");
        }
        if (fingerprint is not null) {
            info.Environment["CanDoItAllInstaller__ProfileFingerprint"] = fingerprint;
        }
        if (dataset.HasValue) {
            info.Environment["CanDoItAllInstaller__DatasetNamespace"] = dataset.Value.ToString("D");
        }
        var roots = ProductRoots.For(instance);
        info.Environment["Storage__WorkspaceRoot"] = roots.Workspace;
        info.Environment["Storage__ManagerArtifactsFolder"] = roots.Manager;
        info.Environment["ControlPlane__RootPath"] = roots.Control;
        info.Environment["ControlPlane__DataProtectionKeysPath"] = Path.Combine(roots.Control, "dataprotection-keys");
        info.Environment["ControlPlane__LogsRootPath"] = Path.Combine(state.Root, "logs");
        info.Environment["ControlPlane__RuntimeTemporaryRootPath"] = Path.Combine(state.Root, "temp");
        info.Environment["FileTools__DesktopLaunch__Enabled"] = "true";
        if (instance.LegacyRoot is null) {
            info.Environment["CANDOITALL_HOST_BINDING_ID"] = instance.Id.ToString("N");
            info.Environment["ControlPlane__StateRootPath"] = roots.State;
            info.Environment["SecretVault__VaultPath"] = roots.Vault;
        } else {
            LegacyDeployment.Apply(state, instance, info.Environment);
        }
        if (initialize || instance.LegacyRoot is not null) {
            foreach (var item in database.GetProductEnvironment(instance.Postgres)) {
                info.Environment[item.Key] = item.Value;
            }
        }
        return info;
    }
}

internal sealed record ProductRoots(string Workspace, string Control, string Manager, string State, string Vault) {
    public static ProductRoots For(InstanceIdentity instance) {
        var root = instance.LegacyRoot is { } legacy ? Path.Combine(legacy, "runtime") : instance.DataRoot;
        return new(Path.Combine(root, "workspace"), Path.Combine(root, "control-plane"), Path.Combine(root, "manager-artifacts"),
            Path.Combine(root, "state"), Path.Combine(root, "vault"));
    }
}
