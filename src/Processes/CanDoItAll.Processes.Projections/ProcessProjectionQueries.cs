using CanDoItAll.Processes.Abstractions;

namespace CanDoItAll.Processes.Projections;

public sealed record ProcessProjectionProjectBinding {
    public ProcessProjectionProjectBinding(Guid databaseProfileId, Guid projectId, Guid lifetimeId) {
        if (databaseProfileId == Guid.Empty || projectId == Guid.Empty || lifetimeId == Guid.Empty) {
            throw new ArgumentException("A Process project projection requires a complete profile, project and lifetime binding.");
        }
        DatabaseProfileId = databaseProfileId;
        ProjectId = projectId;
        LifetimeId = lifetimeId;
    }

    public Guid DatabaseProfileId { get; }
    public Guid ProjectId { get; }
    public Guid LifetimeId { get; }
}

public sealed record ProcessLiveProcessesQuery(
    DateTimeOffset NowUtc,
    TimeSpan Window,
    int Take,
    ProcessLiveProcessesLoadOptions? LoadOptions = null,
    ProcessProjectionProjectBinding? ProjectBinding = null,
    ProcessDefinitionId? DefinitionId = null);

public sealed record ProcessLiveProcessesLoadOptions
{
    public static ProcessLiveProcessesLoadOptions Full { get; } = new();

    public static ProcessLiveProcessesLoadOptions SnapshotOnly { get; } = new()
    {
        IncludeAttentionReconciliation = false,
        IncludeOperatorActions = false,
        IncludeCurrentSteps = false,
        IncludeChildRunWaits = false,
        IncludeDiagnostics = false
    };

    public bool IncludeAttentionReconciliation { get; init; } = true;

    public bool IncludeOperatorActions { get; init; } = true;

    public bool IncludeCurrentSteps { get; init; } = true;

    public bool IncludeChildRunWaits { get; init; } = true;

    public bool IncludeDiagnostics { get; init; } = true;
}

public sealed record ProcessLiveProcessesResult(
    IReadOnlyList<ProcessLiveProcessSnapshot> Runs,
    ProcessProjectionFreshness? Freshness)
{
    public IReadOnlyList<ProcessLiveProcessSnapshot>? ReusableRuns { get; init; }
}

public sealed record ProcessRunHistoryQuery(
    ProcessRunId? RunId,
    DateTimeOffset FromUtc,
    DateTimeOffset ToUtc,
    int Take,
    int Skip = 0,
    ProcessProjectionProjectBinding? ProjectBinding = null,
    ProcessDefinitionId? DefinitionId = null);

public sealed record ProcessRunHistoryResult(
    IReadOnlyList<ProcessTimelineEventProjection> Events,
    ProcessProjectionFreshness? Freshness,
    bool HasMoreEvents = false);

public sealed record ProcessRunDetailQuery(ProcessRunId RunId);

public sealed record ProcessRuntimeWorkspaceQuery(
    DateTimeOffset NowUtc,
    TimeSpan Window,
    int EventPage,
    int EventPageSize,
    int TakeRuns,
    ProcessRunId? SelectedRunId,
    bool AutoSelectRun = true,
    ProcessRuntimeWorkspaceLoadOptions? LoadOptions = null)
{
    public IReadOnlyList<ProcessLiveProcessSnapshot>? PreviouslyLoadedRuns { get; init; }

    public ProcessDefinitionId? DefinitionId { get; init; }
    public ProcessProjectionProjectBinding? ProjectBinding { get; init; }
}

public sealed record ProcessRuntimeWorkspaceLoadOptions
{
    public static ProcessRuntimeWorkspaceLoadOptions Full { get; } = new();

    public static ProcessRuntimeWorkspaceLoadOptions ListOnly { get; } = new()
    {
        LiveProcesses = ProcessLiveProcessesLoadOptions.SnapshotOnly,
        IncludeSelectedRun = false,
        IncludeRunRecord = false,
        IncludeHistory = false,
        IncludeMetricHistory = false,
        IncludeActiveAgents = false,
        IncludeUsageTelemetry = false
    };

    public ProcessLiveProcessesLoadOptions LiveProcesses { get; init; } = ProcessLiveProcessesLoadOptions.Full;

    public bool IncludeSelectedRun { get; init; } = true;

    public bool IncludeRunRecord { get; init; } = true;

    public bool IncludeRunRecordFacts { get; init; }

    public bool IncludeHistory { get; init; } = true;

    public bool IncludeMetricHistory { get; init; } = true;

    public bool IncludeActiveAgents { get; init; } = true;

    public bool IncludeUsageTelemetry { get; init; } = true;
}

public sealed record ProcessRuntimeWorkspaceResult(
    IReadOnlyList<ProcessLiveProcessSnapshot> Runs,
    ProcessRunDetailProjection? SelectedRun,
    IReadOnlyList<ProcessTimelineEventProjection> Events,
    IReadOnlyList<ProcessTimelineEventProjection> MetricEvents,
    bool HasMoreEvents,
    IReadOnlyList<ProcessRuntimeActiveAgentProjection> ActiveAgents,
    ProcessProjectionFreshness? Freshness)
{
    public ProcessRunRecord? SelectedRunRecord { get; init; }

    public IReadOnlySet<ProcessRunId>? ProjectRunIds { get; init; }

    public IReadOnlyList<ProcessLiveProcessSnapshot>? ReusableRuns { get; init; }

    public ProcessWorkspaceProvenanceVector Provenance { get; init; } =
        ProcessWorkspaceProvenanceVector.Empty;
}

public sealed record ProcessProjectionHistoryQuery(
    ProcessProjectorName ProjectorName,
    ProcessRunId? RunId,
    DateTimeOffset FromUtc,
    DateTimeOffset ToUtc,
    int Take,
    long? AfterGlobalSequence = null,
    int Skip = 0,
    ProcessProjectionProjectBinding? ProjectBinding = null,
    ProcessDefinitionId? DefinitionId = null);
