using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Modules.CrmHr;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.Modules.Workspace.ApiAccess;

namespace CanDoItAll.Web.Collaboration;

internal delegate Task<SharedProjectSummary> SharedStructureScope(Guid projectId, CancellationToken token);

internal sealed class SharedStructureReader(SharedProjectPortfolio portfolio, SharedProjectStructure structure,
    SharedProjectWebSession session, ICanonicalRuntimeDatabase database, SharedProjectFileAccess files,
    IAiTechnicalAgentBridge agents, IApiUserStore accounts, SharedProjectUploads uploads) {

    public async Task<ProjectStructureMemberAccess> ObserveAsync(Guid projectId, ProjectStructureMemberAccess? previous, CancellationToken token) {
        var actor = await session.RequireAccountAsync(token);
        var project = await portfolio.RequireProjectAsync(projectId, token);
        token.ThrowIfCancellationRequested();
        var admission = new ProjectWriteAdmission(database.Profile.Profile.Id, project.Id, project.LifetimeId);
        if (previous is { Active: true } current && current.Project == admission && current.Features == project.EffectiveFeatures &&
            await current.HasCurrentFilesAsync(files, token)) {
            return current;
        }
        token.ThrowIfCancellationRequested();
        previous?.Retire();
        var scopes = actor.Scopes;
        return new(portfolio, structure, admission, project.EffectiveFeatures, scopes.Contains(ApiAccessScopeNames.ReadAgents) || scopes.Contains(ApiAccessScopeNames.ReadLlmChats),
            scopes.Contains(ApiAccessScopeNames.OperateSharedWorkspace) && scopes.Contains(ApiAccessScopeNames.ReadCrmHr) && scopes.Contains(ApiAccessScopeNames.WriteCrmHr),
            uploads, (persons, parties, cancellation) => ReadTargetsAsync(admission, persons, parties, cancellation)) {
            OpenFiles = project.EffectiveFeatures.HasFlag(ProjectWorkspaceFeatures.Files)
                ? () => SharedResourceFileProvider.OpenSession([new(project, portfolio, files)])
                : null,
            AttachmentDownload = node => SharedWebEndpoints.AttachmentUrl(admission.ProjectId, admission.LifetimeId, node)
        };
    }

    private async Task<ProjectStructureTargets> ReadTargetsAsync(ProjectWriteAdmission project, IReadOnlyCollection<Guid> persons,
        IReadOnlyCollection<Guid> parties, CancellationToken token) {
        var actor = await session.RequireAccountAsync(token);
        var account = (await accounts.ReadAsync(token)).SingleOrDefault(a => a.Id == actor.UserId && a.CanSignIn)
            ?? throw new UnauthorizedAccessException();
        HashSet<Guid> Direct(AccountResourceKind kind) => AccountResourceAccess.ModuleRights(actor.Scopes, kind).HasFlag(AccountResourceRights.Read)
            ? account.ResourceGrants.Where(g => g.Kind == kind && g.ProfileId == project.DatabaseProfileId && g.Rights.HasFlag(AccountResourceRights.Read))
                .Select(g => g.ResourceId).ToHashSet() : [];
        var people = persons.ToHashSet();
        if (people.Count > 0 && !actor.Scopes.Contains(ApiAccessScopeNames.ReadCrmHr)) {
            var names = await portfolio.ReadGrantedAssigneesAsync(project, persons, token);
            people.IntersectWith(names.Keys);
        }
        HashSet<Guid> allowedParties = [];
        var assigned = Direct(AccountResourceKind.Agent);
        if (parties.Count > 0 && assigned.Count > 0) {
            var bindings = await agents.GetDirectorySummariesAsync(parties.ToArray(), token);
            foreach (var (partyId, binding) in bindings) {
                if (binding.BindingStatus == AiResourceBindingStatus.Bound && binding.TechnicalAgentId is { } id && assigned.Contains(id)) {
                    allowedParties.Add(partyId);
                }
            }
        }
        return new(people, allowedParties, Direct(AccountResourceKind.Workflow), Direct(AccountResourceKind.Process));
    }
}
