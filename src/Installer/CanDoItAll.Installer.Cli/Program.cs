using System.Diagnostics;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text.Json;
using CanDoItAll.Installer.Core;
using CanDoItAll.Installer.Windows;

namespace CanDoItAll.Installer.Cli;

internal static class Program {
    public static async Task<int> Main(string[] args) {
        if (args is [] or ["--help"] or ["help"]) {
            Console.WriteLine("CanDoItAll Windows instance manager\n" +
                "  discover                   List this user's managed and original installations\n" +
                "  status <instance-root>     Inspect without PostgreSQL or the desktop shell\n" +
                "  launch <instance-root>     Start the verified instance and open its browser\n" +
                "  stop <instance-root>       Stop the registered instance\n" +
                "  resume <instance-root>     Resume the pending operation\n" +
                "  rollback <instance-root>   Recover a previous checkpoint before write admission\n" +
                "  migrate-postgres           Stage supported PostgreSQL 16 data on a separate PostgreSQL 18 instance using JSON on stdin\n" +
                "  plan | execute | status    Read a version 1 JSON request on standard input\n" +
                "Use the desktop wizard or the operator guide to install, transfer, repair, restore, retire or permanently remove an instance.");
            return 0;
        }
        if (!OperatingSystem.IsWindows()) {
            return Reply(new(InstallerOutcome.Refused, "This build supports Windows installations."));
        }
        return await RunWindowsAsync(args);
    }

    [SupportedOSPlatform("windows")]
    private static async Task<int> RunWindowsAsync(string[] args) {
        InstanceState? state = null;
        InstallerRequest? request = null;
        try {
            if (args is ["discover"] or ["discover", _]) {
                var discovery = InstanceDiscovery.Find(args.Length == 2 ? args[1] : null);
                Console.WriteLine(JsonSerializer.Serialize(discovery, InstallerJson.Options));
                return 0;
            }
            if (args is ["migrate-postgres"]) {
                using var input = Console.OpenStandardInput();
                var migrated = await WindowsPostgresMigration.RunAsync(input, CancellationToken.None);
                Console.WriteLine(JsonSerializer.Serialize(migrated, InstallerJson.Options));
                return 0;
            }
            if (args.Length == 2) {
                var action = args[0] switch {
                    "status" => InstallerAction.Inspect, "launch" => InstallerAction.Start, "stop" => InstallerAction.Stop,
                    "resume" => InstallerAction.Resume, "rollback" => InstallerAction.Rollback,
                    _ => throw new InvalidDataException("Unknown command. Run --help.")
                };
                state = new(args[1]);
                var id = Guid.NewGuid();
                if (action is InstallerAction.Resume or InstallerAction.Rollback) {
                    id = new InstallerCoordinator(state).Status().OperationId ?? id;
                }
                request = new() { Action = action, InstanceRoot = state.Root, OperationId = id };
            } else if (args is ["execute" or "status" or "plan"]) {
                request = await ReadRequestAsync();
                state = new(request.InstanceRoot);
            } else {
                throw new InvalidDataException("Unknown command. Run --help.");
            }
            if (request.Version != 1) {
                throw new InvalidDataException("Unsupported installer protocol version.");
            }
            var coordinator = new InstallerCoordinator(state);
            var result = args[0] switch {
                "status" => coordinator.Status(),
                "plan" => await coordinator.PlanAsync(request, CancellationToken.None),
                _ => await coordinator.ExecuteAsync(request, CancellationToken.None)
            };
            if (args[0] == "launch" && result.Outcome == InstallerOutcome.Ready && result.ApplicationUrl is { } url) {
                var instance = state.ReadIdentity();
                var expected = new Uri($"http://127.0.0.1:{instance.WebPort}/");
                if (expected != new Uri(url)) {
                    throw new InvalidDataException("The application URL does not match the registered loopback address.");
                }
                Process.Start(new ProcessStartInfo(expected.AbsoluteUri) { UseShellExecute = true });
            }
            return Reply(result);
        } catch (Exception ex) when (ex is not OutOfMemoryException) {
            if (state is not null && new RetainedRemoval(state) is { Pending: true } removal) {
                try {
                    var remaining = removal.Status();
                    return Reply(remaining with { Message = "Permanent removal is incomplete. Close files in the owned folders and resume. " +
                        (ex is IOException ? "Windows could not move or remove a file." : SafeMessage(ex, request)) });
                } catch (Exception receiptError) when (receiptError is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or InvalidOperationException) {
                    return Reply(new(InstallerOutcome.RecoveryRequired, "The removal receipt could not be verified. Check status again and inspect the recorded ownership before resuming."));
                }
            }
            Operation? job = null;
            if (state is not null && File.Exists(state.IdentityPath)) {
                try {
                    _ = state.ReadIdentity();
                    job = state.ReadOperation();
                } catch (Exception recoveryError) when (recoveryError is not OutOfMemoryException) {
                    return Reply(new(InstallerOutcome.RecoveryRequired, "The recorded installation state cannot be verified. Preserve it and inspect its ownership."));
                }
            }
            var pending = job is { Phase: not Phase.Finished };
            var sameJob = job is not null && job.Id == request?.OperationId;
            var explanation = ex switch {
                JsonException => "The request or recorded manifest does not match the supported protocol.",
                UnauthorizedAccessException => "Access was denied. Check the Windows owner and the selected paths.",
                CryptographicException => "Protected data is unreadable under this Windows user or failed integrity verification.",
                InvalidOperationException or InvalidDataException when ex.GetType().Assembly == typeof(InvalidOperationException).Assembly ||
                    ex.GetType() == typeof(InvalidDataException) => SafeMessage(ex, request),
                _ => $"The operation failed ({ex.GetType().Name}). Check the selected paths, available space, database and current operation status."
            };
            return Reply(new(pending ? InstallerOutcome.RecoveryRequired : InstallerOutcome.Refused, explanation,
                request?.OperationId, sameJob ? job!.Phase.ToString() : null, CheckpointPath: sameJob ? job!.Checkpoint : null) {
                Trace = sameJob && state is not null ? OperationDiagnostics.Read(state, job!) with { Failure = OperationDiagnostics.Classify(ex) } :
                    request is null ? null : new(request.OperationId, request.PlannedAction ?? request.Action, [], OperationDiagnostics.Classify(ex))
            });
        }
    }

    private static string SafeMessage(Exception error, InstallerRequest? request) {
        var message = error.Message;
        if (message.Length > 480 || message.Any(char.IsControl) || message.Contains('=') || message.Contains("password", StringComparison.OrdinalIgnoreCase) ||
            (request?.ProviderApiKey is { Length: > 0 } key && message.Contains(key, StringComparison.Ordinal)) ||
            (request?.ApiAdminPassword is { Length: > 0 } password && message.Contains(password, StringComparison.Ordinal)) ||
            (request?.ArchivePassword is { Length: > 0 } passphrase && message.Contains(passphrase, StringComparison.Ordinal)) ||
            (request?.ExternalConnectionString is { Length: > 0 } connection && message.Contains(connection, StringComparison.Ordinal))) {
            return "The installation owner rejected this operation. Inspect the database, files and recovery status.";
        }
        return message;
    }

    private static async Task<InstallerRequest> ReadRequestAsync() {
        using var input = Console.OpenStandardInput();
        using var data = new MemoryStream();
        var buffer = new byte[8192];
        int count;
        while ((count = await input.ReadAsync(buffer)) != 0) {
            if (data.Length + count > 1024 * 1024) {
                throw new InvalidDataException("The installer request exceeds its supported size.");
            }
            data.Write(buffer, 0, count);
        }
        return JsonSerializer.Deserialize<InstallerRequest>(data.GetBuffer().AsSpan(0, (int)data.Length), InstallerJson.Options) ??
            throw new InvalidDataException("A JSON installer request is required.");
    }

    private static int Reply(InstallerReply reply) {
        Console.WriteLine(JsonSerializer.Serialize(reply, InstallerJson.Options));
        return reply.Outcome switch {
            InstallerOutcome.Completed or InstallerOutcome.Ready => 0,
            InstallerOutcome.Refused => 2,
            InstallerOutcome.Pending => 3,
            _ => 4
        };
    }
}
