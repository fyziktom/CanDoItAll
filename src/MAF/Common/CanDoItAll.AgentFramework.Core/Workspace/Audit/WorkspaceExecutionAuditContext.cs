using CanDoItAll.AgentFramework.Models;
using CanDoItAll.SharedKernel;
using CanDoItAll.Infrastructure.Storage;

namespace CanDoItAll.AgentFramework.Core;

public static class WorkspaceExecutionAuditContext
{
    private static readonly AsyncLocal<WorkspaceExecutionAuditScopeState?> CurrentState = new();

    public static WorkspaceExecutionAuditScopeState? Current => CurrentState.Value;

    public static WorkspaceScopeDescriptor? RequireMatchingExecutionWorkspaceScope(Guid executionRunId, Guid agentId,
        WorkspaceScopeDescriptor contextWorkspaceScope) {
        var current = Current;
        if (current is null) {
            return null;
        }
        if (current.ExecutionRunId != executionRunId || current.AgentId != agentId ||
                current.ContextWorkspaceScope is { } original && original != contextWorkspaceScope) {
            throw new AgentToolAdmissionException("workspace.execution-scope-mismatch",
                "The active execution workspace does not belong to the admitted run and source.");
        }
        return current.ExecutionWorkspaceScope;
    }

    public static IDisposable BeginScope(
        ExecutionRunRecord run,
        WorkspaceScopeDescriptor? contextWorkspaceScope = null,
        WorkspaceScopeDescriptor? executionWorkspaceScope = null)
    {
        ArgumentNullException.ThrowIfNull(run);

        var previous = CurrentState.Value;
        var source = contextWorkspaceScope ?? ExecutionInvocationMetadata.ResolveContextWorkspaceScope(run);
        var writableTargets = ExecutionInvocationMetadata.ResolveAllowedExternalTargetAliases(run);
        var targetedProjectChat = run.ChatSessionId.HasValue && source?.Kind == WorkspaceScopeKind.Project && writableTargets.Count > 0;
        CurrentState.Value = new WorkspaceExecutionAuditScopeState(
            run.Id,
            run.AgentId,
            run.ChatSessionId,
            run.CorrelationId,
            run.SourceKind,
            run.SourceId,
            run.ProcessRunId,
            run.ProcessStepId,
            run.SchedulerRunId,
            run.MessageId,
            run.ProviderName,
            run.Model,
            ExecutionInvocationMetadata.ResolveExternalTargetRootBindings(run),
            writableTargets,
            ExecutionInvocationMetadata.ResolveReadOnlyExternalTargetAliases(run),
            ExecutionInvocationMetadata.ResolveAllowedManagedArtifactReadRefs(run),
            ExecutionInvocationMetadata.ResolveProcessCooperationMode(run),
            ExecutionInvocationMetadata.ResolveProcessWorkspaceToolProfile(run),
            ExecutionInvocationMetadata.ResolveProcessBrowserToolsAllowed(run),
            ExecutionInvocationMetadata.ResolveProcessAllowsProductMutation(run),
            ExecutionInvocationMetadata.ResolveProcessRequiresProductMutationBeforeManagedOutput(run),
            ExecutionInvocationMetadata.ResolveProcessProductMutationToolNames(run),
            ExecutionInvocationMetadata.ResolveProcessProductMutationRequiredBranchOutcomeKeys(run),
            ExecutionInvocationMetadata.ResolveProcessStepAllowedOperations(run),
            ExecutionInvocationMetadata.ResolveProcessStepTargetScope(run),
            source,
            ExecutionInvocationMetadata.ResolveProjectStructureLaunchAgent(run),
            ExecutionInvocationMetadata.ResolveProjectStructureProcessNodeContext(run),
            executionWorkspaceScope)
        {
            InvocationExternalTargetScopeIsAuthoritative =
                targetedProjectChat || ExecutionInvocationMetadata.IsTrustedGovernedProcessRun(run)
        };
        return new Scope(previous);
    }

    public sealed record WorkspaceExecutionAuditScopeState(
        Guid ExecutionRunId,
        Guid AgentId,
        Guid? ChatSessionId,
        string CorrelationId,
        string SourceKind,
        string SourceId,
        string ProcessRunId,
        string ProcessStepId,
        string SchedulerRunId,
        string MessageId,
        string ProviderName,
        string Model,
        IReadOnlyList<ExternalTargetRootBinding> ExternalTargetRootBindings,
        IReadOnlyList<string> AllowedExternalTargetAliases,
        IReadOnlyList<string> ReadOnlyExternalTargetAliases,
        IReadOnlyList<string> AllowedManagedArtifactReadRefs,
        AgentProcessCooperationMode? ProcessCooperationMode,
        AgentWorkspaceToolProfileKind? WorkspaceToolProfileOverride,
        bool ProcessBrowserToolsAllowed,
        bool ProcessAllowsProductMutation,
        bool ProcessRequiresProductMutationBeforeManagedOutput,
        IReadOnlyList<string> ProcessProductMutationToolNames,
        IReadOnlyList<string> ProcessProductMutationRequiredBranchOutcomeKeys,
        IReadOnlyList<string> ProcessStepAllowedOperations,
        string ProcessStepTargetScope,
        WorkspaceScopeDescriptor? ContextWorkspaceScope,
        ProjectStructureAgentIdentityDescriptor? ProjectStructureLaunchAgent,
        ProjectStructureProcessNodeContextDescriptor? ProjectStructureProcessNodeContext,
        WorkspaceScopeDescriptor? ExecutionWorkspaceScope = null)
    {
        public bool InvocationExternalTargetScopeIsAuthoritative { get; init; }
    }

    private sealed class Scope(WorkspaceExecutionAuditScopeState? previous) : IDisposable
    {
        public void Dispose()
        {
            CurrentState.Value = previous;
        }
    }
}
