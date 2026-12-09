using CanDoItAll.Infrastructure.Persistence;
using CanDoItAll.Modules.Projects;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CanDoItAll.Modules.CrmHr;

public sealed class ProjectAssigneeNameGrant {
    public Guid ProjectId { get; init; }
    public Guid LifetimeId { get; init; }
    public Guid AccountId { get; init; }
    public Guid PartyId { get; init; }
}

internal sealed class ProjectAssigneeNameGrantConfiguration : IEntityTypeConfiguration<ProjectAssigneeNameGrant> {
    public void Configure(EntityTypeBuilder<ProjectAssigneeNameGrant> builder) {
        builder.ToTable("CrmHr_ProjectAssigneeNameGrants");
        builder.HasKey(row => new { row.ProjectId, row.LifetimeId, row.AccountId, row.PartyId });
        builder.HasOne<Party>().WithMany().HasForeignKey(row => row.PartyId).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class ProjectAssigneeDisclosure(DbContextOptions<CrmHrDbContext> options, CoordinatedDatabaseTransaction transactions)
    : IProjectAssigneeDisclosure {
    public async Task<IReadOnlyDictionary<Guid, string>> ReadNamesAsync(ProjectWriteAdmission project, SharedProjectActor audience,
        IReadOnlyCollection<Guid> partyIds, CancellationToken token) {
        await using var context = await OpenAsync(token);
        var parties = context.Set<Party>().AsNoTracking().Where(row => partyIds.Contains(row.Id));
        if (audience is SharedProjectActor.Member member) {
            var grants = ForMember(context, project, member.AccountId);
            parties = parties.Where(party => grants.Any(grant => grant.PartyId == party.Id));
        } else if (audience is not SharedProjectActor.Administrator) {
            throw new UnauthorizedAccessException();
        }
        return await parties.Select(row => new { row.Id, row.DisplayName }).ToDictionaryAsync(row => row.Id, row => row.DisplayName, token);
    }

    public async Task SetAsync(ProjectWriteAdmission project, Guid accountId, Guid partyId, bool allowed, CancellationToken token) {
        await using var context = await OpenAsync(token);
        var match = ForMember(context, project, accountId).Where(grant => grant.PartyId == partyId);
        if (!allowed) {
            await match.ExecuteDeleteAsync(token);
            return;
        }
        if (await match.AnyAsync(token)) {
            return;
        }
        if (!await context.Set<Party>().AnyAsync(party => party.Id == partyId, token)) {
            throw new InvalidOperationException("The selected CRM party is unavailable.");
        }
        context.Add(new ProjectAssigneeNameGrant { ProjectId = project.ProjectId, LifetimeId = project.LifetimeId, AccountId = accountId, PartyId = partyId });
        await context.SaveChangesAsync(token);
    }

    public async Task RemoveMemberAsync(ProjectWriteAdmission project, Guid accountId, CancellationToken token) {
        await using var context = await OpenAsync(token);
        await ForMember(context, project, accountId).ExecuteDeleteAsync(token);
    }

    private Task<CrmHrDbContext> OpenAsync(CancellationToken token) =>
        transactions.CreateEnlistedAsync(options, static configured => new CrmHrDbContext(configured), token);

    private static IQueryable<ProjectAssigneeNameGrant> ForMember(CrmHrDbContext context, ProjectWriteAdmission project, Guid accountId) =>
        context.Set<ProjectAssigneeNameGrant>().Where(row => row.ProjectId == project.ProjectId && row.LifetimeId == project.LifetimeId && row.AccountId == accountId);
}
