using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Modules.AgentFramework;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.Modules.Workspace.ApiAccess;
using CanDoItAll.Tests.Playwright.Smoke;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;
using static CanDoItAll.Tests.Playwright.Smoke.CrmHrAssignmentsJourneySupport;

namespace CanDoItAll.Tests.Playwright;

public sealed partial class SharedWorkspaceBrowserTests {
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Gantt_execution_updates_remaining_plan_without_turning_estimates_into_actual_costs(bool shared) {
        await using var host = new ApiAccessProductionHost();
        var password = ApiAccessProductionHost.Secret();
        using var playwright = await Microsoft.Playwright.Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync();
        await using var context = await browser.NewContextAsync(new() {
            IgnoreHTTPSErrors = true,
            ViewportSize = new() { Width = 1680, Height = 1000 }
        });
        IPage page;
        Guid account;
        var settings = shared ? SharedServiceSettings(host) : null;
        if (settings is not null) {
            await host.StartAsync(password, overrides: settings, readinessPath: "/health");
            using var login = await host.Client.PostAsJsonAsync("/api/access/login", new ApiLoginRequest("admin", password));
            login.EnsureSuccessStatusCode();
            var token = (await login.Content.ReadFromJsonAsync<ApiLoginResult>())!.Token;
            host.ProtectSecrets(token);
            host.Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var creation = await host.Client.PostAsJsonAsync("/api/access/users",
                new ApiUserCreateRequest("planner", "Project planner", password, true,
                    [ApiAccessScopeNames.ReadProjects, ApiAccessScopeNames.WriteProjects]));
            creation.EnsureSuccessStatusCode();
            host.Client.DefaultRequestHeaders.Authorization = null;
            account = (await creation.Content.ReadFromJsonAsync<ApiUserDetails>())!.Id;
            page = await SignInAsync(context, host, "planner", password);
        } else {
            await host.StartAsync(password);
            account = Guid.NewGuid();
            page = await context.NewPageAsync();
            await page.GotoAsync(host.HttpsUrl);
            await PlaywrightAppFixture.CompleteDatabaseStartupAsync(page);
            await Assertions.Expect(page.GetByTestId("dashboard-top-grid")).ToBeVisibleAsync();
        }
        var (project, other) = await CreateCostProjectsAsync(host, account);
        var start = DateTimeOffset.UtcNow.AddHours(-3);
        var historyTime = start.AddDays(-1);
        if (settings is not null) {
            await using var db = new ProjectsDbContext(new DbContextOptionsBuilder<ProjectsDbContext>()
                .UseNpgsql(host.OwnedDatabaseProfile.ConnectionString).Options);
            var member = await db.Set<ProjectMembership>().SingleAsync(m => m.ProjectId == project.Id && m.AccountId == account);
            member.Features |= ProjectWorkspaceFeatures.Gantt | ProjectWorkspaceFeatures.EditSchedule;
            await db.SaveChangesAsync();
            await using var history = new AgentHistoryDbContext(new DbContextOptionsBuilder<AgentHistoryDbContext>()
                .UseNpgsql(host.OwnedDatabaseProfile.ConnectionString).Options);
            foreach (var (target, amount) in new[] { (project, 2.75m), (other, 8.2500001m) }) {
                history.Add(new AccountAgentUsage {
                    InstanceId = Guid.Parse(settings[$"{WorkspaceHostingOptions.SectionName}:InstanceId"]!),
                    ProfileId = Guid.Parse(settings[$"{WorkspaceHostingOptions.SectionName}:ProfileId"]!),
                    AccountId = account, AgentId = Guid.NewGuid(), ProviderId = Guid.NewGuid(),
                    ProviderName = "Synthetic planning fixture", Model = "Test", ProviderKind = ProviderKind.OpenAi,
                    Activity = AccountAgentActivity.Project, ResourceId = target.Id, LifetimeOrRunId = target.LifetimeId,
                    CompletedAtUtc = historyTime, CostUsd = amount,
                    InputTokens = 50, CachedInputTokens = 0, OutputTokens = 35
                });
            }
            await history.SaveChangesAsync();
        }

        const string title = "Review quotes";
        const string chart = "project-structure-gantt-chart";
        const string task = "project-structure-gantt-task-";
        var prefix = shared ? "shared" : "local";
        var editor = page.GetByTestId(task + "dialog-content");
        var url = $"{host.HttpsUrl}/projects/{project.Id:D}/structure";
        var oracle = CrmHrBrowserOracle.Attach(page);
        await OpenViewAsync(url + "?tab=gantt");
        await page.GetByTestId("project-structure-gantt-add-task").ClickAsync();
        await editor.GetByTestId(task + "title").FillAsync(title);
        await editor.GetByTestId(task + "start").FillAsync(Stamp(start));
        await editor.GetByTestId(task + "start").PressAsync("Tab");
        await Assertions.Expect(editor.GetByTestId(task + "end")).ToHaveValueAsync(Stamp(start.AddHours(8)));
        await editor.GetByTestId(task + "estimate-effort").FillAsync("6");
        await editor.GetByTestId(task + "estimate-cost").FillAsync("125.50");
        await editor.GetByTestId(task + "estimate-currency").FillAsync("USD");
        await SaveAsync();
        await ReadGanttAsync(page, chart, [title]);
        await CaptureChatAsync(page, $"{prefix}-gantt-scheduled");
        await oracle.NavigateAsync($"{host.HttpsUrl}/projects/{project.Id:D}/calendar?view=list");
        await Assertions.Expect(page.GetByRole(AriaRole.Row).Filter(new() { HasText = title })).ToBeVisibleAsync(new() { Timeout = 15000 });
        var stats = page.Locator("[data-role='panel-stats']");
        await Assertions.Expect(stats.GetByText("WorkItem", new() { Exact = true })).ToBeVisibleAsync();
        Assert.True(await stats.EvaluateAsync<bool>("element => element.scrollWidth <= element.clientWidth"));
        await CaptureChatAsync(page, $"{prefix}-calendar");
        await ReportAsync(project, ProjectManagerSummaryContentMode.HistoryAndFuture, 125.50m, "scheduled");
        await ReportAsync(other, ProjectManagerSummaryContentMode.HistoryAndFuture, 0m, "other");

        await OpenTaskAsync();
        var state = editor.GetByTestId(task + "execution-state");
        await state.SelectOptionAsync(nameof(ProjectTaskExecutionState.Started));
        await editor.GetByTestId(task + "execution-started").FillAsync(Stamp(start.AddMinutes(10)));
        await editor.GetByTestId(task + "progress").FillAsync("25");
        await SaveAsync();
        await ReportAsync(project, ProjectManagerSummaryContentMode.HistoryAndFuture, 94.125m, "started");
        await ReportAsync(project, ProjectManagerSummaryContentMode.HistoryOnly, 0m, "history");

        await OpenTaskAsync();
        await Assertions.Expect(state).ToHaveValueAsync(nameof(ProjectTaskExecutionState.Started));
        await Assertions.Expect(editor.GetByTestId(task + "progress")).ToHaveValueAsync("25");
        await Assertions.Expect(editor.GetByTestId(task + "estimate-cost")).ToBeDisabledAsync();
        await state.SelectOptionAsync(nameof(ProjectTaskExecutionState.Completed));
        await editor.GetByTestId(task + "execution-ended").FillAsync(Stamp(start.AddHours(2)));
        await SaveAsync();
        await ReportAsync(project, ProjectManagerSummaryContentMode.HistoryAndFuture, 0m, "completed");
        await OpenTaskAsync();
        await Assertions.Expect(state).ToHaveValueAsync(nameof(ProjectTaskExecutionState.Completed));
        await Assertions.Expect(editor.GetByTestId(task + "progress")).ToHaveValueAsync("100");
        await CaptureChatAsync(page, $"{prefix}-gantt-completed");
        await Assertions.Expect(page.Locator("#blazor-error-ui")).ToBeHiddenAsync();

        static string Stamp(DateTimeOffset value) => value.ToString("yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture);

        Task OpenViewAsync(string address) =>
            OpenAsync(page, oracle, address, "[role='tablist'][aria-label='Project structure views'] [role='tab']", databasePrompt: !shared);

        async Task SaveAsync() {
            await editor.GetByTestId(task + "submit").ClickAsync();
            try {
                await Assertions.Expect(editor).ToBeHiddenAsync(new() { Timeout = 20000 });
            } catch {
                await CaptureChatAsync(page, $"{prefix}-gantt-save-failed");
                throw;
            }
        }

        async Task OpenTaskAsync() {
            await OpenViewAsync(url + "?tab=gantt");
            var row = GanttRow(await ReadGanttAsync(page, chart, [title]), title);
            var x = row.GetProperty("barStart").GetSingle() + row.GetProperty("barWidth").GetSingle() / 2;
            await page.GetByTestId(chart).Locator("canvas.cda-gantt__canvas").DblClickAsync(new() {
                Position = new() { X = x, Y = 40 + row.GetProperty("height").GetSingle() / 2 }
            });
            await Assertions.Expect(editor.GetByTestId(task + "title")).ToHaveValueAsync(title);
        }

        async Task ReportAsync(Project target, ProjectManagerSummaryContentMode mode, decimal expected, string stage) {
            await OpenViewAsync($"{host.HttpsUrl}/projects/{target.Id:D}/structure?tab=manager-summary");
            await page.GetByTestId("manager-summary-content-mode").SelectOptionAsync(mode.ToString());
            await page.GetByTestId("manager-summary-load").ClickAsync();
            var metrics = page.GetByTestId("manager-summary-metrics");
            await Assertions.Expect(metrics).ToBeVisibleAsync(new() { Timeout = 30000 });
            if (expected > 0 || shared) {
                await Assertions.Expect(page.Locator(".apexcharts-canvas").First).ToBeVisibleAsync(new() { Timeout = 15000 });
            }
            if (expected > 0 && shared) {
                var dates = page.Locator(".apexcharts-xaxis-texts-g .apexcharts-xaxis-label");
                await Assertions.Expect(dates).ToHaveCountAsync(2);
                await Assertions.Expect(dates.First).ToContainTextAsync(historyTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                Assert.NotEqual(await dates.First.TextContentAsync(), await dates.Last.TextContentAsync());
            }
            await CaptureChatAsync(page, $"{prefix}-summary-{stage}");
            static string Money(decimal amount) => amount.ToString(decimal.Round(amount, 4) == amount ? "C4" : "C7", CultureInfo.GetCultureInfo("en-US"));
            var history = !shared ? 0m : target == project ? 2.75m : 8.2500001m;
            await Assertions.Expect(metrics).ToContainTextAsync($"Historical known{Money(history)} Historical estimated$0.0000 Future plan remaining{Money(expected)} Known + future{Money(history + expected)}");
        }
    }
}
