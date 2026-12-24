using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using CanDoItAll.Modules.Workspace.ApiAccess;
using Microsoft.Playwright;

namespace CanDoItAll.Tests.Playwright;

[Trait("Category", "Playwright")]
[Trait("Category", "HostPlatform")]
public sealed class PromptFirewallApiWindowBrowserTests {
    [Fact]
    public async Task Admin_can_open_and_close_http_administration_without_publishing_the_draft() {
        const string path = "/api/prompt-firewall";
        var password = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var fixture = new PlaywrightAppFixture {
            RuntimeConfiguration = new Dictionary<string, string?> {
                ["Api:Authorization:Enabled"] = "true",
                ["Api:Authorization:SigningKey"] = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)),
                ["Api:UserAuthentication:Enabled"] = "true",
                ["Api:UserAuthentication:AllowLoopbackHttp"] = "true",
                ["Api:BootstrapAdmin:PasswordHash"] = new ApiPasswordService().Hash(password)
            }
        };
        await fixture.InitializeAsync();
        try {
            Assert.NotNull(fixture.DatabaseConnectionString);
            using var client = new HttpClient { BaseAddress = new Uri(fixture.BaseUrl) };
            using var login = await client.PostAsJsonAsync("/api/access/login", new ApiLoginRequest("admin", password));
            login.EnsureSuccessStatusCode();
            var identity = await login.Content.ReadFromJsonAsync<ApiLoginResult>();
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", identity!.Token);
            using var locked = await client.GetAsync(path);
            Assert.Equal(HttpStatusCode.Forbidden, locked.StatusCode);

            await using var context = await fixture.Browser.NewContextAsync(new() {
                ViewportSize = new ViewportSize { Width = 1440, Height = 900 }
            });
            var page = await context.NewPageAsync();
            await page.GotoAsync($"{fixture.BaseUrl}/settings?tab=prompt-firewall");
            await PlaywrightAppFixture.CompleteDatabaseStartupAsync(page);
            await Assertions.Expect(page.GetByTestId("policy-api-status")).ToContainTextAsync("Closed");
            var draft = page.GetByTestId("policy-name");
            await draft.FillAsync("Keep this draft");
            await page.GetByTestId("policy-api-open").ClickAsync();
            await Assertions.Expect(page.GetByTestId("policy-api-status")).ToContainTextAsync("Open until");
            await Assertions.Expect(page.GetByTestId("policy-api-close")).ToBeInViewportAsync();
            using var opened = await client.GetAsync(path);
            Assert.Equal(HttpStatusCode.OK, opened.StatusCode);
            var status = await client.GetFromJsonAsync<ApiAccessStatus>("/api/access/status");
            Assert.InRange(status!.PromptFirewallManagementUntilUtc!.Value, DateTimeOffset.UtcNow.AddMinutes(13), DateTimeOffset.UtcNow.AddMinutes(15));
            if (Environment.GetEnvironmentVariable("CANDOITALL_PLAYWRIGHT_EVIDENCE_ROOT") is { Length: > 0 } root) {
                await page.ScreenshotAsync(new() { Path = Path.Combine(root, "firewall-api-open.png") });
            }
            await page.GetByTestId("policy-api-close").ClickAsync();
            await Assertions.Expect(page.GetByTestId("policy-api-status")).ToContainTextAsync("Closed");
            using var closed = await client.GetAsync(path);
            Assert.Equal(HttpStatusCode.Forbidden, closed.StatusCode);
            await Assertions.Expect(draft).ToHaveValueAsync("Keep this draft");
            await Assertions.Expect(page.GetByTestId("policy-status")).ToContainTextAsync("Live · Off");
        } finally {
            await fixture.DisposeAsync();
        }
    }
}
