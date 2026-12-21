using CanDoItAll.AgentFramework.Models;

namespace CanDoItAll.AgentFramework.Providers;

public interface IProviderRemoteBatchDriver : IAgentProviderDriver {
    Task<ProviderRemoteBatchReply> ExecuteBatchAsync(ProviderRemoteBatchRequest request, CancellationToken token);
}

public enum ProviderRemoteBatchAction { Upload, Submit, Poll, Cancel, ReadFile, DeleteFile }
public enum ProviderRemoteBatchFailure { InvalidRequest, MissingCredential, BindingChanged, InvalidResponse, Rejected, Uncertain, Unavailable }

public sealed class ProviderRemoteBatchException(ProviderRemoteBatchFailure kind)
    : Exception($"Batch provider failure ({kind}).") {
    public ProviderRemoteBatchFailure Kind { get; } = kind;
}

public sealed record ProviderRemoteBatchInput(Guid Id, string Text, string? Instruction);
public sealed record ProviderRemoteBatchRequest(ProviderProfile Provider, string Model, Guid OperationId,
    int MaxOutputTokens, ProviderRemoteBatchAction Action, string? InputFileId = null, string? Binding = null,
    string? BatchId = null, string? FileId = null, IReadOnlyList<ProviderRemoteBatchInput>? Items = null);

public sealed record ProviderRemoteBatchReply(byte[] Content, string? InputFileId = null, string? Binding = null);
