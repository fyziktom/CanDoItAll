using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Infrastructure.Persistence;
using CanDoItAll.Modules.CrmHr;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.Workbench;
using Microsoft.EntityFrameworkCore;

namespace CanDoItAll.Tests.Unit;

public sealed class ProjectsWorkbenchDbContextTests {
    [Fact]
    public void Projects_model_contains_only_its_definition_lifetime_access_and_operation_records() {
        using var context = new ProjectsDbContext(new DbContextOptionsBuilder<ProjectsDbContext>()
            .UseInMemoryDatabase($"projects-model-{Guid.NewGuid():N}").Options);
        var ownerTypes = context.Model.GetEntityTypes().Select(entity => entity.ClrType).OrderBy(type => type.Name).ToArray();
        Assert.Equal(new[] {
            typeof(Project), typeof(ProjectPhase), typeof(ProjectOptionSelection), typeof(ProjectHierarchyLink),
            typeof(ProjectRetirementRecord), typeof(ProjectCreationReservationRecord), typeof(ProjectMembership), typeof(ProjectMemberFileGrant),
            typeof(ProjectDefinitionReceiptRecord), typeof(ProjectLifecycleReceiptRecord), typeof(ProjectDeletionCompletionRecord)
        }
            .OrderBy(type => type.Name), ownerTypes);
        var references = new ProjectTransferReferenceQuery(new DatabaseTransferOwnerSessionRunner());
        Assert.Equal(ownerTypes, references.TargetEntityTypes.OrderBy(type => type.Name));
        var revision = Assert.Single(context.Model.GetEntityTypes().SelectMany(entity => entity.GetProperties()), property => property.IsConcurrencyToken);
        Assert.Equal(nameof(Project.ConcurrencyToken), revision.Name);
        Assert.Equal(typeof(Project), revision.DeclaringType.ClrType);
        Assert.Throws<InvalidOperationException>(() => context.Set<CrmAccountConnectionProjectLink>().ToList());
        Assert.Throws<InvalidOperationException>(() => context.Set<ProjectObjectRecord>().ToList());
    }

    [Fact]
    public void Workbench_model_keeps_one_canonical_task_table_and_no_foreign_records() {
        using var context = new WorkbenchDbContext(new DbContextOptionsBuilder<WorkbenchDbContext>()
            .UseInMemoryDatabase($"workbench-model-{Guid.NewGuid():N}").Options);
        Assert.Equal(new[] {
            "Workbench_ProjectObjects", "Workbench_ProjectObjectLinks", "Workbench_ViewStates",
            "Workbench_ProjectProjectionLayouts", "Workbench_ProjectStructureOperationAnalytics",
            "Workbench_ProjectStructureLeases", "Workbench_ProjectNodeBindings", "Workbench_ProjectNodeReferences",
            "Workbench_ProjectNodeLifecycleEvents", "Workbench_ProjectCrossModuleMutations",
            "Workbench_WorkAssignments", "Workbench_WorkflowAdmissions", "Workbench_WorkflowContributionReceipts",
            "Workbench_ProcessAssetContributions", "Workbench_WorkAssignmentHistory", "Workbench_TaskPlanReceipts",
            "Workbench_SharedTransferInbox", "Workbench_TransferredProjectCharges"
        }.Order(), context.Model.GetEntityTypes().Select(entity => entity.GetTableName()).Order());
        Assert.Equal(new[] {
            typeof(ProjectObjectRecord), typeof(ProjectObjectLinkRecord), typeof(ProjectWorkbenchViewStateRecord),
            typeof(ProjectStructureProjectionLayoutRecord), typeof(ProjectStructureOperationAnalyticsRecord),
            typeof(ProjectStructureLeaseRecord), typeof(ProjectNodeBindingRecord), typeof(ProjectNodeReferenceRecord),
            typeof(ProjectNodeLifecycleEventRecord), typeof(ProjectCrossModuleMutationRecord),
            typeof(ProjectWorkflowContributionRecord), typeof(ProjectWorkflowAdmissionRecord), typeof(ProjectWorkAssignmentRecord),
            typeof(ProjectProcessAssetContributionRecord), typeof(ProjectWorkAssignmentHistoryRecord), typeof(ProjectTaskPlanReceiptRecord),
            typeof(SharedTransferRequest), typeof(TransferredProjectCharge)
        }.OrderBy(type => type.Name), context.Model.GetEntityTypes().Select(entity => entity.ClrType).OrderBy(type => type.Name));
        var charge = context.Model.FindEntityType(typeof(TransferredProjectCharge))!;
        Assert.Equal(nameof(TransferredProjectCharge.InvocationId), Assert.Single(charge.FindPrimaryKey()!.Properties).Name);
        foreach (var retainedType in new[] {
            typeof(ProjectProcessAssetContributionRecord), typeof(ProjectWorkAssignmentHistoryRecord), typeof(TransferredProjectCharge)
        }) {
            var retained = context.Model.FindEntityType(retainedType)!;
            Assert.Empty(retained.GetForeignKeys());
            Assert.Empty(retained.GetReferencingForeignKeys());
        }
        Assert.Single(context.Model.GetEntityTypes(), entity => entity.ClrType == typeof(ProjectObjectRecord));
        Assert.All(context.Model.GetEntityTypes().SelectMany(entity => entity.GetForeignKeys()),
            relationship => Assert.Equal(typeof(ProjectObjectRecord), relationship.PrincipalEntityType.ClrType));
        Assert.Throws<InvalidOperationException>(() => context.Set<Project>().ToList());
        Assert.Throws<InvalidOperationException>(() => context.Set<ProjectPartyAssignment>().ToList());
        Assert.DoesNotContain(typeof(IProjectWorkItemAssignmentMutationBridge).GetMethods().SelectMany(method => method.GetParameters()),
            parameter => typeof(DbContext).IsAssignableFrom(parameter.ParameterType));
    }
}
