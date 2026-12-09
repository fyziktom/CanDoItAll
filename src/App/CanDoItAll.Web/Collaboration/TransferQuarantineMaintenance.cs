using CanDoItAll.Modules.Workbench;
using Microsoft.EntityFrameworkCore;

namespace CanDoItAll.Web.Collaboration;

internal sealed class TransferQuarantineMaintenance(IServiceScopeFactory scopes, TimeProvider clock,
    ILogger<TransferQuarantineMaintenance> logger) : BackgroundService {
    protected override async Task ExecuteAsync(CancellationToken stoppingToken) {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1), clock);
        do {
            try {
                await using var scope = scopes.CreateAsyncScope();
                var factory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<WorkbenchDbContext>>();
                await using var db = await factory.CreateDbContextAsync(stoppingToken);
                var now = clock.GetUtcNow();
                await db.Set<SharedTransferRequest>().Where(row => row.ExpiresUtc <= now && row.State != SharedTransferState.CreatingDraft).ExecuteDeleteAsync(stoppingToken);
            } catch (System.Data.Common.DbException error) {
                logger.LogWarning(error, "Expired transfer submissions could not be removed.");
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
