using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Modules.Workspace.ApiAccess;
using Microsoft.Extensions.DependencyInjection;
using CanDoItAll.Tests.Support;
using CanDoItAll.Web.Api;

namespace CanDoItAll.Tests.Integration.AgentFramework;

public sealed class WorkflowSettingsAdmissionApiTests {
    private const string Route = "/api/workflows/settings";

    [Fact]
    public async Task Workflow_only_token_sees_no_voice_document_and_cannot_reset_the_live_route() {
        await using var host = await ApiTestHost.CreateAsync(jwtEnabled: true);
        void Authorize(params string[] scopes) {
            var issued = host.App.Services.GetRequiredService<IApiTokenService>().IssueToken(new ApiTokenIssueRequest {
                Subject = "workflow-voice-settings-test", Scopes = [.. scopes]
            });
            host.Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(issued.TokenType, issued.Token);
        }
        void FullAccess() => Authorize(ApiAccessScopeNames.ReadWorkflows, ApiAccessScopeNames.WriteWorkflows,
            ApiAccessScopeNames.ReadAgents, ApiAccessScopeNames.WriteAgents);
        FullAccess();
        var original = (await host.Client.GetFromJsonAsync<WorkflowSettings>(Route))!;
        var profile = Guid.NewGuid();
        original.VoiceSettings!.MicrophoneMode = AgentVoiceMicrophoneMode.Live;
        original.VoiceSettings.LiveSpeechToText.IsEnabled = true;
        original.VoiceSettings.LiveSpeechToText.ProviderProfileId = profile;
        using var changed = await host.Client.PostAsJsonAsync(Route, original);
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);

        Authorize(ApiAccessScopeNames.ReadWorkflows, ApiAccessScopeNames.WriteWorkflows);
        var restricted = await host.Client.GetStringAsync(Route);
        Assert.DoesNotContain("voiceSettings", restricted, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(profile.ToString("D"), restricted);
        var policies = JsonSerializer.Deserialize<WorkflowSettings>(restricted, JsonSerializerOptions.Web)!;
        using var forbidden = await host.Client.PostAsJsonAsync(Route, policies with { VoiceSettings = AgentVoiceSettings.Default });
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        using var accepted = await host.Client.PostAsJsonAsync(Route, policies with {
            ArtifactPolicy = policies.ArtifactPolicy with { MaxInlinePayloadCharacters = 4567 }
        });
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        Assert.DoesNotContain("voiceSettings", await accepted.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);

        FullAccess();
        var current = (await host.Client.GetFromJsonAsync<WorkflowSettings>(Route))!;
        Assert.Equal(profile, current.VoiceSettings!.LiveSpeechToText.ProviderProfileId);
        Assert.Equal(4567, current.ArtifactPolicy.MaxInlinePayloadCharacters);
        var legacy = new AgentVoiceSettings {
            SchemaVersion = 1,
            TextToSpeech = new() { DriverKind = AgentVoiceDriverKind.OpenAi }
        };
        Assert.True(legacy.IsCompatible());
        using var downgrade = await host.Client.PostAsJsonAsync(Route, current with { VoiceSettings = legacy });
        Assert.Equal(HttpStatusCode.BadRequest, downgrade.StatusCode);
        var error = await downgrade.Content.ReadFromJsonAsync<ApiErrorResponse>();
        Assert.Equal("workflows.request-invalid", Assert.Single(error!.Errors).Code);
        var latest = (await host.Client.GetFromJsonAsync<WorkflowSettings>(Route))!;
        Assert.Equal(current.UpdatedAtUtc, latest.UpdatedAtUtc);
        Assert.Equal(AgentVoiceMicrophoneMode.Live, latest.NormalizedVoiceSettings.MicrophoneMode);
        Assert.Equal(profile, latest.NormalizedVoiceSettings.LiveSpeechToText.ProviderProfileId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Missing_or_stale_original_returns_conflict_and_preserves_current_settings(bool staleOriginal) {
        await using var host = await ApiTestHost.CreateAsync(jwtEnabled: false);
        Assert.Equal(TestDatabaseProviderKind.PostgreSql, host.ActiveProfile.Provider);
        var initial = await host.Client.GetFromJsonAsync<WorkflowSettings>(Route);
        Assert.NotNull(initial);
        using var created = await host.Client.PostAsJsonAsync(Route, initial);
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        var original = await created.Content.ReadFromJsonAsync<WorkflowSettings>();
        Assert.NotNull(original);
        Assert.NotNull(original.UpdatedAtUtc);
        using var peer = await host.Client.PostAsJsonAsync(Route, original with {
            ArtifactPolicy = original.ArtifactPolicy with { MaxInlinePayloadCharacters = 800 }
        });
        Assert.Equal(HttpStatusCode.OK, peer.StatusCode);
        var winner = await peer.Content.ReadFromJsonAsync<WorkflowSettings>();
        Assert.NotNull(winner);
        using var refused = await host.Client.PostAsJsonAsync(Route, original with {
            UpdatedAtUtc = staleOriginal ? original.UpdatedAtUtc : null,
            ArtifactPolicy = original.ArtifactPolicy with { MaxInlinePayloadCharacters = 512 }
        });
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        var error = await refused.Content.ReadFromJsonAsync<ApiErrorResponse>();
        Assert.NotNull(error);
        Assert.Equal("workflows.settings-conflict", Assert.Single(error.Errors).Code);
        Assert.Equal(JsonSerializer.Serialize(winner), JsonSerializer.Serialize(await host.Client.GetFromJsonAsync<WorkflowSettings>(Route)));
    }

    [Fact]
    public async Task Openapi_declares_the_original_settings_revision_and_conflict_response() {
        await using var host = await ApiTestHost.CreateAsync(jwtEnabled: false);
        using var document = JsonDocument.Parse(await host.Client.GetStringAsync("/openapi/v1.json"));
        Assert.True(document.RootElement.GetProperty("paths").GetProperty(Route).GetProperty("post")
            .GetProperty("responses").TryGetProperty("409", out _));
        var schemas = document.RootElement.GetProperty("components").GetProperty("schemas");
        var original = schemas.GetProperty(nameof(WorkflowSettings)).GetProperty("properties").GetProperty("updatedAtUtc");
        Assert.Contains("create-only", original.GetProperty("description").GetString(), StringComparison.Ordinal);
        var voice = schemas.GetProperty(nameof(AgentVoiceSettings)).GetProperty("properties").GetProperty("updatedAtUtc");
        Assert.Contains("Original", voice.GetProperty("description").GetString(), StringComparison.Ordinal);
    }
}
