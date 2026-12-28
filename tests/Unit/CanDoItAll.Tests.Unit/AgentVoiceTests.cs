using System.Net;
using System.Text;
using System.Text.Json;
using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.ProviderHistory;
using CanDoItAll.AgentFramework.Workflows.Abstractions;
using CanDoItAll.AgentFramework.Providers;
using CanDoItAll.AgentFramework.Voice;
using CanDoItAll.SharedKernel;
using CanDoItAll.Tests.Unit.AgentFramework.Providers;

namespace CanDoItAll.Tests.Unit.AgentFramework;

public sealed partial class AgentVoiceTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Voice_settings_do_not_bless_an_older_form_with_a_fresh_workflow_revision(bool missingOriginal) {
        var catalog = new InMemoryWorkflowCatalogService(new WorkflowDefinitionValidator());
        var original = await catalog.SaveSettingsAsync(WorkflowSettings.Default);
        var driver = new CapturingVoiceDriver([]);
        var service = new AgentVoiceService(catalog, new InMemoryProviderRegistry([]), new StaticVoiceDriverFactory(driver, driver),
            new AgentVoiceSpeechTextPreprocessor(), new SpeechFirewall());
        var draft = await service.GetSettingsAsync();
        Assert.Equal(original.UpdatedAtUtc, draft.UpdatedAtUtc);
        draft.SampleText = "Unsaved local voice sample";
        if (missingOriginal) {
            draft.UpdatedAtUtc = null;
        }
        var winner = await catalog.SaveSettingsAsync(original with {
            ArtifactPolicy = original.ArtifactPolicy with { MaxInlinePayloadCharacters = 512 }
        });
        await Assert.ThrowsAsync<WorkflowSettingsConcurrencyException>(() => service.SaveSettingsAsync(draft));
        Assert.Equal(JsonSerializer.Serialize(winner), JsonSerializer.Serialize(await catalog.GetSettingsAsync()));
        Assert.Equal("Unsaved local voice sample", draft.SampleText);
    }

    [Fact]
    public async Task Voice_save_returns_the_new_original_and_preserves_other_workflow_settings() {
        var catalog = new InMemoryWorkflowCatalogService(new WorkflowDefinitionValidator());
        var original = await catalog.SaveSettingsAsync(WorkflowSettings.Default with {
            ArtifactPolicy = WorkflowSettings.Default.ArtifactPolicy with { MaxInlinePayloadCharacters = 512 }
        });
        var driver = new CapturingVoiceDriver([]);
        var service = new AgentVoiceService(catalog, new InMemoryProviderRegistry([]), new StaticVoiceDriverFactory(driver, driver),
            new AgentVoiceSpeechTextPreprocessor(), new SpeechFirewall());
        var draft = await service.GetSettingsAsync();
        draft.SampleText = "First voice sample";
        Assert.False(draft.AutoSendRecording);
        draft.AutoSendRecording = true;
        var accepted = await service.SaveSettingsAsync(draft);
        Assert.True(accepted.UpdatedAtUtc > original.UpdatedAtUtc);
        Assert.True((await service.GetSettingsAsync()).AutoSendRecording);
        Assert.Equal(accepted.UpdatedAtUtc, (await service.GetSettingsAsync()).UpdatedAtUtc);
        accepted.SampleText = "Second voice sample";
        accepted.AutoSendRecording = false;
        var next = await service.SaveSettingsAsync(accepted);
        Assert.True(next.UpdatedAtUtc > accepted.UpdatedAtUtc);
        Assert.False((await service.GetSettingsAsync()).AutoSendRecording);
        Assert.Equal("Second voice sample", (await service.GetSettingsAsync()).SampleText);
        Assert.Equal(512, (await catalog.GetSettingsAsync()).ArtifactPolicy.MaxInlinePayloadCharacters);
    }

    [Fact]
    public void VoiceAccessMetadata_WriteAndRead_RoundTrips()
    {
        var configuration = AgentVoiceAccessMetadata.Write("{}", new AgentVoiceAccessSettings
        {
            CanUseVoiceMode = true,
            PreferredVoiceId = " cedar "
        });

        var settings = AgentVoiceAccessMetadata.Read(configuration);

        Assert.True(settings.CanUseVoiceMode);
        Assert.Equal("cedar", settings.PreferredVoiceId);
    }

    [Fact]
    public void VoiceAccessMetadata_Normalize_ClearsVoiceWhenVoiceModeDisabled()
    {
        var settings = AgentVoiceAccessMetadata.Normalize(new AgentVoiceAccessSettings
        {
            CanUseVoiceMode = false,
            PreferredVoiceId = "marin"
        });

        Assert.False(settings.CanUseVoiceMode);
        Assert.Empty(settings.PreferredVoiceId);
    }

    [Fact]
    public void VoiceSettingsNormalizer_UsesAgentVoiceOverrideBeforeGeneralVoice()
    {
        var settings = new AgentTextToSpeechSettings
        {
            VoiceId = "marin"
        };
        var access = new AgentVoiceAccessSettings
        {
            CanUseVoiceMode = true,
            PreferredVoiceId = "cedar"
        };

        var voiceId = AgentVoiceSettingsNormalizer.ResolveEffectiveVoiceId(settings, access);

        Assert.Equal("cedar", voiceId);
    }

    [Fact]
    public void SpeechTextPreprocessor_RemovesFullGuidsAndAddsNotice()
    {
        var preprocessor = new AgentVoiceSpeechTextPreprocessor();
        var result = preprocessor.Prepare(
            "Project 5128a19c-2c76-4ea6-9458-349616e2c383 is active.",
            suppressIdentifierOmissionNotice: false);

        Assert.True(result.IdentifiersOmitted);
        Assert.True(result.IdentifierOmissionNoticeIncluded);
        Assert.Equal(1, result.RemovedIdentifierCount);
        Assert.StartsWith(AgentVoiceSpeechTextPreprocessor.IdentifierOmissionNotice, result.SpokenText, StringComparison.Ordinal);
        Assert.DoesNotContain("5128a19c-2c76-4ea6-9458-349616e2c383", result.SpokenText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Project", result.SpokenText, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("AI Tap id a845e5c9... is newest.", "a845e5c9")]
    [InlineData("Review item bf8ba85a\u2026 should be compared.", "bf8ba85a")]
    public void SpeechTextPreprocessor_RemovesTruncatedHexEllipsisIdsConservatively(
        string text,
        string identifierFragment)
    {
        var preprocessor = new AgentVoiceSpeechTextPreprocessor();
        var result = preprocessor.Prepare(text, suppressIdentifierOmissionNotice: false);

        Assert.True(result.IdentifiersOmitted);
        Assert.DoesNotContain(identifierFragment, result.SpokenText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(AgentVoiceSpeechTextPreprocessor.IdentifierOmissionNotice, result.SpokenText, StringComparison.Ordinal);
    }

    [Fact]
    public void SpeechTextPreprocessor_DoesNotRemoveShortOrNonHexEllipsisText()
    {
        var preprocessor = new AgentVoiceSpeechTextPreprocessor();
        var result = preprocessor.Prepare(
            "Use docs... then inspect project-alpha...",
            suppressIdentifierOmissionNotice: false);

        Assert.False(result.IdentifiersOmitted);
        Assert.False(result.IdentifierOmissionNoticeIncluded);
        Assert.Equal("Use docs... then inspect project-alpha...", result.SpokenText);
    }

    [Fact]
    public void SpeechTextPreprocessor_SuppressesNoticeWhenRequested()
    {
        var preprocessor = new AgentVoiceSpeechTextPreprocessor();
        var result = preprocessor.Prepare(
            "Project 5128a19c-2c76-4ea6-9458-349616e2c383 is active.",
            suppressIdentifierOmissionNotice: true);

        Assert.True(result.IdentifiersOmitted);
        Assert.False(result.IdentifierOmissionNoticeIncluded);
        Assert.DoesNotContain(AgentVoiceSpeechTextPreprocessor.IdentifierOmissionNotice, result.SpokenText, StringComparison.Ordinal);
        Assert.Equal("Project is active.", result.SpokenText);
    }

    [Fact]
    public void SpeechTextChunker_SplitsLongTextOnSentenceBoundaries()
    {
        var text = string.Join(
            ' ',
            Enumerable.Range(1, 6)
                .Select(index => $"Sentence {index} keeps enough detail to prove that speech text is grouped by complete sentences."));

        var chunks = AgentVoiceSpeechTextChunker.Split(text, maxChunkCharacters: 150);

        Assert.True(chunks.Count > 1);
        Assert.All(chunks, chunk => Assert.True(chunk.Length <= 150, chunk));
        Assert.All(chunks.Take(chunks.Count - 1), chunk => Assert.EndsWith(".", chunk));
        Assert.Equal(text, string.Join(' ', chunks));
    }

    [Theory]
    [InlineData("yes", AgentVoiceConfirmationIntent.Affirm)]
    [InlineData("ok this is good, store it", AgentVoiceConfirmationIntent.Affirm)]
    [InlineData("no, do not store this", AgentVoiceConfirmationIntent.Reject)]
    [InlineData("maybe change the wording", AgentVoiceConfirmationIntent.Unknown)]
    public void ConfirmationClassifier_ClassifiesExpectedPhrases(
        string transcript,
        AgentVoiceConfirmationIntent expectedIntent)
    {
        Assert.Equal(expectedIntent, AgentVoiceConfirmationClassifier.Classify(transcript));
    }

    [Theory]
    [InlineData(AgentVoiceDefaults.OpenAiTranscriptionModel, "languages[]")]
    [InlineData("gpt-4o-mini-transcribe", "language")]
    public async Task OpenAiProviderDriver_Transcription_BuildsExpectedRequest(string model, string languageField)
    {
        var handler = new CapturingHandler(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"text":"hello world"}""")
        });
        var driver = new OpenAiProviderDriver(new HttpClient(handler), new FixedProviderDriverCredentialResolver("test-key"));

        var result = await driver.TranscribeSpeechAsync(new ProviderSpeechToTextRequest(
            CreateProvider(),
            model,
            [new ProviderSpeechToTextAudio("voice.webm", "audio/webm", [1, 2, 3])],
            "en",
            "The phrase may contain the words testing record."));

        Assert.Equal("hello world", result.Text);
        Assert.Equal(HttpMethod.Post, handler.Request!.Method);
        Assert.Equal("https://api.openai.com/v1/audio/transcriptions", handler.Request.RequestUri!.AbsoluteUri);
        Assert.Equal("Bearer", handler.Request.Headers.Authorization!.Scheme);
        Assert.Equal("test-key", handler.Request.Headers.Authorization.Parameter);
        Assert.IsType<MultipartFormDataContent>(handler.Request.Content);
        Assert.Contains(model, handler.RequestBody, StringComparison.Ordinal);
        Assert.Contains(languageField, handler.RequestBody, StringComparison.Ordinal);
        Assert.Contains("en", handler.RequestBody, StringComparison.Ordinal);
        Assert.Contains("The phrase may contain the words testing record.", handler.RequestBody, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OpenAiProviderDriver_Synthesis_BuildsExpectedRequest()
    {
        var handler = new CapturingHandler(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(SpeechAudioSamples.Silence("mp3"))
        });
        var driver = new OpenAiProviderDriver(new HttpClient(handler), new FixedProviderDriverCredentialResolver("test-key"));

        var result = await driver.SynthesizeSpeechAsync(new ProviderTextToSpeechRequest(
            CreateProvider(),
            "gpt-4o-mini-tts",
            "hello",
            "cedar",
            "mp3",
            string.Empty));

        using var json = JsonDocument.Parse(handler.RequestBody);

        Assert.Equal("audio/mpeg", result.ContentType);
        Assert.Equal("https://api.openai.com/v1/audio/speech", handler.Request!.RequestUri!.AbsoluteUri);
        Assert.Equal("gpt-4o-mini-tts", json.RootElement.GetProperty("model").GetString());
        Assert.Equal("cedar", json.RootElement.GetProperty("voice").GetString());
        Assert.Equal("hello", json.RootElement.GetProperty("input").GetString());
        Assert.Equal("mp3", json.RootElement.GetProperty("response_format").GetString());
        Assert.False(json.RootElement.TryGetProperty("instructions", out _));
    }

    [Theory]
    [InlineData("opus", "audio/ogg; codecs=opus")]
    [InlineData("aac", "audio/aac")]
    [InlineData("flac", "audio/flac")]
    [InlineData("wav", "audio/wav")]
    public async Task OpenAiProviderDriver_Synthesis_ReturnsBrowserPlayableContentType(
        string responseFormat,
        string expectedContentType)
    {
        var audio = SpeechAudioSamples.Silence(responseFormat);
        var handler = new CapturingHandler(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(audio) { Headers = { ContentType = new("application/octet-stream") } }
        });
        var driver = new OpenAiProviderDriver(new HttpClient(handler), new FixedProviderDriverCredentialResolver("test-key"));

        var result = await driver.SynthesizeSpeechAsync(new ProviderTextToSpeechRequest(
            CreateProvider(),
            "gpt-4o-mini-tts",
            "hello",
            "cedar",
            responseFormat,
            string.Empty));

        using var json = JsonDocument.Parse(handler.RequestBody);

        Assert.Equal(expectedContentType, result.ContentType);
        Assert.Equal(responseFormat, result.ResponseFormat);
        Assert.Equal(responseFormat, json.RootElement.GetProperty("response_format").GetString());
        Assert.Equal(audio, result.AudioBytes);
    }

    [Fact]
    public async Task OpenAiProviderDriver_Synthesis_WrapsPcmForBrowserPlayback()
    {
        var handler = new CapturingHandler(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent([1, 0, 2, 0]) { Headers = { ContentType = new("audio/pcm") } }
        });
        var driver = new OpenAiProviderDriver(new HttpClient(handler), new FixedProviderDriverCredentialResolver("test-key"));

        var result = await driver.SynthesizeSpeechAsync(new ProviderTextToSpeechRequest(
            CreateProvider(),
            "gpt-4o-mini-tts",
            "hello",
            "cedar",
            "pcm",
            string.Empty));

        using var json = JsonDocument.Parse(handler.RequestBody);

        Assert.Equal("audio/wav", result.ContentType);
        Assert.Equal("pcm", result.ResponseFormat);
        Assert.Equal("pcm", json.RootElement.GetProperty("response_format").GetString());
        Assert.Equal("RIFF", System.Text.Encoding.ASCII.GetString(result.AudioBytes, 0, 4));
        Assert.Equal("WAVE", System.Text.Encoding.ASCII.GetString(result.AudioBytes, 8, 4));
        Assert.Equal(48, result.AudioBytes.Length);
        Assert.Equal(new byte[] { 1, 0, 2, 0 }, result.AudioBytes[44..]);
    }

    [Theory]
    [InlineData("mp3", "text/html", "mp3")]
    [InlineData("wav", "application/json", "wav")]
    [InlineData("wav", "audio/mpeg", "wav")]
    [InlineData("mp3", "audio/mpeg", "wav")]
    [InlineData("wav", "audio/wav", "truncated")]
    [InlineData("opus", "audio/ogg", "json")]
    [InlineData("aac", "audio/aac", "mp3")]
    [InlineData("flac", "application/octet-stream", "html")]
    [InlineData("pcm", "audio/pcm", "odd")]
    [InlineData("pcm", "audio/pcm", "wav")]
    [InlineData("pcm", "application/octet-stream", "json")]
    [InlineData("pcm", "audio/pcm", "html")]
    public async Task Synthesis_rejects_mismatched_types_and_non_audio_even_on_http_success(
        string requested, string declared, string body) {
        var bytes = body switch {
            "html" => "<html>private</html>"u8.ToArray(),
            "json" => "  { \"private\": 1 }"u8.ToArray(),
            "odd" => new byte[] { 1, 2, 3 },
            "truncated" => SpeechAudioSamples.Silence("wav")[..44],
            _ => SpeechAudioSamples.Silence(body)
        };
        var handler = new CapturingHandler(new HttpResponseMessage(HttpStatusCode.OK) {
            Content = new ByteArrayContent(bytes) { Headers = { ContentType = new(declared) } }
        });
        using var client = new HttpClient(handler);
        var driver = new OpenAiProviderDriver(client, new FixedProviderDriverCredentialResolver("test-key"));
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            driver.SynthesizeSpeechAsync(new(CreateProvider(), "gpt-4o-mini-tts", "hello", "cedar", requested, "")));
        Assert.NotNull(handler.Request);
        Assert.DoesNotContain("private", error.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Synthesis_rejects_an_unknown_format_before_http_dispatch() {
        using var response = new HttpResponseMessage(HttpStatusCode.OK);
        var handler = new CapturingHandler(response);
        using var client = new HttpClient(handler);
        var driver = new OpenAiProviderDriver(client, new FixedProviderDriverCredentialResolver("test-key"));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            driver.SynthesizeSpeechAsync(new(CreateProvider(), "gpt-4o-mini-tts", "hello", "cedar", "invalid", "")));
        Assert.Null(handler.Request);
    }

    [Fact]
    public async Task AgentVoiceService_Transcribe_RequiresConfiguredProvider()
    {
        var service = new AgentVoiceService(
            new InMemoryWorkflowSettingsService(new AgentVoiceSettings
            {
                SpeechToText = new AgentSpeechToTextSettings
                {
                    IsEnabled = true,
                    ProviderProfileId = null
                }
            }),
            new EmptyProviderRegistry(),
            new StaticVoiceDriverFactory(new CapturingVoiceDriver([]), new CapturingVoiceDriver([])),
            new AgentVoiceSpeechTextPreprocessor(), new SpeechFirewall());

        var exception = await Assert.ThrowsAsync<AgentVoiceException>(() =>
            service.TranscribeAsync(new AgentVoiceTranscriptionRequest([1], "voice.webm", "audio/webm")));

        Assert.Equal(AgentVoiceFailureKind.ProviderUnavailable, exception.Kind);
        Assert.Contains("provider profile must be selected", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AgentVoiceService_Transcribe_UsesProviderRuntimeSpeechDriver()
    {
        var provider = CreateProvider();
        var handler = new CapturingHandler(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"text":"runtime transcript"}""")
        });
        await using var harness = CreateRuntimeVoiceDriverFactory(new OpenAiProviderDriver(
            new HttpClient(handler),
            new FixedProviderDriverCredentialResolver("test-key")));
        var service = new AgentVoiceService(
            new InMemoryWorkflowSettingsService(new AgentVoiceSettings
            {
                SpeechToText = new AgentSpeechToTextSettings
                {
                    IsEnabled = true,
                    ProviderProfileId = provider.Id,
                    Model = "gpt-4o-mini-transcribe",
                    Language = "en",
                    Prompt = "Expect process manager wording."
                }
            }),
            new InMemoryProviderRegistry([provider]),
            harness,
            new AgentVoiceSpeechTextPreprocessor(), new SpeechFirewall());

        var result = await service.TranscribeAsync(new AgentVoiceTranscriptionRequest(
            [1, 2, 3],
            "voice.webm",
            "audio/webm"));

        Assert.Equal("runtime transcript", result.Text);
        Assert.Equal("gpt-4o-mini-transcribe", result.Model);
        Assert.Equal(HttpMethod.Post, handler.Request!.Method);
        Assert.Equal("https://api.openai.com/v1/audio/transcriptions", handler.Request.RequestUri!.AbsoluteUri);
        Assert.Contains("gpt-4o-mini-transcribe", handler.RequestBody, StringComparison.Ordinal);
        Assert.Contains("en", handler.RequestBody, StringComparison.Ordinal);
        Assert.Contains("Expect process manager wording.", handler.RequestBody, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AgentVoiceService_Synthesize_RejectsImageGenerationProvider()
    {
        var provider = CreateProvider(ProviderProfilePurpose.ImageGeneration);
        await using var harness = CreateRuntimeVoiceDriverFactory(new OpenAiProviderDriver(
            new HttpClient(new CapturingHandler(new HttpResponseMessage(HttpStatusCode.OK))),
            new FixedProviderDriverCredentialResolver("test-key")));
        var service = new AgentVoiceService(
            new InMemoryWorkflowSettingsService(new AgentVoiceSettings
            {
                TextToSpeech = new AgentTextToSpeechSettings
                {
                    IsEnabled = true,
                    ProviderProfileId = provider.Id
                }
            }),
            new InMemoryProviderRegistry([provider]),
            harness,
            new AgentVoiceSpeechTextPreprocessor(), new SpeechFirewall());

        var exception = await Assert.ThrowsAsync<AgentVoiceException>(() =>
            service.SynthesizeSampleAsync("hello"));

        Assert.Equal(AgentVoiceFailureKind.CapabilityUnavailable, exception.Kind);
    }

    [Fact]
    public async Task AgentVoiceService_Synthesize_UsesPreparedSpeechText()
    {
        var provider = CreateProvider();
        var handler = new CapturingHandler(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(SpeechAudioSamples.Silence("opus"))
        });
        await using var harness = CreateRuntimeVoiceDriverFactory(new OpenAiProviderDriver(
            new HttpClient(handler),
            new FixedProviderDriverCredentialResolver("test-key")));
        var service = new AgentVoiceService(
            new InMemoryWorkflowSettingsService(new AgentVoiceSettings
            {
                TextToSpeech = new AgentTextToSpeechSettings
                {
                    IsEnabled = true,
                    ProviderProfileId = provider.Id,
                    Model = "gpt-4o-mini-tts",
                    ResponseFormat = "opus",
                    VoiceId = "cedar"
                }
            }),
            new InMemoryProviderRegistry([provider]),
            harness,
            new AgentVoiceSpeechTextPreprocessor(), new SpeechFirewall());

        var result = await service.SynthesizeAsync(new AgentVoiceSynthesisRequest(
            "Project 5128a19c-2c76-4ea6-9458-349616e2c383 and project bf8ba85a... are active.",
            SuppressIdentifierOmissionNotice: false));
        using var json = JsonDocument.Parse(handler.RequestBody);
        var input = json.RootElement.GetProperty("input").GetString() ?? string.Empty;

        Assert.True(result.IdentifiersOmitted);
        Assert.True(result.IdentifierOmissionNoticeIncluded);
        Assert.Equal(result.SpokenText, input);
        Assert.Contains(AgentVoiceSpeechTextPreprocessor.IdentifierOmissionNotice, input, StringComparison.Ordinal);
        Assert.DoesNotContain("5128a19c-2c76-4ea6-9458-349616e2c383", input, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("bf8ba85a", input, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AgentVoiceService_Synthesize_UnsupportedProviderCapabilityFailsExplicitly()
    {
        var provider = CreateProvider(kind: ProviderKind.Ollama, baseUrl: "http://localhost:11434");
        await using var harness = CreateRuntimeVoiceDriverFactory(new OpenAiProviderDriver(
            new HttpClient(new CapturingHandler(new HttpResponseMessage(HttpStatusCode.OK))),
            new FixedProviderDriverCredentialResolver("test-key")));
        var service = new AgentVoiceService(
            new InMemoryWorkflowSettingsService(new AgentVoiceSettings
            {
                TextToSpeech = new AgentTextToSpeechSettings
                {
                    IsEnabled = true,
                    ProviderProfileId = provider.Id,
                    Model = "gpt-4o-mini-tts",
                    ResponseFormat = "mp3",
                    VoiceId = "cedar"
                }
            }),
            new InMemoryProviderRegistry([provider]),
            harness,
            new AgentVoiceSpeechTextPreprocessor(), new SpeechFirewall());

        var exception = await Assert.ThrowsAsync<AgentVoiceException>(() =>
            service.SynthesizeSampleAsync("hello"));

        Assert.Equal(AgentVoiceFailureKind.CapabilityUnavailable, exception.Kind);
    }

    [Fact]
    public async Task AgentVoiceService_Synthesize_ConcurrentRuntimeRequestsReturnIndependentResults()
    {
        var provider = CreateProvider();
        var driver = new ConcurrentTextToSpeechProviderDriver(expectedConcurrentRequests: 8);
        await using var harness = CreateRuntimeVoiceDriverFactory(driver);
        var service = new AgentVoiceService(
            new InMemoryWorkflowSettingsService(new AgentVoiceSettings
            {
                TextToSpeech = new AgentTextToSpeechSettings
                {
                    IsEnabled = true,
                    ProviderProfileId = provider.Id,
                    Model = "gpt-4o-mini-tts",
                    ResponseFormat = "mp3",
                    VoiceId = "cedar"
                }
            }),
            new InMemoryProviderRegistry([provider]),
            harness,
            new AgentVoiceSpeechTextPreprocessor(), new SpeechFirewall());

        var tasks = Enumerable.Range(0, 8)
            .Select(index => service.SynthesizeAsync(new AgentVoiceSynthesisRequest($"voice request {index}")))
            .ToArray();

        var results = await Task.WhenAll(tasks);

        Assert.Equal(8, results.Select(result => Encoding.UTF8.GetString(result.AudioBytes)).Distinct(StringComparer.Ordinal).Count());
        Assert.True(driver.MaxObservedInFlight > 1);
    }

    [Fact]
    public async Task AgentVoiceService_SynthesizeChunks_UsesPreparedSpeechTextInOrder()
    {
        var provider = CreateProvider();
        var driver = new CapturingVoiceDriver([]);
        var service = new AgentVoiceService(
            new InMemoryWorkflowSettingsService(new AgentVoiceSettings
            {
                TextToSpeech = new AgentTextToSpeechSettings
                {
                    IsEnabled = true,
                    ProviderProfileId = provider.Id,
                    Model = "gpt-4o-mini-tts",
                    ResponseFormat = "mp3",
                    VoiceId = "cedar"
                }
            }),
            new InMemoryProviderRegistry([provider]),
            new StaticVoiceDriverFactory(driver, driver),
            new AgentVoiceSpeechTextPreprocessor(), new SpeechFirewall());
        var text = string.Join(
            ' ',
            Enumerable.Range(1, 10)
                .Select(index => $"Sentence {index} explains why progressive speech playback should not wait for the entire answer before the first audio starts."))
            + " Project 5128a19c-2c76-4ea6-9458-349616e2c383 remains visible in text.";

        var results = new List<AgentVoiceSynthesisResult>();
        await foreach (var result in service.SynthesizeChunksAsync(new AgentVoiceSynthesisRequest(
                           text,
                           SuppressIdentifierOmissionNotice: false)))
        {
            results.Add(result);
        }

        Assert.True(results.Count > 1);
        Assert.Equal(results.Count, driver.SynthesisRequests.Count);
        Assert.All(driver.SynthesisRequests, request => Assert.True(
            request.Text.Length <= AgentVoiceSpeechTextChunker.DefaultMaxChunkCharacters,
            request.Text));
        Assert.All(driver.SynthesisRequests, request =>
            Assert.DoesNotContain("5128a19c-2c76-4ea6-9458-349616e2c383", request.Text, StringComparison.OrdinalIgnoreCase));
        Assert.Equal(driver.SynthesisRequests.Select(request => request.Text), results.Select(result => result.SpokenText));
        Assert.Equal(0, results[0].ChunkIndex);
        Assert.All(results, result => Assert.Equal(results.Count, result.ChunkCount));
        Assert.True(results[0].IdentifierOmissionNoticeIncluded);
        Assert.All(results.Skip(1), result => Assert.False(result.IdentifierOmissionNoticeIncluded));
    }

    [Fact]
    public async Task AgentVoiceService_Transcribe_TranscribesOrderedAudioChunks()
    {
        var provider = CreateProvider();
        var driver = new CapturingVoiceDriver(["first chunk", "second chunk"]);
        var service = new AgentVoiceService(
            new InMemoryWorkflowSettingsService(new AgentVoiceSettings
            {
                SpeechToText = new AgentSpeechToTextSettings
                {
                    IsEnabled = true,
                    ProviderProfileId = provider.Id,
                    Model = "gpt-4o-mini-transcribe"
                }
            }),
            new InMemoryProviderRegistry([provider]),
            new StaticVoiceDriverFactory(driver, driver),
            new AgentVoiceSpeechTextPreprocessor(), new SpeechFirewall());

        var result = await service.TranscribeAsync(new AgentVoiceTranscriptionRequest([], "voice.webm", "audio/webm")
        {
            AudioChunks =
            [
                new AgentVoiceAudioChunk([1, 2, 3], "voice-1.webm", "audio/webm"),
                new AgentVoiceAudioChunk([4, 5, 6], "voice-2.webm", "audio/webm")
            ]
        });

        Assert.Equal($"first chunk{Environment.NewLine}second chunk", result.Text);
        Assert.Equal("gpt-4o-mini-transcribe", result.Model);
        Assert.Equal(2, driver.TranscriptionRequests.Count);
        Assert.Equal(new byte[] { 1, 2, 3 }, driver.TranscriptionRequests[0].AudioBytes);
        Assert.Equal(new byte[] { 4, 5, 6 }, driver.TranscriptionRequests[1].AudioBytes);
        Assert.Equal("voice-1.webm", driver.TranscriptionRequests[0].FileName);
        Assert.Equal("voice-2.webm", driver.TranscriptionRequests[1].FileName);
    }

    [Fact]
    public async Task AgentVoiceService_Transcribe_RejectsEmptyAudioChunk()
    {
        var provider = CreateProvider();
        var driver = new CapturingVoiceDriver(["ignored"]);
        var service = new AgentVoiceService(
            new InMemoryWorkflowSettingsService(new AgentVoiceSettings
            {
                SpeechToText = new AgentSpeechToTextSettings
                {
                    IsEnabled = true,
                    ProviderProfileId = provider.Id
                }
            }),
            new InMemoryProviderRegistry([provider]),
            new StaticVoiceDriverFactory(driver, driver),
            new AgentVoiceSpeechTextPreprocessor(), new SpeechFirewall());

        var exception = await Assert.ThrowsAsync<AgentVoiceException>(() =>
            service.TranscribeAsync(new AgentVoiceTranscriptionRequest([], "voice.webm", "audio/webm")
            {
                AudioChunks = [new AgentVoiceAudioChunk([], "voice-1.webm", "audio/webm")]
            }));

        Assert.Contains("audio chunk 1 is empty", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(driver.TranscriptionRequests);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task VoiceService_disabled_features_fail_before_provider_dispatch(bool transcribe) {
        var (service, driver) = CreateVoiceService(CreateProvider(), enabled: false);
        var exception = await Assert.ThrowsAsync<AgentVoiceException>(() => InvokeVoiceAsync(service, transcribe));

        Assert.Equal(AgentVoiceFailureKind.Disabled, exception.Kind);
        Assert.Empty(driver.TranscriptionRequests);
        Assert.Empty(driver.SynthesisRequests);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task VoiceService_missing_or_disabled_provider_fails_explicitly(bool exists) {
        var (service, driver) = CreateVoiceService(exists ? CreateProvider() with { IsEnabled = false } : null);
        var exception = await Assert.ThrowsAsync<AgentVoiceException>(() => InvokeVoiceAsync(service, transcribe: false));

        Assert.Equal(AgentVoiceFailureKind.ProviderUnavailable, exception.Kind);
        Assert.Empty(driver.SynthesisRequests);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task VoiceService_rejects_shared_provider_audio_before_dispatch(bool transcribe) {
        var provider = CreateProvider() with {
            CredentialBinding = new ProviderCredentialBinding(Guid.NewGuid(), ProviderCredentialPurpose.SourceAccessToken,
                ProviderCredentialConsumerKind.Source, Guid.NewGuid())
        };
        var (service, driver) = CreateVoiceService(provider);
        await Assert.ThrowsAsync<ProviderAudioCapabilityException>(() => InvokeVoiceAsync(service, transcribe));

        Assert.Empty(driver.TranscriptionRequests);
        Assert.Empty(driver.SynthesisRequests);
    }

    [Fact]
    public async Task VoiceService_denied_agent_cannot_override_voice_access() {
        var (service, driver) = CreateVoiceService(CreateProvider());
        var exception = await Assert.ThrowsAsync<AgentVoiceException>(() => service.SynthesizeAsync(
            new AgentVoiceSynthesisRequest("Synthetic speech", new AgentVoiceAccessSettings { CanUseVoiceMode = false }, "marin")));

        Assert.Equal(AgentVoiceFailureKind.AccessDenied, exception.Kind);
        Assert.Empty(driver.SynthesisRequests);
    }

    [Fact]
    public async Task VoiceService_empty_single_transcript_fails_instead_of_returning_success() {
        var (service, driver) = CreateVoiceService(CreateProvider());
        var exception = await Assert.ThrowsAsync<AgentVoiceException>(() => InvokeVoiceAsync(service, transcribe: true));

        Assert.Equal(AgentVoiceFailureKind.ProviderUnavailable, exception.Kind);
        Assert.Single(driver.TranscriptionRequests);
    }

    [Theory]
    [InlineData(0, 12)]
    [InlineData(4, 4)]
    [InlineData(5, 5)]
    public async Task Transcription_pins_twelve_chunks_and_stops_at_a_revoked_permission_or_empty_result(int stop, int attempts) {
        var results = Enumerable.Range(1, 12).Select(i => i == stop ? string.Empty : $" {i:D2} ");
        var (service, driver) = CreateVoiceService(CreateProvider(), results: stop == 4 ? Enumerable.Repeat("word", 12) : results);
        var audio = Enumerable.Range(1, 12).Select(i => new AgentVoiceAudioChunk(
            Enumerable.Repeat((byte)i, 1024).ToArray(), $"chunk-{i}.wav", "audio/wav")).ToArray();
        var request = new AgentVoiceTranscriptionRequest([], string.Empty, string.Empty) {
            AudioChunks = audio,
            RevalidateAsync = _ => stop == 4 && driver.TranscriptionRequests.Count == 4
                ? throw new AgentVoiceException(AgentVoiceFailureKind.AccessDenied, "Access revoked.")
                : ValueTask.CompletedTask
        };
        if (stop == 0) {
            var actual = await service.TranscribeAsync(request);
            Assert.Equal(string.Join(Environment.NewLine, Enumerable.Range(1, 12).Select(i => $"{i:D2}")), actual.Text);
        } else {
            var error = await Assert.ThrowsAsync<AgentVoiceException>(() => service.TranscribeAsync(request));
            Assert.Equal(stop == 4 ? AgentVoiceFailureKind.AccessDenied : AgentVoiceFailureKind.ProviderUnavailable, error.Kind);
        }
        Assert.Equal(Enumerable.Range(1, attempts), driver.TranscriptionRequests.Select(item => (int)item.AudioBytes[0]));
    }

    [Fact]
    public async Task Reading_is_deferred_until_the_voice_profile_is_authorized() {
        var (service, driver) = CreateVoiceService(CreateProvider(), enabled: false);
        var request = new AgentVoiceTranscriptionRequest([], string.Empty, string.Empty) {
            ReadAudioAsync = _ => throw new InvalidOperationException("Unexpected read.")
        };
        var error = await Assert.ThrowsAsync<AgentVoiceException>(() => service.TranscribeAsync(request));
        Assert.Equal(AgentVoiceFailureKind.Disabled, error.Kind);
        Assert.Empty(driver.TranscriptionRequests);
    }

    [Fact]
    public async Task A_changed_transcription_model_stops_the_recording_before_dispatch() {
        var (service, driver) = CreateVoiceService(CreateProvider());
        var request = new AgentVoiceTranscriptionRequest([], string.Empty, string.Empty) {
            ReadAudioAsync = async token => {
                var settings = await service.GetSettingsAsync(token);
                settings.SpeechToText.Model = "changed";
                await service.SaveSettingsAsync(settings, token);
                return [new AgentVoiceAudioChunk([1], "voice.wav", "audio/wav")];
            }
        };
        var error = await Assert.ThrowsAsync<AgentVoiceException>(() => service.TranscribeAsync(request));
        Assert.Equal(AgentVoiceFailureKind.AccessDenied, error.Kind);
        Assert.Empty(driver.TranscriptionRequests);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Speech_stops_at_revocation_without_releasing_late_audio_or_interrupting_another_owner(bool afterSend) {
        var (service, driver) = CreateVoiceService(CreateProvider());
        var text = string.Join(" ", Enumerable.Repeat(new string('a', 399) + ".", 3));
        var played = new List<int>();
        var request = new AgentVoiceSynthesisRequest(text) {
            RevalidateAsync = _ => (afterSend ? driver.SynthesisRequests.Count == 2 : played.Count == 1)
                ? throw new AgentVoiceException(AgentVoiceFailureKind.AccessDenied, "Access revoked.")
                : ValueTask.CompletedTask
        };
        var error = await Assert.ThrowsAsync<AgentVoiceException>(async () => {
            await foreach (var result in service.SynthesizeChunksAsync(request)) {
                played.Add(result.ChunkIndex);
            }
        });
        Assert.Equal(AgentVoiceFailureKind.AccessDenied, error.Kind);
        Assert.Equal([0], played);
        Assert.Equal(afterSend ? 2 : 1, driver.SynthesisRequests.Count);
        played.Clear();
        await foreach (var result in service.SynthesizeChunksAsync(new(text))) {
            played.Add(result.ChunkIndex);
        }
        Assert.Equal([0, 1, 2], played);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_last_voice_authorization_is_checked_at_the_wire(bool transcribe) {
        using var response = new HttpResponseMessage(System.Net.HttpStatusCode.OK);
        var handler = new CapturingHandler(response);
        using var client = new HttpClient(handler);
        var driver = new OpenAiProviderDriver(client, new FixedProviderDriverCredentialResolver("test-key"));
        static ValueTask Reject(CancellationToken _) => throw new UnauthorizedAccessException();
        if (transcribe) {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => driver.TranscribeSpeechAsync(new(CreateProvider(),
                "model", [new("a.wav", "audio/wav", [1])], "", "") { RevalidateAsync = Reject }));
        } else {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => driver.SynthesizeSpeechAsync(new(CreateProvider(),
                "model", "text", "alloy", "mp3", "") { RevalidateAsync = Reject }));
        }
        Assert.Null(handler.Request);
    }

    [Fact]
    public async Task Malformed_browser_recordings_are_rejected_before_permission_or_transcription() {
        var (service, driver) = CreateVoiceService(CreateProvider(), results: ["unexpected"]);
        BrowserVoiceRecording[] recordings = [
            new() { Chunks = null! },
            new() { Chunks = [null!] },
            new() { Base64 = null! },
            new() { Chunks = [new() { Base64 = null! }] }
        ];
        foreach (var recording in recordings) {
            var error = await Assert.ThrowsAsync<AgentVoiceException>(() => recording.TranscribeAsync(service,
                _ => throw new InvalidOperationException("Invalid recording reached verification."), default));
            Assert.Equal(AgentVoiceFailureKind.InvalidInput, error.Kind);
        }
        Assert.Empty(driver.TranscriptionRequests);
    }

    [Fact]
    public async Task Shared_voice_preserves_the_verified_caller_in_each_recording_speech_part_and_policy_check() {
        var firewall = new SpeechFirewall(PromptOutputMode.Observe);
        var (service, driver) = CreateVoiceService(CreateProvider(), results: ["one", "two"], firewall: firewall);
        var recording = new BrowserVoiceRecording { Base64 = "AQID" };
        var text = string.Join(" ", Enumerable.Repeat(new string('a', 399) + ".", 3));
        foreach (var id in new[] { Guid.NewGuid(), Guid.NewGuid() }) {
            var caller = new HistoryCaller(HistoryAuthenticationKind.ManagedCredential, new ManagedCredentialId(id),
                DisplayName: "Shared operator");
            await recording.TranscribeAsync(service, _ => ValueTask.CompletedTask, default, caller);
            Assert.Equal(caller, driver.TranscriptionRequests[^1].Caller);
            driver.SynthesisRequests.Clear();
            await foreach (var part in service.SynthesizeChunksAsync(new(text) { Caller = caller })) {
                Assert.NotEmpty(part.AudioBytes);
            }
            Assert.Equal(3, driver.SynthesisRequests.Count);
            Assert.All(driver.SynthesisRequests, request => Assert.Equal(caller, request.Caller));
            Assert.Equal(new PromptCredential(id), firewall.InputCredential);
            Assert.Equal(new PromptCredential(id), firewall.OutputCredential);
        }
    }

    [Fact]
    public async Task Browser_limits_are_applied_before_decoding_or_contacting_the_driver() {
        var (service, driver) = CreateVoiceService(CreateProvider(), results: ["one", "two"]);
        var recording = new BrowserVoiceRecording {
            Chunks = Enumerable.Range(0, 13).Select(_ => new BrowserVoiceRecordingChunk { Base64 = "AA==" }).ToList()
        };
        static ValueTask Allow(CancellationToken _) => ValueTask.CompletedTask;
        await Assert.ThrowsAsync<AgentVoiceException>(() => recording.TranscribeAsync(service, Allow, default));
        recording.Chunks = [new() { Base64 = "AA==" }, new() { Base64 = "!bad" }];
        await Assert.ThrowsAsync<AgentVoiceException>(() => recording.TranscribeAsync(service, Allow, default));
        Assert.Empty(driver.TranscriptionRequests);
        recording.Chunks[1].Base64 = "AQ==";
        var result = await recording.TranscribeAsync(service, Allow, default);
        Assert.Equal($"one{Environment.NewLine}two", result.Text);
        Assert.Equal(2, driver.TranscriptionRequests.Count);
    }

    [Theory]
    [InlineData("", 0, "", 0, 1, true)]
    [InlineData("", 0, "", 0, 2, false)]
    [InlineData("old", 0, "", 0, 1, false)]
    [InlineData("", 1, "", 0, 1, false)]
    [InlineData("", 0, "", 1, 1, false)]
    [InlineData("old", 0, "edited", 0, 2, false)]
    public void Voice_draft_only_sends_an_unchanged_empty_composer(string original, int initialFiles,
        string current, int files, int version, bool send) {
        var draft = VoiceDraft.Capture(original, initialFiles, 1);
        var result = draft.Append(current, files, version, "spoken");
        Assert.Equal(send, result.Send);
        Assert.Equal(current == "" ? "spoken" : "edited spoken", result.Text);
    }

    [Fact]
    public void Audio_budget_rejects_without_waiting_and_releases_each_reservation_once() {
        var capacity = new AgentVoiceInputCapacity();
        IDisposable Reserve() => capacity.Reserve("owner", AgentVoiceInputCapacity.MaximumAudioBytes, AgentVoiceInputCapacity.MaximumRequestBytes);
        using var first = Reserve();
        using var second = Reserve();
        Assert.Equal(AgentVoiceFailureKind.Capacity, Assert.Throws<AgentVoiceException>(() => Reserve()).Kind);
        first.Dispose();
        first.Dispose();
        using var next = Reserve();
        Assert.Throws<AgentVoiceException>(() => Reserve());
    }

    [Fact]
    public async Task Standalone_host_can_transcribe_but_cannot_send_speech_without_a_policy_authority() {
        var provider = CreateProvider();
        var driver = new CapturingVoiceDriver(["transcribed"]);
        var service = new AgentVoiceService(new InMemoryWorkflowSettingsService(VoiceSettings(provider.Id)),
            new InMemoryProviderRegistry([provider]), new StaticVoiceDriverFactory(driver, driver),
            new AgentVoiceSpeechTextPreprocessor());
        await InvokeVoiceAsync(service, true);
        Assert.Single(driver.TranscriptionRequests);
        var error = await Assert.ThrowsAsync<AgentVoiceException>(() => InvokeVoiceAsync(service, false));
        Assert.Equal(AgentVoiceFailureKind.AccessDenied, error.Kind);
        Assert.Empty(driver.SynthesisRequests);
    }

    [Theory]
    [InlineData(PromptOutputMode.None, 3)]
    [InlineData(PromptOutputMode.Observe, 3)]
    [InlineData(PromptOutputMode.Enforce, 0)]
    public async Task Speech_output_checks_the_complete_spoken_text_before_sending_the_first_part(PromptOutputMode mode, int transfers) {
        var firewall = new SpeechFirewall(mode);
        var (service, driver) = CreateVoiceService(CreateProvider(), firewall: firewall);
        var text = string.Join(" ", Enumerable.Repeat(new string('a', 399) + ".", 3)) + " withheld";
        var played = 0;
        async Task SpeakAsync() {
            await foreach (var part in service.SynthesizeChunksAsync(new(text))) {
                played++;
            }
        }
        if (mode == PromptOutputMode.Enforce) {
            var error = await Assert.ThrowsAsync<AgentVoiceException>(SpeakAsync);
            Assert.Equal(AgentVoiceFailureKind.AccessDenied, error.Kind);
        } else {
            await SpeakAsync();
        }
        Assert.Equal(transfers, driver.SynthesisRequests.Count);
        Assert.Equal(transfers, played);
        Assert.Equal(mode == PromptOutputMode.None ? 0 : 1, firewall.Outputs);
    }

    [Fact]
    public async Task Speech_policy_change_after_the_second_transfer_withholds_its_audio_and_stops_the_third() {
        var firewall = new SpeechFirewall(PromptOutputMode.Enforce);
        var (service, driver) = CreateVoiceService(CreateProvider(), firewall: firewall);
        firewall.Revoked = () => driver.SynthesisRequests.Count == 2;
        var text = string.Join(" ", Enumerable.Repeat(new string('a', 399) + ".", 3));
        var played = 0;
        await Assert.ThrowsAsync<AgentVoiceException>(async () => {
            await foreach (var part in service.SynthesizeChunksAsync(new(text))) {
                played++;
            }
        });
        Assert.Equal(1, played);
        Assert.Equal(2, driver.SynthesisRequests.Count);
        Assert.Equal(1, firewall.Outputs);
    }

    private sealed class SpeechFirewall(PromptOutputMode mode = PromptOutputMode.None) : IPromptFirewall {
        public int Outputs { get; private set; }
        public PromptCredential? InputCredential { get; private set; }
        public PromptCredential? OutputCredential { get; private set; }
        public Func<bool> Revoked { get; set; } = () => false;

        public ValueTask<PromptInspection> InspectAsync(PromptInput input, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException();

        public ValueTask<PromptAuthorization> AuthorizeAsync(PromptChannel channel, Func<PromptInput> createInput,
            CancellationToken cancellationToken = default) {
            Assert.Equal(PromptChannel.SpeechSynthesis, channel);
            if (mode != PromptOutputMode.None) {
                InputCredential = createInput().Credential;
            }
            return ValueTask.FromResult(new PromptAuthorization(PromptInspection.Bypassed) { OutputMode = mode, Revision = 7 });
        }

        public ValueTask<PromptAuthorization> AuthorizeOutputAsync(PromptInput output, PromptOutputKind kind, int revision,
            CancellationToken token = default) {
            Assert.Equal(7, revision);
            Assert.Equal(PromptOutputKind.SpeechText, kind);
            Assert.Equal(PromptChannel.SpeechSynthesis, output.Channel);
            OutputCredential = output.Credential;
            Assert.True(output.Text.Length > 1000);
            Outputs++;
            var risk = output.Text.Contains("withheld", StringComparison.Ordinal);
            return ValueTask.FromResult(new PromptAuthorization(new(!risk || mode != PromptOutputMode.Enforce,
                risk ? PromptVerdict.Risk : PromptVerdict.Clear), _ =>
                    Revoked() ? ValueTask.FromException(new InvalidOperationException()) : ValueTask.CompletedTask));
        }
    }

    private static AgentVoiceSettings VoiceSettings(Guid providerId, bool enabled = true) => new() {
        SpeechToText = new AgentSpeechToTextSettings { IsEnabled = enabled, ProviderProfileId = providerId },
        TextToSpeech = new AgentTextToSpeechSettings { IsEnabled = enabled, ProviderProfileId = providerId }
    };

    private static Task InvokeVoiceAsync(IAgentVoiceService service, bool transcribe) => transcribe
        ? service.TranscribeAsync(new AgentVoiceTranscriptionRequest([1], "voice.webm", "audio/webm"))
        : service.SynthesizeAsync(new AgentVoiceSynthesisRequest("Synthetic speech"));

    private static (AgentVoiceService Service, CapturingVoiceDriver Driver) CreateVoiceService(ProviderProfile? provider,
        bool enabled = true, IEnumerable<string>? results = null, IPromptFirewall? firewall = null) {
        var driver = new CapturingVoiceDriver(results ?? []);
        var settings = VoiceSettings(provider?.Id ?? Guid.NewGuid(), enabled);
        return (new AgentVoiceService(new InMemoryWorkflowSettingsService(settings),
            new InMemoryProviderRegistry(provider is null ? [] : [provider]), new StaticVoiceDriverFactory(driver, driver),
            new AgentVoiceSpeechTextPreprocessor(), firewall ?? new SpeechFirewall()), driver);
    }

    private static ProviderProfile CreateProvider(
        ProviderProfilePurpose purpose = ProviderProfilePurpose.Chat,
        ProviderKind kind = ProviderKind.OpenAi,
        string baseUrl = "https://api.openai.com/v1/models")
    {
        return new ProviderProfile(
            Guid.NewGuid(),
            kind.ToString(),
            kind,
            baseUrl,
            "OPENAI_API_KEY",
            "gpt-5-mini",
            ProviderTransportKind.Responses,
            IsEnabled: true,
            SupportsStreaming: true,
            SupportsTools: true,
            PreferFrameworkManagedChatHistory: false,
            SupportsBackgroundResponses: false,
            ConfigurationJson: "{}",
            Notes: string.Empty,
            HealthStatus: string.Empty,
            LastCheckedAtUtc: null,
            SuggestedModels: [],
            Purpose: purpose);
    }

    private sealed class CapturingHandler(HttpResponseMessage response) : HttpMessageHandler
    {
        public HttpRequestMessage? Request { get; private set; }

        public string RequestBody { get; private set; } = string.Empty;

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Request = request;
            if (request.Content is not null)
            {
                RequestBody = await request.Content.ReadAsStringAsync(cancellationToken);
            }

            return response;
        }
    }

    private static RuntimeVoiceDriverHarness CreateRuntimeVoiceDriverFactory(params IAgentProviderDriver[] drivers)
    {
        var descriptorStore = new ProviderProfileRuntimeDescriptorStore();
        var builder = new AgentProviderDriverRegistryBuilder();
        foreach (var driver in drivers)
        {
            builder.AddDriver(driver);
        }

        var runtimePool = new ProviderRuntimePool(
            descriptorStore,
            new ProviderRuntimeHandleFactory(builder.Build()));
        return new RuntimeVoiceDriverHarness(
            runtimePool,
            new AgentVoiceDriverFactory(new ProviderRuntimeVoiceDriver(descriptorStore, runtimePool)));
    }

    private sealed class FixedProviderDriverCredentialResolver(string apiKey) : IProviderDriverCredentialResolver
    {
        public ProviderDriverCredential Resolve(ProviderProfile provider)
        {
            return ProviderDriverCredential.Resolved(apiKey);
        }
    }

    private sealed class RuntimeVoiceDriverHarness(
        ProviderRuntimePool runtimePool,
        IAgentVoiceDriverFactory innerFactory) : IAgentVoiceDriverFactory, IAsyncDisposable
    {
        public ISpeechToTextVoiceDriver CreateSpeechToTextDriver(AgentVoiceDriverKind driverKind)
        {
            return innerFactory.CreateSpeechToTextDriver(driverKind);
        }

        public ITextToSpeechVoiceDriver CreateTextToSpeechDriver(AgentVoiceDriverKind driverKind)
        {
            return innerFactory.CreateTextToSpeechDriver(driverKind);
        }

        public ValueTask DisposeAsync()
        {
            return runtimePool.DisposeAsync();
        }
    }

    private sealed class StaticVoiceDriverFactory(
        ISpeechToTextVoiceDriver speechToTextDriver,
        ITextToSpeechVoiceDriver textToSpeechDriver) : IAgentVoiceDriverFactory
    {
        public ISpeechToTextVoiceDriver CreateSpeechToTextDriver(AgentVoiceDriverKind driverKind)
        {
            return speechToTextDriver;
        }

        public ITextToSpeechVoiceDriver CreateTextToSpeechDriver(AgentVoiceDriverKind driverKind)
        {
            return textToSpeechDriver;
        }
    }

    private sealed class CapturingVoiceDriver(IEnumerable<string> transcriptResults) : ISpeechToTextVoiceDriver, ITextToSpeechVoiceDriver
    {
        private readonly Queue<string> transcriptQueue = new(transcriptResults);

        public AgentVoiceDriverKind DriverKind => AgentVoiceDriverKind.OpenAi;

        public List<SpeechToTextDriverRequest> TranscriptionRequests { get; } = [];

        public List<TextToSpeechDriverRequest> SynthesisRequests { get; } = [];

        public Task<AgentVoiceTranscriptionResult> TranscribeAsync(
            SpeechToTextDriverRequest request,
            CancellationToken cancellationToken = default)
        {
            TranscriptionRequests.Add(request);
            var transcript = transcriptQueue.Count == 0
                ? string.Empty
                : transcriptQueue.Dequeue();

            return Task.FromResult(new AgentVoiceTranscriptionResult(transcript, request.Settings.Model));
        }

        public Task<AgentVoiceSynthesisResult> SynthesizeAsync(
            TextToSpeechDriverRequest request,
            CancellationToken cancellationToken = default)
        {
            SynthesisRequests.Add(request);
            return Task.FromResult(new AgentVoiceSynthesisResult(
                [(byte)SynthesisRequests.Count],
                "audio/mpeg",
                request.Settings.Model,
                request.VoiceId,
                request.Settings.ResponseFormat));
        }
    }

    private sealed class ConcurrentTextToSpeechProviderDriver(int expectedConcurrentRequests) : IProviderTextToSpeechDriver
    {
        private static readonly IReadOnlySet<AgentProviderCapabilityKind> SupportedCapabilities = new HashSet<AgentProviderCapabilityKind>
        {
            AgentProviderCapabilityKind.TextToSpeech
        };

        private int inFlight;
        private int startedRequests;
        private int maxObservedInFlight;
        private readonly TaskCompletionSource releaseConcurrentRequests = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public ProviderKind ProviderKind => ProviderKind.OpenAi;

        public IReadOnlySet<AgentProviderCapabilityKind> Capabilities => SupportedCapabilities;

        public int MaxObservedInFlight => Volatile.Read(ref maxObservedInFlight);

        public ProviderDispatchLimits GetDispatchLimits(ProviderDispatchQuery query)
        {
            return ProviderDispatchLimits.Unbatched(
                TimeSpan.FromSeconds(30),
                maxInFlightRequests: expectedConcurrentRequests);
        }

        public async Task<ProviderTextToSpeechResult> SynthesizeSpeechAsync(
            ProviderTextToSpeechRequest request,
            CancellationToken cancellationToken = default)
        {
            var current = Interlocked.Increment(ref inFlight);
            TrackMaxObservedInFlight(current);
            try
            {
                if (Interlocked.Increment(ref startedRequests) >= expectedConcurrentRequests)
                {
                    releaseConcurrentRequests.TrySetResult();
                }

                await releaseConcurrentRequests.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
                return new ProviderTextToSpeechResult(
                    request.Model,
                    request.VoiceId,
                    request.ResponseFormat,
                    "audio/mpeg",
                    Encoding.UTF8.GetBytes(request.Text));
            }
            finally
            {
                Interlocked.Decrement(ref inFlight);
            }
        }

        private void TrackMaxObservedInFlight(int current)
        {
            while (true)
            {
                var observed = Volatile.Read(ref maxObservedInFlight);
                if (current <= observed)
                {
                    return;
                }

                if (Interlocked.CompareExchange(ref maxObservedInFlight, current, observed) == observed)
                {
                    return;
                }
            }
        }
    }

    private sealed class InMemoryWorkflowSettingsService(AgentVoiceSettings voiceSettings) : IWorkflowSettingsService
    {
        private WorkflowSettings settings = WorkflowSettings.Default with
        {
            VoiceSettings = voiceSettings
        };

        public Task<WorkflowSettings> GetSettingsAsync(CancellationToken cancellationToken = default)
        {
            return Task.FromResult(settings);
        }

        public Task<WorkflowSettings> SaveSettingsAsync(
            WorkflowSettings settings,
            CancellationToken cancellationToken = default)
        {
            this.settings = settings;
            return Task.FromResult(settings);
        }
    }

    private sealed class EmptyProviderRegistry : InMemoryProviderRegistry
    {
        public EmptyProviderRegistry()
            : base([])
        {
        }
    }

    private class InMemoryProviderRegistry(
        IReadOnlyList<ProviderProfile> providers) :
        IProviderProfileRegistry,
        IProviderRuntimeProfileSource
    {
        public Task<IReadOnlyList<ProviderProfile>> ListProvidersAsync(CancellationToken cancellationToken = default)
        {
            return Task.FromResult(providers);
        }

        public Task<ProviderProfile?> GetProviderAsync(Guid providerId, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(providers.FirstOrDefault(provider => provider.Id == providerId));
        }

        public Task<ProviderProfileEditorModel> GetProviderEditorAsync(Guid? providerId = null, CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException();
        }

        public Task<Guid> SaveProviderAsync(ProviderProfileEditorModel model, CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException();
        }

        public Task DeleteProviderAsync(Guid providerId, CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException();
        }

        public Task<ProviderProfile> UpdateProviderAsync(
            Guid providerId,
            Func<ProviderProfile, ProviderProfile> update,
            CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException();
        }
    }
}
