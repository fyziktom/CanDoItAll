using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Editing;
using CanDoItAll.Modules.AgentFramework.ProviderManagement;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace CanDoItAll.Modules.AgentFramework;

internal interface IProviderModelNotices {
    ProviderLifecycleSnapshot CaptureLifecycle();
    Task<ModelReviewSnapshot> ReadImpactAsync(ProviderEditingOpening opening, Guid providerId, CancellationToken token);
    Task ObserveAsync(ProviderEditingOpening opening, Func<bool> busy, Action<string?> notify, CancellationToken token);
    void Defer(ProviderEditingOpening opening);
}

internal sealed class ModelReviewReminders(ModelReviewService service, IProviderLifecycleCatalog lifecycle,
    IConfiguration configuration, ILogger<ModelReviewReminders> logger, TimeProvider clock) : IProviderModelNotices {
    private readonly Dictionary<(EditingScope Scope, string User), DateTimeOffset> deferred = [];

    public ProviderLifecycleSnapshot CaptureLifecycle() => lifecycle.Capture();

    public async Task<ModelReviewSnapshot> ReadImpactAsync(ProviderEditingOpening opening, Guid providerId, CancellationToken token) {
        var grant = await service.OpenAsync(opening, token);
        try {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, grant.Lifetime);
            var snapshot = await service.ScanAsync(opening, grant, new(providerId, false), _ => Task.CompletedTask, linked.Token);
            linked.Token.ThrowIfCancellationRequested();
            return snapshot;
        } catch {
            grant.Dispose();
            throw;
        }
    }

    public void Defer(ProviderEditingOpening opening) =>
        deferred[(opening.Scope, opening.PrincipalStamp)] = clock.GetUtcNow().AddDays(1);

    public async Task ObserveAsync(ProviderEditingOpening opening, Func<bool> busy,
        Action<string?> notify, CancellationToken token) {
        var minutes = int.TryParse(configuration["ProviderLifecycle:LocalReviewMinutes"], out var interval)
            && interval is >= 15 and <= 10080 ? interval : 0;
        if (minutes == 0) {
            return;
        }

        try {
            using var grant = await service.OpenAsync(opening, token);
            using var monitor = CancellationTokenSource.CreateLinkedTokenSource(token, grant.Lifetime);
            using var timer = new PeriodicTimer(TimeSpan.FromMinutes(minutes), clock);
            do {
                if (!busy() && deferred.GetValueOrDefault((opening.Scope, opening.PrincipalStamp)) <= clock.GetUtcNow()) {
                    var result = await service.ScanAsync(opening, grant, new(null, false), _ => Task.CompletedTask, monitor.Token);
                    monitor.Token.ThrowIfCancellationRequested();
                    var count = result.Report.Uses.Count(row => row.Active && row.Retirement is not null);
                    notify(count > 0
                        ? $"Retiring models affect {count} active settings in the local review. Check models in use for details."
                        : null);
                }
            } while (await timer.WaitForNextTickAsync(monitor.Token));
        } catch (OperationCanceledException) {
            notify(null);
        } catch (UnauthorizedAccessException) {
            notify(null);
        } catch (Exception error) when (error is not OutOfMemoryException) {
            logger.LogWarning("Periodic local model review stopped ({FailureType}).", error.GetType().Name);
            notify(null);
        }
    }
}
