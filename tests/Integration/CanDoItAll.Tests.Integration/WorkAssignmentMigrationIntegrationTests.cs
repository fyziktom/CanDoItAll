using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Infrastructure.Persistence;
using CanDoItAll.Infrastructure.Storage;
using CanDoItAll.Modules.AgentFramework;
using CanDoItAll.Modules.CrmHr;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.SharedKernel;
using CanDoItAll.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace CanDoItAll.Tests.Integration;

public sealed class WorkAssignmentMigrationIntegrationTests {
    [Fact]
    public async Task Canonical_schema_rejects_legacy_work_writes_and_missing_work_affiliations() {
        await using var environment = CanDoItAllTestEnvironment.Create("work-assignment-constraints");
        await using var services = CreateProvider(environment.CreatePostgreSqlProfile("constraints"));
        await using var context = await services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
        await context.Database.MigrateAsync();
        var legacy = new ProjectPartyAssignment { ProjectId = Guid.NewGuid(), PartyId = Guid.NewGuid(),
            AssignmentKind = ProjectPartyAssignmentKind.WorkItemAssignee };
        context.Add(legacy);
        var legacyFailure = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
        var check = Assert.IsType<PostgresException>(legacyFailure.InnerException);
        Assert.Equal(PostgresErrorCodes.CheckViolation, check.SqlState);
        Assert.Equal("CK_CrmHr_ProjectPartyAssignments_ParticipationRole", check.ConstraintName);
        context.Entry(legacy).State = EntityState.Detached;
        var invalid = new ProjectWorkAssignmentRecord { ProjectId = Guid.NewGuid(), PartyId = Guid.NewGuid(),
            PartyOrganizationAffiliationId = Guid.NewGuid() };
        context.Add(invalid);
        var ownerFailure = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
        var foreignKey = Assert.IsType<PostgresException>(ownerFailure.InnerException);
        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, foreignKey.SqlState);
        Assert.StartsWith("FK_Workbench_WorkAssignments_", foreignKey.ConstraintName, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(RetainedOwner.Work)]
    [InlineData(RetainedOwner.Contribution)]
    [InlineData(RetainedOwner.Admission)]
    [InlineData(RetainedOwner.Workflow)]
    [InlineData(RetainedOwner.Storage)]
    public async Task Maintenance_target_guard_retains_the_new_owner_rows_even_without_a_live_project(RetainedOwner owner) {
        await using var environment = CanDoItAllTestEnvironment.Create("work-assignment-target-residue");
        await using var services = CreateProvider(environment.CreatePostgreSqlProfile("target"));
        await using var scope = services.CreateAsyncScope();
        await using var context = await services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
        await context.Database.MigrateAsync();
        var id = Guid.NewGuid();
        object row = owner switch {
            RetainedOwner.Work => new ProjectWorkAssignmentRecord { Id = id, ProjectId = Guid.NewGuid(), PartyId = Guid.NewGuid() },
            RetainedOwner.Contribution => new ProjectWorkflowContributionRecord { RunId = id, OccurrencePath = "retained", ProjectId = Guid.NewGuid() },
            RetainedOwner.Admission => new ProjectWorkflowAdmissionRecord { IntentId = id, ProjectId = Guid.NewGuid(), NodeId = "deleted-node" },
            RetainedOwner.Workflow => new WorkflowStructureOutputRecord { RunId = id, OccurrencePath = "retained" },
            RetainedOwner.Storage => new StoragePlacementIntentRecord { Id = id, ProjectId = Guid.NewGuid(), StorageId = Guid.NewGuid() },
            _ => throw new ArgumentOutOfRangeException(nameof(owner))
        };
        context.Add(row);
        await context.SaveChangesAsync();
        var area = owner switch {
            RetainedOwner.Workflow => ProjectTransferTargetStateArea.AgentFramework,
            RetainedOwner.Storage => ProjectTransferTargetStateArea.Infrastructure,
            _ => ProjectTransferTargetStateArea.Workbench
        };
        var participant = scope.ServiceProvider.GetServices<IProjectTransferTargetStateParticipant>().Single(item => item.Area == area);
        Assert.Contains(row.GetType(), participant.EntityTypesToLock);
        var transfers = scope.ServiceProvider.GetRequiredService<DatabaseTransferOperationRunner>();
        var residues = await transfers.RunIndependentAsync(
            scope.ServiceProvider.GetRequiredService<ICanonicalRuntimeDatabase>().Profile,
            (session, token) => transfers.InspectTargetAsync(session, participant.FindResiduesAsync, token));
        Assert.NotEmpty(residues);
    }

    private static ServiceProvider CreateProvider(TestDatabaseProfile profile) {
        var services = new ServiceCollection();
        TestApplicationBootstrap.ConfigureDefaultServices(services, TestApplicationBootstrap.BuildConfiguration(profile),
            new TestHostEnvironment(profile.EnvironmentRootPath, "CanDoItAll.Tests.Integration"));
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }

    public enum RetainedOwner {
        Work,
        Contribution,
        Admission,
        Workflow,
        Storage
    }
}
