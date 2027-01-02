using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using CanDoItAll.Modules.Collaboration;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.Modules.Workspace.ApiAccess;
using CanDoItAll.SharedKernel;
using CanDoItAll.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;

namespace CanDoItAll.Tests.Playwright;

public sealed partial class SharedWorkspaceBrowserTests {
    [Fact]
    public async Task Private_conversations_isolate_inboxes_history_tags_and_project_access_across_browser_sessions() {
        await using var shared = new ApiAccessProductionHost();
        var password = ApiAccessProductionHost.Secret();
        using var scanner = new TransferScannerFixture();
        var settings = SharedSettings(shared);
        settings[SharedTransferOptions.SectionName + ":LocalClamAvPort"] = scanner.Port.ToString(System.Globalization.CultureInfo.InvariantCulture);
        await shared.StartAsync(password, overrides: settings, readinessPath: "/health");
        var route = shared.HttpsUrl + "/conversations";
        using var anonymous = await shared.Client.GetAsync("/conversations");
        Assert.Equal(HttpStatusCode.Redirect, anonymous.StatusCode);
        using var login = await shared.Client.PostAsJsonAsync("/api/access/login", new ApiLoginRequest("admin", password));
        login.EnsureSuccessStatusCode();
        var bearer = (await login.Content.ReadFromJsonAsync<ApiLoginResult>())!.Token;
        shared.ProtectSecrets(bearer);
        shared.Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        var authorAccount = await CreatePersonAsync("author", "Alex Author", [ApiAccessScopeNames.ReadProjects, ApiAccessScopeNames.WriteProjects, ApiAccessScopeNames.ReadCrmHr]);
        var readerAccount = await CreatePersonAsync("reader", "Robin Reader", [ApiAccessScopeNames.ReadProjects]);
        var guestAccount = await CreatePersonAsync("guest", "Glen Guest", []);
        await CreatePersonAsync("disabled", "Disabled account", [], enabled: false);
        shared.Client.DefaultRequestHeaders.Authorization = null;

        await using var db = new ProjectsDbContext(new DbContextOptionsBuilder<ProjectsDbContext>()
            .UseNpgsql(shared.OwnedDatabaseProfile.ConnectionString).Options);
        var project = new Project { Name = "Restricted delivery", Slug = "restricted-delivery" };
        db.Add(project);
        await db.SaveChangesAsync();
        await GrantAsync(authorAccount.Id, ProjectMemberRole.Editor);

        using var playwright = await Microsoft.Playwright.Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new() { Headless = true });
        var options = new BrowserNewContextOptions { IgnoreHTTPSErrors = true, ViewportSize = new() { Width = 1920, Height = 1080 } };
        await using (var adminContext = await browser.NewContextAsync(options)) {
            var admin = await SignInAsync(adminContext, shared, "admin", password);
            await Assertions.Expect(admin.GetByTestId("shell-nav-conversations")).ToHaveCountAsync(0);
            Assert.Equal(404, (await adminContext.APIRequest.GetAsync(route)).Status);
        }
        await using var authorContext = await browser.NewContextAsync(options);
        await using var readerContext = await browser.NewContextAsync(options);
        await using var guestContext = await browser.NewContextAsync(options);
        var author = await OpenAsAsync(authorContext, authorAccount);
        var reader = await OpenAsAsync(readerContext, readerAccount);
        var guest = await OpenAsAsync(guestContext, guestAccount);

        await author.GetByTestId("private-new").ClickAsync();
        await Assertions.Expect(author.GetByTestId("private-directory-user")).ToHaveCountAsync(2);
        await ChooseRecipientAsync(author, readerAccount.DisplayName);
        await author.GetByTestId("private-create").ClickAsync();
        await Assertions.Expect(author.GetByTestId("private-title")).ToHaveTextAsync(readerAccount.DisplayName);
        const string message = "Please check the revised schedule.";
        await SendAsync(author, message);
        await Assertions.Expect(author.GetByTestId("private-transcript")).ToHaveAttributeAsync("data-position-ready", "true");
        var privateUrl = author.Url;
        Assert.Contains("conversationId=", privateUrl, StringComparison.Ordinal);
        await reader.GetByTestId("private-refresh").ClickAsync();
        await Assertions.Expect(reader.GetByTestId("shell-nav-badge-conversations")).ToHaveTextAsync("1", new() { Timeout = 20000 });
        await Assertions.Expect(author.GetByTestId("shell-nav-badge-conversations")).ToHaveCountAsync(0);
        await SelectConversationAsync(reader, authorAccount.DisplayName);
        await Assertions.Expect(reader.GetByTestId("private-message")).ToContainTextAsync(message);
        await using (var otherContext = await browser.NewContextAsync(options)) {
            var second = await OpenAsAsync(otherContext, readerAccount);
            var badge = second.GetByTestId("shell-nav-badge-conversations");
            await Assertions.Expect(badge).ToHaveTextAsync("1", new() { Timeout = 20000 });
            await SelectConversationAsync(second, authorAccount.DisplayName);
            await Assertions.Expect(second.GetByTestId("private-mark-read")).ToBeEnabledAsync();
            const string localDraft = "Private draft on another device";
            await second.GetByTestId("private-compose").FillAsync(localDraft);
            await reader.GetByTestId("private-mark-read").ClickAsync();
            await Assertions.Expect(reader.GetByTestId("shell-nav-badge-conversations")).ToHaveCountAsync(0);
            await Assertions.Expect(badge).ToHaveCountAsync(0, new() { Timeout = 25000 });
            await Assertions.Expect(second.GetByTestId("private-mark-read")).ToBeDisabledAsync(new() { Timeout = 15000 });
            await Assertions.Expect(second.GetByTestId("private-compose")).ToHaveValueAsync(localDraft);
            await Assertions.Expect(reader.GetByTestId("private-compose")).ToHaveValueAsync("");
            await Assertions.Expect(second.GetByTestId("private-message")).ToHaveCountAsync(1);
        }
        await guest.GotoAsync(privateUrl);
        await ReadyAsync(guest);
        await ExpectNoPrivateAccessAsync(guest, message);

        await author.GetByTestId("private-link").ClickAsync();
        await Assertions.Expect(author.GetByTestId("private-link-result")).ToHaveCountAsync(1);
        await author.GetByTestId("private-link-result").Filter(new() { HasText = project.Name }).ClickAsync();
        try {
            await Assertions.Expect(author.GetByText("Linked Project", new() { Exact = true })).ToBeVisibleAsync();
            await Assertions.Expect(author.GetByTestId("private-link-query")).ToHaveCountAsync(0);
        } catch (PlaywrightException failure) {
            throw new InvalidOperationException("The selected project was not attached to the draft." + Environment.NewLine +
                await author.GetByTestId("private-workspace").InnerTextAsync() + Environment.NewLine + shared.RedactedLogs(), failure);
        }
        const string linkMessage = "Open the project if you have access.";
        await SendAsync(author, linkMessage);
        await Assertions.Expect(author.GetByTestId("private-open-link")).ToBeVisibleAsync();
        await reader.GetByTestId("private-refresh").ClickAsync();
        await Assertions.Expect(reader.GetByTestId("private-message").Last).ToContainTextAsync(linkMessage);
        await Assertions.Expect(reader.GetByTestId("private-open-link")).ToHaveCountAsync(0);
        await Assertions.Expect(reader.GetByTestId("private-workspace")).Not.ToContainTextAsync(project.Name);
        await GrantAsync(readerAccount.Id, ProjectMemberRole.Reader);
        await reader.GetByTestId("private-refresh").ClickAsync();
        await reader.GetByTestId("private-open-link").ClickAsync();
        await reader.WaitForURLAsync($"{shared.HttpsUrl}/projects?project={project.Id:D}&lifetime={project.LifetimeId:D}");
        await Assertions.Expect(reader.GetByTestId("shared-projects")).ToContainTextAsync(project.Name);
        await reader.GotoAsync(privateUrl);
        await ReadyAsync(reader);

        const string tag = "Schedule review";
        await author.GetByTestId("private-message").Last.GetByTestId("private-tag").ClickAsync();
        await author.GetByTestId("private-tag-name").FillAsync(tag);
        await author.GetByTestId("private-tag-count").FillAsync("2");
        await CaptureConversationAsync(author, "tag-range");
        await author.GetByTestId("private-tag-save").ClickAsync();
        await Assertions.Expect(author.GetByTestId("private-message").Filter(new() { HasText = tag })).ToHaveCountAsync(2);
        var artifacts = Path.Combine(PlaywrightTestHostPaths.RepositoryRoot, "output", "playwright", "collaboration-review");
        Directory.CreateDirectory(artifacts);
        await author.ScreenshotAsync(new() { Path = Path.Combine(artifacts, "private-conversation.png"), FullPage = true });
        await VerifyConversationLayoutAsync(author, "thread");
        await author.GetByTestId("private-topic").Last.ClickAsync();
        await Assertions.Expect(author.GetByTestId("private-hit")).ToHaveCountAsync(2);
        await author.GetByTestId("private-result-tabs").GetByRole(AriaRole.Tab, new() { Name = "Chats" }).ClickAsync();
        var matchingChat = author.GetByTestId("private-chat-hit");
        await Assertions.Expect(matchingChat).ToContainTextAsync("2 matching messages");
        await matchingChat.ClickAsync();
        await author.WaitForURLAsync(url => url.Contains("tagTab=chats", StringComparison.Ordinal) &&
            !url.Contains("messageId=", StringComparison.Ordinal));
        await Assertions.Expect(author.GetByTestId("private-search-query")).ToBeVisibleAsync();
        await Assertions.Expect(matchingChat).ToBeVisibleAsync();
        await author.GetByTestId("private-close").ClickAsync();
        await Assertions.Expect(author.GetByTestId("private-search-query")).ToHaveCountAsync(0);
        await author.WaitForURLAsync(url => !url.Contains("tagFilter=", StringComparison.Ordinal));
        await Assertions.Expect(author.GetByTestId("private-message")).ToHaveCountAsync(2);
        Assert.DoesNotContain("messageId=", author.Url, StringComparison.Ordinal);
        await SearchByTagAsync(reader, tag);
        await Assertions.Expect(reader.GetByTestId("private-hit")).ToHaveCountAsync(2);
        await reader.GetByTestId("private-hit").Filter(new() { HasText = message }).ClickAsync();
        await reader.WaitForURLAsync("**messageId=**");
        await Assertions.Expect(reader.GetByTestId("private-message").First).ToContainTextAsync(message);
        await SearchByTagAsync(guest, tag);
        await Assertions.Expect(guest.GetByText("No matching messages.", new() { Exact = true })).ToBeVisibleAsync();
        await Assertions.Expect(guest.GetByTestId("private-hit")).ToHaveCountAsync(0);
        await guest.GetByTestId("private-result-tabs").GetByRole(AriaRole.Tab, new() { Name = "Chats" }).ClickAsync();
        await Assertions.Expect(guest.GetByText("No matching chats.", new() { Exact = true })).ToBeVisibleAsync();
        await Assertions.Expect(guest.GetByTestId("private-chat-hit")).ToHaveCountAsync(0);
        await reader.GetByTestId("private-archive").ClickAsync();
        await Assertions.Expect(reader.GetByTestId("private-archive")).ToContainTextAsync("Restore");
        await Assertions.Expect(reader.GetByTestId("private-hit")).ToHaveCountAsync(2);
        await Assertions.Expect(reader.GetByTestId("private-conversation")).ToHaveCountAsync(0);
        await reader.GetByTestId("private-archived").ClickAsync();
        await reader.WaitForURLAsync(url => url.Contains("archived=true", StringComparison.Ordinal) &&
            !url.Contains("tagFilter=", StringComparison.Ordinal));
        await Assertions.Expect(reader.GetByTestId("private-search-query")).ToHaveCountAsync(0);
        await Assertions.Expect(reader.GetByTestId("private-conversation")).ToHaveCountAsync(1);
        await SelectConversationAsync(reader, authorAccount.DisplayName);
        await author.GetByTestId("private-refresh").ClickAsync();
        await Assertions.Expect(author.GetByTestId("private-conversation")).ToContainTextAsync(readerAccount.DisplayName);

        await CheckConversationArchiveAsync(author, message, tag);
        await CheckConversationEntryAsync(author, shared, project, privateUrl);
        var (title, schedule) = await CheckConversationTaskAsync(author, shared, project, privateUrl);
        await reader.GotoAsync(privateUrl);
        await ReadyAsync(reader);
        var received = reader.GetByTestId("private-message");
        await Assertions.Expect(received.Last).ToContainTextAsync(schedule);
        await Assertions.Expect(received.Last.GetByTestId("private-open-link")).ToHaveCountAsync(0);
        await Assertions.Expect(received.Last).Not.ToContainTextAsync(title);
        await Assertions.Expect(received.GetByTestId("private-task-label")).ToHaveTextAsync(title);
        var membership = await db.Set<ProjectMembership>().SingleAsync(row =>
            row.AccountId == readerAccount.Id && row.ProjectId == project.Id && row.LifetimeId == project.LifetimeId);
        db.Remove(membership);
        await db.SaveChangesAsync();
        await reader.GetByTestId("private-refresh").ClickAsync();
        await Assertions.Expect(received.GetByTestId("private-link-unavailable")).ToBeVisibleAsync();
        await Assertions.Expect(received.GetByTestId("private-open-link")).ToHaveCountAsync(0);
        await Assertions.Expect(reader.GetByTestId("private-workspace")).Not.ToContainTextAsync(title);
        await Assertions.Expect(received.Last).ToContainTextAsync(schedule);
        await GrantAsync(readerAccount.Id, ProjectMemberRole.Reader);
        await reader.GetByTestId("private-refresh").ClickAsync();
        await Assertions.Expect(received.GetByTestId("private-task-label")).ToHaveTextAsync(title);
        await CheckReviewedBlockAsync(author, shared, project, message);
        await CheckConversationParentAsync(author, shared, project, privateUrl);
        const string group = "Delivery group";
        await author.GetByTestId("private-new").ClickAsync();
        await author.GetByTestId("private-kind").SelectOptionAsync(nameof(ConversationKind.Group));
        await author.GetByTestId("private-subject").FillAsync(group);
        await ChooseRecipientAsync(author, guestAccount.DisplayName);
        await author.GetByTestId("private-create").ClickAsync();
        await Assertions.Expect(author.GetByTestId("private-title")).ToHaveTextAsync(group);
        const string beforeJoining = "Only existing members see this.";
        await SendAsync(author, beforeJoining);
        await guest.GotoAsync(route);
        await ReadyAsync(guest);
        await SelectConversationAsync(guest, group);
        await Assertions.Expect(guest.GetByTestId("private-compose")).ToHaveCountAsync(0);
        await Assertions.Expect(guest.GetByTestId("private-invitation-scope")).ToContainTextAsync("after you accept");
        await Assertions.Expect(guest.GetByTestId("private-workspace")).Not.ToContainTextAsync(beforeJoining);
        await guest.GetByTestId("private-accept").ClickAsync();
        await Assertions.Expect(guest.GetByTestId("private-compose")).ToBeVisibleAsync();
        await Assertions.Expect(guest.GetByTestId("private-message")).ToHaveCountAsync(0);
        const string afterJoining = "Our first shared message.";
        await SendAsync(guest, afterJoining);
        await guest.GetByTestId("private-tag").ClickAsync();
        await guest.GetByTestId("private-tag-name").FillAsync(tag);
        await guest.GetByTestId("private-tag-save").ClickAsync();
        await guest.GetByTestId("private-topic").ClickAsync();
        await Assertions.Expect(guest.GetByTestId("private-hit")).ToHaveCountAsync(1);
        await guest.GetByTestId("private-hit").ClickAsync();
        await Assertions.Expect(guest.GetByTestId("private-hit")).ToContainTextAsync(afterJoining);
        await author.GetByTestId("private-refresh").ClickAsync();
        await Assertions.Expect(author.GetByTestId("private-message").Last).ToContainTextAsync(afterJoining);
        await author.GetByTestId("private-topic").ClickAsync();
        var tagged = author.GetByTestId("private-hit");
        await Assertions.Expect(tagged).ToHaveCountAsync(3);
        await tagged.Filter(new() { HasText = message }).ClickAsync();
        await Assertions.Expect(author.GetByTestId("private-title")).ToHaveTextAsync(readerAccount.DisplayName);
        await tagged.Filter(new() { HasText = afterJoining }).ClickAsync();
        await Assertions.Expect(author.GetByTestId("private-title")).ToHaveTextAsync(group);
        await author.GetByTestId("private-result-tabs").GetByRole(AriaRole.Tab, new() { Name = "Chats" }).ClickAsync();
        await Assertions.Expect(matchingChat).ToHaveCountAsync(2);
        await matchingChat.Filter(new() { HasText = readerAccount.DisplayName }).ClickAsync();
        await Assertions.Expect(author.GetByTestId("private-title")).ToHaveTextAsync(readerAccount.DisplayName);
        await matchingChat.Filter(new() { HasText = group }).ClickAsync();
        await Assertions.Expect(author.GetByTestId("private-title")).ToHaveTextAsync(group);
        await CaptureConversationAsync(author, "search-two-chats");
        await author.GetByTestId("private-close").ClickAsync();
        await author.GetByTestId("private-members").ClickAsync();
        var participants = author.GetByTestId("private-picker");
        await Assertions.Expect(participants).ToBeVisibleAsync();
        await CaptureConversationAsync(author, "group-members");
        await Assertions.Expect(participants.GetByTestId("private-member")).ToHaveCountAsync(2);
        var member = participants.GetByTestId("private-member").Filter(new() { HasText = guestAccount.DisplayName });
        await Assertions.Expect(member).ToContainTextAsync("Active");
        await member.GetByTestId("private-remove").ClickAsync();
        await author.GetByTestId("private-confirm").ClickAsync();
        await Assertions.Expect(author.GetByTestId("private-confirm")).ToHaveCountAsync(0);
        await Assertions.Expect(guest.GetByTestId("private-hit")).ToHaveCountAsync(0, new() { Timeout = 25000 });
        await Assertions.Expect(guest.GetByText("No matching messages.", new() { Exact = true })).ToBeVisibleAsync();
        await ExpectNoPrivateAccessAsync(guest, afterJoining);
        await guest.GoBackAsync();
        await Assertions.Expect(guest.GetByTestId("private-hit")).ToHaveCountAsync(0);
        await Assertions.Expect(guest.GetByTestId("private-workspace")).Not.ToContainTextAsync(afterJoining);
        await RejoinGroupAsync();
        await CheckConversationWorkLinksAsync(author, reader, shared, privateUrl);
        await CheckConversationUploadAsync(author, guest, project, scanner);

        await author.GotoAsync(privateUrl);
        await reader.GotoAsync(privateUrl);
        await ReadyAsync(author);
        await ReadyAsync(reader);
        await Assertions.Expect(author.GetByTestId("private-title")).ToHaveTextAsync(readerAccount.DisplayName);
        await Assertions.Expect(reader.GetByTestId("private-title")).ToHaveTextAsync(authorAccount.DisplayName);
        const string handover = "The handover file is ready. Can we move the review to Thursday?";
        const string confirmation = "Thursday works. I’ll check the delivery checklist before the meeting.";
        const string followUp = "Thanks. Please include the open risks and the rollback plan.";
        const string accepted = "I’ll have both ready by 10:00.";
        foreach (var (writer, recipient, body) in new[] {
            (author, reader, handover), (reader, author, confirmation), (author, reader, followUp), (reader, author, accepted)
        }) {
            await SendAsync(writer, body);
            await Assertions.Expect(recipient.GetByTestId("private-message").Last).ToContainTextAsync(body, new() { Timeout = 20000 });
        }
        await author.GetByTestId("private-compose").FillAsync("I’ll bring the updated timeline.");
        await VerifyConversationLayoutAsync(author, "handover");
        await author.SetViewportSizeAsync(1440, 900);
        await author.GetByTestId("private-review").ClickAsync();
        await VerifyConversationLayoutAsync(author, "handover-review", pane: true);
        foreach (var field in new[] { "private-review-first", "private-review-last" }) {
            var selector = author.GetByTestId(field);
            await Assertions.Expect(selector).ToHaveAttributeAsync("title", await selector.Locator("option:checked").InnerTextAsync());
            Assert.True(await selector.EvaluateAsync<bool>("element => getComputedStyle(element).textOverflow === 'ellipsis'"));
        }
        var earlier = author.GetByTestId("private-review-earlier");
        await Assertions.Expect(earlier).ToBeInViewportAsync();
        Assert.True(await earlier.EvaluateAsync<bool>("field => field.clientHeight >= 30 && parseFloat(getComputedStyle(field).borderWidth) > 0"));
        await author.GetByTestId("private-review").ClickAsync();
        await Assertions.Expect(author.GetByTestId("private-compose")).ToHaveValueAsync("I’ll bring the updated timeline.");
        await author.GetByTestId("private-compose").FillAsync("");
        await Assertions.Expect(author.GetByTestId("private-send")).ToBeDisabledAsync();
        await VerifyConversationLayoutAsync(author, "handover-compact");
        await author.GetByRole(AriaRole.Button, new() { Name = "Toggle color theme" }).ClickAsync();
        await Assertions.Expect(author.Locator("html")).ToHaveAttributeAsync("data-ui-theme", "dark");
        await Assertions.Expect(author.GetByTestId("private-message").Last).ToContainTextAsync(accepted);
        await VerifyConversationLayoutAsync(author, "handover-dark");

        async Task<ApiUserDetails> CreatePersonAsync(string user, string name, string[] scopes, bool enabled = true) {
            using var response = await shared.Client.PostAsJsonAsync("/api/access/users", new ApiUserCreateRequest(user, name, password, enabled, scopes));
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<ApiUserDetails>())!;
        }

        async Task GrantAsync(Guid id, ProjectMemberRole role) {
            db.Add(new ProjectMembership {
                ProjectId = project.Id, LifetimeId = project.LifetimeId, AccountId = id, Role = role,
                Features = role == ProjectMemberRole.Editor
                    ? ProjectWorkspaceAccess.Defaults(role) | ProjectWorkspaceFeatures.Gantt | ProjectWorkspaceFeatures.EditSchedule
                    : ProjectWorkspaceAccess.Defaults(role)
            });
            await db.SaveChangesAsync();
        }

        async Task<IPage> OpenAsAsync(IBrowserContext context, ApiUserDetails account) {
            var page = await SignInAsync(context, shared, account.UserName, password);
            Assert.Equal(404, (await context.APIRequest.GetAsync(shared.HttpsUrl + "/collaboration")).Status);
            await Assertions.Expect(page.GetByTestId("shell-nav-collaboration")).ToHaveCountAsync(0);
            await OpenPageAsync(page, "Conversations");
            await ReadyAsync(page);
            return page;
        }

        static Task ReadyAsync(IPage page) => Assertions.Expect(page.GetByTestId("private-workspace"))
            .ToHaveAttributeAsync("data-interactive", "true", new() { Timeout = 20000 });

        async Task RejoinGroupAsync() {
            var file = new FilePayload {
                Name = "shift.txt", MimeType = "text/plain", Buffer = "Inspect loading bay 18 at noon."u8.ToArray()
            };
            await SendDiscussionFileAsync(author, file, scanner);
            var groupUrl = author.Url;
            await author.GetByTestId("private-share-thread").ClickAsync();
            await author.GetByTestId("share-person").Filter(new() { HasText = guestAccount.DisplayName }).ClickAsync();
            await author.GetByTestId("share-follow").CheckAsync();
            await author.GetByTestId("share-create").ClickAsync();
            var link = await author.GetByTestId("share-url").InputValueAsync();
            await author.Keyboard.PressAsync("Escape");
            await Assertions.Expect(author.GetByTestId("private-share-dialog")).ToBeHiddenAsync();
            var readOnly = await guestContext.NewPageAsync();
            await readOnly.GotoAsync(link);
            await Assertions.Expect(readOnly.GetByTestId("shared-thread-readonly")).ToContainTextAsync(beforeJoining);
            foreach (var includeHistory in new[] { false, true }) {
                await author.GetByTestId("private-members").ClickAsync();
                await author.GetByTestId("private-invite").ClickAsync();
                await ChooseRecipientAsync(author, guestAccount.DisplayName);
                var scope = author.GetByTestId("private-invite-history");
                await Assertions.Expect(scope).Not.ToBeCheckedAsync();
                if (includeHistory) {
                    await scope.CheckAsync();
                    await Assertions.Expect(author.GetByTestId("private-invite-scope")).ToContainTextAsync("download all chat attachments");
                    await CaptureConversationAsync(author, "group-history-invite");
                }
                await author.GetByTestId("private-invite-confirm").ClickAsync();
                await Assertions.Expect(author.GetByTestId("private-members")).ToContainTextAsync("1 invited");
                await guest.GotoAsync(groupUrl);
                await ReadyAsync(guest);
                await Assertions.Expect(guest.GetByTestId("private-invitation-scope")).ToContainTextAsync(
                    includeHistory ? "earlier messages and chat attachments" : "after you accept");
                await Assertions.Expect(guest.GetByTestId("private-message")).ToHaveCountAsync(0);
                await guest.GetByTestId("private-accept").ClickAsync();
                await Assertions.Expect(guest.GetByTestId("private-compose")).ToBeVisibleAsync();
                await Assertions.Expect(guest.GetByTestId("private-message")).ToHaveCountAsync(includeHistory ? 3 : 0);
                if (includeHistory) {
                    await VerifyDiscussionFileAsync(guest, 2, file, "group-history-preview");
                    await guest.GetByTestId("private-attachment").ClickAsync();
                    await Assertions.Expect(guest.GetByTestId("private-file-dialog")).ToBeVisibleAsync();
                } else {
                    await Assertions.Expect(readOnly.GetByTestId("shared-thread-unavailable")).ToBeVisibleAsync(new() { Timeout = 25000 });
                    await readOnly.CloseAsync();
                    await author.GetByTestId("private-share-thread").ClickAsync();
                    await author.GetByTestId("share-mode-manage").ClickAsync();
                    await Assertions.Expect(author.GetByTestId("share-grant")).ToContainTextAsync("Revoked");
                    await author.Keyboard.PressAsync("Escape");
                    await Assertions.Expect(author.GetByTestId("private-share-dialog")).ToBeHiddenAsync();
                }
                await Assertions.Expect(author.GetByTestId("private-members")).ToHaveAccessibleNameAsync("2 participants", new() { Timeout = 25000 });
                await author.GetByTestId("private-members").ClickAsync();
                await Assertions.Expect(participants).ToBeVisibleAsync();
                await Assertions.Expect(member).ToContainTextAsync("Active");
                await member.GetByTestId("private-remove").ClickAsync();
                await author.GetByTestId("private-confirm").ClickAsync();
                await Assertions.Expect(author.GetByTestId("private-confirm")).ToHaveCountAsync(0);
                await Assertions.Expect(guest.GetByTestId("private-error")).ToContainTextAsync("unavailable", new() { Timeout = 25000 });
                await Assertions.Expect(guest.GetByTestId("private-file-dialog")).ToHaveCountAsync(0);
                await ExpectNoPrivateAccessAsync(guest, afterJoining);
            }
        }

        static async Task SelectConversationAsync(IPage page, string title) {
            await page.GetByTestId("private-conversation").Filter(new() { HasText = title }).GetByRole(AriaRole.Button).ClickAsync();
            await Assertions.Expect(page.GetByTestId("private-title")).ToHaveTextAsync(title);
        }

        static async Task ChooseRecipientAsync(IPage page, string displayName) {
            await page.GetByTestId("private-directory-query").FillAsync(displayName);
            await page.GetByTestId("private-directory-search").ClickAsync();
            await Assertions.Expect(page.GetByTestId("private-directory-user")).ToHaveCountAsync(1);
            var person = page.GetByTestId("private-directory-user").Filter(new() { HasText = displayName });
            await person.ClickAsync();
            await Assertions.Expect(person).ToHaveAttributeAsync("aria-pressed", "true");
        }

        static async Task SendAsync(IPage page, string body) {
            await page.GetByTestId("private-compose").FillAsync(body);
            await page.GetByTestId("private-send").ClickAsync();
            await Assertions.Expect(page.GetByTestId("private-message").Last).ToContainTextAsync(body, new() { Timeout = 20000 });
        }

        static async Task SearchByTagAsync(IPage page, string name) {
            await page.GetByTestId("private-search").ClickAsync();
            await page.GetByTestId("private-search-query").FillAsync(name.ToUpperInvariant());
            await page.GetByTestId("private-search-submit").ClickAsync();
        }

        static async Task ExpectNoPrivateAccessAsync(IPage page, string body) {
            await Assertions.Expect(page.GetByTestId("private-error")).ToContainTextAsync("unavailable");
            await Assertions.Expect(page.GetByTestId("private-workspace")).Not.ToContainTextAsync(body);
            await Assertions.Expect(page.GetByTestId("private-message")).ToHaveCountAsync(0);
            await Assertions.Expect(page.GetByTestId("private-compose")).ToHaveCountAsync(0);
        }
    }

    private static async Task<(string Title, string Schedule)> CheckConversationTaskAsync(
        IPage author, ApiAccessProductionHost host, Project project, string privateUrl) {
        const string title = "Confirm the handover schedule";
        await author.GetByTestId("private-task").ClickAsync();
        await VerifyConversationLayoutAsync(author, "task", pane: true);
        await ChooseConversationProjectAsync(author, "private-task-project", project.Id);
        await author.GetByTestId("private-task-title").FillAsync(title);
        await author.GetByTestId("private-task-review").ClickAsync();
        await Assertions.Expect(author.GetByTestId("private-task-confirm")).ToBeVisibleAsync();
        await using var db = new WorkbenchDbContext(new DbContextOptionsBuilder<WorkbenchDbContext>()
            .UseNpgsql(host.OwnedDatabaseProfile.ConnectionString).Options);
        var tasks = db.Set<ProjectObjectRecord>().AsNoTracking().Where(row => row.ProjectId == project.Id &&
            row.ObjectType == ProjectObjectType.WorkItem && row.Title == title);
        Assert.False(await tasks.AnyAsync());
        await author.GetByTestId("private-task-confirm").ClickAsync();
        await Assertions.Expect(author.GetByTestId("private-tools-status")).ToHaveTextAsync("Task created and linked.", new() { Timeout = 30000 });
        var task = await tasks.SingleAsync();
        var link = author.GetByTestId("private-message").Last;
        await Assertions.Expect(link.GetByTestId("private-open-link")).ToContainTextAsync("Open Task");
        await Assertions.Expect(link.GetByTestId("private-task-label")).ToHaveTextAsync(title);
        await link.GetByTestId("private-open-link").ClickAsync();
        await author.WaitForURLAsync($"{host.HttpsUrl}/projects/{project.Id:D}/structure?objectId={task.Id:D}&lifetimeId={project.LifetimeId:D}");
        await author.GetByTestId("project-structure-canvas-loaded").WaitForAsync();
        await Assertions.Expect(author.GetByText("Link unavailable", new() { Exact = true })).ToHaveCountAsync(0);
        await author.GotoAsync(privateUrl);
        await Assertions.Expect(author.GetByTestId("private-workspace")).ToHaveAttributeAsync("data-interactive", "true");
        await author.GetByTestId("private-link").ClickAsync();
        await author.GetByTestId("private-link-query").FillAsync($"{project.Name} / {title}");
        await author.GetByTestId("private-link-search").ClickAsync();
        await author.GetByTestId("private-link-result").Filter(new() { HasText = $"Gantt task · {title}" }).ClickAsync();
        await Assertions.Expect(author.GetByText("Linked Gantt task", new() { Exact = true })).ToBeVisibleAsync();
        const string schedule = "Review this scheduled task.";
        await author.GetByTestId("private-compose").FillAsync(schedule);
        await author.GetByTestId("private-send").ClickAsync();
        await Assertions.Expect(link).ToContainTextAsync(schedule, new() { Timeout = 20000 });
        await Assertions.Expect(link.GetByTestId("private-task-label")).ToHaveTextAsync(title);
        await Assertions.Expect(link.GetByTestId("private-open-link")).ToContainTextAsync("Open Gantt task");
        await link.GetByTestId("private-open-link").ClickAsync();
        await author.WaitForURLAsync($"{host.HttpsUrl}/projects/{project.Id:D}/structure?tab=gantt&objectId={task.Id:D}&lifetimeId={project.LifetimeId:D}");
        await Assertions.Expect(author.GetByTestId("project-structure-gantt-linked-task")).ToContainTextAsync(title, new() { Timeout = 30000 });
        await author.GotoAsync(privateUrl);
        await Assertions.Expect(author.GetByTestId("private-workspace")).ToHaveAttributeAsync("data-interactive", "true");
        return (title, schedule);
    }
}
