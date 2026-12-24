using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text.Json;
using CanDoItAll.Infrastructure.ControlPlane;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CanDoItAll.Modules.Prompts;

internal sealed record PromptPolicySnapshot(Guid DatasetId, long Epoch, long Renewal, long Started,
    DateTimeOffset StartedUtc, PromptPolicy Policy);

public sealed class PromptPolicyCoordinator(IDbContextFactory<PromptsDbContext> factory,
    ICanonicalRuntimeDatabase database, ILogger<PromptPolicyCoordinator> logger, TimeProvider? timeProvider = null) : IDisposable {
    private static readonly TimeSpan Lease = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan LocalLease = Lease - TimeSpan.FromSeconds(2);
    private static readonly TimeSpan TransitionDuration = TimeSpan.FromSeconds(20);
    private readonly TimeProvider time = timeProvider ?? TimeProvider.System;
    private readonly Guid profile = database.Profile.Profile.Id;
    private readonly long generation = database.Generation;
    private readonly Guid hostId = Guid.NewGuid();
    private readonly SemaphoreSlim serial = new(1, 1);
    private PromptPolicySnapshot? snapshot;
    private Guid? dataset;
    private long renewal;
    private bool stopping;

    internal bool Closed => Volatile.Read(ref snapshot) is null;

    internal PromptPolicy Current(CancellationToken token) {
        token.ThrowIfCancellationRequested();
        var local = Volatile.Read(ref snapshot);
        if (local is null || !IsValid(local)) {
            Interlocked.CompareExchange(ref snapshot, null, local);
            throw new PromptPolicyUnavailableException();
        }
        return local.Policy;
    }

    private bool IsValid(PromptPolicySnapshot local) {
        var elapsed = time.GetElapsedTime(local.Started);
        var wall = time.GetUtcNow() - local.StartedUtc;
        return elapsed >= TimeSpan.Zero && elapsed < LocalLease && wall >= TimeSpan.Zero && wall < LocalLease &&
            (elapsed - wall).Duration() < Lease - LocalLease &&
            database.Profile.Profile.Id == profile && database.Generation == generation;
    }

    public async Task SynchronizeAsync(CancellationToken token) {
        await serial.WaitAsync(token);
        try {
            if (stopping) {
                return;
            }

            var started = time.GetTimestamp();
            var startedUtc = time.GetUtcNow();
            var next = await PromptPolicyStore.RunAsync<PromptPolicySnapshot?>(factory, time, async store => {
                ValidateIdentity(store);
                var state = store.Authority;
                var host = await store.Db.Set<PromptPolicyHostRecord>().SingleOrDefaultAsync(row => row.Id == hostId, token);
                if (host is not null && (host.DatasetId != state.DatasetId || host.Protocol != PromptPolicyAuthority.OutputProtocolVersion ||
                    host.Renewal > renewal || host.Epoch != state.Epoch)) {
                    throw new PromptPolicyUnavailableException();
                }
                if (state.TransitionId is { } transition) {
                    Close();
                    if (host is not null) {
                        host.ClosedForTransition = transition;
                    }
                    return null;
                }

                if (host is null) {
                    host = new() { Id = hostId, DatasetId = state.DatasetId, Protocol = PromptPolicyAuthority.OutputProtocolVersion };
                    store.Db.Add(host);
                }
                var local = Volatile.Read(ref snapshot);
                var policy = local is not null && local.Epoch == state.Epoch && local.Policy.Revision == state.Revision
                    ? local.Policy
                    : Freeze(await store.ReadAsync(token));
                if (RequiredProtocol(policy) != state.Protocol) {
                    throw new PromptPolicyUnavailableException();
                }
                host.Epoch = state.Epoch;
                host.Renewal = checked(++renewal);
                host.ClosedForTransition = null;
                host.ValidUntilUtc = store.Now + Lease;
                return new(state.DatasetId, state.Epoch, host.Renewal, started, startedUtc, policy);
            }, token);
            if (next is not null && !IsValid(next)) {
                throw new PromptPolicyUnavailableException();
            }
            Volatile.Write(ref snapshot, next);
        } catch (PromptPolicyUnavailableException) {
            Close();
            throw;
        } finally {
            serial.Release();
        }
    }

    private static int RequiredProtocol(PromptPolicy policy) => policy.OutputRules is { Count: > 0 }
        ? PromptPolicyAuthority.OutputProtocolVersion : PromptPolicyAuthority.ProtocolVersion;

    private static PromptPolicy Freeze(PromptPolicy policy) => policy with {
        Rules = policy.Rules.Select(rule => rule with { Channels = rule.Channels.ToImmutableArray() }).ToImmutableArray(),
        OutputRules = policy.OutputRules?.Select(rule => rule with { Channels = rule.Channels.ToImmutableArray() }).ToImmutableArray(),
        Isolations = policy.Isolations.ToImmutableArray()
    };

    private void ValidateIdentity(PromptPolicyStore store) {
        if (dataset is null) {
            dataset = store.Authority.DatasetId;
            logger.LogInformation("Prompt policy host {HostId} belongs to process {ProcessId} on dataset {DatasetId}.",
                hostId, Environment.ProcessId, dataset);
        }
        if (dataset != store.Authority.DatasetId || profile != database.Profile.Profile.Id || generation != database.Generation) {
            Close();
            throw new PromptPolicyUnavailableException();
        }
    }

    private void Close() => Volatile.Write(ref snapshot, null);

    internal Task<IReadOnlyList<PromptExpiredHost>> ExpiredHostsAsync(CancellationToken token) =>
        TransactAsync<IReadOnlyList<PromptExpiredHost>>(async store => {
            var expired = await store.Db.Set<PromptPolicyHostRecord>().AsNoTracking()
                .Where(host => host.Epoch == store.Authority.Epoch && host.DatasetId == store.Authority.DatasetId &&
                    host.Id != hostId && host.ValidUntilUtc <= store.Now)
                .OrderBy(host => host.ValidUntilUtc).ToListAsync(token);
            return expired.Select(Identify).ToArray();
        }, token);

    private static PromptExpiredHost Identify(PromptPolicyHostRecord host) =>
        new(host.DatasetId, host.Id, host.Epoch, host.Renewal, host.ValidUntilUtc);

    private async Task<List<PromptPolicyHostRecord>> ParticipantsAsync(PromptPolicyStore store, int protocol,
        IReadOnlyDictionary<Guid, PromptHostIsolation> isolated, CancellationToken token) {
        var active = await store.Db.Set<PromptPolicyHostRecord>().Where(host => host.Epoch >= store.Authority.Epoch)
            .ToListAsync(token);
        if (active.Any(host => host.DatasetId != store.Authority.DatasetId || host.Protocol < store.Authority.Protocol ||
            host.Protocol > PromptPolicyAuthority.OutputProtocolVersion ||
            host.Epoch != store.Authority.Epoch)) {
            throw new PromptPolicyUnavailableException();
        }
        if (isolated.Count != active.Count(host => host.Id != hostId && host.ValidUntilUtc <= store.Now &&
            isolated.TryGetValue(host.Id, out var proof) && proof.Host == Identify(host))) {
            throw new PromptPolicyConflict();
        }
        if (active.Any(host => !isolated.ContainsKey(host.Id) && host.Protocol < protocol)) {
            throw new PromptPolicyInvalid("Upgrade or stop older hosts before publishing output controls.");
        }
        return active;
    }

    internal async Task<PromptPolicy> PublishAsync(PromptPolicy candidate,
        Func<CancellationToken, ValueTask> verifyPublisher, CancellationToken token) {
        var publicationId = candidate.PublicationId ?? throw new PromptPolicyInvalid("A publication ID is required.");
        var digest = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(candidate with { TimeUtc = default })));
        var suppliedOutputs = candidate.OutputRules is not null;
        var protocol = RequiredProtocol(candidate);
        if (candidate.OutputRules is { Count: 0 }) {
            candidate = candidate with { OutputRules = null };
        }
        var transition = Guid.NewGuid();
        var isolated = candidate.Isolations.ToDictionary(item => item.Host.HostId);
        var pending = false;
        try {
            var replay = await TransactAsync(async store => {
                var state = store.Authority;
                var existing = await store.ReplayAsync(publicationId, digest, token);
                if (existing is not null) {
                    return existing;
                }
                if (state.Revision != candidate.Revision - 1 || state.TransitionId is not null) {
                    throw new PromptPolicyConflict();
                }
                if (!suppliedOutputs && state.Protocol == PromptPolicyAuthority.OutputProtocolVersion) {
                    throw new PromptPolicyInvalid("Retain the output rules or explicitly supply an empty list to remove them.");
                }
                var hosts = await ParticipantsAsync(store, protocol, isolated, token);
                var host = hosts.SingleOrDefault(item => item.Id == hostId);
                if (host is null && await store.Db.Set<PromptPolicyHostRecord>().AnyAsync(item => item.Id == hostId, token)) {
                    throw new PromptPolicyUnavailableException();
                }
                state.TransitionId = transition;
                state.OwnerId = hostId;
                state.DraftDigest = digest;
                state.DeadlineUtc = store.Now + TransitionDuration;
                pending = true;
                Close();
                if (host is not null) {
                    host.ClosedForTransition = transition;
                }
                return null;
            }, token);
            if (replay is not null) {
                return replay;
            }
            var start = time.GetTimestamp();
            while (time.GetElapsedTime(start) < TransitionDuration) {
                var committed = await TransactAsync(async store => {
                    var state = store.Authority;
                    if (state.TransitionId != transition || state.OwnerId != hostId || state.DraftDigest != digest ||
                        state.Revision != candidate.Revision - 1 || state.DeadlineUtc is null || state.DeadlineUtc <= store.Now) {
                        throw new PromptPolicyUnavailableException();
                    }
                    var hosts = await ParticipantsAsync(store, protocol, isolated, token);
                    if (hosts.Any(host => !isolated.ContainsKey(host.Id) && host.ClosedForTransition != transition)) {
                        return false;
                    }
                    using var deadline = new CancellationTokenSource(state.DeadlineUtc.Value - store.Now, time);
                    using var verification = CancellationTokenSource.CreateLinkedTokenSource(token, deadline.Token);
                    try {
                        await verifyPublisher(verification.Token);
                        verification.Token.ThrowIfCancellationRequested();
                    } catch (OperationCanceledException) when (deadline.IsCancellationRequested && !token.IsCancellationRequested) {
                        throw new PromptPolicyUnavailableException();
                    }
                    await store.RequireUnexpiredAsync(time, token);
                    store.Db.Add(new PromptPolicyRecord {
                        Revision = candidate.Revision,
                        Definition = JsonSerializer.Serialize(candidate),
                        PublicationId = publicationId,
                        DraftDigest = digest
                    });
                    state.Protocol = protocol;
                    state.Revision = candidate.Revision;
                    state.Epoch = checked(state.Epoch + 1);
                    // A retained row from an older epoch permanently fences the isolated process ID.
                    store.Db.RemoveRange(hosts.Where(host => !isolated.ContainsKey(host.Id)));
                    store.ClearTransition();
                    return true;
                }, token);
                if (committed) {
                    pending = false;
                    return candidate;
                }
                await Task.Delay(TimeSpan.FromMilliseconds(100), time, token);
            }
            throw new PromptPolicyUnavailableException();
        } catch (Exception error) when (error is not (OperationCanceledException or PromptPolicyInvalid or
            PromptPolicyConflict or UnauthorizedAccessException or PromptPolicyUnavailableException)) {
            throw new PromptPolicyUnavailableException(error);
        } finally {
            if (pending || Closed) {
                await ReconcileAsync(transition, pending);
            }
        }
    }

    private async Task<T> TransactAsync<T>(Func<PromptPolicyStore, Task<T>> operation, CancellationToken token) {
        await serial.WaitAsync(token);
        try {
            if (stopping) {
                throw new PromptPolicyUnavailableException();
            }
            return await PromptPolicyStore.RunAsync(factory, time, store => {
                ValidateIdentity(store);
                return operation(store);
            }, token);
        } finally {
            serial.Release();
        }
    }

    private async Task ReconcileAsync(Guid transition, bool abort) {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        try {
            if (abort) {
                await TransactAsync(store => {
                    var state = store.Authority;
                    if (state.OwnerId == hostId && state.TransitionId == transition) {
                        store.ClearTransition();
                    }
                    return Task.FromResult(true);
                }, deadline.Token);
            }
            await SynchronizeAsync(deadline.Token);
        } catch (Exception error) {
            logger.LogWarning("Prompt policy reconciliation needs a background retry for host {HostId}. Failure {FailureType}.",
                hostId, error.GetType().Name);
        }
    }

    public async Task StopAsync(CancellationToken token) {
        await serial.WaitAsync(token);
        try {
            stopping = true;
            Close();
            await PromptPolicyStore.RunAsync(factory, time, async store => {
                ValidateIdentity(store);
                var host = await store.Db.Set<PromptPolicyHostRecord>().SingleOrDefaultAsync(row => row.Id == hostId, token);
                if (host is not null && host.Epoch == store.Authority.Epoch) {
                    store.Db.Remove(host);
                }
                return true;
            }, token);
        } finally {
            serial.Release();
        }
    }

    public void Dispose() {
        Close();
        serial.Dispose();
    }
}

internal sealed class PromptPolicyRenewalService(PromptPolicyCoordinator coordinator,
    ILogger<PromptPolicyRenewalService> logger) : BackgroundService {
    private bool transition;
    private readonly Lock shutdown = new();
    private Task? stopping;

    public override async Task StartAsync(CancellationToken cancellationToken) {
        await RenewAsync(cancellationToken);
        await base.StartAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken) {
        while (!stoppingToken.IsCancellationRequested) {
            var interval = transition ? 250 : Random.Shared.Next(4500, 5501);
            await Task.Delay(interval, stoppingToken);
            await RenewAsync(stoppingToken);
        }
    }

    private async Task RenewAsync(CancellationToken token) {
        try {
            await coordinator.SynchronizeAsync(token);
            transition = coordinator.Closed;
        } catch (Exception error) when (!token.IsCancellationRequested) {
            transition = false;
            logger.LogWarning("Prompt policy renewal failed with {FailureType}. A valid local lease is required.", error.GetType().Name);
        }
    }

    public override Task StopAsync(CancellationToken cancellationToken) {
        lock (shutdown) {
            return stopping ??= CloseAsync(cancellationToken);
        }
    }

    private async Task CloseAsync(CancellationToken cancellationToken) {
        await base.StopAsync(cancellationToken);
        try {
            await coordinator.StopAsync(cancellationToken);
        } catch (Exception error) when (!cancellationToken.IsCancellationRequested) {
            logger.LogWarning("Failed to remove the closing host lease. Verify isolation before retirement. Failure {FailureType} in {Component}.",
                error.GetType().Name, error.TargetSite?.DeclaringType?.Name);
        }
    }
}
