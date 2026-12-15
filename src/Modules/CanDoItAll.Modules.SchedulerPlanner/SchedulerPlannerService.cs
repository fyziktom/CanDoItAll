using System.Globalization;
using System.Text.Json;
using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Workflows.Abstractions;
using CanDoItAll.Components.CanvasLib;
using CanDoItAll.Infrastructure.Persistence;
using CanDoItAll.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Quartz;

namespace CanDoItAll.Modules.SchedulerPlanner;

public interface ISchedulerPlannerService
{
    Task<SchedulerPlannerWorkspace> GetWorkspaceAsync(
        SchedulerWorkspaceQuery? query = null,
        CancellationToken cancellationToken = default);

    Task<SchedulerPlanEditorModel> CreateDefaultEditorAsync(CancellationToken cancellationToken = default);

    Task<SchedulerPlanEditorModel> GetPlanEditorAsync(
        Guid planId,
        CancellationToken cancellationToken = default);

    Task<SchedulerPlanSummary> SavePlanAsync(
        SchedulerPlanEditorModel editor,
        CancellationToken cancellationToken = default);

    Task SetPlanEnabledAsync(
        SchedulerPlanCondition expected,
        bool isEnabled,
        CancellationToken cancellationToken = default);

    Task DeletePlanAsync(
        SchedulerPlanCondition expected,
        CancellationToken cancellationToken = default);
}

public interface ICronDescriptionService
{
    string Describe(string cronExpression, string timeZoneId);
}

public interface ISchedulerTargetLauncher
{
    Task<SchedulerTargetLaunchResult> LaunchAsync(
        SchedulerPlan plan,
        SchedulerTargetLaunchContext context,
        CancellationToken cancellationToken = default);
}

public sealed class SchedulerTargetLaunchException : InvalidOperationException
{
    public SchedulerTargetLaunchException(
        string message,
        SchedulerPlanRunRetryCategory retryCategory,
        string route,
        Guid? targetRunId = null,
        SchedulerPlanTargetKind? targetKind = null,
        Exception? innerException = null)
        : base(message, innerException)
    {
        RetryCategory = retryCategory;
        Route = route;
        TargetRunId = targetRunId;
        TargetKind = targetKind;
    }

    public SchedulerPlanRunRetryCategory RetryCategory { get; }

    public string Route { get; }

    public Guid? TargetRunId { get; }

    public SchedulerPlanTargetKind? TargetKind { get; }
}

internal static class SchedulerPlanRunRetryClassifier
{
    public static SchedulerPlanRunRetryCategory Classify(Exception exception)
    {
        if (exception is SchedulerTargetLaunchException launchException)
        {
            return launchException.RetryCategory;
        }

        if (WorkflowExternalRequestPendingException.TryFind(exception, out _))
        {
            return SchedulerPlanRunRetryCategory.WorkflowWaitingForApproval;
        }

        if (exception is HttpRequestException or TimeoutException)
        {
            return SchedulerPlanRunRetryCategory.TransientExternalFailure;
        }

        return ClassifyMessage(exception.ToString());
    }

    public static SchedulerPlanRunRetryCategory ClassifyWorkflowFailure(string failureText)
    {
        var classified = ClassifyMessage(failureText);
        return classified == SchedulerPlanRunRetryCategory.SchedulerFailure
            ? SchedulerPlanRunRetryCategory.WorkflowFailure
            : classified;
    }

    private static SchedulerPlanRunRetryCategory ClassifyMessage(string failureText)
    {
        if (ContainsAny(failureText, "Microsoft Graph", "Office365", "OAuth"))
        {
            return SchedulerPlanRunRetryCategory.TransientExternalFailure;
        }

        if (ContainsAny(failureText, "project structure", "project-structure", "project node", "project asset"))
        {
            return SchedulerPlanRunRetryCategory.ProjectWriteFailure;
        }

        if (ContainsAny(failureText, "workflow executor", "workflow run", "workflow definition"))
        {
            return SchedulerPlanRunRetryCategory.WorkflowFailure;
        }

        return SchedulerPlanRunRetryCategory.SchedulerFailure;
    }

    private static bool ContainsAny(string value, params string[] candidates)
        => candidates.Any(candidate => value.Contains(candidate, StringComparison.OrdinalIgnoreCase));
}

public sealed class SchedulerPlannerService(
    IDbContextFactory<SchedulerPlannerDbContext> dbContextFactory,
    ISchedulerPlannerTriggerScheduler triggerScheduler,
    ICronDescriptionService cronDescriptionService,
    IWorkflowCatalogService workflowCatalogService,
    ISchedulerWorkflowInputSchemaService workflowInputSchemaService,
    IClock clock,
    ILogger<SchedulerPlannerService> logger,
    IWorkflowScheduledSourceAuthorityPolicy? sourceAuthority = null,
    IWorkflowStructureLaunchPreparation? structurePreparation = null,
    CoordinatedDatabaseTransaction? transactions = null,
    Func<SchedulerProcessTargets>? processes = null,
    ISchedulerMandatePolicy? mandates = null) : ISchedulerPlannerService
{
    public async Task<SchedulerPlannerWorkspace> GetWorkspaceAsync(
        SchedulerWorkspaceQuery? query = null,
        CancellationToken cancellationToken = default)
    {
        var targetOptions = await ListTargetOptionsAsync(cancellationToken, includeProcesses: query?.WorkflowTargetsOnly != true);

        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var requested = query?.Plans ?? new();
        var shared = mandates is not null;
        var plansQuery = FilterPlans(dbContext.Set<SchedulerPlan>().AsNoTracking(), requested, shared);
        var count = await plansQuery.CountAsync(cancellationToken);
        var ordered = shared ? plansQuery.OrderByDescending(item => item.IsEnabled && item.Mandate != null)
            : plansQuery.OrderByDescending(item => item.IsEnabled);
        if (requested.OrderByNextFire) {
            ordered = ordered.ThenBy(item => item.NextPlannedFireAtUtc == null).ThenBy(item => item.NextPlannedFireAtUtc);
        }
        var plans = await ordered.ThenBy(item => item.Name).ThenBy(item => item.Id)
            .Skip(Math.Max(0, requested.Offset)).Take(Math.Clamp(requested.Take, 1, 250)).ToListAsync(cancellationToken);
        var summaries = plans
            .Select(MapPlan)
            .ToArray();
        var history = await SearchHistoryAsync(dbContext, query?.History ?? new SchedulerHistoryQuery(), cancellationToken);

        return new SchedulerPlannerWorkspace(
            summaries,
            history,
            targetOptions,
            BuildCalendarSurface(summaries, history)) { PlanCount = count };
    }

    private static IQueryable<SchedulerPlan> FilterPlans(IQueryable<SchedulerPlan> plans, SchedulerPlanQuery query, bool shared) {
        if (query.TargetKind is { } kind) {
            plans = plans.Where(plan => plan.TargetKind == kind);
        }
        if (query.IsEnabled is { } enabled) {
            plans = shared ? plans.Where(plan => (plan.IsEnabled && plan.Mandate != null) == enabled)
                : plans.Where(plan => plan.IsEnabled == enabled);
        }
        if (!string.IsNullOrWhiteSpace(query.Search)) {
            var text = query.Search.Trim().ToLowerInvariant();
            plans = plans.Where(plan => plan.Name.ToLower().Contains(text) || plan.Description.ToLower().Contains(text) ||
                plan.TargetNameSnapshot.ToLower().Contains(text) || plan.CronExpression.ToLower().Contains(text) ||
                plan.CronDescription.ToLower().Contains(text) || plan.TimeZoneId.ToLower().Contains(text));
        }
        return plans;
    }

    public async Task<SchedulerPlanEditorModel> CreateDefaultEditorAsync(CancellationToken cancellationToken = default)
    {
        var targets = await ListTargetOptionsAsync(cancellationToken);
        var firstTarget = targets.FirstOrDefault();
        return new SchedulerPlanEditorModel
        {
            Name = firstTarget is null ? "Scheduled run" : $"{firstTarget.Name} schedule",
            TargetKind = firstTarget?.Kind ?? SchedulerPlanTargetKind.Workflow,
            TargetId = firstTarget?.Id ?? Guid.Empty,
            TargetVersionId = firstTarget?.VersionId,
            TimeZoneId = ResolveDefaultTimeZoneId(),
            CronExpression = "0 0 9 ? * MON-FRI",
            MisfirePolicy = SchedulerPlanMisfirePolicy.FireOnceNow,
            InputJson = "{}",
            IsEnabled = mandates is null
        };
    }

    public async Task<SchedulerPlanEditorModel> GetPlanEditorAsync(
        Guid planId,
        CancellationToken cancellationToken = default)
    {
        EnsurePlanId(planId);

        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var plan = await dbContext.Set<SchedulerPlan>()
            .AsNoTracking()
            .SingleOrDefaultAsync(item => item.Id == planId, cancellationToken)
            ?? throw new KeyNotFoundException($"Scheduler plan '{planId:D}' was not found.");

        return MapEditor(plan);
    }

    public async Task<SchedulerPlanSummary> SavePlanAsync(
        SchedulerPlanEditorModel editor,
        CancellationToken cancellationToken = default) {
        SchedulerMutationFact? committed = null;
        try {
            ArgumentNullException.ThrowIfNull(editor);
            ValidateEditor(editor);
            if (editor.Id.HasValue != editor.ExpectedDefinitionRevision.HasValue) {
                throw new SchedulerPlanValidationException("An existing schedule requires its original revision. Open the schedule before saving.");
            }

            var target = await ResolveTargetAsync(editor.TargetKind, editor.TargetId, editor.TargetVersionId, editor.ProcessOptions?.ProjectId, cancellationToken);
            var normalizedInputJson = await ResolveValidatedInputJsonAsync(editor, target, cancellationToken);
            var preparedAuthority = editor.StructureAuthority;
            if (preparedAuthority?.ProjectScope is not null && editor.TargetKind == SchedulerPlanTargetKind.Workflow) {
                var definition = await workflowCatalogService.GetDefinitionAsync(new(editor.TargetId),
                    target.VersionId is { } version ? new(version) : null, cancellationToken)
                    ?? throw new InvalidOperationException("The schedule's exact Workflow definition no longer exists.");
                preparedAuthority = await (structurePreparation ?? throw new InvalidOperationException(
                    "A scoped schedule requires the Workflow owner target preparation service."))
                    .PrepareLaunchAsync(preparedAuthority, definition.Definition, cancellationToken);
            }
            var now = clock.GetUtcNow();
            var cronDescription = cronDescriptionService.Describe(editor.CronExpression, editor.TimeZoneId);

            await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
            var plan = editor.Id.HasValue
                ? await dbContext.Set<SchedulerPlan>().SingleOrDefaultAsync(item => item.Id == editor.Id.Value, cancellationToken)
                : null;

            if (editor.ExpectedDefinitionRevision is { } expectedRevision) {
                RequireOriginalRevision(plan, expectedRevision);
            }
            if (editor.TargetKind == SchedulerPlanTargetKind.Process) {
                if (plan?.StructureAuthorityJson is { } existingAuthority &&
                    SchedulerFireSnapshot.ParseAuthority(existingAuthority)?.Channel != WorkflowStructureAuthorityChannel.LocalOperator) {
                    throw new SchedulerPlanValidationException("An agent-authored schedule cannot be converted into an operator process schedule.");
                }
                normalizedInputJson = await (processes?.Invoke() ?? throw new SchedulerPlanValidationException("The process scheduler is unavailable."))
                    .AdmitAsync(editor, plan?.TargetKind == SchedulerPlanTargetKind.Process ? SchedulerProcessInput.Read(plan.InputJson) : null, cancellationToken);
            } else if (editor.ProcessOptions is not null) {
                throw new SchedulerPlanValidationException("Process staffing settings require a process target.");
            }

            if (plan is null) {
                plan = new SchedulerPlan {
                    Id = editor.Id.GetValueOrDefault(Guid.NewGuid()),
                    SchedulerTriggerId = Guid.NewGuid(),
                    CreatedAtUtc = now
                };
                plan.SchedulerTriggerKey = BuildTriggerKey(plan.Id);
                await dbContext.Set<SchedulerPlan>().AddAsync(plan, cancellationToken);
            }

            plan.Name = editor.Name.Trim();
            plan.Description = editor.Description.Trim();
            plan.TargetKind = editor.TargetKind;
            plan.TargetId = editor.TargetId;
            plan.TargetVersionId = editor.TargetKind == SchedulerPlanTargetKind.Workflow
                ? target.VersionId
                : null;
            plan.TargetNameSnapshot = target.Name;
            plan.CronExpression = editor.CronExpression.Trim();
            plan.CronDescription = cronDescription;
            plan.TimeZoneId = editor.TimeZoneId.Trim();
            plan.MisfirePolicy = editor.MisfirePolicy;
            plan.IsEnabled = mandates is null && editor.IsEnabled;
            plan.Mandate = null;
            plan.StartAtUtc = editor.StartAtUtc;
            plan.EndAtUtc = editor.EndAtUtc;
            plan.InputJson = normalizedInputJson;
            plan.StructureAuthorityJson = SchedulerFireSnapshot.SerializeAuthority(preparedAuthority);
            plan.DefinitionRevision = Guid.NewGuid();
            plan.LastError = string.Empty;
            plan.UpdatedAtUtc = now;

            await using (var source = preparedAuthority is { } authority
                ? await (sourceAuthority ?? throw new InvalidOperationException("A schedule with a saved source authority requires its current source policy."))
                    .AcquireAsync(authority, cancellationToken)
                : null) {
                await using var transaction = preparedAuthority?.ProjectScope is not null && dbContext.Database.IsRelational()
                    ? await dbContext.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, cancellationToken) : null;
                using var coordination = preparedAuthority?.ProjectScope is not null
                    ? (transactions ?? throw new InvalidOperationException("Scoped schedule writes require the shared transaction coordinator.")).Enter(dbContext) : null;
                if (source is not null) {
                    await source.RequireForMutationAsync(cancellationToken);
                }
                if (mandates is not null) {
                    await mandates.RequireOperatorAsync(cancellationToken);
                }
                await dbContext.SaveChangesAsync(cancellationToken);
                if (transaction is null) {
                    committed = new(SchedulerMutationKind.Save, plan.Id, SchedulerMutationStage.Persisted, MapPlan(plan) with { NextPlannedFireAtUtc = null }, SchedulerProcessInput.EditorInput(plan));
                }
                if (source is not null && preparedAuthority?.ProjectScope is not null) {
                    await source.RequireForMutationAsync(cancellationToken);
                }
                if (transaction is not null) {
                    await transaction.CommitAsync(cancellationToken);
                    committed = new(SchedulerMutationKind.Save, plan.Id, SchedulerMutationStage.Persisted, MapPlan(plan) with { NextPlannedFireAtUtc = null }, SchedulerProcessInput.EditorInput(plan));
                }
                coordination?.Dispose();
            }
            if (editor.Id.HasValue) {
                editor.ExpectedDefinitionRevision = committed!.Plan.DefinitionRevision;
            }
            await triggerScheduler.SynchronizePlanAsync(plan.Id, cancellationToken);
            committed = committed! with { Stage = SchedulerMutationStage.ProjectionSynchronized };
            await dbContext.Entry(plan).ReloadAsync(cancellationToken);

            logger.LogInformation(
                "Saved scheduler plan {PlanId} for {TargetKind} target {TargetId}. Enabled={IsEnabled}, Cron={CronExpression}, TimeZone={TimeZoneId}.",
                plan.Id,
                plan.TargetKind,
                plan.TargetId,
                plan.IsEnabled,
                plan.CronExpression,
                plan.TimeZoneId);

            return plan.DefinitionRevision == committed.Plan.DefinitionRevision
                ? MapPlan(plan)
                : committed.Plan;
        } catch (Exception exception) when (committed is not null) {
            throw new SchedulerPlanCommittedException(committed, exception);
        } catch (Exception exception) when (SerializableMutationScope.IsConflict(exception)) {
            throw new SchedulerPlanConflictException(exception);
        }
    }

    public async Task SetPlanEnabledAsync(
        SchedulerPlanCondition expected,
        bool isEnabled,
        CancellationToken cancellationToken = default) {
        SchedulerMutationFact? committed = null;
        try {
            var planId = expected.PlanId;
            EnsurePlanId(planId);

            await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
            var plan = RequireOriginalRevision(
                await dbContext.Set<SchedulerPlan>().SingleOrDefaultAsync(item => item.Id == planId, cancellationToken),
                expected.DefinitionRevision);

            if (plan.IsEnabled == isEnabled && (mandates is null || !isEnabled || plan.Mandate is not null)) {
                return;
            }

            plan.IsEnabled = isEnabled;
            plan.DefinitionRevision = Guid.NewGuid();
            if (mandates is not null && !isEnabled) {
                await mandates.RequireOperatorAsync(cancellationToken);
            }
            plan.Mandate = mandates is not null && isEnabled
                ? await mandates.AuthorizeAsync(plan, cancellationToken) : null;
            plan.UpdatedAtUtc = clock.GetUtcNow();
            await dbContext.SaveChangesAsync(cancellationToken);
            committed = new(isEnabled ? SchedulerMutationKind.Enable : SchedulerMutationKind.Disable, plan.Id, SchedulerMutationStage.Persisted, MapPlan(plan) with { NextPlannedFireAtUtc = null }, SchedulerProcessInput.EditorInput(plan));
            await triggerScheduler.SynchronizePlanAsync(plan.Id, cancellationToken);
            committed = committed! with { Stage = SchedulerMutationStage.ProjectionSynchronized };
        } catch (Exception exception) when (committed is not null) {
            throw new SchedulerPlanCommittedException(committed, exception);
        } catch (Exception exception) when (SerializableMutationScope.IsConflict(exception)) {
            throw new SchedulerPlanConflictException(exception);
        }
    }

    public async Task DeletePlanAsync(
        SchedulerPlanCondition expected,
        CancellationToken cancellationToken = default) {
        SchedulerMutationFact? committed = null;
        try {
            var planId = expected.PlanId;
            EnsurePlanId(planId);

            await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
            var plan = RequireOriginalRevision(
                await dbContext.Set<SchedulerPlan>().SingleOrDefaultAsync(item => item.Id == planId, cancellationToken),
                expected.DefinitionRevision);

            if (mandates is not null) {
                await mandates.RequireOperatorAsync(cancellationToken);
            }
            dbContext.Set<SchedulerPlan>().Remove(plan);
            await dbContext.SaveChangesAsync(cancellationToken);
            committed = new(SchedulerMutationKind.Delete, plan.Id, SchedulerMutationStage.Persisted, MapPlan(plan) with { NextPlannedFireAtUtc = null }, SchedulerProcessInput.EditorInput(plan));
            await triggerScheduler.SynchronizePlanAsync(planId, cancellationToken);
            committed = committed! with { Stage = SchedulerMutationStage.ProjectionSynchronized };

            logger.LogInformation(
                "Deleted scheduler plan {PlanId} for {TargetKind} target {TargetId}.",
                plan.Id,
                plan.TargetKind,
                plan.TargetId);
        } catch (Exception exception) when (committed is not null) {
            throw new SchedulerPlanCommittedException(committed, exception);
        } catch (Exception exception) when (SerializableMutationScope.IsConflict(exception)) {
            throw new SchedulerPlanConflictException(exception);
        }
    }

    private static SchedulerPlan RequireOriginalRevision(SchedulerPlan? plan, Guid revision) {
        if (plan is null || plan.DefinitionRevision != revision) {
            throw new SchedulerPlanConflictException();
        }
        return plan;
    }

    private async Task<IReadOnlyList<SchedulerTargetOption>> ListTargetOptionsAsync(CancellationToken cancellationToken, bool includeProcesses = true)
    {
        var workflowTargets = (await workflowCatalogService.ListDefinitionsAsync(cancellationToken))
            .OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .Select(item => new SchedulerTargetOption(
                SchedulerPlanTargetKind.Workflow,
                item.Id.Value,
                item.VersionId.Value,
                item.Name,
                item.Description,
                $"{item.Status} / {item.PreferredBackend}"));

        return !includeProcesses || processes is null ? workflowTargets.ToArray() : [.. workflowTargets, .. await processes().ListAsync(null, cancellationToken)];
    }

    private async Task<SchedulerTargetOption> ResolveTargetAsync(
        SchedulerPlanTargetKind targetKind,
        Guid targetId,
        Guid? targetVersionId,
        Guid? projectId,
        CancellationToken cancellationToken)
    {
        var targets = targetKind == SchedulerPlanTargetKind.Process && processes is not null
            ? await processes().ListAsync(projectId, cancellationToken) : await ListTargetOptionsAsync(cancellationToken, includeProcesses: false);
        var target = targets.FirstOrDefault(item =>
            item.Kind == targetKind &&
            item.Id == targetId &&
            (targetKind != SchedulerPlanTargetKind.Workflow ||
             !targetVersionId.HasValue ||
             item.VersionId == targetVersionId.Value));
        if (target is not null)
        {
            return target;
        }

        throw new SchedulerPlanValidationException(
            $"Scheduler target '{targetKind}:{targetId:D}' was not found. Create or publish the target before scheduling it.");
    }

    private async Task<string> ResolveValidatedInputJsonAsync(
        SchedulerPlanEditorModel editor,
        SchedulerTargetOption target,
        CancellationToken cancellationToken)
    {
        if (editor.TargetKind != SchedulerPlanTargetKind.Workflow)
        {
            return NormalizeJson(editor.InputJson);
        }

        var validation = await workflowInputSchemaService.ValidateInputAsync(
            new WorkflowId(editor.TargetId),
            target.VersionId.HasValue ? new WorkflowVersionId(target.VersionId.Value) : null,
            editor.InputJson,
            cancellationToken);
        if (validation.Succeeded)
        {
            return validation.NormalizedInputJson;
        }

        var issues = string.Join(
            " ",
            validation.Issues.Select(issue =>
                string.IsNullOrWhiteSpace(issue.ParameterKey)
                    ? issue.Message
                    : $"{issue.ParameterKey}: {issue.Message}"));
        throw new SchedulerPlanValidationException($"Scheduler workflow input is invalid: {issues}");
    }

    private async Task<IReadOnlyList<SchedulerPlanRunSummary>> SearchHistoryAsync(
        SchedulerPlannerDbContext dbContext,
        SchedulerHistoryQuery query,
        CancellationToken cancellationToken)
    {
        var take = Math.Clamp(query.Take, 1, 250);
        var runsQuery = dbContext.Set<SchedulerPlanRun>()
            .AsNoTracking()
            .Join(
                dbContext.Set<SchedulerPlan>().AsNoTracking(),
                run => run.PlanId,
                plan => plan.Id,
                (run, plan) => new
                {
                    Run = run,
                    Plan = plan
                });

        if (query.Status.HasValue)
        {
            runsQuery = runsQuery.Where(item => item.Run.Status == query.Status.Value);
        }

        if (query.TargetKind.HasValue)
        {
            runsQuery = runsQuery.Where(item => item.Plan.TargetKind == query.TargetKind.Value);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var search = query.Search.Trim();
            runsQuery = runsQuery.Where(item =>
                item.Plan.Name.Contains(search) ||
                item.Plan.TargetNameSnapshot.Contains(search) ||
                item.Run.Summary.Contains(search) ||
                item.Run.ErrorMessage.Contains(search) ||
                item.Run.Route.Contains(search));
        }

        if (query.FromUtc.HasValue)
        {
            runsQuery = runsQuery.Where(item => item.Run.FiredAtUtc >= query.FromUtc.Value);
        }

        if (query.ToUtc.HasValue)
        {
            runsQuery = runsQuery.Where(item => item.Run.FiredAtUtc <= query.ToUtc.Value);
        }

        return await runsQuery
            .OrderByDescending(item => item.Run.FiredAtUtc)
            .Take(take)
            .Select(item => new SchedulerPlanRunSummary(
                item.Run.Id,
                item.Plan.Id,
                item.Plan.Name,
                item.Plan.TargetKind,
                item.Plan.TargetNameSnapshot,
                item.Run.FiredAtUtc,
                item.Run.Status,
                item.Run.AttemptCount,
                item.Run.TargetRunId,
                item.Run.Route,
                item.Run.RetryCategory,
                item.Run.Summary,
                item.Run.ErrorMessage,
                item.Run.UpdatedAtUtc))
            .ToListAsync(cancellationToken);
    }

    private CanvasCalendarSurface BuildCalendarSurface(
        IReadOnlyList<SchedulerPlanSummary> plans,
        IReadOnlyList<SchedulerPlanRunSummary> history)
    {
        var now = clock.GetUtcNow();
        var events = new List<CanvasCalendarEvent>();
        foreach (var plan in plans.Where(item => item.IsEnabled))
        {
            foreach (var occurrence in ProjectOccurrences(plan, now, now.AddDays(30), 18))
            {
                events.Add(CreateCalendarEvent(
                    $"planned-{plan.Id:N}-{occurrence.UtcTicks}",
                    plan.Name,
                    $"{plan.CronDescription} / {plan.TargetKind} / {plan.TargetName}",
                    occurrence,
                    "Scheduled",
                    plan.TargetKind,
                    "#2563eb",
                    plan.Id,
                    readOnly: false));
            }
        }

        foreach (var run in history.Where(item => item.FiredAtUtc >= now.AddDays(-14)))
        {
            var color = run.Status switch
            {
                SchedulerPlanRunDispatchStatus.Failed => "#dc2626",
                SchedulerPlanRunDispatchStatus.NoMessages => "#64748b",
                SchedulerPlanRunDispatchStatus.WaitingForApproval => "#d97706",
                _ => "#059669"
            };
            events.Add(CreateCalendarEvent(
                $"run-{run.Id:N}",
                run.PlanName,
                string.IsNullOrWhiteSpace(run.ErrorMessage) ? run.Summary : run.ErrorMessage,
                run.FiredAtUtc,
                run.Status.ToString(),
                run.TargetKind,
                color,
                planId: null,
                readOnly: true));
        }

        return new CanvasCalendarSurface
        {
            SurfaceId = "scheduler-planner-calendar",
            InitialView = "week",
            SelectedDate = now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            Timezone = ResolveDefaultTimeZoneId(),
            Locale = CultureInfo.CurrentCulture.Name,
            SlotMinutes = 30,
            BusinessHoursStart = 6,
            BusinessHoursEnd = 22,
            MiniMonthCount = 1,
            AllowCreate = false,
            AllowEdit = false,
            AllowDelete = false,
            AllowDragDrop = false,
            AllowResize = false,
            EnableListExport = true,
            WorkspaceModal = false,
            EventTypes = ["Process", "Workflow"],
            EventStatuses = ["Scheduled", "Dispatching", "Dispatched", "Failed", "NoMessages", "WaitingForApproval"],
            TimeZoneOptions = BuildTimeZoneOptions(),
            Events = events
                .OrderBy(item => item.StartUtc)
                .Take(160)
                .ToList()
        };
    }

    private static CanvasCalendarEvent CreateCalendarEvent(
        string id,
        string title,
        string description,
        DateTimeOffset startUtc,
        string status,
        SchedulerPlanTargetKind targetKind,
        string color,
        Guid? planId,
        bool readOnly)
    {
        return new CanvasCalendarEvent
        {
            Id = id,
            EventId = id,
            Title = title,
            Description = description,
            StartUtc = startUtc,
            EndUtc = startUtc.AddMinutes(30),
            Timezone = "UTC",
            TimezoneName = "UTC",
            EventType = targetKind.ToString(),
            Status = status,
            Category = targetKind.ToString(),
            Color = color,
            ReadOnly = readOnly,
            Notes = description,
            RepositoryId = planId?.ToString("D") ?? string.Empty
        };
    }

    private static IEnumerable<DateTimeOffset> ProjectOccurrences(
        SchedulerPlanSummary plan,
        DateTimeOffset fromUtc,
        DateTimeOffset untilUtc,
        int maxCount)
    {
        var timeZone = TimeZoneInfo.FindSystemTimeZoneById(plan.TimeZoneId);
        var cron = new CronExpression(plan.CronExpression)
        {
            TimeZone = timeZone
        };

        var cursor = fromUtc.AddSeconds(-1);
        for (var index = 0; index < maxCount; index++)
        {
            var next = cron.GetNextValidTimeAfter(cursor);
            if (!next.HasValue || next.Value > untilUtc)
            {
                yield break;
            }

            if (plan.StartAtUtc.HasValue && next.Value < plan.StartAtUtc.Value)
            {
                cursor = plan.StartAtUtc.Value.AddSeconds(-1);
                continue;
            }

            if (plan.EndAtUtc.HasValue && next.Value > plan.EndAtUtc.Value)
            {
                yield break;
            }

            yield return next.Value;
            cursor = next.Value.AddSeconds(1);
        }
    }

    private SchedulerPlanSummary MapPlan(SchedulerPlan plan)
    {
        return new SchedulerPlanSummary(
            plan.Id,
            plan.Name,
            plan.Description,
            plan.TargetKind,
            plan.TargetId,
            plan.TargetVersionId,
            plan.TargetNameSnapshot,
            plan.CronExpression,
            plan.CronDescription,
            plan.TimeZoneId,
            plan.MisfirePolicy,
            plan.IsEnabled && (mandates is null || plan.Mandate is not null),
            plan.StartAtUtc,
            plan.EndAtUtc,
            plan.NextPlannedFireAtUtc,
            plan.LastFiredAtUtc,
            plan.LastError,
            plan.UpdatedAtUtc) { DefinitionRevision = plan.DefinitionRevision, ProcessOptions = plan.TargetKind == SchedulerPlanTargetKind.Process ? SchedulerProcessInput.Read(plan.InputJson)?.Options : null };
    }

    private SchedulerPlanEditorModel MapEditor(SchedulerPlan plan)
    {
        return new SchedulerPlanEditorModel
        {
            Id = plan.Id,
            ExpectedDefinitionRevision = plan.DefinitionRevision,
            Name = plan.Name,
            Description = plan.Description,
            TargetKind = plan.TargetKind,
            TargetId = plan.TargetId,
            ProcessOptions = plan.TargetKind == SchedulerPlanTargetKind.Process ? SchedulerProcessInput.Read(plan.InputJson)?.Options : null,
            TargetVersionId = plan.TargetVersionId,
            CronExpression = plan.CronExpression,
            TimeZoneId = plan.TimeZoneId,
            MisfirePolicy = plan.MisfirePolicy,
            IsEnabled = mandates is null && plan.IsEnabled,
            StartAtUtc = plan.StartAtUtc,
            EndAtUtc = plan.EndAtUtc,
            InputJson = string.IsNullOrWhiteSpace(plan.InputJson) ? "{}" : SchedulerProcessInput.EditorInput(plan)
        };
    }

    private static string BuildTriggerKey(Guid planId)
    {
        return $"scheduler-plan-{planId:N}";
    }

    private static void EnsurePlanId(Guid planId)
    {
        if (planId == Guid.Empty)
        {
            throw new ArgumentException("Scheduler plan id is required.", nameof(planId));
        }
    }

    private static void ValidateEditor(SchedulerPlanEditorModel editor)
    {
        if (string.IsNullOrWhiteSpace(editor.Name))
        {
            throw new SchedulerPlanValidationException("Schedule name is required.");
        }

        if (editor.TargetId == Guid.Empty)
        {
            throw new SchedulerPlanValidationException("A workflow or process target is required.");
        }

        if (string.IsNullOrWhiteSpace(editor.TimeZoneId))
        {
            throw new SchedulerPlanValidationException("Schedule time zone is required.");
        }

        try
        {
            _ = TimeZoneInfo.FindSystemTimeZoneById(editor.TimeZoneId);
        }
        catch (Exception exception) when (exception is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            throw new SchedulerPlanValidationException(
                $"Schedule time zone '{editor.TimeZoneId}' is not a known time zone. Use an IANA id such as 'UTC' or 'Europe/Prague'.",
                exception);
        }

        if (string.IsNullOrWhiteSpace(editor.CronExpression) ||
            !CronExpression.IsValidExpression(editor.CronExpression))
        {
            throw new SchedulerPlanValidationException(
                $"CRON expression '{editor.CronExpression}' is not a valid Quartz CRON expression. Quartz expressions start with a seconds field, for example '0 0 9 ? * MON-FRI'.");
        }

        if (editor.EndAtUtc.HasValue &&
            editor.StartAtUtc.HasValue &&
            editor.EndAtUtc.Value <= editor.StartAtUtc.Value)
        {
            throw new SchedulerPlanValidationException("Schedule end time must be later than start time.");
        }

        try
        {
            _ = NormalizeJson(editor.InputJson);
        }
        catch (JsonException exception)
        {
            throw new SchedulerPlanValidationException("Schedule input must be a valid JSON document.", exception);
        }
    }

    private static string NormalizeJson(string? inputJson)
    {
        var normalized = string.IsNullOrWhiteSpace(inputJson) ? "{}" : inputJson.Trim();
        using var _ = JsonDocument.Parse(normalized);
        return normalized;
    }

    private static string ResolveDefaultTimeZoneId()
    {
        var localTimeZoneId = TimeZoneInfo.Local.Id;
        if (string.IsNullOrWhiteSpace(localTimeZoneId))
        {
            return "UTC";
        }

        if (localTimeZoneId.Contains('/', StringComparison.Ordinal))
        {
            return localTimeZoneId;
        }

        return TimeZoneInfo.TryConvertWindowsIdToIanaId(localTimeZoneId, out var ianaTimeZoneId)
            ? ianaTimeZoneId
            : "UTC";
    }

    private static List<string> BuildTimeZoneOptions()
    {
        return new[]
            {
                "UTC",
                ResolveDefaultTimeZoneId(),
                "America/New_York",
                "America/Chicago",
                "America/Denver",
                "America/Los_Angeles",
                "Europe/London",
                "Europe/Prague"
            }
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}

/// <summary>
/// A schedule request the owner rejected while validating it, before it resolved authority or saved anything.
/// </summary>
public sealed class SchedulerPlanValidationException(string message, Exception? innerException = null)
    : InvalidOperationException(message, innerException);

public sealed class QuartzCronDescriptionService : ICronDescriptionService
{
    private static readonly IReadOnlyDictionary<string, string> DayNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["SUN"] = "Sunday",
        ["MON"] = "Monday",
        ["TUE"] = "Tuesday",
        ["WED"] = "Wednesday",
        ["THU"] = "Thursday",
        ["FRI"] = "Friday",
        ["SAT"] = "Saturday"
    };

    public string Describe(string cronExpression, string timeZoneId)
    {
        if (!CronExpression.IsValidExpression(cronExpression))
        {
            throw new InvalidOperationException($"CRON expression '{cronExpression}' is not a valid Quartz CRON expression.");
        }

        _ = TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
        var fields = cronExpression.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (fields.Length < 6)
        {
            throw new InvalidOperationException("Quartz CRON expressions must include seconds, minutes, hours, day, month, and weekday fields.");
        }

        var seconds = fields[0];
        var minutes = fields[1];
        var hours = fields[2];
        var dayOfMonth = fields[3];
        var month = fields[4];
        var dayOfWeek = fields[5];

        var timeText = DescribeTime(seconds, minutes, hours);
        var dayText = DescribeDay(dayOfMonth, dayOfWeek);
        var monthText = month == "*" ? "every month" : $"in month field '{month}'";
        return $"{timeText} {dayText} {monthText} ({timeZoneId}).";
    }

    private static string DescribeTime(string seconds, string minutes, string hours)
    {
        var secondText = seconds == "0" ? string.Empty : $" at second {seconds}";
        if (IsEveryInterval(minutes, out var minuteInterval) && hours == "*")
        {
            return $"Every {minuteInterval} minutes{secondText}";
        }

        if (IsEveryInterval(hours, out var hourInterval) && minutes == "0")
        {
            return $"Every {hourInterval} hours{secondText}";
        }

        if (int.TryParse(hours, NumberStyles.Integer, CultureInfo.InvariantCulture, out var hour) &&
            int.TryParse(minutes, NumberStyles.Integer, CultureInfo.InvariantCulture, out var minute))
        {
            return $"At {hour:00}:{minute:00}{secondText}";
        }

        if (hours == "*" && int.TryParse(minutes, NumberStyles.Integer, CultureInfo.InvariantCulture, out var exactMinute))
        {
            return $"At minute {exactMinute:00} of every hour{secondText}";
        }

        return $"At hour field '{hours}' and minute field '{minutes}'{secondText}";
    }

    private static string DescribeDay(string dayOfMonth, string dayOfWeek)
    {
        if ((dayOfMonth == "*" || dayOfMonth == "?") &&
            (dayOfWeek == "*" || dayOfWeek == "?"))
        {
            return "every day";
        }

        if ((dayOfMonth == "*" || dayOfMonth == "?") &&
            !string.IsNullOrWhiteSpace(dayOfWeek))
        {
            return $"on {DescribeDayOfWeek(dayOfWeek)}";
        }

        if (dayOfWeek == "?")
        {
            return $"on day {dayOfMonth}";
        }

        return $"on day field '{dayOfMonth}' and weekday field '{dayOfWeek}'";
    }

    private static string DescribeDayOfWeek(string value)
    {
        if (value.Contains('-', StringComparison.Ordinal))
        {
            var parts = value.Split('-', 2, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 2 &&
                DayNames.TryGetValue(parts[0], out var start) &&
                DayNames.TryGetValue(parts[1], out var end))
            {
                return $"{start} through {end}";
            }
        }

        if (value.Contains(',', StringComparison.Ordinal))
        {
            return string.Join(
                ", ",
                value.Split(',', StringSplitOptions.RemoveEmptyEntries)
                    .Select(part => DayNames.GetValueOrDefault(part.Trim(), part.Trim())));
        }

        return DayNames.GetValueOrDefault(value, value);
    }

    private static bool IsEveryInterval(string value, out int interval)
    {
        interval = 0;
        if (value.StartsWith("0/", StringComparison.Ordinal) ||
            value.StartsWith("*/", StringComparison.Ordinal))
        {
            return int.TryParse(value[2..], NumberStyles.Integer, CultureInfo.InvariantCulture, out interval) && interval > 0;
        }

        return false;
    }
}

public sealed class SchedulerTargetLauncher(
    IWorkflowLaunchService workflowLaunchService,
    IWorkflowRuntimeManager workflowRuntimeManager,
    Func<SchedulerProcessTargets>? processes = null,
    ISchedulerMandatePolicy? mandates = null,
    IWorkflowScheduledAuthorityPolicy? schedules = null) : ISchedulerTargetLauncher
{
    private const string WorkflowEventInlineJsonPropertyName = "inlineJson";
    private const string WorkflowNoMessagesPropertyName = "noMessages";
    private const string WorkflowRoutePropertyName = "route";
    private const string WorkflowSummaryPropertyName = "summary";

    public async Task<SchedulerTargetLaunchResult> LaunchAsync(
        SchedulerPlan plan,
        SchedulerTargetLaunchContext context,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(context);
        if (plan.Id != context.PlanId)
        {
            throw new ArgumentException(
                $"Scheduler launch context plan id '{context.PlanId:D}' does not match plan '{plan.Id:D}'.",
                nameof(context));
        }

        if (mandates is not null && context.MayLaunch) {
            if (context.StructureAuthority?.SchedulerAuthority is not { } source || schedules is null ||
                source.PlanId != plan.Id || source.FireAdmissionId != context.PlanRunId) {
                throw new UnauthorizedAccessException("A shared background launch requires its authorized schedule occurrence.");
            }
            await schedules.RequireCurrentAsync(source, cancellationToken);
        }
        return plan.TargetKind switch
        {
            SchedulerPlanTargetKind.Process => await (processes?.Invoke() ?? throw new SchedulerPlanValidationException("The process scheduler is unavailable.")).LaunchAsync(plan, context, cancellationToken),
            SchedulerPlanTargetKind.Workflow => await LaunchWorkflowAsync(plan, context, cancellationToken),
            _ => throw new InvalidOperationException($"Scheduler target kind '{plan.TargetKind}' is not supported.")
        };
    }

    private async Task<SchedulerTargetLaunchResult> LaunchWorkflowAsync(
        SchedulerPlan plan,
        SchedulerTargetLaunchContext context,
        CancellationToken cancellationToken) {
        WorkflowRunSnapshot? run = context.PreparedRunId is { } prepared
            ? await workflowRuntimeManager.GetRunAsync(prepared, cancellationToken) : null;
        if (run is not null) {
            RequireExactRun(run, plan, context);
        } else {
            if (!context.MayLaunch) {
                throw new SchedulerTargetLaunchException("The saved schedule is disabled or deleted; its unaccepted fire cannot launch.",
                    SchedulerPlanRunRetryCategory.SchedulerFailure, SchedulerPlanRunRoutes.Failed);
            }
            var workflowId = new WorkflowId(plan.TargetId);
            WorkflowDefinitionSelection selection = plan.TargetVersionId.HasValue
                ? new WorkflowDefinitionSelection.ExactSavedVersion(workflowId, new(plan.TargetVersionId.Value))
                : new WorkflowDefinitionSelection.LatestActive(workflowId);
            var launchResult = await workflowLaunchService.LaunchAsync(new WorkflowLaunchIntent(
                selection, WorkflowLaunchMode.Production,
                new WorkflowLaunchOrigin.SchedulerPlanRun(context.PlanId, context.PlanRunId, context.SchedulerFireId,
                    context.FiredAtUtc, context.CorrelationId) {
                    PreparedRunId = context.PreparedRunId,
                    StructureAuthority = context.StructureAuthority
                },
                plan.InputJson, WorkflowLaunchCompletionPolicy.WaitForStopped,
                new WorkflowLaunchIdempotency.CallerSupplied(context.IdempotencyKey)), cancellationToken);
            run = launchResult.Run;
            RequireExactRun(run, plan, context);
            if (launchResult.ObservationException is { } observationFailure) {
                return ObservationPending(run, observationFailure);
            }
            if (launchResult.ReceiptObservationException is { } receiptFailure) {
                return ObservationPending(run, receiptFailure);
            }
        }

        IReadOnlyList<WorkflowEventRecord> events;
        try {
            events = await workflowRuntimeManager.ListEventsAsync(run.RunId, cancellationToken);
        } catch (Exception exception) {
            return ObservationPending(run, exception);
        }
        var routeResult = ResolveWorkflowRouteResult(events);
        if (run.State == WorkflowRunState.WaitingForInput) {
            return new(SchedulerPlanTargetKind.Workflow, run.RunId.Value, run.State.ToString(),
                string.IsNullOrWhiteSpace(run.Summary) ? $"Workflow run '{run.RunId.Value:D}' is waiting for approval." : run.Summary,
                SchedulerPlanRunDispatchStatus.WaitingForApproval, SchedulerPlanRunRoutes.WaitingForApproval,
                SchedulerPlanRunRetryCategory.WorkflowWaitingForApproval) { WorkflowState = run.State, RequiresObservation = true };
        }
        if (run.State == WorkflowRunState.Failed) {
            var failureSummary = ResolveWorkflowFailureSummary(events, run.Summary);
            throw new SchedulerTargetLaunchException($"Workflow run '{run.RunId.Value:D}' failed: {failureSummary}",
                SchedulerPlanRunRetryClassifier.ClassifyWorkflowFailure(failureSummary), SchedulerPlanRunRoutes.Failed,
                run.RunId.Value, SchedulerPlanTargetKind.Workflow);
        }
        return new(SchedulerPlanTargetKind.Workflow, run.RunId.Value,
            routeResult.IsNoMessages ? SchedulerPlanRunDispatchStatus.NoMessages.ToString() : run.State.ToString(),
            routeResult.IsNoMessages ? ResolveNoMessagesSummary(routeResult.Summary) : !string.IsNullOrWhiteSpace(routeResult.Summary)
                ? routeResult.Summary : string.IsNullOrWhiteSpace(run.Summary) ? $"Started workflow run '{run.RunId.Value:D}'." : run.Summary,
            routeResult.IsNoMessages ? SchedulerPlanRunDispatchStatus.NoMessages : SchedulerPlanRunDispatchStatus.Dispatched,
            routeResult.Route, routeResult.IsNoMessages ? SchedulerPlanRunRetryCategory.NoAction : SchedulerPlanRunRetryCategory.None) {
            WorkflowState = run.State,
            RequiresObservation = run.State is not (WorkflowRunState.Completed or WorkflowRunState.Cancelled)
        };
    }

    private static void RequireExactRun(WorkflowRunSnapshot run, SchedulerPlan plan, SchedulerTargetLaunchContext context) {
        if (context.PreparedRunId is null) {
            return;
        }
        if (run.RunId != context.PreparedRunId || run.WorkflowId.Value != plan.TargetId || run.VersionId.Value != plan.TargetVersionId ||
            run.Origin is not WorkflowLaunchOrigin.SchedulerPlanRun origin || origin.PlanId != context.PlanId ||
            origin.PlanRunId != context.PlanRunId || origin.FireId != context.SchedulerFireId || origin.FiredAtUtc != context.FiredAtUtc) {
            throw new InvalidOperationException("The saved Scheduler Workflow run does not match its prepared fire origin and version.");
        }
    }

    private static SchedulerTargetLaunchResult ObservationPending(WorkflowRunSnapshot run, Exception exception) => new(
        SchedulerPlanTargetKind.Workflow, run.RunId.Value, run.State.ToString(),
        $"Workflow run '{run.RunId.Value:D}' was accepted; its latest result observation is pending.",
        SchedulerPlanRunDispatchStatus.ObservationPending, SchedulerPlanRunRoutes.Processed,
        SchedulerPlanRunRetryCategory.TransientExternalFailure) {
        WorkflowState = run.State,
        RequiresObservation = true,
        ObservationException = exception
    };

    private static SchedulerWorkflowRouteLaunchResult ResolveWorkflowRouteResult(IReadOnlyList<WorkflowEventRecord> events)
    {
        foreach (var workflowEvent in events
                     .Reverse()
                     .Where(item => item.Kind is WorkflowEventKind.Output or WorkflowEventKind.ExecutorCompleted))
        {
            if (!TryResolveEventInlineJson(workflowEvent, out var payloadJson) ||
                !TryReadWorkflowRoutePayload(payloadJson, out var route, out var summary, out var isNoMessages))
            {
                continue;
            }

            return new SchedulerWorkflowRouteLaunchResult(
                string.IsNullOrWhiteSpace(route) ? SchedulerPlanRunRoutes.Processed : route,
                summary,
                isNoMessages);
        }

        return SchedulerWorkflowRouteLaunchResult.Processed;
    }

    private static bool TryResolveEventInlineJson(
        WorkflowEventRecord workflowEvent,
        out string payloadJson)
    {
        payloadJson = string.Empty;
        if (string.IsNullOrWhiteSpace(workflowEvent.PayloadJson))
        {
            return false;
        }

        try
        {
            using var document = JsonDocument.Parse(workflowEvent.PayloadJson);
            if (document.RootElement.ValueKind == JsonValueKind.Object &&
                document.RootElement.TryGetProperty(WorkflowEventInlineJsonPropertyName, out var inlineJson) &&
                inlineJson.ValueKind == JsonValueKind.String)
            {
                payloadJson = inlineJson.GetString() ?? string.Empty;
                return !string.IsNullOrWhiteSpace(payloadJson);
            }

            payloadJson = workflowEvent.PayloadJson;
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool TryReadWorkflowRoutePayload(
        string payloadJson,
        out string route,
        out string summary,
        out bool isNoMessages)
    {
        route = string.Empty;
        summary = string.Empty;
        isNoMessages = false;
        if (string.IsNullOrWhiteSpace(payloadJson))
        {
            return false;
        }

        try
        {
            using var document = JsonDocument.Parse(payloadJson);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            if (document.RootElement.TryGetProperty(WorkflowSummaryPropertyName, out var summaryElement) &&
                summaryElement.ValueKind == JsonValueKind.String)
            {
                summary = summaryElement.GetString() ?? string.Empty;
            }

            if (document.RootElement.TryGetProperty(WorkflowRoutePropertyName, out var routeElement) &&
                routeElement.ValueKind == JsonValueKind.String)
            {
                route = routeElement.GetString() ?? string.Empty;
                // Project Structure outputs also carry a UI navigation route, not a Scheduler outcome.
                if (route.StartsWith('/')) {
                    route = string.Empty;
                }
            }

            if (document.RootElement.TryGetProperty(WorkflowNoMessagesPropertyName, out var noMessagesElement) &&
                noMessagesElement.ValueKind is JsonValueKind.True or JsonValueKind.False &&
                noMessagesElement.GetBoolean())
            {
                route = SchedulerPlanRunRoutes.NoMessages;
                isNoMessages = true;
                return true;
            }

            if (string.Equals(route, SchedulerPlanRunRoutes.NoMessages, StringComparison.Ordinal))
            {
                isNoMessages = true;
            }

            return !string.IsNullOrWhiteSpace(route) || !string.IsNullOrWhiteSpace(summary);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static string ResolveNoMessagesSummary(string summary)
        => string.IsNullOrWhiteSpace(summary)
            ? "No unprocessed Office365 email matched the configured address."
            : summary;

    private static string ResolveWorkflowFailureSummary(
        IReadOnlyList<WorkflowEventRecord> events,
        string runSummary)
    {
        var failureSummary = events
            .Reverse()
            .FirstOrDefault(item => item.Kind is WorkflowEventKind.Error or WorkflowEventKind.ExecutorFailed)
            ?.Message;
        if (!string.IsNullOrWhiteSpace(failureSummary))
        {
            return failureSummary;
        }

        return string.IsNullOrWhiteSpace(runSummary)
            ? "Workflow failed without an error summary."
            : runSummary;
    }

    private sealed record SchedulerWorkflowRouteLaunchResult(
        string Route,
        string Summary,
        bool IsNoMessages)
    {
        public static SchedulerWorkflowRouteLaunchResult Processed { get; } = new(
            SchedulerPlanRunRoutes.Processed,
            string.Empty,
            false);
    }
}

public interface ISchedulerPlannerRunDispatcher
{
    Task DispatchAsync(
        SchedulerPlanFireRequest request,
        CancellationToken cancellationToken = default);
}

public sealed record SchedulerPlanFireRequest(
    Guid PlanId,
    Guid SchedulerFireId,
    Guid? CorrelationId,
    DateTimeOffset FiredAtUtc,
    DateTimeOffset? NextPlannedFireAtUtc) {
    public Guid? ExpectedDefinitionRevision { get; init; }
}

public sealed class SchedulerPlannerRunDispatcher(
    SchedulerFireAdmissionStore admissions,
    ISchedulerTargetLauncher targetLauncher,
    ILogger<SchedulerPlannerRunDispatcher> logger) : ISchedulerPlannerRunDispatcher {
    public async Task DispatchAsync(SchedulerPlanFireRequest request, CancellationToken cancellationToken = default) {
        var claim = await admissions.AcquireAsync(request, cancellationToken);
        if (claim is null) {
            return;
        }
        SchedulerTargetLaunchResult result;
        try {
            result = await targetLauncher.LaunchAsync(claim.Snapshot.ToPlan(),
                claim.Snapshot.ToContext(claim.PreparedRunId, claim.MayLaunch), cancellationToken);
        } catch (Exception exception) {
            try {
                await admissions.CompleteAsync(claim, null, exception, CancellationToken.None);
            } catch (Exception receiptFailure) {
                logger.LogError(receiptFailure, "Scheduler failure observation could not be saved for admission {AdmissionId}.", claim.Snapshot.PlanRunId);
            }
            throw;
        }
        await admissions.CompleteAsync(claim, result, null, CancellationToken.None);
        if (result.ObservationException is { } observationFailure) {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(observationFailure).Throw();
        }
    }
}
