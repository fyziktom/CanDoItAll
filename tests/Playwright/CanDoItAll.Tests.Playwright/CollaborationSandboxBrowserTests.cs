using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Microsoft.Playwright;

namespace CanDoItAll.Tests.Playwright.Smoke;

[Trait("Category", "Playwright")]
[Trait("Category", "HostPlatform")]
public sealed class CollaborationSandboxBrowserTests {
    [Fact]
    public async Task Backend_free_sandbox_exercises_real_forms_scenarios_assets_and_delayed_actions() {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var url = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}";
        listener.Stop();
        var start = new ProcessStartInfo("dotnet", PlaywrightTestHostPaths.BuildDotnetRunArguments("src/Sandboxes/CanDoItAll.Collaboration.UiSandbox", url)) {
            WorkingDirectory = PlaywrightTestHostPaths.RepositoryRoot,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.Environment["ASPNETCORE_ENVIRONMENT"] = "Development";
        start.Environment.Remove("CANDOITALL_TESTS_POSTGRES_CONNECTION");
        var logs = new ConcurrentQueue<string>();
        using var server = Process.Start(start)!;
        server.OutputDataReceived += (_, args) => {
            if (args.Data is not null) {
                logs.Enqueue(args.Data);
            }
        };
        server.ErrorDataReceived += (_, args) => {
            if (args.Data is not null) {
                logs.Enqueue(args.Data);
            }
        };
        server.BeginOutputReadLine();
        server.BeginErrorReadLine();
        try {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
            using var ready = new CancellationTokenSource(TimeSpan.FromSeconds(90));
            while (true) {
                ready.Token.ThrowIfCancellationRequested();
                if (server.HasExited) {
                    throw new InvalidOperationException(string.Join(Environment.NewLine, logs));
                }
                try {
                    using var response = await http.GetAsync(url, ready.Token);
                    if (response.IsSuccessStatusCode) {
                        break;
                    }
                } catch (HttpRequestException) {
                } catch (OperationCanceledException) when (!ready.IsCancellationRequested) {
                }
                await Task.Delay(100, ready.Token);
            }
            using var playwright = await Microsoft.Playwright.Playwright.CreateAsync();
            await using var browser = await playwright.Chromium.LaunchAsync(new() { Headless = true });
            var page = await browser.NewPageAsync(new() { ViewportSize = new() { Width = 1600, Height = 1000 } });
            var errors = new List<string>();
            var failedAssets = new List<string>();
            page.PageError += (_, message) => errors.Add(message);
            page.Console += (_, message) => {
                if (message.Type == "error") {
                    errors.Add(message.Text);
                }
            };
            page.Response += (_, response) => {
                if (response.Status >= 400 && response.Request.ResourceType is "stylesheet" or "script" or "font") {
                    failedAssets.Add(response.Url);
                }
            };
            page.RequestFailed += (_, request) => {
                if (request.ResourceType is "stylesheet" or "script" or "font") {
                    failedAssets.Add(request.Url);
                }
            };
            await page.GotoAsync(url);
            await CollaborationBrowserTests.ReadyAsync(page);
            await Assertions.Expect(page.GetByTestId("collaboration-thread-title")).ToBeInViewportAsync();
            Assert.True(await page.EvaluateAsync<bool>("() => document.documentElement.scrollHeight <= innerHeight && document.querySelector('[data-testid=collaboration-workspace]').getBoundingClientRect().top < 160"));
            var artifacts = Path.Combine(PlaywrightTestHostPaths.RepositoryRoot, "output", "playwright", "collaboration-review");
            Directory.CreateDirectory(artifacts);
            await AssertDiscussionLayoutAsync(page);
            await page.ScreenshotAsync(new() { Path = Path.Combine(artifacts, "sandbox-representative.png") });
            await page.GetByTestId("collaboration-participants").PressAsync("Enter");
            await Assertions.Expect(page.GetByTestId("collaboration-participant")).ToHaveCountAsync(3);
            await Assertions.Expect(page.GetByTestId("collaboration-participants-dialog")).ToContainTextAsync("Eva Nováková");
            await page.ScreenshotAsync(new() { Path = Path.Combine(artifacts, "sandbox-participants.png") });
            await page.Keyboard.PressAsync("Escape");
            await Assertions.Expect(page.GetByTestId("collaboration-participants-dialog")).ToBeHiddenAsync();
            await SelectScenarioAsync(page, "ProcessApproval");
            var tabs = page.GetByTestId("collaboration-tabs").GetByRole(AriaRole.Tablist);
            await Assertions.Expect(tabs).ToContainTextAsync("90");
            await Assertions.Expect(tabs).ToContainTextAsync("46");
            Assert.True(await tabs.EvaluateAsync<bool>("""
                element => {
                    const tabs = [...element.querySelectorAll('[role=tab]')].map(tab => tab.getBoundingClientRect());
                    const commonHeight = Math.min(...tabs.map(tab => tab.bottom)) - Math.max(...tabs.map(tab => tab.top));
                    return tabs.length === 3 && commonHeight >= Math.max(...tabs.map(tab => tab.height)) - 2 &&
                        commonHeight > 0 && element.scrollWidth <= element.clientWidth + 1;
                }
                """));
            var context = page.GetByTestId("collaboration-project-context");
            await Assertions.Expect(context.Locator("pre")).ToBeHiddenAsync();
            await Assertions.Expect(page.GetByTestId("collaboration-thread-message-item").First).ToContainTextAsync("Approver: Release lead");
            await page.ScreenshotAsync(new() { Path = Path.Combine(artifacts, "sandbox-approval.png") });
            await context.Locator("summary").PressAsync("Enter");
            await Assertions.Expect(context.Locator("pre")).ToBeVisibleAsync();
            await Assertions.Expect(context.Locator("pre")).ToContainTextAsync("<script>example</script>");
            await Assertions.Expect(context.Locator("script")).ToHaveCountAsync(0);
            foreach (var (scenario, phase) in new[] { ("Loading", "loading"), ("FailedLoad", "failed"), ("StaleRefresh", "stale") }) {
                await SelectScenarioAsync(page, scenario);
                await Assertions.Expect(page.GetByTestId("collaboration-workspace")).ToHaveAttributeAsync("data-phase", phase);
                if (scenario != "Loading") {
                    await Assertions.Expect(page.GetByTestId("collaboration-read-error")).ToBeVisibleAsync();
                }
                await page.GetByTestId("collaboration-refresh").ClickAsync();
                await CollaborationBrowserTests.ReadyAsync(page);
            }
            await SelectScenarioAsync(page, "InvalidDraft");
            await page.GetByTestId("collaboration-create-toggle").ClickAsync();
            await page.GetByTestId("collaboration-thread-review").ClickAsync();
            await Assertions.Expect(page.Locator("[data-testid=collaboration-create-form] .validation-message").First).ToBeVisibleAsync();
            await page.GetByTestId("collaboration-keep").ClickAsync();
            await SelectScenarioAsync(page, "AdmittedSave");
            await ConfirmDraftAsync(page);
            await Assertions.Expect(page.GetByTestId("collaboration-thread-context-label")).ToBeDisabledAsync();
            await page.GetByTestId("collaboration-keep").ClickAsync();
            await Assertions.Expect(page.GetByTestId("collaboration-reply-message")).ToBeEnabledAsync();
            await page.GetByTestId("collaboration-complete-pending").ClickAsync();
            await Assertions.Expect(page.GetByTestId("collaboration-thread-title")).ToHaveTextAsync("Draft collaboration item");
            await SelectScenarioAsync(page, "OwnerRefusal");
            await ConfirmDraftAsync(page);
            await Assertions.Expect(page.GetByTestId("collaboration-create-error")).ToContainTextAsync("owner refused");
            await page.GetByTestId("collaboration-keep").ClickAsync();
            await Assertions.Expect(page.GetByTestId("collaboration-create-message")).ToContainTextAsync("owner refused");
            await SelectScenarioAsync(page, "SavedWithRefreshWarning");
            await ConfirmDraftAsync(page);
            await Assertions.Expect(page.GetByTestId("collaboration-read-error")).ToContainTextAsync("Saved successfully");
            await page.GetByTestId("collaboration-refresh").ClickAsync();
            await CollaborationBrowserTests.ReadyAsync(page);
            await SelectScenarioAsync(page, "DelayedTarget");
            await page.GetByTestId("collaboration-inbox-item").Filter(new() { HasText = "Approval needed" }).GetByRole(AriaRole.Button).ClickAsync();
            await Assertions.Expect(page.GetByTestId("collaboration-loading")).ToBeVisibleAsync();
            await page.GetByTestId("collaboration-complete-pending").ClickAsync();
            await CollaborationBrowserTests.ReadyAsync(page);
            await Assertions.Expect(page.GetByTestId("collaboration-thread-title")).ToHaveTextAsync("Approval needed");
            await page.GetByRole(AriaRole.Tab, new() { Name = "Escalations", Exact = false }).ClickAsync();
            await Assertions.Expect(page.GetByTestId("collaboration-escalation-item")).ToHaveCountAsync(1);
            await page.GetByTestId("collaboration-filter-unread").ClickAsync();
            await Assertions.Expect(page.GetByTestId("collaboration-filter-unread")).ToHaveAttributeAsync("aria-pressed", "true");
            await Assertions.Expect(page.GetByTestId("collaboration-escalation-item")).ToHaveCountAsync(1);
            var threads = page.GetByRole(AriaRole.Tab, new() { Name = "Threads", Exact = false });
            await threads.ClickAsync();
            await Assertions.Expect(threads).ToHaveAttributeAsync("aria-selected", "true");
            var rows = page.GetByTestId("collaboration-thread-item");
            await Assertions.Expect(rows).ToHaveCountAsync(3);
            await Assertions.Expect(rows).ToContainTextAsync(["Release readiness", "Approval needed", "System checkpoint"]);
            await Assertions.Expect(page.GetByTestId("collaboration-escalation-item")).ToHaveCountAsync(0);
            await Assertions.Expect(page.GetByTestId("collaboration-thread-title")).ToHaveTextAsync("Approval needed");
            await SelectScenarioAsync(page, "DelayedReconciliation");
            await page.GetByTestId("collaboration-filter-unread").ClickAsync();
            await page.GetByTestId("collaboration-reply-message").FillAsync("Accepted before delayed reconciliation");
            await page.GetByTestId("collaboration-reply-submit").ClickAsync();
            await Assertions.Expect(page.GetByTestId("collaboration-workspace")).ToHaveAttributeAsync("data-phase", "refreshing");
            await Assertions.Expect(page.GetByTestId("collaboration-reply-message")).ToBeEnabledAsync();
            await page.GetByTestId("collaboration-reply-message").FillAsync("Unsent successor remains with Release readiness");
            await page.GetByTestId("collaboration-complete-pending").ClickAsync();
            await CollaborationBrowserTests.ReadyAsync(page);
            await Assertions.Expect(page.GetByTestId("collaboration-thread-title")).ToHaveTextAsync("Release readiness");
            await Assertions.Expect(page.GetByTestId("collaboration-reply-message")).ToHaveValueAsync("Unsent successor remains with Release readiness");
            await Assertions.Expect(page.GetByTestId("collaboration-reply-retained")).ToBeVisibleAsync();
            await Assertions.Expect(page.GetByTestId("collaboration-thread-message-item")).ToHaveCountAsync(2);
            await page.ScreenshotAsync(new() { Path = Path.Combine(artifacts, "sandbox-retained-reply.png") });
            await page.GetByRole(AriaRole.Button, new() { Name = "Clear", Exact = true }).ClickAsync();
            await page.GetByTestId("collaboration-refresh").ClickAsync();
            await Assertions.Expect(page.GetByTestId("collaboration-workspace")).ToHaveAttributeAsync("data-phase", "refreshing");
            await page.GetByTestId("collaboration-complete-pending").ClickAsync();
            await CollaborationBrowserTests.ReadyAsync(page);
            await Assertions.Expect(page.GetByTestId("collaboration-thread-title")).ToHaveTextAsync("Approval needed");
            await Assertions.Expect(page.GetByTestId("collaboration-reply-message")).ToHaveValueAsync(string.Empty);
            await SelectScenarioAsync(page, "ClosedThread");
            var closedReply = page.GetByTestId("collaboration-reply-message");
            await Assertions.Expect(closedReply).ToHaveValueAsync("Unsent reply");
            await Assertions.Expect(closedReply).Not.ToBeEditableAsync();
            await Assertions.Expect(page.GetByTestId("collaboration-reply-submit")).ToBeDisabledAsync();
            await Assertions.Expect(page.GetByTestId("collaboration-open-context")).ToBeEnabledAsync();
            await closedReply.ScrollIntoViewIfNeededAsync();
            await page.ScreenshotAsync(new() { Path = Path.Combine(artifacts, "sandbox-closed.png") });
            await page.GetByRole(AriaRole.Button, new() { Name = "Clear", Exact = true }).ClickAsync();
            await Assertions.Expect(closedReply).ToHaveValueAsync(string.Empty);
            await SelectScenarioAsync(page, "LongTranscript");
            await AssertDiscussionLayoutAsync(page);
            await ExerciseHistoryAsync(page);
            await Assertions.Expect(page.GetByTestId("collaboration-thread-title")).ToBeInViewportAsync();
            await Assertions.Expect(page.GetByTestId("collaboration-thread-message-item").Last).ToBeInViewportAsync();
            await Assertions.Expect(page.GetByTestId("collaboration-reply-submit")).ToBeInViewportAsync();
            await Assertions.Expect(page.GetByTestId("collaboration-scenario")).ToBeInViewportAsync();
            Assert.False(await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth > document.documentElement.clientWidth"));
            await page.ScreenshotAsync(new() { Path = Path.Combine(artifacts, "sandbox-long-transcript.png") });
            Assert.Empty(errors);
            Assert.Empty(failedAssets);
            Assert.DoesNotContain(logs, line => line.Contains("Unhandled exception", StringComparison.OrdinalIgnoreCase) || line.StartsWith("fail:", StringComparison.Ordinal));
        } finally {
            if (!server.HasExited) {
                server.Kill(entireProcessTree: true);
                await server.WaitForExitAsync();
            }
        }
    }

    private static async Task ConfirmDraftAsync(IPage page) {
        await page.GetByTestId("collaboration-create-toggle").ClickAsync();
        await page.GetByTestId("collaboration-thread-review").ClickAsync();
        await Assertions.Expect(page.GetByTestId("collaboration-preview")).ToHaveTextAsync("Unsent scenario text.");
        await page.GetByTestId("collaboration-thread-create").ClickAsync();
    }

    private static async Task AssertDiscussionLayoutAsync(IPage page) {
        var history = page.GetByTestId("collaboration-transcript");
        await Assertions.Expect(history).ToHaveAttributeAsync("data-scroll-ready", "true");
        await Assertions.Expect(page.GetByTestId("collaboration-history-latest")).ToBeHiddenAsync();
        await Assertions.Expect(history).ToBeInViewportAsync(new() { Ratio = 0.99f });
        var height = await history.EvaluateAsync<double>("element => element.clientHeight / innerHeight");
        Assert.InRange(height, 0.60, 1.0);

        var editor = page.GetByTestId("collaboration-reply-message");
        var kind = page.GetByTestId("collaboration-reply-kind");
        var submit = page.GetByTestId("collaboration-reply-submit");
        await Assertions.Expect(editor).ToBeInViewportAsync(new() { Ratio = 0.99f });
        await Assertions.Expect(submit).ToBeInViewportAsync(new() { Ratio = 0.99f });
        var bounds = (await editor.BoundingBoxAsync())!;
        foreach (var control in new[] { kind, submit }) {
            var button = (await control.BoundingBoxAsync())!;
            Assert.InRange(button.Y + button.Height / 2, bounds.Y, bounds.Y + bounds.Height);
        }

        await history.PressAsync("Tab");
        await Assertions.Expect(kind).ToBeFocusedAsync();
        await kind.PressAsync("Tab");
        await Assertions.Expect(editor).ToBeFocusedAsync();
    }

    private static async Task ExerciseHistoryAsync(IPage page) {
        var history = page.GetByTestId("collaboration-transcript");
        var messages = page.GetByTestId("collaboration-thread-message-item");
        await Assertions.Expect(history).ToHaveAttributeAsync("data-scroll-ready", "true");
        await Assertions.Expect(messages).ToHaveCountAsync(50);
        await Assertions.Expect(messages.First).ToHaveAttributeAsync("data-sequence", "251");
        await AssertAtLatestAsync();

        await history.EvaluateAsync("element => element.scrollTop = 0");
        await Assertions.Expect(history).ToHaveAttributeAsync("data-first-sequence", "201");
        await Assertions.Expect(page.GetByTestId("collaboration-history-latest")).ToBeVisibleAsync();
        await AssertAnchorAsync();

        // Delay the intrinsic image size until after the prepended page has settled.
        var grew = await messages.First.EvaluateAsync<bool>("""
            async element => {
                const image = new Image();
                image.style.display = 'block';
                element.querySelector('p').append(image);
                await new Promise(requestAnimationFrame);
                const before = element.clientHeight;
                image.src = 'data:image/svg+xml,' + encodeURIComponent('<svg xmlns="http://www.w3.org/2000/svg" width="48" height="192"/>');
                await image.decode();
                await new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)));
                return element.clientHeight > before;
            }
            """);
        Assert.True(grew);
        await AssertAnchorAsync();
        await page.GetByTestId("collaboration-history-older").PressAsync("Enter");
        await Assertions.Expect(history).ToHaveAttributeAsync("data-first-sequence", "151");
        await AssertAnchorAsync();

        await page.GetByTestId("collaboration-reply-message").FillAsync("New message while reading earlier history");
        await page.GetByTestId("collaboration-reply-submit").ClickAsync();
        await Assertions.Expect(history).ToHaveAttributeAsync("data-last-sequence", "301");
        await Assertions.Expect(page.GetByTestId("collaboration-history-new")).ToBeVisibleAsync();
        await AssertAnchorAsync();
        await page.GetByTestId("collaboration-history-latest").PressAsync("Enter");
        await Assertions.Expect(messages).ToHaveCountAsync(50);
        await Assertions.Expect(page.GetByTestId("collaboration-history-new")).ToBeHiddenAsync();
        await Assertions.Expect(page.GetByTestId("collaboration-history-latest")).ToBeHiddenAsync();
        await AssertAtLatestAsync();

        async Task AssertAnchorAsync() {
            var gap = await history.EvaluateAsync<double>("element => element.querySelector('[data-sequence=\"251\"]').getBoundingClientRect().top - element.getBoundingClientRect().top");
            Assert.InRange(gap, -2, 2);
        }

        async Task AssertAtLatestAsync() {
            var gap = await history.EvaluateAsync<double>("element => element.scrollHeight - element.clientHeight - element.scrollTop");
            Assert.InRange(gap, -2, 2);
        }
    }

    private static async Task SelectScenarioAsync(IPage page, string scenario) {
        await page.GetByTestId("collaboration-scenario").SelectOptionAsync(scenario);
        await Assertions.Expect(page.GetByTestId("collaboration-sandbox")).ToHaveAttributeAsync("data-scenario", scenario);
    }
}
