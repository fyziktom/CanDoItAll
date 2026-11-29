using System.Text.Json;
using System.Text.Json.Serialization;
using CanDoItAll.Installer.Contracts;

namespace CanDoItAll.Installer.Core;

public enum InstallerAction {
    Inspect, Plan, Install, Adopt, Start, Stop, Repair, Update, Backup, Restore, Configure, Uninstall, Resume, Rollback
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
    public string? DataRoot { get; init; }
    public int WebPort { get; init; } = 5082;
    public PostgresMode DatabaseMode { get; init; }
    public int DatabasePort { get; init; } = 55432;
    public string? NativePostgresArchive { get; init; }
    public string? ExternalConnectionString { get; init; }
    public string? LegacyInstallRoot { get; init; }
    public string? CheckpointPath { get; init; }
    public bool ConfirmRestore { get; init; }
    public bool AllowExternalSchemaChanges { get; init; }
    public string? IpfsEndpoint { get; init; }
    public ProductOnboarding? Onboarding { get; init; }
    public string? ProviderApiKey { get; init; }
    public string? ApiAdminPassword { get; init; }
    public string? PlanToken { get; init; }
    public override string ToString() => $"{Action} ({OperationId})";
}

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
}

public static class InstallerJson {
    public static JsonSerializerOptions Options { get; } = new(JsonSerializerDefaults.Web) {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) }
    };
}
