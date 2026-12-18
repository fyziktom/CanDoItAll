using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Modules.AgentFramework.ProviderManagement;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.SharedProviders.Abstractions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CanDoItAll.Composition;

public sealed class TransferProviderHistory(IDbContextFactory<ProvidersDbContext> contexts,
    IApiTokenRegistry registry, IOptions<SharedTransferOptions> options, TimeProvider clock) : ITransferProviderHistory {
    private const int MaximumRows = 10000;

    public async Task<IReadOnlyList<TransferProviderCharge>> ReadAsync(Guid submitterId, Guid projectId,
        ProjectSubmissionCostWindow window, CancellationToken token) {
        if (submitterId == Guid.Empty || projectId == Guid.Empty || window.Created > window.Through) {
            throw new ArgumentException("Invalid account, project or cost window.");
        }
        var reference = new AccessContextReference(projectId.ToString("D"));
        var type = AccessContextReferenceTypes.Project;
        var now = clock.GetUtcNow();
        await using var db = await contexts.CreateDbContextAsync(token);
        var rows = await db.Set<SharedProviderInvocationRecord>().AsNoTracking()
            .Where(row => row.AccessContextReferenceType == type && row.AccessContextReference == reference &&
                row.StartedAtUtc >= window.Created && row.CompletedAtUtc <= window.Through && row.DeleteAfterUtc > now &&
                row.Outcome != SharedProviderInvocationOutcome.InProgress)
            .OrderBy(row => row.Id)
            .Select(row => new { row.Id, row.CallerIdentity, row.AuthenticatedSubject, row.StartedAtUtc, row.CompletedAtUtc,
                row.InputTokenCount, row.OutputTokenCount, row.Price, row.PriceEvidence, row.PricingCompleteness })
            .Take(MaximumRows + 1).ToListAsync(token);
        if (rows.Count > MaximumRows) {
            throw new TransferTicketException("Too many requests to verify safely. Create the draft without earlier charges.");
        }
        var charges = new List<TransferProviderCharge>();
        foreach (var group in rows.GroupBy(row => row.CallerIdentity?.CredentialId)) {
            if (group.Key is not { } key) {
                continue;
            }
            var observed = await registry.ObserveCurrentAsync(key, token);
            if (observed is ApiTokenCurrentObservation.Unavailable) {
                throw new TransferTicketException("The credential registry is unavailable. Retry cost review later.");
            }
            if (observed is not ApiTokenCurrentObservation.Found { Record: var credential } ||
                !BelongsTo(credential, submitterId, options.Value)) {
                continue;
            }
            foreach (var row in group) {
                if (row.CallerIdentity?.Kind != SharedProviderCallerKind.ManagedCredential ||
                    row.AuthenticatedSubject != credential.Subject || row.StartedAtUtc < credential.IssuedAtUtc ||
                    row.StartedAtUtc >= credential.ExpiresAtUtc || row.StartedAtUtc >= credential.RevokedAtUtc ||
                    row.CompletedAtUtc is not { } completed) {
                    continue;
                }
                var price = row.PricingCompleteness == SharedProviderMetadataCompleteness.Complete &&
                    row.PriceEvidence?.Currency is null or "USD" ? row.Price : null;
                charges.Add(new(row.Id, completed, checked((row.InputTokenCount ?? 0) + (row.OutputTokenCount ?? 0)), price));
            }
        }
        return charges;
    }

    internal static bool BelongsTo(ApiTokenRecord credential, Guid submitter, SharedTransferOptions settings) =>
        credential.Kind switch {
            ApiCredentialKind.UserSession => credential.UserId == submitter,
            ApiCredentialKind.Machine => settings.HasDedicatedCredential(credential.Id, submitter),
            _ => false
        };
}
