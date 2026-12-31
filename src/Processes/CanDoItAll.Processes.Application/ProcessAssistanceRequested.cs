using System.Security.Cryptography;
using System.Text;
using CanDoItAll.Processes.Abstractions;
using CanDoItAll.Processes.Runtime;

namespace CanDoItAll.Processes.Application;

public sealed record ProcessReworkIncident(ProcessRunId RootRunId, ProcessRunId RunId, ProcessStepInstanceId StepInstanceId,
    int AttemptNumber, ProcessRuntimeStepStatus StepStatus) {
    public Guid IncidentId => StableId(FormattableString.Invariant(
        $"process-rework:{RootRunId}:{RunId}:{StepInstanceId}:{AttemptNumber}"));

    public ProcessAssistanceRequested RequestOperatorReview(Guid requesterId, Guid reviewerId) {
        if (requesterId == Guid.Empty || reviewerId == Guid.Empty || requesterId == reviewerId ||
            RunId.Value == Guid.Empty || RootRunId.Value == Guid.Empty || StepInstanceId.Value == Guid.Empty ||
            StepStatus is not (ProcessRuntimeStepStatus.Blocked or ProcessRuntimeStepStatus.Failed)) {
            throw new InvalidOperationException("An actionable rework incident and two distinct operators are required.");
        }
        var eventId = StableId($"request:{IncidentId:D}:{requesterId:D}:{reviewerId:D}");
        return new(eventId, this, requesterId, reviewerId);
    }

    private static Guid StableId(string value) => new(SHA256.HashData(Encoding.UTF8.GetBytes(value)).AsSpan(0, 16));
}

public sealed record ProcessAssistanceRequested(Guid EventId, ProcessReworkIncident Incident, Guid RequesterId, Guid ReviewerId) {
    public string OperatorMessage => FormattableString.Invariant(
        $"A process step needs rework review (attempt {Incident.AttemptNumber}). Please recommend a next step. Approval remains in Processes.");
}
