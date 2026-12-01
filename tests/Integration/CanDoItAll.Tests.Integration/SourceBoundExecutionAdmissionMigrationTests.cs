using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Infrastructure.Persistence;
using CanDoItAll.Modules.AgentFramework;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.SchedulerPlanner;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.Processes.Application;
using CanDoItAll.Processes.Persistence;
using CanDoItAll.Processes.Runtime;
using CanDoItAll.SharedKernel;
using CanDoItAll.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace CanDoItAll.Tests.Integration;

public sealed class SourceBoundExecutionAdmissionMigrationTests {
    private static readonly DateTimeOffset SavedAt = new(2026, 4, 5, 6, 7, 8, TimeSpan.Zero);

    [Fact]
    public async Task Canonical_constraints_reject_partial_or_empty_project_tuples_and_partial_parent_reservations() {
        await using var environment = CanDoItAllTestEnvironment.Create("source-admission-constraints");
        await using var services = CreateProvider(environment.CreatePostgreSqlProfile("constraints"));
        await using var context = await services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
        await context.Database.MigrateAsync();
        var runtime = NewRuntime();
        context.Add(runtime);
        await context.SaveChangesAsync();
        runtime.ProjectAdmissionDatabaseProfileId = Guid.NewGuid();
        await AssertCheckAsync(context, "CK_process_runtime_states_project_admission");
        runtime.ProjectAdmissionProjectId = Guid.NewGuid();
        runtime.ProjectAdmissionLifetimeId = Guid.Empty;
        await AssertCheckAsync(context, "CK_process_runtime_states_project_admission");
        runtime.ProjectAdmissionLifetimeId = Guid.NewGuid();
        await context.SaveChangesAsync();
        var reservation = new ProjectCreationReservationRecord {
            Id = Guid.NewGuid(), DatabaseProfileId = Guid.NewGuid(), ProjectId = Guid.NewGuid(), LifetimeId = Guid.NewGuid(),
            RequesterId = Guid.NewGuid(), ParentProjectId = Guid.NewGuid(), State = ProjectCreationReservationState.Reserved, CreatedAtUtc = SavedAt
        };
        context.Add(reservation);
        await AssertCheckAsync(context, "CK_Projects_CreationReservation_Parent");
        reservation.ParentLifetimeId = Guid.NewGuid();
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();
        var saved = await context.Set<ProcessRuntimeStateEntity>().SingleAsync();
        Assert.Equal(runtime.ProjectAdmissionLifetimeId, saved.ProjectAdmissionLifetimeId);
        Assert.Equal(reservation.ParentLifetimeId, (await context.Set<ProjectCreationReservationRecord>().SingleAsync()).ParentLifetimeId);
    }

    private static ProcessRuntimeStateEntity NewRuntime() => new() {
        RunId = Guid.NewGuid(), RootRunId = Guid.NewGuid(), PlanId = Guid.NewGuid(), PlanHash = "retained-plan",
        Status = ProcessRuntimeStatus.Completed, UpdatedAtUtc = SavedAt, ConcurrencyToken = Guid.NewGuid()
    };

    private static async Task AssertCheckAsync(AppDbContext context, string constraint) {
        var failure = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
        var postgres = Assert.IsType<PostgresException>(failure.InnerException);
        Assert.Equal(PostgresErrorCodes.CheckViolation, postgres.SqlState);
        Assert.Equal(constraint, postgres.ConstraintName);
    }

    private static ServiceProvider CreateProvider(TestDatabaseProfile profile) {
        var services = new ServiceCollection();
        TestApplicationBootstrap.ConfigureDefaultServices(services, TestApplicationBootstrap.BuildConfiguration(profile),
            new TestHostEnvironment(profile.EnvironmentRootPath, "CanDoItAll.Tests.Integration"));
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }

    public enum RetainedEvidence {
        CreationReservation,
        SchedulerFire,
        ProcessPreparation,
        ScheduleAuthority,
        ProcessProjectAdmission,
        ProcessLaunchPointer
    }
}
