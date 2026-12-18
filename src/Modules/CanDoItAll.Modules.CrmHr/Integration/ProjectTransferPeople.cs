using CanDoItAll.Modules.Projects;
using Microsoft.EntityFrameworkCore;

namespace CanDoItAll.Modules.CrmHr;

public sealed class ProjectTransferPeople(IDbContextFactory<CrmHrDbContext> contexts, TimeProvider clock) : IProjectTransferPeople {
    public async Task<IReadOnlyList<ProjectTransferPerson>> DescribeAsync(IReadOnlyCollection<Guid> ids, CancellationToken token) {
        await using var db = await contexts.CreateDbContextAsync(token);
        var rows = await Describe(db, db.Set<Party>().Where(row => ids.Contains(row.Id))).ToListAsync(token);
        if (rows.Count != ids.Count) {
            throw new InvalidOperationException("One of the project assignees is unavailable for a person proposal.");
        }
        return rows;
    }

    public async Task<IReadOnlyList<ProjectTransferPerson>> FindCandidatesAsync(ProjectTransferPerson person, CancellationToken token) {
        await using var db = await contexts.CreateDbContextAsync(token);
        var name = person.Name.ToUpperInvariant();
        var email = person.PublicEmail?.ToLowerInvariant();
        var parties = db.Set<Party>().Where(row => row.DisplayName.ToUpper() == name || email != null &&
            db.Set<PartyContactPoint>().Any(point => point.PartyId == row.Id && point.ContactType == PartyContactType.Email &&
                point.IsPublic && point.IsPrimary && point.NormalizedValue == email));
        return await Describe(db, parties).Take(11).ToListAsync(token);
    }

    private IQueryable<ProjectTransferPerson> Describe(CrmHrDbContext db, IQueryable<Party> parties) {
        var now = clock.GetUtcNow();
        return from party in parties.AsNoTracking()
               where party.PartyType == PartyType.Person && party.LifecycleStatus != PartyLifecycleStatus.Archived &&
                     party.LifecycleStatus != PartyLifecycleStatus.Inactive
               orderby party.Id
               select new ProjectTransferPerson(party.Id, party.DisplayName,
                   db.Set<PartyContactPoint>().Where(point => point.PartyId == party.Id && point.ContactType == PartyContactType.Email &&
                       point.IsPublic && point.IsPrimary).OrderBy(point => point.Id).Select(point => point.Value).FirstOrDefault(),
                   (from link in db.Set<PartyOrganizationAffiliation>()
                    join company in db.Set<Party>() on link.OrganizationPartyId equals company.Id
                    where link.PersonPartyId == party.Id && link.IsPrimary && (link.ValidFromUtc == null || link.ValidFromUtc <= now) &&
                          (link.ValidToUtc == null || link.ValidToUtc > now)
                    orderby link.Id
                    select company.DisplayName).FirstOrDefault());
    }
}
