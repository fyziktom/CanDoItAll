using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;

namespace CanDoItAll.AgentFramework.Maf;

internal sealed class WorkspaceDocumentReceiptWriter(
    string workspaceRoot,
    WorkspaceScopeDescriptor workspaceScope)
{
    private const string BoundaryDescription = "Workspace document service backed by the document tool boundary. No host process execution.";
    private const string WorkbookContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    private readonly string workspaceRoot = Path.GetFullPath(workspaceRoot);
    private readonly WorkspaceScopeDescriptor workspaceScope = workspaceScope;

    public WorkspaceToolReceipt Persist(
        string operation,
        bool mutatesWorkspace,
        string message,
        string requestSummary,
        IReadOnlyList<string> targetPaths,
        IReadOnlyList<WorkspaceArtifactReference> artifactReferences,
        DateTimeOffset startedAtUtc)
    {
        var receipt = new WorkspaceToolReceipt(
            Operation: operation,
            MutatesWorkspace: mutatesWorkspace,
            Boundary: BoundaryDescription,
            Outcome: "Succeeded",
            Message: message,
            ReceiptRelativePath: BuildReceiptRelativePath(operation),
            TargetPaths: targetPaths,
            ArtifactReferences: artifactReferences,
            StartedAtUtc: startedAtUtc,
            CompletedAtUtc: DateTimeOffset.UtcNow)
        {
            ExecutionRunId = WorkspaceExecutionAuditContext.Current?.ExecutionRunId
        };

        WorkspaceExecutionAuditTrailWriter.PersistReceipt(
            workspaceRoot,
            workspaceScope,
            receipt,
            toolFamily: "workspace-file",
            toolName: operation,
            riskClass: mutatesWorkspace ? "MutatingWorkspace" : "ReadOnlyWorkspace",
            approvalMode: "NotRequired",
            isolationGuarantee: BoundaryDescription,
            requestSummary: requestSummary,
            workingDirectory: ".",
            exitSummary: $"Succeeded: {message}");

        return receipt;
    }

    public static WorkspaceArtifactReference CreateWorkbookArtifact(string relativePath, string summary)
        => new(
            Zone: "workspace-file",
            RelativePath: relativePath,
            DisplayName: Path.GetFileName(relativePath),
            ContentType: WorkbookContentType,
            Summary: summary);

    private string BuildReceiptRelativePath(string operation)
        => workspaceScope.CombineArtifactPath(
            "tool-receipts",
            DateTime.UtcNow.ToString("yyyyMMdd"),
            $"{DateTime.UtcNow:HHmmssfff}-{operation}-{Guid.NewGuid():N}.json");
}
