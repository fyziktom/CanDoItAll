using CanDoItAll.Modules.Projects;
using CanDoItAll.Processes.Abstractions;
using CanDoItAll.Processes.Application;
using CanDoItAll.Processes.Builder;
using CanDoItAll.Processes.Persistence;
using CanDoItAll.Processes.Projections;
using CanDoItAll.Processes.Runtime;
using CanDoItAll.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace CanDoItAll.Tests.Integration.Processes;

public sealed partial class ProcessProjectAdmissionPersistenceTests {
    [Fact]
    public async Task Previous_teams_are_paged_by_exact_definition_project_and_lifetime_and_reuse_only_agent_identities() {
        await using var application = await TestApplication.CreateAsync();
        await using var scope = application.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var original = await CreateProjectAsync(services);
        var foreign = await CreateProjectAsync(services);
        var definition = ProcessDefinitionId.New();
        var agentId = Guid.NewGuid();
        var coordinator = Coordinator(services);
        await using var owner = Context(services);
        var unit = new EfProcessRuntimeUnitOfWork(owner, coordinatedTransaction: coordinator, projectAdmissionPolicy: Policy(services, coordinator));
        var records = new EfProcessRunRecordStore(owner);
        var sequence = 0L;

        async Task<ProcessRunId> SaveRunAsync(ProcessProjectAdmission? admission, ProcessDefinitionId definitionId,
            Guid? projectedProject, bool hasAgent = true) {
            var initial = ProcessProjectAdmissionFixture.Initial(admission);
            var plan = initial.InitialPlan! with { Definition = initial.InitialPlan.Definition with { DefinitionId = definitionId } };
            plan = plan with { PlanHash = ProcessPlanHasher.Compute(plan) };
            var state = initial.OriginalState with { PlanHash = plan.PlanHash };
            var assignment = Assert.Single(initial.InitialAssignments!) with {
                ExecutorId = agentId.ToString("D"), ExecutorDisplayName = "Historical display", Prompt = "Historical private prompt",
                AssignmentReason = "Historical private reason", LaunchVariables = new Dictionary<string, string> { ["OutputFolder"] = "old-private-folder" }
            };
            if (!hasAgent) {
                var workflow = Guid.NewGuid();
                assignment = assignment with {
                    ExecutorKind = ProcessLaunchExecutorKinds.Workflow, ExecutorId = workflow.ToString("D"),
                    WorkflowBinding = new(new(workflow), new(Guid.NewGuid()))
                };
            }
            var created = await unit.CommitAsync(initial with {
                OriginalState = state, Mutation = initial.Mutation with { State = state }, InitialPlan = plan,
                InitialAssignments = [assignment]
            });
            Assert.True(created.Succeeded);
            Assert.True((await unit.CommitAsync(ProcessProjectAdmissionFixture.Cancel(created.State))).Succeeded);
            var ended = ProcessProjectAdmissionFixture.Now.AddMinutes(++sequence);
            Assert.True(await records.UpsertSeedAsync(new(new(state.RunId, state.RootRunId, null, state.PlanId, definitionId, plan.Definition.VersionId,
                projectedProject), ProcessRunDisposition.Cancelled, ended, sequence, 2, ended)));
            return state.RunId;
        }

        var retired = await SaveRunAsync(original, definition, original.ProjectId);
        await new ProjectLifecycleTestDriver(services).DeleteAsync(original.ProjectId);
        Assert.True((await services.GetRequiredService<ProjectsService>().CreateAsync(original.ProjectId, new() { Name = "Team history successor" })).IsSuccess);
        var renewed = Assert.IsType<ProjectWriteAdmission>(await services.GetRequiredService<ProjectWriteAdmissionService>().CaptureAsync(original.ProjectId));
        var current = new ProcessProjectAdmission(renewed.DatabaseProfileId, renewed.ProjectId, renewed.LifetimeId);
        Assert.NotEqual(current.LifetimeId, original.LifetimeId);
        var inProject = await SaveRunAsync(current, definition, current.ProjectId);
        var globals = new List<ProcessRunId>();
        for (var index = 0; index < 31; index++) {
            globals.Add(await SaveRunAsync(null, definition, null));
        }
        var otherDefinition = await SaveRunAsync(current, ProcessDefinitionId.New(), current.ProjectId);
        var foreignRun = await SaveRunAsync(foreign, definition, foreign.ProjectId);
        var unadmittedProjectRun = await SaveRunAsync(null, definition, current.ProjectId);
        var partiallyProjected = await SaveRunAsync(current, definition, null);
        var workflowOnly = await SaveRunAsync(current, definition, current.ProjectId, hasAgent: false);

        await using var reader = Context(services);
        var history = new ProcessTeamHistory(new EfProcessRunRecordStore(reader), new EfProcessRuntimeStepAssignmentStore(reader), Policy(services, coordinator));
        var first = await history.ListAsync(definition, null, null);
        Assert.Equal(globals.AsEnumerable().Reverse().Take(30), first.Teams.Select(team => team.RunId));
        var second = await history.ListAsync(definition, null, null, Assert.IsType<ProcessRunRecordCursor>(first.NextCursor));
        Assert.Equal(globals[0], Assert.Single(second.Teams).RunId);
        Assert.Null(second.NextCursor);
        var projected = await history.ListAsync(definition, current.ProjectId, current);
        Assert.Equal(inProject, Assert.Single(projected.Teams).RunId);
        Assert.Null(projected.NextCursor);
        await Assert.ThrowsAsync<ProjectWriteAdmissionRejectedException>(() =>
            history.ListAsync(definition, current.ProjectId, new(Guid.NewGuid(), current.ProjectId, current.LifetimeId)));
        await Assert.ThrowsAsync<ProjectWriteAdmissionRejectedException>(() => history.ListAsync(definition, original.ProjectId, original));
        await Assert.ThrowsAsync<ProjectWriteAdmissionRejectedException>(() => history.ReadAsync(retired, definition, original.ProjectId, original));
        await Assert.ThrowsAsync<InvalidOperationException>(() => history.ListAsync(definition, current.ProjectId, null));
        await Assert.ThrowsAsync<InvalidOperationException>(() => history.ListAsync(definition, null, current));
        await Assert.ThrowsAsync<InvalidOperationException>(() => history.ListAsync(definition, current.ProjectId, foreign));
        foreach (var excluded in new[] { retired, globals[0], otherDefinition, foreignRun, unadmittedProjectRun, partiallyProjected, workflowOnly }) {
            await Assert.ThrowsAsync<InvalidOperationException>(() => history.ReadAsync(excluded, definition, current.ProjectId, current));
        }
        await Assert.ThrowsAsync<InvalidOperationException>(() => history.ReadAsync(inProject, definition, null, null));
        await Assert.ThrowsAsync<InvalidOperationException>(() => history.ReadAsync(partiallyProjected, definition, null, null));
        var team = Assert.Single(await history.ReadAsync(inProject, definition, current.ProjectId, current));
        Assert.Equal(new ProcessLaunchExecutorOverride("execute", "role", ProcessLaunchExecutorKinds.Agent, agentId.ToString("D"),
            string.Empty, $"Reused team from run {inProject.Value:D}."), team);
    }
}
