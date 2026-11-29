using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using CanDoItAll.Installer.Contracts;

namespace CanDoItAll.Web.Infrastructure;

internal sealed class InstalledHostAdmission(ProductReleaseBinding binding, FileStream lease) : IDisposable {
    internal const string Config = "CanDoItAllInstaller";
    private readonly CancellationTokenSource stopping = new();
    internal ProductReleaseBinding Binding => binding;

    internal static ProductReleaseBinding? ReadBinding(IConfiguration configuration) {
        var bindingPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", ProductProtocol.BindingFileName));
        string? configuredGate = configuration[$"{Config}:AdmissionFile"];
        ProductReleaseBinding? installed;
        try {
            installed = Read<ProductReleaseBinding>(bindingPath);
        } catch (FileNotFoundException) {
            installed = null;
        }
        if (installed is null && string.IsNullOrEmpty(configuredGate)) {
            return null;
        }
        if (!Guid.TryParse(configuration[$"{Config}:InstanceId"], out var id) || id == Guid.Empty ||
            string.IsNullOrWhiteSpace(configuration[$"{Config}:Release"]) || string.IsNullOrWhiteSpace(configuredGate) ||
            !Path.IsPathFullyQualified(configuredGate)) {
            throw new InvalidOperationException("Start this installation through the instance manager.");
        }
        var configured = new ProductReleaseBinding(id, configuration[$"{Config}:Release"]!, Path.GetFullPath(configuredGate));
        if (installed is not null && configured != installed) {
            throw new InvalidOperationException("The installed release and launcher select different instances.");
        }
        return configured;
    }

    internal static void ConfigureExplicitContent(IConfiguration configuration) {
        configuration["AgentFramework:Providers:SeedDefaults"] = "false";
        configuration["AgentFramework:ProcessMockAgents:Enabled"] = "false";
        configuration["Workflows:ExampleSeed:Enabled"] = "false";
    }

    internal static InstalledHostAdmission? Enter(ProductReleaseBinding? binding) {
        if (binding is null) {
            return null;
        }
        var lease = Lock(binding.AdmissionFile + ".host");
        try {
            RequireGate(binding, writesEnabled: true);
            if (File.Exists(binding.AdmissionFile + ".stop")) {
                throw new InvalidOperationException("The instance is stopping for maintenance.");
            }
            using var process = Process.GetCurrentProcess();
            Publish(binding.AdmissionFile + ".process", JsonSerializer.Serialize(new {
                processId = process.Id, startedUtc = new DateTimeOffset(process.StartTime.ToUniversalTime()),
                executablePath = Environment.ProcessPath, instanceId = binding.InstanceId, release = binding.Release
            }, ProductProtocol.Json));
            return new(binding, lease);
        } catch {
            lease.Dispose();
            throw;
        }
    }

    internal static FileStream Lock(string path) =>
        new(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);

    internal static void RequireGate(ProductReleaseBinding binding, bool writesEnabled) {
        var gate = Read<ProductAdmission>(binding.AdmissionFile);
        if (gate.InstanceId != binding.InstanceId || gate.Release != binding.Release || gate.WritesEnabled != writesEnabled) {
            throw new InvalidOperationException("The selected release is not admitted for this operation.");
        }
    }

    internal static T Read<T>(string path) {
        var attributes = File.GetAttributes(path);
        if ((attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0) {
            throw new InvalidDataException("Instance metadata must be a regular file.");
        }
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        if (stream.Length is 0 or > 65536) {
            throw new InvalidDataException("Invalid instance metadata size.");
        }
        return JsonSerializer.Deserialize<T>(stream, ProductProtocol.Json) ?? throw new InvalidDataException("Invalid instance metadata.");
    }

    internal void Observe(IHostApplicationLifetime lifetime) {
        lifetime.ApplicationStarted.Register(() => Publish(binding.AdmissionFile + ".ready",
            Environment.ProcessId.ToString(CultureInfo.InvariantCulture)));
        _ = WatchStopAsync(lifetime);
    }

    private async Task WatchStopAsync(IHostApplicationLifetime lifetime) {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(300));
        try {
            while (await timer.WaitForNextTickAsync(stopping.Token)) {
                if (File.Exists(binding.AdmissionFile + ".stop")) {
                    lifetime.StopApplication();
                    return;
                }
            }
        } catch (OperationCanceledException) when (stopping.IsCancellationRequested) {
        }
    }

    private static void Publish(string path, string text) {
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try {
            using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None)) {
                file.Write(System.Text.Encoding.UTF8.GetBytes(text));
                file.Flush(flushToDisk: true);
            }
            File.Move(temporary, path, overwrite: true);
        } finally {
            File.Delete(temporary);
        }
    }

    public void Dispose() {
        stopping.Cancel();
        stopping.Dispose();
        lease.Dispose();
    }
}
