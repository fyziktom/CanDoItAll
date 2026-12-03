using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.Processes.Application;
using CanDoItAll.Processes.Projections;
using CanDoItAll.Processes.Runtime;
using CanDoItAll.SharedKernel;
using CanDoItAll.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace CanDoItAll.Tests.Integration.Processes;

public sealed class ProcessTeamHistoryLaunchTests {
    [Fact]
    public async Task Preview_reuses_previous_agent_over_current_recommendation_accepts_one_manual_replacement_and_rechecks_revoked_rights() {
        const string definition = "project-structure-note-writeback";
        const string role = "structure-note-writer";
        const string read = "read-selected-node";
        const string write = "write-note-node";
        await using var app = await TestApplication.CreateAsync();
        await using var scope = app.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var project = Guid.NewGuid();
        Assert.True((await services.GetRequiredService<ProjectsService>().CreateAsync(project, new() { Name = "Claims review" })).IsSuccess);
        var task = await services.GetRequiredService<ProjectWorkbenchService>().CreateObjectAsync(project,
            new(ProjectObjectType.WorkItem, "Verify a claim", "", "Review the claim and attach the decision to this item.",
                ProjectWorkbenchGraphConventions.BuildProjectRootNodeKey(project), ObjectSubtype: ProjectObjectSubtypePolicy.Task));
        var store = services.GetRequiredService<ISandboxWorkspaceStore>();
        var (suggested, previous) = await CreateDeliveryAgentsAsync(store, project, role);
        var authority = await services.GetRequiredService<IProcessLaunchOperatorAuthoritySource>().CaptureUserInterfaceAsync(project);
        var variables = await services.GetRequiredService<ProjectStructureProcessNodeService>().BuildProjectScopedLaunchVariablesAsync(
            new(project, task.Id, definition, null, "team-history-test", new Dictionary<string, string>()),
            services.GetRequiredService<IProcessLaunchVariablePreparer>());
        var request = new ProcessLaunchRequest(definition, null, null, project, task.Id, "team-history-test", variables, true, false) {
            Authority = authority, ProjectAdmission = authority.ProjectAdmission, IncludeStaffingCandidates = true
        };
        var launcher = services.GetRequiredService<ProcessLaunchApplicationService>();
        ProcessLaunchExecutorOverride Pick(string step, AgentDefinition agent) =>
            new(step, role, ProcessLaunchExecutorKinds.Agent, agent.Id.ToString("D"), agent.Name, "Chosen by operator");

        var original = await launcher.LaunchAsync(request with { CallerIntentId = new(Guid.NewGuid()), ExecutorOverrides = [Pick(read, previous), Pick(write, previous)] });
        Assert.True(original.RunId.HasValue, string.Join(" ", original.Warnings));
        var persisted = await services.GetRequiredService<IProcessRuntimeStateStore>().LoadAsync(original.RunId.Value);
        var state = Assert.IsType<ProcessRuntimeStateSnapshot>(persisted);
        var terminal = await services.GetRequiredService<IProcessRuntimeUnitOfWork>().CommitAsync(ProcessProjectAdmissionFixture.Cancel(state));
        Assert.True(terminal.Succeeded);
        var plan = original.LaunchPlan;
        Assert.True(await services.GetRequiredService<IProcessRunRecordStore>().UpsertSeedAsync(new(
            new(state.RunId, state.RootRunId, null, state.PlanId, plan.DefinitionId, plan.DefinitionVersionId, project), ProcessRunDisposition.Cancelled,
            terminal.State.UpdatedAtUtc, 2, 2, terminal.State.UpdatedAtUtc)));

        void AssertTeam(ProcessLaunchResult result, Guid reading, Guid writing) {
            Assert.True(result.Stage == ProcessLaunchStage.Planned, string.Join(" ", result.Warnings));
            Assert.Equal(reading.ToString("D"), result.LaunchPlan.Steps.Single(step => step.StepKey == read).ExecutorId);
            Assert.Equal(writing.ToString("D"), result.LaunchPlan.Steps.Single(step => step.StepKey == write).ExecutorId);
        }
        AssertTeam(await launcher.PreviewAsync(request), suggested.Id, suggested.Id);
        var reuse = request with { PreviousTeamRunId = state.RunId };
        AssertTeam(await launcher.PreviewAsync(reuse), previous.Id, previous.Id);
        AssertTeam(await launcher.PreviewAsync(reuse with { ExecutorOverrides = [Pick(write, suggested)] }), previous.Id, suggested.Id);

        await store.UpdateCatalogAsync(current => current with { Agents = current.Agents.Select(agent => agent.Id == previous.Id
            ? agent with { Permissions = agent.Permissions with { CanUseTools = false } } : agent).ToArray() });
        var denied = await launcher.PreviewAsync(reuse);
        Assert.Equal(ProcessLaunchStage.Blocked, denied.Stage);
        Assert.Contains(denied.LaunchPlan.ReadinessFindings, issue => issue.StepKey == write && issue.Severity == ProcessLaunchReadinessSeverity.Error);
        Assert.DoesNotContain(denied.LaunchPlan.Steps, step => step.StepKey == write && step.ExecutorId == suggested.Id.ToString("D"));
        AssertTeam(await launcher.PreviewAsync(request), suggested.Id, suggested.Id);
    }

    internal static async Task<(AgentDefinition Suggested, AgentDefinition Previous)> CreateDeliveryAgentsAsync(
        ISandboxWorkspaceStore store, Guid project, string role) {
        var catalog = await store.LoadCatalogAsync();
        var template = catalog.Agents.Single(agent => agent.TemplateKey == "delivery-manager");
        var provider = catalog.Providers.First(item => item.Kind == ProviderKind.OpenAi && item.Transport == ProviderTransportKind.Responses && item.IsEnabled);
        var configuration = AgentProjectStructureAccessMetadata.Write(
            AgentWorkspaceToolAccessMetadata.Write("{}", AgentWorkspaceToolAccessProfiles.CreateSettings(AgentWorkspaceToolProfileKind.SoftwareDevelopment)),
            new() { CanRead = true, CanWrite = true, CanWriteNonTaskStructure = true, AllowedProjectIds = [project] });
        AgentDefinition CreateAgent(string name) => template with {
            Id = Guid.NewGuid(), Name = name, RoleTitle = "Delivery Manager", IsTemplate = false, TemplateKey = "",
            Status = AgentLifecycleStatus.Active, ProviderProfileId = provider.Id, Model = provider.DefaultModel,
            Permissions = AgentPermissionsPolicy.Default, Tags = [.. template.Tags, role], ConfigurationJson = configuration
        };
        var suggested = CreateAgent("A Claims Delivery Manager");
        var previous = CreateAgent("Z Claims Delivery Manager");
        await store.UpdateCatalogAsync(current => current with { Agents = [.. current.Agents, suggested, previous] });
        return (suggested, previous);
    }
}
