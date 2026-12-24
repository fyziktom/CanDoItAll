using System.Security.Cryptography;
using System.Text.Json;
using CanDoItAll.AgentFramework.Models;

namespace CanDoItAll.AgentFramework.Providers;

internal sealed class ProviderBatchRecovery(
    IProviderBatchJobCheckpointStore store,
    string fingerprint,
    IReadOnlyDictionary<Guid, ProviderBatchItemCheckpoint> previous) {
    public IReadOnlyDictionary<Guid, ProviderBatchItemCheckpoint> Previous => previous;

    public static async Task<ProviderBatchRecovery> LoadCheckpointAsync<TPayload, TResult>(
        IProviderBatchJobCheckpointStore store,
        ProviderBatchJobRequest<TPayload> request,
        ProviderBatchExecutionPolicy policy,
        ProviderBatchDispatchPlan plan,
        CancellationToken cancellationToken) {
        var fingerprint = Fingerprint<TPayload, TResult>(request, policy, plan, cancellationToken);
        var checkpoints = await store.GetItemCheckpointsAsync(request.JobId, cancellationToken).ConfigureAwait(false);
        var previous = new Dictionary<Guid, ProviderBatchItemCheckpoint>();
        var assignments = plan.Assignments.ToDictionary(item => item.InputId);
        foreach (var item in checkpoints) {
            if (request.RecoveryOwner is null || item.JobId != request.JobId ||
                item.PlanFingerprint != fingerprint || item.ClaimId == Guid.Empty ||
                !assignments.TryGetValue(item.InputId, out var target) ||
                item.Sequence != target.Sequence || item.ProviderProfileId != target.ProviderProfileId ||
                item.ProviderKind != target.ProviderKind || item.Model != target.Model ||
                item.AttemptCount < 1 || item.AttemptCount > policy.MaxAttempts ||
                !CanResume(item, policy) || !previous.TryAdd(item.InputId, item)) {
                throw new ProviderBatchCheckpointConflictException();
            }
        }
        return new(store, fingerprint, previous);
    }

    private static bool CanResume(ProviderBatchItemCheckpoint item, ProviderBatchExecutionPolicy policy) =>
        item.Status == ProviderBatchItemStatus.Succeeded ||
        item.Status == ProviderBatchItemStatus.Failed && item.ErrorCode == ProviderBatchRetryPolicy.NotSent &&
        item.AttemptCount < policy.MaxAttempts;

    public async Task WriteAsync(ProviderBatchItemCheckpoint item, CancellationToken token) {
        try {
            await store.UpsertItemCheckpointAsync(item with { PlanFingerprint = fingerprint }, token).ConfigureAwait(false);
        } catch (ProviderBatchCheckpointConflictException) {
            throw;
        } catch (OperationCanceledException) when (token.IsCancellationRequested) {
            throw;
        } catch (Exception) {
            throw new ProviderBatchCheckpointUnavailableException();
        }
    }

    private static string Fingerprint<TPayload, TResult>(
        ProviderBatchJobRequest<TPayload> request,
        ProviderBatchExecutionPolicy policy,
        ProviderBatchDispatchPlan plan,
        CancellationToken cancellationToken) {
        if (request.RecoveryOwner is { } owner && (owner.PartitionId == Guid.Empty || owner.ActorId == Guid.Empty)) {
            throw new ArgumentException("The recovery owner requires both a partition and an actor.", nameof(request));
        }
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Append(new {
            Version = 1, request.RecoveryOwner, request.JobId, request.Capability, request.Operation,
            request.Model, policy, plan.Lanes, plan.InputCount,
            PayloadType = typeof(TPayload).AssemblyQualifiedName,
            ResultType = typeof(TResult).AssemblyQualifiedName
        });
        var inputs = request.Inputs.ToDictionary(input => input.InputId);
        foreach (var assignment in plan.Assignments) {
            cancellationToken.ThrowIfCancellationRequested();
            var input = inputs[assignment.InputId];
            Append(new { assignment, input.ContentRevision });
            // Opaque inputs need a revision from the source that owns their immutable snapshot.
            if (input.Payload is null or string or bool or byte or short or int or long or Guid or decimal) {
                Append(new { Type = input.Payload?.GetType().FullName, input.Payload });
            } else if (input.ContentRevision is not { } revision || revision == Guid.Empty) {
                throw new ArgumentException("Checkpointed non-scalar inputs require a content revision.", nameof(request));
            }
        }
        return Convert.ToHexString(hash.GetHashAndReset());

        void Append<T>(T value) {
            hash.AppendData(JsonSerializer.SerializeToUtf8Bytes(value));
            hash.AppendData("\n"u8);
        }
    }
}
