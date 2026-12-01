using CanDoItAll.Composition;
using CanDoItAll.Infrastructure.Persistence;
using CanDoItAll.Processes.Application;
using CanDoItAll.Processes.Persistence;
using CanDoItAll.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace CanDoItAll.Tests.Integration;

public sealed class ProcessAcceptedSourceMigrationTests {
    [Fact]
    public async Task Constraints_reject_invalid_source_retain_authoritative_evidence_until_parent_cleanup() {
        AppDbContextModelRegistry.ConfigureAssemblies(ModuleAssemblies.All);
        await using var lease = PostgresTestDatabaseLease.Create("accepted-source-migration");
        await using var context = new AppDbContext(lease.CreateAppDbContextOptions());
        await context.Database.MigrateAsync();
        var row = ProcessPreparedLaunchCodec.ToEntity(ProcessPreparedLaunchFixture.Create());
        var source = ProcessAcceptedSourceCodec.Capture(ProcessPreparedLaunchCodec.Read(row));
        row.AcceptedAtUtc = row.PreparedAtUtc;
        row.AcceptedSourceVersion = ProcessAcceptedSourceVersion.OriginalProjection;
        row.AcceptedSourceHeaderJson = source.Header.PayloadJson;
        row.AcceptedSourceHeaderFingerprint = source.Header.Fingerprint;
        context.Add(row);
        await context.SaveChangesAsync();
        foreach (var item in source.Assignments) {
            await context.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO process_accepted_assignment_sources ("AdmissionId", "StepInstanceId", "PayloadJson", "Fingerprint")
                VALUES ({row.Id}, {item.Key.Value}, {item.Value.PayloadJson}, {item.Value.Fingerprint})
                """);
        }
        var before = await SourceRowsAsync(context);
        foreach (var invalid in new[] {
            "UPDATE process_prepared_launches SET \"AcceptedSourceVersion\" = 2",
            "UPDATE process_prepared_launches SET \"AcceptedSourceVersion\" = 0",
            "UPDATE process_prepared_launches SET \"AcceptedAtUtc\" = NULL",
            "UPDATE process_prepared_launches SET \"AcceptedSourceHeaderJson\" = NULL",
            "UPDATE process_prepared_launches SET \"AcceptedSourceHeaderFingerprint\" = 'invalid'",
            "UPDATE process_prepared_launches SET \"AcceptedSourceHeaderJson\" = repeat('x', 1048577)"
        }) {
            var failure = await Assert.ThrowsAsync<PostgresException>(() => context.Database.ExecuteSqlRawAsync(invalid));
            Assert.Equal(PostgresErrorCodes.CheckViolation, failure.SqlState);
            Assert.Equal(before, await SourceRowsAsync(context));
        }
        foreach (var invalid in new[] {
            "UPDATE process_accepted_assignment_sources SET \"StepInstanceId\" = '00000000-0000-0000-0000-000000000000'::uuid",
            "UPDATE process_accepted_assignment_sources SET \"Fingerprint\" = 'invalid'",
            "UPDATE process_accepted_assignment_sources SET \"PayloadJson\" = repeat('x', 1048577)"
        }) {
            var failure = await Assert.ThrowsAsync<PostgresException>(() => context.Database.ExecuteSqlRawAsync(invalid));
            Assert.Equal(PostgresErrorCodes.CheckViolation, failure.SqlState);
            Assert.Equal(before, await SourceRowsAsync(context));
        }
        Assert.Equal(before, await SourceRowsAsync(context));
        await using var reopened = new AppDbContext(lease.CreateAppDbContextOptions());
        await reopened.Database.MigrateAsync();
        Assert.Equal(before, await SourceRowsAsync(reopened));
        await reopened.Set<ProcessPreparedLaunchEntity>().Where(item => item.Id == row.Id).ExecuteDeleteAsync();
        Assert.Equal(0, await SourceCountAsync(reopened));
    }

    private static Task<string[]> SourceRowsAsync(AppDbContext context) => context.Database.SqlQueryRaw<string>("""
        SELECT to_jsonb(r)::text AS "Value" FROM process_prepared_launches r
        UNION ALL SELECT to_jsonb(s)::text FROM process_accepted_assignment_sources s ORDER BY "Value"
        """).ToArrayAsync();

    private static Task<int> SourceCountAsync(AppDbContext context)
        => context.Database.SqlQueryRaw<int>("""SELECT count(*)::int AS "Value" FROM process_accepted_assignment_sources""").SingleAsync();

    public enum LegacyState { Empty, Prepared, Accepted }
}
