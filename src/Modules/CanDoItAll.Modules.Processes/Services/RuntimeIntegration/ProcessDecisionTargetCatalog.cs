using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Processes.Contracts;
using CanDoItAll.Processes.Projections;

namespace CanDoItAll.Modules.Processes;

internal sealed class ProcessDecisionTargetCatalog(IProviderProfileRegistry? providers = null) : IProcessDecisionTargetCatalog {
    public async Task<IReadOnlyList<ProcessDecisionTarget>> ListAsync(CancellationToken cancellationToken) {
        if (providers is null) {
            return [];
        }
        var profiles = await providers.ListProvidersAsync(cancellationToken);
        return profiles.Where(profile => profile.IsEnabled && profile.Purpose == ProviderProfilePurpose.Chat)
            .OrderBy(profile => profile.Name, StringComparer.OrdinalIgnoreCase)
            .SelectMany(profile => DecisionModelPolicy.Targets(profile).Select(target => new ProcessDecisionTarget(
                profile.Id, profile.Name, target.Model, target.Protocol switch {
                    DecisionProtocol.Ollama => ProcessDecisionProtocol.Ollama,
                    DecisionProtocol.OpenAI => ProcessDecisionProtocol.OpenAI,
                    DecisionProtocol.StructuredChat => ProcessDecisionProtocol.StructuredChat,
                    _ => throw new InvalidOperationException("Unsupported process decision protocol.")
                }))).ToArray();
    }
}
