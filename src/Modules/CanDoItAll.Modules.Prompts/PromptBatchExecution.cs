using System.Text.Json;
using CanDoItAll.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace CanDoItAll.Modules.Prompts;

public sealed record PromptBatchContext(Guid RunId, PromptTestSuiteOwner Owner, PromptExperimentCandidate Candidate,
    int MaxOutputTokens) {
    [System.Text.Json.Serialization.JsonIgnore]
    public Func<PromptRemotePhase, CancellationToken, ValueTask<bool>>? CancellationRequestedAsync { get; init; }
}

public sealed record PromptRemoteHandle(string FileId, string Binding, string? JobId = null,
    string? OutputFileId = null, string? ErrorFileId = null);

public sealed record PromptRemoteProgress(PromptRemotePhase Phase, PromptRemoteHandle Handle, int Completed = 0, int Failed = 0);

public sealed record PromptBatchOutcome(Guid OperationId, PromptAttemptState State, PromptExperimentResponse? Response = null) {
    [System.Text.Json.Serialization.JsonIgnore] public PromptAuthorization? Permission { get; init; }
}

public sealed class PromptBatchRejectedException : Exception;
public sealed class PromptBatchCancelledBeforeSendException : Exception;

public sealed record PromptRemotePreparation(
    Func<CancellationToken, Task<PromptRemoteHandle>> UploadAsync,
    Func<PromptRemoteHandle, CancellationToken, Task<PromptRemoteProgress>> SubmitAsync);

public interface IPromptBatchInvoker {
    Task<decimal?> EstimateCeilingAsync(PromptBatchContext context, bool remote, IReadOnlyList<string> inputs, CancellationToken token);
    Task<IReadOnlyList<PromptBatchOutcome>> EvaluateLocalAsync(IReadOnlyList<PromptExperimentInput> inputs, CancellationToken token);
    Task<PromptRemotePreparation> PrepareAsync(PromptBatchContext context, IReadOnlyList<PromptExperimentInput> inputs,
        CancellationToken token);
    Task<PromptRemoteProgress> RefreshAsync(PromptBatchContext context, PromptRemoteHandle job, bool cancel, CancellationToken token);
    Task<IReadOnlyList<PromptBatchOutcome>> ResultsAsync(PromptBatchContext context, PromptRemoteProgress progress,
        IReadOnlyList<Guid> ids, CancellationToken token);
    Task CleanupAsync(PromptBatchContext context, PromptRemoteProgress progress, CancellationToken token);
}

public sealed partial class PromptExperiments {
    private IPromptBatchInvoker Batches => Invoker as IPromptBatchInvoker ?? throw Invalid("Batch execution is unavailable on this host.");

    private static PromptBatchContext Context(PromptExperimentPlan plan, PromptTestSuiteOwner owner, int candidate = 0) =>
        new(plan.RunId, owner, plan.Candidates[candidate], plan.MaxOutputTokens);

    private async Task<decimal?[]> CeilingsAsync(PromptExperimentPlan plan, PromptTestSuiteOwner owner,
        IReadOnlyList<PromptTestCase> cases, CancellationToken token) {
        var remote = plan.Mode == PromptExperimentMode.OpenAiBatch;
        if (!Enum.IsDefined(plan.Mode) || plan.BudgetUsd is < 0 or > 1000000 || plan.MaxOutputTokens is < 16 or > 4096) {
            throw Invalid("Choose an execution mode, a USD limit from 0 to 1000000 and an output limit from 16 to 4096 tokens.");
        }
        if (remote && (plan.Candidates.Count != 1 || cases.Count * plan.Repeats > 128 || !plan.BudgetUsd.HasValue ||
            !plan.Candidates[0].Target.SupportsOpenAiBatch || cases.Any(item => item.Attachment is not null || item.Input.Length > 65536))) {
            throw Invalid("OpenAI Batch needs one eligible target, a hard USD limit and up to 128 text-only positions without attachments.");
        }
        if (plan.Mode == PromptExperimentMode.LocalBatch && plan.Candidates.Any(item => !item.Target.SupportsLocalBatch)) {
            throw Invalid("Local batches require compatible local detectors.");
        }
        var result = new decimal?[plan.Candidates.Count];
        for (var index = 0; index < result.Length; index++) {
            var target = plan.Candidates[index].Target;
            if (target.Method.IsDetector()) {
                result[index] = 0;
            } else if (plan.BudgetUsd.HasValue) {
                if (!target.SupportsBudget || cases.Any(item => item.Attachment is { MediaType: not "text/plain" })) {
                    throw Invalid("This combination has no enforceable price ceiling. Use a supported text target or a free detector.");
                }
                var texts = cases.Select(item => item.Attachment is { } file
                    ? item.Input + "\n\n" + System.Text.Encoding.UTF8.GetString(file.Data) : item.Input).ToArray();
                var ceiling = await Batches.EstimateCeilingAsync(Context(plan, owner, index), remote, texts, token);
                if (ceiling is null or < 0 or > 1000000) {
                    throw Invalid("The selected model has no verified USD maximum.");
                }
                result[index] = ceiling;
            }
        }
        var maximum = result.Sum() * cases.Count * plan.Repeats;
        if (plan.BudgetUsd is { } limit && maximum > limit) {
            throw Invalid($"The maximum charge of {maximum:0.########} USD exceeds the run limit. Reduce the selection or output limit.");
        }
        return result;
    }

    private static PromptExperimentInput Input(PromptExperimentSlotRecord slot, PromptExperimentPlan plan,
        PromptTestCase item, PromptTestSuiteOwner owner) =>
        new(slot.OperationId, plan.Candidates[slot.Candidate], item.Input, item.Attachment, owner,
            plan.BudgetUsd.HasValue ? plan.MaxOutputTokens : null);

    private static void Claim(PromptsDbContext db, PromptExperimentSlotRecord slot, DateTimeOffset now) {
        db.Attach(slot);
        slot.State = PromptAttemptState.InFlight;
        slot.StartedAtUtc = now;
        slot.Revision++;
    }

    private static void Complete(PromptExperimentSlotRecord slot, PromptExperimentResponse response) {
        if (response.Text is null or { Length: > 8192 } || response.Probability is { } value && !ValidThreshold(value) ||
            response.RiskScore is { } score && !ValidThreshold(score) || response.CostUsd is < 0) {
            slot.State = PromptAttemptState.Failed;
            if (response.CostUsd is >= 0 || response.InputTokens.HasValue || response.OutputTokens.HasValue ||
                response.ProviderRequestId is not null) {
                slot.ResponseJson = JsonSerializer.Serialize(response.BillingOnly());
            }
            return;
        }
        slot.ResponseJson = JsonSerializer.Serialize(response with { Reviews = null });
        slot.State = PromptAttemptState.Completed;
    }

    private static async ValueTask SettleAsync(IReadOnlyList<PromptExperimentSlotRecord> slots,
        IReadOnlyList<PromptBatchOutcome> outcomes, DateTimeOffset now, CancellationToken token) {
        var byId = outcomes.ToDictionary(row => row.OperationId);
        if (byId.Count != slots.Count || slots.Any(slot => !byId.ContainsKey(slot.OperationId))) {
            throw new InvalidDataException("Batch results do not match the requested operation IDs.");
        }
        foreach (var slot in slots) {
            var outcome = byId[slot.OperationId];
            if (outcome is { State: PromptAttemptState.Completed, Permission: { } permission }) {
                try {
                    await permission.RequireCurrentAsync(token);
                } catch (Exception error) when (error is PromptPolicyUnavailableException or UnauthorizedAccessException) {
                    outcome = outcome with { State = PromptAttemptState.Blocked };
                }
            }
            if (outcome is { State: PromptAttemptState.Completed, Response: { } response }) {
                Complete(slot, response);
            } else {
                if (outcome.Response is { } billing &&
                    (outcome.State == PromptAttemptState.Blocked || billing.CostUsd >= 0 || billing.ProviderRequestId is not null)) {
                    slot.ResponseJson = JsonSerializer.Serialize(billing.BillingOnly());
                }
                slot.State = outcome.State switch {
                    PromptAttemptState.Failed or PromptAttemptState.Cancelled or PromptAttemptState.Blocked => outcome.State,
                    _ => PromptAttemptState.Uncertain
                };
            }
            slot.DurationMilliseconds = (long)(now - slot.StartedAtUtc!.Value).TotalMilliseconds;
            slot.Revision++;
        }
    }

    private async Task LocalAsync(PromptsDbContext db, PromptExperimentPlan plan, PromptTestSuiteOwner owner,
        PromptExperimentSlotRecord[] slots, PromptExperimentInput[] inputs, CancellationToken token) {
        foreach (var slot in slots) {
            Claim(db, slot, clock.GetUtcNow());
        }
        await CommitAsync(db, token);
        try {
            var outcomes = await Batches.EvaluateLocalAsync(inputs, token);
            await CheckAsync(owner, true, token);
            await SettleAsync(slots, outcomes, clock.GetUtcNow(), token);
        } catch (Exception error) {
            log.LogWarning("Local batch {RunId} interrupted by {Failure}.", plan.RunId, error.GetType().Name);
            foreach (var slot in slots) {
                slot.State = PromptAttemptState.Failed;
                slot.ResponseJson = null;
                slot.Revision++;
            }
            throw;
        } finally {
            using var persistence = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            await CommitAsync(db, persistence.Token);
        }
    }
}
