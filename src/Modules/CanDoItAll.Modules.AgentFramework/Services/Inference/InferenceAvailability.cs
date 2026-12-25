using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Providers;
using CanDoItAll.Editing;
using CanDoItAll.Infrastructure.Persistence;
using CanDoItAll.Modules.Workspace.ApiAccess;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace CanDoItAll.Modules.AgentFramework;

internal sealed record InferenceObservationKey(DatabaseRuntimeSnapshot Database, string Scope, long Network,
    ProviderRuntimeKey Provider, bool IsPrivate, AgentProviderOperationKind Operation, string Model, string? Variant);

internal sealed class InferenceExecutionPolicy(InferenceNetwork network, TimeProvider clock, InferenceChecks checks,
    IDatabaseRuntimeState database) : IInferenceExecutionPolicy {
    public bool OfflineRequired => network.OfflineRequired;

    public bool Allows(ProviderProfile profile, AgentProviderOperationKind operation, string model, string? variant = null) {
        if (!OfflineRequired) {
            return true;
        }
        if (!profile.IsEnabled || profile.IsSourceManaged || !LocalEndpoint(profile.BaseUrl)) {
            return false;
        }
        if (operation == AgentProviderOperationKind.ListModels) {
            return true;
        }
        if (!InferenceServices.IsInference(operation)) {
            return false;
        }
        var placement = InferencePlacement.Describe(profile, operation, model, variant is "" ? null : variant, clock.GetUtcNow());
        return placement is { InternetRequirement: InferenceInternet.VerifiedOffline, State: not InferenceState.Unavailable } &&
            !checks.KnownRemote(database.GetSnapshot(), network.Generation, profile, model);
    }

    internal static bool LocalEndpoint(string endpoint) {
        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http") ||
            uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0) {
            return false;
        }
        if (!IPAddress.TryParse(uri.DnsSafeHost, out var address)) {
            return uri.Host == "localhost";
        }
        if (IPAddress.IsLoopback(address)) {
            return true;
        }
        var bytes = address.GetAddressBytes();
        return address.AddressFamily == AddressFamily.InterNetworkV6 ? address.IsIPv6UniqueLocal :
            bytes is [10, ..] or [192, 168, ..] or [172, >= 16 and <= 31, ..];
    }
}

internal sealed class InferenceChecks(TimeProvider clock, ILogger<InferenceChecks> logger) : IDisposable {
    private readonly ConcurrentDictionary<InferenceObservationKey, Lazy<Task<InferenceReadiness>>> observations = new();
    private readonly SemaphoreSlim capacity = new(4);
    private readonly CancellationTokenSource shutdown = new();

    public bool KnownRemote(DatabaseRuntimeSnapshot database, long network, ProviderProfile profile, string model) {
        if (profile.Kind != ProviderKind.Ollama || observations.IsEmpty) {
            return false;
        }
        var provider = ProviderRuntimeDescriptor.FromProfile(profile, secretReferenceIdentity: profile.ApiKeyEnvironmentVariable).Key;
        return observations.Any(entry => entry.Key.Network == network && entry.Key.Database == database &&
            entry.Key.Provider == provider && entry.Key.Model == model &&
            Current(entry.Key)?.InternetRequirement == InferenceInternet.Required);
    }

    public InferenceReadiness? Current(InferenceObservationKey key) {
        if (observations.TryGetValue(key, out var read) && read.IsValueCreated && read.Value.IsCompletedSuccessfully) {
            var status = read.Value.Result;
            if (status.ExpiresAtUtc > clock.GetUtcNow()) {
                return status;
            }
            observations.TryRemove(new(key, read));
        }
        return null;
    }

    public void ObserveSuccess(InferenceObservationKey key, InferenceReadiness baseline) {
        if (observations.Count >= 512 && !observations.ContainsKey(key)) {
            foreach (var entry in observations.Keys) {
                Current(entry);
            }
            if (observations.Count >= 512) {
                return;
            }
        }
        var now = clock.GetUtcNow();
        var observed = Task.FromResult(baseline with {
            State = InferenceState.Ready, Reason = "Recent operation completed",
            CheckedAtUtc = now, ExpiresAtUtc = now.AddSeconds(60)
        });
        var read = new Lazy<Task<InferenceReadiness>>(() => observed);
        _ = read.Value;
        observations[key] = read;
    }

    public Task<InferenceReadiness> GetAsync(InferenceObservationKey key, InferenceReadiness baseline,
        IInferenceReadinessProbe probe, ProviderProfile profile, OfflineVerification verification, CancellationToken token) {
        token.ThrowIfCancellationRequested();
        if (Current(key) is { } current) {
            return Task.FromResult(current);
        }
        if (observations.Count >= 512) {
            foreach (var entry in observations.Keys) {
                Current(entry);
            }
            if (observations.Count >= 512 && !observations.ContainsKey(key)) {
                return Task.FromResult(baseline with { State = InferenceState.Limited, Reason = "Availability check capacity reached" });
            }
        }
        var read = observations.GetOrAdd(key, _ => new(() => ProbeAsync(probe, baseline, profile, verification)));
        return read.Value.WaitAsync(token);
    }

    private async Task<InferenceReadiness> ProbeAsync(IInferenceReadinessProbe probe, InferenceReadiness baseline,
        ProviderProfile profile, OfflineVerification verification) {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(3), clock);
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(shutdown.Token, deadline.Token);
        InferenceProbeResult result;
        try {
            await capacity.WaitAsync(lifetime.Token);
            try {
                result = await probe.ReadAsync(profile, verification, lifetime.Token);
            } finally {
                capacity.Release();
            }
        } catch (InferenceProbeFailure exception) {
            result = exception.Result;
        } catch (OperationCanceledException) when (deadline.IsCancellationRequested) {
            result = new(InferenceState.Unavailable, "Check timed out");
        } catch (HttpRequestException exception) {
            result = new(InferenceState.Unavailable, exception.HttpRequestError == HttpRequestError.SecureConnectionError
                ? "Certificate or secure connection failed" : "Service could not be reached");
        } catch (Exception exception) when (exception is JsonException or InvalidOperationException or KeyNotFoundException or IOException or ArgumentException) {
            logger.LogWarning("Availability metadata rejected for {ProviderId} and {Operation} ({FailureType})",
                profile.Id, verification.Operation, exception.GetType().Name);
            result = new(InferenceState.Limited, "Could not verify the requested operation");
        }
        var now = clock.GetUtcNow();
        var duration = TimeSpan.FromSeconds(result.State == InferenceState.Ready ? 60 : 15);
        if (result.RetryAfter is { } retry && retry > duration) {
            duration = retry < DateTimeOffset.MaxValue - now ? retry : DateTimeOffset.MaxValue - now;
        }
        return baseline with {
            Location = result.Remote ? InferenceLocation.Remote : baseline.Location,
            InternetRequirement = result.Remote ? InferenceInternet.Required : baseline.InternetRequirement,
            State = result.State,
            Reason = result.Reason,
            CheckedAtUtc = now,
            ExpiresAtUtc = now + duration
        };
    }

    public void Dispose() {
        shutdown.Cancel();
        shutdown.Dispose();
    }
}

internal sealed class InferenceAvailability(
    IProviderRuntimeProfileSource profiles,
    IEnumerable<IInferenceReadinessProbe> probes,
    IDatabaseRuntimeState database,
    InferenceNetwork network,
    InferenceChecks checks,
    TimeProvider clock,
    IHttpContextAccessor? context = null, IEditingUiAccess? editing = null) : IInferenceAvailability, IInferenceCatalog, IDisposable {
    private readonly string circuit = Guid.NewGuid().ToString("N");
    private readonly Dictionary<ProviderKind, IInferenceReadinessProbe> readers = probes.ToDictionary(probe => probe.Kind);
    private readonly ConcurrentDictionary<InferenceAudience, Selection> catalogs = new();
    private InferenceCatalogFilter filter;
    private event Action? PolicyChanged;

    public bool Offline => network.Offline;
    public bool Filtering => Offline || Filter != InferenceCatalogFilter.Automatic;
    public event Action? Changed {
        add {
            PolicyChanged += value;
            network.Changed += value;
        }
        remove {
            PolicyChanged -= value;
            network.Changed -= value;
        }
    }

    public InferenceCatalogFilter Filter {
        get => filter;
        set {
            if (!Enum.IsDefined(value)) {
                throw new ArgumentOutOfRangeException(nameof(value));
            }
            if (filter != value) {
                filter = value;
                PolicyChanged?.Invoke();
            }
        }
    }

    private InferenceObservationKey Key(ProviderProfile profile, AgentProviderOperationKind operation, string model, string? variant) {
        var principal = context?.HttpContext?.User;
        var registration = principal?.FindFirst(ApiManagedTokenClaims.TokenId)?.Value;
        var scope = principal?.Identity?.IsAuthenticated == true && !string.IsNullOrWhiteSpace(registration)
            ? string.Join("/", principal.FindFirst("iss")?.Value, registration)
            : circuit;
        return new(database.GetSnapshot(), scope, network.Generation,
            ProviderRuntimeDescriptor.FromProfile(profile, secretReferenceIdentity: profile.ApiKeyEnvironmentVariable).Key,
            profile.IsPrivateProvider, operation, model, variant);
    }

    public InferenceReadiness Inspect(ProviderProfile profile, AgentProviderOperationKind operation, string model, string? variant = null) {
        var baseline = InferencePlacement.Describe(profile, operation, model, variant, clock.GetUtcNow());
        if (baseline.State == InferenceState.Unavailable) {
            return baseline;
        }
        return checks.Current(Key(profile, operation, model, variant)) ?? baseline;
    }

    public void ObserveSuccess(ProviderProfile profile, AgentProviderOperationKind operation, string model, string? variant = null) {
        var baseline = InferencePlacement.Describe(profile, operation, model, variant, clock.GetUtcNow());
        if (baseline.State == InferenceState.Unavailable) {
            return;
        }
        var key = Key(profile, operation, model, variant);
        if (checks.Current(key) is { InternetRequirement: InferenceInternet.Required } remote) {
            baseline = remote;
        }
        checks.ObserveSuccess(key, baseline);
    }

    public async Task<InferenceReadiness> CheckAsync(ProviderProfile profile, AgentProviderOperationKind operation, string model,
        string? variant, CancellationToken token) {
        var key = Key(profile, operation, model, variant);
        var baseline = Inspect(profile, operation, model, variant);
        if (baseline.InternetRequirement != InferenceInternet.VerifiedOffline || baseline.State == InferenceState.Unavailable ||
            profile.IsSourceManaged || !readers.TryGetValue(profile.Kind, out var probe) || !InferenceExecutionPolicy.LocalEndpoint(profile.BaseUrl)) {
            return baseline;
        }
        var proof = InferenceDeployment.Read(profile.ConfigurationJson).Verified.Single(item =>
            item.Operation == operation && item.Model == model && item.Variant == variant);
        var result = await checks.GetAsync(key, baseline, probe, profile, proof, token);
        var latest = await profiles.GetProviderAsync(profile.Id, token);
        if (latest is null || Key(latest, operation, model, variant) != key) {
            return baseline with { State = InferenceState.Unknown, Reason = "Connection changed. Check again.", CheckedAtUtc = null, ExpiresAtUtc = null };
        }
        return result;
    }

    private async Task<EditingUiGrant?> OpenAsync(InferenceAudience audience, CancellationToken token) {
        if (editing is null) {
            return null;
        }
        var active = database.GetSnapshot();
        var scope = new EditingScope(EditingScopeKind.Dataset, active.ActiveProfileId ?? throw new UnauthorizedAccessException(), active.Generation);
        var owner = audience switch {
            InferenceAudience.Agents => EditingOwner.AgentDefinition,
            InferenceAudience.SimpleChats => EditingOwner.SimpleChatDefinition,
            InferenceAudience.Conversations => EditingOwner.SimpleChatConversation,
            InferenceAudience.Workflows => EditingOwner.WorkflowDefinition,
            _ => throw new ArgumentOutOfRangeException(nameof(audience))
        };
        return await editing.OpenAsync(new(scope, owner), token);
    }

    public async Task<IInferenceSelection> ReadAsync(CancellationToken cancellationToken, InferenceAudience audience = InferenceAudience.Agents) {
        using var grant = await OpenAsync(audience, cancellationToken);
        var catalog = await profiles.ListProvidersAsync(cancellationToken);
        if (grant is not null) {
            await editing!.ValidateAsync(grant, false, cancellationToken);
        }
        var selection = new Selection(this, catalog.ToDictionary(item => item.Id), grant?.PrincipalStamp);
        catalogs[audience] = selection;
        return selection;
    }

    public async Task RefreshAsync(CancellationToken cancellationToken) {
        foreach (var (audience, selection) in catalogs.ToArray()) {
            if (selection.Requests.IsEmpty) {
                continue;
            }
            using var grant = await OpenAsync(audience, cancellationToken);
            if (grant?.PrincipalStamp != selection.Principal) {
                throw new UnauthorizedAccessException("Reopen the catalog under your current identity.");
            }
            using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, grant?.Lifetime ?? default);
            foreach (var (request, id) in selection.Requests.Take(64)) {
                var profile = await profiles.GetProviderAsync(id, lifetime.Token);
                if (profile is null || Key(profile, request.Operation, request.Model, request.Variant) != request) {
                    continue;
                }
                if (grant is not null) {
                    await editing!.ValidateAsync(grant, false, lifetime.Token);
                }
                await CheckAsync(profile, request.Operation, request.Model, request.Variant, lifetime.Token);
            }
        }
        PolicyChanged?.Invoke();
    }

    private sealed class Selection(InferenceAvailability owner, Dictionary<Guid, ProviderProfile> catalog, string? principal) : IInferenceSelection {
        public string? Principal { get; } = principal;
        public ConcurrentDictionary<InferenceObservationKey, Guid> Requests { get; } = new();

        public bool Includes(Guid? providerId, AgentProviderOperationKind operation, string? model) {
            if (providerId is not { } id || !catalog.TryGetValue(id, out var profile)) {
                return false;
            }
            var target = string.IsNullOrWhiteSpace(model) ? InferenceServices.DefaultModel(profile, operation) : model;
            var result = owner.Inspect(profile, operation, target);
            var host = owner.Filter == InferenceCatalogFilter.Host;
            var offline = owner.Offline || owner.Filter == InferenceCatalogFilter.WithoutInternet;
            if ((host || offline) && result.InternetRequirement == InferenceInternet.VerifiedOffline &&
                result.State != InferenceState.Unavailable && (!host || result.Location == InferenceLocation.Host) &&
                !profile.IsSourceManaged && owner.readers.ContainsKey(profile.Kind)) {
                Requests.TryAdd(owner.Key(profile, operation, target, null), id);
            }
            return result.State != InferenceState.Unavailable &&
                result.Matches(owner.Filter == InferenceCatalogFilter.Private, host, offline, host || offline);
        }
    }

    public void Dispose() {
        catalogs.Clear();
        if (PolicyChanged is { } changed) {
            foreach (Action listener in changed.GetInvocationList()) {
                network.Changed -= listener;
            }
            PolicyChanged = null;
        }
    }
}
