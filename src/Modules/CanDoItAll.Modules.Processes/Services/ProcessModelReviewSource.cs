using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AppComponents.Navigation;
using CanDoItAll.Modules.AgentFramework;
using CanDoItAll.Modules.Processes.Pages;
using CanDoItAll.Processes.Application;
using CanDoItAll.Processes.Contracts;

namespace CanDoItAll.Modules.Processes;

public sealed class ProcessModelReviewSource(IProcessAuthoringStore store) : IProcessModelReviewSource {
    public async Task<IReadOnlyList<ProcessModelUse>> ReadGlobalAsync(Guid databaseProfileId, CancellationToken token) {
        var results = new List<ProcessModelUse>();
        foreach (var entry in await store.ListAsync(databaseProfileId, Guid.Empty, Guid.Empty, token)) {
            if (entry.Lifecycle == ProcessAuthoringLifecycle.Deleted) {
                continue;
            }
            var head = await store.ReadAsync(entry.Address, token);
            if (head is null || head.Revision != entry.Revision || head.PublishedId != entry.PublishedId) {
                throw new InvalidOperationException("Process changed during review.");
            }
            var key = entry.Address.DefinitionKey;
            var href = ProcessWorkspaceUrlCodec.Instance.Href(ProcessWorkspaceUrlCodec.WorkspacePath(null),
                new ProcessWorkspaceUrlState(DefinitionKey: key));
            results.AddRange(Describe(head.Content, head.Revision, head.Lifecycle == ProcessAuthoringLifecycle.Published, href));
            if (head.PublishedId is { } publicationId && entry.PublishedRevision != head.Revision &&
                head.Lifecycle == ProcessAuthoringLifecycle.Draft) {
                var published = await store.ReadPublicationAsync(publicationId, token);
                if (published is null || published.Address != entry.Address || published.Revision != entry.PublishedRevision) {
                    throw new InvalidOperationException("Published process changed during review.");
                }
                results.AddRange(Describe(published.Content, published.Revision, true, href));
            }
        }
        return results;
    }

    public static IEnumerable<ProcessModelUse> Describe(ProcessAuthoringContent content, long revision, bool published, string href) {
        var id = ProcessDefinitionCatalogProjectionService.CreateDefinitionId(new(content.Definition.Key)).Value;
        foreach (var step in content.Definition.Steps) {
            if (step.ModelDecision is not { } target) {
                continue;
            }
            var protocol = target.Protocol switch {
                ProcessDecisionProtocol.Ollama => DecisionProtocol.Ollama,
                ProcessDecisionProtocol.OpenAI => DecisionProtocol.OpenAI,
                ProcessDecisionProtocol.StructuredChat => DecisionProtocol.StructuredChat,
                _ => throw new InvalidOperationException("Unsupported process decision protocol.")
            };
            yield return new(id, $"{content.Definition.DisplayName} / {step.Title}", step.Key, href,
                new(target.ProviderProfileId, target.Model, protocol), revision, published);
        }
    }
}
