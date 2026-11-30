using System.ComponentModel;
using System.Diagnostics;
using System.Net.Sockets;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text.Json;
using CanDoItAll.Installer.Core;
using Npgsql;

namespace CanDoItAll.Installer.Cli;

[SupportedOSPlatform("windows")]
internal static class OperationDiagnostics {
    private static string TracePath(InstanceState state) => Path.Combine(state.State, "maintenance-trace.json");

    public static OperationTrace Read(InstanceState state, Operation job) {
        OperationTrace? trace = null;
        var incomplete = job.Phase != Phase.Planned;
        try {
            var path = InstallationFiles.Physical(TracePath(state));
            if (File.Exists(path)) {
                trace = InstallationFiles.Read<OperationTrace>(path);
                if (trace.Steps is null || trace.Steps.Length > 32) {
                    trace = null;
                    incomplete = true;
                }
            }
        } catch (Exception error) when (error is IOException or InvalidDataException or JsonException or UnauthorizedAccessException) {
            incomplete = true;
        }
        if (trace?.OperationId != job.Id || trace.Action != job.Action) {
            trace = new(job.Id, job.Action, [], PartialHistory: incomplete);
        }
        if (trace.Steps.LastOrDefault()?.Phase != job.Phase) {
            trace = trace with { Steps = [.. trace.Steps.TakeLast(31), new(job.Phase, File.GetLastWriteTimeUtc(state.OperationPath))] };
        }
        return trace;
    }

    public static void Observe(InstanceState state, Operation job) =>
        Store(state, Read(state, job) with { Failure = null });

    public static void Fail(InstanceState state, Operation job, Exception error) =>
        Store(state, Read(state, job) with { Failure = Classify(error) });

    private static void Store(InstanceState state, OperationTrace trace) {
        try {
            InstallationFiles.Write(TracePath(state), trace);
        } catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException) {
            // Losing optional diagnostics must never interrupt journal recovery or write admission.
            Console.Error.WriteLine("The support trace could not be saved. The operation journal remains authoritative.");
        }
    }

    private static string? Location(Exception error) {
        foreach (var frame in new StackTrace(error).GetFrames()) {
            var method = frame.GetMethod();
            var type = method?.DeclaringType;
            if (type?.Namespace?.StartsWith("CanDoItAll.Installer.", StringComparison.Ordinal) != true) {
                continue;
            }
            return $"{type.FullName}.{method!.Name} @ IL {frame.GetILOffset():X}";
        }
        return null;
    }

    public static OperationFailure Classify(Exception error) => new(error switch {
        UnauthorizedAccessException => InstallerFault.AccessDenied,
        CryptographicException => InstallerFault.ProtectedData,
        InvalidDataException or JsonException => InstallerFault.InvalidMetadata,
        FileNotFoundException or DirectoryNotFoundException => InstallerFault.UnavailableFile,
        IOException => InstallerFault.FileSystem,
        SocketException or HttpRequestException => InstallerFault.Network,
        NpgsqlException => InstallerFault.Database,
        InvalidOperationException => InstallerFault.Rejected,
        _ => InstallerFault.Unexpected
    }, error.HResult, DateTimeOffset.UtcNow, Location(error), (error as Win32Exception)?.NativeErrorCode,
        error is HttpRequestException { StatusCode: { } status } ? (int)status : null, (error as PostgresException)?.SqlState);
}
