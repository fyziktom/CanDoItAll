using System.Text.Json;
using CanDoItAll.Migrations.PostgreSql.Migrations;
using CanDoItAll.Processes.Application;
using CanDoItAll.Processes.Persistence;
using CanDoItAll.Tests.Integration.Processes;
using CanDoItAll.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using static CanDoItAll.Tests.Integration.Processes.ProcessDecisionPersistenceFixture;
using static CanDoItAll.Tests.Integration.ProcessDecisionRefreshDeliveryQueueTests;

namespace CanDoItAll.Tests.Integration;

public sealed class ProcessDecisionRefreshDeliveryMigrationTests {
    [Fact]
    public async Task Database_rejects_invalid_protocol_lease_disposition_and_foreign_identity() {
        await using var app = await TestApplication.CreateAsync();
        await using var context = Context(app.Services);
        await SeedAsync(context);
        var before = await RowsAsync(context);
        const string update = "UPDATE process_decision_refresh_delivery SET ";
        foreach (var invalid in new[] {
            update + "\"ProtocolVersion\" = 2",
            update + "\"ProgressRevision\" = -1",
            update + "\"WakeRevision\" = -1",
            update + "\"LeaseGeneration\" = -1",
            update + "\"LeaseToken\" = gen_random_uuid()",
            update + "\"LeaseExpiresAtUtc\" = clock_timestamp()",
            update + "\"Disposition\" = 4",
            update + "\"Disposition\" = 1",
            update + "\"Disposition\" = 2",
            update + "\"Disposition\" = 3",
            update + "\"Reason\" = 13",
            update + "\"LeaseToken\" = '00000000-0000-0000-0000-000000000000'",
            update + "\"RunId\" = '00000000-0000-0000-0000-000000000000'"
        }) {
            var failure = await Assert.ThrowsAsync<PostgresException>(() => context.Database.ExecuteSqlRawAsync(invalid));
            Assert.Equal(PostgresErrorCodes.CheckViolation, failure.SqlState);
        }
        foreach (var invalid in new[] {
            update + "\"RunId\" = gen_random_uuid()",
            update + "\"AdmissionCommandId\" = gen_random_uuid()",
            update + "\"RootRunId\" = gen_random_uuid()"
        }) {
            var failure = await Assert.ThrowsAsync<PostgresException>(() => context.Database.ExecuteSqlRawAsync(invalid));
            Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, failure.SqlState);
        }
        Assert.Equal(before, await RowsAsync(context));
    }

}
