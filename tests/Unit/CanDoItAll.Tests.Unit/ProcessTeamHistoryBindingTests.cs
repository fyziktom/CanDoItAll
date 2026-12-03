using CanDoItAll.Processes.Abstractions;
using CanDoItAll.Processes.Application;

namespace CanDoItAll.Tests.Unit.Processes;

public sealed class ProcessTeamHistoryBindingTests {
    private static readonly Guid Agent = Guid.Parse("7abce0a8-a8c7-4c41-ada5-c3f4589ea784");

    [Fact]
    public void Unchanged_agent_identity_matches_current_binding_with_updated_display_and_readiness() {
        Assert.Empty(ProcessTeamHistory.CheckBindings([Previous()], [Current()]));
    }

    [Fact]
    public void Lost_agent_reassignment_updated_role_removed_step_and_new_step_require_current_selection() {
        AssertBlocked([Previous()], []);
        AssertBlocked([Previous()], [Current() with { ExecutorId = Guid.NewGuid().ToString("D") }]);
        AssertBlocked([Previous()], [Current() with { RoleKey = "supervisor" }]);
        AssertBlocked([Previous()], [Current() with { ExecutorKind = ProcessLaunchExecutorKinds.Workflow }]);
        AssertBlocked([], [Current()]);
        AssertBlocked([Previous(), Previous()], [Current()]);
        var newStep = Current() with { StepKey = "inspect" };
        var findings = ProcessTeamHistory.CheckBindings([Previous()], [Current(), newStep]);
        Assert.Equal("inspect", Assert.Single(findings).StepKey);
        Assert.Empty(ProcessTeamHistory.CheckBindings([Previous(), Previous() with { StepKey = "inspect" }], [Current(), newStep]));
    }

    [Fact]
    public void Null_previous_team_preserves_saved_fingerprint_and_each_selected_team_identifies_a_distinct_intent() {
        var request = new ProcessLaunchRequest("claims-review", null, null, null, null, "operator",
            new Dictionary<string, string>(), RunReadiness: true, Execute: false);
        const string savedFingerprint = "sha256:cb0e67050d246c796e458583532c2e334be19e7d6562ff4a80b7f18d3b0c6cb2";
        Assert.Equal(savedFingerprint, ProcessLaunchIntentFingerprint.Compute(request));
        Assert.Equal(savedFingerprint, ProcessLaunchIntentFingerprint.Compute(request with { IncludeStaffingCandidates = true }));
        var withTeam = request with { PreviousTeamRunId = ProcessRunId.New() };
        var fingerprint = ProcessLaunchIntentFingerprint.Compute(withTeam);
        Assert.NotEqual(savedFingerprint, fingerprint);
        Assert.Equal(fingerprint, ProcessLaunchIntentFingerprint.Compute(withTeam with { IncludeStaffingCandidates = true }));
        Assert.NotEqual(fingerprint, ProcessLaunchIntentFingerprint.Compute(withTeam with { PreviousTeamRunId = ProcessRunId.New() }));
    }

    private static void AssertBlocked(ProcessLaunchExecutorOverride[] previous, ProcessLaunchExecutorBinding[] current) {
        var finding = Assert.Single(ProcessTeamHistory.CheckBindings(previous, current));
        Assert.True(finding.MustBlockLaunch);
        Assert.Equal("process.launch.previous_team_incompatible", finding.Code);
        Assert.Equal("review", finding.StepKey);
    }

    private static ProcessLaunchExecutorOverride Previous() =>
        new("review", "reviewer", ProcessLaunchExecutorKinds.Agent, Agent.ToString("D"), "", "Reused team");

    private static ProcessLaunchExecutorBinding Current() =>
        new("review", "reviewer", ProcessLaunchExecutorKinds.Agent, Agent.ToString("N"), "Current agent", "current-readiness", "Current binding");
}
