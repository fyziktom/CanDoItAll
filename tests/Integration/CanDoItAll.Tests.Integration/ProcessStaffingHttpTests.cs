using System.Net;
using System.Net.Http.Json;
using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.Modules.Workspace.ApiAccess;
using CanDoItAll.Processes.Abstractions;
using CanDoItAll.Processes.Application;
using CanDoItAll.Processes.Projections;
using CanDoItAll.Processes.Runtime;
using CanDoItAll.SharedKernel;
using CanDoItAll.Tests.Integration.Api;
using CanDoItAll.Tests.Support;
using CanDoItAll.Web.Api;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CanDoItAll.Tests.Integration.Processes;

public sealed class ProcessStaffingHttpTests {
    private const string Check = "/api/processes/launch/check";
    private const string Launch = "/api/processes/launch";
    private const string History = "/api/processes/launch/previous-teams";

    [Fact]
    public async Task Algorithmic_and_reviewed_launches_reuse_the_original_intent_and_expose_only_the_current_scoped_team() {
        var hr = new ChoosingReviewer();
        await using var host = await ApiTestHost.CreateAsync(jwtEnabled: true, services =>
            services.Replace(ServiceDescriptor.Singleton<IProcessStaffingHrReviewer>(hr)));
        await using var scope = host.App.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var project = Guid.NewGuid();
        Assert.True((await services.GetRequiredService<ProjectsService>().CreateAsync(project, new() { Name = "Delivery team" })).IsSuccess);
        var task = await services.GetRequiredService<ProjectWorkbenchService>().CreateObjectAsync(project,
            new(ProjectObjectType.WorkItem, "Write a note", "", "Review and attach a decision note.",
                ProjectWorkbenchGraphConventions.BuildProjectRootNodeKey(project), ObjectSubtype: ProjectObjectSubtypePolicy.Task));
        var (suggested, reviewed) = await ProcessTeamHistoryLaunchTests.CreateDeliveryAgentsAsync(
            services.GetRequiredService<ISandboxWorkspaceStore>(), project, "structure-note-writer");
        hr.Agent = reviewed.Id;
        ProcessPlanningReviewHttpAccessTests.UseToken(host, [ApiAccessScopeNames.ExecuteProcesses, ApiAccessScopeNames.ExecuteAgents, ApiAccessScopeNames.ReadProcesses]);
        var input = new ProcessLaunchApiRequest("project-structure-note-writeback", ProjectId: project, ProjectNodeId: task.Id, CallerIntentId: Guid.NewGuid());
        var algorithm = await PostAsync(Check, input);
        Assert.Null(algorithm.LaunchPlan.StaffingReview);
        Assert.All(algorithm.LaunchPlan.Steps, step => Assert.Equal(suggested.Id.ToString("D"), step.ExecutorId));
        Assert.Equal(0, hr.Calls);
        var selected = input with { CallerIntentId = Guid.NewGuid(), StaffingMode = ProcessStaffingMode.HrReviewed };
        var preparing = PostAsync(Check, selected);
        try {
            var started = await Task.WhenAny(preparing, hr.Entered.Task).WaitAsync(TimeSpan.FromSeconds(45));
            if (started == preparing) {
                await preparing;
            }
            Assert.True(hr.Entered.Task.IsCompleted);
            using var pending = await host.Client.PostAsJsonAsync(Check, selected);
            Assert.Equal(HttpStatusCode.Conflict, pending.StatusCode);
            Assert.Equal("process.staffing_review_pending", Assert.Single((await pending.Content.ReadFromJsonAsync<ApiErrorResponse>())!.Errors).Code);
            using var competingMode = await host.Client.PostAsJsonAsync(Check, selected with { StaffingMode = ProcessStaffingMode.Algorithmic });
            Assert.Equal(HttpStatusCode.Conflict, competingMode.StatusCode);
            Assert.Equal("process.launch_intent_conflict", Assert.Single((await competingMode.Content.ReadFromJsonAsync<ApiErrorResponse>())!.Errors).Code);
        } finally {
            hr.Continue.TrySetResult();
        }
        var preview = await preparing;
        var review = Assert.IsType<ProcessStaffingHrReview>(preview.LaunchPlan.StaffingReview);
        Assert.Equal(hr.Run, review.ExecutionRunId);
        Assert.Equal(HrAgentIdentity.AgentId, review.ReviewerAgentId);
        Assert.Equal(2, review.Recommendations.Count);
        Assert.All(preview.LaunchPlan.Steps, step => Assert.Equal(reviewed.Id.ToString("D"), step.ExecutorId));
        var replay = await PostAsync(Check, selected);
        Assert.Equal(review.ExecutionRunId, replay.LaunchPlan.StaffingReview?.ExecutionRunId);
        var accepted = await PostAsync(Launch, selected with { PreparedAdmissionId = preview.Observation!.AdmissionId });
        var acceptedReplay = await PostAsync(Launch, selected);
        Assert.Equal(accepted.RunId, acceptedReplay.RunId);
        Assert.Equal(review.ExecutionRunId, acceptedReplay.LaunchPlan.StaffingReview?.ExecutionRunId);
        using var conflict = await host.Client.PostAsJsonAsync(Check, selected with { StaffingMode = ProcessStaffingMode.Algorithmic });
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        var run = new ProcessRunId(Assert.IsType<Guid>(accepted.RunId));
        var state = Assert.IsType<ProcessRuntimeStateSnapshot>(await services.GetRequiredService<IProcessRuntimeStateStore>().LoadAsync(run));
        var ended = await services.GetRequiredService<IProcessRuntimeUnitOfWork>().CommitAsync(ProcessProjectAdmissionFixture.Cancel(state));
        Assert.True(ended.Succeeded);
        var definition = new ProcessDefinitionId(accepted.DefinitionId);
        Assert.True(await services.GetRequiredService<IProcessRunRecordStore>().UpsertSeedAsync(new(
            new(run, state.RootRunId, null, state.PlanId, definition, new(accepted.LaunchPlan.DefinitionVersionId), project),
            ProcessRunDisposition.Cancelled, ended.State.UpdatedAtUtc, 2, 2, ended.State.UpdatedAtUtc)));
        var route = $"{History}?definitionId={definition.Value:D}";
        ProcessPlanningReviewHttpAccessTests.UseToken(host, [ApiAccessScopeNames.ReadProcesses]);
        var org = await host.Client.GetFromJsonAsync<ProcessPreviousTeamsApiResponse>(route);
        Assert.Empty(org!.Teams);
        var page = await host.Client.GetFromJsonAsync<ProcessPreviousTeamsApiResponse>($"{route}&projectId={project:D}");
        Assert.Equal(run.Value, Assert.Single(page!.Teams).RunId);
        Assert.Null(page.NextCursor);
        var after = ProcessRunRecordCursorCodec.Encode(new(ended.State.UpdatedAtUtc, run));
        Assert.Empty((await host.Client.GetFromJsonAsync<ProcessPreviousTeamsApiResponse>($"{route}&projectId={project:D}&cursor={after}"))!.Teams);
        ProcessPlanningReviewHttpAccessTests.UseToken(host, [ApiAccessScopeNames.ExecuteProcesses]);
        var reused = await PostAsync(Check, input with { CallerIntentId = Guid.NewGuid(), PreviousTeamRunId = run.Value });
        Assert.All(reused.LaunchPlan.Steps, step => Assert.Equal(reviewed.Id.ToString("D"), step.ExecutorId));
        Assert.Null(reused.LaunchPlan.StaffingReview);
        Assert.Equal(1, hr.Calls);
        ProcessPlanningReviewHttpAccessTests.UseToken(host, [ApiAccessScopeNames.ExecuteProcesses, ApiAccessScopeNames.ExecuteAgents]);
        hr.Fail = true;
        var failedReview = selected with { CallerIntentId = Guid.NewGuid() };
        foreach (var path in new[] { Check, Launch }) {
            using var failure = await host.Client.PostAsJsonAsync(path, failedReview);
            Assert.Equal(HttpStatusCode.Conflict, failure.StatusCode);
            var error = Assert.Single((await failure.Content.ReadFromJsonAsync<ApiErrorResponse>())!.Errors);
            Assert.Equal("process.staffing_review_failed", error.Code);
            Assert.DoesNotContain("private-provider-detail", error.Message);
        }
        Assert.Equal(2, hr.Calls);

        async Task<ProcessLaunchApiResponse> PostAsync(string path, ProcessLaunchApiRequest request) {
            using var response = await host.Client.PostAsJsonAsync(path, request);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var result = Assert.IsType<ProcessLaunchApiResponse>(await response.Content.ReadFromJsonAsync<ProcessLaunchApiResponse>());
            Assert.NotEqual("Blocked", result.Stage);
            return result;
        }
    }

    [Fact]
    public async Task Invalid_and_unauthorized_selections_never_contact_HR() {
        var hr = new ChoosingReviewer();
        await using var host = await ApiTestHost.CreateAsync(jwtEnabled: true, services =>
            services.Replace(ServiceDescriptor.Singleton<IProcessStaffingHrReviewer>(hr)));
        var select = new ProcessLaunchApiRequest("project-structure-note-writeback", CallerIntentId: Guid.NewGuid()) { StaffingMode = ProcessStaffingMode.HrReviewed };
        var history = $"{History}?definitionId={Guid.NewGuid():D}";
        using var anonymous = await host.Client.GetAsync(history);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        ProcessPlanningReviewHttpAccessTests.UseToken(host, [ApiAccessScopeNames.ExecuteProcesses]);
        using var deniedRead = await host.Client.GetAsync(history);
        Assert.Equal(HttpStatusCode.Forbidden, deniedRead.StatusCode);
        foreach (var route in new[] { Check, Launch }) {
            using var denied = await host.Client.PostAsJsonAsync(route, select);
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
            var error = await denied.Content.ReadFromJsonAsync<ApiErrorResponse>();
            Assert.Equal("process.staffing_review_forbidden", Assert.Single(error!.Errors).Code);
        }
        ProcessPlanningReviewHttpAccessTests.UseToken(host, [ApiAccessScopeNames.ExecuteAgents, ApiAccessScopeNames.ExecuteProcesses, ApiAccessScopeNames.ReadProcesses]);
        using var missing = await host.Client.PostAsJsonAsync(Check, select with { CallerIntentId = null });
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        using var unknown = await host.Client.PostAsJsonAsync(Check, select with { StaffingMode = (ProcessStaffingMode)1000 });
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
        using var invalid = await host.Client.GetAsync($"{history}&cursor=bad");
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        using var badScope = await host.Client.GetAsync($"{history}&projectId={Guid.Empty:D}");
        Assert.Equal(HttpStatusCode.BadRequest, badScope.StatusCode);
        Assert.Equal(0, hr.Calls);
    }

    private sealed class ChoosingReviewer : IProcessStaffingHrReviewer {
        public Guid Agent { get; set; }
        public Guid Run { get; } = Guid.NewGuid();
        public int Calls { get; private set; }
        public bool Fail { get; set; }
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Continue { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<ProcessStaffingHrReview> ReviewAsync(ProcessLaunchPlanView plan, CancellationToken cancellationToken = default) {
            Calls++;
            Entered.TrySetResult();
            await Continue.Task.WaitAsync(TimeSpan.FromSeconds(60), cancellationToken);
            if (Fail) {
                throw new InvalidOperationException("private-provider-detail");
            }
            var choices = plan.Steps.Select(step => {
                Assert.Contains(step.StaffingCandidates, candidate => candidate.IsReady && candidate.AgentId == Agent);
                return new ProcessStaffingHrRecommendation(step.StepKey, Agent, "Candidate has write access to the selected project.");
            }).ToArray();
            return new ProcessStaffingHrReview(HrAgentIdentity.AgentId, Run, choices);
        }
    }
}
