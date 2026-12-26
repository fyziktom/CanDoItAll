using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Llm.Abstractions;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Modules.AgentFramework.ProviderManagement;
using CanDoItAll.SharedKernel;
using CanDoItAll.SharedKernel.Configuration;
using EditorModel = CanDoItAll.AgentFramework.Models.ProviderProfileEditorModel;

namespace CanDoItAll.Modules.AgentFramework;

public enum ProviderWriteDisposition { Rejected, Conflict, Committed, Unconfirmed }

public sealed record ProviderWriteResult(
    ProviderWriteDisposition Disposition,
    Guid? ProviderId = null,
    string? Message = null,
    Guid? ConcurrencyToken = null,
    ProviderMutationAttempt? Attempt = null,
    EditorModel? Accepted = null);

public sealed record ProviderHealthCheckOutcome(ProviderHealthResult? Health, ProviderWriteResult? Persistence);

public interface IProviderEditorCommands {
    Task<ProviderInventory> DiscoverVoicesAsync(Guid providerId, Guid revision,
        Func<CancellationToken, ValueTask> revalidate, CancellationToken cancellationToken)
        => throw new NotSupportedException("Voice discovery is unavailable in this host.");
    Task<ProviderEditorFeedback> ProbeDecisionAsync(DecisionTarget target, DecisionModelBinding binding,
        Func<CancellationToken, ValueTask> revalidate, CancellationToken cancellationToken)
        => throw new NotSupportedException("Decision probes are unavailable in this host.");
    Task<ProviderWriteResult> SaveAsync(ProviderEditorSubmission submission, CancellationToken cancellationToken);
    Task<ProviderWriteResult> DeleteAsync(Guid providerId, CancellationToken cancellationToken);
    Task<ProviderWriteResult> DeleteAsync(ProviderMutationAttempt attempt, CancellationToken cancellationToken)
        => throw new NotSupportedException("This provider editor owner does not support original-bound deletion.");
    Task<ProviderHealthCheckOutcome> CheckHealthAsync(Guid providerId, bool sourceManaged, CancellationToken cancellationToken);
    Task<Result<ProviderModelPricingRefreshResult>> DiscoverModelsAsync(ProviderEditorSubmission submission, CancellationToken cancellationToken);
    Task ReconcileAsync(Guid providerId, CancellationToken cancellationToken);
    Task<ProviderMutationVerification> VerifyAsync(ProviderMutationAttempt attempt, CancellationToken cancellationToken);
}

public sealed class ProviderEditorCommands(
    IProviderRuntimeAdministrationService runtime,
    IProviderAdministrationService administration,
    IProviderCatalogReconciliation reconciliation,
    IProviderMutationVerification verification,
    IProviderModelInspector inspector) : IProviderEditorCommands {
    public Task<ProviderInventory> DiscoverVoicesAsync(Guid providerId, Guid revision,
        Func<CancellationToken, ValueTask> revalidate, CancellationToken cancellationToken) =>
        inspector.InspectAsync(providerId, revision, revalidate, cancellationToken);

    public async Task<ProviderEditorFeedback> ProbeDecisionAsync(DecisionTarget target, DecisionModelBinding binding,
        Func<CancellationToken, ValueTask> revalidate, CancellationToken cancellationToken) {
        try {
            var result = await runtime.ProbeDecisionAsync(target, binding, revalidate, cancellationToken);
            var charge = result.Cost is { } amount ? $"{amount} {result.Currency}" : "price unavailable";
            var usage = $"{result.Usage.InputTokens} input tokens, {result.Usage.OutputTokens} output tokens, {charge}.";
            return result.Answers is [{ Probability: > 0.5 }]
                ? new(ProviderFeedbackKind.Success, "Text probe passed", $"{usage} Save the provider to retain the check time.")
                : new(ProviderFeedbackKind.Warning, "Unexpected decision", usage);
        } catch (NotSupportedException) {
            return new(ProviderFeedbackKind.Warning, "Probe unavailable", "This host has no decision runtime.");
        } catch (DecisionInvocationException failure) {
            return new(ProviderFeedbackKind.Warning, "Decision probe failed", $"The operation returned {failure.Kind}. Check history before retrying.");
        }
    }

    public async Task<ProviderWriteResult> SaveAsync(ProviderEditorSubmission submission, CancellationToken cancellationToken) {
        EditorModel? accepted = null;
        var result = await ExecuteWriteAsync(async () => {
            accepted = await runtime.SaveProviderEditorAsync(submission.CreateRequest(), cancellationToken);
            return accepted.Id ?? throw new InvalidOperationException("The provider owner returned no committed identity.");
        }, cancellationToken, submission.Attempt);
        return result with {
            Accepted = result.Accepted ?? accepted,
            ConcurrencyToken = result.ConcurrencyToken ?? accepted?.ExpectedConcurrencyToken
        };
    }

    public Task<ProviderWriteResult> DeleteAsync(Guid providerId, CancellationToken cancellationToken)
        => ExecuteWriteAsync(async () => {
            await runtime.DeleteProviderAsync(providerId, cancellationToken);
            return providerId;
        }, cancellationToken);

    public Task<ProviderWriteResult> DeleteAsync(ProviderMutationAttempt attempt, CancellationToken cancellationToken) {
        if (attempt.Kind != ProviderMutationKind.Delete || attempt.ProviderId == Guid.Empty ||
            attempt.ExpectedConcurrencyToken is not { } expected || expected == Guid.Empty) {
            return Task.FromResult(new ProviderWriteResult(ProviderWriteDisposition.Conflict,
                Message: "The original provider version is unavailable. Read and review the provider before deleting it."));
        }
        return ExecuteWriteAsync(async () => {
            await runtime.DeleteProviderAsync(attempt.ProviderId, expected, cancellationToken);
            return attempt.ProviderId;
        }, cancellationToken, attempt);
    }

    public async Task<ProviderHealthCheckOutcome> CheckHealthAsync(
        Guid providerId, bool sourceManaged, CancellationToken cancellationToken) {
        if (sourceManaged) {
            return new(await runtime.TestProviderAsync(providerId, cancellationToken), null);
        }
        ProviderHealthResult? health = null;
        try {
            var write = await ExecuteWriteAsync(async () => {
                health = await runtime.TestProviderAsync(providerId, cancellationToken);
                return providerId;
            }, cancellationToken);
            return new(health, write);
        } catch (ProviderHealthDiagnosticException exception) {
            return new(new(false, exception.Message, []), null);
        }
    }

    public Task<Result<ProviderModelPricingRefreshResult>> DiscoverModelsAsync(
        ProviderEditorSubmission submission, CancellationToken cancellationToken) {
        var draft = submission.CreateRequest();
        var request = new ProviderManagement.ProviderProfileEditorModel {
            Id = draft.Id,
            Name = draft.Name,
            ConnectorPluginKey = ProviderMetadata.ResolveConnectorPluginKey(draft, null),
            ApiKeySecretId = ProviderMetadata.ResolveSecretRecordId(draft),
            Configuration = ConnectorConfigState.FromJson(draft.ConfigurationJson),
            IsPrivateProvider = draft.IsPrivateProvider,
            ModelPrices = draft.ModelPrices
        };
        request.Configuration.SetText(ProviderConnectorFieldKeys.BaseUrl, draft.BaseUrl);
        request.Configuration.SetText(ProviderConnectorFieldKeys.DefaultModel, draft.DefaultModel);
        return administration.RefreshProviderModelPricesAsync(request, cancellationToken);
    }

    public Task ReconcileAsync(Guid providerId, CancellationToken cancellationToken)
        => reconciliation.ReconcileAsync(providerId, cancellationToken);

    public Task<ProviderMutationVerification> VerifyAsync(ProviderMutationAttempt attempt, CancellationToken cancellationToken)
        => verification.VerifyAsync(attempt, cancellationToken);

    private static async Task<ProviderWriteResult> ExecuteWriteAsync(Func<Task<Guid>> write, CancellationToken cancellationToken, ProviderMutationAttempt? attempt = null) {
        cancellationToken.ThrowIfCancellationRequested();
        try {
            return new(ProviderWriteDisposition.Committed, await write());
        } catch (ProviderMutationCommittedException exception) {
            return new(ProviderWriteDisposition.Committed, exception.ProviderId, exception.Message, exception.Commit.ConcurrencyToken,
                Accepted: exception.Commit.Accepted);
        } catch (ProviderMutationUnconfirmedException exception) {
            return new(ProviderWriteDisposition.Unconfirmed, exception.Attempt.ProviderId, exception.Message, Attempt: exception.Attempt);
        } catch (ProviderProfileConcurrencyException) {
            return new(ProviderWriteDisposition.Conflict, Message: "The provider changed. Reload before saving again.");
        } catch (UnauthorizedAccessException) {
            return new(ProviderWriteDisposition.Rejected, Message: "The original provider editing access is no longer available. Your draft is retained.");
        } catch (ProviderProfileValidationException exception) {
            return new(ProviderWriteDisposition.Rejected, Message: exception.Message);
        } catch (SharedProviderProfileDeletionBlockedException exception) {
            return new(ProviderWriteDisposition.Rejected, Message: SharedProviderDeletionMessages.For(exception.ReferenceKinds));
        } catch (ProviderHealthDiagnosticException) {
            throw;
        } catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) {
            throw;
        } catch (Exception) {
            return new(ProviderWriteDisposition.Unconfirmed, attempt?.ProviderId,
                Message: "The provider write is unconfirmed. Verify the canonical state before another write.", Attempt: attempt);
        }
    }
}
