using CanDoItAll.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace CanDoItAll.AgentFramework.ProviderHistory.Persistence;

public sealed record ActiveProviderTransfer(Guid TransferId, Guid HostId, Guid ResourceId, DateTimeOffset CreatedAtUtc);

public sealed class SharedProviderDispatchReservations(
    IDbContextFactory<ProviderHistoryDbContext> factory,
    IDatabaseRuntimeState runtime,
    IDatabaseRuntimeWriteFence writeFence,
    TimeProvider clock,
    IConfiguration? configuration = null) : IProviderDispatchReservations, IProviderDispatchReports {
    private readonly ProviderDispatchPolicy policy = new(configuration);
    private readonly Guid host = Guid.NewGuid();
    private readonly Lazy<DatabaseRuntimeSnapshot> partition = new(runtime.GetSnapshot);

    public ProviderSharedResource? Resolve(Guid providerId) => policy.Resolve(providerId);

    public async Task VerifyProfileAsync(CancellationToken cancellationToken) {
        if (policy.Shared) {
            await WriteAsync(async (db, token) => {
                await VerifyConfigurationAsync(db, token);
                return true;
            }, cancellationToken);
            return;
        }
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        if (db.Database.IsRelational() && await db.Set<DispatchResourceRow>().AnyAsync(cancellationToken)) {
            throw new ProviderReservationRejectedException();
        }
    }

    public async Task<IReadOnlyList<ActiveProviderTransfer>> ReadActiveAsync(Guid resourceId, CancellationToken cancellationToken) {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        return await db.Set<DispatchTransferRow>()
            .Where(row => row.ResourceId == resourceId && row.ReleasedAtUtc == null)
            .OrderBy(row => row.CreatedAtUtc).ThenBy(row => row.Id)
            .Take(1024)
            .Select(row => new ActiveProviderTransfer(row.Id, row.HostId, row.ResourceId, row.CreatedAtUtc))
            .ToListAsync(cancellationToken);
    }

    public Task<ProviderChargeState> ConfirmIsolatedTransferStoppedAsync(ActiveProviderTransfer stopped, CancellationToken cancellationToken) =>
        CompleteAsync(stopped.TransferId, true, null, release: true, cancellationToken, stopped);

    public async Task<ProviderDispatchReport> ReadThroughAsync(Guid budgetId, DateTimeOffset throughUtc,
        CancellationToken cancellationToken) {
        var currency = policy.Budget(budgetId).Currency;
        var cutoff = throughUtc.ToUniversalTime();
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        var transfers = from transfer in db.Set<DispatchTransferRow>()
                        join resource in db.Set<DispatchResourceRow>() on transfer.ResourceId equals resource.Id
                        where resource.BudgetId == budgetId && transfer.State != ProviderChargeState.NotSent
                        select new {
                            resource.BudgetId, transfer.Amount, transfer.CreatedAtUtc,
                            Visible = transfer.ReleasedAtUtc <= cutoff && transfer.State == ProviderChargeState.Settled
                        };
        var group = await transfers.GroupBy(row => row.BudgetId).Select(rows => new {
            Amount = rows.Sum(row => row.Visible ? row.Amount ?? 0m : 0m),
            Settled = rows.Count(row => row.Visible),
            Pending = rows.Count(row => !row.Visible),
            Oldest = rows.Min(row => row.Visible ? (DateTimeOffset?)null : row.CreatedAtUtc)
        }).SingleOrDefaultAsync(cancellationToken);
        return new(currency, group?.Amount ?? 0m, group?.Settled ?? 0, group?.Pending ?? 0, group?.Oldest);
    }

    public Task<bool> TryReserveAsync(ProviderTransferReservation reservation, CancellationToken cancellationToken) {
        var resource = policy.Resolve(reservation.ProviderId) ?? throw new ProviderReservationRejectedException();
        var attempts = reservation.Attempts.ToArray();
        var maximum = Validate(reservation, attempts, resource);
        return WriteAsync(async (db, token) => {
            await VerifyConfigurationAsync(db, token);
            if (resource.Budget is { } limit) {
                await db.Database.ExecuteSqlAsync($"""
                    INSERT INTO "ProviderHistory_DispatchBudgets" ("Id","Currency","Limit","Spent","Reserved","Suspended")
                    VALUES ({limit.Id},{limit.Currency},{limit.Limit},0,0,false) ON CONFLICT ("Id") DO NOTHING
                    """, token);
                var budget = await LockBudgetAsync(db, limit, token);
                if (budget.Suspended || maximum > budget.Limit - budget.Reserved - budget.Spent) {
                    throw new ProviderReservationRejectedException();
                }
                budget.Reserved += maximum;
            }
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO "ProviderHistory_DispatchResources" ("Id","ConfigurationHash","Capacity","PerAccount","BudgetId")
                VALUES ({resource.Id},{policy.Hash},{resource.Capacity},{resource.PerAccount},{resource.Budget?.Id})
                ON CONFLICT ("Id") DO NOTHING
                """, token);
            await LockResourceAsync(db, resource.Id, token);
            var active = db.Set<DispatchTransferRow>().Where(row => row.ResourceId == resource.Id && row.ReleasedAtUtc == null);
            if (await active.CountAsync(token) >= resource.Capacity ||
                resource.PerAccount > 0 && await active.CountAsync(row => row.AccountId == reservation.AccountId, token) >= resource.PerAccount ||
                reservation.Background && await active.CountAsync(row => row.Background, token) >= Math.Max(1, resource.Capacity / 2)) {
                return false;
            }
            db.Add(new DispatchTransferRow {
                Id = reservation.TransferId, ResourceId = resource.Id, HostId = host,
                AccountId = reservation.AccountId, Background = reservation.Background,
                CreatedAtUtc = clock.GetUtcNow(), State = ProviderChargeState.Reserved,
                Reserved = maximum, Currency = resource.Budget?.Currency
            });
            foreach (var item in attempts) {
                db.Add(new DispatchAttemptRow {
                    Id = item.Id.Value, TransferId = reservation.TransferId,
                    Ceiling = item.Maximum, TariffHash = item.TariffHash
                });
            }
            return true;
        }, cancellationToken, commit: static accepted => accepted);
    }

    public Task ReleaseAsync(Guid transferId, bool sent, ProviderTransferCharge? charge, CancellationToken cancellationToken) =>
        CompleteAsync(transferId, sent, charge, release: true, cancellationToken);

    public Task<ProviderChargeState> ReconcileAsync(Guid transferId, ProviderTransferCharge charge, CancellationToken cancellationToken) =>
        CompleteAsync(transferId, true, charge, release: false, cancellationToken);

    public Task<ProviderBudgetBalance> ReadBudgetAsync(Guid budgetId, CancellationToken cancellationToken) =>
        WriteAsync(async (db, token) => {
            var limit = policy.Budget(budgetId);
            var row = await db.Set<DispatchBudgetRow>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == budgetId, token);
            if (row is null) {
                return new ProviderBudgetBalance(0, 0, limit.Limit, false, limit.Currency);
            }
            VerifyBudget(row, limit);
            return new ProviderBudgetBalance(row.Spent, row.Reserved, row.Limit - row.Spent - row.Reserved,
                row.Suspended, row.Currency);
        }, cancellationToken);

    private Task<ProviderChargeState> CompleteAsync(Guid id, bool sent, ProviderTransferCharge? charge,
        bool release, CancellationToken cancellationToken, ActiveProviderTransfer? stopped = null) {
        var receipt = charge is null ? null : DispatchReceipt.Capture(charge, clock.GetUtcNow());
        return WriteAsync(async (db, token) => {
            var owner = await (from transfer in db.Set<DispatchTransferRow>()
                               join resource in db.Set<DispatchResourceRow>() on transfer.ResourceId equals resource.Id
                               where transfer.Id == id
                               select new { resource.Id, resource.BudgetId }).SingleOrDefaultAsync(token)
                        ?? throw new ProviderReservationRejectedException();
            var budget = owner.BudgetId is { } budgetId ? await LockBudgetAsync(db, policy.Budget(budgetId), token) : null;
            await LockResourceAsync(db, owner.Id, token);
            var transferRow = await db.Set<DispatchTransferRow>().SingleAsync(row => row.Id == id, token);
            var verifiedOwner = stopped is null ? transferRow.HostId == host :
                transferRow.HostId != host && transferRow.HostId == stopped.HostId && transferRow.ResourceId == stopped.ResourceId &&
                transferRow.CreatedAtUtc == stopped.CreatedAtUtc && transferRow.ReleasedAtUtc is null;
            if (release && !verifiedOwner || !release && transferRow.ReleasedAtUtc is null ||
                transferRow.ResourceId != owner.Id || !sent && receipt is not null) {
                throw new ProviderReservationRejectedException();
            }
            if (budget is null) {
                db.Remove(transferRow);
                return sent ? ProviderChargeState.Uncertain : ProviderChargeState.NotSent;
            }
            if (transferRow.ReleasedAtUtc is null) {
                transferRow.ReleasedAtUtc = clock.GetUtcNow();
                if (!sent) {
                    budget.Reserved -= transferRow.Reserved;
                    transferRow.State = ProviderChargeState.NotSent;
                } else {
                    transferRow.State = ProviderChargeState.Uncertain;
                }
            }
            if (receipt is not null && transferRow.State != ProviderChargeState.Disputed) {
                var items = await db.Set<DispatchAttemptRow>().Where(x => x.TransferId == id).ToListAsync(token);
                ApplyReceipt(budget, transferRow, items, receipt);
            }
            return transferRow.State;
        }, cancellationToken);
    }

    private static void ApplyReceipt(DispatchBudgetRow budget, DispatchTransferRow transfer,
        List<DispatchAttemptRow> attempts, DispatchReceipt receipt) {
        if (transfer.State == ProviderChargeState.NotSent || receipt.Currency != budget.Currency ||
            receipt.VerifiedAmount(attempts) is not { } amount || amount < 0 ||
            transfer.Amount is { } previous && amount != previous ||
            transfer.Amount is null && amount > decimal.MaxValue - budget.Spent) {
            transfer.ConflictingReceipt = receipt;
            transfer.State = ProviderChargeState.Disputed;
            budget.Suspended = true;
            return;
        }
        if (transfer.Amount is null) {
            budget.Reserved -= transfer.Reserved;
            budget.Spent += amount;
            budget.Suspended |= budget.Spent > budget.Limit - budget.Reserved;
            transfer.Amount = amount;
            transfer.State = ProviderChargeState.Settled;
        }
        transfer.ReportedTotal ??= receipt.Total;
        if (receipt.Items.Count > 0) {
            foreach (var attempt in attempts) {
                attempt.Amount = receipt.Items[attempt.Id];
            }
        }
    }

    private static decimal Validate(ProviderTransferReservation reservation, ProviderAttemptCeiling[] attempts, ProviderSharedResource resource) {
        if (reservation.TransferId == Guid.Empty || reservation.AccountId == Guid.Empty ||
            (resource.PerAccount > 0 || resource.Budget is not null) && reservation.AccountId is null ||
            (resource.Budget is not null ? attempts.Length is < 1 or > DispatchReceipt.MaximumItems : attempts.Length != 0) ||
            attempts.Any(item => item.Id.Value == Guid.Empty || item.BudgetId != resource.Budget?.Id ||
                item.Currency != resource.Budget.Currency || item.Maximum < 0 ||
                item.TariffHash is not { Length: 64 } || !item.TariffHash.All(char.IsAsciiHexDigit)) ||
            attempts.Select(item => item.Id).Distinct().Count() != attempts.Length) {
            throw new ProviderReservationRejectedException();
        }
        decimal maximum = 0;
        foreach (var attempt in attempts) {
            if (attempt.Maximum > decimal.MaxValue - maximum) {
                throw new ProviderReservationRejectedException();
            }
            maximum += attempt.Maximum;
        }
        return maximum;
    }

    private async Task VerifyConfigurationAsync(ProviderHistoryDbContext db, CancellationToken token) {
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO "ProviderHistory_DispatchResources" ("Id","ConfigurationHash","Capacity","PerAccount")
            VALUES ({Guid.Empty},{policy.Hash},1,0) ON CONFLICT ("Id") DO NOTHING
            """, token);
        if (!await db.Set<DispatchResourceRow>().AnyAsync(row => row.Id == Guid.Empty && row.ConfigurationHash == policy.Hash, token)) {
            throw new ProviderReservationRejectedException();
        }
    }

    private static async Task<DispatchBudgetRow> LockBudgetAsync(ProviderHistoryDbContext db, ProviderSpendingLimit limit, CancellationToken token) {
        var budget = await db.Set<DispatchBudgetRow>()
            .FromSql($"""SELECT * FROM "ProviderHistory_DispatchBudgets" WHERE "Id"={limit.Id} FOR UPDATE""")
            .SingleAsync(token);
        VerifyBudget(budget, limit);
        return budget;
    }

    private static void VerifyBudget(DispatchBudgetRow row, ProviderSpendingLimit limit) {
        if (row.Currency != limit.Currency || row.Limit != limit.Limit) {
            throw new ProviderReservationRejectedException();
        }
    }

    private async Task LockResourceAsync(ProviderHistoryDbContext db, Guid id, CancellationToken token) {
        var resource = await db.Set<DispatchResourceRow>()
            .FromSql($"""SELECT * FROM "ProviderHistory_DispatchResources" WHERE "Id"={id} FOR UPDATE""")
            .SingleAsync(token);
        if (resource.ConfigurationHash != policy.Hash) {
            throw new ProviderReservationRejectedException();
        }
    }

    private Task<T> WriteAsync<T>(Func<ProviderHistoryDbContext, CancellationToken, Task<T>> operation,
        CancellationToken cancellationToken, Func<T, bool>? commit = null) =>
        writeFence.ExecuteAsync(partition.Value, async token => {
            await using var db = await factory.CreateDbContextAsync(token);
            if (!db.Database.IsRelational()) {
                throw new ProviderReservationRejectedException();
            }
            await using var transaction = await db.Database.BeginTransactionAsync(token);
            var result = await operation(db, token);
            if (commit is null || commit(result)) {
                await db.SaveChangesAsync(token);
                await transaction.CommitAsync(token);
            }
            return result;
        }, cancellationToken);
}
