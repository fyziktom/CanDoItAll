using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.Modules.Workspace.ApiAccess;
using CanDoItAll.Tests.Integration.Api;
using Microsoft.Playwright;
using static CanDoItAll.Modules.Workspace.ApiAccess.ApiAccessScopeNames;

namespace CanDoItAll.Tests.Playwright;

public sealed partial class SharedWorkspaceBrowserTests {
    private const string ConversationRoot = "/api/collaboration";
    private const string InboxUrl = ConversationRoot + "/conversations";
    private const string ContractUrl = ConversationRoot + "/openapi/v1.json";

    [Fact]
    public async Task Private_conversation_api_requires_exact_user_grants_and_isolates_retries_changes_and_memberships() {
        await using var host = new ApiAccessProductionHost();
        using var scanner = new TransferScannerFixture();
        var password = ApiAccessProductionHost.Secret();
        var settings = SharedSettings(host);
        settings[SharedTransferOptions.SectionName + ":LocalClamAvPort"] = scanner.Port.ToString(System.Globalization.CultureInfo.InvariantCulture);
        settings["Api:OpenApiEnabled"] = "true";
        await host.StartAsync(password, overrides: settings, readinessPath: "/health");
        var admin = await LoginAsync("admin");
        var author = await CreateAsync("alex", [ReadConversations, WriteConversations, ManageConversationMembers]);
        var peer = await CreateAsync("robin", [ReadConversations, WriteConversations]);
        var outsider = await CreateAsync("outsider", [ReadConversations]);
        var guest = await CreateAsync("guest", []);
        var manager = await CreateAsync("manager", [ManageConversationMembers]);
        var operatorAccount = await CreateAsync("operator", [OperateSharedWorkspace, OperateAcrossProjects]);
        var machineResult = await CommandAsync(HttpMethod.Post, "/api/access/tokens", admin.Token,
            new ApiTokenIssueRequest { Subject = "general-client", Scopes = [ApiAccessScopeNames.Api] });
        var machine = machineResult["token"]!.GetValue<string>();
        host.ProtectSecrets(machine);
        await CommandAsync(HttpMethod.Post, "/api/access/tokens", admin.Token,
            new ApiTokenIssueRequest { Subject = "invalid-grant", Scopes = [ReadConversations] }, HttpStatusCode.BadRequest);
        await GetAsync(InboxUrl, null, HttpStatusCode.Unauthorized);
        foreach (var unauthorized in new[] { admin.Token, machine, guest.Token, operatorAccount.Token }) {
            await GetAsync(InboxUrl, unauthorized, HttpStatusCode.Forbidden);
            await GetAsync(ContractUrl, unauthorized, HttpStatusCode.Forbidden);
        }
        var specification = await GetAsync(ContractUrl, author.Token);
        var paths = specification["paths"]!.AsObject();
        Assert.Empty(OpenApiDescriptionCoverage.FindGaps(specification.AsObject(), ConversationRoot));
        var operations = paths.SelectMany(path => path.Value!.AsObject())
            .Where(pair => pair.Key is "get" or "put" or "post" or "delete").Select(pair => pair.Value!).ToArray();
        Assert.Equal(14, operations.Select(operation => operation["operationId"]!.GetValue<string>()).Distinct().Count());
        Assert.All(operations, operation => Assert.NotEmpty(operation["security"]!.AsArray()));
        Assert.All(paths, path => Assert.StartsWith(ConversationRoot + "/", path.Key, StringComparison.Ordinal));
        var inviteDescription = paths[InboxUrl + "/{id}/members"]!["post"]!["description"]!.GetValue<string>();
        Assert.Contains(ReadConversations, inviteDescription, StringComparison.Ordinal);
        Assert.Contains(ManageConversationMembers, inviteDescription, StringComparison.Ordinal);
        Assert.Contains("includeHistory", inviteDescription, StringComparison.Ordinal);
        var schemas = specification["components"]!["schemas"]!;
        Assert.NotNull(schemas["ConversationInviteRequest"]!["properties"]!["includeHistory"]!["description"]);
        Assert.NotNull(schemas["ConversationText"]!["properties"]!["fromAgent"]!["description"]);
        Assert.NotNull(schemas["ConversationText"]!["properties"]!["hasAttachment"]!["description"]);
        var messageContract = paths[InboxUrl + "/{id}/messages"]!["post"]!;
        Assert.Contains(WriteConversations, messageContract["description"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.NotNull(messageContract["responses"]!["409"]!["description"]);
        Assert.NotNull(messageContract["requestBody"]!["description"]);
        var streamContract = paths[ConversationRoot + "/events"]!["get"]!;
        Assert.NotNull(streamContract["responses"]!["200"]!["content"]!["text/event-stream"]);
        Assert.Contains(streamContract["parameters"]!.AsArray(), item =>
            item!["in"]!.GetValue<string>() == "header" && item["name"]!.GetValue<string>() == "Last-Event-ID" && item["description"] is not null);
        Assert.NotEmpty(streamContract["security"]!.AsArray());
        await GetAsync("/openapi/v1.json", author.Token, HttpStatusCode.NotFound);
        await GetAsync(InboxUrl + "?take=51", author.Token, HttpStatusCode.BadRequest);

        var request = new { submissionId = Guid.NewGuid(), group = false, recipients = new[] { peer.UserId!.Value } };
        await CommandAsync(HttpMethod.Post, InboxUrl, outsider.Token, request, HttpStatusCode.Forbidden);
        var direct = await CommandAsync(HttpMethod.Post, InboxUrl, author.Token, request);
        var id = direct["conversationId"]!.GetValue<Guid>();
        var path = $"{InboxUrl}/{id:D}";
        var messages = path + "/messages";
        Assert.Equal(id, (await CommandAsync(HttpMethod.Post, InboxUrl, author.Token, request))["conversationId"]!.GetValue<Guid>());
        await CommandAsync(HttpMethod.Post, InboxUrl, author.Token, request with { recipients = new[] { guest.UserId!.Value } }, HttpStatusCode.Conflict);
        var membershipId = await MembershipAsync(author, id);
        var peerMember = await MembershipAsync(peer, id);
        await GetAsync(path, outsider.Token, HttpStatusCode.NotFound);
        await GetAsync(messages, outsider.Token, HttpStatusCode.NotFound);
        await GetAsync(messages + "?before=1&after=2", peer.Token, HttpStatusCode.BadRequest);
        const string text = "Keep this delivery note private.";
        var message = new { membershipId, submissionId = Guid.NewGuid(), text };
        var posted = await CommandAsync(HttpMethod.Post, messages, author.Token, message);
        var messageId = posted["messageId"]!.GetValue<Guid>();
        Assert.Equal(messageId, (await CommandAsync(HttpMethod.Post, messages, author.Token, message))["messageId"]!.GetValue<Guid>());
        await CommandAsync(HttpMethod.Post, messages, author.Token, message with { text = "Different" }, HttpStatusCode.Conflict);
        await CommandAsync(HttpMethod.Post, messages, author.Token, message with { text = new string('x', 16_001) }, HttpStatusCode.RequestEntityTooLarge);
        await CommandAsync(HttpMethod.Post, messages, peer.Token, message, HttpStatusCode.NotFound);
        await CommandAsync(HttpMethod.Post, messages, author.Token,
            new { membershipId, submissionId = Guid.NewGuid(), text, authorId = peer.UserId }, HttpStatusCode.BadRequest);
        var receipt = $"{ConversationRoot}/operations/{message.submissionId:D}";
        Assert.Equal(messageId, (await GetAsync(receipt, author.Token))["messageId"]!.GetValue<Guid>());
        await GetAsync(receipt, peer.Token, HttpStatusCode.NotFound);
        var visible = (await GetAsync(messages, peer.Token))["items"]!.AsArray();
        Assert.Equal(text, Assert.Single(visible)!["text"]!.GetValue<string>());
        Assert.False(visible[0]!["fromAgent"]!.GetValue<bool>());
        Assert.False(visible[0]!["hasAttachment"]!.GetValue<bool>());
        var archive = new { membershipId = peerMember, archived = true };
        for (var attempt = 0; attempt < 2; attempt++) {
            await CommandAsync(HttpMethod.Put, path + "/read-state", peer.Token, new { membershipId = peerMember, messageId }, HttpStatusCode.NoContent);
            await CommandAsync(HttpMethod.Put, path + "/archive-state", peer.Token, archive, HttpStatusCode.NoContent);
        }
        Assert.Empty((await GetAsync(InboxUrl, peer.Token)).AsArray());
        var archived = Assert.Single((await GetAsync(InboxUrl + "?archived=true", peer.Token)).AsArray());
        Assert.Equal(0, archived!["unreadCount"]!.GetValue<int>());
        Assert.Single((await GetAsync(InboxUrl, author.Token)).AsArray());
        await CommandAsync(HttpMethod.Put, path + "/archive-state", peer.Token, archive with { archived = false }, HttpStatusCode.NoContent);

        var stream = FeedUrl("events", id, peerMember);
        var updates = FeedUrl("changes", id, peerMember);
        await GetAsync(stream, outsider.Token, HttpStatusCode.NotFound);
        await GetAsync(updates, author.Token, HttpStatusCode.NotFound);
        await GetAsync(stream + "&after=-1", peer.Token, HttpStatusCode.BadRequest);
        var change = await GetAsync(updates, peer.Token);
        Assert.Equal(messageId, Assert.Single(change["messageIds"]!.AsArray())!.GetValue<Guid>());
        Assert.DoesNotContain(text, change.ToJsonString(), StringComparison.Ordinal);
        using (var replay = await OpenStreamAsync(stream, peer.Token, "0")) {
            using var events = new StreamReader(await replay.Content.ReadAsStreamAsync());
            var first = await ReadEventAsync(events);
            Assert.Contains("id: 1", first, StringComparison.Ordinal);
            Assert.Contains("event: conversation.messages", first, StringComparison.Ordinal);
            Assert.Contains(messageId.ToString("D"), first, StringComparison.Ordinal);
            Assert.DoesNotContain(text, first, StringComparison.Ordinal);
            Assert.DoesNotContain(author.DisplayName, first, StringComparison.Ordinal);
        }
        var second = await CommandAsync(HttpMethod.Post, messages, author.Token, message with { submissionId = Guid.NewGuid(), text = "Another note." });
        var secondId = second["messageId"]!.GetValue<Guid>();
        var latest = await GetAsync(messages + "?take=1", peer.Token);
        Assert.True(latest["hasOlder"]!.GetValue<bool>());
        Assert.Equal(secondId, Assert.Single(latest["items"]!.AsArray())!["messageId"]!.GetValue<Guid>());
        Assert.Equal(messageId, Assert.Single((await GetAsync(messages + "?before=2", peer.Token))["items"]!.AsArray())!["messageId"]!.GetValue<Guid>());
        using (var replay = await OpenStreamAsync(stream, peer.Token, "1")) {
            using var events = new StreamReader(await replay.Content.ReadAsStreamAsync());
            var next = await ReadEventAsync(events);
            Assert.Contains("id: 2", next, StringComparison.Ordinal);
            Assert.Contains(secondId.ToString("D"), next, StringComparison.Ordinal);
            Assert.DoesNotContain(messageId.ToString("D"), next, StringComparison.Ordinal);
        }
        using (var gap = await OpenStreamAsync(stream, peer.Token, "9999")) {
            using var events = new StreamReader(await gap.Content.ReadAsStreamAsync());
            Assert.Contains("event: stream.gap", await ReadEventAsync(events), StringComparison.Ordinal);
        }

        var group = new { submissionId = Guid.NewGuid(), group = true, title = "Review group", recipients = new[] { peer.UserId.Value } };
        await CommandAsync(HttpMethod.Post, InboxUrl, peer.Token, group with { recipients = new[] { author.UserId!.Value } }, HttpStatusCode.Forbidden);
        var groupId = (await CommandAsync(HttpMethod.Post, InboxUrl, author.Token, group))["conversationId"]!.GetValue<Guid>();
        var groupPath = $"{InboxUrl}/{groupId:D}";
        var owner = await MembershipAsync(author, groupId);
        var invitation = await MembershipAsync(peer, groupId);
        Assert.False((await EntryAsync(peer, groupId))["invitationIncludesHistory"]!.GetValue<bool>());
        var memberPath = $"{groupPath}/members/{invitation:D}";
        var groupEvents = FeedUrl("events", groupId, invitation);
        await CommandAsync(HttpMethod.Post, groupPath + "/messages", author.Token, message with { membershipId = owner, submissionId = Guid.NewGuid() });
        await GetAsync(groupEvents, peer.Token, HttpStatusCode.NotFound);
        await CommandAsync(HttpMethod.Post, memberPath + "/accept", peer.Token, null, HttpStatusCode.NoContent);
        Assert.Empty((await GetAsync(groupPath + "/messages", peer.Token))["items"]!.AsArray());
        using (var live = await OpenStreamAsync(groupEvents, peer.Token, "0")) {
            using var events = new StreamReader(await live.Content.ReadAsStreamAsync());
            Assert.Contains("event: conversation.ready", await ReadEventAsync(events), StringComparison.Ordinal);
            var post = await CommandAsync(HttpMethod.Post, groupPath + "/messages", author.Token,
                message with { membershipId = owner, submissionId = Guid.NewGuid() });
            var frame = await ReadEventAsync(events);
            Assert.Contains(post["messageId"]!.GetValue<string>(), frame, StringComparison.Ordinal);
            Assert.DoesNotContain(text, frame, StringComparison.Ordinal);
            await CommandAsync(HttpMethod.Delete, $"{memberPath}?ownerMembershipId={owner:D}", author.Token, null, HttpStatusCode.NoContent);
            await ExpectClosedAsync(events);
        }
        await GetAsync(groupEvents, peer.Token, HttpStatusCode.NotFound);
        await CommandAsync(HttpMethod.Post, groupPath + "/members", author.Token, new { membershipId = owner, userId = peer.UserId }, HttpStatusCode.NoContent);
        var reinvited = await MembershipAsync(peer, groupId);
        Assert.NotEqual(invitation, reinvited);
        await CommandAsync(HttpMethod.Post, $"{groupPath}/members/{reinvited:D}/accept", peer.Token, null, HttpStatusCode.NoContent);
        await GetAsync(groupEvents, peer.Token, HttpStatusCode.NotFound);
        Assert.Empty((await GetAsync(groupPath + "/messages", peer.Token))["items"]!.AsArray());
        await VerifyHistoryGrantAsync();
        using (var revoked = await OpenStreamAsync(stream, peer.Token, "2")) {
            using var events = new StreamReader(await revoked.Content.ReadAsStreamAsync());
            Assert.Contains("event: conversation.ready", await ReadEventAsync(events), StringComparison.Ordinal);
            await CommandAsync(HttpMethod.Post, "/api/access/logout", peer.Token, null, HttpStatusCode.NoContent);
            await ExpectClosedAsync(events);
        }
        await GetAsync(InboxUrl, peer.Token, HttpStatusCode.Unauthorized);

        async Task<ApiLoginResult> LoginAsync(string name) {
            using var login = await host.Client.PostAsJsonAsync("/api/access/login", new ApiLoginRequest(name, password));
            login.EnsureSuccessStatusCode();
            var account = Assert.IsType<ApiLoginResult>(await login.Content.ReadFromJsonAsync<ApiLoginResult>());
            host.ProtectSecrets(account.Token);
            return account;
        }

        async Task<ApiLoginResult> CreateAsync(string name, string[] scopes) {
            await CommandAsync(HttpMethod.Post, "/api/access/users", admin.Token, new ApiUserCreateRequest(name, name, password, true, scopes));
            return await LoginAsync(name);
        }

        async Task<Guid> MembershipAsync(ApiLoginResult account, Guid conversation) =>
            (await EntryAsync(account, conversation))["membershipId"]!.GetValue<Guid>();

        async Task<JsonNode> EntryAsync(ApiLoginResult account, Guid conversation) {
            var inbox = (await GetAsync(InboxUrl, account.Token)).AsArray();
            return Assert.Single(inbox, item => item!["conversationId"]!.GetValue<Guid>() == conversation)!;
        }

        async Task VerifyHistoryGrantAsync() {
            var groupMessages = groupPath + "/messages";
            var members = groupPath + "/members";
            await CommandAsync(HttpMethod.Post, $"{members}/{reinvited:D}/leave", peer.Token, null, HttpStatusCode.NoContent);
            var file = new FilePayload { Name = "review.txt", MimeType = "text/plain", Buffer = "Confidential roster"u8.ToArray() };
            using (var playwright = await Microsoft.Playwright.Playwright.CreateAsync()) {
                await using var browser = await playwright.Chromium.LaunchAsync();
                await using var context = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true, ViewportSize = new() { Width = 1920, Height = 1080 } });
                var page = await SignInAsync(context, host, "alex", password);
                Assert.Equal(401, (await context.APIRequest.GetAsync(host.HttpsUrl + InboxUrl)).Status);
                await page.GotoAsync($"{host.HttpsUrl}/conversations?conversationId={groupId:D}");
                await WaitForDiscussionAsync(page);
                await Assertions.Expect(page.GetByTestId("private-title")).ToHaveTextAsync(group.title);
                await SendDiscussionFileAsync(page, file, scanner);
            }
            var sameName = message with { membershipId = owner, submissionId = Guid.NewGuid(), text = file.Name };
            var confirmation = await CommandAsync(HttpMethod.Post, groupMessages, author.Token, sameName);
            var invitationRequest = new { membershipId = owner, userId = peer.UserId, includeHistory = true };
            await CommandAsync(HttpMethod.Post, members, manager.Token, invitationRequest, HttpStatusCode.Forbidden);
            await CommandAsync(HttpMethod.Post, members, author.Token, invitationRequest, HttpStatusCode.NoContent);
            var invited = await EntryAsync(peer, groupId);
            Assert.True(invited["invitationIncludesHistory"]!.GetValue<bool>());
            var current = invited["membershipId"]!.GetValue<Guid>();
            var pending = Assert.Single((await GetAsync(groupPath, author.Token))["members"]!.AsArray(),
                row => row!["invited"]!.GetValue<bool>());
            Assert.True(pending!["invitationIncludesHistory"]!.GetValue<bool>());
            await GetAsync(groupMessages, peer.Token, HttpStatusCode.NotFound);
            await GetAsync(FeedUrl("changes", groupId, current), peer.Token, HttpStatusCode.NotFound);
            await CommandAsync(HttpMethod.Post, $"{members}/{current:D}/accept", peer.Token, null, HttpStatusCode.NoContent);
            var history = await GetAsync(groupMessages, peer.Token);
            var rows = history["items"]!.AsArray();
            Assert.Equal(4, rows.Count);
            Assert.Equal(text, rows[0]!["text"]!.GetValue<string>());
            Assert.Equal(file.Name, rows[2]!["text"]!.GetValue<string>());
            Assert.True(rows[2]!["hasAttachment"]!.GetValue<bool>());
            Assert.Equal(file.Name, rows[3]!["text"]!.GetValue<string>());
            Assert.False(rows[3]!["hasAttachment"]!.GetValue<bool>());
            Assert.DoesNotContain(Convert.ToBase64String(file.Buffer), history.ToJsonString(), StringComparison.Ordinal);
            Assert.DoesNotContain("Confidential roster", history.ToJsonString(), StringComparison.Ordinal);
            var stale = new { membershipId = reinvited, messageId = confirmation["messageId"]!.GetValue<Guid>() };
            await CommandAsync(HttpMethod.Put, groupPath + "/read-state", peer.Token, stale, HttpStatusCode.NotFound);
            Assert.Equal(4, (await EntryAsync(peer, groupId))["unreadCount"]!.GetValue<int>());
            await CommandAsync(HttpMethod.Put, groupPath + "/read-state", peer.Token, stale with { membershipId = current }, HttpStatusCode.NoContent);
            Assert.Equal(0, (await EntryAsync(peer, groupId))["unreadCount"]!.GetValue<int>());
        }

        static string FeedUrl(string action, Guid conversation, Guid member) =>
            $"{ConversationRoot}/{action}?conversationId={conversation:D}&membershipId={member:D}";

        async Task<HttpResponseMessage> OpenStreamAsync(string url, string bearer, string cursor) {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Authorization = new("Bearer", bearer);
            request.Headers.Add("Last-Event-ID", cursor);
            var response = await host.Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
            response.EnsureSuccessStatusCode();
            Assert.Equal("text/event-stream", response.Content.Headers.ContentType?.MediaType);
            Assert.True(response.Headers.CacheControl?.NoStore);
            return response;
        }

        static async Task<string> ReadEventAsync(StreamReader reader) {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            var lines = new List<string>();
            while (await reader.ReadLineAsync(deadline.Token) is { } line) {
                if (line.Length == 0 && lines.Count > 0) {
                    return string.Join('\n', lines);
                }
                if (line.Length > 0 && !line.StartsWith(':')) {
                    lines.Add(line);
                }
            }
            throw new InvalidOperationException("The event stream ended before a complete frame arrived.");
        }

        static async Task ExpectClosedAsync(StreamReader reader) {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            while (await reader.ReadLineAsync(deadline.Token) is { } line) {
                Assert.True(line.Length == 0 || line.StartsWith(':'), "An event was emitted after access ended.");
            }
        }

        Task<JsonNode> GetAsync(string url, string? bearer, HttpStatusCode status = HttpStatusCode.OK) =>
            CommandAsync(HttpMethod.Get, url, bearer, null, status);

        async Task<JsonNode> CommandAsync(HttpMethod method, string url, string? bearer, object? data, HttpStatusCode expected = HttpStatusCode.OK) {
            using var request = new HttpRequestMessage(method, url);
            if (bearer is not null) {
                request.Headers.Authorization = new("Bearer", bearer);
            }
            if (data is not null) {
                request.Content = JsonContent.Create(data);
            }
            using var response = await host.Client.SendAsync(request);
            Assert.True(response.StatusCode == expected, $"{method} {url} returned {response.StatusCode}, expected {expected}.");
            if (url.StartsWith(ConversationRoot, StringComparison.Ordinal)) {
                Assert.True(response.Headers.CacheControl?.NoStore);
            }
            if (expected != HttpStatusCode.OK) {
                Assert.DoesNotContain(text, await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
                return new JsonObject();
            }
            return (await response.Content.ReadFromJsonAsync<JsonNode>())!;
        }
    }

    [Fact]
    public async Task Private_conversation_api_is_unmapped_on_personal_and_unsecured_hosts() {
        var password = ApiAccessProductionHost.Secret();
        await using (var personal = new ApiAccessProductionHost()) {
            await personal.StartAsync(password);
            await ExpectUnavailableAsync(personal);
        }
        await using var host = new ApiAccessProductionHost();
        var settings = SharedSettings(host);
        settings["Api:Authorization:Enabled"] = "false";
        settings["Api:UserAuthentication:Enabled"] = "false";
        await host.StartAsync(password, management: false, overrides: settings, readinessPath: "/health");
        await ExpectUnavailableAsync(host);

        static async Task ExpectUnavailableAsync(ApiAccessProductionHost instance) {
            foreach (var path in new[] { InboxUrl, ContractUrl }) {
                using var response = await instance.Client.GetAsync(path);
                Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            }
        }
    }
}
