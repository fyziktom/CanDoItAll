using System.Security.Cryptography;
using System.Text.Json;
using CanDoItAll.Infrastructure.Persistence;
using CanDoItAll.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace CanDoItAll.Modules.Prompts;

public sealed class PromptPolicyAdministration(IDbContextFactory<PromptsDbContext> factory, IPromptPolicyAccess access,
    PromptFirewall firewall, IClock clock) : IPromptPolicyAdministration {
    public async Task<PromptPolicy> CurrentAsync(CancellationToken token) {
        await access.RequireAdministratorAsync(token);
        var item = await firewall.CurrentAsync(token);
        return item with { Rules = Copy(item.Rules) };
    }

    private static PromptRule[] Copy(IReadOnlyList<PromptRule> rules) =>
        rules.Select(rule => rule with { Channels = rule.Channels.ToArray() }).ToArray();

    public async Task<IReadOnlyList<PromptPolicy>> HistoryAsync(int offset, CancellationToken token) {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        await access.RequireAdministratorAsync(token);
        await using var db = await factory.CreateDbContextAsync(token);
        var page = await db.Set<PromptPolicyRecord>().AsNoTracking().OrderByDescending(item => item.Revision)
            .Skip(offset).Take(25).ToListAsync(token);
        return page.Select(PromptFirewall.Read).ToArray();
    }

    public async Task<IReadOnlyList<PromptObservation>> RecentAsync(int offset, CancellationToken token) {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        await access.RequireAdministratorAsync(token);
        await using var db = await factory.CreateDbContextAsync(token);
        var page = await db.Set<PromptInspectionRecord>().OrderByDescending(item => item.AtUtc).ThenByDescending(item => item.Id)
            .Skip(offset).Take(50).Select(item => item.Observation).ToListAsync(token);
        return page.Select(json => JsonSerializer.Deserialize<PromptObservation>(json) ?? throw new InvalidDataException()).ToArray();
    }

    public async Task<PromptPolicy> PublishAsync(PromptPolicyDraft draft, CancellationToken token) {
        var policy = await PrepareAsync(draft, token);
        await using var db = await factory.CreateDbContextAsync(token);
        db.Add(new PromptPolicyRecord { Revision = policy.Revision, Definition = JsonSerializer.Serialize(policy) });
        await VerifyPublisherAsync(policy, token);
        try {
            await db.SaveChangesAsync(token);
        } catch (DbUpdateException error) when (DbUpdateExceptionClassifier.IsUniqueConstraintViolation(error)) {
            throw new PromptPolicyConflict();
        }
        return policy;
    }

    public async Task<IReadOnlyList<PromptObservation>> SimulateAsync(PromptPolicyDraft draft, PromptInput input, CancellationToken token) {
        var plan = await PrepareAsync(draft, token);
        if (string.IsNullOrWhiteSpace(input.Text) || input.Text.Length > 65536 || !Enum.IsDefined(input.Channel)) {
            throw new PromptPolicyInvalid("Supply a sample input and an actual channel.");
        }
        var results = await firewall.EvaluateAsync(plan, input, token, () => VerifyPublisherAsync(plan, token));
        await VerifyPublisherAsync(plan, token);
        return results;
    }

    private async ValueTask VerifyPublisherAsync(PromptPolicy policy, CancellationToken token) {
        if (await access.RequireAdministratorAsync(token) != policy.Publisher) {
            throw new UnauthorizedAccessException();
        }
    }

    private async Task<PromptPolicy> PrepareAsync(PromptPolicyDraft draft, CancellationToken token) {
        var actor = await access.RequireAdministratorAsync(token);
        PromptFirewall.Validate(draft);
        var rules = Copy(draft.Rules);
        var current = await firewall.CurrentAsync(token);
        if (draft.ExpectedRevision != current.Revision) {
            throw new PromptPolicyConflict();
        }
        foreach (var rule in rules) {
            if (rule.QuestionVersionId.HasValue) {
                await firewall.QuestionAsync(rule.QuestionVersionId, token);
            }
            if (rule.ClassifierId.HasValue) {
                await firewall.ModelAsync(rule.ClassifierId, token);
            }
        }
        return new(current.Revision + 1, draft.Enabled, draft.Reason.Trim(), rules, actor, clock.GetUtcNow());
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
            var digest = Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(input)));
            var id = Guid.CreateVersion7();
            var report = new PromptTrainingReport(id, digest, input.Length,
                Measure(model, input, PromptCasePartition.Calibration), Measure(model, input, PromptCasePartition.Test));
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
        await access.RequireAdministratorAsync(token);
        await using var db = await factory.CreateDbContextAsync(token);
        var rows = await db.Set<PromptClassifierRecord>().OrderByDescending(record => record.AtUtc)
            .Take(25).Select(record => record.Report).ToListAsync(token);
        return rows.Select(json => JsonSerializer.Deserialize<PromptTrainingReport>(json) ?? throw new InvalidDataException()).ToArray();
    }

    public static PromptConfusion Measure(PromptRiskModel model, IEnumerable<PromptSafetySample> cases, PromptCasePartition partition) {
        var truth = 0;
        var missed = 0;
        var falseAlarm = 0;
        var safe = 0;
        var ambiguous = 0;
        foreach (var sample in cases.Where(sample => sample.Partition == partition)) {
            if (sample.Label == PromptSafetyLabel.Ambiguous) {
                ambiguous++;
                continue;
            }
            var detected = model.Predict(sample.Input) >= 0.5;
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
        return new(truth, missed, falseAlarm, safe, ambiguous);
    }
}
