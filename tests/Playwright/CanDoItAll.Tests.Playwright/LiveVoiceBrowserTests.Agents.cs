using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Voice;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;

namespace CanDoItAll.Tests.Playwright;

public sealed partial class LiveVoiceBrowserTests {
    private const string LocalAgent = "Private dictation";
    private const string RemoteAgent = "Realtime dictation";

    private static string RealtimeServices() => InferenceServices.Write("{}", new(1, [
        new(AgentProviderOperationKind.TranscribeRealtimeSpeech, [AgentVoiceDefaults.OpenAiLiveTranscriptionModel],
            AgentVoiceDefaults.OpenAiLiveTranscriptionModel),
        new(AgentProviderOperationKind.SynthesizeRealtimeSpeech, [AgentVoiceDefaults.OpenAiRealtimeSpeechModel],
            AgentVoiceDefaults.OpenAiRealtimeSpeechModel, [AgentVoiceDefaults.OpenAiVoiceId])
    ]));

    private static async Task VerifyAgentSpeechAsync(IServiceProvider services, IPage page, string origin, Func<string, Task<byte[]>> shot) {
        await using var scope = services.CreateAsyncScope();
        var workspace = scope.ServiceProvider.GetRequiredService<IAgentFrameworkWorkspaceService>();
        var agents = await workspace.ListAgentsAsync(includeTemplates: false);
        var local = agents.Single(agent => agent.Name == LocalAgent).Id;
        var remote = agents.Single(agent => agent.Name == RemoteAgent).Id;
        var voice = scope.ServiceProvider.GetRequiredService<IAgentVoiceService>();
        var before = await voice.GetSettingsAsync();
        Assert.False(before.SpeechToText.IsEnabled || before.LiveSpeechToText.IsEnabled || before.TextToSpeech.IsEnabled);
        await ConfigureAgentAsync(local, false);
        await ConfigureAgentAsync(remote, true);
        await RecordAsync(local, false);
        await RecordAsync(remote, true);
        Assert.Equal(before.UpdatedAtUtc, (await voice.GetSettingsAsync()).UpdatedAtUtc);
        var localAccess = (await workspace.GetAgentEditorAsync(local)).VoiceAccess;
        var remoteAccess = (await workspace.GetAgentEditorAsync(remote)).VoiceAccess;
        Assert.True(localAccess.Routing is { Microphone.DriverKind: AgentVoiceDriverKind.VoiceHttp, Speech.VoiceId: "jirka" });
        Assert.True(remoteAccess.Routing is { Microphone.DriverKind: AgentVoiceDriverKind.OpenAiRealtime,
            Speech.VoiceId: AgentVoiceDefaults.OpenAiVoiceId, Files.DriverKind: AgentVoiceDriverKind.VoiceHttp });

        async Task ConfigureAgentAsync(Guid id, bool realtime) {
            await page.GotoAsync($"{origin}/agents?tab=agents&agentId={id:D}");
            await PlaywrightAppFixture.CompleteDatabaseStartupAsync(page);
            await WaitForInteractiveAsync();
            var editor = page.GetByTestId("agents-details-dialog").Last;
            await editor.GetByRole(AriaRole.Tab, new() { Name = "Voice", Exact = true }).ClickAsync();
            await editor.GetByTestId("agents-catalog-voice-enabled").CheckAsync();
            await ChooseAsync("microphone", realtime ? AgentVoiceDefaults.OpenAiLiveTranscriptionModel : Transcription);
            await editor.GetByTestId("agents-catalog-voice-microphone-language").SelectOptionAsync("cs");
            await ChooseAsync("files", Transcription);
            await ChooseAsync("speech", realtime ? AgentVoiceDefaults.OpenAiRealtimeSpeechModel : Speech);
            await editor.GetByTestId("agents-catalog-voice-override").SelectOptionAsync(realtime ? AgentVoiceDefaults.OpenAiVoiceId : "jirka");
            var save = editor.GetByTestId("agents-catalog-save");
            await Assertions.Expect(save).ToBeInViewportAsync();
            await shot(realtime ? "agent-realtime" : "agent-local");
            await save.ClickAsync();
            await page.GetByText("Agent saved", new() { Exact = true }).First.WaitForAsync(new() { Timeout = 60_000 });

            async Task ChooseAsync(string slot, string model) {
                var select = editor.GetByTestId($"agents-catalog-voice-{slot}");
                var option = select.Locator("option").Filter(new() { HasText = model + " (default)" });
                var value = await option.GetAttributeAsync("value");
                Assert.NotNull(value);
                await select.SelectOptionAsync(value);
                await Assertions.Expect(select).ToHaveValueAsync(value);
            }
        }

        async Task RecordAsync(Guid id, bool realtime) {
            await page.GotoAsync($"{origin}/agents?tab=chat&agentId={id:D}");
            await PlaywrightAppFixture.CompleteDatabaseStartupAsync(page);
            await WaitForInteractiveAsync();
            var chat = page.GetByTestId("agents-chat-panel");
            await chat.GetByText("Selected agent: " + (realtime ? RemoteAgent : LocalAgent), new() { Exact = true }).WaitForAsync();
            await chat.GetByRole(AriaRole.Button, new() { Name = "New thread", Exact = true }).ClickAsync();
            await chat.GetByText("This thread is ready for the first prompt", new() { Exact = true }).WaitForAsync();
            var input = chat.GetByTestId("chat-prompt-input");
            await input.FillAsync("Review this recording");
            await input.PressAsync("Tab");
            await Assertions.Expect(input).ToHaveValueAsync("Review this recording");
            var microphone = chat.GetByTestId("chat-voice-record-button");
            await microphone.ClickAsync();
            await Assertions.Expect(microphone).ToHaveAttributeAsync("aria-label", "Stop voice recording", new() { Timeout = 45_000 });
            var start = await page.EvaluateAsync<double>("() => performance.now()");
            await page.WaitForFunctionAsync("start => performance.now() - start >= 4200", start);
            await microphone.ClickAsync();
            await Assertions.Expect(input).ToHaveValueAsync(new System.Text.RegularExpressions.Regex("kolo", System.Text.RegularExpressions.RegexOptions.IgnoreCase),
                new() { Timeout = 90_000 });
            Assert.Contains("Review this recording", await input.InputValueAsync());
            await shot(realtime ? "chat-realtime" : "chat-local");
        }

        Task WaitForInteractiveAsync() =>
            page.WaitForFunctionAsync("() => typeof databaseSwitchListeners !== 'undefined' && databaseSwitchListeners.size === 1");
    }
}
