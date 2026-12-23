using System.Text.Json;
using CanDoItAll.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace CanDoItAll.Modules.Prompts;

public sealed partial class PromptExperiments {
    private sealed record Checkpoint(PromptRemoteBatch Status, PromptRemoteHandle? Handle, DateTimeOffset ChangedAtUtc,
        bool Preparing = false, bool CancelRequested = false);

    private static Checkpoint ReadCheckpoint(PromptExperimentRecord run) =>
        JsonSerializer.Deserialize<Checkpoint>(run.RemoteJson!) ?? throw new InvalidDataException("Invalid batch checkpoint.");

    private PromptBatchContext RemoteContext(PromptExperimentPlan plan, PromptTestSuiteOwner owner) =>
        Context(plan, owner) with {
            CancellationRequestedAsync = async (phase, token) => {
                await using var db = await factory.CreateDbContextAsync(token);
                var checkpoint = ReadCheckpoint(await ReadAsync(db, owner, plan.RunId, token));
                if (checkpoint.Preparing || checkpoint.Status.Terminal || checkpoint.Status.Phase != phase) {
                    throw Conflict();
                }
                return checkpoint.CancelRequested;
            }
        };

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
        PromptRemoteBatch status, PromptRemoteHandle? handle, bool preparing = false) {
        var previous = run.RemoteJson is null ? null : ReadCheckpoint(run);
        var next = new Checkpoint(status, handle, clock.GetUtcNow(), preparing, previous?.CancelRequested == true);
        run.RemoteJson = JsonSerializer.Serialize(next);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        try {
            await db.SaveChangesAsync(timeout.Token);
        } catch (DbUpdateConcurrencyException) {
            // A concurrent cancellation may set only its intent while an identified transfer is in flight.
            if (previous is not { Preparing: false, CancelRequested: false } ||
                previous.Status.Phase is not (PromptRemotePhase.Uploading or PromptRemotePhase.Submitting)) {
                throw Conflict();
            }
            var stored = await db.Set<PromptExperimentRecord>().AsNoTracking()
                .SingleAsync(item => item.OwnerKey == run.OwnerKey && item.RunId == run.RunId, timeout.Token);
            if (ReadCheckpoint(stored) != (previous with { CancelRequested = true })) {
                throw Conflict();
            }
            db.Entry(run).Property(item => item.RemoteJson).OriginalValue = stored.RemoteJson;
            run.RemoteJson = JsonSerializer.Serialize(next with { CancelRequested = true });
            await CommitAsync(db, timeout.Token);
        }
    }

    private async Task StartRemoteAsync(PromptsDbContext db, PromptExperimentRecord run, PromptExperimentPlan plan,
        PromptTestSuiteOwner owner, PromptExperimentSlotRecord[] slots, PromptExperimentInput[] work, CancellationToken token) {
        db.Attach(run);
        foreach (var slot in slots) {
            Claim(db, slot, clock.GetUtcNow());
        }
        var context = RemoteContext(plan, owner);
        var status = new PromptRemoteBatch(PromptRemotePhase.Uploading, 0, 0, false, false);
        await SaveCheckpointAsync(db, run, status, null, preparing: true);
        PromptRemotePreparation prepared;
        try {
            prepared = await Batches.PrepareAsync(context, work, token);
            await CheckAsync(owner, true, token);
        } catch (PromptExperimentBlockedException) {
            await StopBeforeSubmitAsync(db, run, context, slots, status, null, false, token);
            return;
        } catch (Exception error) {
            await StopBeforeSubmitAsync(db, run, context, slots, status, null, error is OperationCanceledException, token);
            throw;
        }

        await SaveCheckpointAsync(db, run, status, null);
        PromptRemoteHandle upload;
        try {
            upload = await prepared.UploadAsync(token);
        } catch (PromptBatchCancelledBeforeSendException) {
            await StopBeforeSubmitAsync(db, run, context, slots, status, null, true, token);
            return;
        } catch (PromptBatchRejectedException) {
            await RejectAsync(db, run, context, slots, status, null, token);
            return;
        } catch (PromptExperimentBlockedException) {
            await StopBeforeSubmitAsync(db, run, context, slots, status, null, false, token);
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
        await SubmitAsync(db, run, plan, context, slots, status, upload, prepared, token);
    }

    private async Task StopBeforeSubmitAsync(PromptsDbContext db, PromptExperimentRecord run, PromptBatchContext context,
        IReadOnlyList<PromptExperimentSlotRecord> slots, PromptRemoteBatch status, PromptRemoteHandle? upload,
        bool cancelled, CancellationToken token) {
        foreach (var slot in slots) {
            slot.State = cancelled ? PromptAttemptState.Cancelled : PromptAttemptState.Blocked;
            slot.Revision++;
        }
        status = status with {
            Phase = cancelled ? PromptRemotePhase.Cancelled : PromptRemotePhase.Failed,
            Failed = cancelled ? 0 : slots.Count, Terminal = true, CleanedUp = upload is null
        };
        await SaveCheckpointAsync(db, run, status, upload);
        if (upload is not null) {
            await CleanupAsync(db, run, context, status, upload, token);
        }
    }

    private async Task RejectAsync(PromptsDbContext db, PromptExperimentRecord run, PromptBatchContext context,
        IReadOnlyList<PromptExperimentSlotRecord> slots, PromptRemoteBatch status, PromptRemoteHandle? upload,
        CancellationToken token) {
        log.LogWarning("Batch {RunId} rejected before acceptance during {Phase}.", run.RunId, status.Phase);
        var outcomes = slots.Select(slot => new PromptBatchOutcome(slot.OperationId, PromptAttemptState.Failed,
            new(string.Empty, CostUsd: 0))).ToArray();
        await SettleAsync(slots, outcomes, clock.GetUtcNow(), token);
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

    private async Task SubmitAsync(PromptsDbContext db, PromptExperimentRecord run, PromptExperimentPlan plan,
        PromptBatchContext context, IReadOnlyList<PromptExperimentSlotRecord> slots, PromptRemoteBatch status,
        PromptRemoteHandle upload, PromptRemotePreparation? prepared, CancellationToken token) {
        var owner = context.Owner;
        if (ReadCheckpoint(run).CancelRequested) {
            await StopBeforeSubmitAsync(db, run, context, slots, status, upload, true, token);
            return;
        }
        await CheckAsync(owner, true, token);
        var publication = await suites.GetAsync(plan.SuiteId, plan.Version, token);
        var selected = publication.Content.Cases.Where(item => plan.CaseIds.Contains(item.CaseId)).ToArray();
        await PromptTestSuiteService.RequireSourcesAsync(db, publication.Content with { Cases = selected }, token);
        await ValidateCandidatesAsync(plan.Candidates, selected, token);
        var current = await CeilingsAsync(plan, owner, selected, token);
        if (slots.Count != plan.CaseIds.Count * plan.Repeats ||
            slots.Any(slot => slot.MaximumCostUsd != current[0] || slot.State != PromptAttemptState.InFlight)) {
            throw Invalid("The positions or price ceiling changed. Cancel this upload.");
        }
        if (prepared is null) {
            var cases = selected.ToDictionary(item => item.CaseId);
            try {
                prepared = await Batches.PrepareAsync(context,
                    slots.Select(slot => Input(slot, plan, cases[slot.CaseId], owner)).ToArray(), token);
            } catch (PromptExperimentBlockedException) {
                await StopBeforeSubmitAsync(db, run, context, slots, status, upload, false, token);
                return;
            }
        }
        await CheckAsync(owner, true, token);
        status = status with { Phase = PromptRemotePhase.Submitting };
        await SaveCheckpointAsync(db, run, status, upload);
        PromptRemoteProgress progress;
        try {
            progress = await prepared.SubmitAsync(upload, token);
        } catch (PromptBatchCancelledBeforeSendException) {
            await StopBeforeSubmitAsync(db, run, context, slots, status, upload, true, token);
            return;
        } catch (PromptBatchRejectedException) {
            await RejectAsync(db, run, context, slots, status, upload, token);
            return;
        } catch (PromptExperimentBlockedException) {
            await StopBeforeSubmitAsync(db, run, context, slots, status, upload, false, token);
            return;
        } catch (Exception error) {
            await MarkUncertainAsync(db, run, slots, status, upload, error);
            if (error is OperationCanceledException or UnauthorizedAccessException) {
                throw;
            }
            return;
        }
        await SaveCheckpointAsync(db, run, status with { Phase = PromptRemotePhase.Submitted }, progress.Handle);
        if (ReadCheckpoint(run).CancelRequested && progress.Phase is PromptRemotePhase.Submitted or PromptRemotePhase.Running) {
            progress = await Batches.RefreshAsync(context, progress.Handle, true, token);
        }
        await ReconcileAsync(db, run, context, slots, progress, token);
    }

    private async Task ContinueRemoteAsync(PromptsDbContext db, PromptExperimentRecord run, PromptExperimentPlan plan,
        PromptTestSuiteOwner owner, AdvancePromptExperiment? request, CancellationToken token) {
        var checkpoint = ReadCheckpoint(run);
        var status = checkpoint.Status;
        var handle = checkpoint.Handle;
        if (status.CleanedUp || status.Phase == PromptRemotePhase.Uncertain) {
            return;
        }
        if (plan.Mode != PromptExperimentMode.OpenAiBatch) {
            throw new InvalidDataException("Incomplete batch state.");
        }
        var context = RemoteContext(plan, owner);
        db.Attach(run);
        if (request is null && !status.Terminal && !checkpoint.CancelRequested) {
            await CheckAsync(owner, true, token);
            checkpoint = checkpoint with { CancelRequested = true };
            run.RemoteJson = JsonSerializer.Serialize(checkpoint);
            await CommitAsync(db, token);
        }
        if (checkpoint.Preparing && checkpoint.CancelRequested) {
            var claimed = await Slots(db, owner, run.RunId).ToArrayAsync(token);
            await StopBeforeSubmitAsync(db, run, context, claimed, status, null, true, token);
            return;
        }
        if (status.Phase is PromptRemotePhase.Uploading or PromptRemotePhase.Submitting) {
            return;
        }
        if (handle is null) {
            throw new InvalidDataException("Incomplete batch state.");
        }
        if (status.Terminal) {
            await CleanupAsync(db, run, context, status, handle, token);
            return;
        }
        var slots = await Slots(db, owner, run.RunId).ToArrayAsync(token);
        if (status.Phase == PromptRemotePhase.Uploaded) {
            if (!checkpoint.CancelRequested && (request is not { ConfirmTransferAndCost: true } || request.MaximumCalls < slots.Length)) {
                throw Invalid("Confirm all uploaded positions before submitting.");
            }
            await SubmitAsync(db, run, plan, context, slots, status, handle, null, token);
            return;
        }
        var progress = await Batches.RefreshAsync(context, handle, checkpoint.CancelRequested && status.Phase != PromptRemotePhase.Cancelling, token);
        await ReconcileAsync(db, run, context, slots, progress, token);
    }

    private async Task ReconcileAsync(PromptsDbContext db, PromptExperimentRecord run, PromptBatchContext context,
        IReadOnlyList<PromptExperimentSlotRecord> slots, PromptRemoteProgress progress, CancellationToken token) {
        var terminal = progress.Phase is PromptRemotePhase.Completed or PromptRemotePhase.Cancelled
            or PromptRemotePhase.Failed or PromptRemotePhase.Expired;
        var status = new PromptRemoteBatch(progress.Phase, progress.Completed, progress.Failed, false, terminal);
        var results = terminal
            ? await Batches.ResultsAsync(context, progress, slots.Select(slot => slot.OperationId).ToArray(), token)
            : null;
        await CheckAsync(context.Owner, true, token);
        if (results is not null) {
            await SettleAsync(slots, results, clock.GetUtcNow(), token);
        }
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
