using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using CanDoItAll.Installer.Core;

namespace CanDoItAll.Installer.Cli;

[SupportedOSPlatform("windows")]
internal sealed class ManagedIpfs(InstanceState state, InstanceIdentity instance, LocalIpfsOptions ports) {
    internal const string ControlExecutable = "CanDoItAll.IPFS.NodeControl.exe";
    internal const string EngineExecutable = "node/CanDoItAll.IPFS.Engine.exe";
    private enum Service { Engine, Control }
    private sealed record Receipt(int ProcessId, DateTimeOffset StartedUtc, string ExecutablePath);
    private string Data => InstallationFiles.Below(state.Root, "ipfs-data");
    private string ReceiptFile(Service service) => InstallationFiles.Below(state.State,
        service == Service.Engine ? "ipfs-engine.process" : "ipfs-control.process");
    private static string Executable(Service service) => service == Service.Engine ? EngineExecutable : ControlExecutable;

    public async Task StartAsync(Selection selected, CancellationToken ct) {
        InstanceState.SecureDirectory(Data, fresh: false);
        await StartServiceAsync(Service.Engine, selected, ct);
        await StartServiceAsync(Service.Control, selected, ct);
    }

    public async Task StopAsync(CancellationToken ct) {
        foreach (var service in new[] { Service.Control, Service.Engine }) {
            var receipt = ReceiptFile(service);
            InstallationFiles.Write(receipt + ".stop", instance.Id);
            using var owned = FindOwned(service);
            if (owned is not null) {
                await owned.WaitForExitAsync(ct).WaitAsync(TimeSpan.FromSeconds(55), ct);
            }
        }
    }

    private Process? FindOwned(Service service) {
        var file = ReceiptFile(service);
        if (!File.Exists(file)) {
            return null;
        }
        var identity = InstallationFiles.Read<Receipt>(file);
        var executable = InstallationFiles.Physical(identity.ExecutablePath);
        var relative = Path.GetRelativePath(state.Releases, executable).Replace(Path.DirectorySeparatorChar, '/');
        var separator = relative.IndexOf('/');
        if (separator <= 0 || !InstallationFiles.Within(state.Releases, executable) ||
                relative[(separator + 1)..] != "ipfs/" + Executable(service)) {
            throw new InvalidDataException("The IPFS process receipt points outside the instance release.");
        }
        Process process;
        try {
            process = Process.GetProcessById(identity.ProcessId);
        } catch (ArgumentException) {
            return null;
        }
        try {
            if (!process.HasExited && process.StartTime.ToUniversalTime() == identity.StartedUtc.UtcDateTime &&
                    string.Equals(process.MainModule?.FileName, executable, StringComparison.OrdinalIgnoreCase)) {
                return process;
            }
        } catch {
            process.Dispose();
            throw;
        }
        process.Dispose();
        return null;
    }

    private async Task StartServiceAsync(Service service, Selection selected, CancellationToken ct) {
        var isEngine = service == Service.Engine;
        var address = isEngine ? ports.ApiAddress : ports.ControlAddress;
        var executable = InstallationFiles.Below(state.SlotPath(selected.Slot), "ipfs/" + Executable(service));
        var receipt = ReceiptFile(service);
        using var existing = FindOwned(service);
        if (existing is not null && !string.Equals(existing.MainModule?.FileName, executable, StringComparison.OrdinalIgnoreCase)) {
            throw new InvalidOperationException("Stop the previous IPFS release before switching slots.");
        }
        File.Delete(InstallationFiles.Physical(receipt + ".stop"));
        using var process = existing ?? Launch();
        using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false }) { Timeout = TimeSpan.FromSeconds(2) };
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed < TimeSpan.FromSeconds(90)) {
            ct.ThrowIfCancellationRequested();
            if (process.HasExited) {
                throw new InvalidOperationException($"IPFS {service} exited during startup. Inspect its instance log.");
            }
            using var owner = FindOwned(service);
            if (owner?.Id == process.Id) {
                try {
                    using var request = new HttpRequestMessage(isEngine ? HttpMethod.Post : HttpMethod.Get,
                        new Uri(address, isEngine ? "api/v0/version" : "health/live"));
                    using var response = await http.SendAsync(request, ct);
                    if (response.IsSuccessStatusCode) {
                        return;
                    }
                } catch (HttpRequestException) {
                } catch (OperationCanceledException) when (!ct.IsCancellationRequested) {
                }
            }
            await Task.Delay(400, ct);
        }
        throw new TimeoutException($"IPFS {service} did not confirm readiness on port {address.Port}. Inspect its instance log.");

        Process Launch() {
            using (var listener = new TcpListener(IPAddress.Loopback, address.Port)) {
                listener.Server.ExclusiveAddressUse = true;
                listener.Start();
            }
            var info = new ProcessStartInfo(executable) { WorkingDirectory = Path.GetDirectoryName(executable)!, UseShellExecute = false, CreateNoWindow = true };
            ProductHost.SetHostEnvironment(info);
            info.Environment["CANDOITALL_IPFS_PROCESS_RECEIPT"] = receipt;
            info.Environment["ASPNETCORE_URLS"] = address.AbsoluteUri.TrimEnd('/');
            info.Environment["IPFS_DISABLE_TRAY"] = "1";
            if (isEngine) {
                info.Environment["IPFS_NODE_API_URL"] = ports.ApiAddress.AbsoluteUri;
                info.Environment["IPFS_PATH"] = InstallationFiles.Below(Data, "node");
                info.Environment["IPFS_PASS"] = NodePassphrase();
                info.Environment["IpfsHttpHost__AllowAnyOrigin"] = "false";
            } else {
                info.Environment["NodeSettingsDefaults__BaseUrl"] = ports.ApiAddress.AbsoluteUri;
                info.Environment["OperatingProfile__PreferLocalNodeBootstrap"] = "false";
                info.Environment["ServerNodeSettingsStore__FilePath"] = InstallationFiles.Below(Data, "settings.json");
                info.Environment["RemotePinRequestStore__FilePath"] = InstallationFiles.Below(Data, "remote-pins.json");
                info.Environment["ApplicationLogStore__FilePath"] = InstallationFiles.Below(Data, "control.log");
                info.Environment["ExplorerIndexStore__FilePath"] = InstallationFiles.Below(Data, "explorer.db");
            }
            return WindowsHostProcess.Start(info, InstallationFiles.Below(state.Root, isEngine ? "logs/ipfs-engine" : "logs/ipfs-control"));
        }
    }

    private string NodePassphrase() {
        var file = InstallationFiles.Below(Data, "node-key.dpapi");
        if (!File.Exists(file)) {
            if (Directory.Exists(InstallationFiles.Below(Data, "node"))) {
                throw new InvalidDataException("The existing IPFS node has lost its protected passphrase.");
            }
            var key = RandomNumberGenerator.GetBytes(32);
            try {
                InstallationFiles.WriteBytes(file, ProtectedData.Protect(key, instance.Id.ToByteArray(), DataProtectionScope.CurrentUser));
            } finally {
                CryptographicOperations.ZeroMemory(key);
            }
        }
        var bytes = ProtectedData.Unprotect(File.ReadAllBytes(file), instance.Id.ToByteArray(), DataProtectionScope.CurrentUser);
        try {
            return Convert.ToBase64String(bytes);
        } finally {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }
}
