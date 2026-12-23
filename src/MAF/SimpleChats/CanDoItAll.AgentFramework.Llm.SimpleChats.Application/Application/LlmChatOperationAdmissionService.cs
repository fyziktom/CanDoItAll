using System.Security.Cryptography;
using System.Text.Json;
using CanDoItAll.AgentFramework.Llm.Abstractions;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Common;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Conversations;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Definitions;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Operations;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Ports;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.SharedKernel;
using Microsoft.Extensions.Logging;

namespace CanDoItAll.AgentFramework.Llm.SimpleChats.Application;

public sealed class LlmChatOperationAdmissionService(
    ILlmChatDefinitionRepository definitionRepository,
    ILlmChatConversationRepository conversationRepository,
    ILlmChatOperationRepository operationRepository,
    ILlmChatTurnStateRepository turnStateRepository,
    ILlmChatOperationDispatchSignal dispatchSignal,
    ILlmChatUnitOfWork unitOfWork,
    ILlmChatConversationEngine conversationEngine,
    ILlmChatOperationEvidenceSink evidenceSink,
    TimeProvider timeProvider,
    LlmChatOperationEventJournal eventJournal,
    IPromptFirewall? firewall = null,
    ILlmChatPromptClaimRepository? claims = null,
    ILlmChatProviderResolver? providers = null,
    ILlmChatExecutionAuthority? authority = null,
    ILogger<LlmChatOperationAdmissionService>? logger = null)
{
    private static readonly TimeSpan PendingInspectionWindow = TimeSpan.FromMinutes(35);

    internal async Task<Result<LlmChatSendAdmission>> AdmitAsync(
        SendLlmChatTurnCommand command, CancellationToken cancellationToken) {
        LlmChatPromptClaim? claim = null;
        PromptAuthorization permission;
        try {
            permission = firewall is null
                ? new(PromptInspection.Bypassed)
                : await firewall.AuthorizeAsync(PromptChannel.SimpleChat, PrepareAsync, cancellationToken);
        } catch (AdmissionResolved resolved) {
            return resolved.Result;
        } catch (Exception failure) {
            if (claim is not null) {
                await CloseClaimAsync(claim with { Status = LlmChatPromptClaimStatus.Uncertain });
                if (failure is not UnauthorizedAccessException &&
                    !(failure is OperationCanceledException && cancellationToken.IsCancellationRequested)) {
                    logger?.LogWarning("Inspection for Simple Chat operation {OperationId} requires reconciliation after {FailureType}.",
                        claim.OperationId.Value, failure.GetType().Name);
                    return ReconciliationRequired();
                }
            }
            throw;
        }
        if (!permission.Inspection.Allowed) {
            if (claim is not null) {
                await CloseClaimAsync(claim with {
                    Status = LlmChatPromptClaimStatus.Denied,
                    PolicyRevision = permission.Revision, InspectionId = permission.InspectionId,
                    Verdict = permission.Inspection.Verdict
                });
            }
            return Denied(permission.Inspection);
        }
        if (claim is null && permission.Inspection.Verdict != PromptVerdict.Bypassed) {
            return Result<LlmChatSendAdmission>.Failure(LlmChatErrors.StorageCorrupted());
        }
        var approved = claim is null ? null : claim with {
            PolicyRevision = permission.Revision, InspectionId = permission.InspectionId,
            Verdict = permission.Inspection.Verdict
        };
        var created = false;
        try {
            var result = await unitOfWork.ExecuteAsync(PublishAsync, cancellationToken);
            created = result.IsSuccess && result.Value!.Created;
            return result;
        } catch (LlmChatCommittedException<Result<LlmChatSendAdmission>> committed) {
            created = committed.Accepted.IsSuccess && committed.Accepted.Value!.Created;
            throw;
        } finally {
            if (!created && approved is not null) {
                await CloseClaimAsync(approved with { Status = LlmChatPromptClaimStatus.NotAdmitted });
            }
        }

        async ValueTask RequirePolicyAsync(CancellationToken token) {
            try {
                await permission.RequireCurrentAsync(token);
            } catch (Exception error) when (error is not OperationCanceledException) {
                throw new LlmChatConversationEngineException(LlmChatErrorCodes.AuthorizationChanged,
                    "The admission policy could not be confirmed.");
            }
        }

        async Task<Result<LlmChatSendAdmission>> PublishAsync(CancellationToken token) {
            var state = await ReadAdmissionAsync(command, token);
            if (state.IsFailure) {
                return Result<LlmChatSendAdmission>.Failure(state.Errors);
            }
            var input = state.Value!;
            if (input.Existing is not null) {
                return Result<LlmChatSendAdmission>.Success(new(input.Existing, false));
            }
            await RequireAuthorityAsync(input, claim is not null || permission.OutputMode != PromptOutputMode.None, token);
            if (approved is null && claims is not null && await claims.TryGetAsync(command.OperationId, token) is { } prior) {
                return ExistingClaim(prior, input.Operation);
            }
            await RequirePolicyAsync(token);
            if (claim is not null && (claim.RequestFingerprint != input.Operation.RequestFingerprint ||
                claim.AuthorityFingerprint != AuthorityFingerprint(input.Operation))) {
                return Result<LlmChatSendAdmission>.Failure(LlmChatErrors.OperationIdConflict());
            }
            var proposed = input.Operation with {
                PromptPolicyRevision = firewall is null ? null : permission.Revision,
                PromptInspectionId = permission.InspectionId
            };
            var operationAdmission = await operationRepository.AdmitAsync(proposed, token);
            if (!operationAdmission.Created) {
                return Replay(operationAdmission.Operation, proposed);
            }
            if (approved is not null &&
                !await Claims.CompleteAsync(approved with { Status = LlmChatPromptClaimStatus.Admitted }, token)) {
                throw new LlmChatConversationEngineException(LlmChatErrorCodes.OperationIdConflict,
                    "The prompt claim changed during admission.");
            }
            await eventJournal.AppendStateChangedAsync(operationAdmission.Operation, cancellationToken: token);
            await conversationEngine.AdmitTurnAsync(input.Conversation.Id, command.OperationId, input.Definition,
                input.Revision, command.Message, command.ExpectedTranscriptRevision, token);
            var admitted = await evidenceSink.MarkTurnAdmittedAsync(operationAdmission.Operation.Id, timeProvider.GetUtcNow(), token);
            await RequirePolicyAsync(token);
            return Result<LlmChatSendAdmission>.Success(new(admitted, true));
        }

        async ValueTask<PromptInput> PrepareAsync(CancellationToken token) {
            var prepared = await unitOfWork.ExecuteAsync(async ct => {
                var read = await ReadAdmissionAsync(command, ct);
                if (read.IsFailure) {
                    throw new AdmissionResolved(Result<LlmChatSendAdmission>.Failure(read.Errors));
                }
                var state = read.Value!;
                if (state.Existing is not null) {
                    throw new AdmissionResolved(Replay(state.Existing, state.Operation));
                }
                await RequireAuthorityAsync(state, true, ct);
                var revision = state.Revision;
                var resolver = providers ?? throw new InvalidOperationException("Missing Simple Chat provider resolver.");
                var route = revision.Decision is { } decision
                    ? await resolver.ResolveDecisionAsync(new(revision.ProviderProfileId, revision.Model, decision.Protocol), ct)
                    : await resolver.ResolveAsync(revision.ProviderProfileId, revision.Model, revision.Settings.ThinkingEffort, ct);
                if (route.IsFailure || route.Value!.ProviderKind != revision.ProviderKind) {
                    throw new AdmissionResolved(route.IsFailure
                        ? Result<LlmChatSendAdmission>.Failure(route.Errors)
                        : Result<LlmChatSendAdmission>.Failure(LlmChatErrors.OperationFailure(LlmChatErrorCodes.ProviderUnavailable)));
                }
                var proposed = new LlmChatPromptClaim(command.OperationId, command.ConversationId, Guid.NewGuid(),
                    command.ExpectedTranscriptRevision, state.Operation.RequestFingerprint, AuthorityFingerprint(state.Operation),
                    timeProvider.GetUtcNow(), LlmChatPromptClaimStatus.Inspecting);
                var acquired = await Claims.ClaimAsync(proposed, ct);
                if (acquired.ClaimId != proposed.ClaimId) {
                    throw new AdmissionResolved(ExistingClaim(acquired, state.Operation));
                }
                return (state, acquired);
            }, token);
            claim = prepared.acquired;
            return new(PromptChannel.SimpleChat, command.Message) {
                OperationId = command.OperationId.Value,
                Credential = prepared.state.Operation.HistoryCaller.ToPromptCredential(),
                RevalidateAsync = ct => RequireAuthorityAsync(prepared.state, true, ct)
            };
        }
    }

    private ILlmChatPromptClaimRepository Claims =>
        claims ?? throw new InvalidOperationException("Missing durable Simple Chat prompt admission store.");

    private async Task CloseClaimAsync(LlmChatPromptClaim claim) {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10), timeProvider);
        if (!await unitOfWork.ExecuteAsync(async ct => {
            if (await Claims.CompleteAsync(claim, ct)) {
                return true;
            }
            var stored = await Claims.TryGetAsync(claim.OperationId, ct);
            return stored?.ClaimId == claim.ClaimId && stored.Status == LlmChatPromptClaimStatus.Admitted;
        }, timeout.Token)) {
            throw new InvalidOperationException("The Simple Chat prompt claim no longer belongs to this admission.");
        }
    }

    private async ValueTask RequireAuthorityAsync(Admission state, bool protectedTransfer, CancellationToken token) {
        await LlmChatWriteAdmission.RequireTargetAsync(state.Conversation.Id.Value, token, LlmChatWriteResource.ConversationOperation);
        if (authority is not null) {
            await authority.RequireAsync(state.Operation, state.Conversation.DefinitionId, protectedTransfer, token);
        }
    }

    private static string AuthorityFingerprint(LlmChatOperation operation) {
        var caller = operation.HistoryCaller;
        return Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new {
            Kind = caller?.Kind, Credential = caller?.CredentialId, Issuer = caller?.Issuer, Subject = caller?.Subject
        })));
    }

    private Result<LlmChatSendAdmission> ExistingClaim(LlmChatPromptClaim prior, LlmChatOperation proposed) {
        if (prior.AuthorityFingerprint != AuthorityFingerprint(proposed) || prior.ConversationId != proposed.ConversationId) {
            return Result<LlmChatSendAdmission>.Failure(LlmChatErrors.ConversationNotFound());
        }
        if (prior.RequestFingerprint != proposed.RequestFingerprint) {
            return Result<LlmChatSendAdmission>.Failure(LlmChatErrors.OperationIdConflict());
        }
        if (prior.Status == LlmChatPromptClaimStatus.Denied && prior.Verdict is { } verdict) {
            return Denied(new(false, verdict));
        }
        if (prior.Status == LlmChatPromptClaimStatus.NotAdmitted) {
            return Result<LlmChatSendAdmission>.Failure(LlmChatErrors.OperationFailure(LlmChatErrorCodes.AuthorizationChanged));
        }
        if (prior.Status == LlmChatPromptClaimStatus.Inspecting &&
            timeProvider.GetUtcNow() - prior.CreatedAtUtc < PendingInspectionWindow) {
            return Result<LlmChatSendAdmission>.Failure(Error.Failure(
                "Prompt inspection is pending. Check again with the same operation identifier and message.",
                LlmChatErrorCodes.PromptAdmissionPending));
        }
        return prior.Status is LlmChatPromptClaimStatus.Inspecting or LlmChatPromptClaimStatus.Uncertain
            ? ReconciliationRequired()
            : Result<LlmChatSendAdmission>.Failure(LlmChatErrors.StorageCorrupted());
    }

    private static Result<LlmChatSendAdmission> ReconciliationRequired() =>
        Result<LlmChatSendAdmission>.Failure(Error.Failure(
            "The prompt inspection outcome is unknown. Reconcile the original operation before starting another.",
            LlmChatErrorCodes.PromptReconciliationRequired));

    private static Result<LlmChatSendAdmission> Denied(PromptInspection result) =>
        Result<LlmChatSendAdmission>.Failure(Error.Validation(result.Message, result.Code));

    private static Result<LlmChatSendAdmission> Replay(LlmChatOperation existing, LlmChatOperation proposed) {
        if (existing.ConversationId != proposed.ConversationId ||
            AuthorityFingerprint(existing) != AuthorityFingerprint(proposed)) {
            return Result<LlmChatSendAdmission>.Failure(LlmChatErrors.ConversationNotFound());
        }
        return existing.RequestFingerprint == proposed.RequestFingerprint && existing.AttributionScope == proposed.AttributionScope &&
            existing.Kind == LlmChatOperationKind.SendTurn
            ? Result<LlmChatSendAdmission>.Success(new(existing, false))
            : Result<LlmChatSendAdmission>.Failure(LlmChatErrors.OperationIdConflict());
    }

    private async Task<Result<Admission>> ReadAdmissionAsync(SendLlmChatTurnCommand command, CancellationToken token) {
        await LlmChatWriteAdmission.RequireTargetAsync(command.ConversationId.Value, token, LlmChatWriteResource.ConversationOperation);
        var turnState = await turnStateRepository.LockAsync(command.ConversationId, token);
        if (!turnState.Exists) {
            return Result<Admission>.Failure(LlmChatErrors.ConversationNotFound());
        }
        var caller = command.HistoryCaller;
        if (turnState.OwnerAccountId is { } account) {
            if (authority is null || command.CanStartNewTurn is not null) {
                return Result<Admission>.Failure(LlmChatErrors.ConversationNotFound());
            }
            caller = await authority.ResolveOwnerAsync(command.ConversationId, account, token);
        }
        var conversation = await conversationRepository.TryGetAsync(command.ConversationId, token);
        if (conversation is null) {
            return Result<Admission>.Failure(LlmChatErrors.StorageCorrupted());
        }
        var definition = await definitionRepository.TryGetAsync(conversation.DefinitionId, token);
        var revision = await definitionRepository.TryGetRevisionAsync(conversation.DefinitionId, conversation.DefinitionRevision, token);
        if (definition is null || revision is null) {
            return Result<Admission>.Failure(LlmChatErrors.StorageCorrupted());
        }
        var fingerprint = LlmChatFingerprints.CreateRequest(command.ConversationId, command.ExpectedTranscriptRevision,
            command.Message, revision.SettingsFingerprint, command.AttributionScope);
        var proposed = new LlmChatOperation(command.OperationId, command.ConversationId, LlmChatOperationKind.SendTurn,
            fingerprint, command.ExpectedTranscriptRevision, LlmChatOperationStatus.Pending, timeProvider.GetUtcNow(),
            0, command.AttributionScope) { HistoryCaller = caller, RequiresPublication = command.CanStartNewTurn is not null };
        var existing = await operationRepository.TryGetForUpdateAsync(command.OperationId, token);
        if (existing is not null) {
            if (authority is not null) {
                try {
                    await authority.RequireReplayAsync(proposed, conversation.DefinitionId, token);
                } catch (UnauthorizedAccessException) {
                    return Result<Admission>.Failure(LlmChatErrors.ConversationNotFound());
                }
            }
            var replay = Replay(existing, proposed);
            return replay.IsFailure ? Result<Admission>.Failure(replay.Errors)
                : Result<Admission>.Success(new(conversation, definition, revision, proposed, existing));
        }
        if (command.CanStartNewTurn is { } canStart && !await canStart(conversation.DefinitionId, token)) {
            return Result<Admission>.Failure(LlmChatErrors.ConversationNotFound());
        }
        if (!dispatchSignal.HasAvailableExecutor) {
            return Result<Admission>.Failure(LlmChatErrors.DispatcherUnavailable());
        }
        if (conversation.Status == LlmChatConversationStatus.Archived) {
            return Result<Admission>.Failure(LlmChatErrors.ConversationArchived());
        }
        if (definition.Status != LlmChatDefinitionStatus.Active) {
            return Result<Admission>.Failure(LlmChatErrors.DefinitionNotActive());
        }
        if (turnState.HasActiveTurn || turnState.HasNonterminalOperation) {
            return Result<Admission>.Failure(LlmChatErrors.ActiveTurnConflict());
        }
        if (turnState.TranscriptRevision is { } current && current != command.ExpectedTranscriptRevision) {
            return Result<Admission>.Failure(LlmChatErrors.OperationFailure(LlmChatErrorCodes.TranscriptRevisionConflict));
        }
        return Result<Admission>.Success(new(conversation, definition, revision, proposed, null));
    }

    private sealed record Admission(LlmChatConversation Conversation, LlmChatDefinition Definition,
        LlmChatDefinitionRevision Revision, LlmChatOperation Operation, LlmChatOperation? Existing);

    private sealed class AdmissionResolved(Result<LlmChatSendAdmission> result) : Exception {
        public Result<LlmChatSendAdmission> Result { get; } = result;
    }
}

internal sealed record LlmChatSendAdmission(
    LlmChatOperation Operation,
    bool Created);
