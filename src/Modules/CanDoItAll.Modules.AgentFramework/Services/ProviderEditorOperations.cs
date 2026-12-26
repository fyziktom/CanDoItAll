using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Modules.AgentFramework.ProviderManagement;
using Microsoft.AspNetCore.Components.Forms;

namespace CanDoItAll.Modules.AgentFramework;

public enum ProviderFeedbackKind { Success, Warning, Error }
public sealed record ProviderEditorFeedback(ProviderFeedbackKind Kind, string Title, string Message);

public sealed class ProviderEditorOperations(ProviderProfilesSession session, IProviderEditorCommands commands) {
    private Operation? active;
    private PendingCommit? pending;
    private ProviderUnresolvedAttempt? Unresolved => session.Recovery.Find(session.State.ProviderId);
    private long generation;

    public bool IsBusy => active is { } operation && IsCurrent(operation);
    public bool HasPendingReconciliation => pending is { } commit && session.IsCurrentSelection(commit.Version);
    public bool IsWriteUnconfirmed => Unresolved is { RetryAllowed: false };
    public bool HasVerifiedRetry => Unresolved is { RetryAllowed: true };
    public bool CanAcknowledgeDiagnostic => Unresolved is { Attempt.Kind: ProviderMutationKind.HealthPersistence };
    public bool CanReviewCurrent => !HasPendingReconciliation && (session.MissingAcceptedSnapshot ||
        Unresolved is { Attempt.Kind: ProviderMutationKind.Create or ProviderMutationKind.Update });
    public Guid? CandidateProviderId => Unresolved?.Attempt.ProviderId;
    public bool WritesBlocked => IsBusy || HasPendingReconciliation || IsWriteUnconfirmed || session.NeedsComparison;

    public async Task<ProviderEditorFeedback?> SaveAsync() {
        if (WritesBlocked || !session.CanEdit || session.IsSourceManaged) {
            return null;
        }
        if (!await session.Editor.ValidateAsync()) {
            return new(ProviderFeedbackKind.Error, "Provider save rejected", "Correct the invalid provider fields before saving.");
        }
        ProviderEditorSubmission submission;
        try {
            submission = Unresolved is { RetryAllowed: true, Submission: { } retry }
                ? retry : ProviderEditorSubmission.CaptureForSave(session.Draft, session.Editor, session.Original);
        } catch (InvalidOperationException) {
            return new(ProviderFeedbackKind.Error, "Provider save rejected", "Check provider configuration before saving the catalog.");
        }
        var request = submission.CreateRequest();
        if (string.IsNullOrWhiteSpace(request.DefaultModel) ||
            (request.SuggestedModels.Count > 0 && !request.SuggestedModels.Contains(request.DefaultModel.Trim(), StringComparer.OrdinalIgnoreCase))) {
            return new(ProviderFeedbackKind.Error, "Provider save rejected",
                "Choose a default model from this provider's model catalog before saving.");
        }
        var operation = Begin(submission.Attempt, submission);
        try {
            var result = await commands.SaveAsync(submission, operation.Token);
            TrackResult(operation, result);
            if (!IsCurrent(operation)) {
                return null;
            }
            if (result.Disposition != ProviderWriteDisposition.Committed) {
                return Rejection(operation, result);
            }
            session.BindCommittedIdentity(result.ProviderId!.Value, result.ConcurrencyToken);
            session.AcceptCommitted(submission, result.Accepted);
            pending = new(operation.Version, result.ProviderId.Value, submission, Deleted: false, RepairProjection: result.Message is not null);
            if (result.Message is not null) {
                return new(ProviderFeedbackKind.Warning, "Provider saved", result.Message);
            }
            return await ReconcileAsync(operation, repair: false);
        } catch (OperationCanceledException) when (operation.Token.IsCancellationRequested) {
            return null;
        } catch (Exception) {
            TrackResult(operation, new(ProviderWriteDisposition.Unconfirmed));
            if (!IsCurrent(operation)) {
                return null;
            }
            return Rejection(operation, new(ProviderWriteDisposition.Unconfirmed,
                Message: "The provider write is unconfirmed. Verify its canonical state before another write."));
        } finally {
            End(operation);
        }
    }

    public async Task<ProviderEditorFeedback?> DeleteAsync() {
        if (WritesBlocked || !session.CanEdit || session.IsSourceManaged || session.State.ProviderId is not { } providerId) {
            return null;
        }
        var attempt = new ProviderMutationAttempt(Guid.NewGuid(), providerId, ProviderMutationKind.Delete, session.Draft.ExpectedConcurrencyToken);
        var operation = Begin(attempt);
        try {
            var result = await commands.DeleteAsync(attempt, operation.Token);
            TrackResult(operation, result);
            if (!IsCurrent(operation)) {
                return null;
            }
            if (result.Disposition != ProviderWriteDisposition.Committed) {
                return Rejection(operation, result);
            }
            session.MarkTargetUnavailable("This provider was deleted. Select another provider or create a new draft.");
            pending = new(operation.Version, providerId, null, Deleted: true, RepairProjection: result.Message is not null);
            if (result.Message is not null) {
                return new(ProviderFeedbackKind.Warning, "Provider deleted", result.Message);
            }
            return await ReconcileAsync(operation, repair: false);
        } catch (OperationCanceledException) when (operation.Token.IsCancellationRequested) {
            return null;
        } catch (Exception) {
            TrackResult(operation, new(ProviderWriteDisposition.Unconfirmed));
            if (!IsCurrent(operation)) {
                return null;
            }
            return Rejection(operation, new(ProviderWriteDisposition.Unconfirmed,
                Message: "The provider write is unconfirmed. Verify its canonical state before another write."));
        } finally {
            End(operation);
        }
    }

    public async Task<ProviderEditorFeedback?> ProbeDecisionAsync(DecisionTarget? target, Func<CancellationToken, ValueTask> revalidate) {
        if (WritesBlocked || !session.CanEdit || session.IsSourceManaged || target is null ||
            session.SelectedProvider is not { } profile || DecisionModelPolicy.Resolve(profile, target) is not { } binding) {
            return null;
        }
        var config = session.Draft.ConfigurationJson;
        var operation = Begin();
        try {
            var bindings = DecisionModelPolicy.Read(config);
            if (!bindings.Contains(binding) || session.Draft.BaseUrl?.Trim().TrimEnd('/') != binding.Endpoint) {
                return new(ProviderFeedbackKind.Warning, "Review changes", "Save the current target before running a probe.");
            }
            var feedback = await commands.ProbeDecisionAsync(target, binding, revalidate, operation.Token);
            if (!IsCurrent(operation)) {
                return null;
            }
            if (feedback.Kind == ProviderFeedbackKind.Success) {
                if (config != session.Draft.ConfigurationJson) {
                    return new(ProviderFeedbackKind.Warning, "Probe passed", "The draft changed while testing. No verification time was applied.");
                }
                var verified = binding with { VerifiedAtUtc = DateTimeOffset.UtcNow };
                session.Draft.ConfigurationJson = DecisionModelPolicy.Write(config, bindings.Select(item => item == binding ? verified : item).ToArray());
                session.Editor.Notify(nameof(session.Draft.ConfigurationJson));
            }
            return feedback;
        } catch (OperationCanceledException) when (operation.Token.IsCancellationRequested) {
            return null;
        } catch (Exception failure) when (failure is not UnauthorizedAccessException) {
            return new(ProviderFeedbackKind.Warning, "Probe unavailable", "Check provider history before retrying.");
        } finally {
            End(operation);
        }
    }

    public async Task<ProviderEditorFeedback?> DiscoverVoicesAsync(Func<CancellationToken, ValueTask> revalidate) {
        if (WritesBlocked || !session.CanEdit || session.IsSourceManaged || session.Editor.VoiceHttp is not { } settings) {
            return null;
        }
        var draft = session.Draft;
        var editor = session.Editor;
        editor.SpeechModels = [];
        if (session.SelectedProvider is not { Kind: CanDoItAll.AgentFramework.Models.ProviderKind.VoiceHttp, IsEnabled: true } saved ||
            draft.ExpectedConcurrencyToken is not { } revision || saved.BaseUrl != draft.BaseUrl ||
            saved.ApiKeyEnvironmentVariable != draft.ApiKeyEnvironmentVariable ||
            VoiceHttpConfiguration.Read(saved) is not { } savedSettings || settings.Protocol != savedSettings.Protocol ||
            settings.Authentication != savedSettings.Authentication) {
            editor.VoiceCatalogNotice = "Save and enable this connection before loading voices.";
            return null;
        }
        var operation = Begin();
        editor.VoiceCatalogNotice = "Loading voices…";
        try {
            var inventory = await commands.DiscoverVoicesAsync(saved.Id, revision, revalidate, operation.Token);
            if (!IsCurrent(operation) || draft.BaseUrl != saved.BaseUrl || draft.ApiKeyEnvironmentVariable != saved.ApiKeyEnvironmentVariable ||
                editor.VoiceHttp?.Protocol != settings.Protocol || editor.VoiceHttp?.Authentication != settings.Authentication) {
                return null;
            }
            editor.SpeechModels = inventory.SpeechModels;
            editor.VoiceCatalogNotice = inventory.Status switch {
                ProviderInventoryStatus.Partial when inventory.SpeechModels.Count > 0 =>
                    "Select a speech model and its speakers. Save to apply your choices.",
                ProviderInventoryStatus.Partial => "The server reported no installed speech models.",
                ProviderInventoryStatus.Unsupported => "No speaker catalog at this endpoint. Enter the IDs supplied by your provider.",
                ProviderInventoryStatus.AccessDenied => "The server denied access to its speaker catalog. Check the stored credential.",
                _ => "Could not read the voice catalog. Check the saved connection and try again."
            };
        } catch (OperationCanceledException) when (operation.Token.IsCancellationRequested) {
        } catch (NotSupportedException) {
            editor.VoiceCatalogNotice = "Voice discovery is unavailable in this host.";
        } catch (InvalidOperationException) {
            editor.VoiceCatalogNotice = "Check the saved connection, reload the provider and try again.";
        } finally {
            End(operation);
        }
        return null;
    }

    public async Task<ProviderEditorFeedback?> CheckHealthAsync() {
        if (WritesBlocked || !session.CanEdit || session.State.ProviderId is not { } providerId) {
            return null;
        }
        var sourceManaged = session.IsSourceManaged;
        var operation = Begin(sourceManaged ? null : new(Guid.NewGuid(), providerId, ProviderMutationKind.HealthPersistence, session.Draft.ExpectedConcurrencyToken));
        try {
            var result = await commands.CheckHealthAsync(providerId, sourceManaged, operation.Token);
            if (result.Persistence is { } persistence) {
                TrackResult(operation, persistence);
            }
            if (!IsCurrent(operation)) {
                return null;
            }
            if (result.Persistence is { Disposition: not ProviderWriteDisposition.Committed } failed) {
                return Rejection(operation, failed);
            }
            if (result.Persistence is { } committed) {
                pending = new(operation.Version, providerId, null, Deleted: false, RepairProjection: committed.Message is not null, ReadEditor: false);
                if (committed.Message is not null) {
                    return new(ProviderFeedbackKind.Warning, "Provider health saved", committed.Message);
                }
                var reconciliation = await ReconcileAsync(operation, repair: false);
                if (!IsCurrent(operation) || HasPendingReconciliation) {
                    return reconciliation;
                }
            }
            if (!IsCurrent(operation)) {
                return null;
            }
            if (!sourceManaged && result.Health is { Success: true } hint) {
                session.Editor.DetectedDecisionModels = hint.DecisionModels;
            }
            return result.Health is { } health
                ? new(health.Success ? ProviderFeedbackKind.Success : ProviderFeedbackKind.Warning,
                    "Provider health check", health.Summary)
                : new(ProviderFeedbackKind.Warning, "Provider health check", "The diagnostic result could not be read.");
        } catch (OperationCanceledException) when (operation.Token.IsCancellationRequested) {
            return null;
        } catch (Exception) {
            TrackResult(operation, new(ProviderWriteDisposition.Unconfirmed));
            if (!IsCurrent(operation)) {
                return null;
            }
            if (sourceManaged) {
                return new(ProviderFeedbackKind.Warning, "Provider health check", "The diagnostic did not complete. No local provider write was requested.");
            }
            return Rejection(operation, new(ProviderWriteDisposition.Unconfirmed,
                Message: "The provider write is unconfirmed. Verify its canonical state before another write."));
        } finally {
            End(operation);
        }
    }

    public async Task<ProviderEditorFeedback?> DiscoverModelsAsync() {
        if (WritesBlocked || !session.CanEdit || session.IsSourceManaged) {
            return null;
        }
        var submission = ProviderEditorSubmission.Capture(session.Draft, session.Editor);
        var operation = Begin();
        try {
            var result = await commands.DiscoverModelsAsync(submission, operation.Token);
            if (!IsCurrent(operation)) {
                return null;
            }
            if (!result.IsSuccess) {
                return new(ProviderFeedbackKind.Warning, "Provider models unavailable", "Model discovery did not succeed. The draft is retained.");
            }
            if (submission.HasLaterEdits(session.Draft)) {
                return new(ProviderFeedbackKind.Warning, "Provider draft changed", "The discovery result was not applied because the draft changed. Retry discovery when ready.");
            }
            var discovered = result.Value!.AllModels.Count > 0 ? result.Value.AllModels : result.Value.Models;
            session.Editor.DiscoveredModels = discovered;
            var previous = session.Draft.SuggestedModels.ToHashSet(StringComparer.OrdinalIgnoreCase);
            var added = discovered.Except(previous, StringComparer.OrdinalIgnoreCase).Count();
            var removed = previous.Except(discovered, StringComparer.OrdinalIgnoreCase).Count();
            session.Editor.DetectedDecisionModels = result.Value.DecisionModels;
            session.Editor.DiscoverySummary = $"{discovered.Count} listed · {added} new · {removed} configured but not listed";
            session.Draft.ModelPrices = result.Value.ModelPrices;
            session.Editor.Notify(nameof(session.Draft.ModelPrices));
            if (session.Editor.TryPrepareOpenAiStarter()) {
                return new(ProviderFeedbackKind.Success, "OpenAI services ready to review",
                    "Supported services from this account are enabled in the new draft. Review Services and Decisions before saving.");
            }
            return new(ProviderFeedbackKind.Success, "Provider models loaded",
                "Review available models under Runtime. Prices were refreshed in this draft. Your enabled models and defaults are unchanged.");
        } catch (OperationCanceledException) when (operation.Token.IsCancellationRequested) {
            return null;
        } catch (Exception) {
            return IsCurrent(operation) ? new(ProviderFeedbackKind.Error, "Provider models unavailable", "Model discovery failed. The draft is retained.") : null;
        } finally {
            End(operation);
        }
    }

    public async Task<ProviderEditorFeedback?> RetryReconciliationAsync() {
        if (IsBusy || !HasPendingReconciliation) {
            return null;
        }
        var operation = Begin();
        try {
            return await ReconcileAsync(operation, repair: true);
        } catch (OperationCanceledException) when (operation.Token.IsCancellationRequested) {
            return null;
        } finally {
            End(operation);
        }
    }

    private async Task<ProviderEditorFeedback?> ReconcileAsync(Operation operation, bool repair) {
        var commit = pending!;
        try {
            if (repair && commit.RepairProjection) {
                await commands.ReconcileAsync(commit.ProviderId, operation.Token);
                if (!IsCurrent(operation)) {
                    return null;
                }
                pending = commit = commit with { RepairProjection = false };
            }
            var catalogRead = await session.RefreshMetadataAsync(operation.Token);
            if (!IsCurrent(operation)) {
                return null;
            }
            var editorRead = commit.Deleted || !commit.ReadEditor || await session.ReconcileCommittedAsync(commit.Submission, operation.Token);
            if (!IsCurrent(operation)) {
                return null;
            }
            if (!catalogRead || !editorRead) {
                return new(ProviderFeedbackKind.Warning, "Provider change saved",
                    "The change is committed. Retry reconciliation to refresh its state without repeating the write.");
            }
            pending = null;
            return new(ProviderFeedbackKind.Success, commit.Deleted ? "Provider deleted" : "Provider saved",
                commit.Deleted ? "The provider was deleted." : "The committed provider state is current.");
        } catch (OperationCanceledException) when (operation.Token.IsCancellationRequested) {
            return null;
        } catch (Exception) {
            return IsCurrent(operation) ? new(ProviderFeedbackKind.Warning, "Provider change saved",
                "Reconciliation is still pending. Retrying it does not repeat the write.") : null;
        }
    }

    private ProviderEditorFeedback Rejection(Operation operation, ProviderWriteResult result) {
        TrackResult(operation, result);
        if (result.Disposition == ProviderWriteDisposition.Conflict) {
            session.RequireComparison();
        }
        return new(ProviderFeedbackKind.Error, "Provider operation not completed", result.Message ?? "The provider request was rejected.");
    }

    private void TrackResult(Operation operation, ProviderWriteResult result) {
        if (operation.Attempt is not { } attempt) {
            return;
        }
        if (result.Disposition == ProviderWriteDisposition.Unconfirmed ||
            (result.Disposition == ProviderWriteDisposition.Conflict && attempt.IsCreate &&
                session.Recovery.Find(attempt.ProviderId) is not null)) {
            var dispatchId = attempt.AttemptId;
            if (result.Attempt is { } receipt && receipt.ProviderId == attempt.ProviderId && receipt.Kind == attempt.Kind) {
                attempt = receipt;
            }
            session.Recovery.Retain(new(attempt, operation.Submission, operation.Context, operation.Section, DispatchId: dispatchId));
        } else {
            session.Recovery.Complete(attempt);
        }
    }

    public async Task<ProviderEditorFeedback?> VerifyUnconfirmedAsync() {
        if (!session.IsCurrentSelection(session.SelectionVersion) || IsBusy || Unresolved is not { } unresolved) {
            return null;
        }
        if (unresolved.Attempt.IsCreate) {
            session.ResumeNewAttempt(unresolved);
        }
        var operation = Begin();
        try {
            var result = await commands.VerifyAsync(unresolved.Attempt, operation.Token);
            if (!IsCurrent(operation) || result.ProviderId != unresolved.Attempt.ProviderId ||
                session.Recovery.Find(session.State.ProviderId) != unresolved) {
                return null;
            }
            if (result.Disposition == ProviderVerificationDisposition.StillUnconfirmed ||
                result.Disposition == ProviderVerificationDisposition.DefinitelyNotCommitted && unresolved.Attempt.IsCreate) {
                return new(ProviderFeedbackKind.Warning, "Provider verification unresolved",
                    "Canonical state could not establish this attempt's outcome. No write was repeated.");
            }
            if (result.Disposition == ProviderVerificationDisposition.DefinitelyNotCommitted) {
                session.Recovery.AllowRetry(unresolved);
                return new(ProviderFeedbackKind.Warning, "Provider write was not committed",
                    "You can retry the verified write. A new provider retry keeps the same candidate identity.");
            }
            session.Recovery.Remove(unresolved);
            var deleted = unresolved.Attempt.Kind == ProviderMutationKind.Delete;
            if (deleted) {
                session.MarkTargetUnavailable("This provider is deleted. Select another provider or create a new draft.");
            } else if (unresolved.Attempt.Kind != ProviderMutationKind.HealthPersistence) {
                session.BindCommittedIdentity(result.ProviderId, result.ConcurrencyToken);
            }
            pending = new(operation.Version, result.ProviderId, unresolved.Submission, deleted, RepairProjection: true,
                ReadEditor: unresolved.Attempt.Kind != ProviderMutationKind.HealthPersistence);
            return await ReconcileAsync(operation, repair: true);
        } catch (OperationCanceledException) when (operation.Token.IsCancellationRequested) {
            return null;
        } catch (Exception) {
            return IsCurrent(operation) ? new(ProviderFeedbackKind.Warning, "Provider verification unresolved",
                "Canonical state could not be read. The attempt remains blocked; no write was repeated.") : null;
        } finally {
            End(operation);
        }
    }

    public async Task<ProviderEditorFeedback?> AcknowledgeDiagnosticAsync() {
        if (IsBusy || Unresolved is not { Attempt.Kind: ProviderMutationKind.HealthPersistence } unresolved) {
            return null;
        }
        var operation = Begin();
        try {
            if (!await session.RefreshMetadataAsync(operation.Token) || !IsCurrent(operation) ||
                !session.Recovery.AcknowledgeDiagnostic(unresolved)) {
                return null;
            }
            return new(ProviderFeedbackKind.Warning, "Diagnostic outcome remains unconfirmed",
                "Current metadata was read. Your original draft is retained; no diagnostic was repeated and no configuration version was adopted.");
        } catch (OperationCanceledException) when (operation.Token.IsCancellationRequested) {
            return null;
        } finally {
            End(operation);
        }
    }

    public async Task ReviewCurrentAsync() {
        if (IsBusy || !CanReviewCurrent || (Unresolved?.Attempt.ProviderId ?? session.State.ProviderId) is not { } providerId) {
            return;
        }
        var operation = Begin();
        try {
            await session.ReviewCurrentAsync(providerId, operation.Token);
        } finally {
            End(operation);
        }
    }

    public ProviderEditorFeedback? ApplyCurrentReview() {
        if (IsBusy || !CanReviewCurrent || !session.ApplyCurrentReview()) {
            return null;
        }
        if (Unresolved is { } unresolved) {
            session.Recovery.AcknowledgeCurrentReview(unresolved);
        }
        return new(ProviderFeedbackKind.Warning, "Current version reviewed",
            "Your draft is retained against the reviewed current version. The earlier outcome is unchanged; no write was repeated. Review the draft and Save separately.");
    }

    public Task<ProviderEditorFeedback?> RetryVerifiedAsync() => Unresolved is { RetryAllowed: true } entry
        ? entry.Attempt.Kind switch {
            ProviderMutationKind.Create or ProviderMutationKind.Update => SaveAsync(),
            ProviderMutationKind.Delete => DeleteAsync(),
            ProviderMutationKind.HealthPersistence => CheckHealthAsync(),
            _ => Task.FromResult<ProviderEditorFeedback?>(null)
        }
        : Task.FromResult<ProviderEditorFeedback?>(null);

    private Operation Begin(ProviderMutationAttempt? attempt = null, ProviderEditorSubmission? submission = null) {
        if (attempt is not null) {
            session.Recovery.Begin(attempt);
        }
        return active = new(++generation, session.SelectionVersion, CancellationTokenSource.CreateLinkedTokenSource(session.TargetCancellationToken),
            attempt, submission, session.EditContext, session.State.Section);
    }
    private bool IsCurrent(Operation operation) => ReferenceEquals(active, operation) &&
        session.IsCurrentSelection(operation.Version) && !operation.Token.IsCancellationRequested;
    private void End(Operation operation) {
        operation.Cancellation.Dispose();
        if (ReferenceEquals(active, operation)) {
            active = null;
        }
    }
    private sealed record Operation(long Generation, long Version, CancellationTokenSource Cancellation,
        ProviderMutationAttempt? Attempt, ProviderEditorSubmission? Submission, EditContext Context, ProviderEditorSection Section) {
        public CancellationToken Token { get; } = Cancellation.Token;
    }
    private sealed record PendingCommit(long Version, Guid ProviderId, ProviderEditorSubmission? Submission, bool Deleted, bool RepairProjection, bool ReadEditor = true);
}
