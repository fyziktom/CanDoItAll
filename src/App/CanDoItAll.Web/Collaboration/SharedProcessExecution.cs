using CanDoItAll.SharedKernel;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Workflows.Abstractions;
using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Modules.Workspace.ApiAccess;
using CanDoItAll.Processes.Application;
using CanDoItAll.Processes.Builder;
using CanDoItAll.Processes.Core;
using CanDoItAll.Processes.Projections;
using CanDoItAll.Processes.Runtime;
using CanDoItAll.Processes.Templates;
using Microsoft.Extensions.Options;

namespace CanDoItAll.Web.Collaboration;

internal sealed class SharedProcessAccountPolicy(IApiTokenRegistry registry, ApiSessionService sessions, IApiUserStore accounts,
    IOptions<WorkspaceHostingOptions> hosting) : IProcessAccountExecutionPolicy {
    public async Task RequireCurrentOperatorAsync(ProcessOperatorSession session, CancellationToken token) {
        var credential = await registry.FindAsync(session.SessionId, token);
        var account = credential is null ? null : await sessions.ResolveWebIdentityAsync(credential, token);
        if (session.InstanceId != hosting.Value.InstanceId || session.ProfileId != hosting.Value.ProfileId ||
                account is null || account.UserId != session.UserId || account.IsAdministrator != (session.UserId is null) ||
                !account.IsAdministrator && !AccountResourceAccess.CanOperateAcrossProjects(account.Scopes, AccountResourceKind.Process)) {
            throw new ProcessLaunchAuthorityRejectedException("The process operator session is no longer authorized.");
        }
    }

    public async Task RequireCurrentAsync(ProcessLaunchAccountBinding account, CancellationToken token) {
        var credential = await registry.FindAsync(account.SessionId, token);
        if (account.InstanceId != hosting.Value.InstanceId || account.ProfileId != hosting.Value.ProfileId || credential is null ||
                (await sessions.ResolveWebIdentityAsync(credential, token))?.UserId != account.UserId) {
            throw new ProcessLaunchAuthorityRejectedException("The process account session is no longer available.");
        }
        var user = (await accounts.ReadAsync(token)).SingleOrDefault(row => row.Id == account.UserId && row.CanSignIn);
        if (user is null || user.AuthenticationRevision != credential.AuthenticationRevision ||
                !AccountResourceAccess.Rights(user, account.ProfileId, AccountResourceKind.Process, account.DefinitionId).HasFlag(AccountResourceRights.Execute)) {
            throw new ProcessLaunchAuthorityRejectedException("The account cannot execute this process.");
        }
    }
}

internal sealed class SharedProcessExecution(SharedRunCosts costs, SharedProjectWebSession session, SharedResourceAuthorization grants, IApiTokenRegistry registry,
    IProcessLaunchOperatorAuthoritySource operators, IProcessAccountExecutionPolicy policy, ProcessExecutableDefinitionResolver definitions,
    ProcessLaunchApplicationService launcher, IWorkflowCatalogService workflows, IWorkflowAccountExecutionPolicy workflowAccess, IOptions<WorkspaceHostingOptions> hosting) {
    internal sealed class UnsupportedDefinitionException : InvalidOperationException;

    internal sealed class PublicationChangedException : InvalidOperationException;

    public async Task<ProcessLaunchResult> StartAsync(ProcessAuthoringObservation observed, Guid intent, CancellationToken token, ProjectCostScope? costScope = null) {
        var key = observed.DefinitionKey.Value;
        var (user, sessionId) = await session.RequireBrowserBindingAsync(token);
        var id = ProcessDefinitionCatalogProjectionService.CreateDefinitionId(new(key));
        var binding = new ProcessLaunchAccountBinding(hosting.Value.InstanceId, grants.ProfileId, user, sessionId, id.Value) { CostScope = costScope };
        await policy.RequireCurrentAsync(binding, token);
        var closure = await definitions.ResolveObservedGlobalAsync(observed, token) ?? throw new PublicationChangedException();
        var children = MappedWorkflows(closure) ?? throw new UnsupportedDefinitionException();
        var allowed = await grants.ReadAsync(AccountResourceKind.Workflow, token);
        var workflowActor = new WorkflowAccountAuthority(binding.InstanceId, binding.ProfileId, user, sessionId) { ProcessDefinitionId = id.Value };
        foreach (var child in children) {
            if (!allowed.Has(child.WorkflowId.Value, AccountResourceRights.Execute)) { throw new UnauthorizedAccessException(); }
            var version = await workflows.GetDefinitionAsync(new(child.WorkflowId.Value), new WorkflowVersionId(child.WorkflowVersionId!.Value.Value), token)
                ?? throw new UnauthorizedAccessException();
            await workflowAccess.RequireAsync(workflowActor, version.Definition, token);
        }
        var credential = await registry.FindAsync(sessionId, token) ?? throw new UnauthorizedAccessException();
        var authority = await operators.CaptureAuthenticatedAsync(null, user.ToString("D"), credential.ExpiresAtUtc, token);
        var request = new ProcessLaunchRequest(key, id, null, null, null, user.ToString("D"), new Dictionary<string, string>(), true, true) {
            Authority = authority with { Account = binding, CanCreateAssets = false, CanCreateTasks = false, ProjectMutations = null },
            CallerIntentId = new(intent), ResolvedDefinitions = closure
        };
        await costs.RequireAsync(costScope, user, token);
        var result = await launcher.LaunchAsync(request, token);
        await policy.RequireCurrentAsync(binding, token);
        return result;
    }

    internal static bool IsSupported(ProcessExecutableDefinitionClosure closure) => MappedWorkflows(closure) is not null;

    private static IEnumerable<CanDoItAll.Processes.Contracts.ProcessWorkflowExecutorBinding>? MappedWorkflows(ProcessExecutableDefinitionClosure closure) {
        var definition = ProcessExecutableDefinitionResolver.Decode(closure, closure.DefinitionKey).Definition;
        var roles = definition.RoleUsages.ToDictionary(role => role.Key, StringComparer.OrdinalIgnoreCase);
        if (closure.Definitions.Count != 1 || definition.LaunchDriverActivations.Count != 0 || definition.Steps.Count == 0 ||
                definition.Steps.Any(step => !AllowsMappedWorkflow(step) || step.RoleAssignments.Count != 1 ||
                    !roles.TryGetValue(step.RoleAssignments[0].RoleKey, out var role) || role.AllowsFallback ||
                    !ProcessLaunchExecutorKinds.IsWorkflow(role.PreferredExecutorKind) || role.WorkflowBinding?.WorkflowVersionId is null)) {
            return null;
        }
        return definition.Steps.Select(step => roles[step.RoleAssignments[0].RoleKey].WorkflowBinding!).Distinct();
    }

    private static bool AllowsMappedWorkflow(ProcessTemplateDefinitionStepDocument step) =>
        step.StepKind is nameof(ProcessStepKind.Start) or nameof(ProcessStepKind.End) or nameof(ProcessStepKind.Join) or ProcessTemplateStepKinds.Activity or ProcessTemplateStepKinds.Work &&
        string.IsNullOrEmpty(step.ExecutionClass) && step.ExecutionContract is null && step.SubprocessContract is null &&
        string.IsNullOrEmpty(step.SubprocessProcessKey) && step.AllowedOperations.Count == 0 && string.IsNullOrEmpty(step.OperationTargetScope) &&
        step.CapabilityScope.IsEmpty && step.ArtifactInputs.Count == 0 && step.ArtifactExpectations.Count == 0 && step.CompletionPolicy is null;
}
