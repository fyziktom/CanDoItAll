using System.Text.RegularExpressions;
using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Voice;
using CanDoItAll.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;

namespace CanDoItAll.Tests.Playwright;

public sealed partial class SharedWorkspaceBrowserTests {
    [SharedWorkspaceFixtureFact("CANDOITALL_LIVE_PRIVATE_CONVERSATIONS", "1")]
    public async Task Live_private_voice_uses_synthetic_Realtime_audio_and_shows_captions_before_draft_review() {
        await using var shared = new ApiAccessProductionHost();
        var password = ApiAccessProductionHost.Secret();
        var (settings, _) = await CreatePrivatePairAsync(shared, password);
        await using var owner = await TestApplicationBootstrap.BuildServiceProviderAsync(shared.OwnedDatabaseProfile,
            "CanDoItAll.Tests.PrivateConversationAgents", TestSchemaBootstrapModules.Full, settings);
        await using var scope = owner.CreateAsyncScope();
        var providerId = await AddLiveProviderAsync(shared, scope.ServiceProvider);
        var catalog = scope.ServiceProvider.GetRequiredService<IAgentFrameworkWorkspaceService>();
        var provider = (await catalog.ListProvidersAsync()).Single(profile => profile.Id == providerId);
        var voice = scope.ServiceProvider.GetRequiredService<IAgentVoiceService>();
        var defaults = await voice.GetSettingsAsync();
        Assert.True(SharedConversationScenario.ApplyVoiceDefaults(defaults, provider, initialize: true));
        defaults.AutoSendRecording = true;
        var saved = await voice.SaveSettingsAsync(defaults);
        Assert.Equal(AgentVoiceMicrophoneMode.Live, saved.MicrophoneMode);
        Assert.Equal(AgentVoiceDefaults.OpenAiLiveTranscriptionModel, saved.LiveSpeechToText.Model);
        Assert.Equal(AgentVoiceDefaults.OpenAiRealtimeSpeechModel, saved.TextToSpeech.Model);
        Assert.Equal(AgentVoiceDefaults.WaveFormat, saved.TextToSpeech.ResponseFormat);
        var recording = Path.Combine(shared.RootPath, "synthetic-meeting.wav");

        using var playwright = await Microsoft.Playwright.Playwright.CreateAsync();
        var thread = await ReadSyntheticMessageAsync(playwright, shared, password, recording);
        await using var browser = await playwright.Chromium.LaunchAsync(new() {
            Headless = true, Args = ["--use-fake-device-for-media-stream", "--use-fake-ui-for-media-stream",
                "--use-file-for-fake-audio-capture=" + recording]
        });
        await using var context = await browser.NewContextAsync(new() {
            IgnoreHTTPSErrors = true, ViewportSize = new() { Width = 1680, Height = 1050 }
        });
        var page = await SignInAsync(context, shared, "writer", password);
        await page.GotoAsync(thread);
        await Assertions.Expect(page.GetByTestId("private-workspace")).ToHaveAttributeAsync("data-interactive", "true");
        await Assertions.Expect(page.GetByTestId("private-title")).ToHaveTextAsync("Private peer");
        var confirmations = 0;
        page.Dialog += async (_, dialog) => {
            if (dialog.Type == "confirm" && dialog.Message.Contains("api.openai.com", StringComparison.Ordinal) &&
                dialog.Message.Contains(AgentVoiceDefaults.OpenAiLiveTranscriptionModel, StringComparison.Ordinal) &&
                dialog.Message.Contains("draft", StringComparison.OrdinalIgnoreCase) &&
                Interlocked.Increment(ref confirmations) == 2) {
                await dialog.AcceptAsync();
            } else {
                await dialog.DismissAsync();
            }
        };
        var draft = page.GetByTestId("private-compose");
        var start = page.GetByTestId("private-editor").GetByTestId("private-voice-start");
        var status = page.GetByTestId("private-voice-status");
        var caption = page.GetByTestId("private-live-caption");
        const string prefix = "Draft under review";
        await draft.FillAsync(prefix);
        try {
            await start.ClickAsync();
            await Assertions.Expect(status).ToContainTextAsync("cancelled", new() { Timeout = 20000 });
            await Assertions.Expect(draft).ToHaveValueAsync(prefix);
            await start.ClickAsync();
            var finish = page.GetByTestId("private-voice-finish");
            await Assertions.Expect(finish).ToBeVisibleAsync(new() { Timeout = 30000 });
            await Assertions.Expect(caption).ToContainTextAsync(new Regex("meeting|friday", RegexOptions.IgnoreCase), new() { Timeout = 30000 });
            await Assertions.Expect(draft).ToHaveValueAsync(prefix);
            await CaptureConversationAsync(page, "live-voice");
            await finish.ClickAsync();
            await Assertions.Expect(draft).ToHaveValueAsync(new Regex(@"^Draft under review\s+[\s\S]*(?:meeting|friday)", RegexOptions.IgnoreCase),
                new() { Timeout = 30000 });
            await Assertions.Expect(caption).ToHaveCountAsync(0);
            await Assertions.Expect(page.GetByTestId("private-message")).ToHaveCountAsync(1);
            Assert.Equal(2, Volatile.Read(ref confirmations));
        } catch {
            await CaptureConversationAsync(page, "live-voice-incomplete");
            throw;
        }
    }

    private static async Task<string> ReadSyntheticMessageAsync(IPlaywright playwright, ApiAccessProductionHost shared,
        string password, string recording) {
        await using var browser = await playwright.Chromium.LaunchAsync(new() { Headless = true });
        await using var context = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true });
        var page = await OpenPrivatePairAsync(context, shared, password);
        const string script = "The project meeting is on Friday morning. Please bring the latest delivery schedule and the latest report.";
        await page.GetByTestId("private-compose").FillAsync(script);
        await page.GetByTestId("private-send").ClickAsync();
        await Assertions.Expect(page.GetByTestId("private-message")).ToContainTextAsync(script);
        await page.EvaluateAsync("""
            () => {
                const play = HTMLMediaElement.prototype.play;
                HTMLMediaElement.prototype.play = async function () {
                    await play.call(this);
                    if (this instanceof HTMLAudioElement && this.src.startsWith("blob:")) {
                        HTMLMediaElement.prototype.play = play;
                        const blob = await (await fetch(this.src)).blob();
                        const reader = new FileReader();
                        reader.onload = () => window.syntheticSpeech = reader.result;
                        reader.readAsDataURL(blob);
                    }
                };
            }
            """);
        try {
            await page.GetByTestId("private-voice-read").ClickAsync();
            await page.WaitForFunctionAsync("() => !!window.syntheticSpeech", null, new() { Timeout = 45000 });
            var data = await page.EvaluateAsync<string>("() => window.syntheticSpeech");
            const string prefix = "data:audio/wav;base64,";
            Assert.StartsWith(prefix, data);
            await File.WriteAllBytesAsync(recording, Convert.FromBase64String(data[prefix.Length..]));
            await Assertions.Expect(page.GetByTestId("private-voice-start")).ToBeEnabledAsync(new() { Timeout = 30000 });
            return page.Url;
        } catch {
            await CaptureConversationAsync(page, "live-speech-incomplete");
            throw;
        }
    }
}
