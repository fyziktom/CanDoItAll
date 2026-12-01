using CanDoItAll.Infrastructure.Persistence;
using CanDoItAll.Modules.AgentFramework;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace CanDoItAll.Tests.Integration;

public sealed class ProjectLifetimeMigrationIntegrationTests {
    private static readonly DateTimeOffset SavedAt = new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);

    [Fact]
    public async Task Fresh_schema_assigns_distinct_lifetimes_to_legacy_column_inserts_without_legacy_grant_eligibility() {
        await using var environment = CanDoItAllTestEnvironment.Create("project-lifetime-fresh");
        await using var provider = CreateProvider(environment.CreatePostgreSqlProfile("fresh"));
        await using var context = await provider.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
        await context.Database.MigrateAsync();
        await InsertLegacyProjectAsync(context, Guid.NewGuid(), "First");
        await InsertLegacyProjectAsync(context, Guid.NewGuid(), "Second");
        var projects = await context.Set<Project>().AsNoTracking().ToArrayAsync();
        Assert.Equal(2, projects.Select(project => project.LifetimeId).Distinct().Count());
        Assert.All(projects, project => {
            Assert.NotEqual(Guid.Empty, project.LifetimeId);
            Assert.False(project.LegacyAgentAccessBindingEligible);
        });
        Assert.False(context.Database.HasPendingModelChanges());
        Assert.Empty(await context.Set<ProjectRetirementRecord>().ToArrayAsync());
        Assert.False(await context.Database.SqlQueryRaw<bool>("""
            SELECT EXISTS (SELECT 1 FROM pg_constraint
                WHERE conrelid = '"Projects_ProjectRetirements"'::regclass AND contype = 'f') AS "Value"
            """).SingleAsync());
    }

    [Fact]
    public async Task Physical_constraints_preserve_one_legacy_recovery_and_one_recovery_per_lifetime() {
        await using var environment = CanDoItAllTestEnvironment.Create("project-lifetime-constraints");
        await using var provider = CreateProvider(environment.CreatePostgreSqlProfile("constraints"));
        await using var context = await provider.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
        await context.Database.MigrateAsync();
        var projectId = Guid.NewGuid();
        var profileId = Guid.NewGuid();
        var firstLifetime = Guid.NewGuid();
        await InsertRecoveryAsync(context, projectId, null, null);
        await InsertRecoveryAsync(context, projectId, profileId, firstLifetime);
        await InsertRecoveryAsync(context, projectId, profileId, Guid.NewGuid());
        var duplicateLegacy = await Assert.ThrowsAsync<PostgresException>(() => InsertRecoveryAsync(context, projectId, null, null));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, duplicateLegacy.SqlState);
        var duplicateLifetime = await Assert.ThrowsAsync<PostgresException>(() => InsertRecoveryAsync(context, projectId, profileId, firstLifetime));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, duplicateLifetime.SqlState);
        var malformed = await Assert.ThrowsAsync<PostgresException>(() => InsertRecoveryAsync(context, Guid.NewGuid(), null, Guid.NewGuid()));
        Assert.Equal(PostgresErrorCodes.CheckViolation, malformed.SqlState);
        Assert.Equal(3, await context.Set<AgentProjectStructureAccessRevocationRecord>().CountAsync());
    }

    private static ServiceProvider CreateProvider(TestDatabaseProfile profile) {
        var services = new ServiceCollection();
        TestApplicationBootstrap.ConfigureDefaultServices(services, TestApplicationBootstrap.BuildConfiguration(profile),
            new TestHostEnvironment(profile.EnvironmentRootPath, "CanDoItAll.Tests.Integration"));
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }

    private static Task InsertLegacyProjectAsync(AppDbContext context, Guid projectId, string name)
        => context.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "Projects_Projects"
                ("Id", "Name", "Slug", "Description", "Objective", "Status", "CurrentPhase", "TargetDateUtc", "CreatedAtUtc", "UpdatedAtUtc")
            VALUES ({projectId}, {name}, {projectId.ToString("N")}, {"Retained description"}, {"Retained objective"},
                {(int)ProjectStatus.OnHold}, {"Review"}, NULL, {SavedAt}, {SavedAt})
            """);

    private static Task InsertRecoveryAsync(AppDbContext context, Guid projectId, Guid? profileId, Guid? lifetimeId)
        => context.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "AgentFramework_ProjectAccessRevocations"
                ("Id", "ProjectId", "DatabaseProfileId", "ProjectLifetimeId", "Status", "CreatedAtUtc", "UpdatedAtUtc", "AttemptCount")
            VALUES ({Guid.NewGuid()}, {projectId}, {profileId}, {lifetimeId},
                {(int)AgentProjectStructureAccessRevocationStatus.Pending}, {SavedAt}, {SavedAt}, {0})
            """);

}
