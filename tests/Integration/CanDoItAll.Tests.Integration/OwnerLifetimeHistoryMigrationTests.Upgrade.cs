using CanDoItAll.Infrastructure.Persistence;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CanDoItAll.Tests.Integration;

public sealed partial class OwnerLifetimeHistoryMigrationTests {
    [Fact]
    public async Task Fresh_legacy_column_inserts_keep_null_reference_provenance_even_for_a_current_project() {
        await using var environment = CanDoItAllTestEnvironment.Create("owner-lifetime-fresh-reference");
        await using var services = CreateProvider(environment.CreatePostgreSqlProfile("fresh"));
        await using var database = await ContextAsync(services);
        await MigrateCurrentAsync(database);
        var project = new Project { Name = "New project", Slug = Guid.NewGuid().ToString("N") };
        await InsertLegacyProjectAsync(database, project);
        await InsertLegacyReferencesAsync(database, project.Id);
        var references = await ReadReferencesAsync(database);
        Assert.Equal(5, references.Length);
        Assert.All(references, row => {
            Assert.Equal(project.Id, row.ProjectId);
            Assert.Null(row.LifetimeId);
        });
        await AssertNoNewAuthorityAsync(database);
    }

    private static Task<ReferenceState[]> ReadReferencesAsync(AppDbContext database) => database.Database.SqlQueryRaw<ReferenceState>("""
        SELECT 'resources' AS "Owner", "Id", "ProjectId", "ProjectLifetimeId" AS "LifetimeId" FROM "Resources_ProjectResources"
        UNION ALL SELECT 'testlab', "Id", "ProjectId", "ProjectLifetimeId" FROM "TestLab_TestPlans"
        UNION ALL SELECT 'work', "Id", "ProjectId", "ProjectLifetimeId" FROM "Workbench_WorkAssignments"
        UNION ALL SELECT 'participation', "Id", "ProjectId", "ProjectLifetimeId" FROM "CrmHr_ProjectPartyAssignments"
        UNION ALL SELECT 'staffing', "Id", "ProjectId", "ProjectLifetimeId" FROM "CrmHr_StaffingRequests"
        """).ToArrayAsync();

    private static async Task AssertNoNewAuthorityAsync(AppDbContext database) {
        Assert.Empty(await database.Database.SqlQueryRaw<string>("""
            SELECT 'move' AS "Value" FROM "CrmHr_ProjectPartyAssignmentMoveReceipts"
                WHERE "DatabaseProfileId" IS NOT NULL OR "SourceProjectLifetimeId" IS NOT NULL OR "TargetProjectLifetimeId" IS NOT NULL
            UNION ALL SELECT 'contribution' FROM "Workbench_WorkflowContributionReceipts"
                WHERE "DatabaseProfileId" IS NOT NULL OR "ProjectLifetimeId" IS NOT NULL OR "ImportedHistory" IS NOT NULL
            UNION ALL SELECT 'admission' FROM "Workbench_WorkflowAdmissions"
                WHERE "DatabaseProfileId" IS NOT NULL OR "ProjectLifetimeId" IS NOT NULL OR "ImportedHistory" IS NOT NULL
            UNION ALL SELECT 'output' FROM "AgentFramework_WorkflowStructureOutputs"
                WHERE "DatabaseProfileId" IS NOT NULL OR "ProjectId" IS NOT NULL OR "ProjectLifetimeId" IS NOT NULL
            UNION ALL SELECT 'retirement' FROM "Projects_ProjectRetirements" WHERE "ImportedHistory" IS NOT NULL
            UNION ALL SELECT 'reservation' FROM "Projects_ProjectCreationReservations" WHERE "ImportedHistory" IS NOT NULL
            """).ToArrayAsync());
        Assert.Empty(await database.Set<ProjectProcessAssetContributionRecord>().ToArrayAsync());
        Assert.Empty(await database.Set<ProjectWorkAssignmentHistoryRecord>().ToArrayAsync());
    }

    public sealed record ReferenceState(string Owner, Guid Id, Guid? ProjectId, Guid? LifetimeId);
}
