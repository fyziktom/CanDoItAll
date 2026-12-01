using CanDoItAll.Composition;
using CanDoItAll.Infrastructure.Persistence;
using CanDoItAll.Modules.AgentFramework;
using CanDoItAll.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using System.Text.Json;

namespace CanDoItAll.Tests.Integration.AgentFramework;

public sealed class WorkflowComponentMigrationTests {
    [Fact]
    public async Task A_retired_instruction_schema_original_cannot_rewrite_the_exact_version_payload() {
        await using var database = PostgresTestDatabaseLease.Create("workflowlegacyschemaoriginal");
        var factory = await WorkflowCatalogConcurrencyPersistenceIntegrationTests.CreateDatabaseFactoryAsync(database);
        var record = new WorkflowDefinitionRecord { WorkflowId = Guid.NewGuid(), VersionId = Guid.NewGuid(), Revision = 1,
            Name = "Retained legacy version", DefinitionJson = "{\"retained\":{\"nullable\":null,\"text\":\"legacy 漢字\"}}",
            InstructionSnapshotSchemaVersion = 0, CreatedAtUtc = DateTimeOffset.UnixEpoch, UpdatedAtUtc = DateTimeOffset.UnixEpoch };
        await using (var arrange = factory.CreateDbContext()) {
            arrange.Add(record);
            await arrange.SaveChangesAsync();
        }
        await using var first = factory.CreateDbContext();
        await using var second = factory.CreateDbContext();
        var current = await first.Set<WorkflowDefinitionRecord>().SingleAsync();
        var obsolete = await second.Set<WorkflowDefinitionRecord>().SingleAsync();
        current.InstructionSnapshotSchemaVersion = 3;
        await first.SaveChangesAsync();
        obsolete.InstructionSnapshotSchemaVersion = 3;
        obsolete.DefinitionJson = "{\"unacknowledgedReplacement\":true}";
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => second.SaveChangesAsync());
        await using var verify = factory.CreateDbContext();
        var stored = await verify.Set<WorkflowDefinitionRecord>().SingleAsync();
        Assert.Equal(record.VersionId, stored.VersionId);
        Assert.Equal(record.DefinitionJson, stored.DefinitionJson);
        Assert.Equal(record.UpdatedAtUtc, stored.UpdatedAtUtc);
        Assert.Equal(3, stored.InstructionSnapshotSchemaVersion);
    }

}
