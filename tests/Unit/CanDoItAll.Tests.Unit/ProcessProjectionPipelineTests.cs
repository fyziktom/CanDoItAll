using System.Collections.Immutable;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Processes.Application;
using CanDoItAll.Processes.Abstractions;
using CanDoItAll.Processes.Contracts;
using CanDoItAll.Processes.Core;
using CanDoItAll.Processes.Drivers.Abstractions;
using CanDoItAll.Processes.Persistence;
using CanDoItAll.Processes.Projections;
using CanDoItAll.Processes.Runtime;
using CanDoItAll.Processes.Templates;
using Microsoft.EntityFrameworkCore;

namespace CanDoItAll.Tests.Unit.Processes;

public sealed class ProcessProjectionPipelineTests
{
    private static readonly DateTimeOffset Now = new(2026, 6, 15, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(ProcessProjectedRunStatus.Active, true)]
    [InlineData(ProcessProjectedRunStatus.NeedsAttention, true)]
    [InlineData(ProcessProjectedRunStatus.Completed, false)]
    public async Task Live_window_keeps_unfinished_runs_visible(ProcessProjectedRunStatus status, bool expectedVisible) {
        await using var dbContext = CreateDbContext();
        var store = new EfProcessProjectionStore(dbContext);
        var eventType = status switch {
            ProcessProjectedRunStatus.Active => ProcessRuntimeEventTypes.ProcessRunActivated,
            ProcessProjectedRunStatus.NeedsAttention => ProcessRuntimeEventTypes.ProcessRunBlocked,
            _ => ProcessRuntimeEventTypes.ProcessRunCompleted
        };
        await ProjectAsync(store, StoredEvent(1, ProcessRunId.New(), eventType, Now.AddDays(-2)), 1);
        var service = new ProcessRuntimeProjectionQueryService(store, ProcessProjectionJsonCodec.Default,
            new FixedProcessProjectionClock(Now));

        var result = await service.GetLiveProcessesAsync(new(Now, TimeSpan.FromHours(1), 10,
            ProcessLiveProcessesLoadOptions.SnapshotOnly));

        Assert.Equal(expectedVisible ? 1 : 0, result.Runs.Count);
        Assert.All(result.Runs, run => Assert.Equal(status, run.Status));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Runtime_workspace_keeps_explicit_run_outside_window_and_list_limit(bool reuseList) {
        await using var dbContext = CreateDbContext();
        var store = new EfProcessProjectionStore(dbContext);
        var selectedRunId = ProcessRunId.New();
        var recentRunId = ProcessRunId.New();
        await ProjectAsync(store, StoredEvent(1, selectedRunId, ProcessRuntimeEventTypes.ProcessRunCompleted, Now.AddDays(-2)), 1);
        await ProjectAsync(store, StoredEvent(2, recentRunId, ProcessRuntimeEventTypes.ProcessRunCompleted, Now.AddMinutes(-1)), 2);
        var service = new ProcessRuntimeProjectionQueryService(store, ProcessProjectionJsonCodec.Default,
            new FixedProcessProjectionClock(Now));
        var recent = await service.GetLiveProcessesAsync(new(Now, TimeSpan.FromHours(1), 1,
            ProcessLiveProcessesLoadOptions.SnapshotOnly));

        var result = await service.GetRuntimeWorkspaceAsync(new(Now, TimeSpan.FromHours(1), 0, 10, 1,
            selectedRunId, LoadOptions: ProcessRuntimeWorkspaceLoadOptions.ListOnly) {
            PreviouslyLoadedRuns = reuseList ? recent.ReusableRuns : null
        });

        Assert.Equal(2, result.Runs.Count);
        Assert.Contains(result.Runs, run => run.RunId == recentRunId);
        Assert.Contains(result.Runs, run => run.RunId == selectedRunId && run.Status == ProcessProjectedRunStatus.Completed);
        Assert.Equal(2, result.ReusableRuns?.Count);
    }

    [Fact]
    public async Task Replay_worker_projects_live_history_run_detail_and_offsets()
    {
        await using var dbContext = CreateDbContext();
        var store = new EfProcessProjectionStore(dbContext);
        var runId = ProcessRunId.New();
        var replay = new RecordingRuntimeEventReplayStore(
            StoredEvent(1, runId, ProcessRuntimeEventTypes.ProcessRunActivated, Now.AddMinutes(-5)),
            StoredEvent(2, runId, ProcessRuntimeEventTypes.StepRunning, Now.AddMinutes(-4)));
        var clock = new FixedProcessProjectionClock(Now);
        var projector = new ProcessRuntimeProjectionProjector(
            store,
            ProcessProjectionJsonCodec.Default,
            clock,
            new EfProcessRunRecordStore(dbContext));
        var worker = new ProcessProjectionReplayWorker(replay, store, projector, clock);

        var result = await worker.ReplayAsync(new ProcessProjectionReplayRequest(
            ProcessRuntimeProjectionProjector.ProjectorName,
            new ProcessProjectionShardKey("root-alpha"),
            Take: 10,
            LatestKnownGlobalSequence: 2));
        var query = new ProcessRuntimeProjectionQueryService(store, ProcessProjectionJsonCodec.Default, clock);
        var live = await query.GetLiveProcessesAsync(new ProcessLiveProcessesQuery(Now, TimeSpan.FromHours(1), Take: 10));
        var history = await query.GetRunHistoryAsync(new ProcessRunHistoryQuery(runId, Now.AddHours(-1), Now, Take: 10));
        var detail = await query.GetRunDetailAsync(new ProcessRunDetailQuery(runId));
        var offset = await store.LoadOffsetAsync(ProcessRuntimeProjectionProjector.ProjectorName, new ProcessProjectionShardKey("root-alpha"));

        Assert.Equal(ProcessProjectionReplayStatus.Completed, result.Status);
        Assert.Equal(2, result.ProcessedCount);
        Assert.NotNull(offset);
        Assert.Equal(2, offset.GlobalSequence);
        var run = Assert.Single(live.Runs);
        Assert.Equal(runId, run.RunId);
        Assert.True(run.IsActive);
        Assert.Equal(ProcessProjectedRunStatus.Active, run.Status);
        Assert.Equal(2, run.Freshness.SourceGlobalSequence);
        Assert.Equal(0, run.Freshness.Lag.BacklogEventCount);
        Assert.Equal([1, 2], history.Events.Select(runtimeEvent => runtimeEvent.GlobalSequence));
        Assert.NotNull(detail);
        Assert.Equal(runId, detail.RunId);
        Assert.Equal(ProcessProjectedRunStatus.Active, detail.Status);
    }

    [Theory]
    [InlineData(ProcessRunDisposition.Succeeded)]
    [InlineData(ProcessRunDisposition.Failed)]
    [InlineData(ProcessRunDisposition.Cancelled)]
    [InlineData(ProcessRunDisposition.Blocked)]
    public async Task Runtime_projector_reportable_run_event_seeds_current_run_record(
        ProcessRunDisposition expectedDisposition)
    {
        await using var dbContext = CreateDbContext();
        var projectionStore = new EfProcessProjectionStore(dbContext);
        var runRecordStore = new EfProcessRunRecordStore(dbContext);
        var projector = new ProcessRuntimeProjectionProjector(
            projectionStore,
            ProcessProjectionJsonCodec.Default,
            new FixedProcessProjectionClock(Now),
            runRecordStore);
        var runId = ProcessRunId.New();
        var endedAtUtc = Now.AddMinutes(-1);
        var eventType = expectedDisposition switch
        {
            ProcessRunDisposition.Succeeded => ProcessRuntimeEventTypes.ProcessRunCompleted,
            ProcessRunDisposition.Failed => ProcessRuntimeEventTypes.ProcessRunFailed,
            ProcessRunDisposition.Cancelled => ProcessRuntimeEventTypes.ProcessRunCancelled,
            ProcessRunDisposition.Blocked => ProcessRuntimeEventTypes.ProcessRunBlocked,
            _ => throw new ArgumentOutOfRangeException(nameof(expectedDisposition))
        };

        await projector.ProjectAsync(
            StoredEvent(1, runId, eventType, endedAtUtc),
            new ProcessProjectionExecutionContext(
                new ProcessProjectionShardKey("root-alpha"),
                Now,
                LatestKnownGlobalSequence: 1));

        var record = Assert.IsType<ProcessRunRecord>(await runRecordStore.GetAsync(runId));
        Assert.Equal(runId, record.Summary.Identity.RunId);
        Assert.Equal(runId, record.Summary.Identity.RootRunId);
        Assert.Equal(expectedDisposition, record.Summary.Disposition);
        Assert.Equal(ProcessRunRecordLifecycleState.Current, record.Summary.LifecycleState);
        Assert.Equal(ProcessRunRecordCompleteness.SeedOnly, record.Summary.Completeness);
        Assert.Equal(endedAtUtc, record.Summary.Metrics.EndedAtUtc);
        Assert.Equal(1, record.Summary.SourceGlobalSequence);
        Assert.Equal(1, record.Summary.SourceRootSequence);
    }

    [Fact]
    public async Task Runtime_projector_manager_loop_budget_escalation_does_not_seed_terminal_record()
    {
        await using var dbContext = CreateDbContext();
        var projectionStore = new EfProcessProjectionStore(dbContext);
        var runRecordStore = new EfProcessRunRecordStore(dbContext);
        var projector = new ProcessRuntimeProjectionProjector(
            projectionStore,
            ProcessProjectionJsonCodec.Default,
            new FixedProcessProjectionClock(Now),
            runRecordStore);
        var runId = ProcessRunId.New();

        await projector.ProjectAsync(
            StoredEvent(
                1,
                runId,
                ProcessRuntimeEventTypes.ManagerLoopBudgetEscalated,
                Now.AddMinutes(-1)),
            new ProcessProjectionExecutionContext(
                new ProcessProjectionShardKey("root-alpha"),
                Now,
                LatestKnownGlobalSequence: 1));

        Assert.Null(await runRecordStore.GetAsync(runId, includeSuperseded: true));
    }

    [Fact]
    public async Task Runtime_projector_reactivation_supersedes_current_record_and_later_terminal_event_reopens_it()
    {
        await using var dbContext = CreateDbContext();
        var projectionStore = new EfProcessProjectionStore(dbContext);
        var runRecordStore = new EfProcessRunRecordStore(dbContext);
        var projector = new ProcessRuntimeProjectionProjector(
            projectionStore,
            ProcessProjectionJsonCodec.Default,
            new FixedProcessProjectionClock(Now),
            runRecordStore);
        var runId = ProcessRunId.New();
        var blockedAtUtc = Now.AddMinutes(-3);
        var reactivatedAtUtc = Now.AddMinutes(-2);
        var completedAtUtc = Now.AddMinutes(-1);
        var context = new ProcessProjectionExecutionContext(
            new ProcessProjectionShardKey("root-alpha"),
            Now,
            LatestKnownGlobalSequence: 3);

        await projector.ProjectAsync(
            StoredEvent(1, runId, ProcessRuntimeEventTypes.ProcessRunBlocked, blockedAtUtc),
            context);

        var blocked = Assert.IsType<ProcessRunRecord>(await runRecordStore.GetAsync(runId));
        Assert.Equal(ProcessRunDisposition.Blocked, blocked.Summary.Disposition);
        Assert.Equal(ProcessRunRecordLifecycleState.Current, blocked.Summary.LifecycleState);

        await projector.ProjectAsync(
            StoredEvent(2, runId, ProcessRuntimeEventTypes.ProcessRunReactivated, reactivatedAtUtc),
            context);

        Assert.Null(await runRecordStore.GetAsync(runId));
        var superseded = Assert.IsType<ProcessRunRecord>(
            await runRecordStore.GetAsync(runId, includeSuperseded: true));
        Assert.Equal(ProcessRunDisposition.Blocked, superseded.Summary.Disposition);
        Assert.Equal(ProcessRunRecordLifecycleState.Superseded, superseded.Summary.LifecycleState);
        Assert.Equal(2, superseded.Summary.SourceGlobalSequence);
        Assert.Equal(2, superseded.Summary.SourceRootSequence);

        await projector.ProjectAsync(
            StoredEvent(3, runId, ProcessRuntimeEventTypes.ProcessRunCompleted, completedAtUtc),
            context);

        var completed = Assert.IsType<ProcessRunRecord>(await runRecordStore.GetAsync(runId));
        Assert.Equal(ProcessRunDisposition.Succeeded, completed.Summary.Disposition);
        Assert.Equal(ProcessRunRecordLifecycleState.Current, completed.Summary.LifecycleState);
        Assert.Equal(ProcessRunRecordCompleteness.SeedOnly, completed.Summary.Completeness);
        Assert.Equal(completedAtUtc, completed.Summary.Metrics.EndedAtUtc);
        Assert.Equal(3, completed.Summary.SourceGlobalSequence);
        Assert.Equal(3, completed.Summary.SourceRootSequence);
    }

    [Fact]
    public async Task Replay_worker_dead_letters_failed_projection_without_advancing_offset()
    {
        await using var dbContext = CreateDbContext();
        var store = new EfProcessProjectionStore(dbContext);
        var runId = ProcessRunId.New();
        var replay = new RecordingRuntimeEventReplayStore(
            StoredEvent(3, runId, ProcessRuntimeEventTypes.StepFailed, Now));
        var worker = new ProcessProjectionReplayWorker(
            replay,
            store,
            new ThrowingRuntimeProjector(new ProcessProjectorName("runtime.throwing")),
            new FixedProcessProjectionClock(Now));

        var result = await worker.ReplayAsync(new ProcessProjectionReplayRequest(
            new ProcessProjectorName("runtime.throwing"),
            new ProcessProjectionShardKey("root-alpha"),
            Take: 10,
            LatestKnownGlobalSequence: 3));
        var offset = await store.LoadOffsetAsync(new ProcessProjectorName("runtime.throwing"), new ProcessProjectionShardKey("root-alpha"));
        var deadLetters = await store.ReadDeadLettersAsync(new ProcessProjectorName("runtime.throwing"), new ProcessProjectionShardKey("root-alpha"), 10);

        Assert.Equal(ProcessProjectionReplayStatus.DeadLettered, result.Status);
        Assert.Equal(0, result.ProcessedCount);
        Assert.Null(offset);
        var deadLetter = Assert.Single(deadLetters);
        Assert.Equal(3, deadLetter.GlobalSequence);
        Assert.Equal("InvalidOperationException", deadLetter.ErrorClass);
    }

    [Fact]
    public async Task Live_last_hour_query_excludes_old_completed_runs()
    {
        await using var dbContext = CreateDbContext();
        var store = new EfProcessProjectionStore(dbContext);
        var runId = ProcessRunId.New();
        await ProjectAsync(
            store,
            StoredEvent(1, runId, ProcessRuntimeEventTypes.ProcessRunCompleted, Now.AddHours(-2)),
            latestKnownGlobalSequence: 1);
        var query = new ProcessRuntimeProjectionQueryService(store, ProcessProjectionJsonCodec.Default, new FixedProcessProjectionClock(Now));

        var live = await query.GetLiveProcessesAsync(new ProcessLiveProcessesQuery(Now, TimeSpan.FromHours(1), Take: 10));

        Assert.Empty(live.Runs);
    }

    [Fact]
    public async Task Live_last_hour_query_keeps_quiet_active_runs_visible()
    {
        await using var dbContext = CreateDbContext();
        var store = new EfProcessProjectionStore(dbContext);
        var runId = ProcessRunId.New();
        await ProjectAsync(
            store,
            StoredEvent(1, runId, ProcessRuntimeEventTypes.StepRunning, Now.AddHours(-2)),
            latestKnownGlobalSequence: 1);
        var query = new ProcessRuntimeProjectionQueryService(store, ProcessProjectionJsonCodec.Default, new FixedProcessProjectionClock(Now));

        var live = await query.GetLiveProcessesAsync(new ProcessLiveProcessesQuery(Now, TimeSpan.FromHours(1), Take: 10));

        Assert.Equal(runId, Assert.Single(live.Runs).RunId);
    }

    [Fact]
    public async Task Live_process_enrichment_batches_runtime_state_and_assignment_reads()
    {
        await using var dbContext = CreateDbContext();
        var projectionStore = new EfProcessProjectionStore(dbContext);
        var runIds = Enumerable.Range(1, 6)
            .Select(_ => ProcessRunId.New())
            .ToArray();
        for (var index = 0; index < runIds.Length; index++)
        {
            await ProjectAsync(
                projectionStore,
                StoredEvent(
                    index + 1,
                    runIds[index],
                    ProcessRuntimeEventTypes.StepRunning,
                    Now.AddMinutes(-index - 1)),
                latestKnownGlobalSequence: runIds.Length);
        }

        var runtimeStateStore = new RecordingBatchRuntimeStateStore(
            runIds.Select(runId => new ProcessRuntimeStateSnapshot(
                runId,
                runId,
                ProcessInstancePlanId.New(),
                "sha256:plan",
                ProcessRuntimeStatus.Active,
                [
                    new ProcessRuntimeStepState(
                        ProcessStepInstanceId.New(),
                        ProcessStepDefinitionId.New(),
                        ProcessRuntimeStepStatus.Failed,
                        IsExecutable: true,
                        AttemptNumber: 1,
                        DependencyStepIds: new HashSet<ProcessStepInstanceId>(),
                        RequiredArtifactSlots: new HashSet<ArtifactSlotId>(),
                        ActiveClaimToken: null,
                        CompletedResultKey: null)
                ],
                [],
                [],
                new HashSet<ArtifactSlotId>(),
                Now.AddMinutes(-1)))
            .ToArray());
        var assignmentStore = new RecordingBatchAssignmentStore();
        var observationReader = new InMemoryObservationReader();
        var query = new ProcessRuntimeProjectionQueryService(
            projectionStore,
            ProcessProjectionJsonCodec.Default,
            new FixedProcessProjectionClock(Now),
            runtimeStateStore,
            assignmentStore,
            observationReader);

        var live = await query.GetLiveProcessesAsync(
            new ProcessLiveProcessesQuery(
                Now,
                TimeSpan.FromHours(1),
                Take: 10));

        Assert.Equal(runIds.Length, live.Runs.Count);
        Assert.Equal(1, runtimeStateStore.LoadManyCallCount);
        Assert.Equal(0, runtimeStateStore.LoadCallCount);
        Assert.Equal(1, assignmentStore.LoadByRunsCallCount);
        Assert.Equal(0, assignmentStore.LoadByRunCallCount);
        Assert.Equal(1, observationReader.CallCount);
    }

    [Fact]
    public async Task Runtime_workspace_projects_active_agents_from_running_step_assignments()
    {
        await using var dbContext = CreateDbContext();
        var store = new EfProcessProjectionStore(dbContext);
        var runId = ProcessRunId.New();
        var planId = ProcessInstancePlanId.New();
        var stepId = ProcessStepInstanceId.New();
        var claimToken = DispatchClaimToken.New();
        await ProjectAsync(
            store,
            StoredEvent(1, runId, ProcessRuntimeEventTypes.StepRunning, Now.AddMinutes(-5)),
            latestKnownGlobalSequence: 1);
        var state = new ProcessRuntimeStateSnapshot(
            runId,
            runId,
            planId,
            "sha256:plan",
            ProcessRuntimeStatus.Active,
            [
                new ProcessRuntimeStepState(
                    stepId,
                    ProcessStepDefinitionId.New(),
                    ProcessRuntimeStepStatus.Running,
                    IsExecutable: true,
                    AttemptNumber: 1,
                    DependencyStepIds: new HashSet<ProcessStepInstanceId>(),
                    RequiredArtifactSlots: new HashSet<ArtifactSlotId>(),
                    claimToken,
                    CompletedResultKey: null)
            ],
            [
                new DispatchClaimState(
                    claimToken,
                    stepId,
                    new DispatcherOwnerId("unit-test-dispatcher"),
                    DispatchClaimStatus.Claimed,
                    AttemptNumber: 1,
                    Now.AddMinutes(-5),
                    Now.AddMinutes(25),
                    RenewedAtUtc: null,
                    ResultIdempotencyKey: null)
            ],
            [],
            new HashSet<ArtifactSlotId>(),
            Now.AddMinutes(-1));
        var assignment = new ProcessRuntimeStepAssignment(
            runId,
            planId,
            stepId,
            "implementation",
            "lead-engineer",
            "lead-engineer",
            "Lead engineer",
            ProcessLaunchExecutorKinds.Agent,
            "agent-dotnet-developer",
            ".NET Developer",
            "Implement the selected slice.",
            "sha256:readiness",
            "Matched role and workspace tool readiness.",
            [],
            [],
            [ProcessOperationContractNames.MutateProductTarget, ProcessOperationContractNames.RunValidation],
            ProcessOperationContractNames.ExternalProductTargetMutable,
            new Dictionary<string, string>(),
            BranchGate: null,
            Now.AddMinutes(-6));
        var query = new ProcessRuntimeProjectionQueryService(
            store,
            ProcessProjectionJsonCodec.Default,
            new FixedProcessProjectionClock(Now),
            new InMemoryRuntimeStateStore(state),
            new InMemoryAssignmentStore([assignment]));

        var workspace = await query.GetRuntimeWorkspaceAsync(new ProcessRuntimeWorkspaceQuery(
            Now,
            TimeSpan.FromHours(1),
            EventPage: 0,
            EventPageSize: 10,
            TakeRuns: 10,
            SelectedRunId: null));

        var activeAgent = Assert.Single(workspace.ActiveAgents);
        Assert.Equal(runId.Value, activeAgent.RunId);
        Assert.Equal(stepId.Value, activeAgent.StepInstanceId);
        Assert.Equal("implementation", activeAgent.StepKey);
        Assert.Equal("lead-engineer", activeAgent.RoleKey);
        Assert.Equal(".NET Developer", activeAgent.ExecutorDisplayName);
        Assert.Equal(ProcessRuntimeStepStatus.Running.ToString(), activeAgent.Status);
        Assert.True(activeAgent.IsWorking);
        Assert.False(activeAgent.IsLeaseExpired);
        Assert.Equal(Now.AddMinutes(-5), activeAgent.ClaimedAtUtc);
        Assert.Equal(Now.AddMinutes(25), activeAgent.LeaseExpiresAtUtc);
        var run = Assert.Single(workspace.Runs);
        Assert.Equal(1, run.ExecutableStepCount);
        Assert.Equal(0, run.CompletedStepCount);
        Assert.Equal(0, run.TerminalStepCount);
        Assert.Equal("0 of 1 executable steps complete", run.ProgressLabel);
    }

    [Fact]
    public async Task Live_process_query_enriches_run_metadata_from_launch_variables()
    {
        await using var dbContext = CreateDbContext();
        var store = new EfProcessProjectionStore(dbContext);
        var runId = ProcessRunId.New();
        var parentRunId = ProcessRunId.New();
        var planId = ProcessInstancePlanId.New();
        var stepId = ProcessStepInstanceId.New();
        var parentStepId = ProcessStepInstanceId.New();
        var claimToken = DispatchClaimToken.New();
        var projectId = Guid.Parse("11111111-2222-3333-4444-555555555555");
        await ProjectAsync(
            store,
            StoredEvent(1, runId, ProcessRuntimeEventTypes.StepRunning, Now.AddMinutes(-5)),
            latestKnownGlobalSequence: 1);
        var state = new ProcessRuntimeStateSnapshot(
            runId,
            runId,
            planId,
            "sha256:plan",
            ProcessRuntimeStatus.Active,
            [
                CreateStepState(stepId, claimToken)
            ],
            [
                CreateClaim(stepId, claimToken, Now.AddMinutes(-1), Now.AddMinutes(29))
            ],
            [],
            new HashSet<ArtifactSlotId>(),
            Now.AddMinutes(-1));
        var assignment = CreateAssignment(
            runId,
            planId,
            stepId,
            "implementation",
            ".NET Developer") with
        {
            LaunchVariables = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [ProcessRuntimeLaunchVariables.ProjectId] = projectId.ToString("D"),
                [ProcessRuntimeLaunchVariables.ProjectName] = "Apollo Delivery",
                [ProcessRuntimeLaunchVariables.ParentProcessRunId] = parentRunId.Value.ToString("D"),
                [ProcessRuntimeLaunchVariables.ParentProcessStepId] = parentStepId.Value.ToString("D"),
                [ProcessRuntimeLaunchVariables.ProcessDefinitionName] = "Project-scoped implementation subprocess"
            }
        };
        var query = new ProcessRuntimeProjectionQueryService(
            store,
            ProcessProjectionJsonCodec.Default,
            new FixedProcessProjectionClock(Now),
            new InMemoryRuntimeStateStore(state),
            new InMemoryAssignmentStore([assignment]));

        var live = await query.GetLiveProcessesAsync(new ProcessLiveProcessesQuery(Now, TimeSpan.FromHours(1), Take: 10));

        var run = Assert.Single(live.Runs);
        Assert.Equal(projectId, run.ProjectId);
        Assert.Equal("Apollo Delivery", run.ProjectName);
        Assert.True(run.IsSubprocess);
        Assert.Equal("Project-scoped implementation subprocess", run.ProcessName);
    }

    [Fact]
    public async Task Runtime_workspace_list_only_skips_detail_history_metrics_and_runtime_enrichment()
    {
        await using var dbContext = CreateDbContext();
        var store = new EfProcessProjectionStore(dbContext);
        var runId = ProcessRunId.New();
        await ProjectAsync(
            store,
            StoredEvent(1, runId, ProcessRuntimeEventTypes.StepRunning, Now.AddMinutes(-5)),
            latestKnownGlobalSequence: 1);
        var countingStore = new CountingProjectionStore(store);
        var query = new ProcessRuntimeProjectionQueryService(
            countingStore,
            ProcessProjectionJsonCodec.Default,
            new FixedProcessProjectionClock(Now),
            new ThrowingRuntimeStateStore(),
            new ThrowingAssignmentStore(),
            new ThrowingObservationReader());

        var workspaceQuery = new ProcessRuntimeWorkspaceQuery(
            Now,
            TimeSpan.FromHours(1),
            EventPage: 0,
            EventPageSize: 10,
            TakeRuns: 10,
            runId,
            AutoSelectRun: true,
            ProcessRuntimeWorkspaceLoadOptions.ListOnly);
        var workspace = await query.GetRuntimeWorkspaceAsync(workspaceQuery);

        var run = Assert.Single(workspace.Runs);
        Assert.Equal(runId, run.RunId);
        Assert.Null(workspace.SelectedRun);
        Assert.Empty(workspace.Events);
        Assert.Empty(workspace.MetricEvents);
        Assert.Empty(workspace.ActiveAgents);
        Assert.Equal(1, countingStore.ReadSnapshotsCallCount);
        Assert.Equal(20, countingStore.LastReadSnapshotsTake);
        Assert.Equal(0, countingStore.LoadSnapshotCallCount);
        Assert.Equal(0, countingStore.ReadHistoryCallCount);
        Assert.NotNull(workspace.ReusableRuns);

        var reusedWorkspace = await query.GetRuntimeWorkspaceAsync(workspaceQuery with
        {
            PreviouslyLoadedRuns = workspace.ReusableRuns
        });

        Assert.Single(reusedWorkspace.Runs);
        Assert.Equal(1, countingStore.ReadSnapshotsCallCount);
        Assert.Equal(0, countingStore.LoadSnapshotCallCount);
        Assert.Equal(0, countingStore.LoadSnapshotsCallCount);
        Assert.Equal(0, countingStore.ReadHistoryCallCount);
        Assert.Equal(
            ProcessProjectionComponentSource.ReusedRuntimeProjection,
            reusedWorkspace.Provenance.LiveRuns.Source);
    }

    [Fact]
    public async Task Runtime_workspace_provenance_distinguishes_requested_no_data_from_not_requested()
    {
        var store = new ProvenanceProjectionStore();
        var service = new ProcessRuntimeProjectionQueryService(
            store,
            ProcessProjectionJsonCodec.Default,
            new FixedProcessProjectionClock(Now));
        var full = await service.GetRuntimeWorkspaceAsync(new ProcessRuntimeWorkspaceQuery(
            Now,
            TimeSpan.FromHours(1),
            EventPage: 0,
            EventPageSize: 10,
            TakeRuns: 10,
            SelectedRunId: null));
        var listOnly = await service.GetRuntimeWorkspaceAsync(new ProcessRuntimeWorkspaceQuery(
            Now,
            TimeSpan.FromHours(1),
            EventPage: 0,
            EventPageSize: 10,
            TakeRuns: 10,
            SelectedRunId: null,
            LoadOptions: ProcessRuntimeWorkspaceLoadOptions.ListOnly));

        Assert.Equal(ProcessProjectionComponentState.Absent, full.Provenance.LiveRuns.State);
        Assert.Equal(ProcessProjectionComponentAbsenceReason.NoData, full.Provenance.LiveRuns.AbsenceReason);
        Assert.Equal(ProcessProjectionComponentState.Absent, full.Provenance.SelectedRunDetail.State);
        Assert.Equal(ProcessProjectionComponentAbsenceReason.NoSelection, full.Provenance.SelectedRunDetail.AbsenceReason);
        Assert.Equal(ProcessProjectionComponentState.Absent, full.Provenance.SelectedRunRecord.State);
        Assert.Equal(ProcessProjectionComponentAbsenceReason.NoSelection, full.Provenance.SelectedRunRecord.AbsenceReason);
        Assert.Equal(ProcessProjectionComponentState.Absent, full.Provenance.HistoryPage.State);
        Assert.Equal(ProcessProjectionComponentState.Absent, full.Provenance.MetricHistory.State);
        Assert.Equal(ProcessProjectionComponentState.Absent, full.Provenance.ActiveAgents.State);
        Assert.NotNull(full.Provenance.HistoryPage.ContentFingerprint);
        Assert.NotNull(full.Provenance.MetricHistory.ContentFingerprint);

        Assert.Equal(ProcessProjectionComponentState.NotRequested, listOnly.Provenance.SelectedRunDetail.State);
        Assert.Equal(ProcessProjectionComponentState.NotRequested, listOnly.Provenance.SelectedRunRecord.State);
        Assert.Equal(ProcessProjectionComponentState.NotRequested, listOnly.Provenance.HistoryPage.State);
        Assert.Equal(ProcessProjectionComponentState.NotRequested, listOnly.Provenance.MetricHistory.State);
        Assert.Equal(ProcessProjectionComponentState.NotRequested, listOnly.Provenance.ActiveAgents.State);
        Assert.Equal(
            ProcessProjectionComponentAbsenceReason.LoadOptionDisabled,
            listOnly.Provenance.HistoryPage.AbsenceReason);
    }

    [Fact]
    public async Task Runtime_workspace_provenance_preserves_each_source_freshness_before_aggregate_maximum()
    {
        var runId = ProcessRunId.New();
        var liveFreshness = CreateProvenanceFreshness(sourceSequence: 90, latestSequence: 100);
        var detailFreshness = CreateProvenanceFreshness(sourceSequence: 40, latestSequence: 45);
        var liveRun = CreateProvenanceLiveRun(runId, liveFreshness);
        var detail = new ProcessRunDetailProjection(
            runId,
            runId,
            ProcessProjectedRunStatus.Active,
            Now.AddMinutes(-15),
            Now.AddMinutes(-1),
            detailFreshness,
            []);
        var pageEvent = CreateProvenanceTimelineEvent(runId, globalSequence: 12, Now.AddMinutes(-4));
        var metricEvent = CreateProvenanceTimelineEvent(runId, globalSequence: 25, Now.AddMinutes(-3));
        var store = new ProvenanceProjectionStore(liveRun, detail, [pageEvent], [metricEvent]);
        var service = new ProcessRuntimeProjectionQueryService(
            store,
            ProcessProjectionJsonCodec.Default,
            new FixedProcessProjectionClock(Now));

        var result = await service.GetRuntimeWorkspaceAsync(new ProcessRuntimeWorkspaceQuery(
            Now,
            TimeSpan.FromHours(1),
            EventPage: 5_001,
            EventPageSize: 2,
            TakeRuns: 10,
            runId,
            LoadOptions: new ProcessRuntimeWorkspaceLoadOptions
            {
                LiveProcesses = ProcessLiveProcessesLoadOptions.SnapshotOnly,
                IncludeRunRecord = false,
                IncludeActiveAgents = false,
                IncludeUsageTelemetry = false
            }));

        Assert.Equal(90, result.Freshness?.SourceGlobalSequence);
        Assert.Equal(90, result.Provenance.LiveRuns.Freshness?.SourceGlobalSequence);
        Assert.Equal(40, result.Provenance.SelectedRunDetail.Freshness?.SourceGlobalSequence);
        Assert.Equal(12, result.Provenance.HistoryPage.Freshness?.SourceGlobalSequence);
        Assert.Equal(25, result.Provenance.MetricHistory.Freshness?.SourceGlobalSequence);
        Assert.Equal(10, result.Provenance.LiveRuns.Freshness?.Lag.BacklogEventCount);
        Assert.Equal(5, result.Provenance.SelectedRunDetail.Freshness?.Lag.BacklogEventCount);
        Assert.Equal(ProcessProjectionComponentState.NotRequested, result.Provenance.SelectedRunRecord.State);
        Assert.Equal(
            ProcessProjectionComponentAbsenceReason.LoadOptionDisabled,
            result.Provenance.SelectedRunRecord.AbsenceReason);
        Assert.Equal(1, store.ReadSnapshotsCallCount);
        Assert.Equal(1, store.LoadSnapshotCallCount);
        Assert.Equal(0, store.LoadSnapshotsCallCount);
        Assert.Equal(2, store.ReadHistoryCallCount);
    }

    [Fact]
    public async Task Runtime_workspace_reused_live_runs_are_deep_copied_and_identified()
    {
        var runId = ProcessRunId.New();
        var recentEvents = new List<ProcessLiveRunEventProjection>
        {
            new(
                RuntimeEventId.New(),
                GlobalSequence: 7,
                runId,
                runId,
                ProcessRuntimeEventTypes.StepRunning.Value,
                Now.AddMinutes(-2),
                ProcessProjectedSensitivity.Normal,
                "Step is running.",
                RestrictedDiagnosticReference: null)
        };
        var inputRuns = new List<ProcessLiveProcessSnapshot>
        {
            CreateProvenanceLiveRun(
                runId,
                CreateProvenanceFreshness(sourceSequence: 7, latestSequence: 9),
                recentEvents)
        };
        var service = new ProcessRuntimeProjectionQueryService(
            new ProvenanceProjectionStore(),
            ProcessProjectionJsonCodec.Default,
            new FixedProcessProjectionClock(Now));

        var result = await service.GetRuntimeWorkspaceAsync(new ProcessRuntimeWorkspaceQuery(
            Now,
            TimeSpan.FromHours(1),
            EventPage: 0,
            EventPageSize: 10,
            TakeRuns: 10,
            runId,
            LoadOptions: ProcessRuntimeWorkspaceLoadOptions.ListOnly)
        {
            PreviouslyLoadedRuns = inputRuns
        });
        var retainedFingerprint = result.Provenance.LiveRuns.ContentFingerprint;

        recentEvents.Add(new ProcessLiveRunEventProjection(
            RuntimeEventId.New(),
            GlobalSequence: 8,
            runId,
            runId,
            ProcessRuntimeEventTypes.StepCompleted.Value,
            Now.AddMinutes(-1),
            ProcessProjectedSensitivity.Normal,
            "Step completed.",
            RestrictedDiagnosticReference: null));
        inputRuns.Clear();

        Assert.Equal(ProcessProjectionComponentState.Present, result.Provenance.LiveRuns.State);
        Assert.Equal(ProcessProjectionComponentSource.ReusedRuntimeProjection, result.Provenance.LiveRuns.Source);
        Assert.Equal(7, result.Provenance.LiveRuns.Freshness?.SourceGlobalSequence);
        Assert.Equal(retainedFingerprint, result.Provenance.LiveRuns.ContentFingerprint);
        Assert.Single(result.Runs);
        Assert.Single(result.Runs[0].RecentEvents);
        Assert.IsType<ImmutableArray<ProcessLiveProcessSnapshot>>(result.Runs);
        Assert.IsType<ImmutableArray<ProcessLiveRunEventProjection>>(result.Runs[0].RecentEvents);
        Assert.IsType<ImmutableArray<ProcessIncidentProjection>>(result.Runs[0].Incidents);
    }

    [Fact]
    public async Task Selected_run_detail_fingerprint_binds_safe_events_but_not_diagnostic_payloads()
    {
        var runId = ProcessRunId.New();
        var freshness = CreateProvenanceFreshness(sourceSequence: 7, latestSequence: 9);
        var recentEvent = new ProcessLiveRunEventProjection(
            RuntimeEventId.New(),
            GlobalSequence: 7,
            runId,
            runId,
            ProcessRuntimeEventTypes.StepRunning.Value,
            Now.AddMinutes(-2),
            ProcessProjectedSensitivity.Normal,
            "Step is running.",
            RestrictedDiagnosticReference: "restricted:baseline");
        var stepInstanceId = Guid.NewGuid();
        var baselineDetail = new ProcessRunDetailProjection(
            runId,
            runId,
            ProcessProjectedRunStatus.Active,
            Now.AddMinutes(-15),
            Now.AddMinutes(-1),
            freshness,
            [recentEvent])
        {
            Diagnostics =
            [
                new ProcessRuntimeDiagnosticProjection(
                    runId.Value,
                    stepInstanceId,
                    "implementation",
                    "strategy-a",
                    "sha256:result-a",
                    "diagnostic-a",
                    "Execution",
                    "Sensitive diagnostic A.",
                    "Restricted",
                    "Unsafe",
                    "Idempotent",
                    "restricted:a")
            ]
        };
        var changedDiagnosticDetail = baselineDetail with
        {
            Diagnostics =
            [
                new ProcessRuntimeDiagnosticProjection(
                    runId.Value,
                    stepInstanceId,
                    "implementation",
                    "strategy-b",
                    "sha256:result-b",
                    "diagnostic-b",
                    "Execution",
                    "Sensitive diagnostic B.",
                    "Restricted",
                    "Unsafe",
                    "Idempotent",
                    "restricted:b")
            ]
        };
        var changedSafeEventDetail = baselineDetail with
        {
            RecentEvents =
            [
                recentEvent with
                {
                    Summary = "Step is waiting for review."
                }
            ]
        };
        var changedRestrictedReferenceDetail = baselineDetail with
        {
            RecentEvents =
            [
                recentEvent with
                {
                    RestrictedDiagnosticReference = "restricted:changed"
                }
            ]
        };
        var liveRun = CreateProvenanceLiveRun(runId, freshness);

        var baselineFingerprint = await GetSelectedRunDetailFingerprintAsync(liveRun, baselineDetail);
        var changedDiagnosticFingerprint = await GetSelectedRunDetailFingerprintAsync(liveRun, changedDiagnosticDetail);
        var changedRestrictedReferenceFingerprint = await GetSelectedRunDetailFingerprintAsync(
            liveRun,
            changedRestrictedReferenceDetail);
        var changedSafeEventFingerprint = await GetSelectedRunDetailFingerprintAsync(liveRun, changedSafeEventDetail);

        Assert.Equal(baselineFingerprint, changedDiagnosticFingerprint);
        Assert.Equal(baselineFingerprint, changedRestrictedReferenceFingerprint);
        Assert.NotEqual(baselineFingerprint, changedSafeEventFingerprint);

        async Task<ProcessProjectionContentFingerprint?> GetSelectedRunDetailFingerprintAsync(
            ProcessLiveProcessSnapshot run,
            ProcessRunDetailProjection detail)
        {
            var service = new ProcessRuntimeProjectionQueryService(
                new ProvenanceProjectionStore(run, detail),
                ProcessProjectionJsonCodec.Default,
                new FixedProcessProjectionClock(Now));
            var result = await service.GetRuntimeWorkspaceAsync(new ProcessRuntimeWorkspaceQuery(
                Now,
                TimeSpan.FromHours(1),
                EventPage: 0,
                EventPageSize: 10,
                TakeRuns: 10,
                runId,
                LoadOptions: new ProcessRuntimeWorkspaceLoadOptions
                {
                    LiveProcesses = ProcessLiveProcessesLoadOptions.SnapshotOnly,
                    IncludeRunRecord = false,
                    IncludeHistory = false,
                    IncludeMetricHistory = false,
                    IncludeActiveAgents = false,
                    IncludeUsageTelemetry = false
                }));
            return result.Provenance.SelectedRunDetail.ContentFingerprint;
        }
    }

    [Fact]
    public async Task Runtime_workspace_shares_metric_history_with_the_visible_event_page()
    {
        await using var dbContext = CreateDbContext();
        var projectionStore = new EfProcessProjectionStore(dbContext);
        var runId = ProcessRunId.New();
        await ProjectAsync(
            projectionStore,
            StoredEvent(1, runId, ProcessRuntimeEventTypes.StepRunning, Now.AddMinutes(-5)),
            latestKnownGlobalSequence: 1);
        var countingStore = new CountingProjectionStore(projectionStore);
        var query = new ProcessRuntimeProjectionQueryService(
            countingStore,
            ProcessProjectionJsonCodec.Default,
            new FixedProcessProjectionClock(Now));

        var workspace = await query.GetRuntimeWorkspaceAsync(new ProcessRuntimeWorkspaceQuery(
            Now,
            TimeSpan.FromHours(1),
            EventPage: 0,
            EventPageSize: 10,
            TakeRuns: 10,
            runId,
            AutoSelectRun: true,
            new ProcessRuntimeWorkspaceLoadOptions
            {
                LiveProcesses = ProcessLiveProcessesLoadOptions.SnapshotOnly,
                IncludeSelectedRun = false,
                IncludeRunRecord = false,
                IncludeActiveAgents = false,
                IncludeUsageTelemetry = false
            }));

        Assert.Single(workspace.Events);
        Assert.Single(workspace.MetricEvents);
        Assert.Equal(1, countingStore.ReadHistoryCallCount);
    }

    [Fact]
    public async Task Live_process_query_projects_parent_waiting_on_active_child_run()
    {
        await using var dbContext = CreateDbContext();
        var store = new EfProcessProjectionStore(dbContext);
        var parentRunId = ProcessRunId.New();
        var childRunId = ProcessRunId.New();
        var parentPlanId = ProcessInstancePlanId.New();
        var childPlanId = ProcessInstancePlanId.New();
        var parentStepId = ProcessStepInstanceId.New();
        var childStepId = ProcessStepInstanceId.New();
        await ProjectAsync(
            store,
            StoredEvent(1, parentRunId, ProcessRuntimeEventTypes.StepWaiting, Now.AddMinutes(-5)),
            latestKnownGlobalSequence: 1);
        var parentState = new ProcessRuntimeStateSnapshot(
            parentRunId,
            parentRunId,
            parentPlanId,
            "sha256:parent-plan",
            ProcessRuntimeStatus.Active,
            [
                new ProcessRuntimeStepState(
                    parentStepId,
                    ProcessStepDefinitionId.New(),
                    ProcessRuntimeStepStatus.Waiting,
                    IsExecutable: true,
                    AttemptNumber: 1,
                    DependencyStepIds: new HashSet<ProcessStepInstanceId>(),
                    RequiredArtifactSlots: new HashSet<ArtifactSlotId>(),
                    ActiveClaimToken: null,
                    CompletedResultKey: null)
            ],
            [],
            [],
            new HashSet<ArtifactSlotId>(),
            Now.AddMinutes(-4));
        var childState = new ProcessRuntimeStateSnapshot(
            parentRunId,
            childRunId,
            childPlanId,
            "sha256:child-plan",
            ProcessRuntimeStatus.Active,
            [
                new ProcessRuntimeStepState(
                    childStepId,
                    ProcessStepDefinitionId.New(),
                    ProcessRuntimeStepStatus.Blocked,
                    IsExecutable: true,
                    AttemptNumber: 1,
                    DependencyStepIds: new HashSet<ProcessStepInstanceId>(),
                    RequiredArtifactSlots: new HashSet<ArtifactSlotId>(),
                    ActiveClaimToken: null,
                    CompletedResultKey: null)
            ],
            [],
            [],
            new HashSet<ArtifactSlotId>(),
            Now.AddMinutes(-3));
        var parentAssignment = CreateAssignment(
            parentRunId,
            parentPlanId,
            parentStepId,
            "capture-ui-screenshots",
            "Delivery QA Observer");
        var childAssignment = CreateAssignment(
            childRunId,
            childPlanId,
            childStepId,
            "store-ui-screenshots",
            "Delivery QA Observer") with
        {
            LaunchVariables = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["ParentProcessRunId"] = parentRunId.Value.ToString("D"),
                ["ParentProcessStepId"] = parentStepId.Value.ToString("D")
            }
        };
        var query = new ProcessRuntimeProjectionQueryService(
            store,
            ProcessProjectionJsonCodec.Default,
            new FixedProcessProjectionClock(Now),
            new InMemoryRuntimeStateStore(parentState, childState),
            new InMemoryAssignmentStore([parentAssignment, childAssignment]));

        var live = await query.GetLiveProcessesAsync(new ProcessLiveProcessesQuery(Now, TimeSpan.FromHours(1), Take: 10));

        var run = Assert.Single(live.Runs);
        var wait = Assert.Single(run.WaitingOnChildRuns);
        Assert.Equal(parentRunId.Value, wait.ParentRunId);
        Assert.Equal(parentStepId.Value, wait.ParentStepInstanceId);
        Assert.Equal("capture-ui-screenshots", wait.ParentStepKey);
        Assert.Equal(childRunId.Value, wait.ChildRunId);
        Assert.Equal(ProcessRuntimeStatus.Active.ToString(), wait.ChildRunStatus);
        Assert.Equal("store-ui-screenshots", wait.ChildStepKey);
        Assert.Equal(ProcessRuntimeStepStatus.Blocked.ToString(), wait.ChildStepStatus);
        Assert.Contains("waiting on child run", wait.Summary, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Live_process_query_projects_current_step_from_runtime_state()
    {
        await using var dbContext = CreateDbContext();
        var store = new EfProcessProjectionStore(dbContext);
        var runId = ProcessRunId.New();
        var planId = ProcessInstancePlanId.New();
        var runningStepId = ProcessStepInstanceId.New();
        var blockedPlaceholderId = ProcessStepInstanceId.New();
        var claimToken = DispatchClaimToken.New();
        await ProjectAsync(
            store,
            StoredEvent(1, runId, ProcessRuntimeEventTypes.StepRunning, Now.AddMinutes(-5)),
            latestKnownGlobalSequence: 1);
        var state = new ProcessRuntimeStateSnapshot(
            runId,
            runId,
            planId,
            "sha256:plan",
            ProcessRuntimeStatus.Active,
            [
                new ProcessRuntimeStepState(
                    blockedPlaceholderId,
                    ProcessStepDefinitionId.New(),
                    ProcessRuntimeStepStatus.Blocked,
                    IsExecutable: true,
                    AttemptNumber: 0,
                    DependencyStepIds: new HashSet<ProcessStepInstanceId>(),
                    RequiredArtifactSlots: new HashSet<ArtifactSlotId>(),
                    ActiveClaimToken: null,
                    CompletedResultKey: null),
                CreateStepState(runningStepId, claimToken)
            ],
            [
                CreateClaim(runningStepId, claimToken, Now.AddMinutes(-1), Now.AddMinutes(29))
            ],
            [],
            new HashSet<ArtifactSlotId>(),
            Now.AddMinutes(-1));
        var assignment = CreateAssignment(
            runId,
            planId,
            runningStepId,
            "architecture-review",
            "Software Architect");
        var query = new ProcessRuntimeProjectionQueryService(
            store,
            ProcessProjectionJsonCodec.Default,
            new FixedProcessProjectionClock(Now),
            new InMemoryRuntimeStateStore(state),
            new InMemoryAssignmentStore([assignment]));

        var live = await query.GetLiveProcessesAsync(new ProcessLiveProcessesQuery(Now, TimeSpan.FromHours(1), Take: 10));

        var run = Assert.Single(live.Runs);
        Assert.NotNull(run.CurrentStep);
        Assert.Equal("architecture-review", run.CurrentStep.StepKey);
        Assert.Equal(ProcessRuntimeStepStatus.Running.ToString(), run.CurrentStep.StepStatus);
        Assert.Equal("Software Architect", run.CurrentStep.ExecutorDisplayName);
        Assert.True(run.CurrentStep.IsWorking);
        Assert.False(run.CurrentStep.IsLeaseExpired);
        Assert.Contains("architecture-review is Running", run.CurrentStep.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Live_process_query_marks_idle_attention_run_inactive_but_keeps_current_step_and_rework_action()
    {
        await using var dbContext = CreateDbContext();
        var store = new EfProcessProjectionStore(dbContext);
        var runId = ProcessRunId.New();
        var planId = ProcessInstancePlanId.New();
        var blockedStepId = ProcessStepInstanceId.New();
        await ProjectAsync(
            store,
            StoredEvent(1, runId, ProcessRuntimeEventTypes.StepBlocked, Now.AddMinutes(-5)),
            latestKnownGlobalSequence: 1);
        var state = new ProcessRuntimeStateSnapshot(
            runId,
            runId,
            planId,
            "sha256:plan",
            ProcessRuntimeStatus.Active,
            [
                new ProcessRuntimeStepState(
                    blockedStepId,
                    ProcessStepDefinitionId.New(),
                    ProcessRuntimeStepStatus.Blocked,
                    IsExecutable: true,
                    AttemptNumber: 1,
                    DependencyStepIds: new HashSet<ProcessStepInstanceId>(),
                    RequiredArtifactSlots: new HashSet<ArtifactSlotId>(),
                    ActiveClaimToken: null,
                    CompletedResultKey: StrategyResultIdempotencyKey.New())
            ],
            [],
            [],
            new HashSet<ArtifactSlotId>(),
            Now.AddMinutes(-1));
        var query = new ProcessRuntimeProjectionQueryService(
            store,
            ProcessProjectionJsonCodec.Default,
            new FixedProcessProjectionClock(Now),
            new InMemoryRuntimeStateStore(state),
            new InMemoryAssignmentStore(
            [
                CreateAssignment(runId, planId, blockedStepId, "capture-ui-screenshots", "Delivery QA Observer")
            ]));

        var live = await query.GetLiveProcessesAsync(new ProcessLiveProcessesQuery(Now, TimeSpan.FromHours(1), Take: 10));

        var run = Assert.Single(live.Runs);
        Assert.Equal(ProcessProjectedRunStatus.NeedsAttention, run.Status);
        Assert.False(run.IsActive);
        Assert.NotNull(run.CurrentStep);
        Assert.Equal("capture-ui-screenshots", run.CurrentStep.StepKey);
        Assert.Equal(ProcessRuntimeStepStatus.Blocked.ToString(), run.CurrentStep.StepStatus);
        Assert.False(run.CurrentStep.IsWorking);
        var action = Assert.Single(run.OperatorActions);
        Assert.Equal(blockedStepId.Value, action.StepInstanceId);
        Assert.Equal(ProcessRuntimeOperatorActionKind.RequestRework, action.Kind);
    }

    [Fact]
    public async Task Live_process_query_keeps_attention_run_active_when_claim_work_is_open()
    {
        await using var dbContext = CreateDbContext();
        var store = new EfProcessProjectionStore(dbContext);
        var runId = ProcessRunId.New();
        var planId = ProcessInstancePlanId.New();
        var runningStepId = ProcessStepInstanceId.New();
        var claimToken = DispatchClaimToken.New();
        await ProjectAsync(
            store,
            StoredEvent(1, runId, ProcessRuntimeEventTypes.StepBlocked, Now.AddMinutes(-5)),
            latestKnownGlobalSequence: 1);
        var state = new ProcessRuntimeStateSnapshot(
            runId,
            runId,
            planId,
            "sha256:plan",
            ProcessRuntimeStatus.Active,
            [
                CreateStepState(runningStepId, claimToken)
            ],
            [
                CreateClaim(runningStepId, claimToken, Now.AddMinutes(-1), Now.AddMinutes(29))
            ],
            [],
            new HashSet<ArtifactSlotId>(),
            Now.AddMinutes(-1));
        var query = new ProcessRuntimeProjectionQueryService(
            store,
            ProcessProjectionJsonCodec.Default,
            new FixedProcessProjectionClock(Now),
            new InMemoryRuntimeStateStore(state),
            new InMemoryAssignmentStore(
            [
                CreateAssignment(runId, planId, runningStepId, "security-review", "Security Reviewer")
            ]));

        var live = await query.GetLiveProcessesAsync(new ProcessLiveProcessesQuery(Now, TimeSpan.FromHours(1), Take: 10));

        var run = Assert.Single(live.Runs);
        Assert.Equal(ProcessProjectedRunStatus.NeedsAttention, run.Status);
        Assert.True(run.IsActive);
        Assert.NotNull(run.CurrentStep);
        Assert.Equal("security-review", run.CurrentStep.StepKey);
        Assert.True(run.CurrentStep.IsWorking);
    }

    [Fact]
    public async Task Runtime_workspace_projects_operator_rework_actions_for_blocked_and_failed_steps()
    {
        await using var dbContext = CreateDbContext();
        var store = new EfProcessProjectionStore(dbContext);
        var runId = ProcessRunId.New();
        var planId = ProcessInstancePlanId.New();
        var blockedStepId = ProcessStepInstanceId.New();
        var failedStepId = ProcessStepInstanceId.New();
        await ProjectAsync(
            store,
            StoredEvent(1, runId, ProcessRuntimeEventTypes.StepBlocked, Now.AddMinutes(-5)),
            latestKnownGlobalSequence: 1);
        var state = new ProcessRuntimeStateSnapshot(
            runId,
            runId,
            planId,
            "sha256:plan",
            ProcessRuntimeStatus.Active,
            [
                new ProcessRuntimeStepState(
                    blockedStepId,
                    ProcessStepDefinitionId.New(),
                    ProcessRuntimeStepStatus.Blocked,
                    IsExecutable: true,
                    AttemptNumber: 1,
                    DependencyStepIds: new HashSet<ProcessStepInstanceId>(),
                    RequiredArtifactSlots: new HashSet<ArtifactSlotId>(),
                    ActiveClaimToken: null,
                    CompletedResultKey: StrategyResultIdempotencyKey.New()),
                new ProcessRuntimeStepState(
                    failedStepId,
                    ProcessStepDefinitionId.New(),
                    ProcessRuntimeStepStatus.Failed,
                    IsExecutable: true,
                    AttemptNumber: 1,
                    DependencyStepIds: new HashSet<ProcessStepInstanceId>(),
                    RequiredArtifactSlots: new HashSet<ArtifactSlotId>(),
                    ActiveClaimToken: null,
                    CompletedResultKey: StrategyResultIdempotencyKey.New())
            ],
            [],
            [],
            new HashSet<ArtifactSlotId>(),
            Now.AddMinutes(-1));
        var query = new ProcessRuntimeProjectionQueryService(
            store,
            ProcessProjectionJsonCodec.Default,
            new FixedProcessProjectionClock(Now),
            new InMemoryRuntimeStateStore(state),
            new InMemoryAssignmentStore(
            [
                CreateAssignment(runId, planId, blockedStepId, "implement-code-change", ".NET Application Developer"),
                CreateAssignment(runId, planId, failedStepId, "feature-repair", ".NET Application Developer")
            ]));

        var workspace = await query.GetRuntimeWorkspaceAsync(new ProcessRuntimeWorkspaceQuery(
            Now,
            TimeSpan.FromHours(1),
            EventPage: 0,
            EventPageSize: 10,
            TakeRuns: 10,
            SelectedRunId: null));

        var run = Assert.Single(workspace.Runs);
        Assert.Collection(
            run.OperatorActions,
            action =>
            {
                Assert.Equal(failedStepId.Value, action.StepInstanceId);
                Assert.Equal("feature-repair", action.StepKey);
                Assert.Equal(ProcessRuntimeOperatorActionKind.RequestRework, action.Kind);
                Assert.True(action.IsEnabled);
            },
            action =>
            {
                Assert.Equal(blockedStepId.Value, action.StepInstanceId);
                Assert.Equal("implement-code-change", action.StepKey);
                Assert.Equal(".NET Application Developer", action.ExecutorDisplayName);
            });
    }

    [Theory]
    [InlineData(-60)]
    [InlineData(1)]
    public async Task Runtime_workspace_operator_actions_include_execution_result_summary_for_blocked_repair_branch(int updateOffsetSeconds) {
        await using var dbContext = CreateDbContext();
        var store = new EfProcessProjectionStore(dbContext);
        var runId = ProcessRunId.New();
        var planId = ProcessInstancePlanId.New();
        var blockedStepId = ProcessStepInstanceId.New();
        await ProjectAsync(
            store,
            StoredEvent(1, runId, ProcessRuntimeEventTypes.StepBlocked, Now.AddMinutes(-5)),
            latestKnownGlobalSequence: 1);
        var state = new ProcessRuntimeStateSnapshot(
            runId,
            runId,
            planId,
            "sha256:plan",
            ProcessRuntimeStatus.Active,
            [
                new ProcessRuntimeStepState(
                    blockedStepId,
                    ProcessStepDefinitionId.New(),
                    ProcessRuntimeStepStatus.Blocked,
                    IsExecutable: true,
                    AttemptNumber: 1,
                    DependencyStepIds: new HashSet<ProcessStepInstanceId>(),
                    RequiredArtifactSlots: new HashSet<ArtifactSlotId>(),
                    ActiveClaimToken: null,
                    CompletedResultKey: StrategyResultIdempotencyKey.New())
            ],
            [],
            [
                new StrategyResultReceipt(
                    blockedStepId,
                    new StrategyId("strategy.adapter.workflow.execute"),
                    StrategyResultIdempotencyKey.New(),
                    StrategyOutcome.NeedsManager,
                    ProcessRuntimeStepStatus.Blocked,
                    "sha256:result")
            ],
            new HashSet<ArtifactSlotId>(),
            Now.AddMinutes(-1));
        var resultSummary = """
            {"status":"Blocked","reason":"Browser QA found the Compute control clipped at the mobile viewport.","branchOutcomeKey":"repair-required","branchOutcomeTitle":"Repair required","nextActions":["Widen or reflow the Compute button and rerun browser proof."]}
            """;
        var query = new ProcessRuntimeProjectionQueryService(
            store,
            ProcessProjectionJsonCodec.Default,
            new FixedProcessProjectionClock(Now),
            new InMemoryRuntimeStateStore(state),
            new InMemoryAssignmentStore(
            [
                CreateAssignment(runId, planId, blockedStepId, "qa-validation", "Delivery QA Observer")
            ]),
            new InMemoryObservationReader(
                CreateObservation(
                    runId,
                    blockedStepId,
                    "Delivery QA Observer",
                    "Completed",
                    Now.AddSeconds(updateOffsetSeconds),
                    resultSummary: resultSummary)));

        var workspace = await query.GetRuntimeWorkspaceAsync(new ProcessRuntimeWorkspaceQuery(
            Now,
            TimeSpan.FromHours(1),
            EventPage: 0,
            EventPageSize: 10,
            TakeRuns: 10,
            SelectedRunId: null));

        var run = Assert.Single(workspace.Runs);
        var action = Assert.Single(run.OperatorActions);
        Assert.Contains("Compute control clipped", action.ProblemSummary, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("branch repair-required", action.ProblemSummary, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("return a completed process-step outcome", action.RequiredOperatorDecision, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("branchOutcomeKey 'repair-required'", action.RequiredOperatorDecision, StringComparison.Ordinal);
        Assert.Contains("Widen or reflow the Compute button", action.RecommendedInstruction, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Runtime_projection_readback_includes_blocked_result_diagnostics_and_lineage()
    {
        await using var dbContext = CreateDbContext();
        var store = new EfProcessProjectionStore(dbContext);
        var runId = ProcessRunId.New();
        var planId = ProcessInstancePlanId.New();
        var blockedStepId = ProcessStepInstanceId.New();
        var slotId = ArtifactSlotId.New();
        var artifactId = ArtifactInstanceId.New();
        await ProjectAsync(
            store,
            StoredEvent(1, runId, ProcessRuntimeEventTypes.StepBlocked, Now.AddMinutes(-5)),
            latestKnownGlobalSequence: 1);
        var state = new ProcessRuntimeStateSnapshot(
            runId,
            runId,
            planId,
            "sha256:plan",
            ProcessRuntimeStatus.Active,
            [
                new ProcessRuntimeStepState(
                    blockedStepId,
                    ProcessStepDefinitionId.New(),
                    ProcessRuntimeStepStatus.Blocked,
                    IsExecutable: true,
                    AttemptNumber: 1,
                    DependencyStepIds: new HashSet<ProcessStepInstanceId>(),
                    RequiredArtifactSlots: new HashSet<ArtifactSlotId>(),
                    ActiveClaimToken: null,
                    CompletedResultKey: StrategyResultIdempotencyKey.New())
            ],
            [],
            [
                new StrategyResultReceipt(
                    blockedStepId,
                    new StrategyId("strategy.adapter.workflow.execute"),
                    StrategyResultIdempotencyKey.New(),
                    StrategyOutcome.NeedsManager,
                    ProcessRuntimeStepStatus.Blocked,
                    "sha256:blocked-result",
                    [
                        new StrategyResultDiagnosticReceipt(
                            "process.runtime.missing_artifact",
                            StrategyDiagnosticSensitivity.Normal,
                            "sha256:diagnostic",
                            "Required artifact was not produced.",
                            RestrictedEvidenceReference: null,
                            ProcessDiagnosticRetrySafety.UnsafeToRetry,
                            ProcessDiagnosticIdempotencyClassification.Idempotent)
                    ],
                    [
                        new StrategyResultArtifactReceipt(
                            slotId,
                            artifactId,
                            "sha256:artifact")
                    ],
                    new ProcessRecoveryDecisionReceipt(
                        ProcessFailureCategory.MissingArtifact,
                        ProcessRecoveryDecisionKind.ManagerRequired,
                        "process.runtime.missing_artifact",
                        "process.manager-review-required",
                        "Manager review is required."))
            ],
            new HashSet<ArtifactSlotId>(),
            Now.AddMinutes(-1));
        var query = new ProcessRuntimeProjectionQueryService(
            store,
            ProcessProjectionJsonCodec.Default,
            new FixedProcessProjectionClock(Now),
            new InMemoryRuntimeStateStore(state),
            new InMemoryAssignmentStore(
            [
                CreateAssignment(runId, planId, blockedStepId, "produce-evidence", "Process Worker")
            ]));

        var detail = await query.GetRunDetailAsync(new ProcessRunDetailQuery(runId));
        var history = await query.GetRunHistoryAsync(new ProcessRunHistoryQuery(runId, Now.AddHours(-1), Now, Take: 10));
        var live = await query.GetLiveProcessesAsync(new ProcessLiveProcessesQuery(Now, TimeSpan.FromHours(1), Take: 10));

        Assert.NotNull(detail);
        var detailDiagnostic = Assert.Single(detail.Diagnostics);
        Assert.Equal("process.runtime.missing_artifact", detailDiagnostic.Code);
        Assert.Equal("Runtime", detailDiagnostic.Category);
        Assert.Equal("produce-evidence", detailDiagnostic.StepKey);
        var lineage = Assert.Single(detail.ResultLineage);
        Assert.Equal(blockedStepId.Value, lineage.StepInstanceId);
        Assert.Equal(artifactId.Value, Assert.Single(lineage.ProducedArtifacts).ArtifactId);
        Assert.NotNull(lineage.RecoveryDecision);
        Assert.Equal("MissingArtifact", lineage.RecoveryDecision.FailureCategory);
        Assert.Equal("ManagerRequired", lineage.RecoveryDecision.DecisionKind);
        Assert.Contains("Required artifact was not produced", Assert.Single(history.Events).Summary, StringComparison.Ordinal);
        var liveRun = Assert.Single(live.Runs);
        Assert.Equal("process.runtime.missing_artifact", Assert.Single(liveRun.Diagnostics).Code);
        Assert.Equal("process.runtime.missing_artifact", Assert.Single(liveRun.CurrentStep!.Diagnostics).Code);
        Assert.Equal(slotId.Value, Assert.Single(liveRun.CurrentStep.ProducedArtifacts).SlotId);
    }

    [Fact]
    public async Task Runtime_projection_current_diagnostics_exclude_safe_retry_diagnostics_from_completed_steps()
    {
        await using var dbContext = CreateDbContext();
        var store = new EfProcessProjectionStore(dbContext);
        var runId = ProcessRunId.New();
        var planId = ProcessInstancePlanId.New();
        var featureStepId = ProcessStepInstanceId.New();
        var qaStepId = ProcessStepInstanceId.New();
        var featureSuccessKey = StrategyResultIdempotencyKey.New();
        await ProjectAsync(
            store,
            StoredEvent(1, runId, ProcessRuntimeEventTypes.ProcessRunBlocked, Now.AddMinutes(-1)),
            latestKnownGlobalSequence: 1);
        var staleDiagnostic = new StrategyResultDiagnosticReceipt(
            "process.adapter.ungrounded_outcome_reference",
            StrategyDiagnosticSensitivity.Normal,
            "sha256:stale-feature-diagnostic",
            "Feature intake cited an ungrounded path-like ref.",
            RestrictedEvidenceReference: null,
            ProcessDiagnosticRetrySafety.SafeToRetry,
            ProcessDiagnosticIdempotencyClassification.Idempotent);
        var currentDiagnostic = new StrategyResultDiagnosticReceipt(
            "process.adapter.branch_outcome_defect_evidence_missing",
            StrategyDiagnosticSensitivity.Normal,
            "sha256:current-qa-diagnostic",
            "QA selected repair branch without deterministic defect evidence.",
            RestrictedEvidenceReference: null,
            ProcessDiagnosticRetrySafety.SafeToRetry,
            ProcessDiagnosticIdempotencyClassification.Idempotent);
        var state = new ProcessRuntimeStateSnapshot(
            runId,
            runId,
            planId,
            "sha256:plan",
            ProcessRuntimeStatus.Blocked,
            [
                new ProcessRuntimeStepState(
                    featureStepId,
                    ProcessStepDefinitionId.New(),
                    ProcessRuntimeStepStatus.Completed,
                    IsExecutable: true,
                    AttemptNumber: 2,
                    DependencyStepIds: new HashSet<ProcessStepInstanceId>(),
                    RequiredArtifactSlots: new HashSet<ArtifactSlotId>(),
                    ActiveClaimToken: null,
                    CompletedResultKey: featureSuccessKey),
                new ProcessRuntimeStepState(
                    qaStepId,
                    ProcessStepDefinitionId.New(),
                    ProcessRuntimeStepStatus.Blocked,
                    IsExecutable: true,
                    AttemptNumber: 1,
                    DependencyStepIds: new HashSet<ProcessStepInstanceId> { featureStepId },
                    RequiredArtifactSlots: new HashSet<ArtifactSlotId>(),
                    ActiveClaimToken: null,
                    CompletedResultKey: null)
            ],
            [],
            [
                new StrategyResultReceipt(
                    featureStepId,
                    new StrategyId("strategy.adapter.workflow.execute"),
                    StrategyResultIdempotencyKey.New(),
                    StrategyOutcome.NeedsManager,
                    ProcessRuntimeStepStatus.Ready,
                    "sha256:feature-safe-retry",
                    [staleDiagnostic],
                    [],
                    new ProcessRecoveryDecisionReceipt(
                        ProcessFailureCategory.ProductCompletionGate,
                        ProcessRecoveryDecisionKind.SafeRetry,
                        staleDiagnostic.Code,
                        "process.current-step-safe-retry",
                        "Safe retry.")),
                new StrategyResultReceipt(
                    featureStepId,
                    new StrategyId("strategy.adapter.workflow.execute"),
                    featureSuccessKey,
                    StrategyOutcome.Succeeded,
                    ProcessRuntimeStepStatus.Completed,
                    "sha256:feature-completed"),
                new StrategyResultReceipt(
                    qaStepId,
                    new StrategyId("strategy.adapter.workflow.execute"),
                    StrategyResultIdempotencyKey.New(),
                    StrategyOutcome.NeedsManager,
                    ProcessRuntimeStepStatus.Blocked,
                    "sha256:qa-blocked",
                    [currentDiagnostic])
            ],
            new HashSet<ArtifactSlotId>(),
            Now);
        var query = new ProcessRuntimeProjectionQueryService(
            store,
            ProcessProjectionJsonCodec.Default,
            new FixedProcessProjectionClock(Now),
            new InMemoryRuntimeStateStore(state),
            new InMemoryAssignmentStore(
            [
                CreateAssignment(runId, planId, featureStepId, "feature-intake", "Programming Workspace Analyst"),
                CreateAssignment(runId, planId, qaStepId, "qa-validation", "Delivery QA Observer")
            ]));

        var detail = await query.GetRunDetailAsync(new ProcessRunDetailQuery(runId));
        var history = await query.GetRunHistoryAsync(new ProcessRunHistoryQuery(runId, Now.AddHours(-1), Now, Take: 10));
        var live = await query.GetLiveProcessesAsync(new ProcessLiveProcessesQuery(Now, TimeSpan.FromHours(1), Take: 10));

        Assert.NotNull(detail);
        Assert.Equal("process.adapter.branch_outcome_defect_evidence_missing", Assert.Single(detail.Diagnostics).Code);
        Assert.Contains(detail.ResultLineage.SelectMany(item => item.Diagnostics), diagnostic =>
            diagnostic.Code == "process.adapter.ungrounded_outcome_reference");
        Assert.DoesNotContain(detail.RecentEvents.SelectMany(item => item.Diagnostics), diagnostic =>
            diagnostic.Code == "process.adapter.ungrounded_outcome_reference");
        var eventSummary = Assert.Single(history.Events).Summary;
        Assert.Contains("QA selected repair branch", eventSummary, StringComparison.Ordinal);
        Assert.DoesNotContain("Feature intake", eventSummary, StringComparison.Ordinal);
        var liveRun = Assert.Single(live.Runs);
        Assert.Equal("process.adapter.branch_outcome_defect_evidence_missing", Assert.Single(liveRun.Diagnostics).Code);
        Assert.Equal("process.adapter.branch_outcome_defect_evidence_missing", Assert.Single(liveRun.CurrentStep!.Diagnostics).Code);
    }

    [Fact]
    public async Task Runtime_projection_readback_includes_operator_diagnostic_details()
    {
        await using var dbContext = CreateDbContext();
        var store = new EfProcessProjectionStore(dbContext);
        var runId = ProcessRunId.New();
        var planId = ProcessInstancePlanId.New();
        var blockedStepId = ProcessStepInstanceId.New();
        await ProjectAsync(
            store,
            StoredEvent(1, runId, ProcessRuntimeEventTypes.StepBlocked, Now.AddMinutes(-5)),
            latestKnownGlobalSequence: 1);
        var diagnosticSummary = "Accepted branch 'quality-accepted' is missing acceptance criteria evidence for AC-001 and AC-002.";
        var state = new ProcessRuntimeStateSnapshot(
            runId,
            runId,
            planId,
            "sha256:plan",
            ProcessRuntimeStatus.Active,
            [
                new ProcessRuntimeStepState(
                    blockedStepId,
                    ProcessStepDefinitionId.New(),
                    ProcessRuntimeStepStatus.Blocked,
                    IsExecutable: true,
                    AttemptNumber: 1,
                    DependencyStepIds: new HashSet<ProcessStepInstanceId>(),
                    RequiredArtifactSlots: new HashSet<ArtifactSlotId>(),
                    ActiveClaimToken: null,
                    CompletedResultKey: StrategyResultIdempotencyKey.New())
            ],
            [],
            [
                new StrategyResultReceipt(
                    blockedStepId,
                    new StrategyId("strategy.adapter.workflow.execute"),
                    StrategyResultIdempotencyKey.New(),
                    StrategyOutcome.NeedsManager,
                    ProcessRuntimeStepStatus.Blocked,
                    "sha256:operator-diagnostic",
                    [
                        new StrategyResultDiagnosticReceipt(
                            "process.adapter.acceptance_criteria_missing",
                            StrategyDiagnosticSensitivity.Normal,
                            "sha256:operator-diagnostic",
                            diagnosticSummary,
                            RestrictedEvidenceReference: null,
                            ProcessDiagnosticRetrySafety.SafeToRetry,
                            ProcessDiagnosticIdempotencyClassification.Idempotent)
                    ],
                    [],
                    null)
            ],
            new HashSet<ArtifactSlotId>(),
            Now.AddMinutes(-1));
        var query = new ProcessRuntimeProjectionQueryService(
            store,
            ProcessProjectionJsonCodec.Default,
            new FixedProcessProjectionClock(Now),
            new InMemoryRuntimeStateStore(state),
            new InMemoryAssignmentStore(
            [
                CreateAssignment(runId, planId, blockedStepId, "qa-validation", "Delivery QA Observer")
            ]));

        var detail = await query.GetRunDetailAsync(new ProcessRunDetailQuery(runId));
        var history = await query.GetRunHistoryAsync(new ProcessRunHistoryQuery(runId, Now.AddHours(-1), Now, Take: 10));
        var live = await query.GetLiveProcessesAsync(new ProcessLiveProcessesQuery(Now, TimeSpan.FromHours(1), Take: 10));

        Assert.NotNull(detail);
        var detailDiagnostic = Assert.Single(detail.Diagnostics);
        Assert.Equal("process.adapter.acceptance_criteria_missing", detailDiagnostic.Code);
        Assert.NotNull(detailDiagnostic.OperatorDetails);
        var details = detailDiagnostic.OperatorDetails!;
        Assert.Equal("acceptance-criteria-gate", details.GateId);
        Assert.Equal("quality-accepted", details.BranchOutcomeKey);
        Assert.Equal(["AC-001", "AC-002"], details.FailedCriteriaIds);
        Assert.Contains("criterion-by-criterion", details.NextAction, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("process.adapter.acceptance_criteria_missing", Assert.Single(history.Events).Diagnostics.Single().Code);
        var liveDetails = Assert.Single(Assert.Single(live.Runs).CurrentStep!.Diagnostics).OperatorDetails;
        Assert.NotNull(liveDetails);
        Assert.Equal("acceptance-criteria-gate", liveDetails!.GateId);
    }

    [Fact]
    public async Task Runtime_workspace_operator_actions_include_failed_tool_receipts_for_blocked_step()
    {
        await using var dbContext = CreateDbContext();
        var store = new EfProcessProjectionStore(dbContext);
        var runId = ProcessRunId.New();
        var planId = ProcessInstancePlanId.New();
        var blockedStepId = ProcessStepInstanceId.New();
        await ProjectAsync(
            store,
            StoredEvent(1, runId, ProcessRuntimeEventTypes.StepBlocked, Now.AddMinutes(-5)),
            latestKnownGlobalSequence: 1);
        var state = new ProcessRuntimeStateSnapshot(
            runId,
            runId,
            planId,
            "sha256:plan",
            ProcessRuntimeStatus.Active,
            [
                new ProcessRuntimeStepState(
                    blockedStepId,
                    ProcessStepDefinitionId.New(),
                    ProcessRuntimeStepStatus.Blocked,
                    IsExecutable: true,
                    AttemptNumber: 1,
                    DependencyStepIds: new HashSet<ProcessStepInstanceId>(),
                    RequiredArtifactSlots: new HashSet<ArtifactSlotId>(),
                    ActiveClaimToken: null,
                    CompletedResultKey: StrategyResultIdempotencyKey.New())
            ],
            [],
            [
                new StrategyResultReceipt(
                    blockedStepId,
                    new StrategyId("strategy.adapter.workflow.execute"),
                    StrategyResultIdempotencyKey.New(),
                    StrategyOutcome.NeedsManager,
                    ProcessRuntimeStepStatus.Blocked,
                    "sha256:result")
            ],
            new HashSet<ArtifactSlotId>(),
            Now.AddMinutes(-1));
        var query = new ProcessRuntimeProjectionQueryService(
            store,
            ProcessProjectionJsonCodec.Default,
            new FixedProcessProjectionClock(Now),
            new InMemoryRuntimeStateStore(state),
            new InMemoryAssignmentStore(
            [
                CreateAssignment(runId, planId, blockedStepId, "targeted-validation", ".NET QA Review Lead")
            ]),
            new InMemoryObservationReader(
                CreateObservation(
                    runId,
                    blockedStepId,
                    ".NET QA Review Lead",
                    "Failed",
                    Now.AddMinutes(-1),
                    recentTools:
                    [
                        new ProcessExecutionToolObservation(
                            "workspace_dotnet_test",
                            "workspace",
                            @"targetPath=external-target/C/programovani/dotnet/calculator-output/Calculator.slnx arguments=-c Debug",
                            "Failed (exit 1)",
                            Now.AddMinutes(-3),
                            Now.AddMinutes(-2))
                    ],
                    artifacts:
                    [
                        new ProcessExecutionArtifactObservation(
                            "workspace-tool-output",
                            "dotnet_test stderr",
                            "managed-files/process-runs/run/steps/targeted-validation/dotnet-test-stderr.log",
                            "Captured stderr.",
                            Now.AddMinutes(-2))
                        {
                            ProducedBy = "workspace_dotnet_test"
                        },
                        new ProcessExecutionArtifactObservation(
                            "workspace-tool-output",
                            "dotnet_test stdout",
                            "managed-files/process-runs/run/steps/targeted-validation/dotnet-test-stdout.log",
                            "Captured stdout.",
                            Now.AddMinutes(-2))
                        {
                            ProducedBy = "workspace_dotnet_test"
                        }
                    ],
                    lastError: "Failed to convert System.Reflection.TypeExtensions.dll to webcil: Access to the path is denied.")));

        var workspace = await query.GetRuntimeWorkspaceAsync(new ProcessRuntimeWorkspaceQuery(
            Now,
            TimeSpan.FromHours(1),
            EventPage: 0,
            EventPageSize: 10,
            TakeRuns: 10,
            SelectedRunId: null));

        var run = Assert.Single(workspace.Runs);
        var action = Assert.Single(run.OperatorActions);
        Assert.Contains("workspace_dotnet_test", action.ProblemSummary, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Calculator.slnx", action.ProblemSummary, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Access to the path is denied", action.ProblemSummary, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("dotnet_test stderr", action.ProblemSummary, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("blind retry", action.ProblemSummary, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Previous failed tool receipt", action.RecommendedInstruction, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Inspect the listed stdout/stderr", action.RecommendedInstruction, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Runtime_workspace_operator_actions_are_suppressed_while_claim_is_open()
    {
        await using var dbContext = CreateDbContext();
        var store = new EfProcessProjectionStore(dbContext);
        var runId = ProcessRunId.New();
        var planId = ProcessInstancePlanId.New();
        var blockedStepId = ProcessStepInstanceId.New();
        var runningStepId = ProcessStepInstanceId.New();
        var claimToken = DispatchClaimToken.New();
        await ProjectAsync(
            store,
            StoredEvent(1, runId, ProcessRuntimeEventTypes.StepBlocked, Now.AddMinutes(-5)),
            latestKnownGlobalSequence: 1);
        var state = new ProcessRuntimeStateSnapshot(
            runId,
            runId,
            planId,
            "sha256:plan",
            ProcessRuntimeStatus.Active,
            [
                new ProcessRuntimeStepState(
                    blockedStepId,
                    ProcessStepDefinitionId.New(),
                    ProcessRuntimeStepStatus.Blocked,
                    IsExecutable: true,
                    AttemptNumber: 1,
                    DependencyStepIds: new HashSet<ProcessStepInstanceId>(),
                    RequiredArtifactSlots: new HashSet<ArtifactSlotId>(),
                    ActiveClaimToken: null,
                    CompletedResultKey: StrategyResultIdempotencyKey.New()),
                CreateStepState(runningStepId, claimToken)
            ],
            [
                CreateClaim(runningStepId, claimToken, Now.AddMinutes(-1), Now.AddMinutes(29))
            ],
            [],
            new HashSet<ArtifactSlotId>(),
            Now.AddMinutes(-1));
        var query = new ProcessRuntimeProjectionQueryService(
            store,
            ProcessProjectionJsonCodec.Default,
            new FixedProcessProjectionClock(Now),
            new InMemoryRuntimeStateStore(state),
            new InMemoryAssignmentStore(
            [
                CreateAssignment(runId, planId, blockedStepId, "feature-handoff-after-repair", "Delivery Manager"),
                CreateAssignment(runId, planId, runningStepId, "feature-repair", ".NET Application Developer")
            ]));

        var workspace = await query.GetRuntimeWorkspaceAsync(new ProcessRuntimeWorkspaceQuery(
            Now,
            TimeSpan.FromHours(1),
            EventPage: 0,
            EventPageSize: 10,
            TakeRuns: 10,
            SelectedRunId: null));

        var run = Assert.Single(workspace.Runs);
        Assert.Empty(run.OperatorActions);
    }

    [Fact]
    public async Task Runtime_workspace_projects_retry_action_for_expired_active_claim()
    {
        await using var dbContext = CreateDbContext();
        var store = new EfProcessProjectionStore(dbContext);
        var runId = ProcessRunId.New();
        var planId = ProcessInstancePlanId.New();
        var stepId = ProcessStepInstanceId.New();
        var claimToken = DispatchClaimToken.New();
        await ProjectAsync(
            store,
            StoredEvent(1, runId, ProcessRuntimeEventTypes.StepRunning, Now.AddMinutes(-5)),
            latestKnownGlobalSequence: 1);
        var state = new ProcessRuntimeStateSnapshot(
            runId,
            runId,
            planId,
            "sha256:plan",
            ProcessRuntimeStatus.Active,
            [
                CreateStepState(stepId, claimToken)
            ],
            [
                CreateClaim(stepId, claimToken, Now.AddMinutes(-7), Now.AddMinutes(-2))
            ],
            [],
            new HashSet<ArtifactSlotId>(),
            Now.AddMinutes(-2));
        var query = new ProcessRuntimeProjectionQueryService(
            store,
            ProcessProjectionJsonCodec.Default,
            new FixedProcessProjectionClock(Now),
            new InMemoryRuntimeStateStore(state),
            new InMemoryAssignmentStore(
            [
                CreateAssignment(runId, planId, stepId, "architecture-review", ".NET Solution Architect")
            ]));

        var workspace = await query.GetRuntimeWorkspaceAsync(new ProcessRuntimeWorkspaceQuery(
            Now,
            TimeSpan.FromHours(1),
            EventPage: 0,
            EventPageSize: 10,
            TakeRuns: 10,
            SelectedRunId: null));

        var run = Assert.Single(workspace.Runs);
        var action = Assert.Single(run.OperatorActions);
        Assert.Equal("Retry expired claim", action.Label);
        Assert.Equal("architecture-review", action.StepKey);
        Assert.Contains("dispatch lease expired", action.ProblemSummary, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(".NET Solution Architect", action.RequiredOperatorDecision, StringComparison.Ordinal);
        Assert.Contains("Preserve any managed artifacts", action.RecommendedInstruction, StringComparison.Ordinal);
        Assert.True(action.PrimaryRootCause);
    }

    [Fact]
    public async Task Runtime_workspace_operator_actions_skip_dependency_gated_blocked_steps()
    {
        await using var dbContext = CreateDbContext();
        var store = new EfProcessProjectionStore(dbContext);
        var runId = ProcessRunId.New();
        var planId = ProcessInstancePlanId.New();
        var dependencyStepId = ProcessStepInstanceId.New();
        var blockedStepId = ProcessStepInstanceId.New();
        await ProjectAsync(
            store,
            StoredEvent(1, runId, ProcessRuntimeEventTypes.StepBlocked, Now.AddMinutes(-5)),
            latestKnownGlobalSequence: 1);
        var state = new ProcessRuntimeStateSnapshot(
            runId,
            runId,
            planId,
            "sha256:plan",
            ProcessRuntimeStatus.Active,
            [
                new ProcessRuntimeStepState(
                    dependencyStepId,
                    ProcessStepDefinitionId.New(),
                    ProcessRuntimeStepStatus.Pending,
                    IsExecutable: true,
                    AttemptNumber: 0,
                    DependencyStepIds: new HashSet<ProcessStepInstanceId>(),
                    RequiredArtifactSlots: new HashSet<ArtifactSlotId>(),
                    ActiveClaimToken: null,
                    CompletedResultKey: null),
                new ProcessRuntimeStepState(
                    blockedStepId,
                    ProcessStepDefinitionId.New(),
                    ProcessRuntimeStepStatus.Blocked,
                    IsExecutable: true,
                    AttemptNumber: 0,
                    DependencyStepIds: new HashSet<ProcessStepInstanceId> { dependencyStepId },
                    RequiredArtifactSlots: new HashSet<ArtifactSlotId>(),
                    ActiveClaimToken: null,
                    CompletedResultKey: null)
            ],
            [],
            [],
            new HashSet<ArtifactSlotId>(),
            Now.AddMinutes(-1));
        var query = new ProcessRuntimeProjectionQueryService(
            store,
            ProcessProjectionJsonCodec.Default,
            new FixedProcessProjectionClock(Now),
            new InMemoryRuntimeStateStore(state),
            new InMemoryAssignmentStore(
            [
                CreateAssignment(runId, planId, dependencyStepId, "feature-repair", ".NET Application Developer"),
                CreateAssignment(runId, planId, blockedStepId, "feature-handoff-after-repair", "Delivery Manager")
            ]));

        var workspace = await query.GetRuntimeWorkspaceAsync(new ProcessRuntimeWorkspaceQuery(
            Now,
            TimeSpan.FromHours(1),
            EventPage: 0,
            EventPageSize: 10,
            TakeRuns: 10,
            SelectedRunId: null));

        var run = Assert.Single(workspace.Runs);
        Assert.Empty(run.OperatorActions);
    }

    [Theory]
    [InlineData(-60)]
    [InlineData(1)]
    public async Task Runtime_workspace_active_agents_include_only_live_nonstale_execution_observations(int updateOffsetSeconds) {
        await using var dbContext = CreateDbContext();
        var store = new EfProcessProjectionStore(dbContext);
        var runId = ProcessRunId.New();
        var planId = ProcessInstancePlanId.New();
        var runningStepId = ProcessStepInstanceId.New();
        var completedStepId = ProcessStepInstanceId.New();
        var staleStepId = ProcessStepInstanceId.New();
        var claimToken = DispatchClaimToken.New();
        await ProjectAsync(
            store,
            StoredEvent(1, runId, ProcessRuntimeEventTypes.StepRunning, Now.AddMinutes(-5)),
            latestKnownGlobalSequence: 1);
        var state = new ProcessRuntimeStateSnapshot(
            runId,
            runId,
            planId,
            "sha256:plan",
            ProcessRuntimeStatus.Active,
            [
                CreateStepState(runningStepId, claimToken)
            ],
            [
                CreateClaim(runningStepId, claimToken, Now.AddMinutes(-1), Now.AddMinutes(29))
            ],
            [],
            new HashSet<ArtifactSlotId>(),
            Now.AddMinutes(-1));
        var assignments = new[]
        {
            CreateAssignment(runId, planId, runningStepId, "implementation", ".NET Developer"),
                CreateAssignment(runId, planId, completedStepId, "peer-review", ".NET QA Review Lead"),
                CreateAssignment(runId, planId, staleStepId, "qa-validation", "Delivery QA Observer")
        };
        const string avatarImageUrl = "_content/CanDoItAll.Components.BaseLib/assets/identity/avatars/avatar-04.jpg";
        var query = new ProcessRuntimeProjectionQueryService(
            store,
            ProcessProjectionJsonCodec.Default,
            new FixedProcessProjectionClock(Now),
            new InMemoryRuntimeStateStore(state),
            new InMemoryAssignmentStore(assignments),
            new InMemoryObservationReader(
                CreateObservation(runId, runningStepId, ".NET Developer", "Running", Now.AddSeconds(updateOffsetSeconds), avatarImageUrl),
                CreateObservation(runId, completedStepId, ".NET QA Review Lead", "Completed", Now.AddMinutes(-1)),
                CreateObservation(runId, staleStepId, "Delivery QA Observer", "Running", Now.AddMinutes(-31))));

        var workspace = await query.GetRuntimeWorkspaceAsync(new ProcessRuntimeWorkspaceQuery(
            Now,
            TimeSpan.FromHours(1),
            EventPage: 0,
            EventPageSize: 10,
            TakeRuns: 10,
            SelectedRunId: null));

        var activeAgent = Assert.Single(workspace.ActiveAgents);
        Assert.Equal(runningStepId.Value, activeAgent.StepInstanceId);
        Assert.Equal(".NET Developer", activeAgent.ExecutorDisplayName);
        Assert.Equal(avatarImageUrl, activeAgent.AgentAvatarImageUrl);
        Assert.True(activeAgent.IsWorking);
        Assert.Equal("AgentFramework execution run", activeAgent.ObservationSource);
    }

    [Fact]
    public async Task Runtime_workspace_can_keep_all_runs_unselected()
    {
        await using var dbContext = CreateDbContext();
        var store = new EfProcessProjectionStore(dbContext);
        var firstRunId = ProcessRunId.New();
        var secondRunId = ProcessRunId.New();
        await ProjectAsync(
            store,
            StoredEvent(1, firstRunId, ProcessRuntimeEventTypes.StepRunning, Now.AddMinutes(-5)),
            latestKnownGlobalSequence: 2);
        await ProjectAsync(
            store,
            StoredEvent(2, secondRunId, ProcessRuntimeEventTypes.StepRunning, Now.AddMinutes(-4)),
            latestKnownGlobalSequence: 2);
        var query = new ProcessRuntimeProjectionQueryService(store, ProcessProjectionJsonCodec.Default, new FixedProcessProjectionClock(Now));

        var workspace = await query.GetRuntimeWorkspaceAsync(new ProcessRuntimeWorkspaceQuery(
            Now,
            TimeSpan.FromHours(1),
            EventPage: 0,
            EventPageSize: 10,
            TakeRuns: 10,
            SelectedRunId: null,
            AutoSelectRun: false));

        Assert.Null(workspace.SelectedRun);
        Assert.Equal(2, workspace.Runs.Count);
        Assert.Equal([1, 2], workspace.Events.Select(runtimeEvent => runtimeEvent.GlobalSequence));
    }

    [Fact]
    public async Task Runtime_workspace_active_agents_do_not_scan_observations_without_active_runtime_steps()
    {
        await using var dbContext = CreateDbContext();
        var store = new EfProcessProjectionStore(dbContext);
        var runId = ProcessRunId.New();
        var planId = ProcessInstancePlanId.New();
        var stepId = ProcessStepInstanceId.New();
        await ProjectAsync(
            store,
            StoredEvent(1, runId, ProcessRuntimeEventTypes.StepRunning, Now.AddMinutes(-5)),
            latestKnownGlobalSequence: 1);
        var state = new ProcessRuntimeStateSnapshot(
            runId,
            runId,
            planId,
            "sha256:plan",
            ProcessRuntimeStatus.Active,
            [],
            [],
            [],
            new HashSet<ArtifactSlotId>(),
            Now.AddMinutes(-1));
        var observationReader = new InMemoryObservationReader(
            CreateObservation(runId, stepId, ".NET Developer", "Running", Now.AddMinutes(-1)));
        var query = new ProcessRuntimeProjectionQueryService(
            store,
            ProcessProjectionJsonCodec.Default,
            new FixedProcessProjectionClock(Now),
            new InMemoryRuntimeStateStore(state),
            new InMemoryAssignmentStore(
            [
                CreateAssignment(runId, planId, stepId, "implementation", ".NET Developer")
            ]),
            observationReader);

        var workspace = await query.GetRuntimeWorkspaceAsync(new ProcessRuntimeWorkspaceQuery(
            Now,
            TimeSpan.FromHours(1),
            EventPage: 0,
            EventPageSize: 10,
            TakeRuns: 10,
            SelectedRunId: null));

        Assert.Empty(workspace.ActiveAgents);
        Assert.Equal(0, observationReader.CallCount);
    }

    [Fact]
    public async Task Runtime_workspace_active_agents_fall_back_to_runtime_claim_when_observation_reader_has_no_match()
    {
        await using var dbContext = CreateDbContext();
        var store = new EfProcessProjectionStore(dbContext);
        var runId = ProcessRunId.New();
        var planId = ProcessInstancePlanId.New();
        var stepId = ProcessStepInstanceId.New();
        var claimToken = DispatchClaimToken.New();
        await ProjectAsync(
            store,
            StoredEvent(1, runId, ProcessRuntimeEventTypes.StepRunning, Now.AddMinutes(-5)),
            latestKnownGlobalSequence: 1);
        var state = new ProcessRuntimeStateSnapshot(
            runId,
            runId,
            planId,
            "sha256:plan",
            ProcessRuntimeStatus.Active,
            [
                CreateStepState(stepId, claimToken)
            ],
            [
                CreateClaim(stepId, claimToken, Now.AddMinutes(-1), Now.AddMinutes(29))
            ],
            [],
            new HashSet<ArtifactSlotId>(),
            Now.AddMinutes(-1));
        var query = new ProcessRuntimeProjectionQueryService(
            store,
            ProcessProjectionJsonCodec.Default,
            new FixedProcessProjectionClock(Now),
            new InMemoryRuntimeStateStore(state),
            new InMemoryAssignmentStore(
            [
                CreateAssignment(runId, planId, stepId, "feature-intake", "Programming Workspace Analyst")
            ]),
            new InMemoryObservationReader());

        var workspace = await query.GetRuntimeWorkspaceAsync(new ProcessRuntimeWorkspaceQuery(
            Now,
            TimeSpan.FromHours(1),
            EventPage: 0,
            EventPageSize: 10,
            TakeRuns: 10,
            SelectedRunId: null));

        var activeAgent = Assert.Single(workspace.ActiveAgents);
        Assert.Equal(stepId.Value, activeAgent.StepInstanceId);
        Assert.Equal("feature-intake", activeAgent.StepKey);
        Assert.Equal("Programming Workspace Analyst", activeAgent.ExecutorDisplayName);
        Assert.True(activeAgent.IsWorking);
        Assert.Equal("Runtime claim without AgentFramework execution evidence", activeAgent.ObservationSource);
        Assert.Contains("No AgentFramework execution run was observed", activeAgent.CurrentActivity, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Projection_freshness_exposes_projector_lag()
    {
        await using var dbContext = CreateDbContext();
        var store = new EfProcessProjectionStore(dbContext);
        var runId = ProcessRunId.New();
        await ProjectAsync(
            store,
            StoredEvent(7, runId, ProcessRuntimeEventTypes.StepRunning, Now.AddMinutes(-1)),
            latestKnownGlobalSequence: 10);
        var query = new ProcessRuntimeProjectionQueryService(store, ProcessProjectionJsonCodec.Default, new FixedProcessProjectionClock(Now));

        var live = await query.GetLiveProcessesAsync(new ProcessLiveProcessesQuery(Now, TimeSpan.FromHours(1), Take: 10));

        var run = Assert.Single(live.Runs);
        Assert.Equal(7, run.Freshness.SourceGlobalSequence);
        Assert.Equal(10, run.Freshness.Lag.LatestKnownGlobalSequence);
        Assert.Equal(3, run.Freshness.Lag.BacklogEventCount);
    }

    [Fact]
    public async Task Restricted_events_project_diagnostic_links_without_raw_payload_detail()
    {
        await using var dbContext = CreateDbContext();
        var store = new EfProcessProjectionStore(dbContext);
        var runId = ProcessRunId.New();
        var restricted = StoredEvent(
            1,
            runId,
            ProcessRuntimeEventTypes.ManagerIncidentRaised,
            Now,
            sensitivity: ProcessEventSensitivity.Restricted,
            payloadHash: "hash:restricted-secret");
        await ProjectAsync(store, restricted, latestKnownGlobalSequence: 1);
        var query = new ProcessRuntimeProjectionQueryService(store, ProcessProjectionJsonCodec.Default, new FixedProcessProjectionClock(Now));

        var history = await query.GetRunHistoryAsync(new ProcessRunHistoryQuery(runId, Now.AddHours(-1), Now.AddHours(1), Take: 10));

        var runtimeEvent = Assert.Single(history.Events);
        Assert.Equal(ProcessProjectedSensitivity.Restricted, runtimeEvent.Sensitivity);
        Assert.Equal($"runtime-event:{restricted.Envelope.EventId}", runtimeEvent.RestrictedDiagnosticReference);
        Assert.DoesNotContain("restricted-secret", runtimeEvent.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Shell_projection_aggregates_metric_buckets_and_tool_usage_deterministically()
    {
        await using var dbContext = CreateDbContext();
        var store = new EfProcessProjectionStore(dbContext);
        var runId = ProcessRunId.New();
        await ProjectAsync(
            store,
            StoredEvent(1, runId, ProcessRuntimeEventTypes.StepRunning, Now.AddMinutes(-5).AddSeconds(10)),
            latestKnownGlobalSequence: 3);
        await ProjectAsync(
            store,
            StoredEvent(2, runId, ProcessRuntimeEventTypes.StepRunning, Now.AddMinutes(-5).AddSeconds(50)),
            latestKnownGlobalSequence: 3);
        await ProjectAsync(
            store,
            StoredEvent(3, runId, ProcessRuntimeEventTypes.ManagerIncidentRaised, Now.AddMinutes(-4).AddSeconds(5)),
            latestKnownGlobalSequence: 3);
        var clock = new FixedProcessProjectionClock(Now);
        var templateLoader = new ProcessTemplatePackLoader(Path.Combine(FindRepositoryRoot(), "Templates", "Processes"));
        var service = new ProcessWorkspaceShellProjectionService(
            clock,
            new ProcessDefinitionCatalogProjectionService(templateLoader, clock),
            new ProcessDefinitionEditorProjectionService(templateLoader, clock),
            new ProcessDefinitionRoleEditorProjectionService(templateLoader, clock),
            new ProcessDefinitionCanvasEditorProjectionService(templateLoader, clock),
            new ProcessDefinitionStepEditorProjectionService(templateLoader, clock),
            new ProcessTemplateCatalogProjectionService(templateLoader, clock),
            new ProcessRuntimeProjectionQueryService(store, ProcessProjectionJsonCodec.Default, clock));

        var shell = await service.GetShellAsync(new ProcessWorkspaceShellRequest(
            ProcessWorkspaceShellScope.Global,
            new ProcessWorkspaceSelectionProjection(ProcessId: null, RunId: null, LaunchPlanId: null),
            new ProcessDefinitionCatalogQueryProjection(SearchText: null, SelectedDefinitionKey: null, ProcessDefinitionCatalogScopeKind.All, Take: 50),
            new ProcessTemplateCatalogQueryProjection(SearchText: null, ProcessTemplateCatalogCategoryKind.All, SelectedItemKey: null, ProcessTemplateCatalogPreviewTabKind.Overview, Take: 50),
            ForceRefresh: false,
            new ProcessRuntimeWorkspaceQueryProjection(ProcessRuntimeHistoryWindow.OneDay, EventPage: 0, EventPageSize: 25, SelectedRunId: null)));

        Assert.Equal(3, shell.Runtime.Stats.EventCount);
        Assert.Equal(
            [
                new DateTimeOffset(2026, 6, 15, 11, 55, 0, TimeSpan.Zero),
                new DateTimeOffset(2026, 6, 15, 11, 56, 0, TimeSpan.Zero)
            ],
            shell.Runtime.MetricPoints.Select(point => point.TimestampUtc));
        Assert.Equal(2, shell.Runtime.MetricPoints[0].EventCount);
        Assert.Equal(0, shell.Runtime.MetricPoints[0].ManagerEventCount);
        Assert.Equal(2, shell.Runtime.MetricPoints[0].ToolCallCount);
        Assert.Equal(40_000, shell.Runtime.MetricPoints[0].DurationMs);
        Assert.Collection(
            shell.Runtime.ToolUsage,
            tool =>
            {
                Assert.Equal("Step Running", tool.ToolName);
                Assert.Equal(2, tool.CallCount);
                Assert.Equal(Now.AddMinutes(-5).AddSeconds(50), tool.LastUsedAtUtc);
            },
            tool =>
            {
                Assert.Equal("Manager Incident Raised", tool.ToolName);
                Assert.Equal(1, tool.CallCount);
                Assert.Equal(Now.AddMinutes(-4).AddSeconds(5), tool.LastUsedAtUtc);
            });
        Assert.Equal(ProcessProjectionComponentState.Present, shell.Provenance.Selection.State);
        Assert.Equal(ProcessProjectionComponentState.Present, shell.Provenance.ShellRefresh.State);
        Assert.Equal(ProcessProjectionComponentState.Present, shell.Provenance.DefinitionCatalog.State);
        Assert.Equal(ProcessProjectionComponentState.Present, shell.Provenance.LiveRunSummary.State);
        Assert.Equal(ProcessProjectionComponentState.Present, shell.Provenance.DerivedProjection.State);
        Assert.Equal(shell.Provenance, shell.Runtime.Provenance);
    }

    [Fact]
    public async Task Shell_projection_uses_full_history_window_for_metrics_when_event_ledger_is_paged()
    {
        await using var dbContext = CreateDbContext();
        var store = new EfProcessProjectionStore(dbContext);
        var runId = ProcessRunId.New();
        await ProjectAsync(
            store,
            StoredEvent(1, runId, ProcessRuntimeEventTypes.StepRunning, Now.AddMinutes(-50)),
            latestKnownGlobalSequence: 7);
        await ProjectAsync(
            store,
            StoredEvent(2, runId, ProcessRuntimeEventTypes.StepRunning, Now.AddMinutes(-49)),
            latestKnownGlobalSequence: 7);
        await ProjectAsync(
            store,
            StoredEvent(3, runId, ProcessRuntimeEventTypes.StepRunning, Now.AddMinutes(-48)),
            latestKnownGlobalSequence: 7);
        await ProjectAsync(
            store,
            StoredEvent(4, runId, ProcessRuntimeEventTypes.StepRunning, Now.AddMinutes(-47)),
            latestKnownGlobalSequence: 7);
        await ProjectAsync(
            store,
            StoredEvent(5, runId, ProcessRuntimeEventTypes.StepRunning, Now.AddMinutes(-46)),
            latestKnownGlobalSequence: 7);
        await ProjectAsync(
            store,
            StoredEvent(6, runId, ProcessRuntimeEventTypes.ManagerIncidentRaised, Now.AddMinutes(-5)),
            latestKnownGlobalSequence: 7);
        await ProjectAsync(
            store,
            StoredEvent(7, runId, ProcessRuntimeEventTypes.StepBlocked, Now.AddMinutes(-4)),
            latestKnownGlobalSequence: 7);
        var clock = new FixedProcessProjectionClock(Now);
        var templateLoader = new ProcessTemplatePackLoader(Path.Combine(FindRepositoryRoot(), "Templates", "Processes"));
        var service = new ProcessWorkspaceShellProjectionService(
            clock,
            new ProcessDefinitionCatalogProjectionService(templateLoader, clock),
            new ProcessDefinitionEditorProjectionService(templateLoader, clock),
            new ProcessDefinitionRoleEditorProjectionService(templateLoader, clock),
            new ProcessDefinitionCanvasEditorProjectionService(templateLoader, clock),
            new ProcessDefinitionStepEditorProjectionService(templateLoader, clock),
            new ProcessTemplateCatalogProjectionService(templateLoader, clock),
            new ProcessRuntimeProjectionQueryService(store, ProcessProjectionJsonCodec.Default, clock));

        var shell = await service.GetShellAsync(new ProcessWorkspaceShellRequest(
            ProcessWorkspaceShellScope.Global,
            new ProcessWorkspaceSelectionProjection(ProcessId: null, RunId: null, LaunchPlanId: null),
            new ProcessDefinitionCatalogQueryProjection(SearchText: null, SelectedDefinitionKey: null, ProcessDefinitionCatalogScopeKind.All, Take: 50),
            new ProcessTemplateCatalogQueryProjection(SearchText: null, ProcessTemplateCatalogCategoryKind.All, SelectedItemKey: null, ProcessTemplateCatalogPreviewTabKind.Overview, Take: 50),
            ForceRefresh: false,
            new ProcessRuntimeWorkspaceQueryProjection(ProcessRuntimeHistoryWindow.OneDay, EventPage: 0, EventPageSize: 5, SelectedRunId: null)));

        Assert.Equal(5, shell.Runtime.Events.Count);
        Assert.True(shell.Runtime.HasMoreEvents);
        Assert.Equal(7, shell.Runtime.Stats.EventCount);
        Assert.Equal(1, shell.Runtime.Stats.ManagerEventCount);
        Assert.Equal(7, shell.Runtime.Stats.ToolCallCount);
        Assert.Contains(shell.Runtime.MetricPoints, point =>
            point.TimestampUtc == new DateTimeOffset(2026, 6, 15, 11, 56, 0, TimeSpan.Zero) &&
            point.EventCount == 1);
        Assert.Contains(shell.Runtime.ToolUsage, tool =>
            tool.ToolName == "Manager Incident Raised" &&
            tool.CallCount == 1);
    }

    [Fact]
    public async Task Shell_projection_aggregates_usage_telemetry_into_stats_and_metric_buckets()
    {
        await using var dbContext = CreateDbContext();
        var store = new EfProcessProjectionStore(dbContext);
        var runId = ProcessRunId.New();
        await ProjectAsync(
            store,
            StoredEvent(1, runId, ProcessRuntimeEventTypes.StepRunning, Now.AddMinutes(-5).AddSeconds(10)),
            latestKnownGlobalSequence: 2);
        await ProjectAsync(
            store,
            StoredEvent(2, runId, ProcessRuntimeEventTypes.ManagerIncidentRaised, Now.AddMinutes(-4).AddSeconds(5)),
            latestKnownGlobalSequence: 2);
        var usageReader = new InMemoryUsageTelemetryReader(
            new ProcessRuntimeUsageObservation(
                Guid.NewGuid(),
                Guid.NewGuid(),
                runId,
                StepInstanceId: null,
                Now.AddMinutes(-5).AddSeconds(20),
                "OpenAI default",
                "gpt-test",
                "agent-runtime",
                "Observed",
                IsKnownUsage: true,
                InputTokens: 100,
                CachedInputTokens: 10,
                OutputTokens: 20,
                ReasoningTokens: 0,
                TotalTokens: 120,
                EstimatedCostUsd: 0m,
                ActualCostUsd: 0.123456m),
            new ProcessRuntimeUsageObservation(
                Guid.NewGuid(),
                Guid.NewGuid(),
                runId,
                StepInstanceId: null,
                Now.AddMinutes(-4).AddSeconds(15),
                "OpenAI default",
                "gpt-test",
                "legacy-agent-run-metric",
                "EstimatedFromMetric",
                IsKnownUsage: false,
                InputTokens: 50,
                CachedInputTokens: 0,
                OutputTokens: 5,
                ReasoningTokens: 0,
                TotalTokens: 55,
                EstimatedCostUsd: 0.045m,
                ActualCostUsd: 0m));
        var clock = new FixedProcessProjectionClock(Now);
        var templateLoader = new ProcessTemplatePackLoader(Path.Combine(FindRepositoryRoot(), "Templates", "Processes"));
        var service = new ProcessWorkspaceShellProjectionService(
            clock,
            new ProcessDefinitionCatalogProjectionService(templateLoader, clock),
            new ProcessDefinitionEditorProjectionService(templateLoader, clock),
            new ProcessDefinitionRoleEditorProjectionService(templateLoader, clock),
            new ProcessDefinitionCanvasEditorProjectionService(templateLoader, clock),
            new ProcessDefinitionStepEditorProjectionService(templateLoader, clock),
            new ProcessTemplateCatalogProjectionService(templateLoader, clock),
            new ProcessRuntimeProjectionQueryService(store, ProcessProjectionJsonCodec.Default, clock),
            runtimeUsageTelemetryReader: usageReader);

        var shell = await service.GetShellAsync(new ProcessWorkspaceShellRequest(
            ProcessWorkspaceShellScope.Global,
            new ProcessWorkspaceSelectionProjection(ProcessId: null, RunId: null, LaunchPlanId: null),
            new ProcessDefinitionCatalogQueryProjection(SearchText: null, SelectedDefinitionKey: null, ProcessDefinitionCatalogScopeKind.All, Take: 50),
            new ProcessTemplateCatalogQueryProjection(SearchText: null, ProcessTemplateCatalogCategoryKind.All, SelectedItemKey: null, ProcessTemplateCatalogPreviewTabKind.Overview, Take: 50),
            ForceRefresh: false,
            new ProcessRuntimeWorkspaceQueryProjection(ProcessRuntimeHistoryWindow.OneDay, EventPage: 0, EventPageSize: 25, SelectedRunId: null)));

        Assert.Equal(150, shell.Runtime.Stats.InputTokens);
        Assert.Equal(10, shell.Runtime.Stats.CachedInputTokens);
        Assert.Equal(25, shell.Runtime.Stats.OutputTokens);
        Assert.Equal(175, shell.Runtime.Stats.TotalTokens);
        Assert.Equal(0.045m, shell.Runtime.Stats.EstimatedCost);
        Assert.Equal(0.123456m, shell.Runtime.Stats.ActualCost);
        Assert.Equal(55_000, shell.Runtime.Stats.DurationMs);
        Assert.Equal(2, shell.Runtime.MetricPoints.Count);
        Assert.Equal(100, shell.Runtime.MetricPoints[0].InputTokens);
        Assert.Equal(20, shell.Runtime.MetricPoints[0].OutputTokens);
        Assert.Equal(120, shell.Runtime.MetricPoints[0].TotalTokens);
        Assert.Equal(0.123456m, shell.Runtime.MetricPoints[0].ActualCost);
        Assert.Equal(50, shell.Runtime.MetricPoints[1].InputTokens);
        Assert.Equal(5, shell.Runtime.MetricPoints[1].OutputTokens);
        Assert.Equal(55, shell.Runtime.MetricPoints[1].TotalTokens);
        Assert.Equal(0.045m, shell.Runtime.MetricPoints[1].EstimatedCost);
        Assert.Equal(1, usageReader.CallCount);
        Assert.Equal(ProcessProjectionComponentState.Present, shell.Provenance.UsageTelemetry.State);
        Assert.Equal(ProcessProjectionComponentSource.UsageTelemetry, shell.Provenance.UsageTelemetry.Source);
        Assert.NotNull(shell.Provenance.UsageTelemetry.ContentFingerprint);
        Assert.Equal(shell.Provenance, shell.Runtime.Provenance);
    }

    [Fact]
    public async Task Shell_projection_provenance_distinguishes_absent_usage_from_disabled_usage()
    {
        await using var dbContext = CreateDbContext();
        var store = new EfProcessProjectionStore(dbContext);
        var runId = ProcessRunId.New();
        await ProjectAsync(
            store,
            StoredEvent(1, runId, ProcessRuntimeEventTypes.StepRunning, Now.AddMinutes(-5)),
            latestKnownGlobalSequence: 1);
        var usageReader = new InMemoryUsageTelemetryReader();
        var clock = new FixedProcessProjectionClock(Now);
        var templateLoader = new ProcessTemplatePackLoader(Path.Combine(FindRepositoryRoot(), "Templates", "Processes"));
        var service = new ProcessWorkspaceShellProjectionService(
            clock,
            new ProcessDefinitionCatalogProjectionService(templateLoader, clock),
            new ProcessDefinitionEditorProjectionService(templateLoader, clock),
            new ProcessDefinitionRoleEditorProjectionService(templateLoader, clock),
            new ProcessDefinitionCanvasEditorProjectionService(templateLoader, clock),
            new ProcessDefinitionStepEditorProjectionService(templateLoader, clock),
            new ProcessTemplateCatalogProjectionService(templateLoader, clock),
            new ProcessRuntimeProjectionQueryService(store, ProcessProjectionJsonCodec.Default, clock),
            runtimeUsageTelemetryReader: usageReader);
        var selection = new ProcessWorkspaceSelectionProjection(ProcessId: null, RunId: runId.Value, LaunchPlanId: null);
        var catalogQuery = new ProcessDefinitionCatalogQueryProjection(
            SearchText: null,
            SelectedDefinitionKey: null,
            ProcessDefinitionCatalogScopeKind.All,
            Take: 50);
        var templateQuery = new ProcessTemplateCatalogQueryProjection(
            SearchText: null,
            ProcessTemplateCatalogCategoryKind.All,
            SelectedItemKey: null,
            ProcessTemplateCatalogPreviewTabKind.Overview,
            Take: 50);

        var absent = await service.GetShellAsync(new ProcessWorkspaceShellRequest(
            ProcessWorkspaceShellScope.Global,
            selection,
            catalogQuery,
            templateQuery,
            ForceRefresh: false,
            new ProcessRuntimeWorkspaceQueryProjection(
                ProcessRuntimeHistoryWindow.OneDay,
                EventPage: 0,
                EventPageSize: 25,
                runId.Value)));
        var disabled = await service.GetShellAsync(new ProcessWorkspaceShellRequest(
            ProcessWorkspaceShellScope.Global,
            selection,
            catalogQuery,
            templateQuery,
            ForceRefresh: false,
            new ProcessRuntimeWorkspaceQueryProjection(
                ProcessRuntimeHistoryWindow.OneDay,
                EventPage: 0,
                EventPageSize: 25,
                runId.Value,
                LoadOptions: new ProcessRuntimeWorkspaceLoadOptions
                {
                    IncludeUsageTelemetry = false
                })));

        Assert.Equal(ProcessProjectionComponentState.Absent, absent.Provenance.UsageTelemetry.State);
        Assert.Equal(
            ProcessProjectionComponentAbsenceReason.NoData,
            absent.Provenance.UsageTelemetry.AbsenceReason);
        Assert.NotNull(absent.Provenance.UsageTelemetry.ContentFingerprint);
        Assert.Equal(ProcessProjectionComponentState.NotRequested, disabled.Provenance.UsageTelemetry.State);
        Assert.Equal(
            ProcessProjectionComponentAbsenceReason.LoadOptionDisabled,
            disabled.Provenance.UsageTelemetry.AbsenceReason);
        Assert.Equal(1, usageReader.CallCount);
    }

    [Fact]
    public async Task Runtime_workspace_honors_explicit_historic_run_outside_live_window()
    {
        await using var dbContext = CreateDbContext();
        var projectionStore = new EfProcessProjectionStore(dbContext);
        var runRecordStore = new EfProcessRunRecordStore(dbContext);
        var runId = ProcessRunId.New();
        var endedAtUtc = Now.AddDays(-60);
        await ProjectAsync(
            projectionStore,
            StoredEvent(1, runId, ProcessRuntimeEventTypes.ProcessRunFailed, endedAtUtc),
            latestKnownGlobalSequence: 1);
        await runRecordStore.UpsertSeedAsync(new ProcessRunRecordSeed(
            new ProcessRunRecordIdentity(
                runId,
                runId,
                ParentRunId: null,
                PlanId: null,
                DefinitionId: null,
                DefinitionVersionId: null,
                ProjectId: null),
            ProcessRunDisposition.Failed,
            endedAtUtc,
            SourceGlobalSequence: 1,
            SourceRootSequence: 1,
            ObservedAtUtc: endedAtUtc));
        var service = new ProcessRuntimeProjectionQueryService(
            projectionStore,
            ProcessProjectionJsonCodec.Default,
            new FixedProcessProjectionClock(Now),
            runRecordStore: runRecordStore);

        var result = await service.GetRuntimeWorkspaceAsync(new ProcessRuntimeWorkspaceQuery(
            Now,
            TimeSpan.FromDays(1),
            EventPage: 0,
            EventPageSize: 25,
            TakeRuns: 10,
            runId,
            AutoSelectRun: true));

        Assert.Equal(runId, Assert.Single(result.Runs).RunId);
        Assert.Equal(runId, result.SelectedRun?.RunId);
        Assert.Equal(runId, result.SelectedRunRecord?.Summary.Identity.RunId);
        Assert.Equal(ProcessProjectionComponentState.Present, result.Provenance.SelectedRunDetail.State);
        Assert.Equal(
            ProcessProjectionComponentSource.RuntimeProjectionStore,
            result.Provenance.SelectedRunDetail.Source);
        Assert.Equal(ProcessProjectionComponentState.Present, result.Provenance.SelectedRunRecord.State);
        Assert.Equal(ProcessProjectionComponentSource.RunRecordStore, result.Provenance.SelectedRunRecord.Source);
        Assert.Equal(1, result.Provenance.SelectedRunRecord.RunRecordRevision?.SourceGlobalSequence);
        Assert.Equal(1, result.Provenance.SelectedRunRecord.RunRecordRevision?.SourceRootSequence);
        Assert.Equal(ProcessProjectionComponentState.NotRequested, result.Provenance.MetricHistory.State);
        Assert.Equal(
            ProcessProjectionComponentAbsenceReason.SupersededByDurableRecord,
            result.Provenance.MetricHistory.AbsenceReason);
    }

    [Fact]
    public async Task Shell_projection_does_not_rebuild_incomplete_terminal_record_from_deep_history()
    {
        await using var dbContext = CreateDbContext();
        var projectionStore = new EfProcessProjectionStore(dbContext);
        var runRecordStore = new EfProcessRunRecordStore(dbContext);
        var runId = ProcessRunId.New();
        var endedAtUtc = Now.AddMinutes(-5);
        await ProjectAsync(
            projectionStore,
            StoredEvent(1, runId, ProcessRuntimeEventTypes.ProcessRunFailed, endedAtUtc),
            latestKnownGlobalSequence: 1);
        await runRecordStore.UpsertSeedAsync(new ProcessRunRecordSeed(
            new ProcessRunRecordIdentity(
                runId,
                runId,
                ParentRunId: null,
                PlanId: null,
                DefinitionId: null,
                DefinitionVersionId: null,
                ProjectId: null),
            ProcessRunDisposition.Failed,
            endedAtUtc,
            SourceGlobalSequence: 1,
            SourceRootSequence: 1,
            ObservedAtUtc: endedAtUtc));
        var countingStore = new CountingProjectionStore(projectionStore);
        var usageReader = new InMemoryUsageTelemetryReader();
        var clock = new FixedProcessProjectionClock(Now);
        var templateLoader = new ProcessTemplatePackLoader(Path.Combine(FindRepositoryRoot(), "Templates", "Processes"));
        var service = new ProcessWorkspaceShellProjectionService(
            clock,
            new ProcessDefinitionCatalogProjectionService(templateLoader, clock),
            new ProcessDefinitionEditorProjectionService(templateLoader, clock),
            new ProcessDefinitionRoleEditorProjectionService(templateLoader, clock),
            new ProcessDefinitionCanvasEditorProjectionService(templateLoader, clock),
            new ProcessDefinitionStepEditorProjectionService(templateLoader, clock),
            new ProcessTemplateCatalogProjectionService(templateLoader, clock),
            new ProcessRuntimeProjectionQueryService(
                countingStore,
                ProcessProjectionJsonCodec.Default,
                clock,
                runRecordStore: runRecordStore),
            runtimeUsageTelemetryReader: usageReader);

        var shell = await service.GetShellAsync(new ProcessWorkspaceShellRequest(
            ProcessWorkspaceShellScope.Global,
            new ProcessWorkspaceSelectionProjection(ProcessId: null, RunId: runId.Value, LaunchPlanId: null),
            new ProcessDefinitionCatalogQueryProjection(SearchText: null, SelectedDefinitionKey: null, ProcessDefinitionCatalogScopeKind.All, Take: 50),
            new ProcessTemplateCatalogQueryProjection(SearchText: null, ProcessTemplateCatalogCategoryKind.All, SelectedItemKey: null, ProcessTemplateCatalogPreviewTabKind.Overview, Take: 50),
            ForceRefresh: false,
            new ProcessRuntimeWorkspaceQueryProjection(
                ProcessRuntimeHistoryWindow.OneDay,
                EventPage: 0,
                EventPageSize: 25,
                runId.Value)));

        Assert.Equal(1, countingStore.ReadHistoryCallCount);
        Assert.Equal(0, usageReader.CallCount);
        Assert.Empty(shell.Runtime.MetricPoints);
        Assert.Contains("Durable facts are pending", shell.Runtime.Summary, StringComparison.Ordinal);
        Assert.Contains("0 attempt(s)", shell.Runtime.AttentionSummary, StringComparison.Ordinal);
        Assert.Equal(ProcessProjectionComponentState.NotRequested, shell.Provenance.UsageTelemetry.State);
        Assert.Equal(
            ProcessProjectionComponentAbsenceReason.SupersededByDurableRecord,
            shell.Provenance.UsageTelemetry.AbsenceReason);
    }

    [Theory]
    [InlineData(ProcessRunEvidenceSource.None)]
    [InlineData(ProcessRunEvidenceSource.ExecutionObservations)]
    [InlineData(ProcessRunEvidenceSource.UsageTelemetry)]
    [InlineData(ProcessRunEvidenceSource.Pricing)]
    public async Task Shell_projection_uses_exact_durable_event_aggregates_without_fabricating_manager_end_point(ProcessRunEvidenceSource missing)
    {
        await using var dbContext = CreateDbContext();
        var projectionStore = new EfProcessProjectionStore(dbContext);
        var runRecordStore = new EfProcessRunRecordStore(dbContext);
        var runId = ProcessRunId.New();
        var endedAtUtc = Now.AddMinutes(-5);
        await ProjectAsync(
            projectionStore,
            StoredEvent(
                1,
                runId,
                ProcessRuntimeEventTypes.ProcessRunCompleted,
                endedAtUtc),
            latestKnownGlobalSequence: 1);
        var identity = new ProcessRunRecordIdentity(
            runId,
            runId,
            ParentRunId: null,
            PlanId: null,
            DefinitionId: null,
            DefinitionVersionId: null,
            ProjectId: null);
        await runRecordStore.UpsertSeedAsync(new ProcessRunRecordSeed(
            identity,
            ProcessRunDisposition.Succeeded,
            endedAtUtc,
            SourceGlobalSequence: 1,
            SourceRootSequence: 1,
            ObservedAtUtc: endedAtUtc));
        var claim = Assert.Single(await runRecordStore.ClaimFactsAsync(
            new ProcessRunRecordClaimRequest(
                endedAtUtc.AddMinutes(1),
                TimeSpan.FromMinutes(5),
                Take: 1)));
        var step = new ProcessRunStepFact(
            runId,
            ProcessStepInstanceId.New(),
            ProcessStepDefinitionId.New(),
            "completed-step",
            ProcessRunStepOutcome.Completed,
            AttemptCount: 1,
            ParticipantId: null,
            WorkflowId: null,
            DependencyStepIds: [],
            ExecutionRunIds: [],
            StartedAtUtc: endedAtUtc.AddSeconds(-30),
            EndedAtUtc: endedAtUtc,
            DurationMilliseconds: 30_000,
            InputTokenCount: 10,
            CachedInputTokenCount: 2,
            OutputTokenCount: 5,
            ReasoningTokenCount: 1,
            TotalTokenCount: 18,
            EstimatedCost: 0.12m,
            ActualCost: 0.11m,
            ToolCallCount: 2,
            ArtifactCount: 0);
        var skipped = step with {
            StepInstanceId = ProcessStepInstanceId.New(), StepDefinitionId = ProcessStepDefinitionId.New(),
            StepKey = "conditional", Outcome = ProcessRunStepOutcome.Skipped, AttemptCount = 0,
            StartedAtUtc = null, DurationMilliseconds = 0, InputTokenCount = 0, CachedInputTokenCount = 0,
            OutputTokenCount = 0, ReasoningTokenCount = 0, TotalTokenCount = 0, EstimatedCost = 0, ActualCost = 0, ToolCallCount = 0
        };
        var facts = new ProcessRunHardFacts(
            Steps: [step, skipped],
            ParticipantIds: [],
            WorkflowIds: [],
            SubprocessRunIds: [],
            ExecutionRunIds: [],
            ArtifactIds: [])
        {
            TotalRuntimeEventCount = 3,
            ManagerRuntimeEventCount = 1,
            RuntimeEventMinuteBuckets =
            [
                new ProcessRunRuntimeEventMinuteBucket(
                    endedAtUtc.AddMinutes(-2),
                    EventCount: 2,
                    ManagerEventCount: 1,
                    DurationMilliseconds: 30_000),
                new ProcessRunRuntimeEventMinuteBucket(
                    endedAtUtc.AddMinutes(-1),
                    EventCount: 1,
                    ManagerEventCount: 0,
                    DurationMilliseconds: 0)
            ],
            RuntimeEventCategories =
            [
                new ProcessRunRuntimeEventCategoryAggregate(
                    ProcessRunRuntimeEventCategory.Step,
                    EventCount: 2,
                    FirstOccurredAtUtc: endedAtUtc.AddMinutes(-2).AddSeconds(10),
                    LastOccurredAtUtc: endedAtUtc.AddMinutes(-1).AddSeconds(20)),
                new ProcessRunRuntimeEventCategoryAggregate(
                    ProcessRunRuntimeEventCategory.Manager,
                    EventCount: 1,
                    FirstOccurredAtUtc: endedAtUtc.AddMinutes(-2).AddSeconds(40),
                    LastOccurredAtUtc: endedAtUtc.AddMinutes(-2).AddSeconds(40))
            ]
        };
        var metrics = new ProcessRunRecordMetrics(
            StartedAtUtc: endedAtUtc.AddMinutes(-10),
            endedAtUtc,
            DurationMilliseconds: 600_000,
            TotalStepCount: 2,
            ExecutableStepCount: 2,
            CompletedStepCount: 1,
            FailedStepCount: 0,
            CancelledStepCount: 0,
            RepetitionCount: 0,
            ExecutionCount: 1,
            ReworkCount: 1,
            IncidentCount: 1,
            EscalationCount: 1,
            InputTokenCount: 10,
            CachedInputTokenCount: 2,
            OutputTokenCount: 5,
            ReasoningTokenCount: 1,
            TotalTokenCount: 18,
            EstimatedCost: 0.12m,
            ActualCost: 0.11m,
            ToolCallCount: 2,
            ArtifactCount: 0,
            SubprocessCount: 0);
        Assert.True(await runRecordStore.CompleteFactsAsync(
            new ProcessRunFactsCompletion(
                identity,
                claim.SourceGlobalSequence,
                claim.ClaimToken,
                missing == ProcessRunEvidenceSource.None ? ProcessRunRecordCompleteness.Complete : ProcessRunRecordCompleteness.Partial,
                ProcessRunEvidenceSource.All & ~missing,
                missing,
                CompletenessWarnings: [],
                metrics,
                facts,
                CompletedAtUtc: endedAtUtc.AddMinutes(2))));

        var clock = new FixedProcessProjectionClock(Now);
        var templateLoader = new ProcessTemplatePackLoader(
            Path.Combine(FindRepositoryRoot(), "Templates", "Processes"));
        var service = new ProcessWorkspaceShellProjectionService(
            clock,
            new ProcessDefinitionCatalogProjectionService(templateLoader, clock),
            new ProcessDefinitionEditorProjectionService(templateLoader, clock),
            new ProcessDefinitionRoleEditorProjectionService(templateLoader, clock),
            new ProcessDefinitionCanvasEditorProjectionService(templateLoader, clock),
            new ProcessDefinitionStepEditorProjectionService(templateLoader, clock),
            new ProcessTemplateCatalogProjectionService(templateLoader, clock),
            new ProcessRuntimeProjectionQueryService(
                projectionStore,
                ProcessProjectionJsonCodec.Default,
                clock,
                runRecordStore: runRecordStore));

        var shell = await service.GetShellAsync(new ProcessWorkspaceShellRequest(
            ProcessWorkspaceShellScope.Global,
            new ProcessWorkspaceSelectionProjection(
                ProcessId: null,
                RunId: runId.Value,
                LaunchPlanId: null),
            new ProcessDefinitionCatalogQueryProjection(
                SearchText: null,
                SelectedDefinitionKey: null,
                ProcessDefinitionCatalogScopeKind.All,
                Take: 50),
            new ProcessTemplateCatalogQueryProjection(
                SearchText: null,
                ProcessTemplateCatalogCategoryKind.All,
                SelectedItemKey: null,
                ProcessTemplateCatalogPreviewTabKind.Overview,
                Take: 50),
            ForceRefresh: false,
            new ProcessRuntimeWorkspaceQueryProjection(
                ProcessRuntimeHistoryWindow.OneDay,
                EventPage: 0,
                EventPageSize: 25,
                runId.Value)));

        Assert.Equal(3, shell.Runtime.Stats.EventCount);
        Assert.Equal(1, shell.Runtime.Stats.ManagerEventCount);
        Assert.Contains(shell.Runtime.MetricPoints, point =>
            point.TimestampUtc == endedAtUtc.AddMinutes(-2) &&
            point.EventCount == 2 &&
            point.ManagerEventCount == 1 &&
            point.DurationMs == 30_000);
        var terminalMinute = Assert.Single(
            shell.Runtime.MetricPoints,
            point => point.TimestampUtc == endedAtUtc);
        Assert.Equal(0, terminalMinute.EventCount);
        Assert.Equal(0, terminalMinute.ManagerEventCount);
        Assert.Equal(2, terminalMinute.ToolCallCount);
        Assert.Contains(shell.Runtime.ToolUsage, activity =>
            activity.ToolName == "Step events" &&
            activity.CallCount == 2 &&
            activity.LastUsedAtUtc == endedAtUtc.AddMinutes(-1).AddSeconds(20));
        Assert.Contains(shell.Runtime.ToolUsage, activity =>
            activity.ToolName == "Manager events" &&
            activity.CallCount == 1 &&
            activity.LastUsedAtUtc == endedAtUtc.AddMinutes(-2).AddSeconds(40));

        var compactRequest = new ProcessWorkspaceShellRequest(
            ProcessWorkspaceShellScope.Global,
            new ProcessWorkspaceSelectionProjection(
                ProcessId: null,
                RunId: runId.Value,
                LaunchPlanId: null),
            new ProcessDefinitionCatalogQueryProjection(
                SearchText: null,
                SelectedDefinitionKey: null,
                ProcessDefinitionCatalogScopeKind.All,
                Take: 50),
            new ProcessTemplateCatalogQueryProjection(
                SearchText: null,
                ProcessTemplateCatalogCategoryKind.All,
                SelectedItemKey: null,
                ProcessTemplateCatalogPreviewTabKind.Overview,
                Take: 50),
            ForceRefresh: false,
            new ProcessRuntimeWorkspaceQueryProjection(
                ProcessRuntimeHistoryWindow.OneDay,
                EventPage: 0,
                EventPageSize: 25,
                runId.Value,
                LoadOptions: new ProcessRuntimeWorkspaceLoadOptions
                {
                    IncludeMetricHistory = false,
                    IncludeActiveAgents = false,
                    IncludeUsageTelemetry = false
                }));

        var compactShell = await service.GetShellAsync(compactRequest);
        Assert.NotNull(compactShell.Runtime.SelectedRunRecord);
        Assert.Null(compactShell.Runtime.SelectedRunRecord.Facts);
        Assert.Equal(18, compactShell.Runtime.Stats.TotalTokens);
        Assert.Equal(0.12m, compactShell.Runtime.Stats.EstimatedCost);
        Assert.Equal(0.11m, compactShell.Runtime.Stats.ActualCost);
        Assert.Empty(compactShell.Runtime.MetricPoints);
        var query = compactRequest.RuntimeQuery!;
        var managerShell = await service.GetShellAsync(compactRequest with {
            RuntimeQuery = query with {
                LoadOptions = query.LoadOptions! with {
                    IncludeRunRecordFacts = true,
                    IncludeHistory = false,
                    IncludeUsageTelemetry = true
                }
            }
        });
        Assert.Empty(managerShell.Runtime.Events);
        var managerFacts = Assert.IsType<ProcessRunHardFacts>(managerShell.Runtime.SelectedRunRecord?.Facts);
        Assert.Equal(step.StepInstanceId, Assert.Single(managerFacts.Steps, item => item.Outcome == ProcessRunStepOutcome.Completed).StepInstanceId);
        Assert.Contains("1 skipped out of 2 defined", managerShell.Runtime.Summary, StringComparison.Ordinal);
        Assert.Contains("skipped steps excluded", compactShell.Runtime.Summary, StringComparison.Ordinal);
        Assert.Equal(compactShell.Runtime.Stats.TotalTokens, managerShell.Runtime.Stats.TotalTokens);
        Assert.Equal(missing != ProcessRunEvidenceSource.None, compactShell.Runtime.Stats.HasIncompleteUsage);
        if (missing == ProcessRunEvidenceSource.None) {
            Assert.Contains("18 tokens", compactShell.Runtime.Summary, StringComparison.Ordinal);
            Assert.Contains("0.11 actual cost", compactShell.Runtime.Summary, StringComparison.Ordinal);
        } else {
            Assert.Contains("Usage is incomplete", compactShell.Runtime.Summary, StringComparison.Ordinal);
            Assert.Contains(missing.ToString(), compactShell.Runtime.Summary, StringComparison.Ordinal);
            Assert.DoesNotContain("0.11 actual cost", compactShell.Runtime.Summary, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Shell_projection_scopes_usage_telemetry_to_selected_run()
    {
        await using var dbContext = CreateDbContext();
        var store = new EfProcessProjectionStore(dbContext);
        var selectedRunId = ProcessRunId.New();
        var unrelatedRunId = ProcessRunId.New();
        await ProjectAsync(
            store,
            StoredEvent(1, unrelatedRunId, ProcessRuntimeEventTypes.StepRunning, Now.AddMinutes(-6)),
            latestKnownGlobalSequence: 2);
        await ProjectAsync(
            store,
            StoredEvent(2, selectedRunId, ProcessRuntimeEventTypes.StepRunning, Now.AddMinutes(-5)),
            latestKnownGlobalSequence: 2);
        var usageReader = new InMemoryUsageTelemetryReader(
            new ProcessRuntimeUsageObservation(
                Guid.NewGuid(),
                Guid.NewGuid(),
                selectedRunId,
                StepInstanceId: null,
                Now.AddMinutes(-5),
                "OpenAI default",
                "gpt-test",
                "agent-runtime",
                "Observed",
                IsKnownUsage: true,
                InputTokens: 100,
                CachedInputTokens: 10,
                OutputTokens: 20,
                ReasoningTokens: 0,
                TotalTokens: 120,
                EstimatedCostUsd: 0m,
                ActualCostUsd: 0.123456m),
            new ProcessRuntimeUsageObservation(
                Guid.NewGuid(),
                Guid.NewGuid(),
                unrelatedRunId,
                StepInstanceId: null,
                Now.AddMinutes(-6),
                "OpenAI default",
                "gpt-test",
                "agent-runtime",
                "Observed",
                IsKnownUsage: true,
                InputTokens: 900,
                CachedInputTokens: 0,
                OutputTokens: 90,
                ReasoningTokens: 0,
                TotalTokens: 990,
                EstimatedCostUsd: 0m,
                ActualCostUsd: 9.9m));
        var clock = new FixedProcessProjectionClock(Now);
        var templateLoader = new ProcessTemplatePackLoader(Path.Combine(FindRepositoryRoot(), "Templates", "Processes"));
        var service = new ProcessWorkspaceShellProjectionService(
            clock,
            new ProcessDefinitionCatalogProjectionService(templateLoader, clock),
            new ProcessDefinitionEditorProjectionService(templateLoader, clock),
            new ProcessDefinitionRoleEditorProjectionService(templateLoader, clock),
            new ProcessDefinitionCanvasEditorProjectionService(templateLoader, clock),
            new ProcessDefinitionStepEditorProjectionService(templateLoader, clock),
            new ProcessTemplateCatalogProjectionService(templateLoader, clock),
            new ProcessRuntimeProjectionQueryService(store, ProcessProjectionJsonCodec.Default, clock),
            runtimeUsageTelemetryReader: usageReader);

        var shell = await service.GetShellAsync(new ProcessWorkspaceShellRequest(
            ProcessWorkspaceShellScope.Global,
            new ProcessWorkspaceSelectionProjection(ProcessId: null, RunId: selectedRunId.Value, LaunchPlanId: null),
            new ProcessDefinitionCatalogQueryProjection(SearchText: null, SelectedDefinitionKey: null, ProcessDefinitionCatalogScopeKind.All, Take: 50),
            new ProcessTemplateCatalogQueryProjection(SearchText: null, ProcessTemplateCatalogCategoryKind.All, SelectedItemKey: null, ProcessTemplateCatalogPreviewTabKind.Overview, Take: 50),
            ForceRefresh: false,
            new ProcessRuntimeWorkspaceQueryProjection(ProcessRuntimeHistoryWindow.OneDay, EventPage: 0, EventPageSize: 25, selectedRunId.Value)));

        Assert.Equal(100, shell.Runtime.Stats.InputTokens);
        Assert.Equal(10, shell.Runtime.Stats.CachedInputTokens);
        Assert.Equal(20, shell.Runtime.Stats.OutputTokens);
        Assert.Equal(120, shell.Runtime.Stats.TotalTokens);
        Assert.Equal(0.123456m, shell.Runtime.Stats.ActualCost);
        Assert.NotNull(usageReader.LastQuery);
        Assert.Contains(selectedRunId, usageReader.LastQuery!.RunIds);
        Assert.DoesNotContain(unrelatedRunId, usageReader.LastQuery.RunIds);
    }

    [Fact]
    public async Task Shell_projection_selected_active_run_attention_summary_does_not_borrow_unselected_blocker()
    {
        await using var dbContext = CreateDbContext();
        var store = new EfProcessProjectionStore(dbContext);
        var selectedRunId = ProcessRunId.New();
        var blockedRunId = ProcessRunId.New();
        var planId = ProcessInstancePlanId.New();
        var selectedStepId = ProcessStepInstanceId.New();
        var selectedClaimToken = DispatchClaimToken.New();
        await ProjectAsync(
            store,
            StoredEvent(1, blockedRunId, ProcessRuntimeEventTypes.StepBlocked, Now.AddMinutes(-3)),
            latestKnownGlobalSequence: 2);
        await ProjectAsync(
            store,
            StoredEvent(2, selectedRunId, ProcessRuntimeEventTypes.StepRunning, Now.AddMinutes(-1)),
            latestKnownGlobalSequence: 2);
        var selectedState = new ProcessRuntimeStateSnapshot(
            selectedRunId,
            selectedRunId,
            planId,
            "sha256:plan",
            ProcessRuntimeStatus.Active,
            [
                CreateStepState(selectedStepId, selectedClaimToken)
            ],
            [
                CreateClaim(selectedStepId, selectedClaimToken, Now.AddMinutes(-2), Now.AddMinutes(20))
            ],
            [],
            new HashSet<ArtifactSlotId>(),
            Now.AddMinutes(-1));
        var clock = new FixedProcessProjectionClock(Now);
        var templateLoader = new ProcessTemplatePackLoader(Path.Combine(FindRepositoryRoot(), "Templates", "Processes"));
        var service = new ProcessWorkspaceShellProjectionService(
            clock,
            new ProcessDefinitionCatalogProjectionService(templateLoader, clock),
            new ProcessDefinitionEditorProjectionService(templateLoader, clock),
            new ProcessDefinitionRoleEditorProjectionService(templateLoader, clock),
            new ProcessDefinitionCanvasEditorProjectionService(templateLoader, clock),
            new ProcessDefinitionStepEditorProjectionService(templateLoader, clock),
            new ProcessTemplateCatalogProjectionService(templateLoader, clock),
            new ProcessRuntimeProjectionQueryService(
                store,
                ProcessProjectionJsonCodec.Default,
                clock,
                new InMemoryRuntimeStateStore(selectedState),
                new InMemoryAssignmentStore(
                [
                    CreateAssignment(selectedRunId, planId, selectedStepId, "code-change", ".NET Application Developer")
                ]),
                new InMemoryObservationReader()));

        var shell = await service.GetShellAsync(new ProcessWorkspaceShellRequest(
            ProcessWorkspaceShellScope.Global,
            new ProcessWorkspaceSelectionProjection(ProcessId: null, RunId: selectedRunId.Value, LaunchPlanId: null),
            new ProcessDefinitionCatalogQueryProjection(SearchText: null, SelectedDefinitionKey: null, ProcessDefinitionCatalogScopeKind.All, Take: 50),
            new ProcessTemplateCatalogQueryProjection(SearchText: null, ProcessTemplateCatalogCategoryKind.All, SelectedItemKey: null, ProcessTemplateCatalogPreviewTabKind.Overview, Take: 50),
            ForceRefresh: false,
            new ProcessRuntimeWorkspaceQueryProjection(ProcessRuntimeHistoryWindow.OneDay, EventPage: 0, EventPageSize: 25, selectedRunId.Value)));

        Assert.Contains("active agent", shell.Runtime.AttentionSummary, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(selectedRunId.Value.ToString("N")[..8], shell.Runtime.AttentionSummary, StringComparison.Ordinal);
        Assert.DoesNotContain("StepBlocked", shell.Runtime.AttentionSummary, StringComparison.Ordinal);
        Assert.DoesNotContain(blockedRunId.Value.ToString("N")[..8], shell.Runtime.AttentionSummary, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Shell_projection_selected_active_run_attention_summary_reports_current_step_without_agent_observation()
    {
        await using var dbContext = CreateDbContext();
        var store = new EfProcessProjectionStore(dbContext);
        var runId = ProcessRunId.New();
        var planId = ProcessInstancePlanId.New();
        var stepId = ProcessStepInstanceId.New();
        var claimToken = DispatchClaimToken.New();
        await ProjectAsync(
            store,
            StoredEvent(1, runId, ProcessRuntimeEventTypes.StepRunning, Now.AddMinutes(-1)),
            latestKnownGlobalSequence: 1);
        var state = new ProcessRuntimeStateSnapshot(
            runId,
            runId,
            planId,
            "sha256:plan",
            ProcessRuntimeStatus.Active,
            [
                CreateStepState(stepId, claimToken)
            ],
            [
                CreateClaim(stepId, claimToken, Now.AddMinutes(-2), Now.AddMinutes(20))
            ],
            [],
            new HashSet<ArtifactSlotId>(),
            Now.AddMinutes(-1));
        var clock = new FixedProcessProjectionClock(Now);
        var templateLoader = new ProcessTemplatePackLoader(Path.Combine(FindRepositoryRoot(), "Templates", "Processes"));
        var service = new ProcessWorkspaceShellProjectionService(
            clock,
            new ProcessDefinitionCatalogProjectionService(templateLoader, clock),
            new ProcessDefinitionEditorProjectionService(templateLoader, clock),
            new ProcessDefinitionRoleEditorProjectionService(templateLoader, clock),
            new ProcessDefinitionCanvasEditorProjectionService(templateLoader, clock),
            new ProcessDefinitionStepEditorProjectionService(templateLoader, clock),
            new ProcessTemplateCatalogProjectionService(templateLoader, clock),
            new ProcessRuntimeProjectionQueryService(
                store,
                ProcessProjectionJsonCodec.Default,
                clock,
                new InMemoryRuntimeStateStore(state),
                new InMemoryAssignmentStore([]),
                new InMemoryObservationReader()));

        var shell = await service.GetShellAsync(new ProcessWorkspaceShellRequest(
            ProcessWorkspaceShellScope.Global,
            new ProcessWorkspaceSelectionProjection(ProcessId: null, RunId: runId.Value, LaunchPlanId: null),
            new ProcessDefinitionCatalogQueryProjection(SearchText: null, SelectedDefinitionKey: null, ProcessDefinitionCatalogScopeKind.All, Take: 50),
            new ProcessTemplateCatalogQueryProjection(SearchText: null, ProcessTemplateCatalogCategoryKind.All, SelectedItemKey: null, ProcessTemplateCatalogPreviewTabKind.Overview, Take: 50),
            ForceRefresh: false,
            new ProcessRuntimeWorkspaceQueryProjection(ProcessRuntimeHistoryWindow.OneDay, EventPage: 0, EventPageSize: 25, runId.Value)));

        Assert.Contains("Current step:", shell.Runtime.AttentionSummary, StringComparison.Ordinal);
        Assert.Contains(stepId.Value.ToString("D"), shell.Runtime.AttentionSummary, StringComparison.Ordinal);
        Assert.DoesNotContain("no current operator action", shell.Runtime.AttentionSummary, StringComparison.OrdinalIgnoreCase);
    }

    private static async Task ProjectAsync(
        EfProcessProjectionStore store,
        ProcessStoredRuntimeEvent runtimeEvent,
        long latestKnownGlobalSequence)
    {
        var replay = new RecordingRuntimeEventReplayStore(runtimeEvent);
        var clock = new FixedProcessProjectionClock(Now);
        await using var runRecordDbContext = CreateDbContext();
        var projector = new ProcessRuntimeProjectionProjector(
            store,
            ProcessProjectionJsonCodec.Default,
            clock,
            new EfProcessRunRecordStore(runRecordDbContext));
        var worker = new ProcessProjectionReplayWorker(replay, store, projector, clock);
        await worker.ReplayAsync(new ProcessProjectionReplayRequest(
            ProcessRuntimeProjectionProjector.ProjectorName,
            new ProcessProjectionShardKey("root-alpha"),
            Take: 10,
            latestKnownGlobalSequence));
    }

    private static ProcessProjectionFreshness CreateProvenanceFreshness(
        long sourceSequence,
        long latestSequence)
        => new(
            Now.AddMinutes(-1),
            sourceSequence,
            new ProcessProjectionLag(
                latestSequence,
                sourceSequence,
                checked((int)(latestSequence - sourceSequence))));

    private static ProcessLiveProcessSnapshot CreateProvenanceLiveRun(
        ProcessRunId runId,
        ProcessProjectionFreshness freshness,
        IReadOnlyList<ProcessLiveRunEventProjection>? recentEvents = null)
        => new(
            runId,
            runId,
            ProcessProjectedRunStatus.Active,
            IsActive: true,
            Now.AddMinutes(-15),
            Now.AddMinutes(-1),
            freshness,
            recentEvents ?? [],
            Incidents: []);

    private static ProcessTimelineEventProjection CreateProvenanceTimelineEvent(
        ProcessRunId runId,
        long globalSequence,
        DateTimeOffset occurredAtUtc)
        => new(
            RuntimeEventId.New(),
            globalSequence,
            runId,
            runId,
            ProcessRuntimeEventTypes.StepRunning.Value,
            occurredAtUtc,
            ProcessProjectedSensitivity.Normal,
            "Runtime event.",
            RestrictedDiagnosticReference: null);

    private static ProcessPersistenceDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<ProcessPersistenceDbContext>()
            .UseInMemoryDatabase($"process-projections-{Guid.NewGuid():N}")
            .Options;
        return new ProcessPersistenceDbContext(options);
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(Directory.GetCurrentDirectory());
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "CanDoItAll.slnx")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("Could not find repository root.");
    }

    private static ProcessStoredRuntimeEvent StoredEvent(
        long globalSequence,
        ProcessRunId runId,
        ProcessEventType eventType,
        DateTimeOffset occurredAtUtc,
        ProcessEventSensitivity sensitivity = ProcessEventSensitivity.Normal,
        string payloadHash = "hash:event")
    {
        var envelope = new ProcessRuntimeEventEnvelope(
            RuntimeEventId.New(),
            runId,
            runId,
            new ProcessCorrelationId("corr-alpha"),
            null,
            new ProcessEventActor(ProcessEventActorKind.System, new ProcessActorId("system")),
            ProcessContractVersions.RuntimeEventEnvelopeV1,
            sensitivity,
            occurredAtUtc,
            eventType,
            payloadHash);
        return new ProcessStoredRuntimeEvent(globalSequence, globalSequence, envelope);
    }

    private static ProcessRuntimeStepAssignment CreateAssignment(
        ProcessRunId runId,
        ProcessInstancePlanId planId,
        ProcessStepInstanceId stepId,
        string stepKey,
        string executorDisplayName)
    {
        return new ProcessRuntimeStepAssignment(
            runId,
            planId,
            stepId,
            stepKey,
            "lead-engineer",
            "lead-engineer",
            "Lead engineer",
            ProcessLaunchExecutorKinds.Agent,
            Guid.NewGuid().ToString("D"),
            executorDisplayName,
            $"Execute {stepKey}.",
            "sha256:readiness",
            "Matched role and workspace tool readiness.",
            [],
            [],
            [ProcessOperationContractNames.ReadProjectStructure],
            ProcessOperationContractNames.ExternalProductTargetReadOnly,
            new Dictionary<string, string>(),
            BranchGate: null,
            Now.AddMinutes(-6));
    }

    private static ProcessRuntimeStepState CreateStepState(
        ProcessStepInstanceId stepId,
        DispatchClaimToken claimToken)
    {
        return new ProcessRuntimeStepState(
            stepId,
            ProcessStepDefinitionId.New(),
            ProcessRuntimeStepStatus.Running,
            IsExecutable: true,
            AttemptNumber: 1,
            DependencyStepIds: new HashSet<ProcessStepInstanceId>(),
            RequiredArtifactSlots: new HashSet<ArtifactSlotId>(),
            claimToken,
            CompletedResultKey: null);
    }

    private static DispatchClaimState CreateClaim(
        ProcessStepInstanceId stepId,
        DispatchClaimToken claimToken,
        DateTimeOffset createdAtUtc,
        DateTimeOffset expiresAtUtc)
    {
        return new DispatchClaimState(
            claimToken,
            stepId,
            new DispatcherOwnerId("unit-test-dispatcher"),
            DispatchClaimStatus.Claimed,
            AttemptNumber: 1,
            createdAtUtc,
            expiresAtUtc,
            RenewedAtUtc: null,
            ResultIdempotencyKey: null);
    }

    private static ProcessExecutionObservation CreateObservation(
        ProcessRunId runId,
        ProcessStepInstanceId stepId,
        string agentName,
        string state,
        DateTimeOffset updatedAtUtc,
        string avatarImageUrl = "",
        string resultSummary = "",
        IReadOnlyList<ProcessExecutionToolObservation>? recentTools = null,
        IReadOnlyList<ProcessExecutionArtifactObservation>? artifacts = null,
        string lastError = "")
    {
        var isTerminal = string.Equals(state, "Completed", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(state, "Failed", StringComparison.OrdinalIgnoreCase);
        var resolvedResultSummary = string.IsNullOrWhiteSpace(resultSummary)
            ? (isTerminal ? "Execution run response persisted." : string.Empty)
            : resultSummary;
        return new ProcessExecutionObservation(
            Guid.NewGuid(),
            runId,
            stepId,
            Guid.NewGuid(),
            agentName,
            "OpenAI default",
            "gpt-test",
            state,
            isTerminal ? "Succeeded" : string.Empty,
            updatedAtUtc.AddMinutes(-1),
            updatedAtUtc,
            updatedAtUtc.AddMinutes(-1),
            isTerminal ? updatedAtUtc : null,
            $"Input for {agentName}.",
            resolvedResultSummary,
            [
                new ProcessExecutionActivityObservation(
                    updatedAtUtc,
                    state,
                    "Execution",
                    $"{agentName} is {state}.")
            ],
            recentTools ?? [],
            artifacts ?? [],
            LastError: lastError)
        {
            AgentAvatarImageUrl = avatarImageUrl
        };
    }

    private sealed class RecordingRuntimeEventReplayStore(params ProcessStoredRuntimeEvent[] events) : IProcessRuntimeEventReplayStore
    {
        private readonly IReadOnlyList<ProcessStoredRuntimeEvent> events = events;

        public Task<IReadOnlyList<ProcessStoredRuntimeEvent>> ReadAfterGlobalSequenceAsync(
            long globalSequenceExclusive,
            int take,
            CancellationToken cancellationToken = default)
        {
            IReadOnlyList<ProcessStoredRuntimeEvent> result = events
                .Where(runtimeEvent => runtimeEvent.GlobalSequence > globalSequenceExclusive)
                .OrderBy(runtimeEvent => runtimeEvent.GlobalSequence)
                .Take(take)
                .ToArray();
            return Task.FromResult(result);
        }

        public Task<IReadOnlyList<ProcessStoredRuntimeEvent>> ReadByRootRunAsync(
            ProcessRunId rootRunId,
            long rootSequenceExclusive,
            int take,
            CancellationToken cancellationToken = default)
        {
            IReadOnlyList<ProcessStoredRuntimeEvent> result = events
                .Where(runtimeEvent =>
                    runtimeEvent.Envelope.RootRunId == rootRunId &&
                    runtimeEvent.RootSequence > rootSequenceExclusive)
                .OrderBy(runtimeEvent => runtimeEvent.RootSequence)
                .Take(take)
                .ToArray();
            return Task.FromResult(result);
        }
    }

    private sealed class InMemoryRuntimeStateStore(params ProcessRuntimeStateSnapshot[] states) : IProcessRuntimeStateStore
    {
        public Task<ProcessRuntimeStateSnapshot?> LoadAsync(
            ProcessRunId runId,
            CancellationToken cancellationToken = default)
            => Task.FromResult<ProcessRuntimeStateSnapshot?>(states.FirstOrDefault(state => state.RunId == runId));
    }

    private sealed class RecordingBatchRuntimeStateStore(
        params ProcessRuntimeStateSnapshot[] states) :
        IProcessRuntimeStateStore
    {
        public int LoadCallCount { get; private set; }

        public int LoadManyCallCount { get; private set; }

        public Task<ProcessRuntimeStateSnapshot?> LoadAsync(
            ProcessRunId runId,
            CancellationToken cancellationToken = default)
        {
            LoadCallCount++;
            return Task.FromResult<ProcessRuntimeStateSnapshot?>(
                states.FirstOrDefault(state => state.RunId == runId));
        }

        public Task<IReadOnlyList<ProcessRuntimeStateSnapshot>> LoadManyAsync(
            IReadOnlyList<ProcessRunId> runIds,
            CancellationToken cancellationToken = default)
        {
            LoadManyCallCount++;
            var requestedRunIds = runIds.ToHashSet();
            return Task.FromResult<IReadOnlyList<ProcessRuntimeStateSnapshot>>(
                states
                    .Where(state => requestedRunIds.Contains(state.RunId))
                    .ToArray());
        }
    }

    private sealed class InMemoryAssignmentStore(IReadOnlyList<ProcessRuntimeStepAssignment> assignments) : IProcessRuntimeStepAssignmentStore
    {
        public ValueTask SaveAsync(
            IReadOnlyList<ProcessRuntimeStepAssignment> assignments,
            CancellationToken cancellationToken = default)
            => ValueTask.CompletedTask;

        public ValueTask<IReadOnlyList<ProcessRuntimeStepAssignment>> LoadByRunAsync(
            ProcessRunId runId,
            CancellationToken cancellationToken = default)
            => ValueTask.FromResult(assignments.Where(assignment => assignment.RunId == runId).ToArray() as IReadOnlyList<ProcessRuntimeStepAssignment>);

        public ValueTask<IReadOnlyList<ProcessRuntimeStepAssignment>> FindByLaunchVariablesAsync(
            IReadOnlyDictionary<string, string> requiredVariables,
            CancellationToken cancellationToken = default)
        {
            IReadOnlyList<ProcessRuntimeStepAssignment> matches = assignments
                .Where(assignment => requiredVariables.All(required =>
                    assignment.LaunchVariables.TryGetValue(required.Key, out var value) &&
                    string.Equals(value, required.Value, StringComparison.Ordinal)))
                .ToArray();
            return ValueTask.FromResult(matches);
        }

        public ValueTask<ProcessRuntimeStepAssignment?> LoadAsync(
            ProcessRunId runId,
            ProcessStepInstanceId stepInstanceId,
            CancellationToken cancellationToken = default)
        {
            var assignment = assignments.FirstOrDefault(item => item.RunId == runId && item.StepInstanceId == stepInstanceId);
            return ValueTask.FromResult(assignment);
        }
    }

    private sealed class RecordingBatchAssignmentStore :
        IProcessRuntimeStepAssignmentStore
    {
        public int LoadByRunCallCount { get; private set; }

        public int LoadByRunsCallCount { get; private set; }

        public ValueTask SaveAsync(
            IReadOnlyList<ProcessRuntimeStepAssignment> assignments,
            CancellationToken cancellationToken = default)
            => ValueTask.CompletedTask;

        public ValueTask<IReadOnlyList<ProcessRuntimeStepAssignment>> LoadByRunAsync(
            ProcessRunId runId,
            CancellationToken cancellationToken = default)
        {
            LoadByRunCallCount++;
            return ValueTask.FromResult<
                IReadOnlyList<ProcessRuntimeStepAssignment>>([]);
        }

        public ValueTask<IReadOnlyList<ProcessRuntimeStepAssignment>> LoadByRunsAsync(
            IReadOnlyList<ProcessRunId> runIds,
            CancellationToken cancellationToken = default)
        {
            LoadByRunsCallCount++;
            return ValueTask.FromResult<
                IReadOnlyList<ProcessRuntimeStepAssignment>>([]);
        }

        public ValueTask<IReadOnlyList<ProcessRuntimeStepAssignment>> FindByLaunchVariablesAsync(
            IReadOnlyDictionary<string, string> requiredVariables,
            CancellationToken cancellationToken = default)
            => ValueTask.FromResult<
                IReadOnlyList<ProcessRuntimeStepAssignment>>([]);

        public ValueTask<ProcessRuntimeStepAssignment?> LoadAsync(
            ProcessRunId runId,
            ProcessStepInstanceId stepInstanceId,
            CancellationToken cancellationToken = default)
            => ValueTask.FromResult<ProcessRuntimeStepAssignment?>(null);
    }

    private sealed class InMemoryObservationReader(params ProcessExecutionObservation[] observations) : IProcessExecutionObservationReader
    {
        public int CallCount { get; private set; }

        public ValueTask<IReadOnlyList<ProcessExecutionObservation>> ListAsync(
            ProcessExecutionObservationQuery query,
            CancellationToken cancellationToken = default)
        {
            CallCount++;
            var runIds = query.RunIds.ToHashSet();
            IReadOnlyList<ProcessExecutionObservation> result = observations
                .Where(observation =>
                    runIds.Contains(observation.RunId) &&
                    observation.UpdatedAtUtc >= query.FromUtc &&
                    observation.UpdatedAtUtc <= query.ToUtc)
                .OrderByDescending(observation => observation.UpdatedAtUtc)
                .Take(query.TakePerRun * Math.Max(1, query.RunIds.Count))
                .ToArray();
            return ValueTask.FromResult(result);
        }
    }

    private sealed class CountingProjectionStore(IProcessProjectionStore inner) : IProcessProjectionStore
    {
        public int ReadSnapshotsCallCount { get; private set; }

        public int LoadSnapshotCallCount { get; private set; }

        public int LoadSnapshotsCallCount { get; private set; }

        public int ReadHistoryCallCount { get; private set; }

        public int? LastReadSnapshotsTake { get; private set; }

        public Task UpsertSnapshotAsync(
            ProcessProjectionSnapshot snapshot,
            CancellationToken cancellationToken = default)
            => inner.UpsertSnapshotAsync(snapshot, cancellationToken);

        public Task<ProcessProjectionSnapshot?> LoadSnapshotAsync(
            ProcessProjectorName projectorName,
            ProcessProjectionKey projectionKey,
            CancellationToken cancellationToken = default)
        {
            LoadSnapshotCallCount++;
            return inner.LoadSnapshotAsync(projectorName, projectionKey, cancellationToken);
        }

        public Task<IReadOnlyList<ProcessProjectionSnapshot>> LoadSnapshotsAsync(
            ProcessProjectorName projectorName,
            IReadOnlyList<ProcessProjectionKey> projectionKeys,
            CancellationToken cancellationToken = default)
        {
            LoadSnapshotsCallCount++;
            return inner.LoadSnapshotsAsync(projectorName, projectionKeys, cancellationToken);
        }

        public Task<bool> ContainsDefinitionRunAsync(ProcessDefinitionId definitionId, ProcessRunId runId, CancellationToken cancellationToken) =>
            inner.ContainsDefinitionRunAsync(definitionId, runId, cancellationToken);

        public Task<IReadOnlyList<ProcessProjectionSnapshot>> ReadSnapshotsAsync(
            ProcessProjectorName projectorName,
            ProcessProjectionKeyPrefix projectionKeyPrefix,
            int take,
            CancellationToken cancellationToken = default, ProcessProjectionProjectBinding? projectBinding = null, ProcessDefinitionId? definitionId = null)
        {
            ReadSnapshotsCallCount++;
            LastReadSnapshotsTake = take;
            return inner.ReadSnapshotsAsync(projectorName, projectionKeyPrefix, take, cancellationToken, projectBinding, definitionId);
        }

        public Task AppendHistoryAsync(
            ProcessProjectionHistoryRecord history,
            CancellationToken cancellationToken = default)
            => inner.AppendHistoryAsync(history, cancellationToken);

        public Task<IReadOnlyList<ProcessProjectionHistoryRecord>> ReadHistoryAsync(
            ProcessProjectionHistoryQuery query,
            CancellationToken cancellationToken = default)
        {
            ReadHistoryCallCount++;
            return inner.ReadHistoryAsync(query, cancellationToken);
        }

        public Task SaveOffsetAsync(
            ProcessProjectorOffset offset,
            CancellationToken cancellationToken = default)
            => inner.SaveOffsetAsync(offset, cancellationToken);

        public Task<ProcessProjectorOffset?> LoadOffsetAsync(
            ProcessProjectorName projectorName,
            ProcessProjectionShardKey shardKey,
            CancellationToken cancellationToken = default)
            => inner.LoadOffsetAsync(projectorName, shardKey, cancellationToken);

        public Task WriteDeadLetterAsync(
            ProcessProjectionDeadLetter deadLetter,
            CancellationToken cancellationToken = default)
            => inner.WriteDeadLetterAsync(deadLetter, cancellationToken);

        public Task<IReadOnlyList<ProcessProjectionDeadLetter>> ReadDeadLettersAsync(
            ProcessProjectorName projectorName,
            ProcessProjectionShardKey shardKey,
            int take,
            CancellationToken cancellationToken = default)
            => inner.ReadDeadLettersAsync(projectorName, shardKey, take, cancellationToken);
    }

    private sealed class ProvenanceProjectionStore : IProcessProjectionStore
    {
        private readonly ProcessProjectionSnapshot? liveSnapshot;
        private readonly ProcessProjectionSnapshot? detailSnapshot;
        private readonly IReadOnlyList<ProcessProjectionHistoryRecord> historyPage;
        private readonly IReadOnlyList<ProcessProjectionHistoryRecord> metricHistory;

        public int ReadSnapshotsCallCount { get; private set; }

        public int LoadSnapshotCallCount { get; private set; }

        public int LoadSnapshotsCallCount { get; private set; }

        public int ReadHistoryCallCount { get; private set; }

        public ProvenanceProjectionStore(
            ProcessLiveProcessSnapshot? liveRun = null,
            ProcessRunDetailProjection? detail = null,
            IReadOnlyList<ProcessTimelineEventProjection>? historyPage = null,
            IReadOnlyList<ProcessTimelineEventProjection>? metricHistory = null)
        {
            var codec = ProcessProjectionJsonCodec.Default;
            liveSnapshot = liveRun is null
                ? null
                : codec.CreateSnapshot(
                    ProcessRuntimeProjectionProjector.ProjectorName,
                    ProcessRuntimeProjectionKeys.Live(liveRun.RunId),
                    liveRun,
                    liveRun.Freshness.ObservedAtUtc);
            detailSnapshot = detail is null
                ? null
                : codec.CreateSnapshot(
                    ProcessRuntimeProjectionProjector.ProjectorName,
                    ProcessRuntimeProjectionKeys.RunDetail(detail.RunId),
                    detail,
                    detail.Freshness.ObservedAtUtc);
            this.historyPage = CreateHistoryRecords(historyPage ?? []);
            this.metricHistory = CreateHistoryRecords(metricHistory ?? []);
        }

        public Task UpsertSnapshotAsync(
            ProcessProjectionSnapshot snapshot,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<ProcessProjectionSnapshot?> LoadSnapshotAsync(
            ProcessProjectorName projectorName,
            ProcessProjectionKey projectionKey,
            CancellationToken cancellationToken = default)
        {
            LoadSnapshotCallCount++;
            return Task.FromResult(
                detailSnapshot?.ProjectionKey == projectionKey
                    ? detailSnapshot
                    : null);
        }

        public Task<IReadOnlyList<ProcessProjectionSnapshot>> LoadSnapshotsAsync(
            ProcessProjectorName projectorName,
            IReadOnlyList<ProcessProjectionKey> projectionKeys,
            CancellationToken cancellationToken = default)
        {
            LoadSnapshotsCallCount++;
            return Task.FromResult<IReadOnlyList<ProcessProjectionSnapshot>>([]);
        }

        public Task<bool> ContainsDefinitionRunAsync(ProcessDefinitionId definitionId, ProcessRunId runId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<ProcessProjectionSnapshot>> ReadSnapshotsAsync(
            ProcessProjectorName projectorName,
            ProcessProjectionKeyPrefix projectionKeyPrefix,
            int take,
            CancellationToken cancellationToken = default, ProcessProjectionProjectBinding? projectBinding = null, ProcessDefinitionId? definitionId = null)
        {
            ReadSnapshotsCallCount++;
            return Task.FromResult<IReadOnlyList<ProcessProjectionSnapshot>>(
                liveSnapshot is null ? [] : [liveSnapshot]);
        }

        public Task AppendHistoryAsync(
            ProcessProjectionHistoryRecord history,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyList<ProcessProjectionHistoryRecord>> ReadHistoryAsync(
            ProcessProjectionHistoryQuery query,
            CancellationToken cancellationToken = default)
        {
            ReadHistoryCallCount++;
            return Task.FromResult(
                query.Take == 10_000
                    ? metricHistory
                    : historyPage);
        }

        public Task SaveOffsetAsync(
            ProcessProjectorOffset offset,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<ProcessProjectorOffset?> LoadOffsetAsync(
            ProcessProjectorName projectorName,
            ProcessProjectionShardKey shardKey,
            CancellationToken cancellationToken = default)
            => Task.FromResult<ProcessProjectorOffset?>(null);

        public Task WriteDeadLetterAsync(
            ProcessProjectionDeadLetter deadLetter,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyList<ProcessProjectionDeadLetter>> ReadDeadLettersAsync(
            ProcessProjectorName projectorName,
            ProcessProjectionShardKey shardKey,
            int take,
            CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<ProcessProjectionDeadLetter>>([]);

        private static IReadOnlyList<ProcessProjectionHistoryRecord> CreateHistoryRecords(
            IReadOnlyList<ProcessTimelineEventProjection> events)
            => events
                .Select(runtimeEvent =>
                {
                    var source = StoredEvent(
                        runtimeEvent.GlobalSequence,
                        runtimeEvent.RunId,
                        new ProcessEventType(runtimeEvent.EventType),
                        runtimeEvent.OccurredAtUtc);
                    return ProcessProjectionJsonCodec.Default.CreateHistoryRecord(
                        ProcessRuntimeProjectionProjector.ProjectorName,
                        ProcessRuntimeProjectionKeys.Timeline(runtimeEvent.GlobalSequence),
                        source,
                        runtimeEvent);
                })
                .ToArray();
    }

    private sealed class ThrowingRuntimeStateStore : IProcessRuntimeStateStore
    {
        public Task<ProcessRuntimeStateSnapshot?> LoadAsync(
            ProcessRunId runId,
            CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("List-only runtime workspace must not load runtime state.");
    }

    private sealed class ThrowingAssignmentStore : IProcessRuntimeStepAssignmentStore
    {
        public ValueTask SaveAsync(
            IReadOnlyList<ProcessRuntimeStepAssignment> assignments,
            CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("List-only runtime workspace must not save assignments.");

        public ValueTask<IReadOnlyList<ProcessRuntimeStepAssignment>> LoadByRunAsync(
            ProcessRunId runId,
            CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("List-only runtime workspace must not load assignments.");

        public ValueTask<IReadOnlyList<ProcessRuntimeStepAssignment>> FindByLaunchVariablesAsync(
            IReadOnlyDictionary<string, string> requiredVariables,
            CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("List-only runtime workspace must not search assignments.");

        public ValueTask<ProcessRuntimeStepAssignment?> LoadAsync(
            ProcessRunId runId,
            ProcessStepInstanceId stepInstanceId,
            CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("List-only runtime workspace must not load assignments.");
    }

    private sealed class ThrowingObservationReader : IProcessExecutionObservationReader
    {
        public ValueTask<IReadOnlyList<ProcessExecutionObservation>> ListAsync(
            ProcessExecutionObservationQuery query,
            CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("List-only runtime workspace must not read active-agent observations.");
    }

    private sealed class InMemoryUsageTelemetryReader(params ProcessRuntimeUsageObservation[] observations) : IProcessRuntimeUsageTelemetryReader
    {
        public int CallCount { get; private set; }

        public ProcessRuntimeUsageTelemetryQuery? LastQuery { get; private set; }

        public ValueTask<IReadOnlyList<ProcessRuntimeUsageObservation>> ListAsync(
            ProcessRuntimeUsageTelemetryQuery query,
            CancellationToken cancellationToken = default)
        {
            CallCount++;
            LastQuery = query;
            var runIds = query.RunIds.ToHashSet();
            IReadOnlyList<ProcessRuntimeUsageObservation> result = observations
                .Where(observation =>
                    runIds.Contains(observation.RunId) &&
                    observation.CreatedAtUtc >= query.FromUtc &&
                    observation.CreatedAtUtc <= query.ToUtc)
                .OrderBy(observation => observation.CreatedAtUtc)
                .Take(query.TakePerRun * Math.Max(1, query.RunIds.Count))
                .ToArray();
            return ValueTask.FromResult(result);
        }
    }

    private sealed class ThrowingRuntimeProjector(ProcessProjectorName projectorName) : IProcessRuntimeProjector
    {
        public ProcessProjectorName ProjectorName { get; } = projectorName;

        public Task ProjectAsync(
            ProcessStoredRuntimeEvent runtimeEvent,
            ProcessProjectionExecutionContext context,
            CancellationToken cancellationToken = default)
        {
            throw new InvalidOperationException($"Cannot project event {runtimeEvent.Envelope.EventId}.");
        }
    }

    private sealed class FixedProcessProjectionClock(DateTimeOffset utcNow) : IProcessProjectionClock
    {
        public DateTimeOffset GetUtcNow() => utcNow;
    }
}
