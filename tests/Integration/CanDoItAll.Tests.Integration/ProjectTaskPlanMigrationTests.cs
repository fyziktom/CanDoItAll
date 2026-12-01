using CanDoItAll.Composition;
using CanDoItAll.Infrastructure;
using CanDoItAll.Infrastructure.Configuration;
using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Infrastructure.Persistence;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Npgsql;

namespace CanDoItAll.Tests.Integration;

public sealed class ProjectTaskPlanMigrationTests {
    private static readonly DateTimeOffset SavedAt = new(2026, 10, 1, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Canonical_and_owner_receipt_schema_match_and_enforce_the_receipt_constraints() {
        await using var fixture = await Fixture.CreateAsync();
        await using var context = fixture.Canonical();
        await context.Database.MigrateAsync();
        Assert.False(context.Database.HasPendingModelChanges());
        CurrentDatabaseModelAssertions.Canonical(context.Model);
        await using var owner = fixture.Owner();
        Assert.Equal(16, owner.Model.GetEntityTypes().Count());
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
        var binding = await fixture.SeedHistoricalActivationAsync(includeWorkbench: true);
        await SeedProjectsEvidenceAsync(context, fixture.Profile.Profile.Id, binding);
        await InsertReceiptAsync(context, binding.Namespace.Value);
        foreach (var invalid in Enum.GetValues<InvalidReceipt>()) {
            var failure = await Assert.ThrowsAsync<PostgresException>(() => InsertReceiptAsync(context, binding.Namespace.Value, invalid));
            Assert.Equal(PostgresErrorCodes.CheckViolation, failure.SqlState);
            Assert.Single(await context.Set<ProjectTaskPlanReceiptRecord>().ToArrayAsync());
        }
    }

    private static async Task SeedProjectsEvidenceAsync(AppDbContext context, Guid profileId, DatasetActivationBinding binding) {
        var project = new Project { Name = "Retained before task-plan installation", Slug = Guid.NewGuid().ToString("N") };
        context.Add(project);
        await context.SaveChangesAsync();
        var epoch = await context.Set<FiniteOperationEpochRecord>().AsNoTracking()
            .SingleAsync(row => row.NamespaceId == binding.Namespace.Value && row.PoolId == ProjectFiniteOperationPool.Pool.Value && row.State == FiniteOperationEpochState.Open);
        var caller = ProjectMutationCallerScope.LocalWorkspace;
        var operation = new ProjectDefinitionOperation(binding.Namespace, new(epoch.Epoch), Guid.NewGuid(), caller.Bind(binding.Namespace));
        var acknowledgement = new ProjectEditorAcknowledgement(new(new(profileId, project.Id, project.LifetimeId), project.ConcurrencyToken),
            project.Name, project.Description, project.Objective, project.Status, project.CurrentPhase, null, [], [], null);
        var accepted = new ProjectDefinitionAccepted<ProjectEditorAcknowledgement>(operation, ProjectDefinitionResultVersion.VersionOne,
            ProjectDefinitionCommandKind.Replace, epoch.OpenedAtUtc,
            epoch.AdmissionClosesAtUtc.AddMilliseconds(epoch.MutationDeadlineMilliseconds).AddSeconds(epoch.ReplayRetentionSeconds), acknowledgement);
        context.Add(new ProjectDefinitionReceiptRecord {
            NamespaceId = binding.Namespace.Value, Epoch = operation.Epoch.Value, CallerKind = caller.Kind, CallerKey = caller.Key.ToArray(),
            OperationId = operation.Id, SchemaVersion = 1, NormalizationVersion = 1, ResultVersion = 1,
            CommandKind = ProjectDefinitionCommandKind.Replace, SemanticDigest = new byte[32], ProjectId = project.Id,
            LifetimeId = project.LifetimeId, AcceptedRevision = project.ConcurrencyToken, AcceptedAtUtc = accepted.AcceptedAtUtc,
            AcceptedPayload = ProjectDefinitionOperationCodec.EncodeAccepted(accepted, ProjectDefinitionLimits.VersionOneMaximum).ToArray()
        });
        var historical = Guid.NewGuid();
        context.Add(new FiniteOperationStateRecord {
            NamespaceId = historical, PoolId = ProjectFiniteOperationPool.Pool.Value, RetentionProtocolVersion = 1, CurrentEpoch = 3, RetiredThroughEpoch = 1
        });
        context.Add(new FiniteOperationEpochRecord {
            NamespaceId = historical, PoolId = ProjectFiniteOperationPool.Pool.Value, Epoch = 2, State = FiniteOperationEpochState.Closed,
            OpenedAtUtc = SavedAt, AdmissionClosesAtUtc = SavedAt.AddDays(1), ClosedAtUtc = SavedAt.AddDays(2),
            MutationDeadlineMilliseconds = 17000, ReplayRetentionSeconds = 900000
        });
        await context.SaveChangesAsync();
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

    private sealed class Fixture(PostgresTestDatabaseLease lease, CanDoItAllTestEnvironment environment) : IAsyncDisposable {
        internal ResolvedDatabaseProfile Profile { get; } = new(new DatabaseProfileRecord {
            Id = Guid.NewGuid(), ProviderKind = DatabaseProviderKind.PostgreSql
        }, DatabaseProfileResolutionSource.ExplicitOverride, lease.ConnectionString);
        internal AppDbContext Canonical() => new(lease.CreateAppDbContextOptions());
        internal WorkbenchDbContext Owner() => new(new DbContextOptionsBuilder<WorkbenchDbContext>().UseNpgsql(lease.ConnectionString).Options);

        internal async Task<DatasetActivationBinding> SeedHistoricalActivationAsync(bool includeWorkbench = false) {
            await using var context = Canonical();
            FiniteOperationPoolId[] pools = includeWorkbench
                ? [ProjectFiniteOperationPool.Pool, WorkbenchTaskPlanFiniteOperations.Pool]
                : [ProjectFiniteOperationPool.Pool];
            return await HistoricalDatasetActivation.SeedSharedRowsAsync(context, Files(), Profile.Profile.Id, SavedAt, pools);
        }

        private DatasetActivationService Files() {
            var policies = new PhysicalFileSystemPathPolicyFactory();
            var writer = new DurableFileWriter(policies);
            var paths = new ControlPlanePathResolver(Options.Create(new ControlPlaneOptions { RootPath = environment.ControlPlaneRootPath }),
                environment.CreateHostEnvironment(nameof(ProjectTaskPlanMigrationTests)), writer);
            return new(paths, writer, policies);
        }

        internal static async Task<Fixture> CreateAsync() {
            AppDbContextModelRegistry.ConfigureAssemblies(ModuleAssemblies.All);
            var lease = PostgresTestDatabaseLease.Create("task-plan-migration");
            CanDoItAllTestEnvironment? environment = null;
            try {
                environment = CanDoItAllTestEnvironment.Create("task-plan-migration");
                var fixture = new Fixture(lease, environment);
                return fixture;
            } catch {
                try {
                    await lease.DisposeAsync();
                } finally {
                    if (environment is not null) {
                        await environment.DisposeAsync();
                    }
                }
                throw;
            }
        }

        public async ValueTask DisposeAsync() {
            try {
                await lease.DisposeAsync();
            } finally {
                await environment.DisposeAsync();
            }
        }
    }
}
