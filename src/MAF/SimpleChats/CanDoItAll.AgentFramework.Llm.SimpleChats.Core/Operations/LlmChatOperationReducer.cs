using CanDoItAll.AgentFramework.Llm.SimpleChats.Common;

namespace CanDoItAll.AgentFramework.Llm.SimpleChats.Operations;

public enum LlmChatOperationDecisionKind
{
    NoChange,
    CommitSucceeded,
    MarkSucceeded,
    CompensateAndFail,
    CompensateAndCancel,
    MarkFailed,
    MarkCancelled,
    RequireRecovery
}

public sealed record LlmChatOperationDurableEvidence(
    LlmChatOperation Operation,
    bool HasExactActiveTurn,
    bool HasAssistant,
    DateTimeOffset? AssistantCreatedAtUtc,
    LlmChatInvocationOutcome? LastInvocationOutcome,
    string LastInvocationFailureCode,
    bool HasPendingAssistantResult = false);

public sealed record LlmChatOperationDecision(
    LlmChatOperationDecisionKind Kind,
    string FailureCode = "");

public static class LlmChatOperationReducer
{
    public static LlmChatOperationDecision Reduce(LlmChatOperationDurableEvidence evidence,
        LlmChatExecutionLeaseIdentity? refusedFirstDispatch = null,
        LlmChatExecutionLeaseIdentity? withheld = null)
    {
        ArgumentNullException.ThrowIfNull(evidence);
        var operation = evidence.Operation;
        if (operation.IsTerminal)
        {
            return new(LlmChatOperationDecisionKind.NoChange);
        }

        if (evidence.HasAssistant)
        {
            if (evidence.HasExactActiveTurn || CancellationPrecedesAssistant(evidence))
            {
                return Recovery();
            }

            return new(LlmChatOperationDecisionKind.MarkSucceeded);
        }

        var refused = refusedFirstDispatch is { } lease && lease.OperationId == operation.Id &&
            lease.OwnerId == operation.ExecutionOwnerId && lease.Epoch == operation.ExecutionEpoch &&
            evidence.LastInvocationOutcome is null && !evidence.HasPendingAssistantResult &&
            operation.ProviderDispatchReturnedAtUtc is null;
        var possiblySent = operation.ProviderDispatchStartedAtUtc is not null && !refused;
        if (evidence.HasExactActiveTurn)
        {
            if (operation.CancellationGeneration > 0)
            {
                return evidence.LastInvocationOutcome is not null ||
                       !possiblySent
                    ? new(LlmChatOperationDecisionKind.CompensateAndCancel, LlmChatErrorCodes.Cancelled)
                    : Recovery();
            }

            return evidence.LastInvocationOutcome switch
            {
                LlmChatInvocationOutcome.Succeeded when evidence.HasPendingAssistantResult =>
                    new(LlmChatOperationDecisionKind.CommitSucceeded),
                LlmChatInvocationOutcome.Succeeded when withheld is { } owner && owner.OperationId == operation.Id &&
                    owner.OwnerId == operation.ExecutionOwnerId && owner.Epoch == operation.ExecutionEpoch =>
                    new(LlmChatOperationDecisionKind.CompensateAndFail, LlmChatErrorCodes.OutputWithheld),
                LlmChatInvocationOutcome.Succeeded => Recovery(),
                LlmChatInvocationOutcome.Failed => new(
                    LlmChatOperationDecisionKind.CompensateAndFail,
                    NormalizeFailureCode(evidence.LastInvocationFailureCode)),
                LlmChatInvocationOutcome.Cancelled => new(
                    LlmChatOperationDecisionKind.CompensateAndCancel,
                    LlmChatErrorCodes.Cancelled),
                _ when possiblySent => Recovery(),
                _ => new(
                    LlmChatOperationDecisionKind.CompensateAndFail,
                    LlmChatErrorCodes.ProviderUnavailable)
            };
        }

        if (operation.CancellationGeneration > 0 &&
            (!possiblySent ||
             evidence.LastInvocationOutcome == LlmChatInvocationOutcome.Cancelled))
        {
            return new(LlmChatOperationDecisionKind.MarkCancelled, LlmChatErrorCodes.Cancelled);
        }

        return evidence.LastInvocationOutcome switch
        {
            LlmChatInvocationOutcome.Failed => new(
                LlmChatOperationDecisionKind.MarkFailed,
                NormalizeFailureCode(evidence.LastInvocationFailureCode)),
            LlmChatInvocationOutcome.Cancelled => new(
                LlmChatOperationDecisionKind.MarkCancelled,
                LlmChatErrorCodes.Cancelled),
            LlmChatInvocationOutcome.Succeeded => Recovery(),
            _ when possiblySent => Recovery(),
            _ => new(LlmChatOperationDecisionKind.MarkFailed, LlmChatErrorCodes.ProviderUnavailable)
        };
    }

    private static bool CancellationPrecedesAssistant(LlmChatOperationDurableEvidence evidence)
        => evidence.Operation.CancellationGeneration > 0 &&
           evidence.Operation.CancellationRequestedAtUtc is { } requestedAtUtc &&
           evidence.AssistantCreatedAtUtc is { } assistantCreatedAtUtc &&
           requestedAtUtc <= assistantCreatedAtUtc;

    private static LlmChatOperationDecision Recovery()
        => new(LlmChatOperationDecisionKind.RequireRecovery, LlmChatErrorCodes.OperationRecoveryRequired);

    private static string NormalizeFailureCode(string failureCode)
        => string.IsNullOrWhiteSpace(failureCode)
            ? LlmChatErrorCodes.ProviderUnavailable
            : failureCode.Trim();
}
