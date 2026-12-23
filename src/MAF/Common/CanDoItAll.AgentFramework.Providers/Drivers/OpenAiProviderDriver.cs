using System.Buffers.Binary;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using CanDoItAll.AgentFramework.Models;

namespace CanDoItAll.AgentFramework.Providers;

public sealed class OpenAiProviderDriver(
    HttpClient httpClient,
    IProviderDriverCredentialResolver credentialResolver,
    IProviderHttpClientSelector? httpClientSelector = null,
    IProviderInferenceRelayTransport? inferenceRelayTransport = null,
    HttpClient? decisionClient = null) :
    IProviderDecisionDriver,
    IProviderRemoteBatchDriver,
    IProviderHealthDriver,
    IProviderModelCatalogDriver,
    IProviderChatCompletionDriver,
    IProviderStreamingChatCompletionDriver,
    IProviderInferenceRelayDriver,
    IProviderImageGenerationDriver,
    IProviderSpeechToTextDriver,
    IProviderTextToSpeechDriver
{
    private const long MaxAudioBytes = 25L * 1024L * 1024L;
    private static readonly IReadOnlySet<AgentProviderCapabilityKind> SupportedCapabilities = new HashSet<AgentProviderCapabilityKind>
    {
        AgentProviderCapabilityKind.Health,
        AgentProviderCapabilityKind.Decision,
        AgentProviderCapabilityKind.RemoteBatch,
        AgentProviderCapabilityKind.ModelCatalog,
        AgentProviderCapabilityKind.ChatCompletion,
        AgentProviderCapabilityKind.ImageGeneration,
        AgentProviderCapabilityKind.SpeechToText,
        AgentProviderCapabilityKind.TextToSpeech
    };

    public ProviderKind ProviderKind => ProviderKind.OpenAi;
    public bool RevalidatesBeforeSend => true;

    public Task<ProviderRemoteBatchReply> ExecuteBatchAsync(ProviderRemoteBatchRequest request, CancellationToken token) =>
        OpenAiBatchTransport.ExecuteAsync(decisionClient ?? httpClient, credentialResolver, request, token);

    public Task<ProviderDecisionResult> DecideAsync(ProviderDecisionRequest request, CancellationToken cancellationToken = default) {
        request.SharedLease?.Preparing();
        return DecisionTransport.SendAsync(decisionClient ?? ResolveHttpClient(request.Provider), request, DecisionProtocol.OpenAI,
            BuildEndpoint(request.Provider, "decisions"), cancellationToken, () => ResolveCredential(request.Provider));
    }

    public IReadOnlySet<AgentProviderCapabilityKind> Capabilities => SupportedCapabilities;

    public ProviderDispatchLimits GetDispatchLimits(ProviderDispatchQuery query)
    {
        return ProviderDispatchLimits.Unbatched(ResolveTimeout(query.Provider));
    }

    private HttpClient ResolveHttpClient(ProviderProfile provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        return httpClientSelector?.TryGetClient(provider, out var selected) == true
            ? selected
            : httpClient;
    }

    private static async Task EnsureSuccessAsync(
        HttpResponseMessage response,
        string operation,
        ProviderProfile provider,
        CancellationToken cancellationToken)
    {
        var includeRemoteError = provider.CredentialBinding?.Purpose !=
            ProviderCredentialPurpose.SourceAccessToken;
        if (!includeRemoteError &&
            response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable &&
            await IsPromptRejectionAsync(response.Content, cancellationToken).ConfigureAwait(false)) {
            throw new ProviderFailureBoundaryException(provider.Id, ProviderFailureOperation.RuntimeRequest,
                diagnosticFailureType: null, diagnosticStatusCode: (int)response.StatusCode) { IsPromptRejection = true };
        }
        await ProviderDriverProtocol.EnsureSuccessAsync(
            response,
            operation,
            cancellationToken,
            includeRemoteError).ConfigureAwait(false);
    }

    private static async ValueTask<bool> IsPromptRejectionAsync(HttpContent content, CancellationToken token) {
        const int maximumBytes = 2048;
        if (!string.Equals(content.Headers.ContentType?.MediaType, "application/json", StringComparison.OrdinalIgnoreCase) ||
            content.Headers.ContentLength is <= 0 or > maximumBytes) {
            return false;
        }
        var buffer = new byte[maximumBytes + 1];
        await using var stream = await content.ReadAsStreamAsync(token).ConfigureAwait(false);
        var count = await stream.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, cancellationToken: token).ConfigureAwait(false);
        if (count > maximumBytes) {
            return false;
        }
        try {
            using var document = JsonDocument.Parse(buffer.AsMemory(0, count), new JsonDocumentOptions { AllowDuplicateProperties = false, MaxDepth = 8 });
            return document.RootElement.ValueKind == JsonValueKind.Object &&
                document.RootElement.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.Object &&
                error.TryGetProperty("code", out var code) && code.ValueKind == JsonValueKind.String &&
                code.ValueEquals(ProviderFailureDisclosurePolicy.SharedPromptRejectionCode);
        } catch (JsonException) {
            return false;
        }
    }

    public async Task<ProviderHealthResult> TestHealthAsync(
        ProviderProfile provider,
        CancellationToken cancellationToken = default)
    {
        try
        {
            if (provider.Purpose == ProviderProfilePurpose.ImageGeneration)
            {
                return await TestImageGenerationHealthAsync(provider, cancellationToken).ConfigureAwait(false);
            }

            var models = await ListModelsAsync(
                new ProviderModelCatalogRequest(provider, AgentProviderCapabilityKind.ChatCompletion),
                cancellationToken).ConfigureAwait(false);
            var suggestedModels = models.Select(model => model.Model).ToList();
            var model = ResolveHealthModel(provider, suggestedModels, ManagedSeedProviderFallbacks.OpenAiDefaultModel);
            if (!DecisionModelPolicy.SupportsChat(provider, model)) {
                return new ProviderHealthResult(suggestedModels.Contains(model, StringComparer.Ordinal),
                    "Only the OpenAI catalog was checked. Use the dedicated probe for this decision-only model.", suggestedModels);
            }
            var result = await CompleteChatAsync(
                CreateHealthChatRequest(provider, model),
                cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(result.ResponseText))
            {
                return new ProviderHealthResult(false, "OpenAI health check returned an empty chat response.", suggestedModels);
            }

            return new ProviderHealthResult(
                true,
                $"OpenAI model catalog returned {models.Count} model(s) and completed a chat probe with model '{model}'.",
                suggestedModels);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            var detailedMessage =
                $"OpenAI health check failed: {exception.Message}";
            return new ProviderHealthResult(
                false,
                ProviderFailureDisclosurePolicy.SelectMessage(
                    provider,
                    ProviderFailureOperation.HealthCheck,
                    detailedMessage),
                provider.SuggestedModels);
        }
    }

    private async Task<ProviderHealthResult> TestImageGenerationHealthAsync(
        ProviderProfile provider,
        CancellationToken cancellationToken)
    {
        var models = await ListModelsAsync(
            new ProviderModelCatalogRequest(provider, AgentProviderCapabilityKind.ImageGeneration),
            cancellationToken).ConfigureAwait(false);
        var suggestedModels = models.Select(model => model.Model).ToList();
        var configuredModel = provider.DefaultModel?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(configuredModel))
        {
            return new ProviderHealthResult(
                false,
                "OpenAI image-generation health check requires a configured default model.",
                suggestedModels);
        }

        if (!suggestedModels.Contains(configuredModel, StringComparer.OrdinalIgnoreCase))
        {
            return new ProviderHealthResult(
                false,
                $"OpenAI model catalog did not return the configured image-generation model '{configuredModel}'.",
                suggestedModels);
        }

        return new ProviderHealthResult(
            true,
            $"OpenAI model catalog returned {models.Count} model(s) and includes the configured image-generation model '{configuredModel}'.",
            suggestedModels);
    }

    public async Task<IReadOnlyList<ProviderModelDescriptor>> ListModelsAsync(
        ProviderModelCatalogRequest request,
        CancellationToken cancellationToken = default)
    {
        var credential = ResolveCredential(request.Provider);
        using var httpRequest = new HttpRequestMessage(HttpMethod.Get, BuildEndpoint(request.Provider, "models"));
        httpRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", credential.ApiKey);
        using var response = await ResolveHttpClient(request.Provider)
            .SendAsync(httpRequest, cancellationToken)
            .ConfigureAwait(false);
        await EnsureSuccessAsync(
            response,
            "OpenAI model catalog",
            request.Provider,
            cancellationToken).ConfigureAwait(false);
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
        var selectionConstraint = request.Provider.ModelSelectionConstraint;
        var modelComparer = selectionConstraint is null
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal;
        var managedChat = request.Provider.Purpose == ProviderProfilePurpose.Chat && ManagedSeedProviderFallbacks.IsManagedSeedOpenAiProvider(request.Provider);
        var models = document.RootElement.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array
            ? data.EnumerateArray()
                .Select(item => ProviderDriverJson.ReadString(item, "id"))
                .Where(model => !string.IsNullOrWhiteSpace(model))
                .Where(model => !managedChat || !OpenAiModelSuggestions.IsRetiredChatModel(model))
                .Where(model => selectionConstraint is null ||
                    selectionConstraint.Allows(model))
                .Distinct(modelComparer)
                .Select(model => new ProviderModelDescriptor(
                    model,
                    model,
                    request.Capability,
                    ProviderDispatchLimits.Unbatched(ResolveTimeout(request.Provider))))
                .ToList()
            : [];
        return models;
    }

    public async Task<ProviderChatCompletionResult> CompleteChatAsync(
        ProviderChatCompletionRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        request.SharedLease?.Preparing();
        ProviderModelSelectionPolicy.EnsureAllowed(
            request.Provider,
            request.Model);
        if (request.MaxOutputTokens is { } limit && (!RemoteBatchPolicy.Supports(request.Provider, request.Model) ||
            limit is < RemoteBatchPolicy.MinimumOutputTokens or > RemoteBatchPolicy.MaximumOutputTokens || request.Attachments is { Count: > 0 })) {
            throw new InvalidOperationException("The provider cannot enforce the specified text operation.");
        }
        if (request.Provider.Transport == ProviderTransportKind.Responses)
        {
            return await CompleteResponseAsync(request, cancellationToken).ConfigureAwait(false);
        }

        var credential = ResolveCredential(request.Provider);
        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, BuildEndpoint(request.Provider, "chat/completions"));
        httpRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", credential.ApiKey);
        var payload = new Dictionary<string, object?>
        {
            ["model"] = request.Model,
            ["messages"] = ProviderDriverProtocol.BuildOpenAiChatMessages(request),
            ["stream"] = false
        };
        ProviderDriverProtocol.AddOpenAiChatCompletionModelParameters(payload, request);
        ProviderDriverProtocol.AddTemperature(payload, request.Temperature);
        ProviderDriverProtocol.AddOpenAiChatCompletionResponseFormat(payload, request);
        httpRequest.Content = JsonContent.Create(
            payload,
            options: ProviderDriverJson.Options);

        using var response = await request.SendChatAsync(ResolveChatClient(request), httpRequest,
            HttpCompletionOption.ResponseContentRead, cancellationToken).ConfigureAwait(false);
        await EnsureSuccessAsync(
            response,
            "OpenAI chat completion",
            request.Provider,
            cancellationToken).ConfigureAwait(false);
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (request.RequireCompleteResponse) {
            DecisionTransport.EnsureComplete(document.RootElement, false);
        }
        EnsureBoundedResponseModel(request, document.RootElement);
        var choice = document.RootElement.GetProperty("choices")[0].GetProperty("message");
        var usage = document.RootElement.TryGetProperty("usage", out var usageElement)
            ? usageElement
            : default;
        return new ProviderChatCompletionResult(
            request.Model,
            ProviderDriverJson.ReadString(choice, "content"),
            usage.ValueKind == JsonValueKind.Object ? ProviderDriverJson.ReadInt(usage, "prompt_tokens") : 0,
            usage.ValueKind == JsonValueKind.Object ? ProviderDriverJson.ReadInt(usage, "completion_tokens") : 0)
        {
            ObservedUsage = ProviderObservedUsage.ChatCompletions(usage),
            RemoteRequest = ProviderResponseCorrelation.Read(request.Provider, response),
            CachedInputTokens = ProviderDriverProtocol.ReadChatCompletionsCachedTokens(usage)
        };
    }

    public Task<ProviderInferenceRelayTransportResponse> RelayAsync(
        ProviderInferenceRelayRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ProviderModelSelectionPolicy.EnsureAllowed(request.Provider, request.Model);
        var transport = inferenceRelayTransport ??
            throw new InvalidOperationException("The provider inference relay transport is unavailable.");
        var relativePath = request.Operation switch
        {
            ProviderInferenceRelayOperation.ChatCompletions => "chat/completions",
            ProviderInferenceRelayOperation.Responses => "responses",
            ProviderInferenceRelayOperation.ImageGenerations => "images/generations",
            _ => throw new ArgumentOutOfRangeException(nameof(request))
        };
        var httpRequest = new HttpRequestMessage(
            HttpMethod.Post,
            BuildInferenceRelayEndpoint(request.Provider, relativePath))
        {
            Content = new ReadOnlyMemoryContent(request.PayloadUtf8)
        };
        httpRequest.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json")
        {
            CharSet = "utf-8"
        };
        httpRequest.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(
            request.Stream ? "text/event-stream" : "application/json"));
        if (request.Credential is not null)
        {
            request.Credential.UseValue(value =>
            {
                httpRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", value);
                return true;
            });
        }

        return SendInferenceRelayAsync(transport, httpRequest, cancellationToken);
    }

    private static async Task<ProviderInferenceRelayTransportResponse> SendInferenceRelayAsync(
        IProviderInferenceRelayTransport transport,
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        using (request)
        {
            return await transport.SendAsync(request, cancellationToken).ConfigureAwait(false);
        }
    }

    public ProviderChatStreamingMode ResolveStreamingMode(ProviderChatCompletionRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return request.Provider.Transport is ProviderTransportKind.ChatCompletions or ProviderTransportKind.Responses
            ? ProviderChatStreamingMode.Incremental
            : ProviderChatStreamingMode.Unsupported;
    }

    public async IAsyncEnumerable<ProviderChatStreamingUpdate> StreamChatAsync(
        ProviderChatCompletionRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        request.SharedLease?.Preparing();
        ProviderModelSelectionPolicy.EnsureAllowed(
            request.Provider,
            request.Model);
        var updates = request.Provider.Transport switch
        {
            ProviderTransportKind.ChatCompletions => StreamChatCompletionsAsync(request, cancellationToken),
            ProviderTransportKind.Responses => StreamResponseAsync(request, cancellationToken),
            _ => throw new InvalidOperationException(
                $"Unsupported transport '{request.Provider.Transport}' for provider '{request.Provider.Name}'.")
        };
        await foreach (var update in updates.WithCancellation(cancellationToken).ConfigureAwait(false))
        {
            yield return update;
        }
    }

    private async IAsyncEnumerable<ProviderChatStreamingUpdate> StreamChatCompletionsAsync(
        ProviderChatCompletionRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var credential = ResolveCredential(request.Provider);
        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, BuildEndpoint(request.Provider, "chat/completions"));
        httpRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", credential.ApiKey);
        var payload = new Dictionary<string, object?>
        {
            ["model"] = request.Model,
            ["messages"] = ProviderDriverProtocol.BuildOpenAiChatMessages(request),
            ["stream"] = true,
            ["stream_options"] = new Dictionary<string, object> { ["include_usage"] = true }
        };
        ProviderDriverProtocol.AddOpenAiChatCompletionModelParameters(payload, request);
        ProviderDriverProtocol.AddTemperature(payload, request.Temperature);
        ProviderDriverProtocol.AddOpenAiChatCompletionResponseFormat(payload, request);
        httpRequest.Content = JsonContent.Create(payload, options: ProviderDriverJson.Options);
        using var response = await request.SendChatAsync(ResolveHttpClient(request.Provider), httpRequest,
            HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        await EnsureSuccessAsync(
            response,
            "OpenAI chat completion",
            request.Provider,
            cancellationToken).ConfigureAwait(false);
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        if (ProviderResponseCorrelation.Read(request.Provider, response) is { } correlation) {
            yield return new ProviderChatCorrelationObserved(correlation);
        }
        await foreach (var update in ProviderStreamingProtocol.ReadOpenAiChatCompletionsAsync(
            stream,
            request.Model,
            request.RequireCompleteResponse,
            cancellationToken).ConfigureAwait(false))
        {
            yield return update;
        }
    }

    private async IAsyncEnumerable<ProviderChatStreamingUpdate> StreamResponseAsync(
        ProviderChatCompletionRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var credential = ResolveCredential(request.Provider);
        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, BuildEndpoint(request.Provider, "responses"));
        httpRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", credential.ApiKey);
        var payload = new Dictionary<string, object?>
        {
            ["model"] = request.Model,
            ["input"] = ProviderDriverProtocol.BuildOpenAiResponsesInput(request),
            ["stream"] = true,
            ["store"] = false
        };
        ProviderDriverProtocol.AddOpenAiResponsesModelParameters(payload, request);
        ProviderDriverProtocol.AddTemperature(payload, request.Temperature);
        ProviderDriverProtocol.AddOpenAiResponsesResponseFormat(payload, request);
        httpRequest.Content = JsonContent.Create(payload, options: ProviderDriverJson.Options);
        using var response = await request.SendChatAsync(ResolveHttpClient(request.Provider), httpRequest,
            HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        await EnsureSuccessAsync(
            response,
            "OpenAI response",
            request.Provider,
            cancellationToken).ConfigureAwait(false);
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        if (ProviderResponseCorrelation.Read(request.Provider, response) is { } correlation) {
            yield return new ProviderChatCorrelationObserved(correlation);
        }
        await foreach (var update in ProviderStreamingProtocol.ReadOpenAiResponsesAsync(
            stream,
            request.Model,
            request.RequireCompleteResponse,
            cancellationToken).ConfigureAwait(false))
        {
            yield return update;
        }
    }

    private async Task<ProviderChatCompletionResult> CompleteResponseAsync(
        ProviderChatCompletionRequest request,
        CancellationToken cancellationToken)
    {
        var credential = ResolveCredential(request.Provider);
        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, BuildEndpoint(request.Provider, "responses"));
        httpRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", credential.ApiKey);
        var payload = new Dictionary<string, object?>
        {
            ["model"] = request.Model,
            ["input"] = ProviderDriverProtocol.BuildOpenAiResponsesInput(request),
            ["stream"] = false,
            ["store"] = false
        };
        ProviderDriverProtocol.AddOpenAiResponsesModelParameters(payload, request);
        ProviderDriverProtocol.AddTemperature(payload, request.Temperature);
        ProviderDriverProtocol.AddOpenAiResponsesResponseFormat(payload, request);
        httpRequest.Content = JsonContent.Create(payload, options: ProviderDriverJson.Options);

        using var response = await request.SendChatAsync(ResolveChatClient(request), httpRequest,
            HttpCompletionOption.ResponseContentRead, cancellationToken).ConfigureAwait(false);
        await EnsureSuccessAsync(
            response,
            "OpenAI response",
            request.Provider,
            cancellationToken).ConfigureAwait(false);
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (request.RequireCompleteResponse) {
            DecisionTransport.EnsureComplete(document.RootElement, true);
        }
        EnsureBoundedResponseModel(request, document.RootElement);
        return ProviderDriverProtocol.ReadOpenAiResponsesResult(request.Model, document.RootElement) with {
            RemoteRequest = ProviderResponseCorrelation.Read(request.Provider, response)
        };
    }

    public async Task<ProviderImageGenerationResult> GenerateImageAsync(
        ProviderImageGenerationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ProviderModelSelectionPolicy.EnsureAllowed(
            request.Provider,
            request.Model);
        EnsureImageProviderPurpose(request.Provider);
        if (!request.Provider.IsSourceManaged && request.Quality is "xhigh" or "max" &&
            !OpenAiModelIds.SupportsExtendedImageQuality(request.Model)) {
            throw new InvalidOperationException($"Image quality '{request.Quality}' requires a Sunburst or Flare model in the GPT Image 2.5 or 2.6 family.");
        }
        var credential = ResolveCredential(request.Provider);
        using var httpRequest = request.Sources.Count == 0
            ? CreateImageGenerationRequest(request, credential)
            : CreateImageEditRequest(request, credential);
        using var response = await ResolveHttpClient(request.Provider)
            .SendAsync(httpRequest, cancellationToken)
            .ConfigureAwait(false);
        if (!response.IsSuccessStatusCode) {
            throw await ProviderImageRequestException.FromResponseAsync(response, cancellationToken).ConfigureAwait(false);
        }
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
        var images = document.RootElement.GetProperty("data")
            .EnumerateArray()
            .Select(item => ReadImage(item, request.Format))
            .ToList();
        if (images.Count == 0)
        {
            throw new InvalidOperationException("OpenAI image generation completed without image data.");
        }

        return new ProviderImageGenerationResult(request.Model, request.Format, images) {
            Usage = ProviderObservedUsage.Images(document.RootElement)
        };
    }

    public async Task<ProviderSpeechToTextResult> TranscribeSpeechAsync(
        ProviderSpeechToTextRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        EnsureVoiceProviderPurpose(request.Provider, "speech-to-text");
        ProviderAudioCapabilityPolicy.EnsureAvailable(
            request.Provider,
            AgentProviderOperationKind.TranscribeSpeech);
        if (request.Audio.Count != 1) {
            throw new InvalidOperationException("A transcription attempt requires exactly one audio item.");
        }

        var firstAudio = request.Audio[0];
        if (firstAudio.Bytes.Length == 0)
        {
            throw new InvalidOperationException("OpenAI transcription audio is empty.");
        }

        if (firstAudio.Bytes.Length > MaxAudioBytes)
        {
            throw new InvalidOperationException("OpenAI transcription audio exceeds the 25 MB API limit.");
        }

        var credential = ResolveCredential(request.Provider);
        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, BuildEndpoint(request.Provider, "audio/transcriptions"));
        httpRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", credential.ApiKey);
        using var form = new MultipartFormDataContent();
        AddFormString(form, "model", request.Model);
        AddFormString(form, "response_format", "json");
        if (!string.IsNullOrWhiteSpace(request.Language))
        {
            var field = AgentVoiceDefaults.UsesLanguageList(request.Model) ? "languages[]" : "language";
            AddFormString(form, field, request.Language);
        }

        if (!string.IsNullOrWhiteSpace(request.Prompt))
        {
            AddFormString(form, "prompt", request.Prompt);
        }

        var content = new ByteArrayContent(firstAudio.Bytes);
        content.Headers.ContentType = MediaTypeHeaderValue.Parse(firstAudio.ContentType);
        form.Add(content, "file", firstAudio.FileName);
        httpRequest.Content = form;

        if (request.RevalidateAsync is not null) {
            await request.RevalidateAsync(cancellationToken).ConfigureAwait(false);
        }
        cancellationToken.ThrowIfCancellationRequested();
        using var response = await ResolveHttpClient(request.Provider)
            .SendAsync(httpRequest, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        await response.Content.LoadIntoBufferAsync(4 * 1024 * 1024, cancellationToken).ConfigureAwait(false);
        await EnsureSuccessAsync(
            response,
            "OpenAI speech transcription",
            request.Provider,
            cancellationToken).ConfigureAwait(false);
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
        return new ProviderSpeechToTextResult(request.Model, ProviderDriverJson.ReadString(document.RootElement, "text"));
    }

    public async Task<ProviderTextToSpeechResult> SynthesizeSpeechAsync(
        ProviderTextToSpeechRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        EnsureVoiceProviderPurpose(request.Provider, "text-to-speech");
        ProviderAudioCapabilityPolicy.EnsureAvailable(
            request.Provider,
            AgentProviderOperationKind.SynthesizeSpeech);
        if (string.IsNullOrWhiteSpace(request.Text))
        {
            throw new InvalidOperationException("OpenAI text-to-speech input text is required.");
        }

        var credential = ResolveCredential(request.Provider);
        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, BuildEndpoint(request.Provider, "audio/speech"));
        httpRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", credential.ApiKey);
        var body = new Dictionary<string, object>
        {
            ["model"] = request.Model,
            ["input"] = request.Text,
            ["voice"] = request.VoiceId,
            ["response_format"] = request.ResponseFormat
        };
        if (!string.IsNullOrWhiteSpace(request.Instructions))
        {
            body["instructions"] = request.Instructions.Trim();
        }

        httpRequest.Content = JsonContent.Create(body, options: ProviderDriverJson.Options);
        if (request.RevalidateAsync is not null) {
            await request.RevalidateAsync(cancellationToken).ConfigureAwait(false);
        }
        cancellationToken.ThrowIfCancellationRequested();
        using var response = await ResolveHttpClient(request.Provider)
            .SendAsync(httpRequest, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        await response.Content.LoadIntoBufferAsync(MaxAudioBytes, cancellationToken).ConfigureAwait(false);
        await EnsureSuccessAsync(
            response,
            "OpenAI speech synthesis",
            request.Provider,
            cancellationToken).ConfigureAwait(false);
        var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
        if (bytes.Length == 0)
        {
            throw new InvalidOperationException("OpenAI text-to-speech returned an empty audio payload.");
        }

        var responseFormat = NormalizeResponseFormat(request.ResponseFormat);
        var contentType = ResolveSpeechContentType(responseFormat, response.Content.Headers.ContentType?.MediaType);
        var playbackBytes = string.Equals(responseFormat, "pcm", StringComparison.OrdinalIgnoreCase)
            ? WrapPcmAsWav(bytes)
            : bytes;
        return new ProviderTextToSpeechResult(request.Model, request.VoiceId, responseFormat, contentType, playbackBytes);
    }

    private static HttpRequestMessage CreateImageGenerationRequest(
        ProviderImageGenerationRequest request,
        ProviderDriverCredential credential)
    {
        var httpRequest = new HttpRequestMessage(HttpMethod.Post, BuildEndpoint(request.Provider, "images/generations"));
        httpRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", credential.ApiKey);
        var payload = new Dictionary<string, object>
        {
            ["model"] = request.Model,
            ["prompt"] = request.Prompt,
            ["n"] = 1,
            ["size"] = request.Size,
            ["quality"] = request.Quality,
            ["output_format"] = FormatToApiValue(request.Format)
        };
        if (request.OutputCompression is int outputCompression)
        {
            payload["output_compression"] = outputCompression;
        }

        httpRequest.Content = JsonContent.Create(
            payload,
            options: ProviderDriverJson.Options);
        return httpRequest;
    }

    private static HttpRequestMessage CreateImageEditRequest(
        ProviderImageGenerationRequest request,
        ProviderDriverCredential credential)
    {
        var httpRequest = new HttpRequestMessage(HttpMethod.Post, BuildEndpoint(request.Provider, "images/edits"));
        httpRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", credential.ApiKey);
        var form = new MultipartFormDataContent();
        AddFormString(form, "model", request.Model);
        AddFormString(form, "prompt", request.Prompt);
        AddFormString(form, "n", "1");
        AddFormString(form, "size", request.Size);
        AddFormString(form, "quality", request.Quality);
        AddFormString(form, "output_format", FormatToApiValue(request.Format));
        if (request.OutputCompression is int outputCompression)
        {
            AddFormString(form, "output_compression", outputCompression.ToString(CultureInfo.InvariantCulture));
        }
        foreach (var source in request.Sources)
        {
            var content = new ByteArrayContent(source.Bytes);
            content.Headers.ContentType = MediaTypeHeaderValue.Parse(source.ContentType);
            form.Add(content, "image[]", source.Name);
        }

        httpRequest.Content = form;
        return httpRequest;
    }

    private static ProviderGeneratedImage ReadImage(JsonElement item, ProviderGeneratedImageFormat format)
    {
        var base64 = ProviderDriverJson.ReadString(item, "b64_json");
        if (string.IsNullOrWhiteSpace(base64))
        {
            throw new InvalidOperationException("OpenAI image response did not contain base64 image data.");
        }

        try
        {
            return new ProviderGeneratedImage(
                FormatToContentType(format),
                Convert.FromBase64String(base64),
                ProviderDriverJson.ReadString(item, "revised_prompt"));
        }
        catch (FormatException exception)
        {
            throw new InvalidOperationException("OpenAI image generation returned invalid base64 image data.", exception);
        }
    }

    private HttpClient ResolveChatClient(ProviderChatCompletionRequest request) =>
        request.MaxOutputTokens is not null ? decisionClient ?? httpClient : ResolveHttpClient(request.Provider);

    private static void EnsureBoundedResponseModel(ProviderChatCompletionRequest request, JsonElement response) {
        if (request.MaxOutputTokens is not null && !RemoteBatchPolicy.MatchesResponseModel(
            request.Model, ProviderDriverJson.ReadString(response, "model"))) {
            throw new InvalidOperationException("The response model does not match the bounded call.");
        }
    }

    private ProviderDriverCredential ResolveCredential(ProviderProfile provider)
    {
        var credential = credentialResolver.Resolve(provider);
        if (!credential.IsResolved)
        {
            throw new InvalidOperationException(credential.FailureMessage);
        }

        return credential;
    }

    private static ProviderChatCompletionRequest CreateHealthChatRequest(
        ProviderProfile provider,
        string model)
    {
        return new ProviderChatCompletionRequest(
            provider,
            model,
            "Reply with a short confirmation.",
            [],
            "Reply with the single word OK.");
    }

    private static string ResolveHealthModel(
        ProviderProfile provider,
        IReadOnlyList<string> suggestedModels,
        string fallbackModel)
    {
        if (!string.IsNullOrWhiteSpace(provider.DefaultModel))
        {
            return provider.DefaultModel.Trim();
        }

        return suggestedModels.FirstOrDefault(model => !string.IsNullOrWhiteSpace(model))?.Trim()
            ?? fallbackModel;
    }

    private static string BuildEndpoint(ProviderProfile provider, string relativePath)
    {
        var baseUrl = string.IsNullOrWhiteSpace(provider.BaseUrl)
            ? "https://api.openai.com/v1"
            : provider.BaseUrl.Trim().TrimEnd('/');
        const string ModelsSuffix = "/models";
        if (baseUrl.EndsWith(ModelsSuffix, StringComparison.OrdinalIgnoreCase))
        {
            baseUrl = baseUrl[..^ModelsSuffix.Length];
        }

        return baseUrl.EndsWith("/v1", StringComparison.OrdinalIgnoreCase)
            ? $"{baseUrl}/{relativePath.TrimStart('/')}"
            : $"{baseUrl}/v1/{relativePath.TrimStart('/')}";
    }

    private static string BuildInferenceRelayEndpoint(
        ProviderProfile provider,
        string relativePath)
    {
        var baseUrl = provider.BaseUrl.Trim().TrimEnd('/');
        const string ModelsSuffix = "/models";
        if (baseUrl.EndsWith(ModelsSuffix, StringComparison.OrdinalIgnoreCase))
        {
            baseUrl = baseUrl[..^ModelsSuffix.Length];
        }

        return $"{baseUrl}/{relativePath.TrimStart('/')}";
    }

    private static TimeSpan ResolveTimeout(ProviderProfile provider)
    {
        if (string.IsNullOrWhiteSpace(provider.ConfigurationJson))
        {
            return TimeSpan.FromMinutes(2);
        }

        try
        {
            using var document = JsonDocument.Parse(provider.ConfigurationJson);
            return document.RootElement.TryGetProperty("timeoutSeconds", out var timeout) &&
                   timeout.TryGetInt32(out var seconds)
                ? TimeSpan.FromSeconds(Math.Clamp(seconds, 5, 3600))
                : TimeSpan.FromMinutes(2);
        }
        catch (JsonException)
        {
            return TimeSpan.FromMinutes(2);
        }
    }

    private static string FormatToApiValue(ProviderGeneratedImageFormat format)
    {
        return format switch
        {
            ProviderGeneratedImageFormat.Jpeg => "jpeg",
            ProviderGeneratedImageFormat.Webp => "webp",
            _ => "png"
        };
    }

    private static string FormatToContentType(ProviderGeneratedImageFormat format)
    {
        return format switch
        {
            ProviderGeneratedImageFormat.Jpeg => "image/jpeg",
            ProviderGeneratedImageFormat.Webp => "image/webp",
            _ => "image/png"
        };
    }

    private static void AddFormString(
        MultipartFormDataContent form,
        string name,
        string value)
    {
        form.Add(new StringContent(value, Encoding.UTF8), name);
    }

    private static void EnsureVoiceProviderPurpose(ProviderProfile provider, string capabilityName)
    {
        if (provider.Purpose != ProviderProfilePurpose.Chat)
        {
            throw new InvalidOperationException(
                $"OpenAI {capabilityName} requires an enabled OpenAI chat provider profile. Provider '{provider.Name}' is '{provider.Kind}' with purpose '{provider.Purpose}'.");
        }
    }

    private static void EnsureImageProviderPurpose(ProviderProfile provider)
    {
        if (provider.Purpose != ProviderProfilePurpose.ImageGeneration)
        {
            throw new InvalidOperationException(
                $"OpenAI image generation requires an enabled OpenAI image-generation provider profile. Provider '{provider.Name}' is '{provider.Kind}' with purpose '{provider.Purpose}'.");
        }
    }

    private static string NormalizeResponseFormat(string responseFormat)
    {
        return string.IsNullOrWhiteSpace(responseFormat)
            ? "mp3"
            : responseFormat.Trim();
    }

    private static string ResolveSpeechContentType(
        string responseFormat,
        string? responseContentType)
    {
        if (!string.IsNullOrWhiteSpace(responseContentType) &&
            !string.Equals(responseContentType, "application/octet-stream", StringComparison.OrdinalIgnoreCase))
        {
            return responseContentType.Trim();
        }

        return responseFormat.ToLowerInvariant() switch
        {
            "wav" => "audio/wav",
            "opus" => "audio/ogg; codecs=opus",
            "aac" => "audio/aac",
            "flac" => "audio/flac",
            "pcm" => "audio/wav",
            _ => "audio/mpeg"
        };
    }

    private static byte[] WrapPcmAsWav(byte[] pcmBytes)
    {
        const short channelCount = 1;
        const int sampleRate = 24000;
        const short bitsPerSample = 16;
        const short audioFormatPcm = 1;
        const int headerLength = 44;

        var wavBytes = new byte[headerLength + pcmBytes.Length];
        WriteAscii(wavBytes, 0, "RIFF");
        BinaryPrimitives.WriteInt32LittleEndian(wavBytes.AsSpan(4, 4), 36 + pcmBytes.Length);
        WriteAscii(wavBytes, 8, "WAVE");
        WriteAscii(wavBytes, 12, "fmt ");
        BinaryPrimitives.WriteInt32LittleEndian(wavBytes.AsSpan(16, 4), 16);
        BinaryPrimitives.WriteInt16LittleEndian(wavBytes.AsSpan(20, 2), audioFormatPcm);
        BinaryPrimitives.WriteInt16LittleEndian(wavBytes.AsSpan(22, 2), channelCount);
        BinaryPrimitives.WriteInt32LittleEndian(wavBytes.AsSpan(24, 4), sampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(wavBytes.AsSpan(28, 4), sampleRate * channelCount * bitsPerSample / 8);
        BinaryPrimitives.WriteInt16LittleEndian(wavBytes.AsSpan(32, 2), (short)(channelCount * bitsPerSample / 8));
        BinaryPrimitives.WriteInt16LittleEndian(wavBytes.AsSpan(34, 2), bitsPerSample);
        WriteAscii(wavBytes, 36, "data");
        BinaryPrimitives.WriteInt32LittleEndian(wavBytes.AsSpan(40, 4), pcmBytes.Length);
        Buffer.BlockCopy(pcmBytes, 0, wavBytes, headerLength, pcmBytes.Length);
        return wavBytes;
    }

    private static void WriteAscii(byte[] target, int offset, string value)
    {
        Encoding.ASCII.GetBytes(value, target.AsSpan(offset, value.Length));
    }
}
