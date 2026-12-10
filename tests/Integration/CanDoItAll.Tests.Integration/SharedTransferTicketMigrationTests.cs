using CanDoItAll.Composition;
using CanDoItAll.Infrastructure.Persistence;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace CanDoItAll.Tests.Integration;

public sealed class SharedTransferTicketMigrationTests {
    [Fact]
    public async Task Upgrade_keeps_existing_file_permissions_bound_to_the_original_bytes_and_node() {
        await using var lease = PostgresTestDatabaseLease.Create("member-file-upgrade");
        AppDbContextModelRegistry.ConfigureAssemblies(ModuleAssemblies.All);
        await using var db = new AppDbContext(lease.CreateAppDbContextOptions());
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync("20261209022242_ProjectMemberFileGrants");
        var project = new Project { Name = "Retained project", Slug = "retained-project" };
        var accountId = Guid.NewGuid();
        var nodeId = Guid.NewGuid();
        var contentHash = new string('A', 64);
        var bindingHash = new string('B', 64);
        db.Add(project);
        db.Add(new ProjectMembership {
            ProjectId = project.Id, LifetimeId = project.LifetimeId, AccountId = accountId, Role = ProjectMemberRole.Reader
        });
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "Projects_MemberFileGrants" ("ProjectId", "LifetimeId", "AccountId", "NodeId", "ContentHash", "BindingHash")
            VALUES ({project.Id}, {project.LifetimeId}, {accountId}, {nodeId}, {contentHash}, {bindingHash})
            """);

        await migrator.MigrateAsync();
        var grant = await db.Set<ProjectMemberFileGrant>().AsNoTracking().SingleAsync();
        Assert.Equal((project.Id, project.LifetimeId, accountId, nodeId), (grant.ProjectId, grant.LifetimeId, grant.AccountId, grant.NodeId));
        Assert.Equal(ProjectFileDecision.PinnedContent, grant.Decision);
        Assert.Equal((contentHash, bindingHash), (grant.ContentHash, grant.BindingHash));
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
