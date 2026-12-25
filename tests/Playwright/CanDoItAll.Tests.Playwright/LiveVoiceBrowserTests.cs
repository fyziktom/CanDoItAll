using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Voice;
using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Modules.Security;
using ProviderMetadata = CanDoItAll.Modules.AgentFramework.ProviderManagement.ProviderMetadata;
using CanDoItAll.SharedKernel;
using CanDoItAll.Tests.Support;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;

namespace CanDoItAll.Tests.Playwright;

internal sealed class LocalVoiceBrowserFact : FactAttribute {
    internal const string Endpoint = "CANDOITALL_TEST_SPEACHES_ROOT";
    internal const string Sample = "CANDOITALL_TEST_CZECH_WAV";

    public LocalVoiceBrowserFact(bool realtime = false) {
        if (Environment.GetEnvironmentVariable("CANDOITALL_RUN_LIVE_PROVIDER_TESTS") != "1" ||
            realtime && Environment.GetEnvironmentVariable("CANDOITALL_TEST_REALTIME") != "1" ||
            string.IsNullOrEmpty(Environment.GetEnvironmentVariable(Endpoint)) ||
            string.IsNullOrEmpty(Environment.GetEnvironmentVariable(Sample))) {
            Skip = "Provide a synthetic Czech WAV and enable the loopback Speaches fixture.";
        }
    }
}

internal sealed class LocalReviewBrowserFact : FactAttribute {
    public const string Endpoint = "CANDOITALL_TEST_OLLAMA_ROOT";

    public LocalReviewBrowserFact() {
        if (Environment.GetEnvironmentVariable("CANDOITALL_RUN_LIVE_PROVIDER_TESTS") != "1" ||
            string.IsNullOrEmpty(Environment.GetEnvironmentVariable(Endpoint))) {
            Skip = "Enable the local Ollama catalog with gemma4:12b and qwen3:4b installed.";
        }
    }
}

[Trait("Category", "Playwright")]
[Trait("Category", "LiveProcess")]
public sealed partial class LiveVoiceBrowserTests {
    private const string Speech = "speaches-ai/piper-cs_CZ-jirka-medium";
    private const string Transcription = "Systran/faster-whisper-small";

    [LocalVoiceBrowserFact]
    public Task LocalSpeechAndIndependentRecordingUseSavedRoutesWithoutChangingTheDraftOrSendingAChat() => VerifyAsync(false);

    [LocalVoiceBrowserFact(true)]
    public Task LiveTranscriptionAndLocalSpeechHaveDifferentRecipients() => VerifyAsync(true);

    [LocalVoiceBrowserFact(true)]
    public Task AgentsChooseSeparateLocalAndRealtimeServicesWithWorkspaceVoiceDisabled() => VerifyAsync(true, true);

    [LocalReviewBrowserFact]
    public async Task OllamaReviewSavesOnlyTheTwoConfirmedAgentsAfterComparison() {
        var endpoint = new Uri(Environment.GetEnvironmentVariable(LocalReviewBrowserFact.Endpoint)!);
        Assert.True(endpoint.IsLoopback);
        const string replacement = "qwen3:4b";
        const string original = "gemma4:12b";
        await using var environment = CanDoItAllTestEnvironment.Create("local-ollama-review");
        var profile = environment.CreatePostgreSqlProfile("native");
        Guid provider;
        var ids = new List<Guid>();
        await using (var seed = await TestApplicationBootstrap.BuildServiceProviderAsync(profile,
            "LocalOllamaReviewSeed", TestSchemaBootstrapModules.Full)) {
            await using var scope = seed.CreateAsyncScope();
            var services = scope.ServiceProvider;
            provider = await services.GetRequiredService<IProviderProfileRegistry>().SaveProviderAsync(new() {
                Name = "Local Ollama review", Kind = ProviderKind.Ollama,
                Transport = ProviderTransportKind.ChatCompletions, BaseUrl = endpoint.AbsoluteUri,
                DefaultModel = replacement, SuggestedModels = [original, replacement],
                ModelPrices = [
                    new() { Model = replacement, TariffKind = ProviderTariffKind.ExplicitFree },
                    new() { Model = original, TariffKind = ProviderTariffKind.ExplicitFree }
                ], IsEnabled = true
            });
            var workspace = services.GetRequiredService<IAgentFrameworkWorkspaceService>();
            foreach (var name in new[] { "Alice", "Bob", "Carol" }) {
                var agent = await workspace.SaveAgentDefinitionAsync(new() {
                    Name = name, Instructions = "Return a short greeting.", ProviderProfileId = provider,
                    Model = original, Status = AgentLifecycleStatus.Active
                });
                ids.Add(agent.Id);
            }
        }
        await using var host = new VoiceApp(profile);
        host.UseKestrel(0);
        using var client = host.CreateClient(new() { AllowAutoRedirect = false });
        var url = host.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single().TrimEnd('/');
        using var playwright = await Microsoft.Playwright.Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new() { Headless = true });
        var page = await browser.NewPageAsync(new() { ViewportSize = new() { Width = 1600, Height = 1000 } });
        var folder = Path.Combine(PlaywrightTestHostPaths.RepositoryRoot, "output", "playwright", "local-voice", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        Task<byte[]> Shot(string name) => page.ScreenshotAsync(new() { Path = Path.Combine(folder, name + ".png") });
        async Task<int> ChangedAsync() {
            await using var scope = host.Services.CreateAsyncScope();
            var workspace = scope.ServiceProvider.GetRequiredService<IAgentFrameworkWorkspaceService>();
            var changed = 0;
            foreach (var id in ids) {
                var agent = await workspace.GetAgentEditorAsync(id);
                Assert.Equal(provider, agent.ProviderProfileId);
                Assert.Equal("Return a short greeting.", agent.Instructions);
                Assert.True(agent.Model is original or replacement);
                if (agent.Model == replacement) {
                    changed++;
                }
            }
            return changed;
        }
        try {
            await page.GotoAsync(url + "/agents?tab=providers");
            await PlaywrightAppFixture.CompleteDatabaseStartupAsync(page);
            await page.GetByTestId("providers-review-models").ClickAsync();
            await page.GetByTestId("model-review-provider").SelectOptionAsync(provider.ToString("D"));
            await page.GetByTestId("model-review-live").CheckAsync();
            await page.GetByTestId("model-review-scan").ClickAsync();
            await page.GetByTestId("model-review-again").WaitForAsync();
            await Shot("ollama");
            var choices = page.GetByTestId("model-review-choose");
            await Assertions.Expect(choices).ToHaveCountAsync(3);
            await choices.First.ClickAsync();
            await page.GetByTestId("model-review-replacement").SelectOptionAsync(replacement);
            await page.GetByTestId("model-review-add-agent").First.CheckAsync();
            await page.GetByTestId("model-review-compare").ClickAsync();
            var save = page.GetByTestId("model-review-save");
            await Assertions.Expect(save).ToContainTextAsync("Save 2 agent models");
            await Shot("compare");
            Assert.Equal(0, await ChangedAsync());
            await save.ClickAsync();
            var result = page.GetByTestId("model-review-outcome");
            await result.WaitForAsync();
            await Shot("saved");
            await Assertions.Expect(result).ToContainTextAsync("Verified 2 of 2");
            Assert.Equal(2, await ChangedAsync());
            await page.ReloadAsync();
            await PlaywrightAppFixture.CompleteDatabaseStartupAsync(page);
            await page.GetByTestId("providers-review-models").ClickAsync();
            await page.GetByTestId("model-review-provider").SelectOptionAsync(provider.ToString("D"));
            await page.GetByTestId("model-review-live").CheckAsync();
            await page.GetByTestId("model-review-scan").ClickAsync();
            await page.GetByTestId("model-review-history").ClickAsync();
            var restore = page.GetByTestId("model-review-restore");
            await Assertions.Expect(restore).ToHaveCountAsync(2);
            await Shot("history");
            await restore.First.ClickAsync();
            await Assertions.Expect(save).ToContainTextAsync("Restore agent model");
            Assert.Equal(2, await ChangedAsync());
            await save.ClickAsync();
            await result.WaitForAsync();
            await Shot("restored");
            Assert.Equal(1, await ChangedAsync());
        } catch {
            await Shot("review-failure");
            throw;
        }
    }


    private static async Task VerifyAsync(bool realtime, bool perAgent = false) {
        var endpoint = new Uri(Environment.GetEnvironmentVariable(LocalVoiceBrowserFact.Endpoint)!);
        Assert.True(endpoint.IsLoopback);
        var recording = Path.GetFullPath(Environment.GetEnvironmentVariable(LocalVoiceBrowserFact.Sample)!);
        Assert.True(File.Exists(recording));
        await using var environment = CanDoItAllTestEnvironment.Create("local-voice-browser");
        var profile = environment.CreatePostgreSqlProfile("native");
        await using (var seed = await TestApplicationBootstrap.BuildServiceProviderAsync(profile,
            "LocalVoiceBrowserSeed", TestSchemaBootstrapModules.Full)) {
            await ConfigureAsync(seed, endpoint, realtime, perAgent);
        }
        await using var host = new VoiceApp(profile);
        host.UseKestrel(0);
        using var client = host.CreateClient(new() { AllowAutoRedirect = false });
        var url = host.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single().TrimEnd('/');
        using var playwright = await Microsoft.Playwright.Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new() {
            Headless = true, Args = ["--use-fake-ui-for-media-stream", "--use-fake-device-for-media-stream",
                "--use-file-for-fake-audio-capture=" + recording]
        });
        await using var context = await browser.NewContextAsync(new() { ViewportSize = new() { Width = 1920, Height = 1080 } });
        var page = await context.NewPageAsync();
        page.SetDefaultTimeout(30000);
        var evidence = Path.Combine(PlaywrightTestHostPaths.RepositoryRoot, "output", "playwright", "local-voice", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(evidence);
        Task<byte[]> Shot(string name) => page.ScreenshotAsync(new() { Path = Path.Combine(evidence, name + ".png") });
        var authorizations = 0;
        page.Dialog += async (_, dialog) => {
            if (perAgent && dialog.Type == "beforeunload") {
                await dialog.AcceptAsync();
                return;
            }
            if (dialog.Type == "confirm" && dialog.Message.Contains("Czech voice test", StringComparison.Ordinal) &&
                (dialog.Message.Contains("127.0.0.1", StringComparison.Ordinal) ||
                realtime && dialog.Message.Contains("api.openai.com", StringComparison.Ordinal) &&
                (dialog.Message.Contains(AgentVoiceDefaults.OpenAiLiveTranscriptionModel, StringComparison.Ordinal) ||
                 dialog.Message.Contains(AgentVoiceDefaults.OpenAiRealtimeSpeechModel, StringComparison.Ordinal)))) {
                Interlocked.Increment(ref authorizations);
                await dialog.AcceptAsync();
            } else {
                await dialog.DismissAsync();
            }
        };
        try {
            if (perAgent) {
                await VerifyAgentSpeechAsync(host.Services, page, url, Shot);
                Assert.Equal(1, authorizations);
                return;
            }
            await page.GotoAsync(url + "/agents?tab=voice");
            await PlaywrightAppFixture.CompleteDatabaseStartupAsync(page);
            await page.GetByTestId("agents-voice-test-speech").WaitForAsync();
            await Shot("settings");
            var draft = page.GetByTestId("agents-voice-sample-text");
            const string preview = "Zítra odpoledne bude svítit slunce.";
            await draft.FillAsync(preview);
            await draft.PressAsync("Tab");
            await page.EvaluateAsync("""
                () => {
                    window.Audio = class extends Audio {
                        constructor(...args) {
                            super(...args);
                            this.addEventListener('ended', () => window.voicePlayed = this.currentTime, {once: true});
                        }
                    };
                }
                """);
            await page.GetByTestId("agents-voice-test-speech").ClickAsync();
            await page.GetByText("Test complete. Settings unchanged.", new() { Exact = true }).WaitForAsync();
            await page.WaitForFunctionAsync("() => window.voicePlayed > 0.5");
            await page.GetByTestId(realtime ? "agents-voice-test-live" : "agents-voice-test-file").ClickAsync();
            await page.GetByTestId("agents-voice-test-result").WaitForAsync();
            await Shot("transcript");
            await Assertions.Expect(page.GetByTestId("agents-voice-test-result")).ToContainTextAsync("kolo");
            Assert.Equal(2, authorizations);
            Assert.Equal(preview, await draft.InputValueAsync());
            await using var check = host.Services.CreateAsyncScope();
            var persisted = await check.ServiceProvider.GetRequiredService<IAgentVoiceService>().GetSettingsAsync();
            Assert.NotEqual(preview, persisted.SampleText);
            if (realtime) {
                Assert.Equal(AgentVoiceMicrophoneMode.Live, persisted.MicrophoneMode);
                Assert.NotEqual(persisted.LiveSpeechToText.ProviderProfileId, persisted.TextToSpeech.ProviderProfileId);
                var remote = persisted.LiveSpeechToText.ProviderProfileId!.Value.ToString("D");
                await page.GetByTestId("agents-voice-tts-driver").SelectOptionAsync(nameof(AgentVoiceDriverKind.OpenAiRealtime));
                await page.GetByTestId("agents-voice-tts-provider").SelectOptionAsync(remote);
                await Assertions.Expect(page.GetByTestId("agents-voice-tts-model")).ToHaveValueAsync(AgentVoiceDefaults.OpenAiRealtimeSpeechModel);
                await Assertions.Expect(page.GetByTestId("agents-voice-default-voice")).ToHaveValueAsync(AgentVoiceDefaults.OpenAiVoiceId);
                await Assertions.Expect(page.GetByTestId("agents-voice-format")).ToHaveValueAsync(AgentVoiceDefaults.WaveFormat);
                await page.EvaluateAsync("() => window.voicePlayed = 0");
                await page.GetByTestId("agents-voice-test-speech").ClickAsync();
                await page.WaitForFunctionAsync("() => window.voicePlayed > 0.5");
                await Shot("realtime-speech");
                Assert.Equal(3, authorizations);
                var unchanged = await check.ServiceProvider.GetRequiredService<IAgentVoiceService>().GetSettingsAsync();
                Assert.Equal(persisted.UpdatedAtUtc, unchanged.UpdatedAtUtc);
                Assert.Equal(AgentVoiceDriverKind.VoiceHttp, unchanged.TextToSpeech.DriverKind);
                return;
            }
            page = await page.Context.NewPageAsync();
            await page.GotoAsync(url + "/agents?tab=providers");
            await PlaywrightAppFixture.CompleteDatabaseStartupAsync(page);
            await page.GetByTestId("providers-review-models").ClickAsync();
            await page.GetByTestId("model-review-scan").WaitForAsync();
            await Shot("review");
            await page.GetByTestId("model-review-scan").ClickAsync();
            await page.GetByTestId("model-review-again").WaitForAsync();
            await Shot("results");
        } catch {
            await Shot("failure");
            throw;
        }
    }

    private static async Task ConfigureAsync(IServiceProvider services, Uri endpoint, bool realtime, bool perAgent) {
        await using var scope = services.CreateAsyncScope();
        var id = await scope.ServiceProvider.GetRequiredService<IProviderProfileRegistry>().SaveProviderAsync(new() {
            Name = "Czech voice test", Kind = ProviderKind.VoiceHttp, Transport = ProviderTransportKind.Audio,
            IsPrivateProvider = true,
            Purpose = ProviderProfilePurpose.Voice, BaseUrl = endpoint.AbsoluteUri,
            DefaultModel = Speech, SuggestedModels = [Speech, Transcription],
            ConfigurationJson = new VoiceHttpConfiguration {
                Authentication = VoiceHttpAuthentication.None, SpeechModel = Speech, TranscriptionModel = Transcription, Voices = ["jirka"]
            }.Write("{}"),
            SupportsStreaming = false, SupportsTools = false, IsEnabled = true
        });
        var voice = scope.ServiceProvider.GetRequiredService<IAgentVoiceService>();
        var settings = await voice.GetSettingsAsync();
        settings.SpeechToText = new() {
            IsEnabled = true, ProviderProfileId = id, Model = Transcription, DriverKind = AgentVoiceDriverKind.VoiceHttp, Language = "cs"
        };
        settings.TextToSpeech = new() {
            IsEnabled = true, ProviderProfileId = id, Model = Speech, DriverKind = AgentVoiceDriverKind.VoiceHttp,
            VoiceId = "jirka", ResponseFormat = AgentVoiceDefaults.WaveFormat
        };
        if (realtime) {
            Assert.Equal("1", Environment.GetEnvironmentVariable("CANDOITALL_TEST_REALTIME"));
            var key = Environment.GetEnvironmentVariable("OPENAI_API_KEY");
            Assert.False(string.IsNullOrWhiteSpace(key));
            var secret = await scope.ServiceProvider.GetRequiredService<SecretService>().SaveAsync(new SecretEditorModel {
                Name = "Synthetic live speech", Kind = SecretKind.ApiKey, SecretValue = key!, Scope = "workspace"
            });
            Assert.True(secret.IsSuccess);
            var remote = await scope.ServiceProvider.GetRequiredService<IProviderProfileRegistry>().SaveProviderAsync(new() {
                Name = "Czech voice test Realtime", Kind = ProviderKind.OpenAi,
                Transport = ProviderTransportKind.Responses, BaseUrl = "https://api.openai.com/v1",
                ApiKeyEnvironmentVariable = ProviderMetadata.CreateSecretReference(secret.Value),
                DefaultModel = AgentVoiceDefaults.OpenAiLiveTranscriptionModel,
                SuggestedModels = [AgentVoiceDefaults.OpenAiLiveTranscriptionModel, AgentVoiceDefaults.OpenAiRealtimeSpeechModel], IsEnabled = true,
                ConfigurationJson = perAgent ? RealtimeServices() : "{}"
            });
            settings.MicrophoneMode = AgentVoiceMicrophoneMode.Live;
            settings.LiveSpeechToText = new() {
                IsEnabled = true, ProviderProfileId = remote, Model = AgentVoiceDefaults.OpenAiLiveTranscriptionModel,
                DriverKind = AgentVoiceDriverKind.OpenAiRealtime, Language = "cs"
            };
        }
        if (perAgent) {
            var workspace = scope.ServiceProvider.GetRequiredService<IAgentFrameworkWorkspaceService>();
            foreach (var name in new[] { LocalAgent, RemoteAgent }) {
                await workspace.SaveAgentAsync(new AgentEditorModel {
                    Name = name, Status = AgentLifecycleStatus.Active, Instructions = "Record a draft. Do not submit it."
                });
            }
            return;
        }
        await voice.SaveSettingsAsync(settings);
    }

    private sealed class VoiceApp(TestDatabaseProfile profile) : WebApplicationFactory<CanDoItAll.Web.Components.App> {
        protected override void ConfigureWebHost(IWebHostBuilder builder) {
            builder.UseEnvironment("Development");
            builder.UseContentRoot(Path.Combine(PlaywrightTestHostPaths.RepositoryRoot, "src", "App", "CanDoItAll.Web"));
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(profile.CreateConfigurationValues(
                new Dictionary<string, string?> {
                    ["DevelopmentManager:TuningModeEnabled"] = "false",
                    ["Workbench:RuntimePresentation:EnableWindowsTerminal"] = "false",
                    [LocalRuntimeHostedWorkerPolicy.LaneKindConfigurationKey] = LocalRuntimeHostedWorkerPolicy.McpToolHostLaneKind
                })));
        }
    }
}
