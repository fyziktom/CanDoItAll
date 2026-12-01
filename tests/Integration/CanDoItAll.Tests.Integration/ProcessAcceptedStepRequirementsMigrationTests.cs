using System.Data.Common;
using CanDoItAll.Composition;
using CanDoItAll.Infrastructure.Persistence;
using CanDoItAll.Processes.Persistence;
using CanDoItAll.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace CanDoItAll.Tests.Integration;

public sealed class ProcessAcceptedStepRequirementsMigrationTests {
    [Fact]
    public async Task New_input_constraints_preserve_requirements() {
        AppDbContextModelRegistry.ConfigureAssemblies(ModuleAssemblies.All);
        await using var lease = PostgresTestDatabaseLease.Create("accepted-requirements-migration");
        await using var context = new AppDbContext(lease.CreateAppDbContextOptions());
        await context.Database.MigrateAsync();
        var launchId = await SeedAsync(context, ProcessAcceptedExecutionInputVersion.OriginalStepRequirements);
        var before = await RowsAsync(context);
        foreach (var invalid in new[] {
            """UPDATE process_accepted_assignment_sources SET "InputVersion" = 3""",
            """UPDATE process_accepted_assignment_sources SET "InputVersion" = 0""",
            """UPDATE process_accepted_assignment_sources SET "InputJson" = NULL""",
            """UPDATE process_accepted_assignment_sources SET "InputFingerprint" = NULL""",
            """UPDATE process_accepted_assignment_sources SET "InputFingerprint" = 'invalid'""",
            """UPDATE process_accepted_assignment_sources SET "InputJson" = repeat('x', 4194305)"""
        }) {
            var error = await Assert.ThrowsAsync<PostgresException>(() => context.Database.ExecuteSqlRawAsync(invalid));
            Assert.Equal(PostgresErrorCodes.CheckViolation, error.SqlState);
            Assert.Equal(before, await RowsAsync(context));
        }
        Assert.Equal(before, await RowsAsync(context));
        Assert.True(await ValidatedAsync(context));
        await context.Set<ProcessPreparedLaunchEntity>().Where(item => item.Id == launchId).ExecuteDeleteAsync();
        Assert.Empty(await context.Set<ProcessAcceptedAssignmentSourceEntity>().ToArrayAsync());
    }

    private static async Task<Guid> SeedAsync(AppDbContext context, ProcessAcceptedExecutionInputVersion version) {
        var preparation = ProcessPreparedLaunchScalingFixture.Create(1, 256);
        var launch = ProcessPreparedLaunchCodec.ToEntity(preparation);
        var source = ProcessAcceptedSourceCodec.Capture(ProcessPreparedLaunchCodec.Read(launch));
        launch.AcceptedAtUtc = launch.PreparedAtUtc;
        launch.AcceptedSourceVersion = ProcessAcceptedSourceVersion.OriginalProjection;
        launch.AcceptedSourceHeaderJson = source.Header.PayloadJson;
        launch.AcceptedSourceHeaderFingerprint = source.Header.Fingerprint;
        var metadata = source.Assignments.Single();
        var domain = "process-accepted-execution-input/v1\n" + source.Header.Fingerprint + "\n" + metadata.Value.Fingerprint + "\n";
        var input = version switch {
            ProcessAcceptedExecutionInputVersion.NotCaptured => null,
            ProcessAcceptedExecutionInputVersion.OriginalAssignment => ProcessAcceptedSourceCodec.Encode(
                preparation.InitialCommit.InitialAssignments!.Single(), domain, ProcessAcceptedExecutionInputCodec.MaximumPayloadUtf8Bytes),
            _ => source.ExecutionInputs[metadata.Key]
        };
        context.Add(launch);
        context.Add(new ProcessAcceptedAssignmentSourceEntity {
            AdmissionId = launch.Id, StepInstanceId = metadata.Key.Value, PayloadJson = metadata.Value.PayloadJson,
            Fingerprint = metadata.Value.Fingerprint, InputVersion = version, InputJson = input?.PayloadJson, InputFingerprint = input?.Fingerprint
        });
        await context.SaveChangesAsync();
        return launch.Id;
    }

    private static Task<bool> ValidatedAsync(AppDbContext context) => context.Database.SqlQueryRaw<bool>("""
        SELECT convalidated AS "Value" FROM pg_constraint
        WHERE conname = 'CK_process_accepted_execution_input' AND conrelid = 'process_accepted_assignment_sources'::regclass
        """).SingleAsync();

    private static Task<string[]> RowsAsync(AppDbContext context) => context.Database.SqlQueryRaw<string>("""
        SELECT to_jsonb(p)::text AS "Value" FROM process_prepared_launches p
        UNION ALL SELECT to_jsonb(s)::text FROM process_accepted_assignment_sources s ORDER BY "Value"
        """).ToArrayAsync();

}
