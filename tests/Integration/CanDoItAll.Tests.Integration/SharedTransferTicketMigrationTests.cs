using CanDoItAll.Composition;
using CanDoItAll.Infrastructure.Persistence;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.Modules.SchedulerPlanner;
using CanDoItAll.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace CanDoItAll.Tests.Integration;

public sealed class SharedTransferTicketMigrationTests {
    [Theory]
    [InlineData(ProjectMemberRole.Reader, ProjectWorkspaceFeatures.Files)]
    [InlineData(ProjectMemberRole.Editor, ProjectWorkspaceFeatures.Files | ProjectWorkspaceFeatures.EditStructure | ProjectWorkspaceFeatures.EditMetadata)]
    [InlineData(ProjectMemberRole.Manager, ProjectWorkspaceFeatures.Files | ProjectWorkspaceFeatures.EditStructure | ProjectWorkspaceFeatures.EditMetadata)]
    public async Task Upgrade_keeps_existing_file_permissions_bound_to_the_original_bytes_and_node(ProjectMemberRole role, ProjectWorkspaceFeatures expectedFeatures) {
        await using var lease = PostgresTestDatabaseLease.Create("member-file-upgrade");
        AppDbContextModelRegistry.ConfigureAssemblies(ModuleAssemblies.All);
        await using var db = new AppDbContext(lease.CreateAppDbContextOptions());
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync("20261209022242_ProjectMemberFileGrants");
        var projectId = Guid.NewGuid();
        var lifetimeId = Guid.NewGuid();
        var accountId = Guid.NewGuid();
        var nodeId = Guid.NewGuid();
        var contentHash = new string('A', 64);
        var bindingHash = new string('B', 64);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "Projects_Projects" ("Id", "LifetimeId", "Name", "Slug", "Description", "Objective", "Status", "CurrentPhase", "CreatedAtUtc", "UpdatedAtUtc")
            VALUES ({projectId}, {lifetimeId}, 'Retained project', 'retained-project', '', '', {(int)ProjectStatus.Draft}, '', now(), now());
            INSERT INTO "Projects_Memberships" ("ProjectId", "LifetimeId", "AccountId", "Role")
            VALUES ({projectId}, {lifetimeId}, {accountId}, {(int)role});
            INSERT INTO "Projects_MemberFileGrants" ("ProjectId", "LifetimeId", "AccountId", "NodeId", "ContentHash", "BindingHash")
            VALUES ({projectId}, {lifetimeId}, {accountId}, {nodeId}, {contentHash}, {bindingHash})
            """);

        await migrator.MigrateAsync();
        var membership = await db.Set<ProjectMembership>().AsNoTracking().SingleAsync();
        Assert.Equal((projectId, lifetimeId, accountId, role), (membership.ProjectId, membership.LifetimeId, membership.AccountId, membership.Role));
        Assert.Null(membership.Features);
        Assert.Equal(expectedFeatures, ProjectWorkspaceAccess.Effective(membership.Role, membership.Features, ProjectWorkspaceAccess.All));
        var grant = await db.Set<ProjectMemberFileGrant>().AsNoTracking().SingleAsync();
        Assert.Equal((projectId, lifetimeId, accountId, nodeId), (grant.ProjectId, grant.LifetimeId, grant.AccountId, grant.NodeId));
        Assert.Equal(ProjectFileDecision.PinnedContent, grant.Decision);
        Assert.Equal((contentHash, bindingHash), (grant.ContentHash, grant.BindingHash));
    }

    [Fact]
    public async Task Upgrade_never_grants_background_execution_to_an_existing_enabled_plan() {
        await using var lease = PostgresTestDatabaseLease.Create("scheduler-mandate-upgrade");
        AppDbContextModelRegistry.ConfigureAssemblies(ModuleAssemblies.All);
        await using var db = new AppDbContext(lease.CreateAppDbContextOptions());
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync("20261215212734_AddSchedulerMandate");
        var plan = new SchedulerPlan {
            Name = "Existing plan", IsEnabled = true, DefinitionRevision = Guid.NewGuid(),
            SchedulerTriggerId = Guid.NewGuid(), SchedulerTriggerKey = "migration-check", TargetId = Guid.NewGuid(),
            TargetKind = SchedulerPlanTargetKind.Workflow, TargetVersionId = Guid.NewGuid()
        };
        db.Add(plan);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        await migrator.MigrateAsync("20261214121434_AddSimpleChatConversationOwner");
        await migrator.MigrateAsync();
        var observed = await db.Set<SchedulerPlan>().AsNoTracking().SingleAsync();
        Assert.Equal((plan.Id, plan.DefinitionRevision, plan.TargetId, plan.TargetVersionId),
            (observed.Id, observed.DefinitionRevision, observed.TargetId, observed.TargetVersionId));
        Assert.True(observed.IsEnabled);
        Assert.Null(observed.Mandate);
    }

    [Fact]
    public async Task Upgrade_closes_unsolicited_effects_and_retains_terminal_receipts() {
        await using var lease = PostgresTestDatabaseLease.Create("transfer-ticket-upgrade");
        AppDbContextModelRegistry.ConfigureAssemblies(ModuleAssemblies.All);
        await using var db = new AppDbContext(lease.CreateAppDbContextOptions());
        var migrator = db.GetService<IMigrator>();
        const string previous = "20261209022242_ProjectMemberFileGrants";
        await migrator.MigrateAsync(previous);
        SharedTransferState[] states = [SharedTransferState.InReview, SharedTransferState.Approved, SharedTransferState.CreatingDraft,
            SharedTransferState.Rejected, SharedTransferState.DraftCreated];
        foreach (var state in states) {
            var name = state.ToString();
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "Workbench_SharedTransferInbox"
                ("Id", "Revision", "SubmitterId", "ReceivedUtc", "ExpiresUtc", "Name", "Digest", "Archive", "State", "Scan")
                VALUES ({Guid.NewGuid()}, {Guid.NewGuid()}, {Guid.NewGuid()}, now(), now() + interval '1 day', {name},
                    {new string('A', 64)}, {new byte[] { 42 }}, {(int)state}, 0)
                """);
        }
        await migrator.MigrateAsync();
        Assert.False(db.Database.HasPendingModelChanges());
        var rows = await db.Set<SharedTransferRequest>().AsNoTracking().ToDictionaryAsync(row => row.Name);
        foreach (var state in states) {
            var row = rows[state.ToString()];
            var expected = state is SharedTransferState.Rejected or SharedTransferState.DraftCreated ? state : SharedTransferState.LegacyClosed;
            Assert.Equal(expected, row.State);
            Assert.Null(row.TicketKind);
            Assert.Equal(new byte[] { 42 }, row.Archive);
        }
        var error = await Assert.ThrowsAsync<PostgresException>(() => migrator.MigrateAsync(previous));
        Assert.Contains("pre-ticket backup", error.MessageText, StringComparison.Ordinal);
    }
}
