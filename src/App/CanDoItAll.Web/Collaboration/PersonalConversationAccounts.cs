using System.Security.Claims;
using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Infrastructure.Persistence;
using CanDoItAll.Modules.Collaboration;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Web.Api;
using CanDoItAll.Web.Infrastructure;
using Microsoft.Extensions.Options;

namespace CanDoItAll.Web.Collaboration;

internal sealed class PersonalConversationAccounts(IInteractiveAccessPrincipalProvider interactive,
    IHttpContextAccessor http, IOptions<WorkspaceHostingOptions> hosting, ICanonicalRuntimeDatabase database,
    IDatabaseRuntimeState runtime)
    : IConversationAccounts, ISharedProjectSession {
    private static readonly ConversationPerson Owner = new(new("ffffffff-ffff-ffff-ffff-fffffffffffe"), "Local operator");
    private readonly DatabaseRuntimeSnapshot activation = new(
        database.Profile.Profile.Id, database.Profile.Profile.Runtime.Fingerprint, database.Generation);

    public bool IsPersonal => true;

    public async Task<ConversationPerson> RequireCurrentAsync(CancellationToken token = default) {
        token.ThrowIfCancellationRequested();
        if (hosting.Value.Mode != WorkspaceHostingMode.Personal || !hosting.Value.IsValid() ||
            !interactive.IsAvailable || http.HttpContext?.GetEndpoint()?.Metadata.GetMetadata<ApiPermissionMetadata>() is not null ||
            http.HttpContext?.Request.Path.StartsWithSegments("/api") == true ||
            await interactive.TryGetTrustedLocalOperatorAsync(token) is not { } principal ||
            principal.Identity?.AuthenticationType != LocalOperatorAuthenticationStateProvider.AuthenticationType ||
            principal.FindFirstValue(ClaimTypes.NameIdentifier) != LocalOperatorAuthenticationStateProvider.ActorId ||
            activation.ActiveProfileId == Guid.Empty || runtime.GetSnapshot() != activation ||
            database.Profile.Profile.Id != activation.ActiveProfileId || database.Generation != activation.Generation ||
            database.Profile.Profile.Runtime.Fingerprint != activation.ActiveFingerprint) {
            throw new UnauthorizedAccessException("Private conversations require the current trusted local workspace.");
        }
        return Owner;
    }

    public async Task<ConversationPerson?> FindAsync(Guid userId, CancellationToken token = default) {
        var actor = await RequireCurrentAsync(token);
        return actor.UserId == userId ? actor : null;
    }

    public async Task<IReadOnlyList<ConversationPerson>> SearchAsync(string query, CancellationToken token = default) {
        await RequireCurrentAsync(token);
        return [];
    }

    async Task<SharedProjectActor> ISharedProjectSession.RequireCurrentAsync(CancellationToken cancellationToken) {
        await RequireCurrentAsync(cancellationToken);
        // Personal projects have no membership rows. Only the conversation's private portfolio uses this access level.
        return new SharedProjectActor.Administrator();
    }

    public async Task<ProjectWorkspaceFeatures> GetAccountFeaturesAsync(Guid accountId, CancellationToken cancellationToken) =>
        await IsActiveAccountAsync(accountId, cancellationToken) ? ProjectWorkspaceAccess.All : ProjectWorkspaceFeatures.None;

    public async Task<bool> IsActiveAccountAsync(Guid accountId, CancellationToken cancellationToken) =>
        (await RequireCurrentAsync(cancellationToken)).UserId == accountId;
}
