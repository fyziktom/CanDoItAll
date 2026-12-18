using CanDoItAll.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CanDoItAll.Modules.Workbench;

public sealed record TransferProviderCharge(Guid InvocationId, DateTimeOffset CompletedUtc, long Tokens, decimal? Usd);

public interface ITransferProviderHistory {
    Task<IReadOnlyList<TransferProviderCharge>> ReadAsync(Guid submitterId, Guid projectId,
        ProjectSubmissionCostWindow window, CancellationToken token);
}

public sealed class TransferredProjectCharge {
    public Guid InvocationId { get; init; }
    public Guid TicketId { get; init; }
    public Guid ProjectId { get; init; }
    public Guid LifetimeId { get; init; }
    public Guid SourceProfileId { get; init; }
    public Guid SourceProjectId { get; init; }
    public Guid SourceLifetimeId { get; init; }
    public Guid SubmitterId { get; init; }
    public Guid? ReviewerId { get; init; }
    public DateTimeOffset CompletedUtc { get; init; }
    public long Tokens { get; init; }
    public decimal? Usd { get; init; }
}

internal sealed class TransferredProjectChargeConfiguration : IEntityTypeConfiguration<TransferredProjectCharge> {
    public void Configure(EntityTypeBuilder<TransferredProjectCharge> builder) {
        builder.ToTable("Workbench_TransferredProjectCharges");
        builder.HasKey(item => item.InvocationId);
        builder.Property(item => item.InvocationId).ValueGeneratedNever();
        builder.HasIndex(item => new { item.ProjectId, item.LifetimeId, item.CompletedUtc });
    }
}

public sealed class TransferredProjectHistory(IDbContextFactory<WorkbenchDbContext> contexts) {
    public async Task<IReadOnlyList<ProjectAccountExpense>> ReadAsync(IReadOnlySet<ProjectCostScope> scopes,
        DateTimeOffset? from, DateTimeOffset through, CancellationToken token) {
        await using var db = await contexts.CreateDbContextAsync(token);
        var projects = scopes.Select(item => item.ProjectId).ToArray();
        var query = db.Set<TransferredProjectCharge>().AsNoTracking()
            .Where(item => projects.Contains(item.ProjectId) && item.CompletedUtc <= through);
        if (from.HasValue) {
            query = query.Where(item => item.CompletedUtc >= from.Value);
        }
        var days = await query.GroupBy(item => new { item.ProjectId, item.LifetimeId, item.CompletedUtc.Year, item.CompletedUtc.Month, item.CompletedUtc.Day })
            .Select(group => new {
                group.Key, Count = group.Count(), Tokens = group.Sum(item => item.Tokens),
                Cost = group.Sum(item => item.Usd ?? 0), Unpriced = group.Count(item => item.Usd == null)
            }).ToListAsync(token);
        return days.Where(day => scopes.Contains(new(day.Key.ProjectId, day.Key.LifetimeId)))
            .Select(day => new ProjectAccountExpense(ProjectManagerCostCategory.TransferredUsage,
                new(day.Key.Year, day.Key.Month, day.Key.Day), day.Count, day.Tokens, day.Cost, day.Unpriced)).ToArray();
    }
}
