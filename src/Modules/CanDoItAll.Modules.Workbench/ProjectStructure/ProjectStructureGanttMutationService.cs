using CanDoItAll.Components.Gantt;
using CanDoItAll.Infrastructure.Persistence;
using CanDoItAll.Modules.Projects;
using CanDoItAll.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace CanDoItAll.Modules.Workbench;

public sealed partial class ProjectStructureGanttMutationService(
    IDbContextFactory<WorkbenchDbContext> dbContextFactory,
    ProjectRecordQueryService projects,
    CoordinatedDatabaseTransaction transactions,
    ProjectStructureMutationScopeFactory mutationScopes,
    IClock clock,
    ILogger<ProjectStructureGanttMutationService> logger)
{
    private const string TaskSubtype = "task";
    private const int MaximumTitleLength = 200;

    public async Task<ProjectStructureGanttMutationResult> ApplyTitleAsync(
        Guid projectId,
        GanttTaskTitleChangeRequest request,
        CancellationToken cancellationToken = default,
        ProjectStructureAgentContext? mutationOwner = null,
        Func<CancellationToken, ValueTask>? authorizeCommit = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        var result = await ExecuteAsync(
            projectId,
            (context, state, now, _) =>
            {
                var task = RequireEditableTask(state, request.TaskId);
                if (!string.Equals(task.Title, request.CurrentTitle, StringComparison.Ordinal))
                {
                    throw StaleTask(request.TaskId, "title");
                }

                if (request.ProposedTitle.Length > MaximumTitleLength)
                {
                    throw new ProjectStructureGanttMutationException(
                        ProjectStructureGanttMutationErrorCode.InvalidTitle,
                        $"Task '{Mask(request.TaskId)}' title exceeds {MaximumTitleLength} characters.");
                }

                task.Title = request.ProposedTitle;
                task.UpdatedAtUtc = now;
                return Task.FromResult(Result([request.TaskId]));
            },
            cancellationToken, mutationOwner, authorizeCommit);

        logger.LogInformation(
            "Applied Gantt title mutation for project {ProjectId} and task {TaskId}.",
            Mask(projectId),
            Mask(request.TaskId));
        return result;
    }

    public async Task<ProjectStructureGanttMutationResult> ApplyScheduleAsync(
        Guid projectId,
        ProjectStructureGanttScheduleMutationRequest request,
        CancellationToken cancellationToken = default,
        ProjectStructureAgentContext? mutationOwner = null,
        Func<CancellationToken, ValueTask>? authorizeCommit = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        var scheduleChange = request.ScheduleChange;
        var result = await ExecuteAsync(
            projectId,
            (_, state, now, _) => Task.FromResult(ApplyScheduleChanges(
                state,
                scheduleChange,
                request.ExpectedTaskSchedules,
                now)),
            cancellationToken, mutationOwner, authorizeCommit);

        logger.LogInformation(
            "Applied Gantt schedule mutation for project {ProjectId}, task {TaskId}, and {AffectedCount} affected tasks.",
            Mask(projectId),
            Mask(scheduleChange.TaskId),
            result.AffectedTaskIds.Count);
        return result;
    }

    internal async Task<ProjectStructureGanttMutationResult> ApplyTaskDetailsAsync(
        Guid projectId,
        ProjectStructureTaskDetailsMutationRequest request,
        CancellationToken cancellationToken = default,
        Func<CancellationToken, ValueTask>? authorizeCommit = null,
        Guid? expectedTaskOccurrence = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        var expected = ProjectAssignmentAdmission.Require(projectId, request.ExpectedProjectAdmission);
        if (request.MutationOwner?.ExpectedProjectAdmission != expected) {
            throw new InvalidOperationException("Task details require the captured native mutation context.");
        }
        var proposedTitle = request.ProposedTitle.Trim();
        if (proposedTitle.Length == 0 || proposedTitle.Length > MaximumTitleLength)
        {
            throw new ProjectStructureGanttMutationException(
                ProjectStructureGanttMutationErrorCode.InvalidTitle,
                $"Task title must contain between 1 and {MaximumTitleLength} characters.");
        }

        if ((request.CurrentProgressPercent != ProjectProgressPolicy.UntrackedPercent &&
             !ProjectProgressPolicy.IsTrackedPercent(request.CurrentProgressPercent)) ||
            (!(request.CurrentProgressPercent == ProjectProgressPolicy.UntrackedPercent &&
               request.ProposedProgressPercent == ProjectProgressPolicy.UntrackedPercent) &&
             !ProjectProgressPolicy.IsTrackedPercent(request.ProposedProgressPercent)))
        {
            throw new ProjectStructureGanttMutationException(
                ProjectStructureGanttMutationErrorCode.InvalidTask,
                "Current task progress must be untracked (-1) or between 0 and 100 percent; proposed progress must be between 0 and 100 percent.");
        }

        var currentEstimate = ProjectTaskEstimatePolicy.ValidateAndNormalize(request.CurrentEstimate);
        var proposedEstimate = ProjectTaskEstimatePolicy.ValidateAndNormalize(request.ProposedEstimate);
        var result = await ExecuteAsync(
            projectId,
            (_, state, now, _) =>
            {
                var task = RequireEditableTask(state, request.TaskId);
                if (expectedTaskOccurrence.HasValue && task.Id != expectedTaskOccurrence.Value) {
                    throw StaleTask(request.TaskId, "occurrence");
                }
                if (!string.Equals(task.Title, request.CurrentTitle, StringComparison.Ordinal))
                {
                    throw StaleTask(request.TaskId, "title");
                }

                if (task.ProgressPercent != request.CurrentProgressPercent)
                {
                    throw StaleTask(request.TaskId, "progress");
                }

                var metadata = ProjectObjectMetadataSerializer.Parse(task.MetadataJson);
                var persistedEstimate = ReadEstimate(metadata.WorkItem);
                if (persistedEstimate != currentEstimate)
                {
                    throw StaleTask(request.TaskId, "estimate");
                }

                var persistedExecution = ReadExecution(metadata.WorkItem);
                if (persistedExecution != request.CurrentExecution)
                {
                    throw StaleTask(request.TaskId, "execution state");
                }

                var persistedCostBasis = metadata.WorkItem?.ExpectedCostBasis;
                if (persistedCostBasis != request.CurrentCostBasis)
                {
                    throw StaleTask(request.TaskId, "expected-cost basis");
                }

                var persistedDirectAssignmentRevision =
                    metadata.WorkItem?.DirectAssignmentRevision ?? 0;
                if (persistedDirectAssignmentRevision !=
                    request.CurrentDirectAssignmentRevision)
                {
                    throw StaleTask(request.TaskId, "direct assignments");
                }

                var affectedTaskIds = new HashSet<GanttTaskId> { request.TaskId };
                if (request.InitialSchedule is { } initial) {
                    if (request.ScheduleChange is not null) {
                        throw new ProjectStructureGanttMutationException(ProjectStructureGanttMutationErrorCode.InvalidSchedule,
                            "Send initialSchedule or scheduleChange, never both.");
                    }
                    ApplyInitialSchedule(state, task, request.TaskId, initial, now);
                }
                if (request.ScheduleChange is not null)
                {
                    if (request.ScheduleChange.TaskId != request.TaskId)
                    {
                        throw new ProjectStructureGanttMutationException(
                            ProjectStructureGanttMutationErrorCode.InvalidSchedule,
                            "The schedule change does not belong to the edited task.");
                    }

                    var scheduleResult = ApplyScheduleChanges(
                        state,
                        request.ScheduleChange,
                        expectedTaskSchedules: null,
                        now);
                    affectedTaskIds.UnionWith(scheduleResult.AffectedTaskIds);
                }

                metadata.WorkItem ??= new ProjectWorkItemMetadata
                {
                    WorkItemKind = ProjectWorkItemKind.Task
                };
                WriteEstimate(metadata.WorkItem, proposedEstimate);
                ProjectTaskExecutionStatePolicy.ValidateTransition(
                    request.CurrentExecution.State,
                    request.ProposedExecution.State);
                ProjectTaskExecutionStatePolicy.Validate(
                    request.ProposedExecution.State,
                    request.ProposedExecution.ActualStartedAtUtc,
                    request.ProposedExecution.ActualEndedAtUtc);
                WriteExecution(metadata.WorkItem, request.ProposedExecution);

                if (request.CostBasisChanged)
                {
                    ProjectTaskExpectedCostBasisPolicy.Validate(request.ProposedCostBasis);
                    metadata.WorkItem.ExpectedCostBasis = request.ProposedCostBasis;
                }

                ProjectObjectMetadataSerializer.Validate(task.ObjectType, task.ObjectSubtype, metadata);

                task.Title = proposedTitle;
                task.ProgressPercent = request.ProposedProgressPercent;
                task.ProgressMode = request.ProposedProgressPercent switch {
                    ProjectProgressPolicy.UntrackedPercent => string.Empty,
                    100 => "complete",
                    _ => "progress"
                };
                task.MetadataJson = ProjectObjectMetadataSerializer.SerializePreservingUnknownProperties(task.MetadataJson, metadata);
                task.UpdatedAtUtc = now;
                return Task.FromResult(Result(affectedTaskIds));
            },
            cancellationToken, request.MutationOwner, authorizeCommit);

        logger.LogInformation(
            "Applied Gantt task detail mutation for project {ProjectId}, task {TaskId}, and {AffectedCount} affected tasks.",
            Mask(projectId),
            Mask(request.TaskId),
            result.AffectedTaskIds.Count);
        return result;
    }

    public async Task<ProjectStructureGanttMutationResult> ApplyDependencyAsync(
        Guid projectId,
        GanttDependencyMutationRequest request,
        CancellationToken cancellationToken = default,
        ProjectStructureAgentContext? mutationOwner = null,
        Func<CancellationToken, ValueTask>? authorizeCommit = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        var result = await ExecuteAsync(
            projectId,
            (context, state, now, token) => request.Mutation switch
            {
                GanttDependencyMutationKind.Add => AddDependencyAsync(context, state, request, now, token),
                GanttDependencyMutationKind.Remove => Task.FromResult(RemoveDependency(context, state, request, now)),
                GanttDependencyMutationKind.Reconnect => Task.FromResult(ReconnectDependency(state, request, now)),
                _ => throw new ArgumentOutOfRangeException(nameof(request), request.Mutation, "The dependency mutation is not supported.")
            },
            cancellationToken, mutationOwner, authorizeCommit);

        logger.LogInformation(
            "Applied Gantt dependency mutation {Mutation} for project {ProjectId}; added {AddedCount}, removed {RemovedCount}, affected {AffectedCount}.",
            request.Mutation,
            Mask(projectId),
            result.AddedDependencyCount,
            result.RemovedDependencyCount,
            result.AffectedTaskIds.Count);
        return result;
    }

    public async Task<ProjectStructureGanttMutationResult> ApplyInsertionAsync(
        Guid projectId,
        GanttTaskInsertionRequest request,
        CancellationToken cancellationToken = default,
        ProjectStructureAgentContext? mutationOwner = null,
        Func<CancellationToken, ValueTask>? authorizeCommit = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        var result = await ExecuteAsync(
            projectId,
            (context, state, now, token) => InsertTaskAsync(context, state, request, now, token),
            cancellationToken, mutationOwner, authorizeCommit);

        logger.LogInformation(
            "Applied Gantt insertion for project {ProjectId}, task {TaskId}, and {AffectedCount} affected tasks.",
            Mask(projectId),
            Mask(request.InsertedTask.Id),
            result.AffectedTaskIds.Count);
        return result;
    }

    private async Task<ProjectStructureGanttMutationResult> ExecuteAsync(
        Guid projectId,
        Func<WorkbenchDbContext, MutationState, DateTimeOffset, CancellationToken, Task<ProjectStructureGanttMutationResult>> mutation,
        CancellationToken cancellationToken,
        ProjectStructureAgentContext? mutationOwner = null,
        Func<CancellationToken, ValueTask>? authorizeCommit = null)
    {
        if (projectId == Guid.Empty)
        {
            throw new ArgumentException("A project identifier is required.", nameof(projectId));
        }

        try
        {
            await using var context = await dbContextFactory.CreateDbContextAsync(cancellationToken);
            await ProjectWorkbenchSchemaInitializer.EnsureAsync(context, cancellationToken);
            var expected = ProjectAssignmentAdmission.Require(projectId, mutationOwner?.ExpectedProjectAdmission);
            await using var scope = await mutationScopes.BeginAsync(context,
                ProjectMutationScopeKeys.ForProject(projectId), cancellationToken, [expected], mutationOwner?.ProcessMutationAdmission,
                mutationOwner?.AgentMutationAdmission);
            if (authorizeCommit is not null) {
                await authorizeCommit(cancellationToken);
            }
            var state = await LoadStateAsync(context, projectId, cancellationToken);
            var result = await mutation(context, state, clock.GetUtcNow(), cancellationToken);
            await context.SaveChangesAsync(cancellationToken);
            await scope.CommitAsync(cancellationToken, authorizeCommit);
            return result;
        }
        catch (ProjectStructureGanttMutationException exception)
        {
            logger.LogWarning(
                "Rejected Gantt mutation for project {ProjectId} with error {ErrorCode}.",
                Mask(projectId),
                exception.Code);
            throw;
        }
    }

    private async Task<MutationState> LoadStateAsync(
        WorkbenchDbContext context,
        Guid projectId,
        CancellationToken cancellationToken)
    {
        using var coordination = transactions.Enter(context);
        if (await projects.GetForMutationAsync(projectId, cancellationToken) is null)
        {
            throw new ProjectStructureGanttMutationException(
                ProjectStructureGanttMutationErrorCode.ProjectNotFound,
                $"Project '{Mask(projectId)}' does not exist.");
        }

        return await ReadRowsAsync(context, projectId, cancellationToken);
    }

    private static async Task<MutationState> ReadRowsAsync(WorkbenchDbContext context, Guid projectId, CancellationToken cancellationToken) {
        var objects = await context.Set<ProjectObjectRecord>()
            .Where(record => record.ProjectId == projectId)
            .ToListAsync(cancellationToken);
        var allObjects = objects.ToDictionary(static record => record.NodeKey, StringComparer.Ordinal);
        var tasks = objects
            .Where(IsCanonicalTask)
            .ToDictionary(static record => record.NodeKey, StringComparer.Ordinal);
        var links = await context.Set<ProjectObjectLinkRecord>()
            .Where(link => link.ProjectId == projectId && link.LinkKind == ProjectObjectLinkKind.DependsOn)
            .ToListAsync(cancellationToken);
        var dependencies = links
            .Where(link => tasks.ContainsKey(link.SourceNodeKey) && tasks.ContainsKey(link.TargetNodeKey))
            .Select(static link => new DependencyEdge(
                link,
                link.TargetNodeKey,
                link.SourceNodeKey))
            .ToList();
        return new MutationState(projectId, allObjects, tasks, dependencies);
    }

    private static async Task<ProjectStructureGanttMutationResult> AddDependencyAsync(
        WorkbenchDbContext context,
        MutationState state,
        GanttDependencyMutationRequest request,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        ValidateGraphAndSchedule(state);
        var dependency = request.ProposedDependency
            ?? throw new ProjectStructureGanttMutationException(
                ProjectStructureGanttMutationErrorCode.InvalidDependency,
                "An added dependency requires proposed endpoints.");
        RequireEditableTask(state, dependency.PredecessorId);
        RequireEditableTask(state, dependency.SuccessorId);
        RejectDuplicateDependency(state.Dependencies, dependency.PredecessorId.Value, dependency.SuccessorId.Value);

        var recordId = ProjectStructureGanttMutationConventions.RequireNewDependencyRecordId(dependency.Id);
        if (await context.Set<ProjectObjectLinkRecord>().AnyAsync(link => link.Id == recordId, cancellationToken))
        {
            throw new ProjectStructureGanttMutationException(
                ProjectStructureGanttMutationErrorCode.DuplicateDependency,
                $"Dependency identifier '{ProjectStructureGanttMutationConventions.Mask(dependency.Id.Value)}' already exists.");
        }

        var record = NewDependencyRecord(
            recordId,
            state.ProjectId,
            dependency.PredecessorId.Value,
            dependency.SuccessorId.Value,
            now);
        var finalDependencies = state.Dependencies
            .Append(new DependencyEdge(record, dependency.PredecessorId.Value, dependency.SuccessorId.Value))
            .ToList();
        ValidateGraph(state.TaskIds, finalDependencies);
        var shifted = ShiftConstrainedSuccessors(state, finalDependencies, now);
        ValidateScheduleConstraints(BuildSchedule(state.TasksByNodeKey.Values), finalDependencies);
        await context.Set<ProjectObjectLinkRecord>().AddAsync(record, cancellationToken);

        var touched = shifted
            .Append(dependency.PredecessorId.Value)
            .Append(dependency.SuccessorId.Value)
            .ToHashSet(StringComparer.Ordinal);
        TouchTasks(state, touched, now);
        return Result(touched.Select(static taskId => new GanttTaskId(taskId)), addedDependencyCount: 1);
    }

    private static ProjectStructureGanttMutationResult RemoveDependency(
        WorkbenchDbContext context,
        MutationState state,
        GanttDependencyMutationRequest request,
        DateTimeOffset now)
    {
        ValidateGraphAndSchedule(state);
        var previous = request.PreviousDependency
            ?? throw new ProjectStructureGanttMutationException(
                ProjectStructureGanttMutationErrorCode.InvalidDependency,
                "A removed dependency requires previous endpoints.");
        var existing = RequirePersistedDependency(state, previous);
        RejectSystemManaged(existing);
        context.Set<ProjectObjectLinkRecord>().Remove(existing.Record);
        var touched = new HashSet<string>(StringComparer.Ordinal)
        {
            existing.PredecessorId,
            existing.SuccessorId
        };
        TouchTasks(state, touched, now);
        return Result(touched.Select(static taskId => new GanttTaskId(taskId)), removedDependencyCount: 1);
    }

    private static ProjectStructureGanttMutationResult ReconnectDependency(
        MutationState state,
        GanttDependencyMutationRequest request,
        DateTimeOffset now)
    {
        ValidateGraphAndSchedule(state);
        var previous = request.PreviousDependency
            ?? throw new ProjectStructureGanttMutationException(
                ProjectStructureGanttMutationErrorCode.InvalidDependency,
                "A reconnected dependency requires previous endpoints.");
        var proposed = request.ProposedDependency
            ?? throw new ProjectStructureGanttMutationException(
                ProjectStructureGanttMutationErrorCode.InvalidDependency,
                "A reconnected dependency requires proposed endpoints.");
        var existing = RequirePersistedDependency(state, previous);
        RejectSystemManaged(existing);
        RequireEditableTask(state, proposed.PredecessorId);
        RequireEditableTask(state, proposed.SuccessorId);
        RejectDuplicateDependency(
            state.Dependencies.Where(edge => edge.Record.Id != existing.Record.Id),
            proposed.PredecessorId.Value,
            proposed.SuccessorId.Value);

        var finalDependencies = state.Dependencies
            .Select(edge => edge.Record.Id == existing.Record.Id
                ? edge with
                {
                    PredecessorId = proposed.PredecessorId.Value,
                    SuccessorId = proposed.SuccessorId.Value
                }
                : edge)
            .ToList();
        ValidateGraph(state.TaskIds, finalDependencies);
        existing.Record.TargetNodeKey = proposed.PredecessorId.Value;
        existing.Record.SourceNodeKey = proposed.SuccessorId.Value;
        var shifted = ShiftConstrainedSuccessors(state, finalDependencies, now);
        ValidateScheduleConstraints(BuildSchedule(state.TasksByNodeKey.Values), finalDependencies);

        var touched = shifted
            .Append(previous.PredecessorId.Value)
            .Append(previous.SuccessorId.Value)
            .Append(proposed.PredecessorId.Value)
            .Append(proposed.SuccessorId.Value)
            .ToHashSet(StringComparer.Ordinal);
        TouchTasks(state, touched, now);
        return Result(touched.Select(static taskId => new GanttTaskId(taskId)));
    }

    private static async Task<ProjectStructureGanttMutationResult> InsertTaskAsync(
        WorkbenchDbContext context,
        MutationState state,
        GanttTaskInsertionRequest request,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        ValidateGraphAndSchedule(state);
        ProjectStructureGanttMutationConventions.ValidateNewTaskNodeKey(request.InsertedTask.Id);
        ValidateInsertedTask(request);
        if (state.AllObjectsByNodeKey.ContainsKey(request.InsertedTask.Id.Value))
        {
            throw new ProjectStructureGanttMutationException(
                ProjectStructureGanttMutationErrorCode.InvalidInsertion,
                $"Task '{Mask(request.InsertedTask.Id)}' already exists in the project.");
        }

        var predecessor = RequireEditableTask(state, request.PredecessorId);
        var successor = RequireEditableTask(state, request.SuccessorId);
        var dependencyPlan = ValidateInsertionDependencyPlan(state, request);
        var changes = RequireDistinctChanges(request.AffectedTasks);
        if (!changes.TryGetValue(request.InsertedTask.Id.Value, out var insertedChange) ||
            insertedChange.ProposedStart != request.InsertedTask.Start ||
            insertedChange.ProposedEnd != request.InsertedTask.End)
        {
            throw new ProjectStructureGanttMutationException(
                ProjectStructureGanttMutationErrorCode.InvalidInsertion,
                "Insertion affected dates must contain the inserted task's proposed interval.");
        }

        var newDependencyIds = dependencyPlan.AddedDependencies
            .Select(dependency => ProjectStructureGanttMutationConventions.RequireNewDependencyRecordId(dependency.Id))
            .ToArray();
        if (newDependencyIds.Distinct().Count() != newDependencyIds.Length ||
            await context.Set<ProjectObjectLinkRecord>().AnyAsync(link => newDependencyIds.Contains(link.Id), cancellationToken))
        {
            throw new ProjectStructureGanttMutationException(
                ProjectStructureGanttMutationErrorCode.DuplicateDependency,
                "Insertion dependency identifiers must be new and distinct.");
        }

        var insertedRecord = CreateInsertedTask(state.ProjectId, request.InsertedTask, predecessor, successor, now);
        var finalTaskIds = state.TaskIds.Append(insertedRecord.NodeKey).ToHashSet(StringComparer.Ordinal);
        var newRecords = dependencyPlan.AddedDependencies
            .Zip(newDependencyIds)
            .Select(pair => NewDependencyRecord(
                pair.Second,
                state.ProjectId,
                pair.First.PredecessorId.Value,
                pair.First.SuccessorId.Value,
                now))
            .ToArray();
        var finalDependencies = state.Dependencies
            .Where(edge => edge.Record.Id != dependencyPlan.Bridge.Record.Id)
            .Concat(newRecords.Select(static record => new DependencyEdge(
                record,
                record.TargetNodeKey,
                record.SourceNodeKey)))
            .ToList();
        ValidateGraph(finalTaskIds, finalDependencies);

        var allowedAffectedTasks = ReachableTaskIds(finalDependencies, request.InsertedTask.Id.Value);
        allowedAffectedTasks.Add(request.InsertedTask.Id.Value);
        if (changes.Keys.Any(taskId => !allowedAffectedTasks.Contains(taskId)))
        {
            throw new ProjectStructureGanttMutationException(
                ProjectStructureGanttMutationErrorCode.InvalidInsertion,
                "Insertion can only update the inserted task and its dependent tasks.");
        }

        var schedule = BuildSchedule(state.TasksByNodeKey.Values);
        schedule[insertedRecord.NodeKey] = new TaskInterval(request.InsertedTask.Start, request.InsertedTask.End);
        foreach (var change in changes.Values.Where(change => change.TaskId != request.InsertedTask.Id))
        {
            var task = RequireEditableTask(state, change.TaskId);
            ValidateScheduledStaleState(task, change);
            schedule[task.NodeKey] = new TaskInterval(change.ProposedStart, change.ProposedEnd);
        }

        ValidateScheduleConstraints(schedule, finalDependencies);
        context.Set<ProjectObjectLinkRecord>().Remove(dependencyPlan.Bridge.Record);
        await context.Set<ProjectObjectRecord>().AddAsync(insertedRecord, cancellationToken);
        await context.Set<ProjectObjectLinkRecord>().AddRangeAsync(newRecords, cancellationToken);
        foreach (var change in changes.Values.Where(change => change.TaskId != request.InsertedTask.Id))
        {
            ApplyDates(state.TasksByNodeKey[change.TaskId.Value], change.ProposedStart, change.ProposedEnd, now);
        }

        var touched = changes.Keys
            .Append(predecessor.NodeKey)
            .Append(successor.NodeKey)
            .ToHashSet(StringComparer.Ordinal);
        TouchTasks(state, touched.Where(state.TasksByNodeKey.ContainsKey), now);
        return Result(
            touched.Select(static taskId => new GanttTaskId(taskId)),
            addedDependencyCount: 2,
            removedDependencyCount: 1);
    }

    private static InsertionDependencyPlan ValidateInsertionDependencyPlan(
        MutationState state,
        GanttTaskInsertionRequest request)
    {
        if (request.DependencyChanges.Count != 3 ||
            request.DependencyChanges.Count(change => change.Mutation == GanttDependencyMutationKind.Remove) != 1 ||
            request.DependencyChanges.Count(change => change.Mutation == GanttDependencyMutationKind.Add) != 2)
        {
            throw new ProjectStructureGanttMutationException(
                ProjectStructureGanttMutationErrorCode.InvalidInsertion,
                "Insertion must remove one bridge dependency and add exactly two replacement dependencies.");
        }

        var removal = request.DependencyChanges.Single(change => change.Mutation == GanttDependencyMutationKind.Remove);
        var removedDependency = removal.PreviousDependency!;
        if (removedDependency.PredecessorId != request.PredecessorId ||
            removedDependency.SuccessorId != request.SuccessorId)
        {
            throw new ProjectStructureGanttMutationException(
                ProjectStructureGanttMutationErrorCode.InvalidInsertion,
                "Insertion bridge endpoints do not match the requested predecessor and successor.");
        }

        var bridge = RequirePersistedDependency(state, removedDependency);
        RejectSystemManaged(bridge);
        var additions = request.DependencyChanges
            .Where(change => change.Mutation == GanttDependencyMutationKind.Add)
            .Select(change => change.ProposedDependency!)
            .ToArray();
        var hasPredecessorToInserted = additions.Any(dependency =>
            dependency.PredecessorId == request.PredecessorId &&
            dependency.SuccessorId == request.InsertedTask.Id);
        var hasInsertedToSuccessor = additions.Any(dependency =>
            dependency.PredecessorId == request.InsertedTask.Id &&
            dependency.SuccessorId == request.SuccessorId);
        if (!hasPredecessorToInserted || !hasInsertedToSuccessor)
        {
            throw new ProjectStructureGanttMutationException(
                ProjectStructureGanttMutationErrorCode.InvalidInsertion,
                "Insertion dependencies must connect predecessor to inserted task and inserted task to successor.");
        }

        return new InsertionDependencyPlan(bridge, additions);
    }

    private static void ValidateInsertedTask(GanttTaskInsertionRequest request)
    {
        if (request.InsertedTask.Title.Length > MaximumTitleLength)
        {
            throw new ProjectStructureGanttMutationException(
                ProjectStructureGanttMutationErrorCode.InvalidTitle,
                $"Inserted task title exceeds {MaximumTitleLength} characters.");
        }

        if (request.InsertedTask.Assignments.Count != 0)
        {
            throw new ProjectStructureGanttMutationException(
                ProjectStructureGanttMutationErrorCode.InvalidInsertion,
                "Task assignments require their authoritative project assignment services and cannot be inserted through the schedule mutation.");
        }
    }

    private static ProjectObjectRecord CreateInsertedTask(
        Guid projectId,
        GanttTask task,
        ProjectObjectRecord predecessor,
        ProjectObjectRecord successor,
        DateTimeOffset now)
    {
        return CreatePlannedTask(projectId, task, successor.ParentNodeKey,
            (predecessor.PositionX + successor.PositionX) / 2, (predecessor.PositionY + successor.PositionY) / 2, now);
    }

    private static ProjectObjectRecord CreatePlannedTask(Guid projectId, GanttTask task, string? parent, double x, double y, DateTimeOffset now) {
        var progress = ProjectNodeInitialProgress.FromPreset("progress", task.ProgressPercent ?? 0);
        return new ProjectObjectRecord
        {
            ProjectId = projectId,
            NodeKey = task.Id.Value,
            ObjectType = ProjectObjectType.WorkItem,
            ObjectSubtype = TaskSubtype,
            Title = task.Title,
            Subtitle = string.Empty,
            Status = "Draft",
            Notes = string.Empty,
            ProgressMode = progress.Mode,
            ProgressPercent = progress.Percent,
            MarkersJson = "[]",
            MetadataJson = ProjectObjectMetadataSerializer.Serialize(new ProjectObjectMetadataEnvelope
            {
                WorkItem = new ProjectWorkItemMetadata
                {
                    WorkItemKind = ProjectWorkItemKind.Task,
                    ExecutionState = ProjectTaskExecutionState.NotStarted,
                    Description = task.Title
                }
            }),
            ParentNodeKey = parent,
            PositionX = x,
            PositionY = y,
            StartUtc = task.Start,
            EndUtc = task.End,
            DurationSeconds = ProjectWorkbenchObjectModeling.CalculateDurationSeconds(task.Start, task.End),
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };
    }

    private static ProjectObjectLinkRecord NewDependencyRecord(
        Guid id,
        Guid projectId,
        string predecessorId,
        string successorId,
        DateTimeOffset now)
        => new()
        {
            Id = id,
            ProjectId = projectId,
            SourceNodeKey = successorId,
            TargetNodeKey = predecessorId,
            LinkKind = ProjectObjectLinkKind.DependsOn,
            IsSystemManaged = false,
            CreatedAtUtc = now
        };

    private static IReadOnlySet<string> ShiftConstrainedSuccessors(
        MutationState state,
        IReadOnlyList<DependencyEdge> dependencies,
        DateTimeOffset now)
    {
        var schedule = BuildSchedule(state.TasksByNodeKey.Values);
        var shifted = new HashSet<string>(StringComparer.Ordinal);
        foreach (var taskId in TopologicalOrder(state.TaskIds, dependencies))
        {
            if (!schedule.TryGetValue(taskId, out var interval))
            {
                continue;
            }

            var requiredStart = dependencies
                .Where(edge => edge.SuccessorId == taskId)
                .Select(edge => schedule.TryGetValue(edge.PredecessorId, out var predecessorInterval)
                    ? predecessorInterval.End
                    : (DateTimeOffset?)null)
                .Where(static value => value.HasValue)
                .Select(static value => value!.Value)
                .DefaultIfEmpty(interval.Start)
                .Max();
            if (requiredStart <= interval.Start)
            {
                continue;
            }

            var shiftedStart = requiredStart.ToOffset(interval.Start.Offset);
            var shiftedInterval = new TaskInterval(shiftedStart, shiftedStart + interval.Duration);
            schedule[taskId] = shiftedInterval;
            ApplyDates(state.TasksByNodeKey[taskId], shiftedInterval.Start, shiftedInterval.End, now);
            shifted.Add(taskId);
        }

        return shifted;
    }

    private static void ValidateGraphAndSchedule(MutationState state)
    {
        ValidateGraph(state.TaskIds, state.Dependencies);
        ValidateScheduleConstraints(BuildSchedule(state.TasksByNodeKey.Values), state.Dependencies);
    }

    private static void ValidateGraph(
        IReadOnlySet<string> taskIds,
        IReadOnlyList<DependencyEdge> dependencies)
    {
        var duplicate = dependencies
            .GroupBy(static edge => (edge.PredecessorId, edge.SuccessorId))
            .FirstOrDefault(static group => group.Count() > 1);
        if (duplicate is not null)
        {
            throw new ProjectStructureGanttMutationException(
                ProjectStructureGanttMutationErrorCode.DuplicateDependency,
                $"Project contains duplicate dependency '{ProjectStructureGanttMutationConventions.Mask(duplicate.Key.PredecessorId)}' to '{ProjectStructureGanttMutationConventions.Mask(duplicate.Key.SuccessorId)}'.");
        }

        if (dependencies.Any(edge =>
            edge.PredecessorId == edge.SuccessorId ||
            !taskIds.Contains(edge.PredecessorId) ||
            !taskIds.Contains(edge.SuccessorId)))
        {
            throw new ProjectStructureGanttMutationException(
                ProjectStructureGanttMutationErrorCode.InvalidDependency,
                "Project contains a dependency with invalid task endpoints.");
        }

        TopologicalOrder(taskIds, dependencies);
    }

    private static IReadOnlyList<string> TopologicalOrder(
        IReadOnlySet<string> taskIds,
        IReadOnlyList<DependencyEdge> dependencies)
    {
        var incoming = taskIds.ToDictionary(static id => id, static _ => 0, StringComparer.Ordinal);
        var successors = taskIds.ToDictionary(
            static id => id,
            static _ => new List<string>(),
            StringComparer.Ordinal);
        foreach (var dependency in dependencies)
        {
            incoming[dependency.SuccessorId]++;
            successors[dependency.PredecessorId].Add(dependency.SuccessorId);
        }

        var ready = new Queue<string>(incoming.Where(static pair => pair.Value == 0).Select(static pair => pair.Key));
        var ordered = new List<string>(taskIds.Count);
        while (ready.TryDequeue(out var taskId))
        {
            ordered.Add(taskId);
            foreach (var successorId in successors[taskId])
            {
                incoming[successorId]--;
                if (incoming[successorId] == 0)
                {
                    ready.Enqueue(successorId);
                }
            }
        }

        if (ordered.Count != taskIds.Count)
        {
            throw new ProjectStructureGanttMutationException(
                ProjectStructureGanttMutationErrorCode.CycleDetected,
                "The requested dependency change would create a task cycle.");
        }

        return ordered;
    }

    private static Dictionary<string, TaskInterval> BuildSchedule(IEnumerable<ProjectObjectRecord> tasks)
    {
        var schedule = new Dictionary<string, TaskInterval>(StringComparer.Ordinal);
        foreach (var task in tasks)
        {
            if (task.StartUtc is not { } start || task.EndUtc is not { } end)
            {
                if (!task.StartUtc.HasValue && !task.EndUtc.HasValue)
                {
                    continue;
                }

                throw new ProjectStructureGanttMutationException(
                    ProjectStructureGanttMutationErrorCode.InvalidSchedule,
                    $"Task '{ProjectStructureGanttMutationConventions.Mask(task.NodeKey)}' has an invalid persisted interval.");
            }

            if (end <= start)
            {
                throw new ProjectStructureGanttMutationException(
                    ProjectStructureGanttMutationErrorCode.InvalidSchedule,
                    $"Task '{ProjectStructureGanttMutationConventions.Mask(task.NodeKey)}' has an invalid persisted interval.");
            }

            schedule.Add(task.NodeKey, new TaskInterval(start, end));
        }

        return schedule;
    }

    private static void ValidateScheduleConstraints(
        IReadOnlyDictionary<string, TaskInterval> schedule,
        IReadOnlyList<DependencyEdge> dependencies)
    {
        var violation = dependencies.FirstOrDefault(edge =>
            schedule.TryGetValue(edge.PredecessorId, out var predecessor) &&
            schedule.TryGetValue(edge.SuccessorId, out var successor) &&
            successor.Start < predecessor.End);
        if (violation is not null)
        {
            throw new ProjectStructureGanttMutationException(
                ProjectStructureGanttMutationErrorCode.InvalidSchedule,
                $"Task '{ProjectStructureGanttMutationConventions.Mask(violation.SuccessorId)}' starts before predecessor '{ProjectStructureGanttMutationConventions.Mask(violation.PredecessorId)}' finishes.");
        }
    }

    private static Dictionary<string, GanttTaskDateChange> RequireDistinctChanges(
        IReadOnlyList<GanttTaskDateChange> changes)
    {
        var distinct = new Dictionary<string, GanttTaskDateChange>(StringComparer.Ordinal);
        foreach (var change in changes)
        {
            if (!distinct.TryAdd(change.TaskId.Value, change))
            {
                throw new ProjectStructureGanttMutationException(
                    ProjectStructureGanttMutationErrorCode.InvalidSchedule,
                    $"Task '{Mask(change.TaskId)}' has duplicate affected dates.");
            }
        }

        return distinct;
    }

    private static Dictionary<string, TaskInterval> BuildExpectedSchedule(
        MutationState state,
        IReadOnlyDictionary<string, ProjectStructureTaskScheduleSnapshot> expectedSchedules)
    {
        var projectedTasksByNodeKey = state.TasksByNodeKey
            .Where(static pair => !pair.Value.IsSystemManaged)
            .ToDictionary(static pair => pair.Key, static pair => pair.Value, StringComparer.Ordinal);
        if (expectedSchedules.Count != projectedTasksByNodeKey.Count ||
            expectedSchedules.Keys.Any(taskId => !projectedTasksByNodeKey.ContainsKey(taskId)))
        {
            throw new ProjectStructureGanttMutationException(
                ProjectStructureGanttMutationErrorCode.InvalidSchedule,
                "Expected schedule state must identify every task in the projected graph exactly once.");
        }

        var schedule = new Dictionary<string, TaskInterval>(expectedSchedules.Count, StringComparer.Ordinal);
        foreach (var (taskId, expected) in expectedSchedules)
        {
            ValidateExpectedScheduleState(projectedTasksByNodeKey[taskId], expected);
            schedule.Add(taskId, new TaskInterval(expected.ProjectedStartUtc, expected.ProjectedEndUtc));
        }

        return schedule;
    }

    private static Dictionary<string, ProjectStructureTaskScheduleSnapshot> RequireDistinctExpectedSchedules(
        IReadOnlyList<ProjectStructureTaskScheduleSnapshot> expectedTaskSchedules)
    {
        var distinct = new Dictionary<string, ProjectStructureTaskScheduleSnapshot>(StringComparer.Ordinal);
        foreach (var snapshot in expectedTaskSchedules)
        {
            if (!distinct.TryAdd(snapshot.TaskId.Value, snapshot))
            {
                throw new ProjectStructureGanttMutationException(
                    ProjectStructureGanttMutationErrorCode.InvalidSchedule,
                    $"Task '{Mask(snapshot.TaskId)}' has duplicate expected schedule state.");
            }
        }

        return distinct;
    }

    private static ProjectStructureGanttMutationResult ApplyScheduleChanges(
        MutationState state,
        GanttTaskScheduleChangeRequest request,
        IReadOnlyList<ProjectStructureTaskScheduleSnapshot>? expectedTaskSchedules,
        DateTimeOffset now)
    {
        var changes = RequireDistinctChanges(request.AffectedTasks);
        if (changes.Count == 0 || !changes.ContainsKey(request.TaskId.Value))
        {
            throw new ProjectStructureGanttMutationException(
                ProjectStructureGanttMutationErrorCode.InvalidSchedule,
                $"Schedule request for task '{Mask(request.TaskId)}' must include that task in its affected dates.");
        }

        RequireEditableTask(state, request.TaskId);
        var expectedSchedules = expectedTaskSchedules is null
            ? null
            : RequireDistinctExpectedSchedules(expectedTaskSchedules);
        Dictionary<string, TaskInterval> schedule;
        IReadOnlySet<string> graphTaskIds;
        IReadOnlyList<DependencyEdge> scheduleDependencies;
        if (expectedSchedules is null)
        {
            schedule = BuildSchedule(state.TasksByNodeKey.Values);
            graphTaskIds = state.TaskIds;
            scheduleDependencies = state.Dependencies;
        }
        else
        {
            schedule = BuildExpectedSchedule(state, expectedSchedules);
            graphTaskIds = schedule.Keys.ToHashSet(StringComparer.Ordinal);
            scheduleDependencies = state.Dependencies
                .Where(edge =>
                    !edge.Record.IsSystemManaged &&
                    graphTaskIds.Contains(edge.PredecessorId) &&
                    graphTaskIds.Contains(edge.SuccessorId))
                .ToArray();
        }

        ValidateGraph(graphTaskIds, scheduleDependencies);
        var allowedTaskIds = ReachableTaskIds(scheduleDependencies, request.TaskId.Value);
        allowedTaskIds.Add(request.TaskId.Value);
        if (changes.Keys.Any(taskId => !allowedTaskIds.Contains(taskId)))
        {
            throw new ProjectStructureGanttMutationException(
                ProjectStructureGanttMutationErrorCode.InvalidSchedule,
                "A schedule request can only update the selected task and its dependent tasks.");
        }

        ValidateScheduleConstraints(schedule, scheduleDependencies);
        foreach (var change in changes.Values)
        {
            var task = RequireEditableTask(state, change.TaskId);
            if (expectedSchedules is null)
            {
                ValidateScheduledStaleState(task, change);
            }
            else
            {
                ValidateAffectedProjectedDates(change, expectedSchedules[task.NodeKey]);
            }

            schedule[task.NodeKey] = new TaskInterval(change.ProposedStart, change.ProposedEnd);
        }

        ValidateScheduleConstraints(schedule, scheduleDependencies);
        var persistedTaskIds = changes.Keys.ToHashSet(StringComparer.Ordinal);
        if (expectedSchedules is not null)
        {
            foreach (var taskId in expectedSchedules.Keys)
            {
                var task = state.TasksByNodeKey[taskId];
                if (!task.StartUtc.HasValue || !task.EndUtc.HasValue)
                {
                    persistedTaskIds.Add(taskId);
                }
            }
        }

        foreach (var taskId in persistedTaskIds)
        {
            var interval = schedule[taskId];
            ApplyDates(state.TasksByNodeKey[taskId], interval.Start, interval.End, now);
        }

        return Result(persistedTaskIds.Select(static taskId => new GanttTaskId(taskId)));
    }

    private static void ApplyInitialSchedule(MutationState state, ProjectObjectRecord task, GanttTaskId taskId,
        ProjectStructureInitialTaskSchedule initial, DateTimeOffset now) {
        try {
            initial.Validate();
        } catch (ArgumentException exception) {
            throw new ProjectStructureGanttMutationException(ProjectStructureGanttMutationErrorCode.InvalidSchedule, exception.Message);
        }
        initial.RequireCurrentState(taskId, task.StartUtc, task.EndUtc, task.DurationSeconds);
        var schedule = BuildSchedule(state.TasksByNodeKey.Values);
        ValidateGraph(state.TaskIds, state.Dependencies);
        schedule[task.NodeKey] = new TaskInterval(initial.ProposedStartUtc, initial.ProposedEndUtc);
        ValidateScheduleConstraints(schedule, state.Dependencies);
        ApplyDates(task, initial.ProposedStartUtc, initial.ProposedEndUtc, now);
    }

    private static ProjectTaskEstimate ReadEstimate(ProjectWorkItemMetadata? metadata)
    {
        var estimate = metadata is null
            ? new ProjectTaskEstimate(null, ProjectWorkItemEffortUnit.Hours, null, string.Empty)
            : new ProjectTaskEstimate(
                metadata.ExpectedEffortHours,
                metadata.ExpectedEffortUnit,
                metadata.ExpectedCostAmount,
                metadata.ExpectedCostCurrencyCode);
        return ProjectTaskEstimatePolicy.ValidateAndNormalize(estimate);
    }

    private static void WriteEstimate(ProjectWorkItemMetadata metadata, ProjectTaskEstimate estimate)
    {
        metadata.ExpectedEffortHours = estimate.ExpectedEffortHours;
        metadata.ExpectedEffortUnit = estimate.ExpectedEffortUnit;
        metadata.ExpectedCostAmount = estimate.ExpectedCostAmount;
        metadata.ExpectedCostCurrencyCode = estimate.ExpectedCostCurrencyCode;
    }

    private static ProjectTaskExecutionSnapshot ReadExecution(ProjectWorkItemMetadata? metadata)
        => metadata is null
            ? ProjectTaskExecutionSnapshot.Unknown
            : new ProjectTaskExecutionSnapshot(
                metadata.ExecutionState,
                metadata.ActualStartedAtUtc,
                metadata.ActualEndedAtUtc);

    private static void WriteExecution(
        ProjectWorkItemMetadata metadata,
        ProjectTaskExecutionSnapshot execution)
    {
        metadata.ExecutionState = execution.State;
        metadata.ActualStartedAtUtc = execution.ActualStartedAtUtc;
        metadata.ActualEndedAtUtc = execution.ActualEndedAtUtc;
    }

    private static void ValidateExpectedScheduleState(
        ProjectObjectRecord task,
        ProjectStructureTaskScheduleSnapshot expected)
    {
        if (!string.Equals(expected.TaskId.Value, task.NodeKey, StringComparison.Ordinal))
        {
            throw new ProjectStructureGanttMutationException(
                ProjectStructureGanttMutationErrorCode.InvalidSchedule,
                "Expected schedule state does not belong to its projected task.");
        }

        if (task.StartUtc != expected.StartUtc ||
            task.EndUtc != expected.EndUtc ||
            task.DurationSeconds != expected.DurationSeconds)
        {
            throw StaleTask(expected.TaskId, "schedule");
        }

        if (expected.ProjectedEndUtc <= expected.ProjectedStartUtc ||
            (expected.StartUtc.HasValue && expected.StartUtc != expected.ProjectedStartUtc) ||
            (expected.EndUtc.HasValue && expected.EndUtc != expected.ProjectedEndUtc) ||
            ((!expected.StartUtc.HasValue || !expected.EndUtc.HasValue) &&
             expected.DurationSeconds is { } expectedDurationSeconds &&
             ProjectWorkbenchObjectModeling.CalculateDurationSeconds(
                 expected.ProjectedStartUtc,
                 expected.ProjectedEndUtc) !=
             expectedDurationSeconds))
        {
            throw new ProjectStructureGanttMutationException(
                ProjectStructureGanttMutationErrorCode.InvalidSchedule,
                $"Expected schedule state for task '{Mask(expected.TaskId)}' does not match its projected dates.");
        }
    }

    private static void ValidateAffectedProjectedDates(
        GanttTaskDateChange change,
        ProjectStructureTaskScheduleSnapshot expected)
    {
        if (expected.TaskId != change.TaskId ||
            expected.ProjectedStartUtc != change.PreviousStart ||
            expected.ProjectedEndUtc != change.PreviousEnd)
        {
            throw new ProjectStructureGanttMutationException(
                ProjectStructureGanttMutationErrorCode.InvalidSchedule,
                $"Affected dates for task '{Mask(change.TaskId)}' do not match the projected schedule snapshot.");
        }
    }

    private static void ValidateScheduledStaleState(
        ProjectObjectRecord task,
        GanttTaskDateChange change)
    {
        if (!task.StartUtc.HasValue || !task.EndUtc.HasValue)
        {
            throw new ProjectStructureGanttMutationException(
                ProjectStructureGanttMutationErrorCode.ProjectionOnlySchedule,
                $"Task '{Mask(change.TaskId)}' has no authoritative persisted schedule.");
        }

        if (task.StartUtc != change.PreviousStart || task.EndUtc != change.PreviousEnd)
        {
            throw StaleTask(change.TaskId, "schedule");
        }
    }

    private static DependencyEdge RequirePersistedDependency(
        MutationState state,
        GanttDependency dependency)
    {
        var recordId = ProjectStructureGanttMutationConventions.RequirePersistedDependencyRecordId(dependency.Id);
        var existing = state.Dependencies.FirstOrDefault(edge => edge.Record.Id == recordId);
        if (existing is null)
        {
            throw new ProjectStructureGanttMutationException(
                ProjectStructureGanttMutationErrorCode.DependencyNotFound,
                $"Dependency '{ProjectStructureGanttMutationConventions.Mask(dependency.Id.Value)}' no longer exists.");
        }

        if (existing.PredecessorId != dependency.PredecessorId.Value ||
            existing.SuccessorId != dependency.SuccessorId.Value)
        {
            throw new ProjectStructureGanttMutationException(
                ProjectStructureGanttMutationErrorCode.StaleTask,
                $"Dependency '{ProjectStructureGanttMutationConventions.Mask(dependency.Id.Value)}' endpoints changed since the Gantt projection was loaded.");
        }

        return existing;
    }

    private static void RejectSystemManaged(DependencyEdge dependency)
    {
        if (dependency.Record.IsSystemManaged)
        {
            throw new ProjectStructureGanttMutationException(
                ProjectStructureGanttMutationErrorCode.SystemManagedDependency,
                "System-managed project dependencies cannot be changed from the Gantt projection.");
        }
    }

    private static void RejectDuplicateDependency(
        IEnumerable<DependencyEdge> dependencies,
        string predecessorId,
        string successorId)
    {
        if (dependencies.Any(edge =>
            edge.PredecessorId == predecessorId &&
            edge.SuccessorId == successorId))
        {
            throw new ProjectStructureGanttMutationException(
                ProjectStructureGanttMutationErrorCode.DuplicateDependency,
                "The requested finish-to-start dependency already exists.");
        }
    }

    private static ProjectObjectRecord RequireEditableTask(MutationState state, GanttTaskId taskId)
    {
        if (!state.AllObjectsByNodeKey.TryGetValue(taskId.Value, out var record))
        {
            throw new ProjectStructureGanttMutationException(
                ProjectStructureGanttMutationErrorCode.TaskNotFound,
                $"Task '{Mask(taskId)}' does not exist in this project.");
        }

        if (!IsCanonicalTask(record) || record.IsSystemManaged)
        {
            throw new ProjectStructureGanttMutationException(
                ProjectStructureGanttMutationErrorCode.InvalidTask,
                $"Node '{Mask(taskId)}' is not an editable canonical project task.");
        }

        return record;
    }

    private static bool IsCanonicalTask(ProjectObjectRecord record)
        => record.ObjectType == ProjectObjectType.WorkItem &&
            string.Equals(record.ObjectSubtype, TaskSubtype, StringComparison.OrdinalIgnoreCase);

    private static HashSet<string> ReachableTaskIds(
        IReadOnlyList<DependencyEdge> dependencies,
        string taskId)
    {
        var successors = dependencies
            .GroupBy(static edge => edge.PredecessorId, StringComparer.Ordinal)
            .ToDictionary(
                static group => group.Key,
                static group => group.Select(static edge => edge.SuccessorId).ToArray(),
                StringComparer.Ordinal);
        var reachable = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Queue<string>();
        pending.Enqueue(taskId);
        while (pending.TryDequeue(out var current))
        {
            if (!successors.TryGetValue(current, out var currentSuccessors))
            {
                continue;
            }

            foreach (var successor in currentSuccessors)
            {
                if (reachable.Add(successor))
                {
                    pending.Enqueue(successor);
                }
            }
        }

        return reachable;
    }

    private static void ApplyDates(
        ProjectObjectRecord task,
        DateTimeOffset start,
        DateTimeOffset end,
        DateTimeOffset now)
    {
        task.StartUtc = start;
        task.EndUtc = end;
        task.DurationSeconds = ProjectWorkbenchObjectModeling.CalculateDurationSeconds(start, end);
        task.UpdatedAtUtc = now;
    }

    private static void TouchTasks(
        MutationState state,
        IEnumerable<string> taskIds,
        DateTimeOffset now)
    {
        foreach (var taskId in taskIds.Distinct(StringComparer.Ordinal))
        {
            if (state.TasksByNodeKey.TryGetValue(taskId, out var task))
            {
                task.UpdatedAtUtc = now;
            }
        }
    }

    private static ProjectStructureGanttMutationException StaleTask(GanttTaskId taskId, string field)
        => new(
            ProjectStructureGanttMutationErrorCode.StaleTask,
            $"Task '{Mask(taskId)}' {field} changed since the Gantt projection was loaded.");

    private static string Mask(GanttTaskId taskId)
        => ProjectStructureGanttMutationConventions.Mask(taskId.Value);

    private static string Mask(Guid projectId)
        => ProjectStructureGanttMutationConventions.Mask(projectId.ToString("N"));

    private static ProjectStructureGanttMutationResult Result(
        IEnumerable<GanttTaskId> taskIds,
        int addedDependencyCount = 0,
        int removedDependencyCount = 0)
        => new(
            taskIds
                .Distinct()
                .OrderBy(static taskId => taskId.Value, StringComparer.Ordinal)
                .ToArray(),
            addedDependencyCount,
            removedDependencyCount);

    private sealed record MutationState(
        Guid ProjectId,
        IReadOnlyDictionary<string, ProjectObjectRecord> AllObjectsByNodeKey,
        IReadOnlyDictionary<string, ProjectObjectRecord> TasksByNodeKey,
        IReadOnlyList<DependencyEdge> Dependencies)
    {
        public IReadOnlySet<string> TaskIds => TasksByNodeKey.Keys.ToHashSet(StringComparer.Ordinal);
    }

    private sealed record DependencyEdge(
        ProjectObjectLinkRecord Record,
        string PredecessorId,
        string SuccessorId);

    private sealed record TaskInterval(DateTimeOffset Start, DateTimeOffset End)
    {
        public TimeSpan Duration => End - Start;
    }

    private sealed record InsertionDependencyPlan(
        DependencyEdge Bridge,
        IReadOnlyList<GanttDependency> AddedDependencies);
}
