using CanDoItAll.Modules.Collaboration;
using CanDoItAll.Web.Collaboration;
using Microsoft.Playwright;

namespace CanDoItAll.Tests.Playwright;

public sealed partial class SharedWorkspaceBrowserTests {
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Conversation_search_limits_validate_persist_and_reset_for_the_instance_owner(bool shared) {
        await using var host = new ApiAccessProductionHost();
        var settings = shared ? SharedSettings(host) : new Dictionary<string, string?>();
        const string section = ConversationDefaults.SectionName + ":" + nameof(ConversationDefaults.TagSearch);
        settings[section + ":" + nameof(ConversationSearchPolicy.LifetimeSeconds)] = "62";
        settings[section + ":" + nameof(ConversationSearchPolicy.MaxPages)] = "8";
        var expectedRoot = Path.Combine(host.RootPath, "control-plane");
        Assert.Equal(expectedRoot, host.OwnedDatabaseProfile.CreateEnvironmentVariables(settings)["ControlPlane__RootPath"]);
        var document = Path.Combine(expectedRoot, "conversation-search.json");
        Assert.False(File.Exists(document));
        var password = ApiAccessProductionHost.Secret();
        await host.StartAsync(password, overrides: settings, readinessPath: "/health");
        using var playwright = await Microsoft.Playwright.Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync();
        var desktop = new BrowserNewContextOptions { IgnoreHTTPSErrors = true, ViewportSize = new() { Width = 1600, Height = 1000 } };
        await using var context = await browser.NewContextAsync(desktop);
        var page = shared ? await SignInAsync(context, host, "admin", password) : await context.NewPageAsync();
        var url = host.HttpsUrl + "/settings";
        await page.GotoAsync(url);
        if (!shared) {
            await PlaywrightAppFixture.CompleteDatabaseStartupAsync(page);
        }
        var form = page.GetByTestId("conversation-search-settings");
        var seconds = page.GetByTestId("conversation-search-lifetime");
        var pages = page.GetByTestId("conversation-search-pages");
        var save = page.GetByTestId("conversation-search-save");
        var reset = page.GetByTestId("conversation-search-reset");
        var status = page.GetByTestId("conversation-search-status");
        await ExpectLimitsAsync("62", "8");
        await Assertions.Expect(reset).ToBeDisabledAsync();

        await seconds.FillAsync("0");
        await pages.FillAsync("51");
        await save.ClickAsync();
        await Assertions.Expect(seconds).ToBeFocusedAsync();
        Assert.True(await seconds.EvaluateAsync<bool>("input => input.validity.rangeUnderflow"));
        Assert.True(await pages.EvaluateAsync<bool>("input => input.validity.rangeOverflow"));
        await Assertions.Expect(status).ToHaveCountAsync(0);
        Assert.False(File.Exists(document));

        await seconds.FillAsync("300");
        await pages.FillAsync("1");
        await save.ClickAsync();
        await Assertions.Expect(status).ToContainTextAsync("saved");
        Assert.True(File.Exists(document));
        await page.ReloadAsync();
        await ExpectLimitsAsync("300", "1");
        await Assertions.Expect(reset).ToBeEnabledAsync();
        await form.ScrollIntoViewIfNeededAsync();
        Assert.True(await form.EvaluateAsync<bool>("form => form.scrollWidth <= form.clientWidth + 1"));
        var lifetimeBox = (await seconds.BoundingBoxAsync())!;
        var resetBox = (await reset.BoundingBoxAsync())!;
        Assert.InRange(resetBox.Y + resetBox.Height / 2, lifetimeBox.Y, lifetimeBox.Y + lifetimeBox.Height);
        await CaptureConversationAsync(page, shared ? "search-settings-shared" : "search-settings-personal");
        await reset.ClickAsync();
        await Assertions.Expect(status).ToContainTextAsync("restored");
        await ExpectLimitsAsync("62", "8");
        await page.ReloadAsync();
        await ExpectLimitsAsync("62", "8");
        await Assertions.Expect(reset).ToBeDisabledAsync();

        if (shared) {
            var memberPassword = ApiAccessProductionHost.Secret();
            host.ProtectSecrets(memberPassword);
            await OpenPageAsync(page, "User accounts");
            await page.GetByTestId("api-user-create").ClickAsync();
            await page.GetByTestId("api-user-name").FillAsync("search-reader");
            await page.GetByTestId("api-user-display-name").FillAsync("Search reader");
            await page.GetByTestId("api-user-password").FillAsync(memberPassword);
            await page.GetByTestId("api-user-save").ClickAsync();
            await Assertions.Expect(page.GetByTestId("api-users-table")).ToContainTextAsync("search-reader");
            await using var members = await browser.NewContextAsync(desktop);
            var reader = await SignInAsync(members, host, "search-reader", memberPassword);
            Assert.Equal(404, (await members.APIRequest.GetAsync(url)).Status);
            await reader.EvaluateAsync("() => Blazor.navigateTo('/settings')");
            await Assertions.Expect(reader.GetByRole(AriaRole.Heading, new() { Name = "Page unavailable" }).Last).ToBeVisibleAsync();
            await Assertions.Expect(reader.GetByTestId("conversation-search-settings")).ToHaveCountAsync(0);
        }

        async Task ExpectLimitsAsync(string lifetime, string count) {
            await Assertions.Expect(seconds).ToHaveValueAsync(lifetime, new() { Timeout = 20000 });
            await Assertions.Expect(pages).ToHaveValueAsync(count);
        }
    }
}
