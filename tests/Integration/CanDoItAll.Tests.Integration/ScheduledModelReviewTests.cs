using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Workflows.Abstractions;
using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Processes.Application;
using CanDoItAll.Processes.Contracts;
using CanDoItAll.Processes.Projections;
using CanDoItAll.Tests.Support;
using CanDoItAll.Modules.AgentFramework;
using CanDoItAll.Modules.SchedulerPlanner;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CanDoItAll.Tests.Integration.AgentFramework;

public sealed class ScheduledModelReviewTests {
    [Fact]
    public async Task Process_review_resolves_the_publication_and_excludes_unadmitted_schedules() {
        const string key = "project-structure-note-writeback";
        await using var app = await TestApplication.CreateAsync(new TestHarnessOptions());
        await using var scope = app.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var profile = services.GetRequiredService<ICanonicalRuntimeDatabase>().Profile.Profile.Id;
        var authoring = services.GetRequiredService<ProcessAuthoringWorkspace>();
        var baseline = await authoring.ReadAsync(ProcessWorkspaceShellScope.Global, new(key), default);
        var content = ProcessAuthoringCodec.Read(ProcessAuthoringCodec.Write(baseline.Content));
        var provider = Guid.NewGuid();
        content.Definition.Steps.Add(new() {
            Key = "classify", Title = "Classify", StepKind = "Decision",
            ModelDecision = new(provider, "reviewed-model", ProcessDecisionProtocol.StructuredChat, "Is it ready?"),
            BranchOutcomes = [new() { Key = "yes" }, new() { Key = "no" }, new() { Key = "uncertain" }]
        });
        var published = await authoring.CommitAsync(baseline, Guid.NewGuid(), ProcessAuthoringCodec.Hash("scheduled-review"),
            content, ProcessAuthoringLifecycle.Published, true, null, default);
        Assert.Equal(ProcessAuthoringOutcome.Accepted, published.Outcome);

        var plan = await services.GetRequiredService<ISchedulerPlannerService>().SavePlanAsync(new() {
            Name = "Weekly check", IsEnabled = false, TargetKind = SchedulerPlanTargetKind.Process,
            TargetId = ProcessDefinitionCatalogProjectionService.CreateDefinitionId(new(key)).Value,
            StructureAuthority = await services.GetRequiredService<IWorkflowStructureAuthorityFactory>()
                .CaptureLocalOperatorAsync(WorkflowStructureOperatorSurface.UserInterface)
        });
        var source = services.GetRequiredService<IScheduledModelReviewSource>();
        var result = await source.ReadProcessesAsync(profile, default);
        Assert.False(result.Incomplete);
        var use = Assert.Single(result.Uses, item => item.Id == plan.Id);
        Assert.Equal(provider, use.Process.Target.ProviderProfileId);
        Assert.Equal("reviewed-model", use.Process.Target.Model);
        Assert.Equal(DecisionProtocol.StructuredChat, use.Process.Target.Protocol);
        Assert.False(use.Enabled);

        await using var context = await services.GetRequiredService<IDbContextFactory<SchedulerPlannerDbContext>>().CreateDbContextAsync();
        var entity = await context.Set<SchedulerPlan>().SingleAsync(saved => saved.Id == plan.Id);
        entity.StructureAuthorityJson = null;
        await context.SaveChangesAsync();
        var rejected = await source.ReadProcessesAsync(profile, default);
        Assert.True(rejected.Incomplete);
        Assert.DoesNotContain(rejected.Uses, item => item.Id == plan.Id);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => source.ReadProcessesAsync(Guid.NewGuid(), default));
    }

    [Fact]
    public async Task Scheduled_workflow_scan_keeps_pins_skips_processes_and_refuses_another_database() {
        await using var host = await ApiTestHost.CreateAsync(true, useInMemoryDatabase: true);
        using var scope = host.App.Services.CreateScope();
        var services = scope.ServiceProvider;
        var profile = services.GetRequiredService<ICanonicalRuntimeDatabase>().Profile.Profile.Id;
        var source = services.GetRequiredService<IScheduledModelReviewSource>();
        var workflow = Guid.NewGuid();
        SchedulerPlan Plan(SchedulerPlanTargetKind kind, Guid? version) => new() {
            Name = "Schedule", SchedulerTriggerId = Guid.NewGuid(), DefinitionRevision = Guid.NewGuid(),
            TargetKind = kind, TargetId = workflow, TargetVersionId = version, IsEnabled = false
        };
        var pinned = Plan(SchedulerPlanTargetKind.Workflow, Guid.NewGuid());
        var active = Plan(SchedulerPlanTargetKind.Workflow, null);
        var process = Plan(SchedulerPlanTargetKind.Process, null);
        await using var context = await services.GetRequiredService<IDbContextFactory<SchedulerPlannerDbContext>>().CreateDbContextAsync();
        context.AddRange(pinned, active, process);
        await context.SaveChangesAsync();
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => source.ReadAsync(Guid.NewGuid(), default));
        var targets = await source.ReadAsync(profile, default);
        var target = Assert.Single(targets, item => item.Id == pinned.Id);
        Assert.Equal(pinned.DefinitionRevision, target.Revision);
        Assert.Equal(pinned.TargetVersionId, target.Version?.Value);
        Assert.Equal(workflow, target.Workflow.Value);
        Assert.False(target.Enabled);
        Assert.Null(Assert.Single(targets, item => item.Id == active.Id).Version);
        Assert.DoesNotContain(targets, item => item.Id == process.Id);
    }
}
