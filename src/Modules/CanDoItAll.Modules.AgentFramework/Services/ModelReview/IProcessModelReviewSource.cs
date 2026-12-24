using CanDoItAll.AgentFramework.Models;

namespace CanDoItAll.Modules.AgentFramework;

public sealed record ProcessModelUse(Guid Definition, string Name, string Step, string Href, DecisionTarget Target,
    long Revision, bool Published);

public interface IProcessModelReviewSource {
    Task<IReadOnlyList<ProcessModelUse>> ReadGlobalAsync(Guid databaseProfileId, CancellationToken token);
}
