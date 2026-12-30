using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CanDoItAll.AgentFramework.Core;
using CanDoItAll.Tests.Support;
using CanDoItAll.Web.Api;
using Microsoft.Extensions.DependencyInjection;

namespace CanDoItAll.Tests.Integration.AgentFramework;

public sealed class ChatSessionTitleApiTests {
    [Fact]
    public async Task Creating_a_session_for_an_empty_agent_id_returns_agent_not_found() {
        await using var host = await ApiTestHost.CreateAsync(jwtEnabled: false, useInMemoryDatabase: true);
        using var response = await host.Client.PostAsync($"/api/agents/{Guid.Empty:D}/chat-sessions", null);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var error = Assert.Single(json.RootElement.GetProperty("errors").EnumerateArray());
        Assert.Equal("agents.not-found", error.GetProperty("code").GetString());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Opening_or_renaming_unknown_and_other_agents_sessions_returns_the_same_safe_not_found(bool rename) {
        await using var host = await ApiTestHost.CreateAsync(jwtEnabled: false, useInMemoryDatabase: true);
        await using var scope = host.App.Services.CreateAsyncScope();
        var workspace = scope.ServiceProvider.GetRequiredService<IAgentFrameworkWorkspaceService>();
        var agents = await workspace.ListAgentsAsync(includeTemplates: false);
        var agent = agents.First(item => item.ApiAvailable);
        var owner = agents.First(item => item.Id != agent.Id);
        var original = await workspace.GetOrCreateChatSessionAsync(owner.Id, initialTitle: "Private thread");
        var before = await workspace.ListChatSessionsAsync(agent.Id);
        var route = $"/api/agents/{agent.Id:D}/chat-sessions";

        var unknown = await RejectedAsync(Guid.NewGuid());
        var foreign = await RejectedAsync(original.Id);

        Assert.Equal(unknown, foreign);
        Assert.DoesNotContain(original.Title, foreign);
        Assert.DoesNotContain(owner.Id.ToString("D"), foreign);
        Assert.DoesNotContain(original.Id.ToString("D"), foreign);
        var saved = await workspace.GetOrCreateChatSessionAsync(owner.Id, original.Id);
        Assert.Equal(JsonSerializer.Serialize(original), JsonSerializer.Serialize(saved));
        Assert.Equal(JsonSerializer.Serialize(before), JsonSerializer.Serialize(await workspace.ListChatSessionsAsync(agent.Id)));

        async Task<string> RejectedAsync(Guid sessionId) {
            using var response = rename
                ? await host.Client.PostAsJsonAsync($"{route}/{sessionId:D}/rename",
                    new ChatSessionRenameApiRequest("Replacement", original.Title))
                : await host.Client.PostAsync($"{route}?chatSessionId={sessionId:D}", null);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            var body = await response.Content.ReadAsStringAsync();
            using var json = JsonDocument.Parse(body);
            var error = Assert.Single(json.RootElement.GetProperty("errors").EnumerateArray());
            Assert.Equal("chat.session_not_found", error.GetProperty("code").GetString());
            return body;
        }
    }

    [Fact]
    public async Task Rename_returns_and_persists_a_complete_title_when_an_emoji_straddles_the_limit() {
        await using var host = await ApiTestHost.CreateAsync(jwtEnabled: false, useInMemoryDatabase: true);
        await using var scope = host.App.Services.CreateAsyncScope();
        var workspace = scope.ServiceProvider.GetRequiredService<IAgentFrameworkWorkspaceService>();
        var agent = (await workspace.ListAgentsAsync(includeTemplates: false)).First(item => item.ProviderProfileId.HasValue);
        var session = await workspace.GetOrCreateChatSessionAsync(agent.Id, initialTitle: "Original");
        var prefix = new string('x', 93) + "📎";

        using var response = await host.Client.PostAsJsonAsync($"/api/agents/{agent.Id:D}/chat-sessions/{session.Id:D}/rename",
            new ChatSessionRenameApiRequest(prefix + "📎 details", session.Title));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(prefix, json.RootElement.GetProperty("title").GetString());
        Assert.Equal(prefix, (await workspace.GetOrCreateChatSessionAsync(agent.Id, session.Id)).Title);
    }

    [Theory]
    [InlineData(null, "Changed", HttpStatusCode.PreconditionRequired, "chat.title_precondition_required")]
    [InlineData("Stale", "Changed", HttpStatusCode.Conflict, "chat.title_conflict")]
    [InlineData("Original", " ", HttpStatusCode.BadRequest, "chat.title_invalid")]
    public async Task Refused_rename_leaves_the_session_unchanged(string? expected, string title, HttpStatusCode status, string code) {
        await using var host = await ApiTestHost.CreateAsync(jwtEnabled: false, useInMemoryDatabase: true);
        await using var scope = host.App.Services.CreateAsyncScope();
        var workspace = scope.ServiceProvider.GetRequiredService<IAgentFrameworkWorkspaceService>();
        var agent = (await workspace.ListAgentsAsync(includeTemplates: false)).First(item => item.ProviderProfileId.HasValue);
        var original = await workspace.GetOrCreateChatSessionAsync(agent.Id, initialTitle: "Original");

        using var response = await host.Client.PostAsJsonAsync($"/api/agents/{agent.Id:D}/chat-sessions/{original.Id:D}/rename",
            new ChatSessionRenameApiRequest(title, expected));

        Assert.Equal(status, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains(code, body, StringComparison.Ordinal);
        Assert.DoesNotContain("Original", body, StringComparison.Ordinal);
        var saved = await workspace.GetOrCreateChatSessionAsync(agent.Id, original.Id);
        Assert.Equal(JsonSerializer.Serialize(original), JsonSerializer.Serialize(saved));
    }

    [Fact]
    public async Task Accepted_rename_is_conditional_and_replay_does_not_replace_a_later_title() {
        await using var host = await ApiTestHost.CreateAsync(jwtEnabled: false, useInMemoryDatabase: true);
        await using var scope = host.App.Services.CreateAsyncScope();
        var workspace = scope.ServiceProvider.GetRequiredService<IAgentFrameworkWorkspaceService>();
        var agent = (await workspace.ListAgentsAsync(includeTemplates: false)).First(item => item.ProviderProfileId.HasValue);
        var original = await workspace.GetOrCreateChatSessionAsync(agent.Id, initialTitle: "Original");
        var route = $"/api/agents/{agent.Id:D}/chat-sessions/{original.Id:D}/rename";
        var request = new ChatSessionRenameApiRequest("  Reviewed\t title ", original.Title);

        using var accepted = await host.Client.PostAsJsonAsync(route, request);
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        using var publicSession = JsonDocument.Parse(await accepted.Content.ReadAsStringAsync());
        Assert.Equal("Reviewed title", publicSession.RootElement.GetProperty("title").GetString());
        Assert.False(publicSession.RootElement.TryGetProperty("compatibility", out _));
        using var refused = await host.Client.PostAsJsonAsync(route, request);
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal("Reviewed title", (await workspace.GetOrCreateChatSessionAsync(agent.Id, original.Id)).Title);
    }
}
