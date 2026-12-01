using CanDoItAll.Composition;
using CanDoItAll.Infrastructure.Persistence;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CanDoItAll.Tests.Integration;

public sealed class ProjectDefinitionMigrationTests {
    private static readonly DateTimeOffset SavedAt = new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);

    [Fact]
    public async Task Fresh_schema_assigns_nonempty_distinct_revisions_to_inserts_omitting_the_revision_column() {
        AppDbContextModelRegistry.ConfigureAssemblies(ModuleAssemblies.All);
        await using var lease = PostgresTestDatabaseLease.Create("project-definition-fresh");
        await using var context = new AppDbContext(lease.CreateAppDbContextOptions());
        await context.Database.MigrateAsync();
        await InsertWithoutRevisionAsync(context, Guid.NewGuid(), "First project");
        await InsertWithoutRevisionAsync(context, Guid.NewGuid(), "Second project");

        var revisions = await context.Set<Project>().Select(project => project.ConcurrencyToken).ToArrayAsync();

        Assert.All(revisions, revision => Assert.NotEqual(Guid.Empty, revision));
        Assert.Equal(2, revisions.Distinct().Count());
        Assert.False(context.Database.HasPendingModelChanges());
    }

    private static Task InsertWithoutRevisionAsync(AppDbContext context, Guid projectId, string name)
        => context.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "Projects_Projects"
                ("Id", "LifetimeId", "Name", "Slug", "Description", "Objective", "Status", "CurrentPhase",
                 "ExternalNamespace", "ExternalKey", "CreatedAtUtc", "UpdatedAtUtc")
            VALUES ({projectId}, {Guid.NewGuid()}, {name}, {projectId.ToString("N")}, {"Retained description"},
                {"Retained objective"}, {(int)ProjectStatus.OnHold}, {"Review"}, {"synthetic"},
                {projectId.ToString("N")}, {SavedAt}, {SavedAt})
            """);

}
