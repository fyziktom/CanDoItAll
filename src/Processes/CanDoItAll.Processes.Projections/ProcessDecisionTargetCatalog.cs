using CanDoItAll.Processes.Contracts;

namespace CanDoItAll.Processes.Projections;

public sealed record ProcessDecisionTarget(Guid ProfileId, string ProfileName, string Model, ProcessDecisionProtocol Protocol);

public interface IProcessDecisionTargetCatalog {
    Task<IReadOnlyList<ProcessDecisionTarget>> ListAsync(CancellationToken cancellationToken);
}
