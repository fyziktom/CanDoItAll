using CanDoItAll.AgentFramework.Llm.SimpleChats.Common;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Operations;
using CanDoItAll.AgentFramework.ProviderHistory;
using CanDoItAll.SharedKernel;

namespace CanDoItAll.AgentFramework.Llm.SimpleChats.Ports;

public enum LlmChatPromptClaimStatus { Inspecting, Denied, Admitted, Uncertain, NotAdmitted }

public sealed record LlmChatPromptClaim(
    LlmChatOperationId OperationId, LlmChatConversationId ConversationId, Guid ClaimId,
    long ExpectedTranscriptRevision, LlmChatRequestFingerprint RequestFingerprint,
    string AuthorityFingerprint, DateTimeOffset CreatedAtUtc, LlmChatPromptClaimStatus Status,
    int? PolicyRevision = null, Guid? InspectionId = null, PromptVerdict? Verdict = null);

public interface ILlmChatPromptClaimRepository {
    Task<LlmChatPromptClaim?> TryGetAsync(LlmChatOperationId operationId, CancellationToken token);
    Task<LlmChatPromptClaim> ClaimAsync(LlmChatPromptClaim claim, CancellationToken token);
    Task<bool> CompleteAsync(LlmChatPromptClaim claim, CancellationToken token);
}

public interface ILlmChatExecutionAuthority {
    ValueTask<HistoryCaller> ResolveOwnerAsync(LlmChatConversationId conversation, Guid ownerAccountId, CancellationToken token);
    ValueTask RequireAsync(LlmChatOperation operation, LlmChatDefinitionId definition, bool protectedTransfer,
        CancellationToken token);
    ValueTask RequireReplayAsync(LlmChatOperation operation, LlmChatDefinitionId definition, CancellationToken token) =>
        RequireAsync(operation, definition, true, token);
}
