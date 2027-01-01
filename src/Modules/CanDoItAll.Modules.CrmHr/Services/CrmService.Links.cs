using Microsoft.EntityFrameworkCore;

namespace CanDoItAll.Modules.CrmHr;

public enum CrmLinkKind { Account, Opportunity, Interaction }
public sealed record CrmLinkTarget(Guid Id, Guid AccountId, string Title);

public sealed partial class CrmService {
    public async Task<IReadOnlyList<CrmLinkTarget>> FindLinkTargetsAsync(CrmLinkKind kind, string search, Guid? id,
        CancellationToken token) {
        if (search.Length > PartyRecordQueryLimits.MaximumSearchLength || id == Guid.Empty) {
            throw new ArgumentException("Invalid CRM target query.");
        }
        await using var db = await dbContextFactory.CreateDbContextAsync(token);
        var accounts = db.Set<Party>().Where(row => row.PartyType == PartyType.Organization &&
            !row.IsSensitive && row.LifecycleStatus != PartyLifecycleStatus.Archived);
        var associations = db.Set<InteractionPartyLink>().Where(row => row.Role == InteractionPartyRole.Account);
        var candidates = kind switch {
            CrmLinkKind.Account => accounts.Select(row => new { row.Id, AccountId = row.Id, Title = row.DisplayName }),
            CrmLinkKind.Opportunity => from row in db.Set<Opportunity>()
                                       join account in accounts on row.AccountPartyId equals account.Id
                                       select new { row.Id, AccountId = account.Id, row.Title },
            CrmLinkKind.Interaction => (from row in db.Set<InteractionRecord>()
                                        join link in associations on row.Id equals link.InteractionId
                                        join account in accounts on link.PartyId equals account.Id
                                        where !associations.Any(other => other.InteractionId == row.Id && other.PartyId != account.Id)
                                        select new { row.Id, AccountId = account.Id, Title = row.Subject }).Distinct(),
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
        if (id is { } exact) {
            candidates = candidates.Where(row => row.Id == exact);
        }
        var term = search.Trim().ToUpperInvariant();
        if (term.Length > 0) {
            candidates = candidates.Where(row => row.Title.ToUpper().Contains(term));
        }
        return await candidates.Where(row => row.Title.Trim() != string.Empty).OrderBy(row => row.Title).ThenBy(row => row.Id)
            .Take(PartyRecordQueryLimits.DefaultPageSize)
            .Select(row => new CrmLinkTarget(row.Id, row.AccountId, row.Title)).ToArrayAsync(token);
    }
}
