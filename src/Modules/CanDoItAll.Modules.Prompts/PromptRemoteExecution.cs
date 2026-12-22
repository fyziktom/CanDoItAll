using System.Text.Json;
using CanDoItAll.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace CanDoItAll.Modules.Prompts;

public sealed partial class PromptExperiments {
    private sealed record Checkpoint(PromptRemoteBatch Status, PromptRemoteHandle? Handle, DateTimeOffset ChangedAtUtc);

    private static Checkpoint ReadCheckpoint(PromptExperimentRecord run) =>
        JsonSerializer.Deserialize<Checkpoint>(run.RemoteJson!) ?? throw new InvalidDataException("Invalid batch checkpoint.");

    private PromptRemoteBatch? RemoteStatus(PromptExperimentRecord run) {
        if (run.RemoteJson is null) {
            return null;
        }
        var checkpoint = ReadCheckpoint(run);
        return checkpoint.Status.Phase is PromptRemotePhase.Uploading or PromptRemotePhase.Submitting &&
            clock.GetUtcNow() - checkpoint.ChangedAtUtc > TimeSpan.FromMinutes(35)
            ? checkpoint.Status with { Phase = PromptRemotePhase.Uncertain }
            : checkpoint.Status;
    }

    private async Task SaveCheckpointAsync(PromptsDbContext db, PromptExperimentRecord run,
        PromptRemoteBatch status, PromptRemoteHandle? handle) {
        run.RemoteJson = JsonSerializer.Serialize(new Checkpoint(status, handle, clock.GetUtcNow()));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await CommitAsync(db, timeout.Token);
    }

    private async Task StartRemoteAsync(PromptsDbContext db, PromptExperimentRecord run, PromptExperimentPlan plan,
        PromptTestSuiteOwner owner, PromptExperimentSlotRecord[] slots, PromptExperimentInput[] work, CancellationToken token) {
        db.Attach(run);
        foreach (var slot in slots) {
            Claim(db, slot, clock.GetUtcNow());
        }
        var context = Context(plan, owner);
        var status = new PromptRemoteBatch(PromptRemotePhase.Uploading, 0, 0, false, false);
        await SaveCheckpointAsync(db, run, status, null);
        PromptRemoteHandle upload;
        try {
            upload = await Batches.UploadAsync(context, work, token);
        } catch (PromptBatchRejectedException) {
            await RejectAsync(db, run, context, slots, status, null, token);
            return;
        } catch (PromptExperimentBlockedException) {
            foreach (var slot in slots) {
                slot.State = PromptAttemptState.Blocked;
                slot.Revision++;
            }
            await SaveCheckpointAsync(db, run, status with {
                Phase = PromptRemotePhase.Failed, Failed = slots.Length, Terminal = true, CleanedUp = true
            }, null);
            return;
        } catch (Exception error) {
            await MarkUncertainAsync(db, run, slots, status, null, error);
            if (error is OperationCanceledException or UnauthorizedAccessException) {
                throw;
            }
            return;
        }
        status = status with { Phase = PromptRemotePhase.Uploaded };
        await SaveCheckpointAsync(db, run, status, upload);
        await SubmitAsync(db, run, context, slots, status, upload, token);
    }

    private async Task RejectAsync(PromptsDbContext db, PromptExperimentRecord run, PromptBatchContext context,
        IReadOnlyList<PromptExperimentSlotRecord> slots, PromptRemoteBatch status, PromptRemoteHandle? upload,
        CancellationToken token) {
        log.LogWarning("Batch {RunId} rejected before acceptance during {Phase}.", run.RunId, status.Phase);
        var outcomes = slots.Select(slot => new PromptBatchOutcome(slot.OperationId, PromptAttemptState.Failed,
            new(string.Empty, CostUsd: 0))).ToArray();
        Settle(slots, outcomes, clock.GetUtcNow());
        status = status with { Phase = PromptRemotePhase.Failed, Failed = slots.Count, Terminal = true, CleanedUp = upload is null };
        await SaveCheckpointAsync(db, run, status, upload);
        if (upload is not null) {
            await CleanupAsync(db, run, context, status, upload, token);
        }
    }

    private async Task MarkUncertainAsync(PromptsDbContext db, PromptExperimentRecord run,
        IReadOnlyList<PromptExperimentSlotRecord> slots, PromptRemoteBatch status, PromptRemoteHandle? upload, Exception error) {
        log.LogWarning("Batch {RunId} has unknown delivery during {Phase} ({Failure}). No replay.", run.RunId, status.Phase, error.GetType().Name);
        foreach (var slot in slots) {
            slot.State = PromptAttemptState.Uncertain;
            slot.Revision++;
        }
        await SaveCheckpointAsync(db, run, status with { Phase = PromptRemotePhase.Uncertain }, upload);
    }

    private async Task SubmitAsync(PromptsDbContext db, PromptExperimentRecord run, PromptBatchContext context,
        IReadOnlyList<PromptExperimentSlotRecord> slots, PromptRemoteBatch status, PromptRemoteHandle upload, CancellationToken token) {
        await CheckAsync(context.Owner, true, token);
        status = status with { Phase = PromptRemotePhase.Submitting };
        await SaveCheckpointAsync(db, run, status, upload);
        PromptRemoteProgress progress;
        try {
            progress = await Batches.SubmitAsync(context, upload, token);
        } catch (PromptBatchRejectedException) {
            await RejectAsync(db, run, context, slots, status, upload, token);
            return;
        } catch (Exception error) {
            await MarkUncertainAsync(db, run, slots, status, upload, error);
            if (error is OperationCanceledException or UnauthorizedAccessException) {
                throw;
            }
            return;
        }
        await SaveCheckpointAsync(db, run, status with { Phase = PromptRemotePhase.Submitted }, progress.Handle);
        await ReconcileAsync(db, run, context, slots, progress, token);
    }

    private async Task ContinueRemoteAsync(PromptsDbContext db, PromptExperimentRecord run, PromptExperimentPlan plan,
        PromptTestSuiteOwner owner, AdvancePromptExperiment? request, CancellationToken token) {
        var (status, handle, _) = ReadCheckpoint(run);
        if (status.CleanedUp || status.Phase is PromptRemotePhase.Uncertain or PromptRemotePhase.Uploading or PromptRemotePhase.Submitting) {
            return;
        }
        if (handle is null || plan.Mode != PromptExperimentMode.OpenAiBatch) {
            throw new InvalidDataException("Incomplete batch state.");
        }
        var context = Context(plan, owner);
        db.Attach(run);
        if (status.Terminal) {
            await CleanupAsync(db, run, context, status, handle, token);
            return;
        }
        var slots = await Slots(db, owner, run.RunId).ToArrayAsync(token);
        if (status.Phase == PromptRemotePhase.Uploaded) {
            if (request is null) {
                foreach (var slot in slots) {
                    slot.State = PromptAttemptState.Cancelled;
                    slot.Revision++;
                }
                status = status with { Phase = PromptRemotePhase.Cancelled, Terminal = true };
                await SaveCheckpointAsync(db, run, status, handle);
                await CleanupAsync(db, run, context, status, handle, token);
                return;
            }
            if (!request.ConfirmTransferAndCost || request.MaximumCalls < slots.Length) {
                throw Invalid("Confirm all uploaded positions before submitting.");
            }
            var publication = await suites.GetAsync(plan.SuiteId, plan.Version, token);
            var selected = publication.Content.Cases.Where(item => plan.CaseIds.Contains(item.CaseId)).ToArray();
            await PromptTestSuiteService.RequireSourcesAsync(db, publication.Content with { Cases = selected }, token);
            await ValidateCandidatesAsync(plan.Candidates, selected, token);
            var current = await CeilingsAsync(plan, owner, selected, token);
            if (slots.Any(slot => slot.MaximumCostUsd != current[0])) {
                throw Invalid("The price ceiling changed. Cancel this upload.");
            }
            var cases = selected.ToDictionary(item => item.CaseId);
            await Batches.RecheckAsync(context, slots.Select(slot => Input(slot, plan, cases[slot.CaseId], owner)).ToArray(), token);
            await SubmitAsync(db, run, context, slots, status, handle, token);
            return;
        }
        var progress = await Batches.RefreshAsync(context, handle, request is null && status.Phase != PromptRemotePhase.Cancelling, token);
        await ReconcileAsync(db, run, context, slots, progress, token);
    }

    private async Task ReconcileAsync(PromptsDbContext db, PromptExperimentRecord run, PromptBatchContext context,
        IReadOnlyList<PromptExperimentSlotRecord> slots, PromptRemoteProgress progress, CancellationToken token) {
        var terminal = progress.Phase is PromptRemotePhase.Completed or PromptRemotePhase.Cancelled
            or PromptRemotePhase.Failed or PromptRemotePhase.Expired;
        var status = new PromptRemoteBatch(progress.Phase, progress.Completed, progress.Failed, false, terminal);
        if (terminal) {
            var results = await Batches.ResultsAsync(context, progress, slots.Select(slot => slot.OperationId).ToArray(), token);
            Settle(slots, results, clock.GetUtcNow());
        }
        await CheckAsync(context.Owner, true, token);
        await SaveCheckpointAsync(db, run, status, progress.Handle);
        if (terminal) {
            await CleanupAsync(db, run, context, status, progress.Handle, token);
        }
    }

    private async Task CleanupAsync(PromptsDbContext db, PromptExperimentRecord run, PromptBatchContext context,
        PromptRemoteBatch status, PromptRemoteHandle handle, CancellationToken token) {
        try {
            await Batches.CleanupAsync(context, new(status.Phase, handle, status.Completed, status.Failed), token);
        } catch (Exception failure) when (failure is not UnauthorizedAccessException and not OperationCanceledException) {
            log.LogWarning("Batch {RunId} is reconciled but remote cleanup is pending ({Failure}).", run.RunId, failure.GetType().Name);
            return;
        }
        await SaveCheckpointAsync(db, run, status with { CleanedUp = true }, null);
    }
}
