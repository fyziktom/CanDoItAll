using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.ProviderHistory;

namespace CanDoItAll.AgentFramework.Providers;

public enum ProviderRuntimeInvalidationReason
{
    ProfileSaved,
    ProviderDeleted,
    ProviderDisabled,
    SecretChanged,
    ConfigSchemaChanged,
    Manual
}

public sealed record ProviderRuntimeKey(
    Guid ProviderProfileId,
    string ConfigFingerprint);

public interface IProviderRuntimeGenerationSource {
    bool IsCurrent(Guid providerProfileId, Guid generation);
}

public sealed record ProviderRuntimeDescriptor(
    ProviderRuntimeKey Key,
    ProviderKind ProviderKind,
    string ProviderName,
    string ConnectorPluginKey,
    string BaseUrl,
    string DefaultModel,
    ProviderTransportKind Transport,
    ProviderProfilePurpose Purpose,
    bool IsEnabled,
    bool SupportsStreaming,
    bool SupportsTools,
    bool PreferFrameworkManagedChatHistory,
    bool SupportsBackgroundResponses,
    string SecretReferenceIdentity,
    int TimeoutSeconds,
    int ConfigSchemaVersion,
    string ConfigurationJson)
{
    internal Guid? Generation { get; init; }
    internal IProviderRuntimeGenerationSource? Generations { get; init; }

    internal void EnsureCurrent() {
        if (Generation is { } generation && Generations is not null && !Generations.IsCurrent(Key.ProviderProfileId, generation)) {
            throw new InvalidOperationException($"Provider profile '{Key.ProviderProfileId:D}' is no longer current.");
        }
    }

    public static ProviderRuntimeDescriptor FromProfile(
        ProviderProfile provider,
        string connectorPluginKey = "",
        string secretReferenceIdentity = "",
        int timeoutSeconds = 120,
        int configSchemaVersion = 1)
    {
        ArgumentNullException.ThrowIfNull(provider);

        var normalizedConnector = NormalizeOptional(string.IsNullOrWhiteSpace(connectorPluginKey)
            ? provider.ConnectorPluginKey
            : connectorPluginKey);
        var normalizedSecretReference = NormalizeOptional(secretReferenceIdentity);
        var normalizedConfiguration = NormalizeConfiguration(provider.ConfigurationJson);
        var fingerprint = CreateFingerprint(
            provider,
            normalizedConnector,
            normalizedSecretReference,
            timeoutSeconds,
            configSchemaVersion,
            normalizedConfiguration);

        return new ProviderRuntimeDescriptor(
            new ProviderRuntimeKey(provider.Id, fingerprint),
            provider.Kind,
            NormalizeOptional(provider.Name),
            normalizedConnector,
            NormalizeOptional(provider.BaseUrl),
            NormalizeOptional(provider.DefaultModel),
            provider.Transport,
            provider.Purpose,
            provider.IsEnabled,
            provider.SupportsStreaming,
            provider.SupportsTools,
            provider.PreferFrameworkManagedChatHistory,
            provider.SupportsBackgroundResponses,
            normalizedSecretReference,
            timeoutSeconds,
            configSchemaVersion,
            normalizedConfiguration);
    }

    private static string CreateFingerprint(
        ProviderProfile provider,
        string connectorPluginKey,
        string secretReferenceIdentity,
        int timeoutSeconds,
        int configSchemaVersion,
        string configurationJson)
    {
        var fingerprintSource = string.Join(
            "\n",
            provider.Id,
            provider.RuntimeGeneration,
            provider.NetworkAccessPolicy,
            provider.CredentialBinding,
            provider.FeatureConstraints,
            provider.Kind,
            NormalizeOptional(provider.Name),
            connectorPluginKey,
            NormalizeOptional(provider.BaseUrl),
            NormalizeOptional(provider.DefaultModel),
            provider.Transport,
            provider.Purpose,
            provider.IsEnabled,
            provider.SupportsStreaming,
            provider.SupportsTools,
            provider.PreferFrameworkManagedChatHistory,
            provider.SupportsBackgroundResponses,
            secretReferenceIdentity,
            timeoutSeconds,
            configSchemaVersion,
            configurationJson,
            JsonSerializer.Serialize(
                provider.ModelSelectionConstraint?.AllowedModels
                    .Order(StringComparer.Ordinal)
                    .ToArray()));
        var hashBytes = SHA256.HashData(Encoding.UTF8.GetBytes(fingerprintSource));
        return Convert.ToHexString(hashBytes);
    }

    private static string NormalizeConfiguration(string? value)
    {
        return string.IsNullOrWhiteSpace(value)
            ? "{}"
            : value.Trim();
    }

    private static string NormalizeOptional(string? value)
    {
        return string.IsNullOrWhiteSpace(value)
            ? string.Empty
            : value.Trim();
    }
}

public sealed record ProviderRuntimeDispatchRequest<TPayload>(
    ProviderDispatchQuery Query,
    TPayload Payload,
    Guid? CorrelationId = null);

public readonly record struct ProviderTransferId(Guid Value) {
    public static ProviderTransferId New() => new(Guid.NewGuid());
}

public sealed record ProviderRuntimeDispatchContext<TPayload>(
    ProviderRuntimeDescriptor Descriptor,
    ProviderDispatchQuery Query,
    TPayload Payload,
    Guid CorrelationId) {
    public ProviderAttemptId AttemptId { get; init; }
    public ProviderTransferId TransferId { get; } = ProviderTransferId.New();
    internal ProviderSharedDispatchLease? SharedLease { get; init; }
    public void ReportCompletion(ProviderChatCompleted completion) => SharedLease?.Observe(completion);
    public void ReportCompletion(ProviderChatCompletionResult completion) => SharedLease?.Observe(completion);
}

public interface IProviderRuntimeDescriptorSource
{
    Task<ProviderRuntimeDescriptor> GetRequiredAsync(
        Guid providerProfileId,
        CancellationToken cancellationToken = default);
}

public interface IProviderRuntimeDescriptorStore : IProviderRuntimeDescriptorSource
{
    ProviderRuntimeDescriptor Upsert(
        ProviderProfile provider,
        string connectorPluginKey = "",
        string secretReferenceIdentity = "",
        int? timeoutSeconds = null,
        int configSchemaVersion = 1);

    bool Remove(Guid providerProfileId);
}

public sealed class ProviderProfileRuntimeDescriptorStore(IProviderRuntimeGenerationSource? generations = null)
    : IProviderRuntimeDescriptorStore
{
    private readonly ConcurrentDictionary<Guid, ProviderRuntimeDescriptor> descriptorsByProviderId = [];

    public ProviderRuntimeDescriptor Upsert(
        ProviderProfile provider,
        string connectorPluginKey = "",
        string secretReferenceIdentity = "",
        int? timeoutSeconds = null,
        int configSchemaVersion = 1)
    {
        ArgumentNullException.ThrowIfNull(provider);

        var candidate = ProviderRuntimeDescriptor.FromProfile(
            provider,
            connectorPluginKey,
            secretReferenceIdentity,
            timeoutSeconds ?? ResolveTimeoutSeconds(provider),
            configSchemaVersion) with { Generation = provider.RuntimeGeneration, Generations = generations };
        candidate.EnsureCurrent();
        return descriptorsByProviderId.AddOrUpdate(provider.Id, candidate, (_, current) => {
            candidate.EnsureCurrent();
            return current.Key == candidate.Key ? current : candidate;
        });
    }

    public bool Remove(Guid providerProfileId)
    {
        return descriptorsByProviderId.TryRemove(providerProfileId, out _);
    }

    public Task<ProviderRuntimeDescriptor> GetRequiredAsync(
        Guid providerProfileId,
        CancellationToken cancellationToken = default)
    {
        if (descriptorsByProviderId.TryGetValue(providerProfileId, out var descriptor))
        {
            descriptor.EnsureCurrent();
            return Task.FromResult(descriptor);
        }

        throw new InvalidOperationException($"Provider runtime descriptor '{providerProfileId:D}' has not been registered.");
    }

    private static int ResolveTimeoutSeconds(ProviderProfile provider)
    {
        if (string.IsNullOrWhiteSpace(provider.ConfigurationJson))
        {
            return 120;
        }

        try
        {
            using var document = JsonDocument.Parse(provider.ConfigurationJson);
            return document.RootElement.TryGetProperty("timeoutSeconds", out var timeout) &&
                   timeout.TryGetInt32(out var seconds)
                ? Math.Clamp(seconds, 5, 3600)
                : 120;
        }
        catch (JsonException)
        {
            return 120;
        }
    }
}

public interface IProviderRuntimeHandle : IAsyncDisposable
{
    ProviderRuntimeDescriptor Descriptor { get; }

    ProviderRuntimeKey Key { get; }

    IAgentProviderFactory ProviderFactory { get; }

    bool IsDisposed { get; }

    int InFlightRequestCount { get; }

    Task WhenRetiredAndDrained { get; }

    void Retire();

    Task<TResult> DispatchAsync<TPayload, TResult>(
        ProviderRuntimeDispatchRequest<TPayload> request,
        Func<ProviderRuntimeDispatchContext<TPayload>, CancellationToken, Task<TResult>> sendAsync,
        CancellationToken cancellationToken = default);
}

public interface IProviderRuntimeHandleFactory
{
    IProviderRuntimeHandle Create(ProviderRuntimeDescriptor descriptor);
}

public interface IProviderRuntimePool : IAsyncDisposable
{
    ValueTask<IProviderRuntimeHandle> GetRequiredAsync(
        Guid providerProfileId,
        CancellationToken cancellationToken = default);

    ValueTask InvalidateAsync(
        Guid providerProfileId,
        ProviderRuntimeInvalidationReason reason,
        CancellationToken cancellationToken = default);
}

public sealed class ProviderRuntimeHandleFactory : IProviderRuntimeHandleFactory
{
    private readonly IAgentProviderFactory providerFactory;
    private readonly IProviderDispatchLaneGate dispatchLaneGate;

    public ProviderRuntimeHandleFactory(IAgentProviderFactory providerFactory)
        : this(providerFactory, new ProviderDispatchLaneGate(providerFactory))
    {
    }

    public ProviderRuntimeHandleFactory(
        IAgentProviderFactory providerFactory,
        IProviderDispatchLaneGate dispatchLaneGate)
    {
        this.providerFactory = providerFactory ?? throw new ArgumentNullException(nameof(providerFactory));
        this.dispatchLaneGate = dispatchLaneGate ?? throw new ArgumentNullException(nameof(dispatchLaneGate));
    }

    public IProviderRuntimeHandle Create(ProviderRuntimeDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);

        return new ProviderRuntimeHandle(descriptor, providerFactory, dispatchLaneGate);
    }
}

public sealed class ProviderRuntimeHandle : IProviderRuntimeHandle
{
    private readonly ConcurrentDictionary<Guid, ProviderAttemptId> pendingRequests = new();
    private readonly IProviderDispatchLaneGate dispatchLaneGate;
    private readonly CancellationTokenSource disposeCancellation = new();
    private readonly Lock lifetimeGate = new();
    private int activeLeases;
    private bool retired;
    private TaskCompletionSource? drained;
    private Task? shutdown;

    public ProviderRuntimeHandle(
        ProviderRuntimeDescriptor descriptor,
        IAgentProviderFactory providerFactory)
        : this(descriptor, providerFactory, new ProviderDispatchLaneGate(providerFactory))
    {
    }

    public ProviderRuntimeHandle(
        ProviderRuntimeDescriptor descriptor,
        IAgentProviderFactory providerFactory,
        IProviderDispatchLaneGate dispatchLaneGate)
    {
        Descriptor = descriptor ?? throw new ArgumentNullException(nameof(descriptor));
        ProviderFactory = providerFactory ?? throw new ArgumentNullException(nameof(providerFactory));
        this.dispatchLaneGate = dispatchLaneGate ?? throw new ArgumentNullException(nameof(dispatchLaneGate));
        Key = descriptor.Key;
    }

    public ProviderRuntimeDescriptor Descriptor { get; }

    public ProviderRuntimeKey Key { get; }

    public IAgentProviderFactory ProviderFactory { get; }

    public bool IsDisposed => Volatile.Read(ref retired);

    public int InFlightRequestCount => pendingRequests.Count;

    public Task WhenRetiredAndDrained {
        get {
            lock (lifetimeGate) {
                return retired && activeLeases == 0
                    ? Task.CompletedTask
                    : (drained ??= new(TaskCreationOptions.RunContinuationsAsynchronously)).Task;
            }
        }
    }

    public Task<TResult> DispatchAsync<TPayload, TResult>(
        ProviderRuntimeDispatchRequest<TPayload> request,
        Func<ProviderRuntimeDispatchContext<TPayload>, CancellationToken, Task<TResult>> sendAsync,
        CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(sendAsync);
        if (request.Query.Provider.Id != Descriptor.Key.ProviderProfileId) {
            throw new InvalidOperationException("Dispatch request provider id does not match the runtime handle descriptor.");
        }

        var correlation = request.CorrelationId is { } value && value != Guid.Empty ? value : Guid.NewGuid();
        var attempt = new KeyValuePair<Guid, ProviderAttemptId>(correlation, ProviderAttemptId.New());
        DispatchLease lease;
        lock (lifetimeGate) {
            ObjectDisposedException.ThrowIf(retired, this);
            if (!pendingRequests.TryAdd(correlation, attempt.Value)) {
                throw new InvalidOperationException($"A provider runtime request with correlation id '{correlation}' is already in flight.");
            }
            lease = new DispatchLease(this, cancellationToken);
            activeLeases++;
        }

        var completion = new TaskCompletionSource<TResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = ExecuteDispatchAsync(request, attempt, sendAsync, completion, lease);
        return completion.Task;
    }

    public void Retire() {
        lock (lifetimeGate) {
            if (retired) {
                return;
            }
            retired = true;
            CompleteRetirementIfDrained();
        }
    }

    public ValueTask DisposeAsync() {
        lock (lifetimeGate) {
            retired = true;
            if (shutdown is not null) {
                return new(shutdown);
            }
            if (activeLeases == 0) {
                CompleteRetirementIfDrained();
                return ValueTask.CompletedTask;
            }
            return new(shutdown = CancelActiveAsync());
        }
    }

    private async Task CancelActiveAsync() {
        try {
            await disposeCancellation.CancelAsync().ConfigureAwait(false);
        } finally {
            disposeCancellation.Dispose();
        }
    }

    private void ReleaseLease() {
        lock (lifetimeGate) {
            activeLeases--;
            CompleteRetirementIfDrained();
        }
    }

    private void CompleteRetirementIfDrained() {
        if (!retired || activeLeases != 0) {
            return;
        }
        if (shutdown is null) {
            disposeCancellation.Dispose();
        }
        drained?.TrySetResult();
    }

    private async Task ExecuteDispatchAsync<TPayload, TResult>(
        ProviderRuntimeDispatchRequest<TPayload> request,
        KeyValuePair<Guid, ProviderAttemptId> attempt,
        Func<ProviderRuntimeDispatchContext<TPayload>, CancellationToken, Task<TResult>> sendAsync,
        TaskCompletionSource<TResult> completion,
        DispatchLease lease) {
        var token = lease.Token;
        var bodyOwnsLease = false;
        try {
            await using var registration = token.Register(Cancel);
            token.ThrowIfCancellationRequested();
            var context = new ProviderRuntimeDispatchContext<TPayload>(Descriptor, request.Query, request.Payload, attempt.Key) {
                AttemptId = attempt.Value
            };
            lease.Lane = await dispatchLaneGate.EnterRuntimeAsync(context, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            ObjectDisposedException.ThrowIf(IsDisposed, this);
            Descriptor.EnsureCurrent();
            var shared = lease.Lane as ProviderSharedDispatchLease;
            if (shared is not null) {
                context = shared.Start(context);
            }
            var result = await sendAsync(context, token).ConfigureAwait(false);
            if (result is ProviderInferenceRelayTransportResponse body) {
                body.BindDispatch(lease, token, lease.Shutdown, context.AttemptId, context.TransferId);
                bodyOwnsLease = true;
            } else if (shared is not null) {
                shared.Observe(result);
                await shared.DisposeAsync().ConfigureAwait(false);
            }
            if (token.IsCancellationRequested) {
                Cancel();
            }
            if (pendingRequests.TryRemove(attempt)) {
                completion.SetResult(result);
            } else if (result is ProviderInferenceRelayTransportResponse abandoned) {
                await abandoned.DisposeAsync().ConfigureAwait(false);
            }
        } catch (OperationCanceledException) when (token.IsCancellationRequested) {
            Cancel();
        } catch (Exception exception) {
            if (pendingRequests.TryRemove(attempt)) {
                completion.SetException(exception is not (ProviderDispatchCapacityException or ProviderReservationRejectedException) &&
                    ProviderFailureDisclosurePolicy.RequiresSanitization(request.Query.Provider)
                    ? ProviderFailureDisclosurePolicy.CreateBoundaryException(
                        request.Query.Provider, ProviderFailureOperation.RuntimeRequest, exception)
                    : exception);
            } else {
                ReportLateFailure(attempt.Value, exception);
            }
        } finally {
            if (!bodyOwnsLease) {
                try {
                    await lease.DisposeAsync().ConfigureAwait(false);
                } catch (Exception exception) {
                    ReportLateFailure(attempt.Value, exception);
                }
            }
        }

        void Cancel() {
            if (!pendingRequests.TryRemove(attempt)) {
                return;
            }
            if (lease.TimedOut) {
                completion.SetException(new TimeoutException(
                    $"Provider '{Descriptor.ProviderName}' operation '{request.Query.Operation}' for model '{request.Query.Model}' exceeded the configured timeout of {Descriptor.TimeoutSeconds:N0} second(s)."));
            } else {
                completion.SetCanceled(token);
            }
        }
    }

    private static void ReportLateFailure(ProviderAttemptId attempt, Exception exception) =>
        System.Diagnostics.Trace.TraceError("Provider attempt {0} failed after caller completion. FailureType={1}.",
            attempt.Value, exception.GetType().Name);

    private sealed class DispatchLease : IAsyncDisposable {
        private readonly ProviderRuntimeHandle owner;
        private readonly CancellationToken caller;
        private readonly CancellationTokenSource timeout;
        private readonly CancellationTokenSource linked;

        internal DispatchLease(ProviderRuntimeHandle owner, CancellationToken caller) {
            this.owner = owner;
            this.caller = caller;
            timeout = new(TimeSpan.FromSeconds(Math.Clamp(owner.Descriptor.TimeoutSeconds, 5, 3600)));
            Shutdown = owner.disposeCancellation.Token;
            linked = CancellationTokenSource.CreateLinkedTokenSource(caller, Shutdown, timeout.Token);
        }

        internal IAsyncDisposable? Lane { get; set; }
        internal CancellationToken Token => linked.Token;
        internal CancellationToken Shutdown { get; }
        internal bool TimedOut => timeout.IsCancellationRequested && !caller.IsCancellationRequested && !Shutdown.IsCancellationRequested;

        public async ValueTask DisposeAsync() {
            try {
                if (Lane is not null) {
                    await Lane.DisposeAsync().ConfigureAwait(false);
                }
            } finally {
                linked.Dispose();
                timeout.Dispose();
                owner.ReleaseLease();
            }
        }
    }
}
