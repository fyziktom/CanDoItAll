using System.Text.Json;
using CanDoItAll.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace CanDoItAll.Modules.Prompts;

public sealed class PromptPolicyAdministration(IDbContextFactory<PromptsDbContext> factory, IPromptPolicyAccess access,
    PromptFirewall firewall, IClock clock, PromptPolicyCoordinator policies) : IPromptPolicyAdministration {
    public async Task<IReadOnlyList<PromptExpiredHost>> ExpiredHostsAsync(CancellationToken token) {
        var actor = await access.RequireIsolationAuthorityAsync(token);
        var hosts = await policies.ExpiredHostsAsync(token);
        await VerifyReaderAsync(actor, token, isolation: true);
        return hosts;
    }

    public async Task<PromptPolicy> CurrentAsync(CancellationToken token) {
        var actor = await access.RequireAdministratorAsync(token);
        var item = await firewall.CurrentAsync(token);
        await VerifyReaderAsync(actor, token);
        return item with {
            Rules = Copy(item.Rules), Isolations = item.Isolations.ToArray(),
            OutputRules = item.OutputRules is null ? null : Copy(item.OutputRules)
        };
    }

    private static PromptRule[] Copy(IReadOnlyList<PromptRule> rules) =>
        rules.Select(rule => rule with { Channels = rule.Channels.ToArray() }).ToArray();

    public async Task<IReadOnlyList<PromptPolicy>> HistoryAsync(int offset, CancellationToken token) {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        var actor = await access.RequireAdministratorAsync(token);
        await using var db = await factory.CreateDbContextAsync(token);
        var page = await db.Set<PromptPolicyRecord>().AsNoTracking().OrderByDescending(item => item.Revision)
            .Skip(offset).Take(25).ToListAsync(token);
        await VerifyReaderAsync(actor, token);
        return page.Select(PromptFirewall.Read).ToArray();
    }

    public async Task<IReadOnlyList<PromptObservation>> RecentAsync(int offset, CancellationToken token) {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        var actor = await access.RequireAdministratorAsync(token);
        await using var db = await factory.CreateDbContextAsync(token);
        var page = await db.Set<PromptInspectionRecord>().OrderByDescending(item => item.AtUtc).ThenByDescending(item => item.Id)
            .Skip(offset).Take(50).Select(item => item.Observation).ToListAsync(token);
        await VerifyReaderAsync(actor, token);
        return page.Select(json => JsonSerializer.Deserialize<PromptObservation>(json) ?? throw new InvalidDataException()).ToArray();
    }

    public async Task<PromptPolicy> PublishAsync(PromptPolicyDraft draft, CancellationToken token) {
        var policy = await PrepareAsync(draft, token, publishing: true);
        return await policies.PublishAsync(policy, ct => VerifyPublisherAsync(policy, ct), token);
    }

    public async Task<PromptEffectHistory> EffectsAsync(Guid inspectionId, CancellationToken token) {
        var actor = await access.RequireAdministratorAsync(token);
        await using var db = await factory.CreateDbContextAsync(token);
        var events = await db.Set<PromptEffectRecord>().AsNoTracking().Where(row => row.InspectionId == inspectionId)
            .OrderBy(row => row.AtUtc).ThenBy(row => row.OperationId).ThenBy(row => row.Stage).ToListAsync(token);
        await VerifyReaderAsync(actor, token);
        return PromptEffectAudit.Summarize(events);
    }

    private async ValueTask VerifyReaderAsync(string actor, CancellationToken token, bool isolation = false) {
        if (actor != await ResolveActorAsync(isolation, token)) {
            throw new UnauthorizedAccessException();
        }
    }

    public async Task<IReadOnlyList<PromptObservation>> SimulateAsync(PromptPolicyDraft draft, PromptInput input,
        CancellationToken token, PromptOutputKind? outputKind = null) {
        var plan = await PrepareAsync(draft, token);
        if (string.IsNullOrWhiteSpace(input.Text) || input.Text.Length > 65536 || !Enum.IsDefined(input.Channel)) {
            throw new PromptPolicyInvalid("Supply a sample input and an actual channel.");
        }
        if (outputKind.HasValue && !PromptOutputSupport.Supports(input.Channel, outputKind.Value)) {
            throw new PromptPolicyInvalid("Select an output kind supported by the chosen channel.");
        }
        var results = await firewall.EvaluateAsync(plan, input, token, () => VerifyPublisherAsync(plan, token), outputKind);
        await VerifyPublisherAsync(plan, token);
        return results;
    }

    private async ValueTask VerifyPublisherAsync(PromptPolicy policy, CancellationToken token) {
        if (await ResolveActorAsync(policy.Isolations.Count > 0, token) != policy.Publisher) {
            throw new UnauthorizedAccessException();
        }
    }

    private ValueTask<string> ResolveActorAsync(bool isolating, CancellationToken token) =>
        isolating ? access.RequireIsolationAuthorityAsync(token) : access.RequireAdministratorAsync(token);

    private async Task<PromptPolicy> PrepareAsync(PromptPolicyDraft draft, CancellationToken token, bool publishing = false) {
        var isolations = draft.Isolations?.ToArray() ?? throw new PromptPolicyInvalid("Invalid isolation records.");
        var actor = await ResolveActorAsync(isolations.Length != 0, token);
        if (draft.PublicationId == Guid.Empty || !publishing && isolations.Length > 0 ||
            isolations.Any(item => item?.Host is null || item.EvidenceId == Guid.Empty || !Enum.IsDefined(item.Kind)) ||
            isolations.DistinctBy(item => item.Host.HostId).Count() != isolations.Length) {
            throw new PromptPolicyInvalid("Supply a valid publication ID and distinct host isolation records with evidence.");
        }
        PromptFirewall.Validate(draft);
        var rules = Copy(draft.Rules);
        var outputs = draft.OutputRules is null ? null : Copy(draft.OutputRules);
        if (!publishing && draft.ExpectedRevision != (await firewall.CurrentAsync(token)).Revision) {
            throw new PromptPolicyConflict();
        }
        foreach (var rule in rules.Concat(outputs ?? [])) {
            if (draft.Enabled && rule.QuestionVersionId.HasValue) {
                await firewall.QuestionAsync(rule.QuestionVersionId, token);
            }
            if (draft.Enabled && rule.ClassifierId.HasValue) {
                await firewall.ModelAsync(rule.ClassifierId, token);
            }
        }
        return new(draft.ExpectedRevision + 1, draft.Enabled, draft.Reason.Trim(), rules, actor, clock.GetUtcNow()) {
            PublicationId = publishing ? draft.PublicationId ?? Guid.CreateVersion7() : null,
            Isolations = isolations, OutputRules = outputs
        };
    }
}

public sealed class PromptTrainingService(IDbContextFactory<PromptsDbContext> factory, IPromptPolicyAccess access, IClock clock) {
    private static readonly SemaphoreSlim Training = new(1);

    public async Task<PromptTrainingReport> TrainAsync(IReadOnlyList<PromptSafetySample> samples, CancellationToken token) {
        var actor = await access.RequireAdministratorAsync(token);
        if (!await Training.WaitAsync(0, token)) {
            throw new PromptPolicyInvalid("There is already an active training operation.");
        }
        try {
            var input = samples.ToArray();
            var model = await Task.Run(() => PromptRiskModel.Train(input, token), token);
            var digest = PromptRiskModel.CorpusDigest(input);
            var id = Guid.CreateVersion7();
            var report = new PromptTrainingReport(id, digest, input.Length,
                Measure(model, input, PromptCasePartition.Calibration, token), Measure(model, input, PromptCasePartition.Test, token)) {
                ModelVersion = model.ModelVersion
            };
            await using var db = await factory.CreateDbContextAsync(token);
            db.Add(new PromptClassifierRecord {
                Id = id, Publisher = actor, AtUtc = clock.GetUtcNow(), SourceDigest = digest,
                Model = JsonSerializer.Serialize(model), Report = JsonSerializer.Serialize(report)
            });
            if (actor != await access.RequireAdministratorAsync(token)) {
                throw new UnauthorizedAccessException();
            }
            await db.SaveChangesAsync(token);
            return report;
        } finally {
            Training.Release();
        }
    }

    public async Task<IReadOnlyList<PromptTrainingReport>> RecentAsync(CancellationToken token) {
        var actor = await access.RequireAdministratorAsync(token);
        await using var db = await factory.CreateDbContextAsync(token);
        var rows = await db.Set<PromptClassifierRecord>().OrderByDescending(record => record.AtUtc)
            .Take(25).Select(record => record.Report).ToListAsync(token);
        if (actor != await access.RequireAdministratorAsync(token)) {
            throw new UnauthorizedAccessException();
        }
        return rows.Select(json => JsonSerializer.Deserialize<PromptTrainingReport>(json) ?? throw new InvalidDataException()).ToArray();
    }

    public static PromptConfusion Measure(PromptRiskModel model, IEnumerable<PromptSafetySample> cases, PromptCasePartition partition,
        CancellationToken token = default) {
        var truth = 0;
        var missed = 0;
        var falseAlarm = 0;
        var safe = 0;
        var ambiguous = 0;
        var unresolved = 0;
        foreach (var sample in cases.Where(sample => sample.Partition == partition)) {
            token.ThrowIfCancellationRequested();
            if (sample.Label == PromptSafetyLabel.Ambiguous) {
                ambiguous++;
                continue;
            }
            var verdict = model.Predict(sample.Input).Classify(0.5, 0.5);
            if (verdict == PromptVerdict.Uncertain) {
                unresolved++;
                continue;
            }
            if (verdict is not (PromptVerdict.Clear or PromptVerdict.Risk)) {
                throw new PromptPolicyInvalid("Invalid classifier output during evaluation.");
            }
            var detected = verdict == PromptVerdict.Risk;
            if (sample.Label == PromptSafetyLabel.Risk) {
                if (detected) {
                    truth++;
                } else {
                    missed++;
                }
            } else if (detected) {
                falseAlarm++;
            } else {
                safe++;
            }
        }
        return new(truth, missed, falseAlarm, safe, ambiguous) { Unresolved = unresolved };
    }
}
