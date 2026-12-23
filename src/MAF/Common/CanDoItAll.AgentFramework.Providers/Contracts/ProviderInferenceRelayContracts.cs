using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.ProviderHistory;

namespace CanDoItAll.AgentFramework.Providers;

public enum ProviderInferenceRelayOperation
{
    ChatCompletions,
    Responses,
    ImageGenerations
}

public sealed class ProviderInferenceRelayCredential
{
    private readonly string value;

    public ProviderInferenceRelayCredential(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Any(char.IsControl))
        {
            throw new ArgumentException("The provider inference relay credential is invalid.", nameof(value));
        }

        this.value = value;
    }

    public TResult UseValue<TResult>(Func<string, TResult> action)
    {
        ArgumentNullException.ThrowIfNull(action);
        return action(value);
    }

    public override string ToString()
        => "[REDACTED]";
}

public sealed class ProviderInferenceRelayRequest
{
    private readonly byte[] payloadUtf8;

    public ProviderInferenceRelayRequest(
        ProviderProfile provider,
        string model,
        ProviderInferenceRelayOperation operation,
        ReadOnlySpan<byte> payloadUtf8,
        bool stream,
        ProviderInferenceRelayCredential? credential)
    {
        ArgumentNullException.ThrowIfNull(provider);
        if (!provider.IsEnabled)
        {
            throw new ArgumentException("The provider inference relay profile is disabled.", nameof(provider));
        }

        if (string.IsNullOrWhiteSpace(model) || model != model.Trim() || model.Any(char.IsControl))
        {
            throw new ArgumentException("The provider inference relay model is invalid.", nameof(model));
        }

        if (!Enum.IsDefined(operation))
        {
            throw new ArgumentOutOfRangeException(nameof(operation));
        }

        if (payloadUtf8.IsEmpty)
        {
            throw new ArgumentException("The provider inference relay payload is empty.", nameof(payloadUtf8));
        }

        Provider = provider;
        Model = model;
        Operation = operation;
        this.payloadUtf8 = payloadUtf8.ToArray();
        Stream = stream;
        Credential = credential;
    }

    public ProviderProfile Provider { get; }

    public string Model { get; }

    public ProviderInferenceRelayOperation Operation { get; }

    public ReadOnlyMemory<byte> PayloadUtf8 => payloadUtf8;

    public bool Stream { get; }

    public ProviderInferenceRelayCredential? Credential { get; }

    [System.Text.Json.Serialization.JsonIgnore]
    public Func<CancellationToken, ValueTask<bool>>? IsTargetCurrentAsync { get; init; }
}

public sealed class ProviderInferenceRelayTransportResponse : IDisposable, IAsyncDisposable {
    private readonly IDisposable transportLifetime;
    private readonly Lock gate = new();
    private IAsyncDisposable? dispatchLease;
    private TaskCompletionSource? closing;
    private CancellationToken shutdown;

    public ProviderInferenceRelayTransportResponse(HttpResponseMessage response, IDisposable transportLifetime) {
        Response = response ?? throw new ArgumentNullException(nameof(response));
        this.transportLifetime = transportLifetime ?? throw new ArgumentNullException(nameof(transportLifetime));
    }

    public HttpResponseMessage Response { get; }
    public ProviderAttemptId? AttemptId { get; private set; }
    public ProviderTransferId? TransferId { get; private set; }
    public CancellationToken DispatchCancellation { get; private set; }
    public bool IsRuntimeStopping => shutdown.IsCancellationRequested;

    internal void BindDispatch(IAsyncDisposable lease, CancellationToken token, CancellationToken runtimeShutdown,
        ProviderAttemptId attemptId, ProviderTransferId transferId) {
        lock (gate) {
            ObjectDisposedException.ThrowIf(closing is not null, this);
            if (dispatchLease is not null) {
                throw new InvalidOperationException("A relay response already belongs to a dispatch.");
            }
            dispatchLease = lease;
            DispatchCancellation = token;
            shutdown = runtimeShutdown;
            AttemptId = attemptId;
            TransferId = transferId;
        }
    }

    public void Dispose() {
        var cleanup = DisposeAsync().AsTask();
        if (cleanup.IsFaulted) {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(cleanup.Exception!.InnerException!);
        }
        if (!cleanup.IsCompletedSuccessfully) {
            _ = ObserveDeferredReleaseAsync(cleanup);
        }
    }

    public ValueTask DisposeAsync() {
        TaskCompletionSource completion;
        lock (gate) {
            if (closing is not null) {
                return new(closing.Task);
            }
            completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
            closing = completion;
        }
        _ = ReleaseAsync(completion);
        return new(completion.Task);
    }

    private async Task ReleaseAsync(TaskCompletionSource completion) {
        try {
            try {
                using (transportLifetime) {
                    Response.Dispose();
                }
            } finally {
                if (dispatchLease is not null) {
                    await dispatchLease.DisposeAsync().ConfigureAwait(false);
                }
            }
            completion.SetResult();
        } catch (Exception exception) {
            completion.SetException(exception);
        }
    }

    private async Task ObserveDeferredReleaseAsync(Task cleanup) {
        try {
            await cleanup.ConfigureAwait(false);
        } catch (Exception exception) {
            System.Diagnostics.Trace.TraceError("Relay cleanup failed. AttemptId={0} FailureType={1}.",
                AttemptId?.Value, exception.GetType().Name);
        }
    }
}

public interface IProviderInferenceRelayTransport
{
    Task<ProviderInferenceRelayTransportResponse> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken = default);
}

public interface IProviderInferenceRelayRuntime
{
    Task<ProviderInferenceRelayTransportResponse> SendAsync(
        ProviderInferenceRelayRequest request,
        CancellationToken cancellationToken = default);
}
