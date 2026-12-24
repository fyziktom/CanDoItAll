using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Modules.AgentFramework;
using Microsoft.Extensions.DependencyInjection;

namespace CanDoItAll.Tests.Integration.AgentFramework;

[Trait("Category", "HostPlatform")]
public sealed class AgentCatalogOperationsIntegrationTests {
    [Fact]
    public async Task Real_operations_respect_initial_data_and_repair_then_reload() {
        var repair = new RecordingRepair();
        await using var host = await AgentUiAdapterTestHost.CreateAsync(services =>
            services.AddSingleton<IAgentFrameworkOrganizationCatalogRepairService>(repair));
        await using var scope = host.App.Services.CreateAsyncScope();
        var operations = Assert.IsType<AgentCatalogOperations>(scope.ServiceProvider.GetRequiredService<IAgentCatalogOperations>());
        var empty = await operations.LoadAsync(new(Repair: true, Agents: [], Providers: [], Teams: []));
        Assert.Equal(1, repair.Reads);
        Assert.Empty(empty.Agents);
        Assert.Empty(empty.Teams);
        Assert.Empty(empty.PrivateProviderById);
        var workspace = scope.ServiceProvider.GetRequiredService<IAgentFrameworkWorkspaceService>();
        var templateId = await workspace.SaveAgentAsync(new() { Name = "Local authoring template", IsTemplate = true });
        var loaded = await operations.LoadAsync(new(Repair: false));
        Assert.Equal(1, repair.Reads);
        Assert.Contains(loaded.Agents, agent => agent.Id == templateId && agent.IsTemplate);
        Assert.Equal((await workspace.ListAgentsAsync(true)).Select(agent => agent.Id), loaded.Agents.Select(agent => agent.Id));
        Assert.DoesNotContain(await workspace.ListAgentsAsync(false), agent => agent.Id == templateId);
    }

    [Fact]
    public async Task Real_operations_update_and_delete_only_the_selected_team() {
        await using var host = await AgentUiAdapterTestHost.CreateAsync();
        await using var scope = host.App.Services.CreateAsyncScope();
        var workspace = scope.ServiceProvider.GetRequiredService<IAgentFrameworkWorkspaceService>();
        var agent = (await workspace.ListAgentsAsync(false)).First();
        var target = await workspace.SaveAgentTeamAsync(new AgentTeamEditorModel { Name = "Catalog seam target" });
        var other = await workspace.SaveAgentTeamAsync(new AgentTeamEditorModel { Name = "Catalog seam survivor" });
        var operations = scope.ServiceProvider.GetRequiredService<IAgentCatalogOperations>();
        var original = (await workspace.ListAgentTeamsAsync()).Single(team => team.Id == target);
        await operations.UpdateMembersAsync(target, [agent.Id], original.UpdatedAtUtc);
        var updated = (await workspace.ListAgentTeamsAsync()).Single(team => team.Id == target);
        Assert.Equal([agent.Id], updated.AgentIds);
        await operations.DeleteTeamAsync(target, updated.UpdatedAtUtc);
        var teams = await workspace.ListAgentTeamsAsync();
        Assert.DoesNotContain(teams, team => team.Id == target);
        Assert.Contains(teams, team => team.Id == other);
    }

    private sealed class RecordingRepair : IAgentFrameworkOrganizationCatalogRepairService {
        public int Reads { get; private set; }
        public Task EnsureCurrentOrganizationCatalogAsync(CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("Reading the catalog must not reset managed provider selections.");

        public Task ImportLegacyOrganizationCatalogAsync(CancellationToken cancellationToken = default) {
            Reads++;
            return Task.CompletedTask;
        }
    }

}
