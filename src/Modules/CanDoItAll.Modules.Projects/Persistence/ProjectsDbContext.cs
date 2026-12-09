using CanDoItAll.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CanDoItAll.Modules.Projects;

public sealed class ProjectsDbContext(DbContextOptions<ProjectsDbContext> options) : DbContext(options) {
    internal static IReadOnlyCollection<Type> TransferEntityTypes { get; } = [
        typeof(Project), typeof(ProjectMembership), typeof(ProjectMemberFileGrant), typeof(ProjectPhase),
        typeof(ProjectOptionSelection), typeof(ProjectHierarchyLink), typeof(ProjectRetirementRecord),
        typeof(ProjectCreationReservationRecord), typeof(ProjectDefinitionReceiptRecord),
        typeof(ProjectLifecycleReceiptRecord), typeof(ProjectDeletionCompletionRecord)
    ];

    protected override void OnModelCreating(ModelBuilder modelBuilder) {
        modelBuilder.ApplyConfiguration(new ProjectConfiguration());
        modelBuilder.ApplyConfiguration(new ProjectMembershipConfiguration());
        modelBuilder.ApplyConfiguration(new ProjectMemberFileGrantConfiguration());
        modelBuilder.ApplyConfiguration(new ProjectPhaseConfiguration());
        modelBuilder.ApplyConfiguration(new ProjectOptionSelectionConfiguration());
        modelBuilder.ApplyConfiguration(new ProjectHierarchyLinkConfiguration());
        modelBuilder.ApplyConfiguration(new ProjectRetirementRecordConfiguration());
        modelBuilder.ApplyConfiguration(new ProjectCreationReservationRecordConfiguration());
        modelBuilder.ApplyConfiguration(new ProjectDefinitionReceiptRecordConfiguration());
        modelBuilder.ApplyConfiguration(new ProjectLifecycleReceiptRecordConfiguration());
        modelBuilder.ApplyConfiguration(new ProjectDeletionCompletionRecordConfiguration());
        base.OnModelCreating(modelBuilder);
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess) {
        ApplicationManagedConcurrencyTokens.Stamp(ChangeTracker);
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default) {
        ApplicationManagedConcurrencyTokens.Stamp(ChangeTracker);
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }
}
