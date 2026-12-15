using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CanDoItAll.Modules.Projects;

public enum ProjectMemberRole { Reader = 1, Editor, Manager }

[Flags]
public enum ProjectWorkspaceFeatures {
    None = 0,
    EditStructure = 1,
    EditMetadata = 2,
    Files = 4,
    Gantt = 8,
    EditSchedule = 16,
    ManagerSummary = 32,
    SendFilesToModel = 64
}

public static class ProjectWorkspaceAccess {
    public const ProjectWorkspaceFeatures Read = ProjectWorkspaceFeatures.Files | ProjectWorkspaceFeatures.Gantt | ProjectWorkspaceFeatures.ManagerSummary;
    public const ProjectWorkspaceFeatures ChangeFileContent = ProjectWorkspaceFeatures.Files | ProjectWorkspaceFeatures.EditStructure;
    public const ProjectWorkspaceFeatures ModelFileAccess = ProjectWorkspaceFeatures.Files | ProjectWorkspaceFeatures.SendFilesToModel;
    private const ProjectWorkspaceFeatures ReaderCeiling = Read | ProjectWorkspaceFeatures.SendFilesToModel;
    public const ProjectWorkspaceFeatures All = ReaderCeiling | ProjectWorkspaceFeatures.EditStructure | ProjectWorkspaceFeatures.EditMetadata | ProjectWorkspaceFeatures.EditSchedule;

    public static ProjectWorkspaceFeatures Defaults(ProjectMemberRole role) => ProjectWorkspaceFeatures.Files |
        (role >= ProjectMemberRole.Editor ? ProjectWorkspaceFeatures.EditStructure | ProjectWorkspaceFeatures.EditMetadata : 0);

    public static ProjectWorkspaceFeatures Ceiling(ProjectMemberRole role) => role >= ProjectMemberRole.Editor ? All : ReaderCeiling;

    public static ProjectWorkspaceFeatures AccountCeiling(bool structure, bool metadata) => ReaderCeiling |
        (structure ? ProjectWorkspaceFeatures.EditStructure | ProjectWorkspaceFeatures.EditSchedule : 0) |
        (metadata ? ProjectWorkspaceFeatures.EditMetadata : 0);

    public static ProjectWorkspaceFeatures Effective(ProjectMemberRole role, ProjectWorkspaceFeatures? features, ProjectWorkspaceFeatures account) {
        var effective = (features ?? Defaults(role)) & Ceiling(role) & account;
        return effective.HasFlag(ProjectWorkspaceFeatures.Files) ? effective : effective & ~ProjectWorkspaceFeatures.SendFilesToModel;
    }
}

public sealed class SharedProjectAccessConflictException(string message) : InvalidOperationException(message) { }

public sealed class ProjectMembership {
    public Guid ProjectId { get; init; }
    public Guid LifetimeId { get; init; }
    public Guid AccountId { get; init; }
    public ProjectMemberRole Role { get; set; }
    public ProjectWorkspaceFeatures? Features { get; set; }
}

internal sealed class ProjectMembershipConfiguration : IEntityTypeConfiguration<ProjectMembership> {
    public void Configure(EntityTypeBuilder<ProjectMembership> builder) {
        builder.ToTable("Projects_Memberships", table => table.HasCheckConstraint("CK_ProjectMembership_Role", "\"Role\" BETWEEN 1 AND 3"));
        builder.HasKey(member => new { member.ProjectId, member.LifetimeId, member.AccountId });
        builder.HasIndex(member => new { member.AccountId, member.ProjectId, member.LifetimeId });
        builder.HasOne<Project>().WithMany().HasForeignKey(member => member.ProjectId).OnDelete(DeleteBehavior.Cascade);
    }
}
