using System.Text.Json;
using CanDoItAll.Composition;
using CanDoItAll.Infrastructure.Persistence;
using CanDoItAll.Processes.Persistence;
using CanDoItAll.Processes.Runtime;
using CanDoItAll.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace CanDoItAll.Tests.Integration.Processes;

public sealed class ProcessDecisionPolicyMigrationTests {
    [Fact]
    public async Task Fresh_database_enforces_utf8_storage_bound_and_preserves_the_accepted_policy() {
        AppDbContextModelRegistry.ConfigureAssemblies(ModuleAssemblies.All);
        await using var lease = PostgresTestDatabaseLease.Create("process-decision-policy-migration");
        await using var context = new AppDbContext(lease.CreateAppDbContextOptions());
        await context.Database.MigrateAsync();
        var row = LegacyRow();
        context.Add(row);
        await context.SaveChangesAsync();
        foreach (var invalid in new[] { string.Empty, new string('x', ProcessDecisionDataPolicyAdmission.MaximumUtf8Bytes + 1),
            new string('漢', ProcessDecisionDataPolicyAdmission.MaximumUtf8Bytes / 3 + 1) }) {
            var failure = await Assert.ThrowsAsync<PostgresException>(() => context.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE process_runtime_step_assignments SET "DecisionDataPolicyJson" = {invalid} WHERE "RunId" = {row.RunId}
                """));
            Assert.Equal(PostgresErrorCodes.CheckViolation, failure.SqlState);
            Assert.Equal("CK_process_runtime_step_assignments_decision_policy", failure.ConstraintName);
        }
        var policy = ProcessDecisionPolicyFixture.Create(new(Guid.NewGuid()), new(row.StepInstanceId));
        var encoded = ProcessDecisionDataPolicyAdmissionCodec.Serialize(policy);
        await context.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE process_runtime_step_assignments SET "DecisionDataPolicyJson" = {encoded} WHERE "RunId" = {row.RunId}
            """);
        Assert.Equal(encoded, (await context.Set<ProcessRuntimeStepAssignmentEntity>().AsNoTracking().SingleAsync()).DecisionDataPolicyJson);
    }

    private static ProcessRuntimeStepAssignmentEntity LegacyRow() => new() {
        RunId = Guid.NewGuid(), StepInstanceId = Guid.NewGuid(), PlanId = Guid.NewGuid(), StepKey = "retained-step",
        RoleKey = "retained-role", RoleResourceKey = "retained-resource", RoleDisplayName = "Original role",
        ExecutorKind = "agent", ExecutorId = Guid.NewGuid().ToString("D"), ExecutorDisplayName = "Original executor",
        Prompt = "First line\nSecond line — 漢字", ReadinessHash = "original-readiness", AssignmentReason = "Original assignment",
        ProducedArtifactSlotIds = Guid.NewGuid().ToString("D"), RequiredArtifactSlotIds = string.Empty,
        AllowedOperations = "read", OperationTargetScope = "project", LaunchVariablesJson = " { \"key\" : \"value\" } ",
        CapabilityScopeJson = "{}", BranchGateSourceStepKey = "parent", BranchGateRequiredOutcomeKey = "ready",
        CreatedAtUtc = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero)
    };

}
