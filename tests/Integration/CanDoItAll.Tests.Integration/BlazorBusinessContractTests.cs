using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.Processes.Application;
using CanDoItAll.Processes.Contracts;
using CanDoItAll.Processes.Runtime;
using CanDoItAll.SharedKernel;
using CanDoItAll.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CanDoItAll.Tests.Integration.Processes;

[Trait("Category", "HostPlatform")]
public sealed class BlazorBusinessContractTests {
    [Theory]
    [InlineData("blazor-frontend-feature", true, "Warehouse reconciliation",
        "Build a Blazor WASM stock-count worksheet. For SKU DEMO-42 compare 19 counted units with 23 expected and show a variance of -4. Export the reconciled counts as CSV. Use local session data.")]
    [InlineData("blazor-fullstack-feature", false, "Field service scheduling",
        "Build a Blazor SSR dispatch calendar. Persist visits in PostgreSQL. Reject overlapping visits for technician DEMO-7, accept a visit immediately after the prior one ends and retain the assignment after reload.")]
    public async Task Approved_project_specification_reaches_the_prepared_contract_implementation_QA_and_result_steps(
        string definitionKey, bool useWorkItem, string title, string specification) {
        await using var environment = CanDoItAllTestEnvironment.Create("blazor-business-contract");
        var executor = new ProcessPlanningLaunchFixture.SelectedExecutor(Guid.NewGuid());
        await using var app = await TestApplication.CreateAsync(new() {
            TestEnvironment = environment, ActiveProfile = environment.CreatePostgreSqlProfile("planning"),
            ConfigureServices = services => services.Replace(ServiceDescriptor.Singleton<IProcessLaunchExecutorResolver>(executor))
        });
        await using var scope = app.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var project = Guid.NewGuid();
        Assert.True((await services.GetRequiredService<ProjectsService>().CreateAsync(project, new() { Name = title })).IsSuccess);
        var workbench = services.GetRequiredService<ProjectWorkbenchService>();
        var product = Directory.CreateDirectory(Path.Combine(environment.RootPath, "product"));
        var block = await workbench.CreateObjectAsync(project, new(ProjectObjectType.ProjectBlock, title, string.Empty,
            useWorkItem ? string.Empty : specification, ProjectWorkbenchGraphConventions.BuildProjectRootNodeKey(project), ObjectSubtype: "delivery",
            MetadataJson: ProjectObjectMetadataSerializer.Serialize(new() { ProjectBlock = new() { OutputRoot = product.FullName } })));
        var source = useWorkItem
            ? await workbench.CreateObjectAsync(project, new(ProjectObjectType.WorkItem, title, string.Empty, specification, block.Id,
                ObjectSubtype: ProjectObjectSubtypePolicy.Task))
            : block;
        var variables = await services.GetRequiredService<ProjectStructureProcessNodeService>().BuildProjectScopedLaunchVariablesAsync(
            new(project, source.Id, definitionKey, null, "contract-review", new Dictionary<string, string>()),
            services.GetRequiredService<IProcessLaunchVariablePreparer>());
        var authority = await services.GetRequiredService<IProcessLaunchOperatorAuthoritySource>()
            .CaptureLocalAsync(project, ProcessLaunchOperatorSurface.UserInterface);
        var result = await services.GetRequiredService<ProcessLaunchApplicationService>().PreviewAsync(new(
            definitionKey, null, null, project, source.Id, "contract-review", variables, RunReadiness: true, Execute: false) {
            Authority = authority, ProjectAdmission = authority.ProjectAdmission, CallerIntentId = new(Guid.NewGuid())
        });
        Assert.True(result.Stage == ProcessLaunchStage.Planned, string.Join(Environment.NewLine, result.Warnings));
        Assert.Null(result.RunId);
        Assert.NotNull(result.Observation);

        await using var read = app.Services.CreateAsyncScope();
        var prepared = await read.ServiceProvider.GetRequiredService<IProcessPreparedLaunchStore>().GetAsync(result.Observation.AdmissionId);
        Assert.NotNull(prepared);
        Assert.Null(prepared.AcceptedAtUtc);
        var assignments = prepared.Preparation.InitialCommit.InitialAssignments!;
        var contract = Assert.Single(assignments, step => step.StepKey == "resolve-blazor-contract");
        var implement = Assert.Single(assignments, step => step.StepKey == "implement-blazor-change");
        var validate = Assert.Single(assignments, step => step.StepKey == "validate-blazor-runtime");
        var record = Assert.Single(assignments, step => step.StepKey == "record-blazor-results");
        Assert.Contains(contract.ProducedArtifactSlotIds, slot => implement.RequiredArtifactSlotIds.Contains(slot));
        Assert.Contains(implement.ProducedArtifactSlotIds, slot => validate.RequiredArtifactSlotIds.Contains(slot));
        Assert.Contains(validate.ProducedArtifactSlotIds, slot => record.RequiredArtifactSlotIds.Contains(slot));
        Assert.Equal(ProcessOperationContractNames.ExternalProductTargetReadOnly, contract.OperationTargetScope);
        Assert.Equal(ProcessOperationContractNames.ExternalProductTargetMutable, implement.OperationTargetScope);
        Assert.All(new[] { contract, implement, validate, record }, step => {
            Assert.Equal(source.Id, step.LaunchVariables[ProcessRuntimeLaunchVariables.ProjectNodeId]);
            Assert.Equal(specification, step.LaunchVariables["ProjectNodeNotes"]);
            Assert.Contains(specification, step.Prompt);
            var productAlias = step.LaunchVariables[ProcessRuntimeLaunchVariables.ProductRootAlias];
            Assert.False(string.IsNullOrWhiteSpace(productAlias));
            Assert.Contains(productAlias, step.Prompt);
            Assert.Contains(ProcessLaunchApplicationService.BuildManagedProcessArtifactRoot(step.RunId), step.Prompt);
        });
        Assert.Empty(product.EnumerateFileSystemInfos());
    }
}
