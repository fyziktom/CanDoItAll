using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CanDoItAll.Modules.Collaboration;

internal sealed class PrivateThreadShare {
    public Guid Id { get; init; }
    public Guid MembershipId { get; init; }
    public Guid RecipientId { get; init; }
    public string RecipientName { get; init; } = string.Empty;
    public long Through { get; init; }
    public bool Follow { get; init; }
    public DateTimeOffset CreatedAtUtc { get; init; }
    public DateTimeOffset ExpiresAtUtc { get; init; }
    public DateTimeOffset? RevokedAtUtc { get; set; }
    public DateTimeOffset? FirstOpenedAtUtc { get; set; }
}

internal sealed class PrivateThreadShareConfiguration : IEntityTypeConfiguration<PrivateThreadShare> {
    public void Configure(EntityTypeBuilder<PrivateThreadShare> builder) {
        builder.ToTable("Collaboration_ThreadShares", table => table.HasCheckConstraint("CK_ThreadShares_Validity",
            "\"ExpiresAtUtc\" > \"CreatedAtUtc\" AND \"Through\" >= 0"));
        builder.HasKey(row => row.Id);
        builder.Property(row => row.Id).ValueGeneratedNever();
        builder.HasOne<PrivateMembership>().WithMany().HasForeignKey(row => row.MembershipId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(row => row.RecipientName).HasMaxLength(CollaborationTextLimits.DisplayName);
        builder.HasIndex(row => new { row.MembershipId, row.CreatedAtUtc, row.Id });
        builder.HasIndex(row => new { row.RecipientId, row.ExpiresAtUtc });
    }
}
