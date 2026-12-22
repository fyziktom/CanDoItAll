using CanDoItAll.SharedKernel;
using System.Text.Json;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Workflows.Abstractions;
using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Modules.Workspace.ApiAccess;
using Microsoft.Extensions.Options;

namespace CanDoItAll.Web.Collaboration;

internal sealed class SharedWorkflowAccountPolicy(IApiTokenRegistry credentials, ApiSessionService sessions, IApiUserStore accounts,
    IOptions<WorkspaceHostingOptions> hosting) : IWorkflowAccountExecutionPolicy {
    public async ValueTask RequireAsync(WorkflowAccountAuthority account, WorkflowDefinition definition, CancellationToken token) {
        if (account.InstanceId != hosting.Value.InstanceId || account.ProfileId != hosting.Value.ProfileId ||
                !SharedWorkflowExecution.IsSupported(definition)) { throw new UnauthorizedAccessException(); }
        var credential = await credentials.FindAsync(account.SessionId, token);
        if (credential is null || (await sessions.ResolveWebIdentityAsync(credential, token))?.UserId != account.AccountId) {
            throw new UnauthorizedAccessException();
        }
        var user = (await accounts.ReadAsync(token)).SingleOrDefault(row => row.Id == account.AccountId && row.CanSignIn);
        if (user is null || user.AuthenticationRevision != credential.AuthenticationRevision ||
                !AccountResourceAccess.Rights(user, account.ProfileId, AccountResourceKind.Workflow, definition.Id.Value).HasFlag(AccountResourceRights.Execute) ||
                account.ProcessDefinitionId is { } process && !AccountResourceAccess.Rights(user, account.ProfileId, AccountResourceKind.Process, process).HasFlag(AccountResourceRights.Execute)) {
            throw new UnauthorizedAccessException();
        }
    }
}

internal sealed class SharedWorkflowExecution(SharedRunCosts costs, SharedProjectWebSession session, SharedResourceAuthorization grants, IWorkflowCatalogService definitions,
    IWorkflowLaunchService launcher, IWorkflowAccountExecutionPolicy access, IOptions<WorkspaceHostingOptions> hosting) {
    internal static bool IsSupported(WorkflowDefinition definition) => definition.Status == WorkflowLifecycleStatus.Active &&
        definition.Graph.Nodes.All(node => node.Kind is WorkflowNodeKind.Start or WorkflowNodeKind.End or WorkflowNodeKind.LlmCall &&
            node.Settings is { ExecutorId: null, AgentId: null, SubworkflowId: null, ExternalRequestKind: null, Decision: null } &&
            (node.Kind == WorkflowNodeKind.LlmCall || node.Settings.ComponentId is null));

    internal async Task<WorkflowRunSnapshot> StartAsync(WorkflowCatalogItem item, string input, Guid intent, CancellationToken token, ProjectCostScope? costScope = null) {
        if (intent == Guid.Empty || input.Length > 8000) { throw new ArgumentException("Invalid workflow input."); }
        var (user, credential) = await session.RequireBrowserBindingAsync(token);
        var actor = new WorkflowAccountAuthority(hosting.Value.InstanceId, grants.ProfileId, user, credential) { CostScope = costScope };
        if (!(await grants.ReadAsync(AccountResourceKind.Workflow, token)).Has(item.Id.Value, AccountResourceRights.Execute)) {
            throw new UnauthorizedAccessException();
        }
        var detail = await definitions.GetDefinitionAsync(item.Id, item.VersionId, token) ?? throw new UnauthorizedAccessException();
        await access.RequireAsync(actor, detail.Definition, token);
        await costs.RequireAsync(costScope, user, token);
        var origin = new WorkflowLaunchOrigin.Api(new(WorkflowLaunchActorKind.User, user.ToString("D")), new(intent)) { AccountAuthority = actor };
        var result = await launcher.LaunchAsync(new(new WorkflowDefinitionSelection.ExactSavedVersion(item.Id, item.VersionId),
            WorkflowLaunchMode.Production, origin, JsonSerializer.Serialize(new { text = input }), WorkflowLaunchCompletionPolicy.WaitForStopped,
            new WorkflowLaunchIdempotency.CallerSupplied(new($"{user:N}/{intent:N}"))), token);
        await access.RequireAsync(actor, detail.Definition, token);
        return result.Run;
    }
}
