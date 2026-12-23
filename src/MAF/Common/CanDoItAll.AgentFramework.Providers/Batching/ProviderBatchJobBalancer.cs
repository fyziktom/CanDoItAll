using CanDoItAll.AgentFramework.Models;

namespace CanDoItAll.AgentFramework.Providers;

public delegate Task<ProviderBatchDispatchOutcome<TResult>> ProviderBatchItemDispatcher<TPayload, TResult>(
    ProviderBatchItemDispatchContext<TPayload> context,
    CancellationToken cancellationToken);

public sealed record ProviderBatchItemDispatchContext<TPayload>(
    ProviderBatchDispatchPlan Plan,
    ProviderBatchDispatchAssignment Assignment,
    ProviderBatchInput<TPayload> Input,
    ProviderRuntimeDispatchContext<TPayload> RuntimeContext) {
    public CanDoItAll.AgentFramework.ProviderHistory.HistoryInvocationContext History { get; init; } =
        ProviderBatchHistoryContext.Create(Plan.JobId, Input.InputId);
}

public interface IProviderBatchJobBalancer
{
    Task<ProviderBatchDispatchPlan> CreatePlanAsync<TPayload>(
        ProviderBatchJobRequest<TPayload> request,
        CancellationToken cancellationToken = default);

    Task<ProviderBatchJobResult<TResult>> ExecuteAsync<TPayload, TResult>(
        ProviderBatchJobRequest<TPayload> request,
        ProviderBatchItemDispatcher<TPayload, TResult> dispatchAsync,
        CancellationToken cancellationToken = default);
}

public sealed class ProviderBatchPlanningException(
    string message,
    IReadOnlyList<ProviderBatchProviderRejection> rejections) : InvalidOperationException(message)
{
    public IReadOnlyList<ProviderBatchProviderRejection> Rejections { get; } = rejections;
}

public sealed class ProviderBatchJobBalancer : IProviderBatchJobBalancer
{
    private static readonly TimeSpan CheckpointTimeout = TimeSpan.FromSeconds(10);
    private const string CancelledMessage = "The provider batch item was cancelled.";

    private readonly IProviderRuntimePool runtimePool;
    private readonly IProviderBatchJobCheckpointStore? checkpointStore;

    public ProviderBatchJobBalancer(IProviderRuntimePool runtimePool)
    {
        this.runtimePool = runtimePool ?? throw new ArgumentNullException(nameof(runtimePool));
    }

    public ProviderBatchJobBalancer(
        IProviderRuntimePool runtimePool,
        IProviderBatchJobCheckpointStore checkpointStore) : this(runtimePool)
    {
        this.checkpointStore = checkpointStore ?? throw new ArgumentNullException(nameof(checkpointStore));
    }

    public async Task<ProviderBatchDispatchPlan> CreatePlanAsync<TPayload>(
        ProviderBatchJobRequest<TPayload> request,
        CancellationToken cancellationToken = default)
    {
        var normalizedRequest = ValidateRequest(request);
        var policy = ValidatePolicy(normalizedRequest.Policy);

        return await CreatePlanAsync(normalizedRequest, policy, cancellationToken).ConfigureAwait(false);
    }

    public async Task<ProviderBatchJobResult<TResult>> ExecuteAsync<TPayload, TResult>(
        ProviderBatchJobRequest<TPayload> request,
        ProviderBatchItemDispatcher<TPayload, TResult> dispatchAsync,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dispatchAsync);

        var normalized = ValidateRequest(request);
        var policy = ValidatePolicy(normalized.Policy);
        var plan = await CreatePlanAsync(normalized, policy, cancellationToken).ConfigureAwait(false);
        var recovery = policy.PersistenceMode == ProviderBatchPersistenceMode.Checkpointed
            ? await ProviderBatchRecovery.LoadCheckpointAsync<TPayload, TResult>(
                checkpointStore ?? throw new InvalidOperationException("Checkpointed jobs require a checkpoint store."),
                normalized, policy, plan, cancellationToken).ConfigureAwait(false)
            : null;
        var inputs = normalized.Inputs.ToDictionary(input => input.InputId);
        var profiles = normalized.Providers.ToDictionary(selection => selection.Provider.Id, selection => selection.Provider);
        var lanes = plan.Lanes.ToDictionary(lane => lane.LaneKey);
        var results = new Dictionary<Guid, ProviderBatchJobItemResult<TResult>>();
        if (recovery is not null) {
            foreach (var item in recovery.Previous.Values.Where(item => item.Status == ProviderBatchItemStatus.Succeeded)) {
                results.Add(item.InputId, ProviderBatchJobItemResult<TResult>.Recovered(BoxInput(inputs[item.InputId]), item));
            }
        }

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var work = new ProviderBatchWorkQueue(plan, results.Keys.ToHashSet());
        var limit = Math.Min(policy.MaxTotalParallelism, ProviderDispatchLaneGate.MaximumPending);
        var active = new Dictionary<Task<ProviderBatchJobItemResult<TResult>>, ProviderBatchDispatchAssignment>();
        try {
            while (true) {
                while (!stop.IsCancellationRequested && active.Count < limit && work.TryTake(out var item)) {
                    var task = ExecuteAssignmentAsync(plan, item, lanes[item.LaneKey], inputs[item.InputId],
                        profiles[item.ProviderProfileId], policy, recovery, dispatchAsync, stop);
                    active.Add(task, item);
                    if (task.IsFaulted) {
                        break;
                    }
                }
                if (active.Count == 0) {
                    break;
                }
                var finished = await Task.WhenAny(active.Keys).ConfigureAwait(false);
                active.Remove(finished, out var assignment);
                work.Release(assignment!);
                var result = await finished.ConfigureAwait(false);
                results.Add(result.InputId, result);
            }
        } catch {
            await stop.CancelAsync().ConfigureAwait(false);
            await Task.WhenAll(active.Keys).ConfigureAwait(false);
            throw;
        }

        var ordered = plan.Assignments.Select(item => results.TryGetValue(item.InputId, out var result)
            ? result
            : ProviderBatchJobItemResult<TResult>.Cancelled(BoxInput(inputs[item.InputId]), item, 0, CancelledMessage));
        return new(normalized.JobId, plan, ordered.ToArray(), plan.Rejections);
    }

    private async Task<ProviderBatchDispatchPlan> CreatePlanAsync<TPayload>(
        ProviderBatchJobRequest<TPayload> request,
        ProviderBatchExecutionPolicy policy,
        CancellationToken cancellationToken)
    {
        var lanes = new List<ProviderBatchDispatchLane>();
        var rejections = new List<ProviderBatchProviderRejection>();

        foreach (var selection in request.Providers.OrderBy(selection => selection.Provider.Id))
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!TryCreateStaticLane(selection, request, out var laneInput, out var rejection))
            {
                rejections.Add(rejection);
                continue;
            }

            var handle = await runtimePool.GetRequiredAsync(selection.Provider.Id, cancellationToken).ConfigureAwait(false);
            var descriptor = handle.Descriptor;
            var selected = ProviderRuntimeDescriptor.FromProfile(selection.Provider, descriptor.ConnectorPluginKey,
                descriptor.SecretReferenceIdentity, descriptor.TimeoutSeconds, descriptor.ConfigSchemaVersion);
            if (descriptor.Key != selected.Key || !descriptor.IsEnabled)
            {
                rejections.Add(CreateRejection(
                    selection.Provider,
                    ProviderBatchRejectionCodes.RuntimeMismatch,
                    "Provider runtime descriptor does not match the selected provider profile."));
                continue;
            }

            if (!handle.ProviderFactory.Supports(selection.Provider.Kind, request.Capability))
            {
                rejections.Add(CreateRejection(
                    selection.Provider,
                    ProviderBatchRejectionCodes.CapabilityUnsupported,
                    $"Provider does not support capability '{request.Capability}'."));
                continue;
            }

            var query = new ProviderDispatchQuery(
                selection.Provider,
                request.Capability,
                request.Operation,
                laneInput.Model) { IsBackground = true };
            var limits = handle.ProviderFactory.GetDispatchLimits(query);
            lanes.Add(CreateLane(selection.Provider, laneInput.Model, limits, policy, selection.MaxParallelism) with {
                RuntimeFingerprint = handle.Key.ConfigFingerprint
            });
        }

        if (request.Inputs.Count > 0 && lanes.Count == 0)
        {
            throw new ProviderBatchPlanningException(
                "No eligible provider profiles are available for the provider batch job.",
                rejections);
        }

        var assignments = AssignInputs(request, lanes);
        return new ProviderBatchDispatchPlan(
            request.JobId,
            request.Capability,
            request.Operation,
            request.Inputs.Count,
            lanes,
            assignments,
            rejections);
    }

    private async Task<ProviderBatchJobItemResult<TResult>> ExecuteAssignmentAsync<TPayload, TResult>(
        ProviderBatchDispatchPlan plan,
        ProviderBatchDispatchAssignment assignment,
        ProviderBatchDispatchLane lane,
        ProviderBatchInput<TPayload> input,
        ProviderProfile provider,
        ProviderBatchExecutionPolicy policy,
        ProviderBatchRecovery? recovery,
        ProviderBatchItemDispatcher<TPayload, TResult> dispatchAsync,
        CancellationTokenSource stop) {
        var boxed = BoxInput(input);
        var token = stop.Token;
        var history = ProviderBatchHistoryContext.Create(plan.JobId, input.InputId);
        var attempt = recovery?.Previous.GetValueOrDefault(input.InputId)?.AttemptCount ?? 0;
        while (!token.IsCancellationRequested) {
            attempt++;
            ProviderBatchItemCheckpoint? claim = null;
            if (recovery is not null) {
                claim = new(plan.JobId, input.InputId, input.Sequence, ProviderBatchItemStatus.Running, provider.Id,
                    provider.Kind, provider.Name, assignment.Model, attempt, string.Empty, string.Empty, string.Empty,
                    DateTimeOffset.UtcNow) { ClaimId = Guid.NewGuid() };
                try {
                    await recovery.WriteAsync(claim, token).ConfigureAwait(false);
                } catch (OperationCanceledException) when (token.IsCancellationRequested) {
                    return ProviderBatchJobItemResult<TResult>.Cancelled(boxed, assignment, attempt - 1, CancelledMessage);
                }
            }
            ProviderBatchJobItemResult<TResult> result;
            try {
                var handle = await runtimePool.GetRequiredAsync(provider.Id, token).ConfigureAwait(false);
                if (handle.Key.ConfigFingerprint != lane.RuntimeFingerprint) {
                    throw new ProviderBatchCheckpointConflictException();
                }
                var query = new ProviderDispatchQuery(provider, plan.Capability, plan.Operation, assignment.Model) {
                    IsBackground = true
                };
                var outcome = await handle.DispatchAsync(
                    new ProviderRuntimeDispatchRequest<TPayload>(query, input.Payload, input.InputId),
                    (context, ct) => dispatchAsync(new(plan, assignment, input, context) { History = history }, ct),
                    token).ConfigureAwait(false);
                result = ProviderBatchJobItemResult<TResult>.Succeeded(boxed, assignment, attempt, outcome);
            } catch (OperationCanceledException) when (token.IsCancellationRequested) {
                result = ProviderBatchJobItemResult<TResult>.Cancelled(boxed, assignment, attempt, CancelledMessage);
            } catch (Exception exception) {
                var failure = ProviderBatchRetryPolicy.Classify(exception);
                result = ProviderBatchJobItemResult<TResult>.Failed(boxed, assignment, attempt, failure.Code, failure.Message);
            }

            if (recovery is not null) {
                using var cleanup = new CancellationTokenSource(CheckpointTimeout);
                await recovery.WriteAsync(claim! with {
                    Status = result.Status, ResultReference = result.ResultReference,
                    ErrorCode = result.ErrorCode, ErrorMessage = result.ErrorMessage,
                    UpdatedAtUtc = DateTimeOffset.UtcNow
                }, cleanup.Token).ConfigureAwait(false);
            }
            if (result.Status != ProviderBatchItemStatus.Failed) {
                return result;
            }
            if (result.ErrorCode == ProviderBatchRetryPolicy.NotSent && attempt < policy.MaxAttempts) {
                continue;
            }
            if (policy.FailurePolicy == ProviderBatchFailurePolicy.FailFast) {
                await stop.CancelAsync().ConfigureAwait(false);
            }
            return result;
        }
        return ProviderBatchJobItemResult<TResult>.Cancelled(boxed, assignment, attempt, CancelledMessage);
    }

    private static ProviderBatchJobRequest<TPayload> ValidateRequest<TPayload>(
        ProviderBatchJobRequest<TPayload> request)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.JobId == Guid.Empty)
        {
            throw new ArgumentException("Provider batch job id is required.", nameof(request));
        }

        if (request.Inputs is null || request.Inputs.Count == 0)
        {
            throw new ArgumentException("Provider batch job requires at least one input.", nameof(request));
        }

        if (request.Providers is null || request.Providers.Count == 0)
        {
            throw new ArgumentException("Provider batch job requires at least one provider selection.", nameof(request));
        }

        var duplicateInput = request.Inputs
            .GroupBy(input => input.InputId)
            .FirstOrDefault(group => group.Key == Guid.Empty || group.Count() > 1);
        if (duplicateInput is not null)
        {
            throw new ArgumentException("Provider batch inputs require unique non-empty input ids.", nameof(request));
        }

        var duplicateSequence = request.Inputs
            .GroupBy(input => input.Sequence)
            .FirstOrDefault(group => group.Count() > 1);
        if (duplicateSequence is not null)
        {
            throw new ArgumentException("Provider batch inputs require unique sequence values.", nameof(request));
        }

        if (request.Providers.Any(item => item.Provider.Id == Guid.Empty || item.MaxParallelism is <= 0) ||
            request.Providers.Select(item => item.Provider.Id).Distinct().Count() != request.Providers.Count) {
            throw new ArgumentException("Provider selections require unique ids and positive limits.", nameof(request));
        }

        return request with { Inputs = request.Inputs.ToArray(), Providers = request.Providers.ToArray() };
    }

    private static ProviderBatchExecutionPolicy ValidatePolicy(
        ProviderBatchExecutionPolicy? policy)
    {
        var value = policy ?? new ProviderBatchExecutionPolicy();
        if (value.MaxTotalParallelism < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(policy), "Provider batch max total parallelism must be at least one.");
        }

        if (value.MaxPerProviderParallelism < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(policy), "Provider batch max per-provider parallelism must be at least one.");
        }

        if (value.MaxAttempts < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(policy), "Provider batch max attempts must be at least one.");
        }

        if (!Enum.IsDefined(value.PersistenceMode) || !Enum.IsDefined(value.FailurePolicy)) {
            throw new ArgumentOutOfRangeException(nameof(policy), "Unsupported provider batch policy.");
        }

        return value;
    }

    private static bool TryCreateStaticLane<TPayload>(
        ProviderBatchProviderSelection selection,
        ProviderBatchJobRequest<TPayload> request,
        out ProviderBatchLaneInput laneInput,
        out ProviderBatchProviderRejection rejection)
    {
        var provider = selection.Provider;
        laneInput = default;
        rejection = default!;

        if (!provider.IsEnabled)
        {
            rejection = CreateRejection(
                provider,
                ProviderBatchRejectionCodes.ProviderDisabled,
                "Provider profile is disabled.");
            return false;
        }

        if (selection.RequireHealthy && !IsHealthy(provider.HealthStatus))
        {
            rejection = CreateRejection(
                provider,
                ProviderBatchRejectionCodes.ProviderUnhealthy,
                $"Provider health status '{provider.HealthStatus}' is not eligible.");
            return false;
        }

        var model = ResolveModel(selection, request.Model);
        if (string.IsNullOrWhiteSpace(model))
        {
            rejection = CreateRejection(
                provider,
                ProviderBatchRejectionCodes.ModelMissing,
                "No model was selected for this provider.");
            return false;
        }

        if (!IsModelCompatible(provider, model))
        {
            rejection = CreateRejection(
                provider,
                ProviderBatchRejectionCodes.ModelMismatch,
                $"Model '{model}' is not listed for provider '{provider.Name}'.");
            return false;
        }

        laneInput = new ProviderBatchLaneInput(model);
        return true;
    }

    private static ProviderBatchDispatchLane CreateLane(
        ProviderProfile provider,
        string model,
        ProviderDispatchLimits limits,
        ProviderBatchExecutionPolicy policy,
        int? selectionMaxParallelism)
    {
        var limitParallelism = Math.Max(1, limits.MaxInFlightBatches);
        var requestedParallelism = selectionMaxParallelism is > 0
            ? Math.Min(policy.MaxPerProviderParallelism, selectionMaxParallelism.Value)
            : policy.MaxPerProviderParallelism;
        var plannedParallelism = Math.Max(1, Math.Min(requestedParallelism, limitParallelism));
        var laneKey = string.Join(
            "|",
            provider.Id.ToString("N"),
            provider.Kind,
            model,
            limits.SupportsBatching ? "batched" : "direct");

        return new ProviderBatchDispatchLane(
            laneKey,
            provider.Id,
            provider.Kind,
            provider.Name,
            model,
            limits,
            plannedParallelism);
    }

    private static IReadOnlyList<ProviderBatchDispatchAssignment> AssignInputs<TPayload>(
        ProviderBatchJobRequest<TPayload> request,
        IReadOnlyList<ProviderBatchDispatchLane> lanes)
    {
        var assignmentCounts = lanes.ToDictionary(lane => lane.LaneKey, _ => 0);
        var assignments = new List<ProviderBatchDispatchAssignment>();

        foreach (var input in request.Inputs.OrderBy(input => input.Sequence))
        {
            var lane = lanes
                .OrderBy(lane => (double)assignmentCounts[lane.LaneKey] / lane.PlannedParallelism)
                .ThenBy(lane => lane.ProviderName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(lane => lane.ProviderProfileId)
                .First();
            assignmentCounts[lane.LaneKey]++;
            assignments.Add(new ProviderBatchDispatchAssignment(
                input.InputId,
                input.Sequence,
                input.SourceReference,
                lane.LaneKey,
                lane.ProviderProfileId,
                lane.ProviderKind,
                lane.ProviderName,
                lane.Model,
                PlannedAttempt: 1));
        }

        return assignments;
    }

    private static ProviderBatchProviderRejection CreateRejection(
        ProviderProfile provider,
        string reasonCode,
        string message)
    {
        return new ProviderBatchProviderRejection(
            provider.Id,
            provider.Name,
            provider.Kind,
            reasonCode,
            message);
    }

    private static ProviderBatchInput<object?> BoxInput<TPayload>(
        ProviderBatchInput<TPayload> input)
    {
        return new ProviderBatchInput<object?>(
            input.InputId,
            input.Sequence,
            input.SourceReference,
            input.Payload);
    }

    private static string ResolveModel(
        ProviderBatchProviderSelection selection,
        string requestModel)
    {
        if (!string.IsNullOrWhiteSpace(selection.Model))
        {
            return selection.Model.Trim();
        }

        if (!string.IsNullOrWhiteSpace(requestModel))
        {
            return requestModel.Trim();
        }

        if (!string.IsNullOrWhiteSpace(selection.Provider.DefaultModel))
        {
            return selection.Provider.DefaultModel.Trim();
        }

        return string.Empty;
    }

    private static bool IsModelCompatible(
        ProviderProfile provider,
        string model)
    {
        return provider.SuggestedModels.Count == 0 ||
               provider.SuggestedModels.Any(candidate => string.Equals(candidate, model, StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsHealthy(string healthStatus)
    {
        return string.Equals(healthStatus, "Healthy", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(healthStatus, "OK", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(healthStatus, "Available", StringComparison.OrdinalIgnoreCase);
    }

    private readonly record struct ProviderBatchLaneInput(
        string Model);

}
