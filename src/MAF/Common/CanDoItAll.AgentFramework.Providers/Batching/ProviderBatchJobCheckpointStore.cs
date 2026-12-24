using CanDoItAll.AgentFramework.Models;

namespace CanDoItAll.AgentFramework.Providers;

public interface IProviderBatchJobCheckpointStore
{
    Task<IReadOnlyList<ProviderBatchItemCheckpoint>> GetItemCheckpointsAsync(
        Guid jobId,
        CancellationToken cancellationToken = default);

    Task UpsertItemCheckpointAsync(
        ProviderBatchItemCheckpoint checkpoint,
        CancellationToken cancellationToken = default);
}

public sealed class ProviderBatchCheckpointConflictException()
    : InvalidOperationException("The checkpoint does not match the job or delivery cannot safely be repeated.");

public sealed class ProviderBatchCheckpointUnavailableException()
    : InvalidOperationException("The checkpoint operation was not confirmed. Reconcile stored state before continuing.");

public sealed class InMemoryProviderBatchJobCheckpointStore : IProviderBatchJobCheckpointStore {
    private readonly Lock gate = new();
    private readonly Dictionary<Guid, Dictionary<Guid, ProviderBatchItemCheckpoint>> jobs = [];

    public Task<IReadOnlyList<ProviderBatchItemCheckpoint>> GetItemCheckpointsAsync(
        Guid jobId,
        CancellationToken cancellationToken = default) {
        cancellationToken.ThrowIfCancellationRequested();
        ProviderBatchItemCheckpoint[] items;
        lock (gate) {
            items = jobs.TryGetValue(jobId, out var job) ? [.. job.Values] : [];
        }
        Array.Sort(items, static (left, right) => left.Sequence.CompareTo(right.Sequence));
        return Task.FromResult<IReadOnlyList<ProviderBatchItemCheckpoint>>(items);
    }

    public Task UpsertItemCheckpointAsync(
        ProviderBatchItemCheckpoint checkpoint,
        CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(checkpoint);
        cancellationToken.ThrowIfCancellationRequested();
        lock (gate) {
            if (!jobs.TryGetValue(checkpoint.JobId, out var job)) {
                job = [];
                jobs.Add(checkpoint.JobId, job);
            }
            if (job.Count > 0 && job.Values.First().PlanFingerprint != checkpoint.PlanFingerprint) {
                throw new ProviderBatchCheckpointConflictException();
            }
            job.TryGetValue(checkpoint.InputId, out var previous);
            if (!CanWrite(previous, checkpoint)) {
                throw new ProviderBatchCheckpointConflictException();
            }
            job[checkpoint.InputId] = checkpoint;
        }
        return Task.CompletedTask;
    }

    private static bool CanWrite(ProviderBatchItemCheckpoint? previous, ProviderBatchItemCheckpoint next) {
        if (next.ClaimId == Guid.Empty || string.IsNullOrEmpty(next.PlanFingerprint)) {
            return false;
        }
        if (next.Status == ProviderBatchItemStatus.Running) {
            return previous is null
                ? next.AttemptCount == 1
                : previous.Status == ProviderBatchItemStatus.Failed &&
                    previous.ErrorCode == ProviderBatchRetryPolicy.NotSent &&
                    next.AttemptCount == previous.AttemptCount + 1 && next.ClaimId != previous.ClaimId;
        }
        return previous is { Status: ProviderBatchItemStatus.Running } &&
            next.Status is ProviderBatchItemStatus.Succeeded or ProviderBatchItemStatus.Failed or ProviderBatchItemStatus.Cancelled &&
            previous.ClaimId == next.ClaimId && previous.AttemptCount == next.AttemptCount;
    }
}
