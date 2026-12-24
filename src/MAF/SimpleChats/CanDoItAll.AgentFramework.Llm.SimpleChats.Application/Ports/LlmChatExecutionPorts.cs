using CanDoItAll.AgentFramework.Llm.Abstractions;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Common;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Definitions;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Operations;
using CanDoItAll.SharedKernel;

namespace CanDoItAll.AgentFramework.Llm.SimpleChats.Ports;

public sealed record LlmChatConversationEngineState(
    LlmChatConversationId ConversationId,
    long TranscriptRevision,
    LlmChatOperationId? ActiveOperationId,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc)
{
    public bool HasActiveTurn => ActiveOperationId.HasValue;
}

public sealed record LlmChatTranscriptEntry(
    Guid EntryId,
    Guid TurnId,
    LlmMessageRole Role,
    string Text,
    DateTimeOffset CreatedAtUtc,
    string Model,
    LlmUsage? Usage);

public sealed record LlmChatTranscriptPage(
    LlmChatConversationEngineState State,
    IReadOnlyList<LlmChatTranscriptEntry> Entries,
    LlmChatTranscriptCursor? NextCursor);

public sealed record LlmChatConversationEngineTurnResult(
    LlmChatConversationEngineState State,
    LlmChatOperationId OperationId,
    Guid AssistantEntryId,
    string AssistantText,
    string Model,
    LlmUsage Usage);

public sealed record LlmChatAssistantTurnEvidence(
    Guid EntryId,
    string Text,
    string Model,
    LlmUsage Usage,
    DateTimeOffset CreatedAtUtc);

public sealed record LlmChatConversationTurnEvidence(
    LlmChatConversationEngineState State,
    LlmChatOperationId OperationId,
    bool HasExactActiveTurn,
    LlmChatAssistantTurnEvidence? Assistant);

public interface ILlmChatConversationEngine
{
    Task<LlmChatConversationEngineState> CreateAsync(
        LlmChatConversationId conversationId,
        LlmChatDefinitionRevision definitionRevision,
        string title,
        CancellationToken cancellationToken = default);

    Task<LlmChatConversationEngineState?> TryGetAsync(
        LlmChatConversationId conversationId,
        CancellationToken cancellationToken = default);

    Task<LlmChatTranscriptPage?> TryGetTranscriptPageAsync(
        LlmChatConversationId conversationId,
        int take,
        LlmChatTranscriptCursor? cursor,
        CancellationToken cancellationToken = default);

    Task<LlmChatConversationEngineState> RenameAsync(
        LlmChatConversationId conversationId,
        string title,
        long expectedTranscriptRevision,
        CancellationToken cancellationToken = default);

    Task<LlmConversationTurnAdmission> AdmitTurnAsync(
        LlmChatConversationId conversationId,
        LlmChatOperationId operationId,
        LlmChatDefinition definition,
        LlmChatDefinitionRevision definitionRevision,
        string userText,
        long expectedTranscriptRevision,
        CancellationToken cancellationToken = default);

    Task<LlmConversationTurnAdmission> ResumeAdmittedTurnAsync(
        LlmChatConversationId conversationId,
        LlmChatOperationId operationId,
        LlmChatDefinition definition,
        LlmChatDefinitionRevision definitionRevision,
        CancellationToken cancellationToken = default);

    IAsyncEnumerable<LlmStreamingUpdate> StreamTurnAsync(
        LlmConversationTurnAdmission admission,
        CancellationToken cancellationToken = default);

    IAsyncEnumerable<LlmStreamingUpdate> StreamDecisionTurnAsync(LlmConversationTurnAdmission admission,
        LlmChatDefinitionRevision revision, CancellationToken cancellationToken = default)
        => throw new LlmChatConversationEngineException(LlmChatErrorCodes.ModelNotSupported, "Decision execution is unavailable.");

    Task<LlmChatConversationEngineTurnResult> CompleteTurnAsync(
        LlmConversationTurnAdmission admission,
        LlmInvocationResult invocationResult,
        CancellationToken cancellationToken = default);

    Task<LlmChatConversationEngineState> CompensateTurnAsync(
        LlmChatConversationId conversationId,
        LlmChatOperationId operationId,
        CancellationToken cancellationToken = default);

    Task<LlmChatConversationTurnEvidence?> InspectTurnAsync(
        LlmChatConversationId conversationId,
        LlmChatOperationId operationId,
        CancellationToken cancellationToken = default);

    Task<LlmChatConversationEngineState> AbandonActiveTurnAsync(
        LlmChatConversationId conversationId,
        LlmChatOperationId operationId,
        CancellationToken cancellationToken = default);
}

public interface ILlmChatRuntimeLeaseFactory
{
    ValueTask<ILlmChatRuntimeLease> AcquireAsync(CancellationToken cancellationToken = default);
}

public interface ILlmChatRuntimeLease : IAsyncDisposable
{
    LlmChatRuntimeIdentity Identity { get; }

    CancellationToken CancellationToken { get; }

    Result EnsureCurrent();
}

public sealed class LlmChatRuntimeProfileChangedException() :
    OperationCanceledException("The active database profile changed during LLM Chat execution.")
{
    public string Code { get; } = LlmChatErrorCodes.RuntimeProfileChanged;
}

public sealed class LlmChatConversationEngineException(
    string code,
    string message) : Exception(message)
{
    public string Code { get; } = code;
}

public sealed record LlmChatOperationExecutionContext(
    LlmChatOperationId OperationId,
    LlmChatRuntimeIdentity RuntimeIdentity)
{
    public LlmChatExecutionLeaseIdentity? ExecutionLease { get; init; }
    public CanDoItAll.AgentFramework.ProviderHistory.HistoryCaller? HistoryCaller { get; init; }
    public Action? FirstDispatchRefused { get; init; }
}

public sealed record LlmChatExecutionLeaseObservation(
    bool IsCurrentOwner,
    bool CancellationRequested);

public interface ILlmChatExecutionLeaseHeartbeatStore
{
    Task<LlmChatExecutionLeaseObservation> RenewAndObserveAsync(
        LlmChatExecutionLeaseIdentity lease,
        LlmChatRuntimeIdentity runtimeIdentity,
        DateTimeOffset observedAtUtc,
        DateTimeOffset leaseExpiresAtUtc,
        CancellationToken cancellationToken = default);

    Task<LlmChatExecutionLeaseObservation> ObserveAsync(
        LlmChatExecutionLeaseIdentity lease,
        LlmChatRuntimeIdentity runtimeIdentity,
        DateTimeOffset observedAtUtc,
        CancellationToken cancellationToken = default);
}

public interface ILlmChatOperationDispatchSignal
{
    bool HasAvailableExecutor { get; }

    LlmChatDispatchAvailability Availability { get; }

    IDisposable RegisterExecutor();

    IDisposable BeginProgress();

    void Signal();

    ValueTask WaitAsync(TimeSpan maximumDelay, CancellationToken cancellationToken = default);
}

public readonly record struct LlmChatDispatchAvailability(
    int RegisteredWorkers,
    int ProgressingWorkers)
{
    public bool IsRegistered => RegisteredWorkers > 0;

    public bool HasIdleWorker => RegisteredWorkers > ProgressingWorkers;

    public bool IsSaturated => IsRegistered && !HasIdleWorker;
}

public interface ILlmChatOperationScopeAccessor
{
    LlmChatOperationExecutionContext? Current { get; }

    IDisposable Push(LlmChatOperationExecutionContext context);
}

public interface ILlmChatOperationCancellationRegistration : IDisposable
{
    CancellationToken CancellationToken { get; }
}

public interface ILlmChatOperationCancellationRegistry
{
    ILlmChatOperationCancellationRegistration Register(
        LlmChatOperationId operationId,
        CancellationToken cancellationToken);

    bool RequestCancellation(LlmChatOperationId operationId);

    bool IsRegistered(LlmChatOperationId operationId);
}
