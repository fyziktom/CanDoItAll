using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.Workspace.ApiAccess;

namespace CanDoItAll.Web.Collaboration;

internal sealed record SharedRosterMember(Guid AccountId, string Name, ProjectMemberRole Role);

internal sealed class SharedProjectRoster(SharedProjectPortfolio portfolio, IApiUserStore accounts) {
    internal async Task<IReadOnlyList<SharedRosterMember>> ListAsync(SharedProjectSummary project, CancellationToken token) {
        var members = await portfolio.MembersAsync(project.Id, project.LifetimeId, token);
        if (members.Count == 0) {
            return [];
        }
        var names = (await accounts.ReadAsync(token)).ToDictionary(account => account.Id, account => account.DisplayName);
        return members.Select(member => new SharedRosterMember(member.AccountId,
            names.GetValueOrDefault(member.AccountId) ?? "Removed account", member.Role)).ToArray();
    }

    internal async Task<Guid?> ResolveAsync(SharedProjectSummary project, string input, CancellationToken token) {
        if (Guid.TryParse(input, out var id)) {
            return id;
        }
        var current = await portfolio.ListAsync(token);
        if (!current.Any(item => item.Id == project.Id && item.LifetimeId == project.LifetimeId && item.Role == ProjectMemberRole.Manager)) {
            throw new UnauthorizedAccessException();
        }
        string name;
        try {
            name = ApiIdentityRules.NormalizeUserName(input);
        } catch (ArgumentException) {
            return null;
        }
        return (await accounts.ReadAsync(token)).SingleOrDefault(account => account.Enabled && account.NormalizedUserName == name)?.Id;
    }
}
