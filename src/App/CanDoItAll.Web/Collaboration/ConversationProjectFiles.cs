using CanDoItAll.Modules.Collaboration;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.Workbench;

namespace CanDoItAll.Web.Collaboration;

internal sealed class ConversationProjectFiles(SharedProjectPortfolio projects, SharedProjectUploads uploads,
    IConversationAccounts accounts, IPrivateConversations conversations) {
    internal async Task<IReadOnlyList<SharedProjectSummary>> DestinationsAsync(string query, CancellationToken token) {
        var actor = await accounts.RequireCurrentAsync(token);
        var rows = await projects.SearchAsync(query.Trim(), token);
        if ((await accounts.RequireCurrentAsync(token)).UserId != actor.UserId) {
            throw new UnauthorizedAccessException();
        }
        return rows.Where(row => row.EffectiveFeatures.HasFlag(SharedProjectUploads.Required))
            .Take(CollaborationListWindow.Size).ToArray();
    }

    internal async Task<ConversationReference> AttachAsync(ConversationMembershipKey source, Guid projectId, Guid lifetimeId,
        string name, byte[] content, CancellationToken token) {
        var actor = await accounts.RequireCurrentAsync(token);
        async ValueTask AuthorizeAsync(CancellationToken current) {
            if (source.State != ConversationMembership.Active ||
                (await conversations.OpenAsync(source.ConversationId, token: current))?.Summary.MembershipKey != source ||
                (await accounts.RequireCurrentAsync(current)).UserId != actor.UserId) {
                throw new UnauthorizedAccessException();
            }
        }

        await AuthorizeAsync(token);
        var target = await projects.RequireProjectAsync(projectId, token);
        if (target.LifetimeId != lifetimeId || !target.EffectiveFeatures.HasFlag(SharedProjectUploads.Required)) {
            throw new ConversationRejectedException("Select an available project with file editing permission.");
        }
        var node = await uploads.AttachAsync(projectId, lifetimeId, name, content, AuthorizeAsync, token);
        return new(ConversationTargetKind.File, node, projectId, lifetimeId);
    }
}
