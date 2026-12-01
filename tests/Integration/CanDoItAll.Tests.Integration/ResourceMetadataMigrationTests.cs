using CanDoItAll.Composition;
using CanDoItAll.Infrastructure.Persistence;
using CanDoItAll.Infrastructure.Search;
using CanDoItAll.Modules.Resources;
using CanDoItAll.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace CanDoItAll.Tests.Integration;

public sealed class ResourceMetadataMigrationTests {
    private static readonly DateTimeOffset SavedAt = new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
    private static readonly string[] LegacyNames = [
        "ConfigJson", "ConfigSchemaVersion", "ConnectorPluginKey", "CreatedAtUtc", "Description", "Id",
        "LinkedSecretIdsJson", "LocationOrIdentifier", "MaintainerPartyId", "Name", "OwnerPartyId", "ProjectId",
        "ProjectLifetimeId", "ResourceKind", "Sensitivity", "SupportsIndexing", "SupportsPreview", "UpdatedAtUtc", "ValidationStatus"
    ];

    [Fact]
    public async Task Fresh_catalog_requires_explicit_nonempty_revisions_and_matches_the_single_owner_model() {
        await using var fixture = Fixture.Create();
        await using var canonical = fixture.Canonical();
        await canonical.Database.MigrateAsync();
        Assert.False(canonical.Database.HasPendingModelChanges());
        CurrentDatabaseModelAssertions.Canonical(canonical.Model);
        await using var owner = fixture.Owner();
        var entity = Assert.Single(owner.GetService<IDesignTimeModel>().Model.GetEntityTypes());
        Assert.Equal(typeof(ProjectResource), entity.ClrType);
        var complete = canonical.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(ProjectResource))!;
        Assert.Equal(complete.ToDebugString(MetadataDebugStringOptions.LongDefault), entity.ToDebugString(MetadataDebugStringOptions.LongDefault));
        var revision = entity.FindProperty(nameof(ProjectResource.Revision))!;
        Assert.True(revision.IsConcurrencyToken);
        Assert.False(revision.IsNullable);
        Assert.Equal(ValueGenerated.Never, revision.ValueGenerated);
        Assert.Null(revision.GetDefaultValueSql());

        var columns = await ColumnsAsync(canonical);
        Assert.Equal(LegacyNames.Append(nameof(ProjectResource.Revision)).Order(StringComparer.Ordinal), columns.Select(column => column.Name));
        Assert.Equal(new ColumnObservation(nameof(ProjectResource.Revision), "uuid", true, null),
            Assert.Single(columns, column => column.Name == nameof(ProjectResource.Revision)));
        Assert.Equal(["PRIMARY KEY (\"Id\")"], await canonical.Database.SqlQueryRaw<string>("""
            SELECT pg_get_constraintdef(oid) AS "Value" FROM pg_constraint
            WHERE conrelid = '"Resources_ProjectResources"'::regclass AND contype = 'p'
            """).ToArrayAsync());
        Assert.Equal(["CK_Resources_ProjectResources_Revision"], await canonical.Database.SqlQueryRaw<string>("""
            SELECT conname::text AS "Value" FROM pg_constraint
            WHERE conrelid = '"Resources_ProjectResources"'::regclass AND contype = 'c' AND convalidated AND conenforced
            """).ToArrayAsync());
        var index = Assert.Single(await canonical.Database.SqlQueryRaw<IndexObservation>("""
            SELECT ARRAY(SELECT a.attname::text FROM unnest(i.indkey) WITH ORDINALITY k(attnum, position)
                    JOIN pg_attribute a ON a.attrelid = i.indrelid AND a.attnum = k.attnum ORDER BY k.position) AS "Columns",
                i.indisunique AS "Unique", i.indisvalid AS "Valid", i.indisready AS "Ready",
                i.indpred IS NULL AND i.indexprs IS NULL AND i.indnatts = i.indnkeyatts AS "Plain",
                am.amname::text AS "Method"
            FROM pg_index i JOIN pg_class c ON c.oid = i.indexrelid JOIN pg_am am ON am.oid = c.relam
            WHERE i.indrelid = '"Resources_ProjectResources"'::regclass AND NOT i.indisprimary
            """).ToArrayAsync());
        Assert.Equal([nameof(ProjectResource.ProjectId), nameof(ProjectResource.ProjectLifetimeId), nameof(ProjectResource.ConnectorPluginKey)], index.Columns);
        Assert.False(index.Unique);
        Assert.True(index.Valid && index.Ready && index.Plain);
        Assert.Equal("btree", index.Method);

        var omitted = await Assert.ThrowsAsync<PostgresException>(() => InsertLegacyAsync(canonical, RetainedRows()[0]));
        Assert.Equal(PostgresErrorCodes.NotNullViolation, omitted.SqlState);
        var row = new ProjectResource { ProjectId = Guid.NewGuid(), ProjectLifetimeId = Guid.NewGuid(),
            ConnectorPluginKey = ResourceConnectorPluginKeys.WebLink, Name = "Explicit application revision", CreatedAtUtc = SavedAt, UpdatedAtUtc = SavedAt };
        var originalRevision = row.Revision;
        Assert.NotEqual(Guid.Empty, originalRevision);
        owner.Add(row);
        await owner.SaveChangesAsync();
        var nullRevision = await Assert.ThrowsAsync<PostgresException>(() => canonical.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE "Resources_ProjectResources" SET "Revision" = NULL WHERE "Id" = {row.Id}
            """));
        Assert.Equal(PostgresErrorCodes.NotNullViolation, nullRevision.SqlState);
        var emptyRevision = await Assert.ThrowsAsync<PostgresException>(() => canonical.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE "Resources_ProjectResources" SET "Revision" = {Guid.Empty} WHERE "Id" = {row.Id}
            """));
        Assert.Equal(PostgresErrorCodes.CheckViolation, emptyRevision.SqlState);
        Assert.Equal("CK_Resources_ProjectResources_Revision", emptyRevision.ConstraintName);
        Assert.Equal(originalRevision, (await RevisionsAsync(canonical)).Single().Revision);
        owner.Add(new ProjectResource { ProjectId = row.ProjectId, ProjectLifetimeId = row.ProjectLifetimeId,
            ConnectorPluginKey = row.ConnectorPluginKey, Name = "Same nonunique candidate", CreatedAtUtc = SavedAt, UpdatedAtUtc = SavedAt });
        await owner.SaveChangesAsync();
        Assert.Equal(2, await owner.Set<ProjectResource>().CountAsync());
    }

    private static RetainedRow[] RetainedRows() => [
        new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), ResourceConnectorPluginKeys.WebLink, " { \"url\" : \"https://example.invalid/source\" } ", "[]"),
        new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), ResourceConnectorPluginKeys.StorageObject, "{\"governed\":true}", "[]"),
        new(Guid.NewGuid(), Guid.Empty, null, "unknown.legacy", "not valid json", "[\"retained-secret-shape\"]"),
        new(Guid.NewGuid(), Guid.NewGuid(), null, "retained.orphan", "{}", "[]"),
        new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "unknown.large", new('x', 300 * 1024), new('s', 5000)),
        new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "unknown.unicode", "{\"text\":\"\\u003c漢字\\u003e\"}", "[]")
    ];

    private static Task InsertLegacyAsync(AppDbContext context, RetainedRow row)
        => context.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "Resources_ProjectResources" ("Id", "ProjectId", "ProjectLifetimeId", "OwnerPartyId", "MaintainerPartyId",
                "ResourceKind", "Name", "Description", "ConnectorPluginKey", "ConfigSchemaVersion", "LocationOrIdentifier",
                "ConfigJson", "LinkedSecretIdsJson", "ValidationStatus", "Sensitivity", "SupportsPreview", "SupportsIndexing", "CreatedAtUtc", "UpdatedAtUtc")
            VALUES ({row.Id}, {row.ProjectId}, {row.LifetimeId}, {Guid.NewGuid()}, {Guid.NewGuid()}, 1,
                {"  Retained resource  "}, {"First line\nSecond line — untouched"}, {row.Connector}, {"legacy/v1"},
                {"https://example.invalid/retained?literal=%3Cvalue%3E"}, {row.Configuration}, {row.SecretReferences}, 0, 1, true, false,
                {SavedAt}, {SavedAt.AddTicks(10)})
            """);

    private static Task<RevisionObservation[]> RevisionsAsync(AppDbContext context) => context.Database.SqlQueryRaw<RevisionObservation>("""
        SELECT "Id", "Revision" FROM "Resources_ProjectResources" ORDER BY "Id"
        """).ToArrayAsync();
    private static Task<ColumnObservation[]> ColumnsAsync(AppDbContext context) => context.Database.SqlQueryRaw<ColumnObservation>("""
        SELECT a.attname::text AS "Name", format_type(a.atttypid, a.atttypmod) AS "Type", a.attnotnull AS "NotNull",
            pg_get_expr(d.adbin, d.adrelid) AS "DefaultSql"
        FROM pg_attribute a LEFT JOIN pg_attrdef d ON d.adrelid = a.attrelid AND d.adnum = a.attnum
        WHERE a.attrelid = '"Resources_ProjectResources"'::regclass AND a.attnum > 0 AND NOT a.attisdropped
        ORDER BY a.attname COLLATE "C"
        """).ToArrayAsync();
    private sealed record RetainedRow(Guid Id, Guid ProjectId, Guid? LifetimeId, string Connector, string Configuration, string SecretReferences);
    private sealed record RevisionObservation(Guid Id, Guid Revision);
    private sealed record ColumnObservation(string Name, string Type, bool NotNull, string? DefaultSql);
    private sealed class IndexObservation {
        public string[] Columns { get; set; } = [];
        public bool Unique { get; set; }
        public bool Valid { get; set; }
        public bool Ready { get; set; }
        public bool Plain { get; set; }
        public string Method { get; set; } = string.Empty;
    }

    private sealed class Fixture(PostgresTestDatabaseLease lease) : IAsyncDisposable {
        internal AppDbContext Canonical() => new(lease.CreateAppDbContextOptions());
        internal ResourcesDbContext Owner() => new(new DbContextOptionsBuilder<ResourcesDbContext>().UseNpgsql(lease.ConnectionString).Options);

        internal async Task RequireWaitAsync(int waitingPid, int holderPid) {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await using var observer = new NpgsqlConnection(lease.ConnectionString);
            await observer.OpenAsync(deadline.Token);
            while (true) {
                await using var command = new NpgsqlCommand("SELECT @holder = ANY(pg_blocking_pids(@waiting))", observer);
                command.Parameters.AddWithValue("holder", holderPid);
                command.Parameters.AddWithValue("waiting", waitingPid);
                if (await command.ExecuteScalarAsync(deadline.Token) is true) {
                    return;
                }
                await Task.Delay(TimeSpan.FromMilliseconds(10), deadline.Token);
            }
        }

        internal static Fixture Create() {
            AppDbContextModelRegistry.ConfigureAssemblies(ModuleAssemblies.All);
            return new Fixture(PostgresTestDatabaseLease.Create("resource-metadata-migration"));
        }

        public ValueTask DisposeAsync() => lease.DisposeAsync();
    }
}
