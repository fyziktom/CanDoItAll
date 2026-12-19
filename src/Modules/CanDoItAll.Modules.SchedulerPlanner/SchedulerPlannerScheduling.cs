using System.Runtime.CompilerServices;
using CanDoItAll.Infrastructure.Persistence;
using CanDoItAll.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Quartz;
using Quartz.Extensibility;
using Quartz.Impl.Triggers;

namespace CanDoItAll.Modules.SchedulerPlanner;

public interface ISchedulerPlannerTriggerScheduler
{
    Task SynchronizeAsync(CancellationToken cancellationToken = default);

    Task SynchronizePlanAsync(
        Guid planId,
        CancellationToken cancellationToken = default);
}

public sealed class SchedulerPlannerTriggerScheduler(
    IDbContextFactory<SchedulerPlannerDbContext> dbContextFactory,
    ISchedulerFactory schedulerFactory,
    IClock clock,
    ILogger<SchedulerPlannerTriggerScheduler> logger) : ISchedulerPlannerTriggerScheduler
{
    private const string JobGroup = "candoitall-scheduler-planner";
    private const string TriggerGroup = "candoitall-scheduler-planner-runtime";
    private static readonly ConditionalWeakTable<ISchedulerFactory, SemaphoreSlim> ProjectionGates = new();
    private readonly SemaphoreSlim projectionGate = ProjectionGates.GetValue(schedulerFactory, static _ => new(1, 1));

    public Task SynchronizeAsync(CancellationToken cancellationToken = default)
        => ProjectAsync(() => SynchronizeAllCoreAsync(cancellationToken), cancellationToken);

    private async Task SynchronizeAllCoreAsync(CancellationToken cancellationToken)
    {
        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var plans = await dbContext.Set<SchedulerPlan>()
            .OrderBy(item => item.Name)
            .ToListAsync(cancellationToken);

        var scheduler = await schedulerFactory.GetScheduler(cancellationToken);
        var expectedJobKeys = plans
            .Select(item => BuildJobKey(item.Id))
            .ToHashSet();
        var existingJobKeys = await scheduler.GetJobKeys(GroupMatcher<JobKey>.GroupEquals(JobGroup), cancellationToken);
        foreach (var existingJobKey in existingJobKeys.Where(existingJobKey => !expectedJobKeys.Contains(existingJobKey)))
        {
            await scheduler.DeleteJob(existingJobKey, cancellationToken);
        }

        foreach (var plan in plans)
        {
            await SynchronizePlanAsync(dbContext, scheduler, plan, cancellationToken);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public Task SynchronizePlanAsync(Guid planId, CancellationToken cancellationToken = default)
        => ProjectAsync(() => SynchronizeOneCoreAsync(planId, cancellationToken), cancellationToken);

    private async Task ProjectAsync(Func<Task> project, CancellationToken cancellationToken) {
        await projectionGate.WaitAsync(cancellationToken);
        try {
            await project();
        } finally {
            projectionGate.Release();
        }
    }

    private async Task SynchronizeOneCoreAsync(
        Guid planId,
        CancellationToken cancellationToken = default)
    {
        if (planId == Guid.Empty)
        {
            throw new ArgumentException("Scheduler plan id is required.", nameof(planId));
        }

        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var scheduler = await schedulerFactory.GetScheduler(cancellationToken);
        var plan = await dbContext.Set<SchedulerPlan>()
            .SingleOrDefaultAsync(item => item.Id == planId, cancellationToken);
        if (plan is null)
        {
            await scheduler.DeleteJob(BuildJobKey(planId), cancellationToken);
            return;
        }

        await SynchronizePlanAsync(dbContext, scheduler, plan, cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    private async Task SynchronizePlanAsync(
        SchedulerPlannerDbContext dbContext,
        IScheduler scheduler,
        SchedulerPlan plan,
        CancellationToken cancellationToken)
    {
        var jobKey = BuildJobKey(plan.Id);
        var triggerKey = BuildTriggerKey(plan.Id);
        var projection = await PrepareProjectionAsync(dbContext, plan, jobKey, triggerKey, cancellationToken);

        if (await scheduler.Exists(jobKey, cancellationToken))
        {
            await scheduler.DeleteJob(jobKey, cancellationToken);
        }

        if (projection.Trigger is null) {
            plan.NextPlannedFireAtUtc = null;
            plan.UpdatedAtUtc = clock.GetUtcNow();
            logger.LogInformation("Scheduler plan {PlanId} has no runtime trigger. Projection={Projection}, Enabled={IsEnabled}.",
                plan.Id, projection.Kind, plan.IsEnabled);
            return;
        }

        var quartzTrigger = projection.Trigger;
        var job = JobBuilder.Create<SchedulerPlannerQuartzJob>()
            .WithIdentity(jobKey)
            .UsingJobData(SchedulerPlannerQuartzJob.PlanIdKey, plan.Id.ToString("N"))
            .UsingJobData(SchedulerPlannerQuartzJob.DefinitionRevisionKey, plan.DefinitionRevision.ToString("N"))
            .UsingJobData(SchedulerPlannerQuartzJob.SchedulerTriggerIdKey, plan.SchedulerTriggerId.ToString("N"))
            .UsingJobData(SchedulerPlannerQuartzJob.SchedulerTriggerKeyKey, plan.SchedulerTriggerKey)
            .RequestRecovery()
            .Build();

        await scheduler.ScheduleJob(job, quartzTrigger, cancellationToken: cancellationToken);

        plan.NextPlannedFireAtUtc = quartzTrigger.NextFireTimeUtc;
        plan.UpdatedAtUtc = clock.GetUtcNow();
        logger.LogInformation(
            "Projected scheduler plan {PlanId} into local Quartz runtime. Enabled={IsEnabled}, NextFireAtUtc={NextFireAtUtc}.",
            plan.Id,
            plan.IsEnabled,
            plan.NextPlannedFireAtUtc);
    }

    private async Task<SchedulerPlanProjection> PrepareProjectionAsync(SchedulerPlannerDbContext database, SchedulerPlan plan,
        JobKey jobKey, TriggerKey triggerKey, CancellationToken cancellationToken) {
        if (!plan.IsEnabled) {
            return new(SchedulerPlanProjectionKind.Disabled, null);
        }
        var trigger = BuildQuartzTrigger(plan, jobKey, triggerKey, clock.GetUtcNow());
        trigger.Validate();
        var latest = await database.Set<SchedulerPlanRun>().AsNoTracking().Where(row => row.PlanId == plan.Id)
            .OrderByDescending(row => row.FiredAtUtc).FirstOrDefaultAsync(cancellationToken);
        var admission = latest is null ? null : await database.Set<SchedulerFireAdmissionRecord>().AsNoTracking()
            .SingleOrDefaultAsync(row => row.Id == latest.Id, cancellationToken);
        return SchedulerPlanProjection.Prepare(plan, trigger, latest, admission, clock.GetUtcNow());
    }

    internal static IOperableTrigger BuildQuartzTrigger(
        SchedulerPlan plan,
        JobKey jobKey,
        TriggerKey triggerKey,
        DateTimeOffset now) {
        var start = plan.StartAtUtc ?? now;
        var misfire = plan.MisfirePolicy switch {
            SchedulerPlanMisfirePolicy.DoNothing => CronTriggerMisfireInstruction.DoNothing,
            SchedulerPlanMisfirePolicy.IgnoreMisfire => CronTriggerMisfireInstruction.IgnoreMisfires,
            SchedulerPlanMisfirePolicy.FireOnceNow => CronTriggerMisfireInstruction.FireAndProceed,
            _ => throw new ArgumentOutOfRangeException(nameof(plan.MisfirePolicy))
        };
        return new ProjectedCronTrigger {
            Key = triggerKey,
            JobKey = jobKey,
            StartTimeUtc = start,
            EndTimeUtc = plan.StartAtUtc.HasValue || plan.EndAtUtc >= start ? plan.EndAtUtc : null,
            CronExpression = new CronExpression(plan.CronExpression, TimeZoneInfo.FindSystemTimeZoneById(plan.TimeZoneId)),
            MisfireInstructionCode = (int)misfire
        };
    }

    // Quartz 4 skips past occurrences on initial scheduling. Preserve the projected cursor until misfire handling runs.
    private sealed class ProjectedCronTrigger : CronTriggerImpl {
        public override DateTimeOffset? ComputeFirstFireTimeUtc(ICalendar? calendar) {
            var next = GetFireTimeAfter(StartTimeUtc.AddSeconds(-1));
            while (next.HasValue && calendar is not null && !calendar.IsTimeIncluded(next.Value)) {
                next = GetFireTimeAfter(next);
            }

            NextFireTimeUtc = next;
            return next;
        }
    }

    private static JobKey BuildJobKey(Guid planId)
    {
        return new JobKey($"plan-{planId:N}", JobGroup);
    }

    private static TriggerKey BuildTriggerKey(Guid planId)
    {
        return new TriggerKey($"plan-{planId:N}", TriggerGroup);
    }
}

public sealed class SchedulerPlannerProjectionHostedService(
    IServiceScopeFactory scopeFactory,
    ILogger<SchedulerPlannerProjectionHostedService> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var triggerScheduler = scope.ServiceProvider.GetRequiredService<ISchedulerPlannerTriggerScheduler>();
        await triggerScheduler.SynchronizeAsync(cancellationToken);
        logger.LogInformation("SchedulerPlanner projected saved plans into the local Quartz runtime.");
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }
}

[DisallowConcurrentExecution]
public sealed class SchedulerPlannerQuartzJob(
    ISchedulerPlannerRunDispatcher dispatcher,
    ILogger<SchedulerPlannerQuartzJob> logger) : IJob
{
    public const string PlanIdKey = "CanDoItAll.SchedulerPlanner.PlanId";
    public const string DefinitionRevisionKey = "CanDoItAll.SchedulerPlanner.DefinitionRevision";
    public const string SchedulerTriggerIdKey = "CanDoItAll.SchedulerPlanner.TriggerId";
    public const string SchedulerTriggerKeyKey = "CanDoItAll.SchedulerPlanner.TriggerKey";

    public async ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken) {
        var planId = ParseRequiredGuid(context.MergedJobDataMap.GetString(PlanIdKey), PlanIdKey);
        var fireRequest = new SchedulerPlanFireRequest(
            planId,
            Guid.NewGuid(),
            Guid.NewGuid(),
            context.FireTimeUtc,
            context.NextFireTimeUtc) {
            ExpectedDefinitionRevision = ParseRequiredGuid(context.MergedJobDataMap.GetString(DefinitionRevisionKey), DefinitionRevisionKey)
        };

        try
        {
            await dispatcher.DispatchAsync(fireRequest, cancellationToken);
        }
        catch (Exception exception)
        {
            logger.LogError(
                exception,
                "SchedulerPlanner Quartz job failed for plan {PlanId} fired at {FiredAtUtc}.",
                fireRequest.PlanId,
                fireRequest.FiredAtUtc);
            throw;
        }
    }

    private static Guid ParseRequiredGuid(string? value, string key)
    {
        if (Guid.TryParseExact(value, "N", out var parsed))
        {
            return parsed;
        }

        throw new InvalidOperationException($"SchedulerPlanner Quartz job data '{key}' is missing or invalid.");
    }
}
