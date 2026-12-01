using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Infrastructure.Persistence;
using CanDoItAll.Modules.AgentFramework;
using CanDoItAll.Modules.CrmHr;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.Resources;
using CanDoItAll.Modules.TestLab;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.Tests.Support;
using Microsoft.EntityFrameworkCore;

namespace CanDoItAll.Tests.Integration;

public sealed partial class OwnerLifetimeHistoryMigrationTests {
    [Fact]
    public async Task New_tables_round_trip_original_payloads_and_chained_history_across_independent_restart() {
        await using var environment = CanDoItAllTestEnvironment.Create("owner-lifetime-history-restart");
        var profile = environment.CreatePostgreSqlProfile("target");
        var history = WorkHistory(bound: false);
        var asset = Asset(materialized: true, committed: true, imported: true);
        string[] expected;
        await using (var services = CreateProvider(profile)) {
            await using var database = await ContextAsync(services);
            await MigrateCurrentAsync(database);
            database.AddRange(history, asset);
            await database.SaveChangesAsync();
            expected = await SnapshotDataAsync(database);
        }
        for (var restart = 0; restart < 2; restart++) {
            await using var services = CreateProvider(profile);
            await using var database = await ContextAsync(services);
            await MigrateCurrentAsync(database);
            Assert.Equal(expected, await SnapshotDataAsync(database));
            var restoredHistory = await database.Set<ProjectWorkAssignmentHistoryRecord>().AsNoTracking().SingleAsync();
            Assert.Equal(history.ToTransfer(), restoredHistory.ToTransfer());
            Assert.Equal(history.PayloadJson, restoredHistory.PayloadJson);
            Assert.Equal(history.ImportedHistory.Previous, restoredHistory.ImportedHistory.Previous);
            Assert.Null(restoredHistory.ProjectLifetimeId);
            var restoredAsset = await database.Set<ProjectProcessAssetContributionRecord>().AsNoTracking().SingleAsync();
            Assert.Equal(asset.ImportedHistory, restoredAsset.ImportedHistory);
            Assert.Equal(asset.SourceExecutionRunId, restoredAsset.SourceExecutionRunId);
            Assert.Equal(asset.StorageIntentId, restoredAsset.StorageIntentId);
            Assert.Equal(asset.PlanJson, restoredAsset.PlanJson);
            Assert.Equal(asset.MaterializedRequestJson, restoredAsset.MaterializedRequestJson);
            Assert.Equal(asset.ReceiptJson, restoredAsset.ReceiptJson);
            Assert.Empty(await database.Set<ProjectWorkAssignmentRecord>().ToArrayAsync());
            Assert.Empty(await database.Set<ProjectObjectRecord>().ToArrayAsync());
            Assert.Empty(await database.Set<Project>().Select(project => project.Id).ToArrayAsync());
        }
    }

    public enum ScalarEvidence {
        Resource, TestPlan, WorkAssignment, Participation, Staffing, MoveReceiptTuple,
        ContributionProfile, ContributionLifetime, AdmissionProfile, AdmissionLifetime, OutputProfile, OutputProject, OutputLifetime
    }

    public enum NewTableEvidence {
        PreparedAsset, MaterializedAsset, CommittedAsset, ImportedAsset, UnboundWorkHistory, BoundWorkHistory
    }
}
