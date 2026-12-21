using CanDoItAll.AgentFramework.Models;

namespace CanDoItAll.AgentFramework.Workflows.Abstractions;

public interface IWorkflowAccountExecutionPolicy {
    ValueTask RequireAsync(WorkflowAccountAuthority account, WorkflowDefinition definition, CancellationToken token);
}

public interface IWorkflowProviderInputAdmission {
    ValueTask RequireAsync(WorkflowDefinition definition, WorkflowNode node, WorkflowNodeInput input,
        CancellationToken cancellationToken = default);

    ValueTask RequireExecutorInspectionAsync(WorkflowDefinition definition, WorkflowNode node, WorkflowNodeInput input,
        CancellationToken cancellationToken = default)
        => throw new InvalidOperationException("This host cannot authorize executor input inspection.");
}

public interface IWorkflowProviderDisclosurePolicy {
    WorkflowDisclosureOwnerId Owner { get; }

    bool RequiresEvidence(WorkflowNode node);

    ValueTask RequireCurrentAsync(WorkflowRunSnapshot run, WorkflowDefinition definition,
        IReadOnlyList<WorkflowCompletedNodeRead> reads, CancellationToken cancellationToken = default);
}
