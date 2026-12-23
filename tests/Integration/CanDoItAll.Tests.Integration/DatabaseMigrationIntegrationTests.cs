using CanDoItAll.Composition;
using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Infrastructure.Persistence;
using CanDoItAll.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace CanDoItAll.Tests.Integration.Persistence;

public sealed class MigrationBootstrapIntegrationTests
{
    internal const string BetaMigration = "20261203185040_AddProcessStaffingReviewReceipts";

    [Fact]
    public async Task Personal_upgrade_from_beta_preserves_the_existing_dataset_and_workspace() {
        await using var environment = CanDoItAllTestEnvironment.Create("personal-beta-upgrade");
        var profile = environment.CreatePostgreSqlProfile("retained");
        await using var provider = await TestApplicationBootstrap.BuildServiceProviderAsync(
            profile, "CanDoItAll.Tests.Integration", TestSchemaBootstrapModules.Full);
        var activation = provider.GetRequiredService<DatasetActivationCoordinator>();
        var active = provider.GetRequiredService<IActiveDatabaseProfileResolver>().ResolveCurrentProfile();
        var original = await activation.VerifyExistingAsync(active, CancellationToken.None);
        await using var database = await provider.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
        await database.GetService<IMigrator>().MigrateAsync(BetaMigration);
        var sentinel = Guid.NewGuid();
        await database.Database.ExecuteSqlAsync($"""
            INSERT INTO "Workspace_Settings" ("Id", "WorkspaceName", "DefaultPromptOutputFormat", "Notes", "UpdatedAtUtc", "IsCurrent")
            VALUES ({sentinel}, 'Personal workspace', 'JSON', 'Before upgrade', NOW(), FALSE)
            """);

        var bootstrap = provider.GetRequiredService<IAppDatabaseBootstrapper>();
        await bootstrap.EnsureCurrentProfileReadyAsync();
        await bootstrap.EnsureCurrentProfileReadyAsync();
        await AssertCurrentMigrationChainAsync(database);
        Assert.Equal(original, await activation.VerifyExistingAsync(active, CancellationToken.None));
        Assert.Equal(WorkspaceHostingMode.Personal, (await database.Set<WorkspaceHostingRegistration>().SingleAsync()).Mode);
        Assert.Equal("Before upgrade", await database.Database.SqlQuery<string>($"""
            SELECT "Notes" AS "Value" FROM "Workspace_Settings" WHERE "Id" = {sentinel}
            """).SingleAsync());
    }

    [Fact]
    public async Task Personal_upgrade_rejects_a_different_dataset_before_changing_the_beta_schema() {
        await using var environment = CanDoItAllTestEnvironment.Create("personal-mismatched-upgrade");
        var profile = environment.CreatePostgreSqlProfile("mismatched");
        await using var provider = await TestApplicationBootstrap.BuildServiceProviderAsync(
            profile, "CanDoItAll.Tests.Integration", TestSchemaBootstrapModules.Full);
        await using var database = await provider.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
        await database.GetService<IMigrator>().MigrateAsync(BetaMigration);
        var before = (await database.Database.GetAppliedMigrationsAsync()).ToArray();
        var other = Guid.NewGuid();
        var lifecycle = database.Set<DatasetLifecycleRecord>();
        Assert.Equal(1, await lifecycle.ExecuteUpdateAsync(update => update.SetProperty(row => row.NamespaceId, other)));

        var bootstrap = provider.GetRequiredService<IAppDatabaseBootstrapper>();
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => bootstrap.EnsureCurrentProfileReadyAsync());
        Assert.Contains("matching active file and SQL bindings", error.Message, StringComparison.Ordinal);
        Assert.Equal(before, await database.Database.GetAppliedMigrationsAsync());
        Assert.Equal(other, (await lifecycle.AsNoTracking().SingleAsync()).NamespaceId);
    }

    [Fact]
    public async Task Conflicting_registration_blocks_the_web_bootstrap_before_schema_changes() {
        await using var environment = CanDoItAllTestEnvironment.Create("workspace-conflict-upgrade");
        var profile = environment.CreatePostgreSqlProfile("conflict");
        await using var provider = await TestApplicationBootstrap.BuildServiceProviderAsync(
            profile, "CanDoItAll.Tests.Integration", TestSchemaBootstrapModules.Full);
        await using var database = await provider.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
        await database.GetService<IMigrator>().MigrateAsync(database.Database.GetMigrations().SkipLast(1).Last());
        var before = (await database.Database.GetAppliedMigrationsAsync()).ToArray();
        var instance = Guid.NewGuid();
        var registrations = database.Set<WorkspaceHostingRegistration>();
        Assert.Equal(1, await registrations.ExecuteDeleteAsync());
        registrations.Add(new() {
            Mode = WorkspaceHostingMode.Shared,
            InstanceId = instance,
            ProfileId = Guid.NewGuid(),
            WorkspaceRoot = profile.WorkspaceRootPath
        });
        await database.SaveChangesAsync();

        var bootstrap = provider.GetRequiredService<IAppDatabaseBootstrapper>();
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => bootstrap.EnsureCurrentProfileReadyAsync());
        Assert.Contains("registered workspace mode", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(before, await database.Database.GetAppliedMigrationsAsync());
        Assert.Equal(instance, (await registrations.AsNoTracking().SingleAsync()).InstanceId);
    }

    [Fact]
    public async Task Bootstrap_migrates_a_new_postgresql_database()
    {
        await using var testEnvironment = CanDoItAllTestEnvironment.Create("integration-postgres-migrations");
        var activeProfile = testEnvironment.CreatePostgreSqlProfile("migration-primary");
        await using var provider = await TestApplicationBootstrap.BuildServiceProviderAsync(
            activeProfile,
            "CanDoItAll.Tests.Integration",
            TestSchemaBootstrapModules.Full);

        await using var scope = provider.CreateAsyncScope();
        var dbContextFactory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<AppDbContext>>();
        var resolver = scope.ServiceProvider.GetRequiredService<IActiveDatabaseProfileResolver>();

        var profile = resolver.ResolveCurrentProfile();

        Assert.Equal(DatabaseProviderKind.PostgreSql, profile.Profile.ProviderKind);
        Assert.Equal(activeProfile.ConnectionString, profile.ConnectionString);

        await using var dbContext = await dbContextFactory.CreateDbContextAsync();
        Assert.True(await dbContext.Database.CanConnectAsync());
        await AssertCurrentMigrationChainAsync(dbContext);
    }

    [Fact]
    public async Task Bootstrap_is_idempotent_for_postgresql_profiles()
    {
        await using var testEnvironment = CanDoItAllTestEnvironment.Create("integration-postgres-migration-idempotent");
        var activeProfile = testEnvironment.CreatePostgreSqlProfile("migration-idempotent");
        await using var provider = await TestApplicationBootstrap.BuildServiceProviderAsync(
            activeProfile,
            "CanDoItAll.Tests.Integration",
            TestSchemaBootstrapModules.Full);

        await using var scope = provider.CreateAsyncScope();
        var bootstrapper = scope.ServiceProvider.GetRequiredService<IAppDatabaseBootstrapper>();
        var dbContextFactory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<AppDbContext>>();

        await bootstrapper.EnsureCurrentProfileReadyAsync();
        await bootstrapper.EnsureCurrentProfileReadyAsync();

        await using var dbContext = await dbContextFactory.CreateDbContextAsync();
        Assert.True(await dbContext.Database.CanConnectAsync());
        await AssertCurrentMigrationChainAsync(dbContext);
    }

    [Theory]
    [InlineData(false, null)]
    [InlineData(false, "20261122153403_AddDefinitionSharingOptions")]
    [InlineData(true, "20261122153403_AddDefinitionSharingOptions")]
    [InlineData(true, "20990101000000_UnknownFutureMigration")]
    public async Task Bootstrap_refuses_unrecognized_history_and_preserves_the_database(bool keepBaseline, string? otherMigration) {
        await using var environment = CanDoItAllTestEnvironment.Create("postgres-baseline-refusal");
        var profile = environment.CreatePostgreSqlProfile("refusal");
        await using var provider = await TestApplicationBootstrap.BuildServiceProviderAsync(
            profile, "CanDoItAll.Tests.Integration", TestSchemaBootstrapModules.Full);
        await using var scope = provider.CreateAsyncScope();
        var factory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<AppDbContext>>();
        await using var database = await factory.CreateDbContextAsync();
        var sentinel = Guid.NewGuid();
        await database.Database.ExecuteSqlAsync($"""
            INSERT INTO "Workspace_Settings" ("Id", "WorkspaceName", "DefaultPromptOutputFormat", "Notes", "UpdatedAtUtc", "IsCurrent")
            VALUES ({sentinel}, 'Retained workspace', 'JSON', 'Retained notes', NOW(), FALSE)
            """);
        if (!keepBaseline) {
            await database.Database.ExecuteSqlRawAsync("""DELETE FROM "__EFMigrationsHistory" """);
        }
        if (otherMigration is not null) {
            await database.Database.ExecuteSqlAsync($"""
                INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ({otherMigration}, '10.0.14')
                """);
        }

        var history = (await database.Database.GetAppliedMigrationsAsync()).ToArray();
        var bootstrap = scope.ServiceProvider.GetRequiredService<IAppDatabaseBootstrapper>();
        var refusal = await Assert.ThrowsAsync<InvalidOperationException>(() => bootstrap.EnsureCurrentProfileReadyAsync());
        Assert.Contains("docs/operations/postgresql-beta-baseline.md", refusal.Message, StringComparison.Ordinal);
        Assert.Equal(history, await database.Database.GetAppliedMigrationsAsync());
        Assert.Equal("Retained notes", await database.Database.SqlQuery<string>($"""
            SELECT "Notes" AS "Value" FROM "Workspace_Settings" WHERE "Id" = {sentinel}
            """).SingleAsync());
    }

    private static async Task AssertCurrentMigrationChainAsync(AppDbContext dbContext)
    {
        var knownMigrations = dbContext.Database.GetMigrations().ToArray();
        var appliedMigrations = (await dbContext.Database.GetAppliedMigrationsAsync()).ToArray();
        Assert.NotEmpty(knownMigrations);
        Assert.Equal(PostgreSqlMigrationBaseline.CurrentMigrationId, knownMigrations[0]);
        Assert.False(dbContext.Database.HasPendingModelChanges());
        Assert.Equal(knownMigrations, appliedMigrations);
        await AssertProcessRuntimeStepHostCapabilitiesColumnAsync(dbContext);
        await AssertCustomBaselineIndexesAsync(dbContext);
        await AssertLlmChatsTablesAsync(dbContext);
    }

    private static async Task AssertLlmChatsTablesAsync(AppDbContext dbContext)
    {
        string[] expectedTableNames =
        [
            "LlmChats_Conversations",
            "LlmChats_DefinitionCreateReceipts",
            "LlmChats_DefinitionRevisions",
            "LlmChats_DefinitionTags",
            "LlmChats_Definitions",
            "LlmChats_InvocationRecords",
            "LlmChats_Messages",
            "LlmChats_OperationEvents",
            "LlmChats_Operations",
            "LlmChats_PromptClaims",
            "LlmChats_Transcripts"
        ];

        Assert.Equal(expectedTableNames, await ReadLlmChatsTableNamesAsync(dbContext));
    }

    private static async Task<string[]> ReadLlmChatsTableNamesAsync(AppDbContext dbContext)
    {
        var connection = dbContext.Database.GetDbConnection();
        if (connection.State != System.Data.ConnectionState.Open)
        {
            await connection.OpenAsync();
        }

        var tableNames = new List<string>();
        await using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT table_name
            FROM information_schema.tables
            WHERE table_schema = current_schema()
              AND table_name LIKE 'LlmChats\_%' ESCAPE '\'
            ORDER BY table_name;
            """;
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            tableNames.Add(reader.GetString(0));
        }

        return [.. tableNames];
    }

    private static async Task AssertProcessRuntimeStepHostCapabilitiesColumnAsync(AppDbContext dbContext)
    {
        var connection = dbContext.Database.GetDbConnection();
        if (connection.State != System.Data.ConnectionState.Open)
        {
            await connection.OpenAsync();
        }

        await using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT is_nullable, column_default
            FROM information_schema.columns
            WHERE table_schema = current_schema()
              AND table_name = 'process_runtime_steps'
              AND column_name = 'RequiredHostCapabilitiesJson';
            """;
        await using var reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        Assert.Equal("NO", reader.GetString(0));
        Assert.Contains("[]", reader.GetString(1), StringComparison.Ordinal);
        Assert.False(await reader.ReadAsync());
    }

    private static async Task AssertCustomBaselineIndexesAsync(AppDbContext dbContext)
    {
        var connection = dbContext.Database.GetDbConnection();
        if (connection.State != System.Data.ConnectionState.Open)
        {
            await connection.OpenAsync();
        }

        var actualIndexNames = new HashSet<string>(StringComparer.Ordinal);
        await using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT indexname
            FROM pg_indexes
            WHERE schemaname = current_schema()
              AND indexname IN (
                  'IX_Workspace_ConnectorCommands_PendingClaimOrder',
                  'IX_Prompts_PromptArtifacts_SearchText_Trgm',
                  'IX_Prompts_PromptTags_NameKey_Trgm'
              );
            """;
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            actualIndexNames.Add(reader.GetString(0));
        }

        Assert.Equal(3, actualIndexNames.Count);
    }
}
