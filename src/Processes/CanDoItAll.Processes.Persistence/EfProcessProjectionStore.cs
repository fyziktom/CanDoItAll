using CanDoItAll.Processes.Projections;
using CanDoItAll.Processes.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace CanDoItAll.Processes.Persistence;

public sealed class EfProcessProjectionStore(ProcessPersistenceDbContext dbContext) : IProcessProjectionStore
{
    public async Task UpsertSnapshotAsync(
        ProcessProjectionSnapshot snapshot,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var existing = await dbContext.ProjectionSnapshots
            .FindAsync(new object[] { snapshot.ProjectorName.Value, snapshot.ProjectionKey.Value }, cancellationToken)
            .ConfigureAwait(false);

        if (existing is null)
        {
            dbContext.ProjectionSnapshots.Add(new ProcessProjectionSnapshotEntity
            {
                ProjectorName = snapshot.ProjectorName.Value,
                ProjectionKey = snapshot.ProjectionKey.Value,
                SchemaVersion = snapshot.SchemaVersion,
                PayloadJson = snapshot.PayloadJson,
                PayloadHash = snapshot.PayloadHash,
                UpdatedAtUtc = snapshot.UpdatedAtUtc
            });
        }
        else
        {
            existing.SchemaVersion = snapshot.SchemaVersion;
            existing.PayloadJson = snapshot.PayloadJson;
            existing.PayloadHash = snapshot.PayloadHash;
            existing.UpdatedAtUtc = snapshot.UpdatedAtUtc;
        }

        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<ProcessProjectionSnapshot?> LoadSnapshotAsync(
        ProcessProjectorName projectorName,
        ProcessProjectionKey projectionKey,
        CancellationToken cancellationToken = default)
    {
        var entity = await dbContext.ProjectionSnapshots
            .AsNoTracking()
            .SingleOrDefaultAsync(
                snapshot => snapshot.ProjectorName == projectorName.Value && snapshot.ProjectionKey == projectionKey.Value,
                cancellationToken)
            .ConfigureAwait(false);

        return entity is null ? null : ProcessPersistenceMappers.ToProjectionSnapshot(entity);
    }

    public async Task<IReadOnlyList<ProcessProjectionSnapshot>> LoadSnapshotsAsync(
        ProcessProjectorName projectorName,
        IReadOnlyList<ProcessProjectionKey> projectionKeys,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(projectionKeys);
        if (projectionKeys.Count == 0)
        {
            return [];
        }

        if (projectionKeys.Count > ProcessProjectionBatchLimits.MaximumSnapshotKeyCount)
        {
            throw new ArgumentOutOfRangeException(
                nameof(projectionKeys),
                projectionKeys.Count,
                $"Projection snapshot key count cannot exceed {ProcessProjectionBatchLimits.MaximumSnapshotKeyCount}.");
        }

        var keyValues = projectionKeys
            .Select(key => key.Value)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        var rows = await dbContext.ProjectionSnapshots
            .AsNoTracking()
            .Where(snapshot =>
                snapshot.ProjectorName == projectorName.Value &&
                keyValues.Contains(snapshot.ProjectionKey))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return rows
            .Select(ProcessPersistenceMappers.ToProjectionSnapshot)
            .ToArray();
    }

    public async Task<IReadOnlyList<ProcessProjectionSnapshot>> ReadSnapshotsAsync(
        ProcessProjectorName projectorName,
        ProcessProjectionKeyPrefix projectionKeyPrefix,
        int take,
        CancellationToken cancellationToken = default,
        ProcessProjectionProjectBinding? projectBinding = null,
        ProcessDefinitionId? definitionId = null)
    {
        if (take <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(take), take, "Projection snapshot read size must be positive.");
        }

        var query = dbContext.ProjectionSnapshots
            .AsNoTracking()
            .Where(snapshot =>
                snapshot.ProjectorName == projectorName.Value &&
                snapshot.ProjectionKey.StartsWith(projectionKeyPrefix.Value));
        if (projectBinding is { } project) {
            if (projectionKeyPrefix != ProcessRuntimeProjectionKeys.LivePrefix) {
                throw new ArgumentException("Project-bound Process snapshot queries require the canonical live-run prefix.", nameof(projectionKeyPrefix));
            }
            var livePrefix = ProcessRuntimeProjectionKeys.LivePrefix.Value;
            query = query.Where(snapshot => dbContext.RuntimeStates.Any(state =>
                state.ProjectAdmissionDatabaseProfileId == project.DatabaseProfileId &&
                state.ProjectAdmissionProjectId == project.ProjectId && state.ProjectAdmissionLifetimeId == project.LifetimeId &&
                snapshot.ProjectionKey == livePrefix + state.RunId.ToString()));
        }
        if (definitionId is { } definition) {
            if (projectionKeyPrefix != ProcessRuntimeProjectionKeys.LivePrefix) {
                throw new ArgumentException("Definition filtering requires live run snapshots.", nameof(projectionKeyPrefix));
            }
            var prefix = ProcessRuntimeProjectionKeys.LivePrefix.Value;
            var keys = DefinitionRuns(definition).Select(run => prefix + run.ToString());
            query = query.Where(snapshot => keys.Contains(snapshot.ProjectionKey));
        }
        var rows = await query
            .OrderByDescending(snapshot => snapshot.UpdatedAtUtc)
            .ThenBy(snapshot => snapshot.ProjectionKey)
            .Take(take)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var snapshots = new List<ProcessProjectionSnapshot>(rows.Count);
        foreach (var row in rows)
        {
            snapshots.Add(ProcessPersistenceMappers.ToProjectionSnapshot(row));
        }

        return snapshots;
    }

    private IQueryable<Guid> DefinitionRuns(ProcessDefinitionId definitionId) =>
        from state in dbContext.RuntimeStates
        join plan in dbContext.InstancePlans on state.PlanId equals plan.PlanId
        where plan.DefinitionId == definitionId.Value
        select state.RunId;

    public Task<bool> ContainsDefinitionRunAsync(ProcessDefinitionId definitionId, ProcessRunId runId, CancellationToken cancellationToken) =>
        DefinitionRuns(definitionId).ContainsAsync(runId.Value, cancellationToken);

    public async Task AppendHistoryAsync(
        ProcessProjectionHistoryRecord history,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(history);

        var existing = await dbContext.ProjectionHistory
            .FindAsync(new object[] { history.ProjectorName.Value, history.ProjectionKey.Value, history.GlobalSequence }, cancellationToken)
            .ConfigureAwait(false);

        if (existing is null)
        {
            dbContext.ProjectionHistory.Add(ProcessPersistenceMappers.ToHistoryEntity(history));
        }

        try
        {
            await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException)
        {
            dbContext.ChangeTracker.Clear();
            var wasInsertedConcurrently = await dbContext.ProjectionHistory
                .AsNoTracking()
                .AnyAsync(
                    item =>
                        item.ProjectorName == history.ProjectorName.Value &&
                        item.ProjectionKey == history.ProjectionKey.Value &&
                        item.GlobalSequence == history.GlobalSequence,
                    cancellationToken)
                .ConfigureAwait(false);
            if (wasInsertedConcurrently)
            {
                return;
            }

            throw;
        }
    }

    public async Task<IReadOnlyList<ProcessProjectionHistoryRecord>> ReadHistoryAsync(
        ProcessProjectionHistoryQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        if (query.Take <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(query.Take), query.Take, "Projection history read size must be positive.");
        }

        if (query.Skip < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(query.Skip), query.Skip, "Projection history skip count cannot be negative.");
        }

        var rowsQuery = dbContext.ProjectionHistory
            .AsNoTracking()
            .Where(history =>
                history.ProjectorName == query.ProjectorName.Value &&
                history.OccurredAtUtc >= query.FromUtc &&
                history.OccurredAtUtc < query.ToUtc);

        if (query.RunId is { } runId)
        {
            rowsQuery = rowsQuery.Where(history => history.RunId == runId.Value);
        }

        if (query.ProjectBinding is { } project) {
            rowsQuery = rowsQuery.Where(history => dbContext.RuntimeStates.Any(state => state.RunId == history.RunId &&
                state.ProjectAdmissionDatabaseProfileId == project.DatabaseProfileId &&
                state.ProjectAdmissionProjectId == project.ProjectId && state.ProjectAdmissionLifetimeId == project.LifetimeId));
        }

        if (query.DefinitionId is { } definition) {
            var runs = DefinitionRuns(definition);
            rowsQuery = rowsQuery.Where(history => runs.Contains(history.RunId));
        }
        if (query.AfterGlobalSequence is { } afterGlobalSequence)
        {
            rowsQuery = rowsQuery.Where(history => history.GlobalSequence > afterGlobalSequence);
        }

        var rows = await rowsQuery
            .OrderBy(history => history.GlobalSequence)
            .Skip(query.Skip)
            .Take(query.Take)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var records = new List<ProcessProjectionHistoryRecord>(rows.Count);
        foreach (var row in rows)
        {
            records.Add(ProcessPersistenceMappers.ToHistoryRecord(row));
        }

        return records;
    }

    public async Task SaveOffsetAsync(
        ProcessProjectorOffset offset,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(offset);

        var entity = await dbContext.ProjectorOffsets
            .FindAsync(new object[] { offset.ProjectorName.Value, offset.ShardKey.Value }, cancellationToken)
            .ConfigureAwait(false);

        if (entity is null)
        {
            dbContext.ProjectorOffsets.Add(new ProcessProjectorOffsetEntity
            {
                ProjectorName = offset.ProjectorName.Value,
                ShardKey = offset.ShardKey.Value,
                GlobalSequence = offset.GlobalSequence,
                UpdatedAtUtc = offset.UpdatedAtUtc
            });
        }
        else if (offset.GlobalSequence >= entity.GlobalSequence)
        {
            entity.GlobalSequence = offset.GlobalSequence;
            entity.UpdatedAtUtc = offset.UpdatedAtUtc;
        }

        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<ProcessProjectorOffset?> LoadOffsetAsync(
        ProcessProjectorName projectorName,
        ProcessProjectionShardKey shardKey,
        CancellationToken cancellationToken = default)
    {
        var entity = await dbContext.ProjectorOffsets
            .AsNoTracking()
            .SingleOrDefaultAsync(
                offset => offset.ProjectorName == projectorName.Value && offset.ShardKey == shardKey.Value,
                cancellationToken)
            .ConfigureAwait(false);

        return entity is null
            ? null
            : new ProcessProjectorOffset(
                new ProcessProjectorName(entity.ProjectorName),
                new ProcessProjectionShardKey(entity.ShardKey),
                entity.GlobalSequence,
                entity.UpdatedAtUtc);
    }

    public async Task WriteDeadLetterAsync(
        ProcessProjectionDeadLetter deadLetter,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(deadLetter);

        dbContext.ProjectionDeadLetters.Add(new ProcessProjectionDeadLetterEntity
        {
            DeadLetterId = deadLetter.DeadLetterId.Value,
            ProjectorName = deadLetter.ProjectorName.Value,
            ShardKey = deadLetter.ShardKey.Value,
            EventId = deadLetter.EventId.Value,
            GlobalSequence = deadLetter.GlobalSequence,
            ErrorClass = deadLetter.ErrorClass,
            DiagnosticReference = deadLetter.DiagnosticReference,
            RetryPolicy = deadLetter.RetryPolicy,
            DeadLetteredAtUtc = deadLetter.DeadLetteredAtUtc
        });

        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ProcessProjectionDeadLetter>> ReadDeadLettersAsync(
        ProcessProjectorName projectorName,
        ProcessProjectionShardKey shardKey,
        int take,
        CancellationToken cancellationToken = default)
    {
        if (take <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(take), take, "Dead-letter read size must be positive.");
        }

        var rows = await dbContext.ProjectionDeadLetters
            .AsNoTracking()
            .Where(deadLetter => deadLetter.ProjectorName == projectorName.Value && deadLetter.ShardKey == shardKey.Value)
            .OrderBy(deadLetter => deadLetter.GlobalSequence)
            .Take(take)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var results = new List<ProcessProjectionDeadLetter>(rows.Count);
        foreach (var row in rows)
        {
            results.Add(ProcessPersistenceMappers.ToDeadLetter(row));
        }

        return results;
    }
}
