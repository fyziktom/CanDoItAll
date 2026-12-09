using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CanDoItAll.Modules.Projects;

public enum ProjectMemberRole { Reader = 1, Editor, Manager }

public sealed class ProjectMembership {
    public Guid ProjectId { get; init; }
    public Guid LifetimeId { get; init; }
    public Guid AccountId { get; init; }
    public ProjectMemberRole Role { get; set; }
}

internal sealed class ProjectMembershipConfiguration : IEntityTypeConfiguration<ProjectMembership> {
    public void Configure(EntityTypeBuilder<ProjectMembership> builder) {
        builder.ToTable("Projects_Memberships", table => table.HasCheckConstraint("CK_ProjectMembership_Role", "\"Role\" BETWEEN 1 AND 3"));
        builder.HasKey(member => new { member.ProjectId, member.LifetimeId, member.AccountId });
        builder.HasIndex(member => new { member.AccountId, member.ProjectId, member.LifetimeId });
        builder.HasOne<Project>().WithMany().HasForeignKey(member => member.ProjectId).OnDelete(DeleteBehavior.Cascade);
    }
}
