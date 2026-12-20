using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Providers;

namespace CanDoItAll.AgentFramework.Core;

public interface ISandboxWorkspaceExecutionRunLeaseStore {
    ValueTask<IAsyncDisposable> AcquireToolDispatchLeaseAsync(
        Guid executionRunId,
        CancellationToken cancellationToken = default);
}

public sealed class AgentToolOutputStorageException(Exception cause)
    : IOException("The tool produced output, but saving it failed.", cause);

public sealed class AgentToolAdmissionException : InvalidOperationException {
    public AgentToolAdmissionException(string code, string message) : base(message) {
        Code = code;
    }

    private AgentToolAdmissionException(AgentToolAdmissionException original) : base(original.Message, original) {
        Code = original.Code;
        UnconfirmedEffect = original.UnconfirmedEffect;
        IsEffectReconciliation = true;
        CancelledSession = original.CancelledSession;
    }

    public const string DisclosureUnavailableCode = "tool-admission.disclosure-authorization-unavailable";
    public const string ApprovalToolsChangedCode = "tool-admission.approval-tools-changed";
    public const string UnsupportedProtocolCode = "tool-admission.unsupported-protocol";
    public const string CancelledExecutionCode = "tool-admission.cancelled-execution";

    public string Code { get; }
    internal bool UnconfirmedEffect { get; private init; }

    public static AgentToolAdmissionException UnconfirmedDispatch(string toolName, Exception? failure = null, bool resultReturned = false) {
        var operation = toolName.Length is > 0 and <= 128 && toolName.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.')
            ? $"'{toolName}'"
            : "the dispatched action";
        var detail = failure switch {
            null => "The saved execution has no confirmed outcome.",
            _ when resultReturned => "The tool returned a result, but its checkpoint could not be confirmed.",
            ProviderFailureBoundaryException { DiagnosticStatusCode: >= 100 and <= 599 } boundary => $"The provider returned HTTP {boundary.DiagnosticStatusCode}.",
            ProviderImageRequestException rejection => rejection.Message,
            HttpRequestException { StatusCode: { } status } when (int)status is >= 100 and <= 599 => $"The request returned HTTP {(int)status}.",
            TimeoutException or OperationCanceledException { InnerException: TimeoutException } or
                ProviderFailureBoundaryException { IsTimeout: true } => "The request timed out.",
            OperationCanceledException => "The operation was interrupted.",
            HttpRequestException => "The network request failed.",
            ProviderFailureBoundaryException => "The provider request failed.",
            System.Text.Json.JsonException or FormatException => "The response could not be decoded.",
            AgentToolOutputStorageException => "The tool produced output, but saving it failed.",
            IOException => "An I/O error interrupted the operation.",
            UnauthorizedAccessException => "Access was denied during the operation.",
            _ => "Execution stopped before the result was confirmed."
        };
        return new("tool-admission.reconciliation-required",
            $"Outcome of {operation} unconfirmed. {detail} Automatic replay was blocked. Check saved outputs and provider usage before retrying to avoid a duplicate action or charge.") {
            UnconfirmedEffect = true
        };
    }
    internal AgentToolSessionAdmission? CancelledSession { get; private init; }
    internal static AgentToolAdmissionException Cancelled(AgentToolSessionAdmission original)
        => new(CancelledExecutionCode, "The original background execution was cancelled by its owner.") { CancelledSession = original };
    internal bool IsEffectReconciliation { get; }
    internal AgentToolAdmissionException ForEffectReconciliation() => IsEffectReconciliation ? this : new(this);
}
