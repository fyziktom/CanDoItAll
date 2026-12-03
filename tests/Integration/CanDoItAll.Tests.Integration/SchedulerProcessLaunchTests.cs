using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Workflows.Abstractions;
using CanDoItAll.Modules.Processes;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.SchedulerPlanner;
using CanDoItAll.Processes.Abstractions;
using CanDoItAll.Processes.Application;
using CanDoItAll.Processes.Contracts;
using CanDoItAll.Processes.Projections;
using CanDoItAll.Processes.Runtime;
using CanDoItAll.Processes.Templates;
using CanDoItAll.Tests.Integration.Processes;
using CanDoItAll.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CanDoItAll.Tests.Integration;

public sealed class SchedulerProcessLaunchTests {
    [Theory]
    [InlineData(ProcessStaffingMode.Algorithmic, false)]
    [InlineData(ProcessStaffingMode.HrReviewed, false)]
    [InlineData(ProcessStaffingMode.HrReviewed, true)]
    public async Task Operator_process_fires_have_independent_intents_and_check_the_authorizer_after_review(ProcessStaffingMode mode, bool revoke) {
        const string definition = "project-structure-note-writeback";
        var reviewer = new Reviewer();
        await using var app = await TestApplication.CreateAsync(new TestHarnessOptions {
            ConfigureServices = services => services.AddSingleton<IProcessStaffingHrReviewer>(reviewer)
        });
        await using var scope = app.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var project = Guid.NewGuid();
        Assert.True((await services.GetRequiredService<ProjectsService>().CreateAsync(project, new() { Name = "Periodic benefit claims" })).IsSuccess);
        var (_, selected) = await ProcessTeamHistoryLaunchTests.CreateDeliveryAgentsAsync(services.GetRequiredService<ISandboxWorkspaceStore>(),
            project, "structure-note-writer");
        reviewer.Agent = selected.Id;
        var authoring = services.GetRequiredService<ProcessAuthoringWorkspace>();
        var baseline = await authoring.ReadAsync(ProcessWorkspaceShellScope.ForProject(project), new(definition), default);
        var content = ProcessAuthoringCodec.Read(ProcessAuthoringCodec.Write(baseline.Content));
        content.Definition.DisplayName = "Monthly claims briefing";
        content.Definition.LaunchDriverActivations.Clear();
        content.Definition.Steps = [new() {
            Key = "review", Title = "Review incoming benefit claims", StepKind = "Work", Notes = "Write a summary of the claims.",
            OperationTargetScope = ProcessOperationContractNames.ManagedProcessArtifactsOnly,
            RoleAssignments = [new() { RoleKey = "structure-note-writer" }]
        }];
        content = content with { Guidance = new Dictionary<string, IReadOnlyList<ProcessTemplateExecutionGuidanceDocument>>() };
        content = await services.GetRequiredService<ProcessExecutableDefinitionResolver>().PinPublicationAsync(baseline, content, default);
        var publication = await authoring.CommitAsync(baseline, Guid.NewGuid(), ProcessAuthoringCodec.Hash("Monthly claims briefing"),
            content, ProcessAuthoringLifecycle.Published, true, null, default);
        Assert.Equal(ProcessAuthoringOutcome.Accepted, publication.Outcome);
        var schedules = services.GetRequiredService<ISchedulerPlannerService>();
        var editor = new SchedulerPlanEditorModel {
            Name = "Regular briefing", TargetKind = SchedulerPlanTargetKind.Process,
            TargetId = ProcessDefinitionCatalogProjectionService.CreateDefinitionId(new(definition)).Value,
            ProcessOptions = new(mode, ProjectId: project), InputJson = """{"department":"Claims"}"""
        };
        await Assert.ThrowsAsync<SchedulerPlanValidationException>(() => schedules.SavePlanAsync(editor));
        editor.StructureAuthority = await services.GetRequiredService<IWorkflowStructureAuthorityFactory>()
            .CaptureLocalOperatorAsync(WorkflowStructureOperatorSurface.UserInterface);
        var saved = await schedules.SavePlanAsync(editor);
        var reopened = await schedules.GetPlanEditorAsync(saved.Id);
        Assert.Equal(editor.ProcessOptions, reopened.ProcessOptions);
        Assert.Equal(editor.InputJson, reopened.InputJson);
        var dispatcher = services.GetRequiredService<ISchedulerPlannerRunDispatcher>();
        var fire = new SchedulerPlanFireRequest(saved.Id, Guid.NewGuid(), Guid.NewGuid(), DateTimeOffset.UtcNow, null);
        var delivery = dispatcher.DispatchAsync(fire);
        if (mode == ProcessStaffingMode.HrReviewed) {
            try {
                var entered = await Task.WhenAny(delivery, reviewer.Entered.Task).WaitAsync(TimeSpan.FromSeconds(60));
                if (entered == delivery) {
                    await delivery;
                }
                Assert.True(reviewer.Entered.Task.IsCompleted);
                if (revoke) {
                    await schedules.SetPlanEnabledAsync(saved.Condition, false);
                }
            } finally {
                reviewer.Resume.TrySetResult();
            }
        }
        await using var db = await services.GetRequiredService<IDbContextFactory<SchedulerPlannerDbContext>>().CreateDbContextAsync();
        var preparations = services.GetRequiredService<IProcessPreparedLaunchStore>();
        if (revoke) {
            await Assert.ThrowsAsync<ProcessLaunchAuthorityRejectedException>(() => delivery);
            var rejected = await db.Set<SchedulerPlanRun>().AsNoTracking().SingleAsync(item => item.PlanId == saved.Id);
            Assert.Null(rejected.TargetRunId);
            Assert.Null((await preparations.FindByIntentAsync(new(rejected.Id)))?.AcceptedAtUtc);
            Assert.Equal(1, reviewer.Calls);
            return;
        }
        await delivery;
        await dispatcher.DispatchAsync(fire);
        var first = await db.Set<SchedulerPlanRun>().AsNoTracking().SingleAsync(item => item.PlanId == saved.Id);
        var firstPreparation = Assert.IsType<ProcessPreparedLaunchSnapshot>(await preparations.FindByIntentAsync(new(first.Id)));
        Assert.NotNull(firstPreparation.AcceptedAtUtc);
        Assert.Equal(mode, firstPreparation.Preparation.Request.StaffingMode);
        Assert.Equal(first.TargetRunId, firstPreparation.Preparation.InitialCommit.Mutation.State.RunId.Value);
        Assert.Equal(mode == ProcessStaffingMode.HrReviewed ? 1 : 0, reviewer.Calls);
        if (mode == ProcessStaffingMode.HrReviewed) {
            Assert.Equal(selected.Id.ToString("D"), Assert.Single(firstPreparation.Preparation.Review.Steps).ExecutorId);
        }
        var previous = firstPreparation.Preparation.InitialCommit.Mutation.State.RunId;
        var runtime = Assert.IsType<ProcessRuntimeStateSnapshot>(await services.GetRequiredService<IProcessRuntimeStateStore>().LoadAsync(previous));
        var ended = await services.GetRequiredService<IProcessRuntimeUnitOfWork>().CommitAsync(ProcessProjectAdmissionFixture.Cancel(runtime));
        Assert.True(ended.Succeeded);
        var design = firstPreparation.Preparation.Review;
        Assert.True(await services.GetRequiredService<IProcessRunRecordStore>().UpsertSeedAsync(new(
            new(previous, runtime.RootRunId, null, runtime.PlanId, design.DefinitionId, design.DefinitionVersionId, project),
            ProcessRunDisposition.Cancelled, ended.State.UpdatedAtUtc, 1, 1, ended.State.UpdatedAtUtc)));
        var history = await services.GetRequiredService<SchedulerProcessTargets>().ChoicesAsync(editor.TargetId, project, null, default);
        Assert.Contains(history.Teams, team => team.Id == previous.Value);
        reopened.StructureAuthority = editor.StructureAuthority;
        reopened.ProcessOptions = reopened.ProcessOptions! with { PreviousTeamRunId = previous.Value };
        await schedules.SavePlanAsync(reopened);
        await dispatcher.DispatchAsync(new(saved.Id, Guid.NewGuid(), Guid.NewGuid(), fire.FiredAtUtc.AddDays(1), null));
        var runs = await db.Set<SchedulerPlanRun>().AsNoTracking().Where(item => item.PlanId == saved.Id).ToListAsync();
        Assert.Equal(2, runs.Count);
        Assert.All(runs, run => Assert.NotNull(run.TargetRunId));
        Assert.Equal(2, runs.Select(run => run.TargetRunId).Distinct().Count());
        var second = Assert.Single(runs, run => run.Id != first.Id);
        var next = Assert.IsType<ProcessPreparedLaunchSnapshot>(await preparations.FindByIntentAsync(new(second.Id)));
        Assert.Equal(previous, next.Preparation.Request.PreviousTeamRunId);
        Assert.Equal(mode == ProcessStaffingMode.HrReviewed ? 2 : 0, reviewer.Calls);
        if (mode == ProcessStaffingMode.Algorithmic) {
            await new ProjectLifecycleTestDriver(services).DeleteAsync(project);
            Assert.True((await services.GetRequiredService<ProjectsService>().CreateAsync(project, new() { Name = "Successor claims office" })).IsSuccess);
            var third = new SchedulerPlanFireRequest(saved.Id, Guid.NewGuid(), Guid.NewGuid(), fire.FiredAtUtc.AddDays(2), null);
            await Assert.ThrowsAsync<ProjectWriteAdmissionRejectedException>(() => dispatcher.DispatchAsync(third));
            var declined = await db.Set<SchedulerPlanRun>().AsNoTracking().SingleAsync(item => item.PlanId == saved.Id && item.Id != first.Id && item.Id != second.Id);
            Assert.Null(declined.TargetRunId);
            Assert.Null(await preparations.FindByIntentAsync(new(declined.Id)));
        }
    }

    private sealed class Reviewer : IProcessStaffingHrReviewer {
        public Guid Agent { get; set; }
        public int Calls { get; private set; }
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Resume { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<ProcessStaffingHrReview> ReviewAsync(ProcessLaunchPlanView plan, CancellationToken cancellationToken = default) {
            Calls++;
            Entered.TrySetResult();
            await Resume.Task.WaitAsync(TimeSpan.FromSeconds(60), cancellationToken);
            var step = Assert.Single(plan.Steps);
            Assert.Contains(step.StaffingCandidates, candidate => candidate.AgentId == Agent && candidate.IsReady);
            return new(HrAgentIdentity.AgentId, Guid.NewGuid(), [new(step.StepKey, Agent, "Selected for monthly claims review")]);
        }
    }
}
