using System.Text.Json.Serialization;

namespace CanDoItAll.AgentFramework.Models;

public readonly record struct CatalogDataRevision
{
    [JsonConstructor]
    public CatalogDataRevision(long value)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(value);
        Value = value;
    }

    public static CatalogDataRevision Unassigned => default;

    public static CatalogDataRevision Initial { get; } = new(1);

    public long Value { get; }

    [JsonIgnore]
    public bool IsAssigned => Value > 0;

    public CatalogDataRevision Next()
    {
        if (!IsAssigned)
        {
            throw new InvalidOperationException(
                "An unassigned catalog data revision cannot be incremented.");
        }

        return new CatalogDataRevision(checked(Value + 1));
    }
}

public sealed record SandboxWorkspaceDocument(
    string Version,
    IReadOnlyList<AgentDefinition> Agents,
    IReadOnlyList<ProviderProfile> Providers,
    IReadOnlyList<CapabilityCatalogItem> Capabilities,
    IReadOnlyList<ChatSessionRecord> ChatSessions,
    IReadOnlyList<ExecutionLogEntry> ExecutionLog,
    IReadOnlyList<AgentRunMetric> Metrics,
    IReadOnlyList<AgentMemoryRecord> Memory)
{
    public CatalogDataRevision CatalogDataRevision { get; init; }
    public IReadOnlyList<AgentTeamDefinition> AgentTeams { get; init; } = [];

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<StarterTeamImport>? StarterTeamImports { get; init; }
    public IReadOnlyList<ExecutionRunRecord> ExecutionRuns { get; init; } = [];
    public IReadOnlyList<ExecutionApprovalRecord> ExecutionApprovals { get; init; } = [];
    public IReadOnlyList<ExecutionArtifactRecord> ExecutionArtifacts { get; init; } = [];
    public IReadOnlyList<ExecutionWorkflowCheckpointRecord> ExecutionWorkflowCheckpoints { get; init; } = [];
    public IReadOnlyList<ToolExecutionReceiptRecord> ToolExecutionReceipts { get; init; } = [];
    public IReadOnlyList<ProviderUsageObservation> ProviderUsageObservations { get; init; } = [];
    public IReadOnlyList<AgentPackageImportOperationRecord> AgentPackageImportOperations { get; init; } = [];
    public IReadOnlyList<AgentExternalBindingRecord> AgentExternalBindings { get; init; } = [];
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<RemoteAgentTemplateBinding>? RemoteTemplateBindings { get; init; }
    public IReadOnlyList<AgentExternalProvisioningOperationRecord> AgentExternalProvisioningOperations { get; init; } = [];

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AgentDecisionDataPolicyReceiptLog? AgentDecisionDataPolicyReceipts { get; init; }

    public static SandboxWorkspaceDocument Empty { get; } = new(
        Version: "1.0",
        Agents: [],
        Providers: [],
        Capabilities: [],
        ChatSessions: [],
        ExecutionLog: [],
        Metrics: [],
        Memory: []);

    public SandboxWorkspaceCatalog ToCatalog()
    {
        return new SandboxWorkspaceCatalog(
            Version,
            Agents,
            Providers,
            Capabilities,
            Memory)
        {
            CatalogDataRevision = CatalogDataRevision,
            AgentTeams = AgentTeams,
            StarterTeamImports = StarterTeamImports,
            AgentPackageImportOperations = AgentPackageImportOperations,
            AgentExternalBindings = AgentExternalBindings,
            RemoteTemplateBindings = RemoteTemplateBindings,
            AgentExternalProvisioningOperations = AgentExternalProvisioningOperations,
            AgentDecisionDataPolicyReceipts = AgentDecisionDataPolicyReceipts
        };
    }

    public SandboxWorkspaceExecutionState ToExecutionState()
    {
        return new SandboxWorkspaceExecutionState(
            Version,
            ChatSessions,
            ExecutionLog,
            Metrics)
        {
            ExecutionRuns = ExecutionRuns,
            ExecutionApprovals = ExecutionApprovals,
            ExecutionArtifacts = ExecutionArtifacts,
            ExecutionWorkflowCheckpoints = ExecutionWorkflowCheckpoints,
            ToolExecutionReceipts = ToolExecutionReceipts,
            ProviderUsageObservations = ProviderUsageObservations
        };
    }

    public static SandboxWorkspaceDocument Combine(
        SandboxWorkspaceCatalog catalog,
        SandboxWorkspaceExecutionState executionState)
    {
        var version = string.IsNullOrWhiteSpace(catalog.Version)
            ? executionState.Version
            : catalog.Version;

        return new SandboxWorkspaceDocument(
            Version: string.IsNullOrWhiteSpace(version) ? "1.0" : version,
            Agents: catalog.Agents,
            Providers: catalog.Providers,
            Capabilities: catalog.Capabilities,
            ChatSessions: executionState.ChatSessions,
            ExecutionLog: executionState.ExecutionLog,
            Metrics: executionState.Metrics,
            Memory: catalog.Memory)
        {
            CatalogDataRevision = catalog.CatalogDataRevision,
            AgentTeams = catalog.AgentTeams,
            StarterTeamImports = catalog.StarterTeamImports,
            AgentPackageImportOperations = catalog.AgentPackageImportOperations,
            AgentExternalBindings = catalog.AgentExternalBindings,
            RemoteTemplateBindings = catalog.RemoteTemplateBindings,
            AgentExternalProvisioningOperations = catalog.AgentExternalProvisioningOperations,
            AgentDecisionDataPolicyReceipts = catalog.AgentDecisionDataPolicyReceipts,
            ExecutionRuns = executionState.ExecutionRuns,
            ExecutionApprovals = executionState.ExecutionApprovals,
            ExecutionArtifacts = executionState.ExecutionArtifacts,
            ExecutionWorkflowCheckpoints = executionState.ExecutionWorkflowCheckpoints,
            ToolExecutionReceipts = executionState.ToolExecutionReceipts,
            ProviderUsageObservations = executionState.ProviderUsageObservations
        };
    }
}

public sealed record StarterTeamImport(string TeamKey, string PackVersion, Guid? ProviderId, string Model);

public sealed record SandboxWorkspaceCatalog(
    string Version,
    IReadOnlyList<AgentDefinition> Agents,
    IReadOnlyList<ProviderProfile> Providers,
    IReadOnlyList<CapabilityCatalogItem> Capabilities,
    IReadOnlyList<AgentMemoryRecord> Memory)
{
    public CatalogDataRevision CatalogDataRevision { get; init; }
    public IReadOnlyList<AgentTeamDefinition> AgentTeams { get; init; } = [];

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<StarterTeamImport>? StarterTeamImports { get; init; }
    public IReadOnlyList<AgentPackageImportOperationRecord> AgentPackageImportOperations { get; init; } = [];
    public IReadOnlyList<AgentExternalBindingRecord> AgentExternalBindings { get; init; } = [];
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<RemoteAgentTemplateBinding>? RemoteTemplateBindings { get; init; }
    public IReadOnlyList<AgentExternalProvisioningOperationRecord> AgentExternalProvisioningOperations { get; init; } = [];

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AgentDecisionDataPolicyReceiptLog? AgentDecisionDataPolicyReceipts { get; init; }

    public static SandboxWorkspaceCatalog Empty { get; } = new(
        Version: "1.0",
        Agents: [],
        Providers: [],
        Capabilities: [],
        Memory: []);
}

public sealed record SandboxWorkspaceExecutionState(
    string Version,
    IReadOnlyList<ChatSessionRecord> ChatSessions,
    IReadOnlyList<ExecutionLogEntry> ExecutionLog,
    IReadOnlyList<AgentRunMetric> Metrics)
{
    public IReadOnlyList<ExecutionRunRecord> ExecutionRuns { get; init; } = [];
    public IReadOnlyList<ExecutionApprovalRecord> ExecutionApprovals { get; init; } = [];
    public IReadOnlyList<ExecutionArtifactRecord> ExecutionArtifacts { get; init; } = [];
    public IReadOnlyList<ExecutionWorkflowCheckpointRecord> ExecutionWorkflowCheckpoints { get; init; } = [];
    public IReadOnlyList<ToolExecutionReceiptRecord> ToolExecutionReceipts { get; init; } = [];
    public IReadOnlyList<ProviderUsageObservation> ProviderUsageObservations { get; init; } = [];

    public static SandboxWorkspaceExecutionState Empty { get; } = new(
        Version: "1.0",
        ChatSessions: [],
        ExecutionLog: [],
        Metrics: []);
}

public sealed record SandboxWorkspaceExecutionSummary(
    int SessionCount,
    int ActiveRuns,
    int FailedRuns);

public sealed record AgentProviderUsageEvidence(
    string Version,
    IReadOnlyList<ExecutionRunRecord> ExecutionRuns,
    IReadOnlyList<ProviderUsageObservation> ProviderUsageObservations)
{
    public static AgentProviderUsageEvidence Empty { get; } = new("1.0", [], []);
}

public sealed record SandboxDashboardSnapshot(
    int AgentCount,
    int TemplateCount,
    int ProviderCount,
    int CapabilityCount,
    int SessionCount,
    int MemoryCount,
    int ActiveRuns,
    int FailedRuns,
    ExecutionBoundaryDescriptor ToolExecutionBoundary);

public sealed record SelectOption(string Value, string Text);
