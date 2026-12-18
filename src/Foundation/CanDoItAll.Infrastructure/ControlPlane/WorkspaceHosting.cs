using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CanDoItAll.Infrastructure.ControlPlane;

public enum WorkspaceHostingMode { Personal, Shared }

public sealed class WorkspaceHostingOptions {
    public const string SectionName = "WebHost:Collaboration";
    public WorkspaceHostingMode Mode { get; init; }
    public Guid InstanceId { get; init; }
    public Guid ProfileId { get; init; }
    public bool EnableSharedProviderApi { get; init; }

    public bool IsValid() => Mode switch {
        WorkspaceHostingMode.Personal => InstanceId == Guid.Empty && ProfileId == Guid.Empty,
        WorkspaceHostingMode.Shared => InstanceId != Guid.Empty && ProfileId != Guid.Empty,
        _ => false
    };
}

public sealed class WorkspaceHostingRegistration {
    public const int SingletonKey = 1;
    public int Id { get; init; } = SingletonKey;
    public WorkspaceHostingMode Mode { get; init; }
    public Guid? InstanceId { get; init; }
    public Guid? ProfileId { get; init; }
    public string? WorkspaceRoot { get; init; }
}

internal sealed class WorkspaceHostingRegistrationConfiguration : IEntityTypeConfiguration<WorkspaceHostingRegistration> {
    public void Configure(EntityTypeBuilder<WorkspaceHostingRegistration> builder) {
        builder.ToTable("Infrastructure_WorkspaceHosting", table => table.HasCheckConstraint("CK_WorkspaceHosting_Identity", """
            "Id" = 1 AND (("Mode" = 0 AND "InstanceId" IS NULL AND "ProfileId" IS NULL AND "WorkspaceRoot" IS NULL)
            OR ("Mode" = 1 AND "InstanceId" IS NOT NULL AND "ProfileId" IS NOT NULL AND "WorkspaceRoot" IS NOT NULL))
            """));
        builder.HasKey(row => row.Id);
        builder.Property(row => row.Id).ValueGeneratedNever();
    }
}
