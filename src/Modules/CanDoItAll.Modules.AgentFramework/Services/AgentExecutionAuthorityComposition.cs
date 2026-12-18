using System.Security.Cryptography;
using System.Text;
using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Infrastructure.ControlPlane;

namespace CanDoItAll.Modules.AgentFramework;

/// <summary>
/// Canonical <see cref="IAgentExecutionAuthorityResolver"/> backed by durable
/// agent configuration and the current database profile. UI-published access
/// entries never grant authority here: every source kind with a canonical
/// rule owns a registered <see cref="IAgentExecutionSourceAuthorityProvider"/>
/// that re-derives scope and rights from stored configuration, and every
/// workspace-scope claim is validated against the canonical scope before
/// admission. Source kinds without a provider fail closed to a bounded
/// read-only sandbox and can never inherit an observed workspace scope. A UI
/// access hint may deny a turn early but can never select scope, grant read,
/// or grant mutation.
/// </summary>
internal sealed class CanonicalAgentExecutionAuthorityResolver : IAgentExecutionAuthorityResolver
{
    public const string CanonicalPolicyVersion = AgentExecutionAuthorityPolicyVersions.Canonical;
    public const string FailClosedSandboxPolicyVersion = AgentExecutionAuthorityPolicyVersions.FailClosedSandbox;

    private readonly ICanDoItAllAgentWorkspaceFactory workspaceFactory;
    private readonly IDatabaseProfileRuntimeAccessor databaseProfileRuntimeAccessor;
    private readonly IAgentExecutionProfileGenerationSource profileGenerationSource;
    private readonly TimeProvider timeProvider;
    private readonly IReadOnlyDictionary<string, IAgentExecutionSourceAuthorityProvider> providersBySourceKind;
    private readonly IAgentHistoricalCatalogReadStore? historicalCatalog;

    public CanonicalAgentExecutionAuthorityResolver(
        ICanDoItAllAgentWorkspaceFactory workspaceFactory,
        IDatabaseProfileRuntimeAccessor databaseProfileRuntimeAccessor,
        IAgentExecutionProfileGenerationSource profileGenerationSource,
        TimeProvider timeProvider,
        IEnumerable<IAgentExecutionSourceAuthorityProvider> sourceAuthorityProviders,
        IAgentCatalogReadLeaseStore? catalogReadLeases = null)
    {
        this.workspaceFactory = workspaceFactory ?? throw new ArgumentNullException(nameof(workspaceFactory));
        this.databaseProfileRuntimeAccessor = databaseProfileRuntimeAccessor ?? throw new ArgumentNullException(nameof(databaseProfileRuntimeAccessor));
        this.profileGenerationSource = profileGenerationSource ?? throw new ArgumentNullException(nameof(profileGenerationSource));
        this.timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        providersBySourceKind = BuildProviderRegistry(
            sourceAuthorityProviders ?? throw new ArgumentNullException(nameof(sourceAuthorityProviders)));
        historicalCatalog = catalogReadLeases as IAgentHistoricalCatalogReadStore;
    }

    private static Dictionary<string, IAgentExecutionSourceAuthorityProvider> BuildProviderRegistry(
        IEnumerable<IAgentExecutionSourceAuthorityProvider> providers)
    {
        var registry = new Dictionary<string, IAgentExecutionSourceAuthorityProvider>(StringComparer.Ordinal);
        foreach (var provider in providers)
        {
            ArgumentNullException.ThrowIfNull(provider);
            ArgumentException.ThrowIfNullOrWhiteSpace(provider.SourceKind);
            if (!registry.TryAdd(provider.SourceKind, provider))
            {
                throw new InvalidOperationException(
                    $"Duplicate execution authority provider for source kind '{provider.SourceKind}'.");
            }
        }

        return registry;
    }

    public async ValueTask<AgentExecutionAuthorityRecord> ResolveAsync(
        AgentExecutionAuthorityResolutionRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        EnsureCurrentGeneration(request.ExpectedDatabaseProfileGeneration);
        var currentProfile = databaseProfileRuntimeAccessor
            .ResolveCurrentProfile()
            .Profile;
        if (request.Revalidation is { } captured &&
                (captured.Source.SourceKind != request.SourceKind || captured.Source.SourceId != request.SourceId ||
                captured.Authority.AgentId != request.AgentId || captured.Authority.DatabaseProfileId != currentProfile.Id ||
                captured.Authority.DatabaseProfileGeneration != request.ExpectedDatabaseProfileGeneration ||
                captured.Authority.WorkspaceScope != request.ObservedWorkspaceScope ||
                captured.Authority.SourceProjectLifetime != request.ObservedProjectLifetime || request.UiAccessHint is not null)) {
            throw new AgentExecutionAuthorityMismatchException("The captured execution source does not match this authority revalidation.");
        }
        var agent = await ResolveActiveAgentAsync(request.AgentId, cancellationToken)
            .ConfigureAwait(false);
        EnsureCurrentGeneration(request.ExpectedDatabaseProfileGeneration);

        var decision = await ResolveSourceAuthorityAsync(
            request,
            agent,
            currentProfile.Id,
            cancellationToken)
            .ConfigureAwait(false);
        EnsureCurrentGeneration(request.ExpectedDatabaseProfileGeneration);

        if (request.Revalidation is { } original &&
                (decision.WorkspaceScope != original.Authority.WorkspaceScope ||
                decision.SourceProjectLifetime != original.Authority.SourceProjectLifetime)) {
            throw new AgentExecutionAuthorityMismatchException("Current source authority does not match the captured workspace scope and project lifetime.");
        }

        return new AgentExecutionAuthorityRecord(
            AgentExecutionAuthorityId.Create(),
            agent.Id,
            currentProfile.Id,
            request.ExpectedDatabaseProfileGeneration,
            decision.WorkspaceScope,
            decision.ReadAllowed,
            decision.MutationAllowed,
            decision.PolicyVersion,
            ComputePolicyFingerprint(
                agent.Id,
                request.SourceKind,
                request.SourceId,
                decision.WorkspaceScope,
                request.ExpectedDatabaseProfileGeneration,
                decision.ReadAllowed,
                decision.MutationAllowed,
                decision.PolicyVersion,
                decision.SourceProjectLifetime,
                decision.AllowedOperations),
            timeProvider.GetUtcNow(),
            allowedOperations: decision.AllowedOperations,
            schemaVersion: request.Revalidation?.Authority.EffectiveSchemaVersion ?? AgentExecutionAuthorityRecord.CurrentSchemaVersion,
            sourceProjectLifetime: decision.SourceProjectLifetime);
    }

    public ValueTask<AgentHistoricalReceiptReadPolicy> ObserveHistoricalReceiptReadAsync(
        AgentToolSessionObservation original, AgentHistoricalReceiptReadFence currentFence,
        CancellationToken cancellationToken = default)
        => CanonicalAgentHistoricalReceiptReadObserver.ObserveAsync(original, currentFence,
            () => MatchesHistoricalReadFence(currentFence), historicalCatalog,
            kind => providersBySourceKind.TryGetValue(kind, out var provider) ? provider.ResolveAsync : null, cancellationToken);

    private bool MatchesHistoricalReadFence(AgentHistoricalReceiptReadFence fence) {
        var generation = profileGenerationSource.GetGeneration();
        var current = databaseProfileRuntimeAccessor.ResolveCurrentProfile().Profile;
        return generation == fence.Profile.Generation && profileGenerationSource.GetGeneration() == generation &&
            current.Id == fence.Profile.ProfileId && current.Runtime.Fingerprint == fence.Profile.Fingerprint;
    }

    private async Task<AgentDefinition> ResolveActiveAgentAsync(
        Guid agentId,
        CancellationToken cancellationToken)
    {
        if (agentId == Guid.Empty)
        {
            throw new ArgumentException("An agent id is required.", nameof(agentId));
        }

        var agents = await workspaceFactory
            .GetOrganizationWorkspaceService()
            .ListAgentsAsync(includeTemplates: false, cancellationToken)
            .ConfigureAwait(false);
        var agent = agents.FirstOrDefault(item => item.Id == agentId);
        if (agent is null || agent.IsTemplate || agent.Status != AgentLifecycleStatus.Active)
        {
            throw new AgentExecutionAuthorityMismatchException(
                $"Agent '{agentId:N}' is not an active executable agent in the current profile.");
        }

        return agent;
    }

    private async ValueTask<AgentExecutionSourceAuthorityDecision> ResolveSourceAuthorityAsync(
        AgentExecutionAuthorityResolutionRequest request,
        AgentDefinition agent,
        Guid currentProfileId,
        CancellationToken cancellationToken)
    {
        // A UI access hint can deny a turn early, but it can never select a
        // scope, grant read, or grant mutation — those come only from the
        // source-keyed durable rules below.
        if (request.UiAccessHint is { } hint &&
            !hint.Permissions.HasFlag(AgentChatContextPermission.Read))
        {
            throw new AgentChatContextAccessDeniedException(agent.Id, default);
        }

        if (providersBySourceKind.TryGetValue(request.SourceKind.Value, out var provider))
        {
            var decision = await provider
                .ResolveAsync(
                    new AgentExecutionSourceAuthorityRequest(
                        agent,
                        request.SourceKind,
                        request.SourceId,
                        request.ObservedWorkspaceScope,
                        currentProfileId) {
                        Revalidation = request.Revalidation,
                        ObservedProjectLifetime = request.ObservedProjectLifetime
                    },
                    cancellationToken)
                .ConfigureAwait(false);
            // Fence the database profile generation again after the provider's
            // asynchronous lookup so a mid-resolution profile switch cannot
            // smuggle a stale decision into admission.
            EnsureCurrentGeneration(request.ExpectedDatabaseProfileGeneration);
            return decision;
        }

        // Unknown source kinds fail closed. A published workspace claim from a
        // source without a canonical rule is denied outright — it can never be
        // adopted or silently downgraded; without a claim the turn receives a
        // bounded read-only sandbox.
        if (request.ObservedWorkspaceScope is { } observedScope &&
                !(request.Revalidation is { } captured && captured.Authority.WorkspaceScope == WorkspaceScopeDescriptor.Sandbox))
        {
            throw new AgentExecutionAuthorityMismatchException(
                $"The source kind '{request.SourceKind.Value}' has no canonical authority rule for the published workspace scope '{observedScope.DisplayName}'.");
        }

        return new(WorkspaceScopeDescriptor.Sandbox, true, false, FailClosedSandboxPolicyVersion);
    }

    private void EnsureCurrentGeneration(DatabaseProfileGeneration expectedGeneration)
    {
        if (profileGenerationSource.GetGeneration() != expectedGeneration)
        {
            throw new InvalidOperationException(
                "The current database profile changed while execution authority was being resolved.");
        }
    }

    private static string ComputePolicyFingerprint(
        Guid agentId,
        AgentChatContextSourceKind sourceKind,
        AgentChatContextSourceId sourceId,
        WorkspaceScopeDescriptor scope,
        DatabaseProfileGeneration generation,
        bool readAllowed,
        bool mutationAllowed,
        string policyVersion,
        AgentProjectStructureLifetime? sourceProjectLifetime,
        IReadOnlyList<string> allowedOperations)
    {
        var payload = string.Join(
            '',
            agentId.ToString("N"),
            sourceKind.Value,
            sourceId.Value,
            scope.Kind.ToString(),
            scope.Key,
            generation.Value.ToString(),
            readAllowed ? "read" : "no-read",
            mutationAllowed ? "mutate" : "no-mutate",
            policyVersion);
        if (sourceProjectLifetime is { } lifetime) {
            payload = string.Join('\u001f', payload, lifetime.DatabaseProfileId.ToString("N"),
                lifetime.ProjectId.ToString("N"), lifetime.LifetimeId.ToString("N"));
        }
        if (allowedOperations.Count > 0) {
            payload += '\u001f' + System.Text.Json.JsonSerializer.Serialize(allowedOperations.Order(StringComparer.Ordinal));
        }
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payload)))
            .ToLowerInvariant();
    }
}
