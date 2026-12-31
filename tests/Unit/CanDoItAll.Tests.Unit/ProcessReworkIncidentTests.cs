using CanDoItAll.Processes.Abstractions;
using CanDoItAll.Processes.Application;
using CanDoItAll.Processes.Runtime;

namespace CanDoItAll.Tests.Unit.Processes;

public sealed class ProcessReworkIncidentTests {
    [Fact]
    public void Review_event_distinguishes_run_step_attempt_and_operator_pair_without_runtime_content() {
        var incident = new ProcessReworkIncident(ProcessRunId.New(), ProcessRunId.New(), ProcessStepInstanceId.New(),
            2, ProcessRuntimeStepStatus.Blocked);
        var requester = Guid.NewGuid();
        var peer = Guid.NewGuid();
        var review = incident.RequestOperatorReview(requester, peer);
        Assert.Equal(review, incident.RequestOperatorReview(requester, peer));
        Assert.NotEqual(review.EventId, incident.RequestOperatorReview(peer, requester).EventId);
        Assert.NotEqual(review.EventId, incident.RequestOperatorReview(requester, Guid.NewGuid()).EventId);
        foreach (var other in new[] {
            incident with { RootRunId = ProcessRunId.New() }, incident with { RunId = ProcessRunId.New() },
            incident with { StepInstanceId = ProcessStepInstanceId.New() }, incident with { AttemptNumber = 3 }
        }) {
            Assert.NotEqual(incident.IncidentId, other.IncidentId);
            Assert.NotEqual(review.EventId, other.RequestOperatorReview(requester, peer).EventId);
        }
        Assert.DoesNotContain(incident.StepInstanceId.ToString(), review.OperatorMessage, StringComparison.Ordinal);
        Assert.Throws<InvalidOperationException>(() => incident.RequestOperatorReview(requester, requester));
        Assert.Throws<InvalidOperationException>(() =>
            (incident with { StepStatus = ProcessRuntimeStepStatus.Completed }).RequestOperatorReview(requester, peer));
    }

    [Fact]
    public void Only_unclaimed_actionable_rework_is_available_for_advice() {
        var now = DateTimeOffset.UtcNow;
        var step = new ProcessRuntimeStepState(ProcessStepInstanceId.New(), ProcessStepDefinitionId.New(),
            ProcessRuntimeStepStatus.Blocked, true, 3, new HashSet<ProcessStepInstanceId>(), new HashSet<ArtifactSlotId>(), null, null);
        var state = new ProcessRuntimeStateSnapshot(ProcessRunId.New(), ProcessRunId.New(), ProcessInstancePlanId.New(),
            "test-plan", ProcessRuntimeStatus.Blocked, [step], [], [], new HashSet<ArtifactSlotId>(), now);
        var incident = Assert.Single(ProcessRuntimeProjectionQueryService.ReworkIncidents(state, now));
        Assert.Equal(new ProcessReworkIncident(state.RootRunId, state.RunId, step.StepInstanceId, 3, step.Status), incident);

        foreach (var status in new[] { ProcessRuntimeStatus.Active, ProcessRuntimeStatus.CancelRequested,
            ProcessRuntimeStatus.Cancelled, ProcessRuntimeStatus.Completed, ProcessRuntimeStatus.Failed }) {
            Assert.Empty(ProcessRuntimeProjectionQueryService.ReworkIncidents(state with { Status = status }, now));
        }
        foreach (var unavailable in new[] {
            step with { IsExecutable = false }, step with { Status = ProcessRuntimeStepStatus.WaitingApproval },
            step with { Status = ProcessRuntimeStepStatus.Completed }, step with { ActiveClaimToken = DispatchClaimToken.New() },
            step with { RequiredArtifactSlots = new HashSet<ArtifactSlotId> { ArtifactSlotId.New() } }
        }) {
            Assert.Empty(ProcessRuntimeProjectionQueryService.ReworkIncidents(state with { Steps = [unavailable] }, now));
        }
        var claim = new DispatchClaimState(DispatchClaimToken.New(), ProcessStepInstanceId.New(), new("operator"),
            DispatchClaimStatus.Claimed, 1, now, now.AddMinutes(1), null, null);
        Assert.Empty(ProcessRuntimeProjectionQueryService.ReworkIncidents(state with { Claims = [claim] }, now));
    }
}
