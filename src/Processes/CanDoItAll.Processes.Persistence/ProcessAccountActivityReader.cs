using CanDoItAll.SharedKernel;
using CanDoItAll.Processes.Projections;
using CanDoItAll.Processes.Runtime;
using Microsoft.EntityFrameworkCore;

namespace CanDoItAll.Processes.Persistence;

public sealed record ProcessAccountActivity(Guid RunId, Guid Definition, ProcessRuntimeStatus State, DateTimeOffset Updated,
    long? Tokens, decimal? ActualCost);

public sealed class ProcessAccountActivityReader(IDbContextFactory<ProcessPersistenceDbContext> contexts) {
    public Task<IReadOnlyList<ProcessAccountActivity>> ReadAsync(Guid instance, Guid profile, Guid user, bool canOperate,
        IReadOnlySet<Guid> definitions, DateTimeOffset since, Guid? runId, CancellationToken token) =>
        ReadCoreAsync(instance, profile, user, canOperate, definitions, since, runId, token);

    public Task<IReadOnlyList<ProcessAccountActivity>> ReadWorkspaceAccountChargesAsync(Guid instance, Guid profile,
        DateTimeOffset since, DateTimeOffset through, CancellationToken token) =>
        ReadCoreAsync(instance, profile, Guid.Empty, true, new HashSet<Guid>(), since, null, token, through: through);

    public Task<IReadOnlyList<ProcessAccountActivity>> ReadProjectChargesAsync(Guid instance, Guid profile, IReadOnlySet<ProjectCostScope> scopes,
        DateTimeOffset since, DateTimeOffset through, CancellationToken token) =>
        ReadCoreAsync(instance, profile, Guid.Empty, true, new HashSet<Guid>(), since, null, token, scopes, through);

    private async Task<IReadOnlyList<ProcessAccountActivity>> ReadCoreAsync(Guid instance, Guid profile, Guid user, bool canOperate,
        IReadOnlySet<Guid> definitions, DateTimeOffset since, Guid? runId, CancellationToken token,
        IReadOnlySet<ProjectCostScope>? scopes = null, DateTimeOffset? through = null) {
        await using var db = await contexts.CreateDbContextAsync(token);
        var ids = definitions.ToArray();
        var candidates = from runtime in db.RuntimeStates.AsNoTracking()
                         join plan in db.InstancePlans on runtime.PlanId equals plan.PlanId
                         join launch in db.PreparedLaunches on runtime.LaunchAdmissionId equals (Guid?)launch.Id
                         join record in db.RunRecords on runtime.RunId equals record.RunId into records
                         from record in records.DefaultIfEmpty()
                         where runtime.RootRunId == runtime.RunId && runtime.ProjectAdmissionProjectId == null &&
                             runtime.UpdatedAtUtc >= since && (runId == null || runtime.RunId == runId) &&
                             launch.RunId == runtime.RunId && launch.PlanId == runtime.PlanId && launch.AcceptedAtUtc != null &&
                             launch.AcceptedSourceVersion == ProcessAcceptedSourceVersion.OriginalProjection &&
                             (through == null ? ids.Contains(plan.DefinitionId) : runtime.UpdatedAtUtc <= through)
                         orderby runtime.UpdatedAtUtc descending, runtime.RunId descending
                         select new {
                             runtime.RunId, runtime.PlanId, runtime.PlanHash, runtime.Status, runtime.UpdatedAtUtc,
                             plan.DefinitionId, plan.DefinitionVersionId, launch.Id, launch.PreparationFingerprint,
                             launch.AcceptedSourceVersion, launch.AcceptedSourceHeaderJson, launch.AcceptedSourceHeaderFingerprint,
                             Evidence = (ProcessRunEvidenceSource?)record.AvailableEvidenceSources,
                             Tokens = (long?)record.TotalTokenCount, Cost = (decimal?)record.ActualCost
                         };
        var result = new List<ProcessAccountActivity>();
        await foreach (var row in candidates.AsAsyncEnumerable().WithCancellation(token)) {
            var header = ProcessAcceptedSourceCodec.ReadHeader(row.AcceptedSourceVersion, new(row.Id), row.PreparationFingerprint,
                new(row.AcceptedSourceHeaderJson ?? throw new InvalidDataException("Missing process admission header."),
                    row.AcceptedSourceHeaderFingerprint ?? throw new InvalidDataException("Missing process admission digest.")));
            if (header.Authority?.Account is not { } account || header.ProjectAdmission is not null ||
                header.Authority.ProjectAdmission is not null || header.Authority.DatabaseProfileId != profile ||
                account.InstanceId != instance || account.ProfileId != profile || !canOperate && account.UserId != user ||
                header.RunId.Value != row.RunId || header.RootRunId != header.RunId || header.PlanId.Value != row.PlanId ||
                header.PlanHash != row.PlanHash || header.DefinitionVersionId.Value != row.DefinitionVersionId ||
                scopes is not null && (account.CostScope is null || !scopes.Contains(account.CostScope)) ||
                account.DefinitionId != row.DefinitionId) {
                continue;
            }
            var evidence = row.Evidence ?? ProcessRunEvidenceSource.None;
            result.Add(new(row.RunId, row.DefinitionId, row.Status, row.UpdatedAtUtc,
                evidence.HasFlag(ProcessRunEvidenceSource.UsageTelemetry) ? row.Tokens : null,
                evidence.HasFlag(ProcessRunEvidenceSource.Pricing) ? row.Cost : null));
        }
        return result;
    }
}
