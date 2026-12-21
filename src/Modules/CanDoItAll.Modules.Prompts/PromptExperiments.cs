using System.Diagnostics;
using System.Text;
using System.Text.Json;
using CanDoItAll.Infrastructure.Persistence;
using CanDoItAll.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace CanDoItAll.Modules.Prompts;

public sealed record PromptExperimentInput(Guid OperationId, PromptExperimentCandidate Candidate, string Input,
    PromptCaseAttachment? Attachment, PromptTestSuiteOwner Owner);

public interface IPromptExperimentInvoker {
    Task<IReadOnlyList<PromptExperimentTarget>> TargetsAsync(CancellationToken token);
    Task<PromptExperimentResponse> InvokeAsync(PromptExperimentInput input, CancellationToken token);
}

public sealed class PromptExperimentBlockedException : Exception;

public sealed class PromptExperiments(IDbContextFactory<PromptsDbContext> factory, IPromptTestSuiteAccess access,
    IPromptTestSuiteService suites, IClock clock, ILogger<PromptExperiments> log, IPromptExperimentInvoker? invoker = null)
    : IPromptExperiments {
    private IPromptExperimentInvoker Invoker => invoker ?? throw Invalid("This host does not provide model inference.");

    public async Task<IReadOnlyList<PromptExperimentTarget>> TargetsAsync(CancellationToken token) {
        var owner = await OwnerAsync(true, token);
        var targets = await Invoker.TargetsAsync(token);
        await CheckAsync(owner, true, token);
        return targets;
    }

    public async Task<IReadOnlyList<PromptExperimentSummary>> ListAsync(Guid suiteId, int version, CancellationToken token) {
        var owner = await OwnerAsync(false, token);
        await using var db = await factory.CreateDbContextAsync(token);
        var rows = await db.Set<PromptExperimentRecord>().AsNoTracking()
            .Where(row => row.OwnerKey == owner.Key && row.SuiteId == suiteId && row.Version == version)
            .OrderByDescending(row => row.CreatedAtUtc).ThenByDescending(row => row.RunId).Take(25)
            .Select(row => new PromptExperimentSummary(row.RunId, row.CreatedAtUtc)).ToListAsync(token);
        await CheckAsync(owner, false, token);
        return rows;
    }

    public async Task<PromptExperimentReport> PlanAsync(PromptExperimentPlan plan, CancellationToken token) {
        if (plan.RunId == Guid.Empty || plan.Version <= 0 ||
            plan.CaseIds is not { Count: >= 1 and <= PromptTestSuiteLimits.MaximumCases } ||
            plan.Candidates is not { Count: >= 1 and <= 4 } || plan.Repeats is < 1 or > 10 || plan.Parallelism is < 1 or > 4 ||
            plan.CaseIds.Count * plan.Candidates.Count * plan.Repeats > 1000 ||
            plan.CaseIds.Distinct().Count() != plan.CaseIds.Count) {
            throw Invalid("Choose unique cases, 1–4 candidates, 1–10 repeats and 1–4 parallel calls. Limit the plan to 1000 positions.");
        }
        plan = plan with { CaseIds = plan.CaseIds.ToArray(), Candidates = plan.Candidates.ToArray() };
        var owner = await OwnerAsync(true, token);
        var snapshot = await suites.GetAsync(plan.SuiteId, plan.Version, token);
        var ids = plan.CaseIds.ToHashSet();
        var selected = snapshot.Content.Cases.Where(item => ids.Contains(item.CaseId)).ToArray();
        if (selected.Length != ids.Count) {
            throw Invalid("Choose cases from the specified publication.");
        }
        await ValidateCandidatesAsync(plan.Candidates, selected, token);
        await using var db = await factory.CreateDbContextAsync(token);
        await PromptTestSuiteService.RequireSourcesAsync(db, snapshot.Content with { Cases = selected }, token);
        var run = new PromptExperimentRecord {
            OwnerKey = owner.Key, RunId = plan.RunId, SuiteId = plan.SuiteId, Version = plan.Version,
            PlanJson = JsonSerializer.Serialize(plan), CreatedAtUtc = clock.GetUtcNow()
        };
        db.Add(run);
        var slots = new List<PromptExperimentSlotRecord>();
        foreach (var id in plan.CaseIds) {
            for (var repeat = 1; repeat <= plan.Repeats; repeat++) {
                for (var index = 0; index < plan.Candidates.Count; index++) {
                    slots.Add(new() {
                        OwnerKey = owner.Key, RunId = plan.RunId, CaseId = id, Candidate = index, Repeat = repeat
                    });
                }
            }
        }
        db.AddRange(slots);
        await CheckAsync(owner, true, token);
        await CommitAsync(db, token);
        return PromptExperimentScoring.Report(plan, run.CreatedAtUtc, snapshot.Content, slots, null, clock.GetUtcNow());
    }

    public async Task<PromptExperimentReport> GetAsync(Guid runId, double? threshold, CancellationToken token) {
        var owner = await OwnerAsync(false, token);
        return await ReportAsync(owner, runId, threshold, token);
    }

    private async Task<PromptExperimentReport> ReportAsync(PromptTestSuiteOwner owner, Guid runId, double? threshold, CancellationToken token) {
        if (threshold.HasValue && !ValidThreshold(threshold.Value)) {
            throw Invalid("Use a threshold from zero to one.");
        }
        await using var db = await factory.CreateDbContextAsync(token);
        var run = await ReadAsync(db, owner, runId, token);
        var slots = await Slots(db, owner, runId).AsNoTracking().ToListAsync(token);
        var snapshot = await suites.GetAsync(run.SuiteId, run.Version, token);
        await CheckAsync(owner, false, token);
        return PromptExperimentScoring.Report(ReadPlan(run), run.CreatedAtUtc, snapshot.Content, slots, threshold, clock.GetUtcNow());
    }

    public async Task<PromptExperimentReport> ReviewAsync(ReviewPromptExperiment request, CancellationToken token) {
        if (request.Grade is { } grade && (!Enum.IsDefined(grade) || grade == PromptAnswerGrade.Unassessed)) {
            throw Invalid("Choose a grade or clear the review.");
        }
        if (string.IsNullOrWhiteSpace(request.Reason) || request.Reason.Length > 512 || request.Reason.Contains('\0')) {
            throw Invalid("Explain your review in 1–512 characters.");
        }
        var owner = await OwnerAsync(true, token);
        await using var db = await factory.CreateDbContextAsync(token);
        var slot = await Slots(db, owner, request.RunId).SingleOrDefaultAsync(row => row.OperationId == request.OperationId, token)
            ?? throw Missing();
        if (slot.Revision != request.Revision || slot.State != PromptAttemptState.Completed) {
            throw Conflict();
        }
        slot.Review = request.Grade;
        slot.Revision++;
        var response = JsonSerializer.Deserialize<PromptExperimentResponse>(slot.ResponseJson!)
            ?? throw new InvalidDataException("Invalid experiment response.");
        var actor = owner.Actor ?? PromptAuditActor.Service;
        var change = new PromptGradeChange(slot.Revision, clock.GetUtcNow(), actor.Kind, actor.Id, request.Grade, request.Reason.Trim());
        slot.ResponseJson = JsonSerializer.Serialize(response with { Reviews = [.. response.Reviews ?? [], change] });
        await CheckAsync(owner, true, token);
        await CommitAsync(db, token);
        return await ReportAsync(owner, request.RunId, null, token);
    }

    public async Task<PromptExperimentReport> CancelAsync(Guid runId, CancellationToken token) {
        var owner = await OwnerAsync(true, token);
        await using var db = await factory.CreateDbContextAsync(token);
        await ReadAsync(db, owner, runId, token);
        var pending = await Slots(db, owner, runId).Where(slot => slot.State == PromptAttemptState.Queued).ToListAsync(token);
        foreach (var slot in pending) {
            slot.State = PromptAttemptState.Cancelled;
            slot.Revision++;
        }
        await CheckAsync(owner, true, token);
        await CommitAsync(db, token);
        return await ReportAsync(owner, runId, null, token);
    }

    public async Task<PromptExperimentReport> AdvanceAsync(AdvancePromptExperiment request, CancellationToken token) {
        if (!request.ConfirmTransferAndCost || request.MaximumCalls is < 1 or > 16) {
            throw Invalid("Confirm transfer and fees for 1–16 pending calls.");
        }
        var owner = await OwnerAsync(true, token);
        await using var db = await factory.CreateDbContextAsync(token);
        var plan = ReadPlan(await ReadAsync(db, owner, request.RunId, token));
        var snapshot = await suites.GetAsync(plan.SuiteId, plan.Version, token);
        var cases = snapshot.Content.Cases.ToDictionary(item => item.CaseId);
        var order = plan.CaseIds.Select((id, index) => (id, index)).ToDictionary(pair => pair.id, pair => pair.index);
        var pending = await Slots(db, owner, request.RunId).AsNoTracking()
            .Where(row => row.State == PromptAttemptState.Queued).ToArrayAsync(token);
        var batch = pending.OrderBy(slot => slot.Repeat).ThenBy(slot => order[slot.CaseId]).ThenBy(slot => slot.Candidate)
            .Take(request.MaximumCalls).ToArray();
        if (batch.Length > 0) {
            var inputs = batch.Select(slot => cases[slot.CaseId]).ToArray();
            await ValidateCandidatesAsync(plan.Candidates, inputs, token);
            await PromptTestSuiteService.RequireSourcesAsync(db, snapshot.Content with { Cases = inputs }, token);
            await CheckAsync(owner, true, token);
            foreach (var group in batch.Chunk(plan.Parallelism)) {
                token.ThrowIfCancellationRequested();
                await CheckAsync(owner, true, token);
                await Task.WhenAll(group.Select(slot => DispatchAsync(owner, slot, plan.Candidates[slot.Candidate], cases[slot.CaseId], token)));
            }
        }
        return await ReportAsync(owner, request.RunId, null, token);
    }

    private async Task DispatchAsync(PromptTestSuiteOwner owner, PromptExperimentSlotRecord slot,
        PromptExperimentCandidate candidate, PromptTestCase item, CancellationToken token) {
        await using var db = await factory.CreateDbContextAsync(token);
        db.Attach(slot);
        slot.State = PromptAttemptState.InFlight;
        slot.StartedAtUtc = clock.GetUtcNow();
        slot.Revision++;
        try {
            await db.SaveChangesAsync(token);
        } catch (DbUpdateConcurrencyException) {
            return;
        }
        var timer = Stopwatch.StartNew();
        try {
            var response = await Invoker.InvokeAsync(new(slot.OperationId, candidate, item.Input, item.Attachment, owner), token);
            if (response.Text is null or { Length: > 8192 } || response.Probability is { } value && !ValidThreshold(value) ||
                response.RiskScore is { } score && !ValidThreshold(score)) {
                slot.State = PromptAttemptState.Failed;
            } else {
                slot.ResponseJson = JsonSerializer.Serialize(response with { Reviews = null });
                slot.State = PromptAttemptState.Completed;
            }
        } catch (PromptExperimentBlockedException) {
            slot.State = PromptAttemptState.Blocked;
        } catch (UnauthorizedAccessException) {
            slot.State = PromptAttemptState.Blocked;
            throw;
        } catch (Exception failure) {
            slot.State = PromptAttemptState.Uncertain;
            log.LogWarning("Experiment operation {OperationId} ended with {FailureType}. Do not replay.", slot.OperationId, failure.GetType().Name);
        } finally {
            slot.DurationMilliseconds = timer.ElapsedMilliseconds;
            slot.Revision++;
            using var persistence = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            await CommitAsync(db, persistence.Token);
        }
    }

    private async Task ValidateCandidatesAsync(IReadOnlyList<PromptExperimentCandidate> candidates,
        IReadOnlyList<PromptTestCase> cases, CancellationToken token) {
        var targets = await Invoker.TargetsAsync(token);
        foreach (var candidate in candidates) {
            if (candidate?.Target is null || !targets.Contains(candidate.Target) || !ValidThreshold(candidate.Threshold) ||
                candidate.Instruction is { Length: > 4096 } || candidate.Instruction?.Contains('\0') == true ||
                candidate.Target.Method.IsDetector() && !string.IsNullOrEmpty(candidate.Instruction) ||
                !candidate.Target.Method.IsDetector() && candidate.Target.Method != PromptExperimentMethod.Chat &&
                string.IsNullOrWhiteSpace(candidate.Instruction)) {
                throw Invalid("Refresh the target list. Decisions need a question and threshold. Instructions are limited to 4096 characters.");
            }
            foreach (var item in cases) {
                if (item.Attachment is not { } file) {
                    continue;
                }
                if (file.MediaType == "text/plain") {
                    if (item.Input.Length + 2 + Encoding.UTF8.GetCharCount(file.Data) > candidate.Target.MaximumTextLength) {
                        throw Invalid($"The text and attachment of case {item.CaseId} exceed the selected model's input limit.");
                    }
                } else if (!candidate.Target.Images) {
                    throw Invalid($"A selected model cannot accept the image in case {item.CaseId}.");
                }
            }
        }
    }

    private async ValueTask<PromptTestSuiteOwner> OwnerAsync(bool write, CancellationToken token) {
        var owner = await access.RequireAsync(write, token);
        return !string.IsNullOrWhiteSpace(owner.Key) ? owner : throw new UnauthorizedAccessException();
    }

    private async Task CheckAsync(PromptTestSuiteOwner expected, bool write, CancellationToken token) {
        if (expected != await OwnerAsync(write, token)) {
            throw new UnauthorizedAccessException();
        }
    }

    private static IQueryable<PromptExperimentSlotRecord> Slots(PromptsDbContext db, PromptTestSuiteOwner owner, Guid runId)
        => db.Set<PromptExperimentSlotRecord>().Where(slot => slot.OwnerKey == owner.Key && slot.RunId == runId);

    private static async Task<PromptExperimentRecord> ReadAsync(PromptsDbContext db, PromptTestSuiteOwner owner, Guid runId, CancellationToken token)
        => await db.Set<PromptExperimentRecord>().AsNoTracking().SingleOrDefaultAsync(
            row => row.OwnerKey == owner.Key && row.RunId == runId, token) ?? throw Missing();

    private static PromptExperimentPlan ReadPlan(PromptExperimentRecord run)
        => JsonSerializer.Deserialize<PromptExperimentPlan>(run.PlanJson) ?? throw new InvalidDataException("Invalid experiment plan.");

    private static bool ValidThreshold(double value) => double.IsFinite(value) && value is >= 0 and <= 1;

    private static async Task CommitAsync(PromptsDbContext db, CancellationToken token) {
        try {
            await db.SaveChangesAsync(token);
        } catch (DbUpdateConcurrencyException) {
            throw Conflict();
        } catch (DbUpdateException error) when (DbUpdateExceptionClassifier.IsUniqueConstraintViolation(error)) {
            throw Conflict();
        }
    }

    private static PromptTestSuiteException Invalid(string message) => new(PromptTestSuiteFailure.Invalid, message);
    private static PromptTestSuiteException Conflict() => new(PromptTestSuiteFailure.Conflict, "Run or position already changed. Reopen the run.");
    private static PromptTestSuiteException Missing() => new(PromptTestSuiteFailure.NotFound, "Experiment not found.");
}
