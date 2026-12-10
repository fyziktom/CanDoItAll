using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Modules.CrmHr;
using CanDoItAll.Modules.Workspace.ApiAccess;
using Microsoft.EntityFrameworkCore;

namespace CanDoItAll.Web.Collaboration;

internal sealed class FederatedAccountPolicy(SharedOpenIdOptions external) : IFederatedAccountPolicy {
    public bool UsesIdentityProvider(Guid accountId) => external.Accounts.ContainsValue(accountId);
}

internal sealed class SharedAccountWorkforce(IDbContextFactory<CrmHrDbContext> contexts, TimeProvider clock) : IAccountWorkforceProvisioning {
    public async Task VerifyPersonAsync(Guid party, bool external, CancellationToken token) {
        await using var db = await contexts.CreateDbContextAsync(token);
        await RequirePersonAsync(db, party, external, token);
    }

    private static async Task RequirePersonAsync(CrmHrDbContext db, Guid id, bool external, CancellationToken token) {
        if (!await db.Set<Party>().AnyAsync(person => person.Id == id && person.PartyType == PartyType.Person &&
                person.LifecycleStatus != PartyLifecycleStatus.Archived && person.LifecycleStatus != PartyLifecycleStatus.Inactive, token)) {
            throw new ArgumentException("Select an active CRM person for this account.");
        }
        var classification = await db.Set<WorkforceProfile>().Where(profile => profile.PartyId == id)
            .Select(profile => (WorkforceKind?)profile.WorkforceKind).SingleOrDefaultAsync(token);
        if (classification.HasValue && (external ? classification is not (WorkforceKind.Contractor or WorkforceKind.Freelancer)
                : classification != WorkforceKind.Employee)) {
            throw new ArgumentException("The selected person's workforce classification differs from the requested affiliation.");
        }
    }

    public async Task EnsureAsync(ApiUserRecord account, CancellationToken token) {
        var id = account.WorkforcePartyId ?? throw new InvalidOperationException("The workforce person is missing.");
        var now = clock.GetUtcNow();
        await using var db = await contexts.CreateDbContextAsync(token);
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, token);
        var person = await db.Set<Party>().FindAsync([id], token);
        if (person is null && id == account.Id) {
            db.Add(new Party { Id = id, PartyType = PartyType.Person, DisplayName = account.DisplayName, LifecycleStatus = PartyLifecycleStatus.Active,
                CreatedAtUtc = now, UpdatedAtUtc = now, LastChangedBy = nameof(SharedAccountWorkforce) });
        } else {
            await RequirePersonAsync(db, id, account.ExternalWorkforce, token);
        }
        var existing = await db.Set<WorkforceProfile>().SingleOrDefaultAsync(profile => profile.PartyId == id, token);
        var classification = existing?.WorkforceKind ?? (account.ExternalWorkforce ? WorkforceKind.Contractor : WorkforceKind.Employee);
        if (existing is null) {
            db.Add(new WorkforceProfile { PartyId = id, WorkforceKind = classification, CapacityHoursPerWeek = 0, Status = "Active" });
        }
        var role = classification switch {
            WorkforceKind.Employee => PartyRoleKind.Employee,
            WorkforceKind.Freelancer => PartyRoleKind.Freelancer,
            _ => PartyRoleKind.Contractor
        };
        if (!await db.Set<PartyRoleAssignment>().AnyAsync(row => row.PartyId == id && row.RoleKind == role && row.ValidToUtc == null, token)) {
            db.Add(new PartyRoleAssignment { PartyId = id, RoleKind = role, ValidFromUtc = now });
        }
        await db.SaveChangesAsync(token);
        await tx.CommitAsync(token);
    }
}
