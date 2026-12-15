using System.Net.Http.Headers;
using System.Net.Http.Json;
using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Modules.SchedulerPlanner;
using CanDoItAll.Modules.Workspace.ApiAccess;
using CanDoItAll.SharedKernel;
using CanDoItAll.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;
using static CanDoItAll.Modules.Workspace.ApiAccess.ApiAccessScopeNames;

namespace CanDoItAll.Tests.Playwright;

public sealed partial class SharedWorkspaceBrowserTests {
    [Fact]
    public async Task Shared_schedule_runs_after_logout_and_stops_on_operator_revocation_while_other_schedules_continue() {
        await using var host = new ApiAccessProductionHost();
        var password = ApiAccessProductionHost.Secret();
        var settings = SharedSettings(host);
        settings[LocalRuntimeHostedWorkerPolicy.LaneKindConfigurationKey] = string.Empty;
        await host.StartAsync(password, overrides: settings, readinessPath: "/health");
        using var login = await host.Client.PostAsJsonAsync("/api/access/login", new ApiLoginRequest("admin", password));
        login.EnsureSuccessStatusCode();
        var credential = (await login.Content.ReadFromJsonAsync<ApiLoginResult>())!.Token;
        host.ProtectSecrets(credential);
        host.Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", credential);
        using var created = await host.Client.PostAsJsonAsync("/api/access/users", new ApiUserCreateRequest("planner", "Planner", password, true,
            [OperateSharedWorkspace, OperateAcrossProjects, ReadProjects, WriteProjects, ReadWorkflows, WriteWorkflows, ExecuteWorkflows,
                ReadProcesses, WriteProcesses, ExecuteProcesses]));
        created.EnsureSuccessStatusCode();
        var planner = (await created.Content.ReadFromJsonAsync<ApiUserDetails>())!;
        var target = await SeedWorkflowAsync(host, WorkflowId.New(), "Scheduled review", "Local input to output", WorkflowLifecycleStatus.Active);
        await using var database = new SchedulerPlannerDbContext(new DbContextOptionsBuilder<SchedulerPlannerDbContext>()
            .UseNpgsql(host.OwnedDatabaseProfile.ConnectionString).Options);
        using var playwright = await Microsoft.Playwright.Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync();
        var runs = database.Set<SchedulerPlanRun>().AsNoTracking();
        var assigned = await AuthorizeAndSignOutAsync(planner.UserName);
        Assert.Equal(planner.Id, assigned.Mandate?.AccountId);
        var first = await NextDispatchAsync(assigned.Id, DateTimeOffset.UtcNow);
        Assert.NotNull(first.TargetRunId);

        using var revoke = await host.Client.PutAsJsonAsync($"/api/access/users/{planner.Id:D}",
            new ApiUserUpdateRequest(planner.UserName, planner.DisplayName, true, [], planner.Version));
        revoke.EnsureSuccessStatusCode();
        var cutoff = DateTimeOffset.UtcNow;
        var control = await AuthorizeAndSignOutAsync("admin");
        Assert.NotNull(control.Mandate);
        Assert.Null(control.Mandate.AccountId);
        var second = await NextDispatchAsync(control.Id, cutoff);
        await NextDispatchAsync(control.Id, second.FiredAtUtc);
        Assert.False(await runs.AnyAsync(run => run.PlanId == assigned.Id && run.FiredAtUtc > cutoff));

        async Task<SchedulerPlan> AuthorizeAndSignOutAsync(string account) {
            await using var context = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true });
            var page = await SignInAsync(context, host, account, password);
            await page.GotoAsync(host.HttpsUrl + "/scheduler");
            await page.GetByTestId("scheduler-tab-new").ClickAsync();
            await page.GetByTestId("scheduler-target-open").ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Select Scheduled review", Exact = true }).ClickAsync();
            await Assertions.Expect(page.GetByTestId("scheduler-target-dialog")).ToHaveCountAsync(0);
            var name = $"Background review by {account}";
            await page.GetByTestId("scheduler-name").FillAsync(name);
            await page.GetByTestId("scheduler-cron").FillAsync("0/5 * * ? * *");
            await page.GetByTestId("scheduler-save").ClickAsync();
            await Assertions.Expect(page.GetByTestId("scheduler-draft-receipt")).ToContainTextAsync("Committed");
            await page.GetByTestId("scheduler-tab-schedules").ClickAsync();
            var card = page.GetByTestId("scheduler-plan-card").Filter(new() { HasText = name });
            await card.GetByRole(AriaRole.Button, new() { Name = "Authorize runs after sign-out" }).ClickAsync();
            await Assertions.Expect(card.GetByRole(AriaRole.Button, new() { Name = "Revoke background runs" })).ToBeVisibleAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Sign out" }).ClickAsync();
            await Assertions.Expect(page.GetByLabel("Password", new() { Exact = true })).ToBeVisibleAsync();
            var plan = await database.Set<SchedulerPlan>().AsNoTracking().SingleAsync(item => item.Name == name);
            Assert.Equal(target.VersionId, plan.TargetVersionId);
            return plan;
        }

        async Task<SchedulerPlanRun> NextDispatchAsync(Guid planId, DateTimeOffset after) {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(45));
            while (true) {
                var next = await runs.Where(run => run.PlanId == planId && run.FiredAtUtc > after)
                    .OrderBy(run => run.FiredAtUtc).FirstOrDefaultAsync(limit.Token);
                if (next is { Status: SchedulerPlanRunDispatchStatus.Dispatched or SchedulerPlanRunDispatchStatus.Failed }) {
                    Assert.Equal(SchedulerPlanRunDispatchStatus.Dispatched, next.Status);
                    return next;
                }
                await Task.Delay(200, limit.Token);
            }
        }
    }
}
