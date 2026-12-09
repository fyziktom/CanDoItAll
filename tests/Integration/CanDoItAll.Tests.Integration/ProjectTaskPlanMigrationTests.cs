using CanDoItAll.Composition;
using CanDoItAll.Infrastructure.Persistence;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Npgsql;

namespace CanDoItAll.Tests.Integration;

public sealed class ProjectTaskPlanMigrationTests {
    private static readonly DateTimeOffset SavedAt = new(2026, 10, 1, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Canonical_and_owner_receipt_schema_match_and_enforce_the_receipt_constraints() {
        AppDbContextModelRegistry.ConfigureAssemblies(ModuleAssemblies.All);
        await using var database = PostgresTestDatabaseLease.Create("task-plan-migration");
        await using var context = new AppDbContext(database.CreateAppDbContextOptions());
        await context.Database.MigrateAsync();
        Assert.False(context.Database.HasPendingModelChanges());
        CurrentDatabaseModelAssertions.Canonical(context.Model);
        await using var owner = new WorkbenchDbContext(new DbContextOptionsBuilder<WorkbenchDbContext>()
            .UseNpgsql(database.ConnectionString).Options);
        Assert.Equal(CurrentDatabaseModelAssertions.WorkbenchEntityCount, owner.Model.GetEntityTypes().Count());
        var canonical = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(ProjectTaskPlanReceiptRecord))!;
        var scoped = owner.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(ProjectTaskPlanReceiptRecord))!;
        Assert.Equal(canonical.ToDebugString(MetadataDebugStringOptions.LongDefault), scoped.ToDebugString(MetadataDebugStringOptions.LongDefault));
        Assert.Empty(canonical.GetForeignKeys());
        Assert.Empty(scoped.GetForeignKeys());
        var keys = await context.Database.SqlQueryRaw<string>("""
            SELECT pg_get_constraintdef(oid) AS "Value" FROM pg_constraint
            WHERE conrelid = '"Workbench_TaskPlanReceipts"'::regclass AND contype = 'p'
            """).ToArrayAsync();
        Assert.Equal(["PRIMARY KEY (\"NamespaceId\", \"Epoch\", \"CallerKind\", \"CallerKey\", \"OperationId\")"], keys);
        var checks = await context.Database.SqlQueryRaw<string>("""
            SELECT conname::text AS "Value" FROM pg_constraint
            WHERE conrelid = '"Workbench_TaskPlanReceipts"'::regclass AND contype = 'c' AND convalidated AND conenforced
            ORDER BY conname
            """).ToArrayAsync();
        Assert.Equal([
            "CK_Workbench_TaskPlanReceipt_Address", "CK_Workbench_TaskPlanReceipt_Caller", "CK_Workbench_TaskPlanReceipt_Decision",
            "CK_Workbench_TaskPlanReceipt_Digest", "CK_Workbench_TaskPlanReceipt_Interpretation", "CK_Workbench_TaskPlanReceipt_Payload",
            "CK_Workbench_TaskPlanReceipt_Target"
        ], checks);
        Assert.Equal(0, await context.Database.SqlQueryRaw<int>("""
            SELECT ((SELECT count(*) FROM pg_constraint WHERE contype = 'f' AND
                (conrelid = '"Workbench_TaskPlanReceipts"'::regclass OR confrelid = '"Workbench_TaskPlanReceipts"'::regclass)) +
                (SELECT count(*) FROM pg_trigger WHERE tgrelid = '"Workbench_TaskPlanReceipts"'::regclass AND NOT tgisinternal) +
                (SELECT count(*) FROM pg_attribute WHERE attrelid = '"Workbench_TaskPlanReceipts"'::regclass AND atthasdef) +
                (SELECT count(*) FROM pg_index WHERE indrelid = '"Workbench_TaskPlanReceipts"'::regclass AND NOT indisprimary))::integer AS "Value"
            """).SingleAsync());
        var namespaceId = Guid.NewGuid();
        await InsertReceiptAsync(context, namespaceId);
        foreach (var invalid in Enum.GetValues<InvalidReceipt>()) {
            var failure = await Assert.ThrowsAsync<PostgresException>(() => InsertReceiptAsync(context, namespaceId, invalid));
            Assert.Equal(PostgresErrorCodes.CheckViolation, failure.SqlState);
            Assert.Single(await context.Set<ProjectTaskPlanReceiptRecord>().ToArrayAsync());
        }
    }

    private static Task InsertReceiptAsync(AppDbContext context, Guid namespaceId, InvalidReceipt? invalid = null)
        => context.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "Workbench_TaskPlanReceipts" ("NamespaceId", "Epoch", "CallerKind", "CallerKey", "OperationId",
                "SchemaVersion", "NormalizationVersion", "ResultVersion", "SemanticDigest", "ProjectId", "LifetimeId",
                "OriginalDefinitionRevision", "DecisionId", "DecisionGeneration", "SourceKind", "SourceVersion", "SourceFingerprint", "AcceptedAtUtc", "AcceptedPayload")
            VALUES ({(invalid == InvalidReceipt.Address ? Guid.Empty : namespaceId)}, 1,
                {(invalid == InvalidReceipt.Caller ? 2 : 1)}, {new byte[32]}, {Guid.NewGuid()},
                1, 1, 1, {new byte[invalid == InvalidReceipt.Digest ? 31 : 32]},
                {(invalid == InvalidReceipt.Target ? Guid.Empty : Guid.NewGuid())}, {Guid.NewGuid()}, {Guid.NewGuid()},
                {Guid.NewGuid()}, {(invalid == InvalidReceipt.Decision ? 0L : 1L)}, {(invalid == InvalidReceipt.Interpretation ? 2 : 1)},
                1, {new byte[32]}, {SavedAt}, {(invalid == InvalidReceipt.Payload ? Array.Empty<byte>() : new byte[] { 1 })})
            """);

    private enum InvalidReceipt { Address, Caller, Digest, Interpretation, Target, Decision, Payload }
}
