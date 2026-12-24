using System.Text.Json.Serialization;

namespace CanDoItAll.AgentFramework.Llm.Abstractions;

public sealed record RemoteBatchContext(Guid OperationId, Guid ProviderId, string Model, bool AllowExternal,
    [property: JsonIgnore] Func<CancellationToken, ValueTask> RevalidateAsync) {
    public int MaxOutputTokens { get; init; } = 1024;
}

public sealed record RemoteBatchInput(Guid Id, string Text, string? Instruction = null);
public sealed record RemoteBatchUpload(string InputFileId, string Binding);
public sealed record RemoteBatchJob(string BatchId, RemoteBatchUpload Upload);

public enum RemoteBatchState { Validating, InProgress, Finalizing, Cancelling, Completed, Failed, Cancelled, Expired }

public sealed record RemoteBatchStatus(RemoteBatchJob Job, RemoteBatchState State, int Completed, int Failed,
    string? OutputFileId, string? ErrorFileId) {
    [JsonIgnore] public bool IsTerminal => State is RemoteBatchState.Completed or RemoteBatchState.Failed
        or RemoteBatchState.Cancelled or RemoteBatchState.Expired;
}

public enum RemoteBatchError { Failed, Missing, Expired, Cancelled, Refused, Truncated, InvalidResponse }

public sealed record RemoteBatchOutput(Guid Id, string? Text, LlmUsage? Usage, decimal? CostUsd,
    RemoteBatchError? Error, string? RequestId);

public enum RemoteBatchFailure { InvalidRequest, Unsupported, CredentialUnavailable, BindingChanged, InvalidResponse, Rejected, Uncertain, Unavailable, CancelledBeforeSend }

public sealed class RemoteBatchException(RemoteBatchFailure kind) : Exception($"Remote batch operation failed ({kind}).") {
    public RemoteBatchFailure Kind { get; } = kind;
}

public interface IRemoteChatBatchPort {
    Task<RemoteBatchUpload> UploadAsync(RemoteBatchContext context, IReadOnlyList<RemoteBatchInput> inputs, CancellationToken token);
    Task<RemoteBatchStatus> SubmitAsync(RemoteBatchContext context, RemoteBatchUpload upload, CancellationToken token);
    Task<RemoteBatchStatus> PollAsync(RemoteBatchContext context, RemoteBatchJob job, CancellationToken token);
    Task<RemoteBatchStatus> CancelAsync(RemoteBatchContext context, RemoteBatchJob job, CancellationToken token);
    Task<IReadOnlyList<RemoteBatchOutput>> ResultsAsync(RemoteBatchContext context, RemoteBatchStatus status,
        IReadOnlyList<Guid> expectedIds, CancellationToken token);
    Task CleanupAsync(RemoteBatchContext context, RemoteBatchStatus status, CancellationToken token);
    Task DiscardAsync(RemoteBatchContext context, RemoteBatchUpload upload, CancellationToken token);
}
