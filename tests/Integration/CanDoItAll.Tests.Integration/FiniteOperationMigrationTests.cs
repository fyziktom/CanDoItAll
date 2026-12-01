using CanDoItAll.Composition;
using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Infrastructure.Persistence;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.SharedKernel;
using CanDoItAll.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Xunit.Abstractions;

namespace CanDoItAll.Tests.Integration;

public sealed class FiniteOperationMigrationTests {
    private static readonly DateTimeOffset SavedAt = new(2026, 10, 1, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Fresh_upgrade_requires_explicit_bootstrap_and_down_refuses_without_data_loss() {
        AppDbContextModelRegistry.ConfigureAssemblies(ModuleAssemblies.All);
        await using var fixture = new ProjectOperationEpochTests.Fixture(PostgresTestDatabaseLease.Create("finite-metadata-fresh"));
        await using var context = fixture.Context();
        await context.Database.MigrateAsync();
        Assert.Empty(await context.Set<FiniteOperationStateRecord>().ToArrayAsync());
        Assert.Empty(await context.Set<FiniteOperationEpochRecord>().ToArrayAsync());
        var predecessorPool = new FiniteOperationPoolRegistration(fixture.Pool.Pool, 1, fixture.Pool.Timing,
            [new(ProjectFiniteOperationPool.DefinitionFamily, ProjectDefinitionReceiptRecord.MaximumPayloadBytes)]);
        await fixture.InitializeAsync(fixture.Service, predecessorPool);
        await fixture.InitializeAsync(fixture.Service, predecessorPool);
        var before = await ReadRetainedAsync(context, upgraded: true);
        Assert.Contains(PostgreSqlMigrationBaseline.CurrentMigrationId, await context.Database.GetAppliedMigrationsAsync());

        await Assert.ThrowsAsync<NotSupportedException>(() => context.GetService<IMigrator>().MigrateAsync(Migration.InitialDatabase));
        Assert.Contains(PostgreSqlMigrationBaseline.CurrentMigrationId, await context.Database.GetAppliedMigrationsAsync());
        Assert.Equal(before, await ReadRetainedAsync(context, upgraded: true));
        Assert.Single(await context.Set<FiniteOperationStateRecord>().ToArrayAsync());
        Assert.Single(await context.Set<FiniteOperationEpochRecord>().ToArrayAsync());
        await AssertNeutralCatalogAsync(context);
        await AssertInvalidMetadataRefusedAsync(context, fixture.Binding);
        await context.Database.MigrateAsync();
        Assert.False(context.Database.HasPendingModelChanges());
        Assert.Equal(before, await ReadRetainedAsync(context, upgraded: true));

    }

    private static Task<string[]> ReadRetainedAsync(AppDbContext context, bool upgraded) {
        var state = upgraded ? "\"Infrastructure_FiniteOperationState\"" : "\"Projects_OperationState\"";
        var epochs = upgraded ? "\"Infrastructure_FiniteOperationEpochs\"" : "\"Projects_OperationEpochs\"";
        var statePool = upgraded ? $"WHERE s.\"PoolId\" = '{ProjectFiniteOperationPool.Pool.Value:D}'::uuid" : "";
        var epochPool = upgraded ? $"WHERE e.\"PoolId\" = '{ProjectFiniteOperationPool.Pool.Value:D}'::uuid" : "";
        var sql = $"""
            SELECT "Value" FROM (
                SELECT 'state:' || (to_jsonb(s) - 'PoolId' - 'RetentionProtocolVersion')::text AS "Value" FROM {state} s {statePool}
                UNION ALL SELECT 'epoch:' || (to_jsonb(e) - 'PoolId')::text FROM {epochs} e {epochPool}
                UNION ALL SELECT 'receipt:' || to_jsonb(r)::text FROM "Projects_DefinitionReceipts" r
                UNION ALL SELECT 'lifecycle:' || to_jsonb(d)::text FROM "Infrastructure_DatasetLifecycle" d
            ) retained ORDER BY "Value"
            """;
        return context.Database.SqlQueryRaw<string>(sql).ToArrayAsync();
    }

    private static async Task AssertNeutralCatalogAsync(AppDbContext context) {
        var unexpected = await context.Database.SqlQueryRaw<int>("""
            SELECT (
                (SELECT count(*) FROM pg_constraint WHERE contype = 'f' AND
                    (conrelid IN ('"Infrastructure_FiniteOperationState"'::regclass, '"Infrastructure_FiniteOperationEpochs"'::regclass)
                    OR confrelid IN ('"Infrastructure_FiniteOperationState"'::regclass, '"Infrastructure_FiniteOperationEpochs"'::regclass))) +
                (SELECT count(*) FROM pg_trigger WHERE NOT tgisinternal AND
                    tgrelid IN ('"Infrastructure_FiniteOperationState"'::regclass, '"Infrastructure_FiniteOperationEpochs"'::regclass)) +
                (SELECT count(*) FROM pg_attribute WHERE atthasdef AND attname IN ('PoolId', 'RetentionProtocolVersion') AND
                    attrelid IN ('"Infrastructure_FiniteOperationState"'::regclass, '"Infrastructure_FiniteOperationEpochs"'::regclass))
            )::integer AS "Value"
            """).SingleAsync();
        Assert.Equal(0, unexpected);
        Assert.False(await context.Database.SqlQueryRaw<bool>("SELECT to_regclass('\"Projects_OperationState\"') IS NOT NULL OR to_regclass('\"Projects_OperationEpochs\"') IS NOT NULL AS \"Value\"").SingleAsync());
        var keys = await context.Database.SqlQueryRaw<string>("""
            SELECT conname || ':' || pg_get_constraintdef(oid) AS "Value" FROM pg_constraint
            WHERE contype = 'p' AND conrelid IN
                ('"Infrastructure_FiniteOperationState"'::regclass, '"Infrastructure_FiniteOperationEpochs"'::regclass)
            ORDER BY conname
            """).ToArrayAsync();
        Assert.Equal([
            "PK_Infrastructure_FiniteOperationEpochs:PRIMARY KEY (\"NamespaceId\", \"PoolId\", \"Epoch\")",
            "PK_Infrastructure_FiniteOperationState:PRIMARY KEY (\"NamespaceId\", \"PoolId\")"
        ], keys);
        var checks = await context.Database.SqlQueryRaw<string>("""
            SELECT conname::text AS "Value" FROM pg_constraint WHERE contype = 'c' AND convalidated AND conenforced
                AND conrelid IN ('"Infrastructure_FiniteOperationState"'::regclass, '"Infrastructure_FiniteOperationEpochs"'::regclass)
            ORDER BY conname
            """).ToArrayAsync();
        Assert.Equal([
            "CK_Infrastructure_FiniteOperationEpoch_Deadline", "CK_Infrastructure_FiniteOperationEpoch_Namespace",
            "CK_Infrastructure_FiniteOperationEpoch_Number", "CK_Infrastructure_FiniteOperationEpoch_Pool",
            "CK_Infrastructure_FiniteOperationEpoch_State", "CK_Infrastructure_FiniteOperationState_Epoch",
            "CK_Infrastructure_FiniteOperationState_Namespace", "CK_Infrastructure_FiniteOperationState_Pool",
            "CK_Infrastructure_FiniteOperationState_Protocol"
        ], checks);
        var index = await context.Database.SqlQueryRaw<CatalogIndex>("""
            SELECT i.indisunique AS "Unique", i.indisvalid AS "Valid", i.indisready AS "Ready",
                pg_get_expr(i.indpred, i.indrelid) AS "Predicate",
                ARRAY(SELECT a.attname::text FROM unnest(i.indkey) WITH ORDINALITY AS k(number, position)
                    JOIN pg_attribute a ON a.attrelid = i.indrelid AND a.attnum = k.number ORDER BY k.position) AS "Columns"
            FROM pg_index i WHERE i.indexrelid = '"IX_Infrastructure_FiniteOperationEpochs_NamespaceId_PoolId"'::regclass
            """).SingleAsync();
        Assert.True(index.Unique && index.Valid && index.Ready);
        Assert.Equal(["NamespaceId", "PoolId"], index.Columns);
        Assert.Equal("(\"State\" = 1)", index.Predicate);
    }

    private static async Task AssertInvalidMetadataRefusedAsync(AppDbContext context, DatasetActivationBinding binding) {
        foreach (var invalid in Enum.GetValues<InvalidMetadata>()) {
            var namespaceId = invalid is InvalidMetadata.StateNamespace or InvalidMetadata.EpochNamespace ? Guid.Empty : Guid.NewGuid();
            var pool = invalid is InvalidMetadata.StatePool or InvalidMetadata.EpochPool ? Guid.Empty : ProjectFiniteOperationPool.Pool.Value;
            Task inserting = invalid switch {
                InvalidMetadata.StateNamespace or InvalidMetadata.StatePool or InvalidMetadata.Protocol or InvalidMetadata.StateEpoch
                    => context.Database.ExecuteSqlInterpolatedAsync($"""
                        INSERT INTO "Infrastructure_FiniteOperationState"
                            ("NamespaceId", "PoolId", "RetentionProtocolVersion", "CurrentEpoch", "RetiredThroughEpoch")
                        VALUES ({namespaceId}, {pool}, {(invalid == InvalidMetadata.Protocol ? 0 : 1)}, 1,
                            {(invalid == InvalidMetadata.StateEpoch ? 1 : 0)})
                        """),
                _ => context.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO "Infrastructure_FiniteOperationEpochs"
                        ("NamespaceId", "PoolId", "Epoch", "State", "OpenedAtUtc", "AdmissionClosesAtUtc", "ClosedAtUtc",
                         "MutationDeadlineMilliseconds", "ReplayRetentionSeconds")
                    VALUES ({namespaceId}, {pool}, {(invalid == InvalidMetadata.EpochNumber ? 0L : 1L)},
                        {(invalid == InvalidMetadata.EpochState ? 2 : 1)}, {SavedAt}, {SavedAt.AddDays(1)}, NULL,
                        {(invalid == InvalidMetadata.EpochDeadline ? 0 : 30000)}, 604800)
                    """)
            };
            var failure = await Assert.ThrowsAsync<PostgresException>(() => inserting);
            Assert.Equal(PostgresErrorCodes.CheckViolation, failure.SqlState);
        }
        var duplicate = await Assert.ThrowsAsync<PostgresException>(() => context.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "Infrastructure_FiniteOperationEpochs"
                ("NamespaceId", "PoolId", "Epoch", "State", "OpenedAtUtc", "AdmissionClosesAtUtc", "ClosedAtUtc",
                 "MutationDeadlineMilliseconds", "ReplayRetentionSeconds")
            VALUES ({binding.Namespace.Value}, {ProjectFiniteOperationPool.Pool.Value}, 2, 1, {SavedAt}, {SavedAt.AddDays(1)}, NULL, 30000, 604800)
            """));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, duplicate.SqlState);
        Assert.Equal("IX_Infrastructure_FiniteOperationEpochs_NamespaceId_PoolId", duplicate.ConstraintName);
    }

    private enum InvalidMetadata { StateNamespace, StatePool, Protocol, StateEpoch, EpochNamespace, EpochPool, EpochNumber, EpochDeadline, EpochState }
    private sealed class CatalogIndex {
        public bool Unique { get; set; }
        public bool Valid { get; set; }
        public bool Ready { get; set; }
        public string Predicate { get; set; } = "";
        public string[] Columns { get; set; } = [];
    }
}
