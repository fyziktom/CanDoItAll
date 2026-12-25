using CanDoItAll.AgentFramework.UI.Catalog;
using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;
using IProviderRuntimeAdministrationService = CanDoItAll.Modules.AgentFramework.ProviderManagement.IProviderRuntimeAdministrationService;

namespace CanDoItAll.Modules.AgentFramework;

public sealed record AgentCatalogLoadRequest(
    bool Repair,
    IReadOnlyList<AgentDefinition>? Agents = null,
    IReadOnlyList<ProviderProfile>? Providers = null,
    IReadOnlyList<AgentTeamDefinition>? Teams = null);

public interface IAgentCatalogOperations {
    Task<AgentCatalogSnapshot> LoadAsync(AgentCatalogLoadRequest request, CancellationToken cancellationToken = default);
    Task<AgentTeamDefinition> ReadTeamAsync(Guid teamId, CancellationToken cancellationToken = default)
        => throw new NotSupportedException("This catalog owner does not support a current Team authoring read.");
    Task DeleteTeamAsync(Guid teamId, CancellationToken cancellationToken = default);
    Task UpdateMembersAsync(Guid teamId, IReadOnlyList<Guid> agentIds, CancellationToken cancellationToken = default);
    Task DeleteTeamAsync(Guid teamId, DateTimeOffset expectedUpdatedAtUtc, CancellationToken cancellationToken = default)
        => throw new NotSupportedException("This catalog owner does not support conditional team deletion.");
    Task UpdateMembersAsync(Guid teamId, IReadOnlyList<Guid> agentIds, DateTimeOffset expectedUpdatedAtUtc, CancellationToken cancellationToken = default)
        => throw new NotSupportedException("This catalog owner does not support conditional membership replacement.");
}

public sealed class AgentCatalogOperations(
    IAgentFrameworkWorkspaceService workspace,
    IProviderRuntimeAdministrationService providers,
    IAgentFrameworkOrganizationCatalogRepairService repair,
    IInferenceCatalog? availability = null) : IAgentCatalogOperations {
    public async Task<AgentTeamDefinition> ReadTeamAsync(Guid teamId, CancellationToken cancellationToken = default)
        => (await workspace.ListAgentTeamsAsync(cancellationToken)).Single(team => team.Id == teamId);

    public async Task<AgentCatalogSnapshot> LoadAsync(AgentCatalogLoadRequest request, CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Repair) {
            await repair.ImportLegacyOrganizationCatalogAsync(cancellationToken);
        }
        var agentsTask = request.Agents is null
            ? workspace.ListAgentsAsync(includeTemplates: true, cancellationToken)
            : Task.FromResult(request.Agents);
        var providersTask = request.Providers is null
            ? providers.ListProvidersAsync(cancellationToken)
            : Task.FromResult(request.Providers);
        var teamsTask = request.Teams is null
            ? workspace.ListAgentTeamsAsync(cancellationToken)
            : Task.FromResult(request.Teams);
        await Task.WhenAll(agentsTask, providersTask, teamsTask);
        var agents = await agentsTask;
        var teams = await teamsTask;
        if (availability is { Filtering: true }) {
            var selection = await availability.ReadAsync(cancellationToken);
            agents = agents.Where(agent => !agent.IsTemplate && agent.Status == AgentLifecycleStatus.Active &&
                selection.Includes(agent.ProviderProfileId, AgentProviderOperationKind.CompleteChat, agent.Model)).ToArray();
            var visible = agents.Select(agent => agent.Id).ToHashSet();
            teams = teams.Where(team => team.AgentIds.Count != 0 && team.AgentIds.All(visible.Contains)).ToArray();
        }
        return new(agents.ToArray(), teams.ToArray(),
            (await providersTask).ToDictionary(provider => provider.Id, provider => provider.IsPrivateProvider));
    }

    public Task DeleteTeamAsync(Guid teamId, CancellationToken cancellationToken = default)
        => workspace.DeleteAgentTeamAsync(teamId, cancellationToken);

    public Task UpdateMembersAsync(Guid teamId, IReadOnlyList<Guid> agentIds, CancellationToken cancellationToken = default)
        => workspace.UpdateAgentTeamMembersAsync(teamId, agentIds, cancellationToken);

    public Task DeleteTeamAsync(Guid teamId, DateTimeOffset expectedUpdatedAtUtc, CancellationToken cancellationToken = default)
        => workspace.DeleteAgentTeamAsync(teamId, expectedUpdatedAtUtc, cancellationToken);

    public Task UpdateMembersAsync(Guid teamId, IReadOnlyList<Guid> agentIds, DateTimeOffset expectedUpdatedAtUtc, CancellationToken cancellationToken = default)
        => workspace.UpdateAgentTeamMembersAsync(teamId, agentIds, expectedUpdatedAtUtc, cancellationToken);
}
