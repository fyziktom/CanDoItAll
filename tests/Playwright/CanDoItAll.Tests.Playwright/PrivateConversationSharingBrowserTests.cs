using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using CanDoItAll.Modules.Workspace.ApiAccess;
using Microsoft.Playwright;

namespace CanDoItAll.Tests.Playwright;

public sealed partial class SharedWorkspaceBrowserTests {
    [Fact]
    public async Task Private_read_only_thread_links_bind_the_recipient_and_can_be_revoked_or_replaced_by_a_group() {
        await using var shared = new ApiAccessProductionHost();
        var password = ApiAccessProductionHost.Secret();
        await shared.StartAsync(password, overrides: SharedSettings(shared), readinessPath: "/health");
        using var login = await shared.Client.PostAsJsonAsync("/api/access/login", new ApiLoginRequest("admin", password));
        login.EnsureSuccessStatusCode();
        var bearer = (await login.Content.ReadFromJsonAsync<ApiLoginResult>())!.Token;
        shared.ProtectSecrets(bearer);
        shared.Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        foreach (var (username, display) in new[] { ("alex", "Alex Author"), ("robin", "Robin Reader"), ("kim", "Kim Manager") }) {
            using var created = await shared.Client.PostAsJsonAsync("/api/access/users", new ApiUserCreateRequest(username, display, password, true, []));
            created.EnsureSuccessStatusCode();
        }
        shared.Client.DefaultRequestHeaders.Authorization = null;

        using var playwright = await Microsoft.Playwright.Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync();
        var options = new BrowserNewContextOptions { IgnoreHTTPSErrors = true, ViewportSize = new() { Width = 1600, Height = 1000 } };
        await using var writers = await browser.NewContextAsync(options);
        await using var peers = await browser.NewContextAsync(options);
        await using var guests = await browser.NewContextAsync(options);
        var author = await SignInAsync(writers, shared, "alex", password);
        var peer = await SignInAsync(peers, shared, "robin", password);
        var guest = await guests.NewPageAsync();
        await OpenPageAsync(author, "Conversations");
        await Assertions.Expect(author.GetByTestId("private-workspace")).ToHaveAttributeAsync("data-interactive", "true");
        await author.GetByTestId("private-new").ClickAsync();
        await author.GetByTestId("private-directory-user").Filter(new() { HasText = "Robin Reader" }).ClickAsync();
        await author.GetByTestId("private-create").ClickAsync();
        await Assertions.Expect(author.GetByTestId("private-title")).ToHaveTextAsync("Robin Reader");
        await author.GetByTestId("private-settings").ClickAsync();
        await Assertions.Expect(author.GetByTestId("private-settings-voice-restricted")).ToBeVisibleAsync();
        await author.Keyboard.PressAsync("Escape");
        await Assertions.Expect(author.GetByTestId("private-settings-dialog")).ToBeHiddenAsync();
        await Assertions.Expect(author.GetByTestId("private-voice-start")).ToHaveCountAsync(0);
        await Assertions.Expect(author.GetByTestId("private-voice")).ToHaveCountAsync(0);
        const string first = "Please check the revised delivery schedule.";
        await author.GetByTestId("private-compose").FillAsync(first);
        await author.GetByTestId("private-send").ClickAsync();
        await Assertions.Expect(author.GetByTestId("private-message")).ToContainTextAsync(first);
        var original = author.Url;
        await author.GetByTestId("private-share-thread").ClickAsync();
        var kim = author.GetByTestId("share-person").Filter(new() { HasText = "Kim Manager" });
        await kim.ClickAsync();
        await Assertions.Expect(author.GetByTestId("share-create")).ToBeEnabledAsync();
        await CaptureConversationAsync(author, "share-create");
        await author.GetByTestId("share-create").ClickAsync();
        var link = await author.GetByTestId("share-url").InputValueAsync();
        Assert.StartsWith(shared.HttpsUrl + "/conversations/shared/", link, StringComparison.Ordinal);
        using var anonymous = await shared.Client.GetAsync(link);
        Assert.Equal(HttpStatusCode.Redirect, anonymous.StatusCode);
        await peer.GotoAsync(link);
        await Assertions.Expect(peer.GetByTestId("shared-thread-unavailable")).ToBeVisibleAsync();
        await Assertions.Expect(peer.GetByTestId("shared-thread-message")).ToHaveCountAsync(0);
        var grantId = new Uri(link).Segments[^1];
        const string loginPath = "/team/sign-in";
        foreach (var malformed in new[] { "//invalid.example/", $"{grantId}/more", $"{grantId}&threadShare={grantId}", Guid.Empty.ToString("D") }) {
            await guest.GotoAsync($"{shared.HttpsUrl}{loginPath}?threadShare={malformed}");
            await Assertions.Expect(guest.Locator("form")).ToHaveAttributeAsync("action", loginPath);
        }
        await guest.GotoAsync(link);
        var expectedLogin = $"{loginPath}?threadShare={grantId}";
        await Assertions.Expect(guest.Locator("form")).ToHaveAttributeAsync("action", expectedLogin);
        var account = guest.GetByLabel("Account", new() { Exact = true });
        var secret = guest.GetByLabel("Password", new() { Exact = true });
        await account.FillAsync("kim");
        await secret.FillAsync(ApiAccessProductionHost.Secret());
        await secret.PressAsync("Enter");
        await Assertions.Expect(guest.GetByRole(AriaRole.Alert)).ToContainTextAsync("not accepted");
        await Assertions.Expect(guest.Locator("form")).ToHaveAttributeAsync("action", expectedLogin);
        await account.FillAsync("kim");
        await secret.FillAsync(password);
        await secret.PressAsync("Enter");
        await guest.WaitForURLAsync(link);
        await Assertions.Expect(guest.GetByTestId("shared-thread-readonly")).ToBeVisibleAsync();
        await Assertions.Expect(guest.GetByTestId("shared-thread-message")).ToContainTextAsync(first);
        await Assertions.Expect(guest.GetByTestId("private-compose")).ToHaveCountAsync(0);
        await CaptureConversationAsync(guest, "share-readonly");

        await peer.GotoAsync(original);
        await Assertions.Expect(peer.GetByTestId("private-workspace")).ToHaveAttributeAsync("data-interactive", "true");
        await Assertions.Expect(peer.GetByTestId("private-message")).ToHaveCountAsync(1);
        const string later = "A second shipment arrives on Friday.";
        await peer.GetByTestId("private-compose").FillAsync(later);
        await peer.GetByTestId("private-send").ClickAsync();
        await Assertions.Expect(peer.GetByTestId("private-message").Last).ToContainTextAsync(later);
        await guest.ReloadAsync();
        await Assertions.Expect(guest.GetByTestId("shared-thread-message")).ToHaveCountAsync(1);
        await Assertions.Expect(guest.GetByTestId("shared-thread-readonly")).Not.ToContainTextAsync(later);
        await author.GetByTestId("share-mode-manage").ClickAsync();
        var grant = author.GetByTestId("share-grant");
        await Assertions.Expect(grant).ToContainTextAsync("First opened");
        await CaptureConversationAsync(author, "share-manage");
        await grant.GetByTestId("share-revoke").ClickAsync();
        await Assertions.Expect(grant).ToContainTextAsync("Revoked");
        await guest.ReloadAsync();
        await Assertions.Expect(guest.GetByTestId("shared-thread-unavailable")).ToBeVisibleAsync();
        await Assertions.Expect(guest.GetByTestId("shared-thread-message")).ToHaveCountAsync(0);
        await author.GetByTestId("share-mode-link").ClickAsync();
        await kim.ClickAsync();
        await author.GetByTestId("share-follow").CheckAsync();
        await author.GetByTestId("share-create").ClickAsync();
        var following = await author.GetByTestId("share-url").InputValueAsync();
        Assert.NotEqual(link, following);
        await guest.GotoAsync(following);
        var messages = guest.GetByTestId("shared-thread-message");
        await Assertions.Expect(messages).ToHaveCountAsync(2);
        const string update = "The revised schedule is ready.";
        await peer.GetByTestId("private-compose").FillAsync(update);
        await peer.GetByTestId("private-send").ClickAsync();
        await Assertions.Expect(peer.GetByTestId("private-message").Last).ToContainTextAsync(update);
        await guest.GetByTestId("shared-thread-refresh").ClickAsync();
        await Assertions.Expect(messages.Last).ToContainTextAsync(update);
        await author.GetByTestId("share-mode-manage").ClickAsync();
        await grant.Filter(new() { HasText = "Includes new messages" }).GetByTestId("share-revoke").ClickAsync();
        await Assertions.Expect(guest.GetByTestId("shared-thread-unavailable")).ToBeVisibleAsync(new() { Timeout = 25000 });
        await Assertions.Expect(messages).ToHaveCountAsync(0);

        await author.GotoAsync(original);
        await Assertions.Expect(author.GetByTestId("private-workspace")).ToHaveAttributeAsync("data-interactive", "true");
        await Assertions.Expect(author.GetByTestId("private-message").Last).ToContainTextAsync(update);
        await author.GetByTestId("private-share-thread").ClickAsync();
        await author.GetByTestId("share-mode-person").ClickAsync();
        await kim.ClickAsync();
        const string title = "Delivery review";
        await author.GetByTestId("share-group-title").FillAsync(title);
        await Assertions.Expect(author.GetByTestId("share-invite")).ToBeEnabledAsync();
        await CaptureConversationAsync(author, "share-invite");
        await author.GetByTestId("share-invite").ClickAsync();
        await Assertions.Expect(author.GetByTestId("share-open-group")).ToBeVisibleAsync();
        await guest.GotoAsync(shared.HttpsUrl + "/conversations");
        await Assertions.Expect(guest.GetByTestId("private-workspace")).ToHaveAttributeAsync("data-interactive", "true");
        await guest.GetByTestId("private-conversation").Filter(new() { HasText = title }).GetByRole(AriaRole.Button).ClickAsync();
        await Assertions.Expect(guest.GetByTestId("private-compose")).ToHaveCountAsync(0);
        await guest.GetByTestId("private-accept").ClickAsync();
        await Assertions.Expect(guest.GetByTestId("private-message")).ToHaveCountAsync(3);
        await Assertions.Expect(guest.GetByTestId("private-message").First).ToContainTextAsync(first);
        await Assertions.Expect(guest.GetByTestId("private-message").Last).ToContainTextAsync(update);
        await guest.GetByTestId("private-compose").FillAsync("Approved");
        await guest.GetByTestId("private-send").ClickAsync();
        await Assertions.Expect(guest.GetByTestId("private-message").Last).ToContainTextAsync("Approved");
        var group = new Uri(guest.Url);
        var anchor = Guid.Parse((await guest.GetByTestId("private-message").First.GetAttributeAsync("data-message-id"))!);
        await guest.GotoAsync(original);
        await Assertions.Expect(guest.GetByTestId("private-error")).ToContainTextAsync("unavailable");

        await using var signedOut = await browser.NewContextAsync(options);
        var returning = await signedOut.NewPageAsync();
        var anchoredQuery = $"{group.Query}&messageId={anchor:D}";
        foreach (var malformed in new[] {
            "?conversationId=//invalid.example", $"?conversationId={Guid.Empty:D}", $"?messageId={anchor:D}",
            $"{group.Query}&messageId=missing", $"{group.Query}&conversationId={anchor:D}",
            $"{anchoredQuery}&messageId={anchor:D}", $"{group.Query}&threadShare={grantId}",
            $"{group.Query}&returnUrl=//invalid.example"
        }) {
            await returning.GotoAsync($"{shared.HttpsUrl}/conversations{malformed}");
            await Assertions.Expect(returning.Locator("form")).ToHaveAttributeAsync("action", loginPath);
        }
        await returning.GotoAsync($"{shared.HttpsUrl}{loginPath}{group.Query}&threadShare={grantId}");
        await Assertions.Expect(returning.Locator("form")).ToHaveAttributeAsync("action", loginPath);
        await returning.GotoAsync(group.AbsoluteUri);
        await Assertions.Expect(returning.Locator("form")).ToHaveAttributeAsync("action", loginPath + group.Query);
        var anchored = shared.HttpsUrl + group.AbsolutePath + anchoredQuery;
        await returning.GotoAsync(anchored);
        await Assertions.Expect(returning.Locator("form")).ToHaveAttributeAsync("action", loginPath + anchoredQuery);
        var accountInput = returning.GetByLabel("Account", new() { Exact = true });
        var passphrase = returning.GetByLabel("Password", new() { Exact = true });
        await accountInput.FillAsync("alex");
        await passphrase.FillAsync(ApiAccessProductionHost.Secret());
        await passphrase.PressAsync("Enter");
        await Assertions.Expect(returning.GetByRole(AriaRole.Alert)).ToContainTextAsync("not accepted");
        await Assertions.Expect(returning.Locator("form")).ToHaveAttributeAsync("action", loginPath + anchoredQuery);
        await accountInput.FillAsync("alex");
        await passphrase.FillAsync(password);
        await passphrase.PressAsync("Enter");
        await returning.WaitForURLAsync(anchored);
        await Assertions.Expect(returning.GetByTestId("private-workspace")).ToHaveAttributeAsync("data-interactive", "true");
        await Assertions.Expect(returning.GetByTestId("private-title")).ToHaveTextAsync(title);
        await Assertions.Expect(returning.Locator($"[data-message-id='{anchor:D}'][aria-current=true]")).ToContainTextAsync(first);
        await Assertions.Expect(returning.GetByTestId("private-message").Last).ToContainTextAsync("Approved");
        await CaptureConversationAsync(returning, "group-sign-in-anchor");
    }
}
