using System.Data;
using System.Data.Common;
using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Infrastructure.Persistence;
using CanDoItAll.Modules.Workspace;
using CanDoItAll.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace CanDoItAll.Tests.Integration;

public sealed partial class WorkspaceSettingsMigrationTests {
    private const string PolicyCheck = "CK_Workspace_Settings_DecisionDataPolicyJson";
    private static readonly DecisionDataPolicy CompletePolicy = DecisionDataPolicy.PlanningDefault(TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(2));

    [Fact]
    public async Task Policy_check_counts_encoded_bytes_and_reopen_preserves_configured_and_null_history() {
        await using var fixture = await Fixture.CreateAsync();
        await using var context = fixture.Canonical();
        var ids = await SeedPolicyPredecessorAsync(context);
        await context.Database.MigrateAsync();
        await fixture.SeedHistoricalPolicyActivationAsync();
        var owner = fixture.PolicyWriter();
        Assert.Null((await owner.ReadV2Async()).DecisionDataPolicy);
        foreach (var text in new[] { "x", new string('x', 1024), new string('é', 512) }) {
            await SetPolicyTextAsync(context, ids.Current, text);
            Assert.Equal(text, (await context.Set<WorkspaceSettings>().AsNoTracking().SingleAsync(row => row.Id == ids.Current)).DecisionDataPolicyJson);
            await Assert.ThrowsAsync<WorkspaceSettingsPolicyUnavailableException>(() => owner.ReadV2Async());
        }
        foreach (var invalid in new[] { "", new string('x', 1025), new string('é', 513) }) {
            var before = await PolicyFullPayloadsAsync(context);
            var failure = await Assert.ThrowsAsync<PostgresException>(() => SetPolicyTextAsync(context, ids.Current, invalid));
            Assert.Equal(PostgresErrorCodes.CheckViolation, failure.SqlState);
            Assert.Equal(PolicyCheck, failure.ConstraintName);
            Assert.Equal(before, await PolicyFullPayloadsAsync(context));
        }
        await SetPolicyTextAsync(context, ids.Current, null);
        var original = await owner.ReadV2Async();
        var accepted = Assert.IsType<WorkspaceSettingsSaveOutcomeV2.Accepted>(await owner.ReplaceV2Async(
            new(original.Expectation, original.Values, CompletePolicy)));
        await SetPolicyTextAsync(context, ids.Inactive, " \n" + DecisionDataPolicyCodec.Serialize(CompletePolicy) + "\n ");
        Assert.Equal(accepted.Snapshot, await owner.ReadV2Async());
        foreach (var allNull in new[] { false, true }) {
            if (allNull) {
                await context.Database.ExecuteSqlRawAsync("UPDATE \"Workspace_Settings\" SET \"DecisionDataPolicyJson\" = NULL");
            }
            var payload = await PolicyFullPayloadsAsync(context);
            var schema = await PolicySchemaAsync(context);
            var history = await PolicyHistoryAsync(context);
            await context.Database.MigrateAsync();
            Assert.Equal(payload, await PolicyFullPayloadsAsync(context));
            Assert.Equal(payload, await PolicyFullPayloadsAsync(context));
            Assert.Equal(schema, await PolicySchemaAsync(context));
            Assert.Equal(history, await PolicyHistoryAsync(context));
        }
    }

    private static async Task<PolicyRowIds> SeedPolicyPredecessorAsync(AppDbContext context) {
        var ids = new PolicyRowIds(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        foreach (var id in new[] { ids.Current, ids.Inactive, ids.Legacy }) {
            await context.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "Workspace_Settings" ("Id", "WorkspaceName", "DefaultProviderProfileId", "DefaultPromptOutputFormat",
                    "CurrencyCode", "CurrencyCultureName", "Notes", "UpdatedAtUtc", "ConcurrencyToken", "IsCurrent")
                VALUES ({id}, {"Retained policy workspace"}, {Guid.NewGuid()}, {"JSON"}, {"CZK"}, {"cs-CZ"},
                    {"Retained UTF-8 漢字 <text>\nSecond line"}, {SavedAt.AddTicks(1234560)}, {Guid.NewGuid()}, {id == ids.Current})
                """);
        }
        return ids;
    }

    private static Task SetPolicyTextAsync(AppDbContext context, Guid id, string? text)
        => context.Database.ExecuteSqlInterpolatedAsync($"UPDATE \"Workspace_Settings\" SET \"DecisionDataPolicyJson\" = {text} WHERE \"Id\" = {id}");

    private static Task<string[]> PolicyPredecessorPayloadsAsync(AppDbContext context) => context.Database.SqlQueryRaw<string>("""
        SELECT to_jsonb(retained)::text AS "Value" FROM (
            SELECT "Id", "WorkspaceName", "DefaultProviderProfileId", "DefaultPromptOutputFormat", "CurrencyCode",
                "CurrencyCultureName", "Notes", "UpdatedAtUtc", "ConcurrencyToken", "IsCurrent" FROM "Workspace_Settings"
        ) retained ORDER BY retained."Id"
        """).ToArrayAsync();
    private static Task<string[]> PolicyFullPayloadsAsync(AppDbContext context) => context.Database.SqlQueryRaw<string>("""
        SELECT to_jsonb(retained)::text AS "Value" FROM "Workspace_Settings" retained ORDER BY retained."Id"
        """).ToArrayAsync();
    private static Task<string[]> PolicyHistoryAsync(AppDbContext context) => context.Database.SqlQueryRaw<string>("""
        SELECT to_jsonb(retained)::text AS "Value" FROM "__EFMigrationsHistory" retained ORDER BY retained."MigrationId"
        """).ToArrayAsync();
    private static Task<string[]> PolicySchemaAsync(AppDbContext context) => context.Database.SqlQueryRaw<string>("""
        SELECT value AS "Value" FROM (
            SELECT 'column:' || a.attnum || ':' || a.attname || ':' || format_type(a.atttypid, a.atttypmod) || ':' ||
                a.attnotnull || ':' || coalesce(pg_get_expr(d.adbin, d.adrelid), '') AS value
            FROM pg_attribute a LEFT JOIN pg_attrdef d ON d.adrelid = a.attrelid AND d.adnum = a.attnum
            WHERE a.attrelid = '"Workspace_Settings"'::regclass AND a.attnum > 0 AND NOT a.attisdropped
            UNION ALL SELECT 'constraint:' || conname || ':' || pg_get_constraintdef(oid) || ':' || convalidated || ':' || conenforced
            FROM pg_constraint WHERE conrelid = '"Workspace_Settings"'::regclass
            UNION ALL SELECT 'index:' || pg_get_indexdef(indexrelid) || ':' || indisvalid || ':' || indisready || ':' || indislive
            FROM pg_index WHERE indrelid = '"Workspace_Settings"'::regclass
            UNION ALL SELECT 'trigger:' || pg_get_triggerdef(oid) FROM pg_trigger
            WHERE tgrelid = '"Workspace_Settings"'::regclass AND NOT tgisinternal
            UNION ALL SELECT 'relation:' || relkind::text || ':' || relpersistence::text || ':' || relrowsecurity || ':' || relforcerowsecurity
            FROM pg_class WHERE oid = '"Workspace_Settings"'::regclass
        ) observed ORDER BY value COLLATE "C"
        """).ToArrayAsync();

    private sealed record PolicyRowIds(Guid Current, Guid Inactive, Guid Legacy);
}
