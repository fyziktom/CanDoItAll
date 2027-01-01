using CanDoItAll.Modules.Collaboration;
using CanDoItAll.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;

namespace CanDoItAll.Tests.Playwright.Smoke;

[Collection(PlaywrightCollection.Name)]
[Trait("Category", "Playwright")]
[Trait("Category", "HostPlatform")]
public sealed class CollaborationBrowserTests(PlaywrightAppFixture fixture) {
    [Fact]
    public async Task Production_history_opens_at_the_tail_preserves_position_and_resolves_a_message_link() {
        var artifacts = Path.Combine(PlaywrightTestHostPaths.RepositoryRoot, "output", "playwright", "collaboration-review");
        Directory.CreateDirectory(artifacts);
        await using var context = await fixture.Browser.NewContextAsync(new() { ViewportSize = new() { Width = 1600, Height = 1000 } });
        var page = await context.NewPageAsync();
        var errors = new List<string>();
        page.PageError += (_, error) => errors.Add(error);
        await page.GotoAsync($"{fixture.BaseUrl}/collaboration");
        await PlaywrightAppFixture.CompleteDatabaseStartupAsync(page);
        await ReadyAsync(page);
        await using var provider = await TestApplicationBootstrap.BuildServiceProviderAsync(fixture.OwnedDatabaseProfile,
            "Collaboration.Browser.History", TestSchemaBootstrapModules.Full,
            new Dictionary<string, string?> { ["DevelopmentManager:TuningModeEnabled"] = "false" });
        await using var scope = provider.CreateAsyncScope();
        var owner = scope.ServiceProvider.GetRequiredService<CollaborationService>();
        var created = await owner.CreateThreadAsync(CollaborationService.CreateManualThreadRequest(new() {
            Subject = $"History {Guid.NewGuid():N}", MessageBody = "Opening message"
        }));
        Assert.True(created.IsSuccess);
        var threadId = created.Value;
        var factory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<CollaborationDbContext>>();
        var anchor = await SeedLongTranscriptAsync(factory, threadId);
        var threadUrl = $"{fixture.BaseUrl}/collaboration?threadId={threadId:D}";
        await page.GotoAsync(threadUrl);
        await ReadyAsync(page);
        await AcceptedSelectionAsync(page, threadId, unread: true);
        var transcript = page.GetByTestId("collaboration-transcript");
        var items = transcript.GetByTestId("collaboration-thread-message-item");
        await Assertions.Expect(transcript).ToHaveAttributeAsync("data-scroll-ready", "true");
        await Assertions.Expect(items).ToHaveCountAsync(50);
        await Assertions.Expect(items.First).ToHaveAttributeAsync("data-sequence", "9951");
        await Assertions.Expect(items.Last).ToHaveAttributeAsync("data-sequence", "10000");
        await transcript.ScrollIntoViewIfNeededAsync();
        await Assertions.Expect(items.Last).ToBeInViewportAsync();
        await page.ScreenshotAsync(new() { Path = Path.Combine(artifacts, "production-history-tail.png") });
        await transcript.EvaluateAsync("node => node.scrollTop = 0");
        await Assertions.Expect(items).ToHaveCountAsync(100);
        await Assertions.Expect(items.First).ToHaveAttributeAsync("data-sequence", "9901");
        await Assertions.Expect(transcript.Locator("[data-sequence='9951']")).ToBeInViewportAsync();

        var incoming = CollaborationService.CreateLocalReplyRequest(threadId, new() { MessageBody = "Incoming update" })
            with { MarkAsUnread = true };
        Assert.True((await owner.AppendMessageAsync(incoming)).IsSuccess);
        await page.GetByTestId("collaboration-history-older").ClickAsync();
        await Assertions.Expect(items).ToHaveCountAsync(151);
        var sequences = await items.EvaluateAllAsync<int[]>("nodes => nodes.map(node => Number(node.dataset.sequence))");
        Assert.Equal(Enumerable.Range(9851, 151), sequences);
        await Assertions.Expect(transcript.Locator("[data-sequence='9951']")).ToBeInViewportAsync();
        await Assertions.Expect(items.Last).Not.ToBeInViewportAsync();
        await Assertions.Expect(page.GetByTestId("collaboration-history-new")).ToBeVisibleAsync();
        await page.GetByTestId("collaboration-reply-message").FillAsync("Unsent draft");
        await page.GetByTestId("collaboration-history-latest").ClickAsync();
        await Assertions.Expect(items).ToHaveCountAsync(50);
        await Assertions.Expect(items.Last).ToContainTextAsync("Incoming update");
        await Assertions.Expect(page.GetByTestId("collaboration-reply-message")).ToHaveValueAsync("Unsent draft");
        await page.GetByRole(AriaRole.Button, new() { Name = "Clear", Exact = true }).ClickAsync();

        await page.GotoAsync($"{threadUrl}&messageId={anchor:D}");
        await ReadyAsync(page);
        await Assertions.Expect(transcript).ToHaveAttributeAsync("data-scroll-ready", "true");
        await transcript.ScrollIntoViewIfNeededAsync();
        var linked = transcript.Locator($"[data-message-id='{anchor:D}']");
        await Assertions.Expect(linked).ToBeInViewportAsync();
        await Assertions.Expect(linked).ToContainTextAsync("Linked message");
        await Assertions.Expect(page.GetByTestId("collaboration-mark-read")).ToBeDisabledAsync();
        await page.ScreenshotAsync(new() { Path = Path.Combine(artifacts, "production-history-link.png") });
        await page.GetByTestId("collaboration-history-newer").ClickAsync();
        await Assertions.Expect(items).ToHaveCountAsync(100);
        await Assertions.Expect(linked).ToBeInViewportAsync();
        await page.GotoAsync($"{threadUrl}&messageId={Guid.NewGuid():D}");
        await ReadyAsync(page);
        await Assertions.Expect(page.GetByTestId("collaboration-history-error")).ToContainTextAsync("unavailable");
        await Assertions.Expect(items).ToHaveCountAsync(0);
        await page.GetByTestId("collaboration-history-latest").ClickAsync();
        await Assertions.Expect(items.Last).ToHaveAttributeAsync("data-sequence", "10001");
        await page.WaitForURLAsync(url => !url.Contains("messageId=", StringComparison.Ordinal));
        await page.GetByTestId("collaboration-mark-read").ClickAsync();
        await AcceptedSelectionAsync(page, threadId, unread: false);
        Assert.False((await owner.GetWorkspaceAsync(threadId)).SelectedThread!.IsUnread);
        Assert.Empty(errors);
    }

    private static async Task<Guid> SeedLongTranscriptAsync(IDbContextFactory<CollaborationDbContext> factory, Guid threadId) {
        await using var db = await factory.CreateDbContextAsync();
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO "Collaboration_Messages"
                ("Id", "ThreadId", "Kind", "AuthorKind", "AuthorKey", "AuthorName", "Body", "RaisesEscalation", "CreatedAtUtc", "Sequence")
            SELECT gen_random_uuid(), {threadId}, "Kind", "AuthorKind", "AuthorKey", "AuthorName",
                   'Příspěvek ' || n, false, "CreatedAtUtc", n
            FROM "Collaboration_Messages" CROSS JOIN generate_series(2, 10000) n
            WHERE "ThreadId" = {threadId} AND "Sequence" = 1
            """);
        var thread = await db.Set<CollaborationThreadRecord>().SingleAsync(row => row.Id == threadId);
        thread.LastSequence = 10_000;
        await db.SaveChangesAsync();
        return await db.Set<CollaborationMessageRecord>().Where(row => row.ThreadId == threadId && row.Sequence == 5000)
            .Select(row => row.Id).SingleAsync();
    }

    [Fact]
    public async Task Production_create_reply_mark_read_filter_deep_link_and_context_use_real_persistence() {
        var artifacts = Path.Combine(PlaywrightTestHostPaths.RepositoryRoot, "output", "playwright", "collaboration-review");
        Directory.CreateDirectory(artifacts);
        await using var context = await fixture.Browser.NewContextAsync(new() { ViewportSize = new() { Width = 1600, Height = 1000 } });
        var page = await context.NewPageAsync();
        var errors = new List<string>();
        var failedAssets = new List<string>();
        page.PageError += (_, value) => errors.Add(value);
        page.Console += (_, value) => {
            if (value.Type == "error") {
                errors.Add(value.Text);
            }
        };
        page.Response += (_, response) => {
            if (response.Status >= 400 && response.Request.ResourceType is "stylesheet" or "script" or "font") {
                failedAssets.Add($"{response.Status} {new Uri(response.Url).AbsolutePath}");
            }
        };
        page.RequestFailed += (_, request) => {
            if (request.ResourceType is "stylesheet" or "script" or "font") {
                failedAssets.Add(new Uri(request.Url).AbsolutePath);
            }
        };

        await page.GotoAsync($"{fixture.BaseUrl}/collaboration");
        await PlaywrightAppFixture.CompleteDatabaseStartupAsync(page);
        await ReadyAsync(page);
        await Assertions.Expect(page.GetByTestId("collaboration-new-chat")).ToHaveAttributeAsync("href", "/conversations?new=agents");
        await Assertions.Expect(page.GetByTestId("collaboration-conversations")).ToHaveAttributeAsync("href", "/conversations");
        await page.ScreenshotAsync(new() { Path = Path.Combine(artifacts, "production-initial.png") });
        await Assertions.Expect(page.GetByTestId("collaboration-create-dialog")).ToBeHiddenAsync();
        await page.GetByTestId("collaboration-create-toggle").ClickAsync();
        await Assertions.Expect(page.GetByTestId("collaboration-start-chat")).ToHaveAttributeAsync("href", "/conversations?new=agents");
        await page.GetByTestId("collaboration-thread-review").ClickAsync();
        await Assertions.Expect(page.Locator("[data-testid=collaboration-create-form] .validation-message").First).ToBeVisibleAsync();

        var subject = $"Browser collaboration {Guid.NewGuid():N}";
        await page.GetByTestId("collaboration-thread-subject").FillAsync(subject);
        const string firstMessage = "First message with <script>escaped content</script>.";
        await page.GetByTestId("collaboration-thread-message").FillAsync(firstMessage);
        await page.ScreenshotAsync(new() { Path = Path.Combine(artifacts, "production-compose.png") });
        await page.GetByTestId("collaboration-keep").ClickAsync();
        await Assertions.Expect(page.GetByTestId("collaboration-create-dialog")).ToBeHiddenAsync();
        await Assertions.Expect(page.GetByTestId("collaboration-create-toggle")).ToContainTextAsync("Unsaved draft");
        await page.GetByTestId("collaboration-create-toggle").ClickAsync();
        await Assertions.Expect(page.GetByTestId("collaboration-thread-subject")).ToHaveValueAsync(subject);
        await Assertions.Expect(page.GetByTestId("collaboration-thread-message")).ToHaveValueAsync(firstMessage);
        await page.GetByTestId("collaboration-thread-review").ClickAsync();
        await Assertions.Expect(page.GetByTestId("collaboration-preview")).ToHaveTextAsync(firstMessage);
        await page.GetByTestId("collaboration-thread-context-label").FillAsync("Scheduler follow-up");
        await page.GetByTestId("collaboration-thread-context-route").FillAsync("/scheduler");
        await page.GetByTestId("collaboration-thread-back").ClickAsync();
        await page.GetByTestId("collaboration-thread-review").ClickAsync();
        await Assertions.Expect(page.GetByTestId("collaboration-thread-context-route")).ToHaveValueAsync("/scheduler");
        await page.ScreenshotAsync(new() { Path = Path.Combine(artifacts, "production-review.png") });
        await page.GetByTestId("collaboration-thread-create").ClickAsync();
        await Assertions.Expect(page.GetByTestId("collaboration-create-dialog")).ToBeHiddenAsync();
        await Assertions.Expect(page.GetByTestId("collaboration-thread-title")).ToHaveTextAsync(subject);
        await Assertions.Expect(page.GetByTestId("shell-nav-badge-conversations")).ToBeVisibleAsync();
        await page.ScreenshotAsync(new() { Path = Path.Combine(artifacts, "production-created.png") });

        await using var provider = await TestApplicationBootstrap.BuildServiceProviderAsync(fixture.OwnedDatabaseProfile,
            "Collaboration.Browser.Readback", TestSchemaBootstrapModules.Full,
            new Dictionary<string, string?> { ["DevelopmentManager:TuningModeEnabled"] = "false" });
        await using var scope = provider.CreateAsyncScope();
        var owner = scope.ServiceProvider.GetRequiredService<CollaborationService>();
        var saved = (await owner.GetWorkspaceAsync()).Threads.Single(item => item.Subject == subject);
        Assert.Contains(saved.ThreadId.ToString("D"), page.Url, StringComparison.Ordinal);

        await AcceptedSelectionAsync(page, saved.ThreadId, unread: true);
        await page.GetByTestId("collaboration-filter-unread").ClickAsync();
        await page.GetByTestId("collaboration-reply-message").FillAsync("Unsent notification draft");
        await page.GetByTestId("collaboration-mark-read").ClickAsync();
        await AcceptedSelectionAsync(page, saved.ThreadId, unread: false);
        Assert.False((await owner.GetWorkspaceAsync(saved.ThreadId)).SelectedThread!.IsUnread);
        await Assertions.Expect(page.GetByTestId("collaboration-reply-message")).ToHaveValueAsync("Unsent notification draft");
        await Assertions.Expect(page.GetByTestId("collaboration-reply-retained")).ToBeVisibleAsync();
        await page.ScreenshotAsync(new() { Path = Path.Combine(artifacts, "production-retained-reply.png") });
        await page.GetByRole(AriaRole.Button, new() { Name = "Clear", Exact = true }).ClickAsync();
        await page.GetByTestId("collaboration-refresh").ClickAsync();
        await Assertions.Expect(page.GetByTestId("collaboration-inbox-item").Filter(new() { HasText = subject })).ToHaveCountAsync(0);
        await Assertions.Expect(page.GetByTestId("collaboration-workspace")).Not.ToHaveAttributeAsync("data-selected-thread-id", saved.ThreadId.ToString("D"));
        await page.GetByTestId("collaboration-tabs").GetByRole(AriaRole.Tab, new() { Name = "Threads", Exact = false }).ClickAsync();
        await page.GetByTestId("collaboration-thread-item").Filter(new() { HasText = subject }).GetByRole(AriaRole.Button).ClickAsync();
        await AcceptedSelectionAsync(page, saved.ThreadId, unread: false);
        await page.GetByTestId("collaboration-reply-kind").SelectOptionAsync(nameof(CollaborationMessageKind.System));
        await page.GetByTestId("collaboration-reply-message").FillAsync("Saved local reply");
        await page.GetByTestId("collaboration-reply-message").FocusAsync();
        await Assertions.Expect(page.GetByTestId("collaboration-reply-message")).ToBeFocusedAsync();
        await page.GetByTestId("collaboration-reply-submit").ClickAsync();
        await Assertions.Expect(page.GetByTestId("collaboration-thread-message-item")).ToHaveCountAsync(2);
        var detail = (await owner.GetWorkspaceAsync(saved.ThreadId)).SelectedThread!;
        Assert.Equal("Saved local reply", detail.Messages.Last().Body);
        Assert.Equal(CollaborationMessageKind.System, detail.Messages.Last().MessageKind);
        Assert.False(detail.IsUnread);
        await page.GetByTestId("collaboration-tabs").GetByRole(AriaRole.Tab, new() { Name = "Inbox", Exact = false }).ClickAsync();
        await page.GetByTestId("collaboration-filter-all").ClickAsync();
        await Assertions.Expect(page.GetByTestId("collaboration-inbox-item").Filter(new() { HasText = subject })).ToBeVisibleAsync();
        await ReadyAsync(page);
        var escalationSubject = $"Browser escalation {Guid.NewGuid():N}";
        await page.GetByTestId("collaboration-create-toggle").ClickAsync();
        await page.GetByTestId("collaboration-thread-subject").FillAsync(escalationSubject);
        await page.GetByTestId("collaboration-thread-kind").SelectOptionAsync(nameof(CollaborationInboxItemKind.Escalation));
        await page.GetByTestId("collaboration-thread-message").FillAsync("Escalation created through the production form.");
        await page.GetByTestId("collaboration-thread-review").ClickAsync();
        await Assertions.Expect(page.GetByTestId("collaboration-thread-create")).ToContainTextAsync("Create escalation");
        await page.GetByTestId("collaboration-thread-create").ClickAsync();
        await Assertions.Expect(page.GetByTestId("collaboration-thread-title")).ToHaveTextAsync(escalationSubject);
        var escalation = (await owner.GetWorkspaceAsync()).Threads.Single(item => item.Subject == escalationSubject);
        await AcceptedSelectionAsync(page, escalation.ThreadId, unread: true);
        await Assertions.Expect(page.GetByTestId("collaboration-tabs").GetByRole(AriaRole.Tab, new() { Name = "Escalations", Exact = false })).ToHaveAttributeAsync("aria-selected", "true");
        var escalationDetail = (await owner.GetWorkspaceAsync(escalation.ThreadId)).SelectedThread!;
        Assert.Equal(CollaborationInboxItemKind.Escalation, escalationDetail.ItemKind);
        Assert.Equal("Escalation created through the production form.", Assert.Single(escalationDetail.Messages).Body);
        const string escalationDraft = "Keep this escalation draft on its original thread";
        await page.GetByTestId("collaboration-reply-message").FillAsync(escalationDraft);
        await page.GetByTestId("collaboration-tabs").GetByRole(AriaRole.Tab, new() { Name = "Threads", Exact = false }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("collaboration-reply-message")).ToHaveValueAsync(escalationDraft);
        await page.GetByTestId("collaboration-thread-item").Filter(new() { HasText = subject }).GetByRole(AriaRole.Button).ClickAsync();
        await Assertions.Expect(page.GetByTestId("collaboration-thread-title")).ToHaveTextAsync(subject);
        await Assertions.Expect(page.GetByTestId("collaboration-reply-message")).ToHaveValueAsync(string.Empty);
        await page.GetByTestId("collaboration-tabs").GetByRole(AriaRole.Tab, new() { Name = "Escalations", Exact = false }).ClickAsync();
        await page.GetByTestId("collaboration-escalation-item").Filter(new() { HasText = escalationSubject }).GetByRole(AriaRole.Button).ClickAsync();
        await AcceptedSelectionAsync(page, escalation.ThreadId, unread: true);
        await Assertions.Expect(page.GetByTestId("collaboration-reply-message")).ToHaveValueAsync(escalationDraft);
        await page.GetByRole(AriaRole.Button, new() { Name = "Clear", Exact = true }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("collaboration-reply-message")).ToHaveValueAsync(string.Empty);
        Assert.Single((await owner.GetWorkspaceAsync(escalation.ThreadId)).SelectedThread!.Messages);
        await page.GotoAsync($"{fixture.BaseUrl}/collaboration?threadId={escalation.ThreadId:D}");
        await ReadyAsync(page);
        await page.ReloadAsync();
        await ReadyAsync(page);
        await AcceptedSelectionAsync(page, escalation.ThreadId, unread: true);
        await Assertions.Expect(page.GetByTestId("collaboration-tabs").GetByRole(AriaRole.Tab, new() { Name = "Escalations", Exact = false })).ToHaveAttributeAsync("aria-selected", "true");
        await page.ScreenshotAsync(new() { Path = Path.Combine(artifacts, "production-escalation-deep-link.png") });

        await page.GotoAsync($"{fixture.BaseUrl}/collaboration?threadId={saved.ThreadId:D}");
        await ReadyAsync(page);
        await Assertions.Expect(page.GetByTestId("collaboration-thread-message-item")).ToHaveCountAsync(2);
        await page.ReloadAsync();
        await ReadyAsync(page);
        await Assertions.Expect(page.GetByTestId("collaboration-thread-title")).ToHaveTextAsync(subject);
        Assert.False(await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth > document.documentElement.clientWidth"));
        await page.ScreenshotAsync(new() { Path = Path.Combine(artifacts, "production-deep-link.png"), FullPage = true });
        await page.GetByTestId("collaboration-open-context").ClickAsync();
        await page.WaitForURLAsync("**/scheduler");
        await Assertions.Expect(page.GetByTestId("scheduler-tab-new")).ToBeVisibleAsync();
        await page.GoBackAsync();
        await ReadyAsync(page);
        await Assertions.Expect(page.GetByTestId("collaboration-thread-title")).ToHaveTextAsync(subject);
        Assert.Contains($"threadId={saved.ThreadId:D}", page.Url, StringComparison.Ordinal);
        await page.GotoAsync($"{fixture.BaseUrl}/collaboration?threadId={Guid.NewGuid():D}");
        await ReadyAsync(page);
        await Assertions.Expect(page.GetByText("Thread not found", new() { Exact = true })).ToBeVisibleAsync();
        Assert.True(failedAssets.Count == 0, string.Join(Environment.NewLine, failedAssets.Distinct()));
        Assert.Empty(errors);
        var serverLog = fixture.GetLogSnapshot(1000);
        await File.WriteAllTextAsync(Path.Combine(artifacts, "production-server.log"), serverLog);
        Assert.DoesNotContain("Unhandled exception", serverLog, StringComparison.OrdinalIgnoreCase);
    }

    private static Task AcceptedSelectionAsync(IPage page, Guid threadId, bool unread) =>
        Assertions.Expect(page.Locator($"[data-testid=collaboration-workspace][data-phase=ready][data-selected-thread-id='{threadId:D}'][data-selected-unread='{unread.ToString().ToLowerInvariant()}']")).ToHaveCountAsync(1);

    internal static async Task ReadyAsync(IPage page) {
        var workspace = page.GetByTestId("collaboration-workspace");
        await Assertions.Expect(workspace).ToHaveAttributeAsync("data-interactive", "true", new() { Timeout = 30_000 });
        await Assertions.Expect(workspace).ToHaveAttributeAsync("data-phase", "ready", new() { Timeout = 30_000 });
    }
}
