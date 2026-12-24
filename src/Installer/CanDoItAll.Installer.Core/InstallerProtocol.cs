using System.Text.Json;
using System.Text.Json.Serialization;
using CanDoItAll.Installer.Contracts;

namespace CanDoItAll.Installer.Core;

public enum InstallerAction {
    Inspect, Plan, Install, Adopt, Start, Stop, Repair, Update, Backup, Restore, Configure, Uninstall, Resume, Rollback, ExportPortable, Purge
}

public enum PostgresMode {
    Native, Docker, External
}

public enum InstallerOutcome {
    Completed, Ready, Pending, Refused, RecoveryRequired
}

public sealed record InstallerRequest {
    public int Version { get; init; } = 1;
    public Guid OperationId { get; init; }
    public InstallerAction Action { get; init; }
    public InstallerAction? PlannedAction { get; init; }
    public string InstanceRoot { get; init; } = "";
    public string? DisplayName { get; init; }
    public InstanceShellOptions? Shell { get; init; }
    public string? DataRoot { get; init; }
    public int WebPort { get; init; } = 5082;
    public PostgresMode DatabaseMode { get; init; }
    public int DatabasePort { get; init; } = 55432;
    public string? NativePostgresArchive { get; init; }
    public string? ExternalConnectionString { get; init; }
    public string? LegacyInstallRoot { get; init; }
    public string? CheckpointPath { get; init; }
    public string? PortablePath { get; init; }
    public string? ArchivePassword { get; init; }
    public string? ConfirmInstanceName { get; init; }
    public bool ConfirmRestore { get; init; }
    public bool AllowExternalSchemaChanges { get; init; }
    public string? IpfsEndpoint { get; init; }
    public LocalIpfsOptions? LocalIpfs { get; init; }
    public ProductOnboarding? Onboarding { get; init; }
    public string? ProviderApiKey { get; init; }
    public string? ApiAdminPassword { get; init; }
    public string? PlanToken { get; init; }
    public override string ToString() => $"{Action} ({OperationId})";
}

public sealed record LocalIpfsOptions(int ApiPort = 5001, int ControlPort = 5093) {
    [JsonIgnore] public Uri ApiAddress => new($"http://127.0.0.1:{ApiPort}/");
    [JsonIgnore] public Uri ControlAddress => new($"http://127.0.0.1:{ControlPort}/");

    public void Validate(int webPort, int? databasePort, int? apiListenerPort) {
        if (ApiPort is < 1 or > 65535 || ControlPort is < 1 or > 65535 || ApiPort == ControlPort ||
                new int?[] { webPort, databasePort, apiListenerPort }.Any(p => p == ApiPort || p == ControlPort)) {
            throw new InvalidDataException("Choose distinct free ports for the application, PostgreSQL, API and both IPFS listeners.");
        }
    }
}

public sealed record InstanceShellOptions(bool DesktopShortcut = false, bool StartMenuShortcut = true, ProductApiListener? Api = null);
public enum InstallationKind { Managed, Retained, Legacy, Interrupted }
public sealed record FoundInstallation(string Root, string Name, InstallationKind Kind, string? InstalledVersion = null);
public sealed record DiscoveryResult(FoundInstallation[] Instances, int Unreadable, string? BundledVersion = null);

public enum OperationPhase { Planned, Closed, Staged, DatabaseReady, CheckpointReady, DataRestored, Applied, Validated, Selected, WritesEnabled, Finished }
public enum InstallerFault { AccessDenied, ProtectedData, InvalidMetadata, UnavailableFile, FileSystem, Network, Database, Rejected, Unexpected }
public sealed record PhaseObservation(OperationPhase Phase, DateTimeOffset At);
public sealed record OperationFailure(InstallerFault Kind, int HResult, DateTimeOffset At, string? CodeLocation = null,
    int? NativeError = null, int? HttpStatus = null, string? SqlState = null);
public sealed record OperationTrace(Guid OperationId, InstallerAction Action, PhaseObservation[] Steps,
    OperationFailure? Failure = null, bool PartialHistory = false);

public sealed record InstallerReply(
    InstallerOutcome Outcome,
    string Message,
    Guid? OperationId = null,
    string? Phase = null,
    string? ApplicationUrl = null,
    string? CheckpointPath = null,
    int Version = 1) {
    public string? PlanToken { get; init; }
    public bool CanRollback { get; init; }
    public OperationTrace? Trace { get; init; }
    public string? InstanceName { get; init; }
    public string? InstalledVersion { get; init; }
    public string? IpfsControlUrl { get; init; }
    public InstanceShellOptions? Shell { get; init; }
}

public static class InstallerJson {
    public static JsonSerializerOptions Options { get; } = new(JsonSerializerDefaults.Web) {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) }
    };
}
