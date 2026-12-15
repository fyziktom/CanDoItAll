using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Modules.SchedulerPlanner;
using CanDoItAll.Modules.Workspace.ApiAccess;
using Microsoft.Extensions.Options;

namespace CanDoItAll.Web.Collaboration;

internal sealed class SharedSchedulerMandates(SharedProjectWebSession session, IApiUserStore accounts, ApiSessionService sessions,
    IOptions<WorkspaceHostingOptions> hosting, TimeProvider clock) : ISchedulerMandatePolicy {
    private static bool CanOperate(IReadOnlyList<string> scopes) =>
        AccountResourceAccess.CanOperateAcrossProjects(scopes, AccountResourceKind.Workflow) &&
        AccountResourceAccess.CanOperateAcrossProjects(scopes, AccountResourceKind.Process);

    private async Task<ApiTokenRecord> RequireCredentialAsync(CancellationToken token) {
        var (credential, account) = await session.RequireBrowserSessionAsync(token);
        if (!account.IsAdministrator && !CanOperate(account.Scopes)) {
            throw new UnauthorizedAccessException("Scheduling requires current workflow and process operator access.");
        }
        return credential;
    }

    public async Task RequireOperatorAsync(CancellationToken token) {
        await RequireCredentialAsync(token);
    }

    public async Task<SchedulerMandate> AuthorizeAsync(SchedulerPlan plan, CancellationToken token) {
        var credential = await RequireCredentialAsync(token);
        if (SchedulerFireSnapshot.ParseAuthority(plan.StructureAuthorityJson) is not {
                Channel: WorkflowStructureAuthorityChannel.LocalOperator, OperatorSurface: WorkflowStructureOperatorSurface.UserInterface
            } authority || authority.DatabaseProfileId != hosting.Value.ProfileId ||
            plan.TargetKind == SchedulerPlanTargetKind.Workflow && plan.TargetVersionId is null) {
            throw new SchedulerPlanValidationException("Review the target and save this schedule before authorizing background runs.");
        }
        return new(hosting.Value.InstanceId, hosting.Value.ProfileId, plan.Id, plan.DefinitionRevision, credential.UserId,
            credential.AuthenticationRevision, credential.UserId is null ? sessions.AdministratorGeneration : null, clock.GetUtcNow());
    }

    public async Task<bool> IsCurrentAsync(SchedulerMandate mandate, CancellationToken token) {
        if (mandate.InstanceId != hosting.Value.InstanceId || mandate.ProfileId != hosting.Value.ProfileId) {
            return false;
        }
        if (mandate.AccountId is not { } id) {
            return mandate.AuthenticationRevision is null && mandate.AdministratorGeneration == sessions.AdministratorGeneration;
        }
        var user = (await accounts.ReadAsync(token)).SingleOrDefault(row => row.Id == id);
        return user is { CanSignIn: true } && mandate.AdministratorGeneration is null &&
            user.AuthenticationRevision == mandate.AuthenticationRevision && CanOperate(user.AllowedScopes);
    }
}
