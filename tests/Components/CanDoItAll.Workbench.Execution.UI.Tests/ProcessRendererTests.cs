using Bunit;
using CanDoItAll.Components.BaseLib;
using CanDoItAll.Modules.Workbench.Pages;
using CanDoItAll.Workbench.Execution.UI.Processes;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;

namespace CanDoItAll.Tests.Components.WorkbenchExecution;

public sealed class ProcessRendererTests {
    [Fact]
    public async Task Assignment_changes_require_an_eligible_alternative_in_both_views() {
        using var context = Context();
        var view = View();
        var role = view.Roles[0];
        var current = role.Candidates[0];
        var unavailable = role.Candidates[1] with { IsResolvable = false };
        var blockedRole = role with { Candidates = [current, unavailable], DirectoryCandidates = [current, unavailable] };
        var cut = context.Render<ProcessAssignmentDialog>(p =>
            p.Add(c => c.Dialog, view with { Roles = [blockedRole], HasHrCandidates = true }));
        Assert.Empty(cut.FindAll(".project-structure-assignment-card__change"));
        Assert.False(cut.Find("[data-testid='project-structure-process-assignment-ask-hr']").HasAttribute("disabled"));
        await cut.Find($"[data-testid='project-structure-process-assignment-role-row-{role.LaunchPlanRoleId:D}']").ClickAsync(new MouseEventArgs());
        Assert.Empty(cut.FindAll(".project-structure-assignment-candidate-add-card"));
    }

    [Theory]
    [InlineData(null, "Unavailable")]
    [InlineData("0", "$0.00")]
    [InlineData("0.0025", "< $0.01")]
    [InlineData("1.234", "$1.23")]
    public void Estimate_distinguishes_missing_free_and_paid_prices(string? raw, string display) {
        using var context = Context();
        decimal? cost = raw is null ? null : decimal.Parse(raw, System.Globalization.CultureInfo.InvariantCulture);
        var view = View() with { Estimate = new(cost, 30, 20, string.Empty, string.Empty, string.Empty) };
        var cut = context.Render<ProcessAssignmentDialog>(p => p.Add(c => c.Dialog, view));
        Assert.Equal(display, cut.Find("[data-testid='project-structure-process-estimate-price']").TextContent);
    }

    [Fact]
    public void Restored_previous_team_stays_selected_when_its_history_page_arrives() {
        using var context = Context();
        var selected = new PreviousTeamOption(Guid.NewGuid(), "Earlier reviewed team");
        var recent = new PreviousTeamOption(Guid.NewGuid(), "More recent team");
        var view = View() with { ReviewPhase = ProcessReviewPhase.Prepared, SelectedTeamRunId = selected.RunId };
        var cut = context.Render<ProcessAssignmentDialog>(p => p.Add(c => c.Dialog, view));

        void AssertSelectedTeam(string label) {
            var source = cut.Find("[data-testid='project-structure-team-source']");
            var option = Assert.Single(source.QuerySelectorAll($"option[value='{selected.RunId:D}']"));
            Assert.Equal(label, option.TextContent);
            Assert.Equal(selected.RunId.ToString("D"), source.GetAttribute("value"));
        }

        AssertSelectedTeam($"Selected previous run {selected.RunId:D}");
        view = view with { TeamHistoryLoaded = true, HasMoreTeams = true, PreviousTeams = [recent] };
        cut.Render(p => p.Add(c => c.Dialog, view));
        AssertSelectedTeam($"Selected previous run {selected.RunId:D}");
        cut.Render(p => p.Add(c => c.Dialog, view with { HasMoreTeams = false, PreviousTeams = [recent, selected] }));
        AssertSelectedTeam(selected.Label);
    }

    [Fact]
    public async Task Accepted_review_keeps_readonly_agent_details_available() {
        using var context = Context();
        var host = context.Render<DialogHost>();
        var cut = context.Render<ProcessAssignmentDialog>(p => p.Add(c => c.Dialog, View() with { ReviewPhase = ProcessReviewPhase.Accepted }));
        Assert.Contains("Open accepted run", cut.Markup, StringComparison.Ordinal);
        await cut.Find(".project-structure-assignment-profile-button").ClickAsync(new MouseEventArgs());
        await host.WaitForAssertionAsync(() => Assert.Single(host.FindComponents<ProjectStructureProcessAgentDetailsDialog>()));
    }

    [Fact]
    public async Task Actual_picker_details_and_switch_keep_typed_candidate_identity() {
        using var context = Context();
        var view = View();
        var role = view.Roles[0];
        var next = role.DirectoryCandidates[1];
        var service = context.Services.GetRequiredService<DialogService>();
        var host = context.Render<DialogHost>();
        ProjectStructureProcessStartCandidateSelection? selected = null;
        var cut = context.Render<ProcessAssignmentDialog>(p => p.Add(c => c.Dialog, view)
            .Add(c => c.SelectProcessStartCandidate, EventCallback.Factory.Create<ProjectStructureProcessStartCandidateSelection>(
                new object(), value => selected = value)));
        await cut.Find($"[data-testid='project-structure-process-assignment-change-agent-{role.LaunchPlanRoleId:D}']").ClickAsync(new MouseEventArgs());
        await host.WaitForAssertionAsync(() => Assert.Single(host.FindComponents<ProjectStructureProcessAgentPickerDialog>()));
        var picker = host.FindComponent<ProjectStructureProcessAgentPickerDialog>();
        var detailsButton = picker.FindComponents<Button>().First(button => button.Instance.Text == "Details");
        await picker.InvokeAsync(() => detailsButton.Instance.Click.InvokeAsync());
        await host.WaitForAssertionAsync(() => Assert.Single(host.FindComponents<ProjectStructureProcessAgentDetailsDialog>()));
        Assert.Contains("Friendly provider", host.Markup, StringComparison.Ordinal);
        Assert.Contains("Friendly model", host.Markup, StringComparison.Ordinal);
        var details = service.Dialogs.Last();
        await host.InvokeAsync(() => details.CloseAsync());
        var selectButton = picker.FindComponents<Button>().Single(button => button.Instance.Text == "Select agent");
        await picker.InvokeAsync(() => selectButton.Instance.Click.InvokeAsync());
        await host.WaitForAssertionAsync(() => Assert.Single(host.FindComponents<ProjectStructureProcessAgentSwitchConfirmationDialog>()));
        var confirmation = host.FindComponent<ProjectStructureProcessAgentSwitchConfirmationDialog>();
        Assert.Equal(new ProcessCandidateChoice(view.OpeningId, role.LaunchPlanRoleId, next.CandidateId,
            role.Candidates[0].CandidateId), confirmation.Instance.Choice);
        await confirmation.Find("[data-testid='project-structure-process-assignment-agent-switch-confirm']").ClickAsync(new MouseEventArgs());
        await cut.WaitForAssertionAsync(() => Assert.Equal(new(role.LaunchPlanRoleId, next.CandidateId), selected));
        Assert.Empty(service.Dialogs);
    }

    [Fact]
    public async Task Cancelled_switch_and_changed_role_snapshot_never_select() {
        using var context = Context();
        var view = View();
        var role = view.Roles[0];
        var next = role.Candidates[1];
        var service = context.Services.GetRequiredService<DialogService>();
        var host = context.Render<DialogHost>();
        var calls = 0;
        var cut = context.Render<ProcessAssignmentDialog>(p => p.Add(c => c.Dialog, view)
            .Add(c => c.SelectProcessStartCandidate, EventCallback.Factory.Create<ProjectStructureProcessStartCandidateSelection>(
                new object(), _ => calls++)));
        await cut.Find($"[data-testid='project-structure-process-assignment-role-row-{role.LaunchPlanRoleId:D}']").ClickAsync(new MouseEventArgs());
        async Task OpenSwitch() {
            await cut.Find($"[data-testid='project-structure-process-assignment-select-candidate-{role.LaunchPlanRoleId:D}-{next.CandidateId:D}']").ClickAsync(new MouseEventArgs());
            await host.WaitForAssertionAsync(() => Assert.Single(host.FindComponents<ProjectStructureProcessAgentSwitchConfirmationDialog>()));
        }
        await OpenSwitch();
        await host.Find("[data-testid='project-structure-process-assignment-agent-switch-cancel']").ClickAsync(new MouseEventArgs());
        await host.WaitForAssertionAsync(() => Assert.Empty(service.Dialogs));
        await OpenSwitch();
        var originalChild = Assert.Single(service.Dialogs);
        var choice = originalChild.Parameters[nameof(ProjectStructureProcessAgentSwitchConfirmationDialog.Choice)];
        cut.Render(p => p.Add(c => c.Dialog, view with { Roles = [role with { ReadinessSummary = "Review changed" }] }));
        await cut.InvokeAsync(() => originalChild.CloseAsync(choice));
        await cut.InvokeAsync(() => Task.CompletedTask);
        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task Retiring_one_view_cancels_only_its_children() {
        using var context = Context();
        var service = context.Services.GetRequiredService<DialogService>();
        var first = View();
        var second = View();
        var a = context.Render<ProcessAssignmentDialog>(p => p.Add(c => c.Dialog, first));
        var b = context.Render<ProcessAssignmentDialog>(p => p.Add(c => c.Dialog, second));
        await a.Find($"[data-testid='project-structure-process-assignment-change-agent-{first.Roles[0].LaunchPlanRoleId:D}']").ClickAsync(new MouseEventArgs());
        await b.Find($"[data-testid='project-structure-process-assignment-change-agent-{second.Roles[0].LaunchPlanRoleId:D}']").ClickAsync(new MouseEventArgs());
        Assert.Equal(2, service.Dialogs.Count);
        var oldChild = service.Dialogs[0];
        var otherChild = service.Dialogs[1];
        a.Render(p => p.Add(c => c.Dialog, first with { OpeningId = Guid.NewGuid() }));
        await a.InvokeAsync(() => oldChild.CloseAsync());
        Assert.Same(otherChild, Assert.Single(service.Dialogs));
        Assert.Equal(second.OpeningId, otherChild.Parameters[nameof(ProjectStructureProcessAgentPickerDialog.OpeningId)]);
    }

    private static BunitContext Context() {
        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddCanDoItAllBaseLib();
        return context;
    }

    private static ProcessStartView View() {
        ProjectStructureProcessStartCandidateState Candidate(string name, bool selected) => new(Guid.NewGuid(), Guid.NewGuid(), name,
            "Existing", "AI agent", "4.0 score", selected, selected, false, true, "Reviewed fit", "Available", "source-registry",
            "Friendly provider", "Friendly model", ToolNames: ["Read file"], SkillNames: ["Review"], MatchScore: 40);
        var candidates = new[] { Candidate("Current candidate", true), Candidate("Next candidate", false) };
        var role = new ProjectStructureProcessStartRoleState(Guid.NewGuid(), "Reviewer", "AI agent", true, true, false,
            "Selected", "Ready", candidates) { DirectoryCandidates = candidates };
        return new(Guid.NewGuid(), "Assignment review", "Original plan", "Continue", Guid.NewGuid(), "node", null, "node", "Target",
            Guid.NewGuid(), false, false, string.Empty, [role], "HR manager", string.Empty, false, null, string.Empty,
            ProcessReviewPhase.Unprepared, false);
    }
}
