using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.ProviderHistory;

namespace CanDoItAll.AgentFramework.Providers;

public sealed partial class OpenAiProviderDriver {
    private static readonly JsonSerializerOptions SharedDecisionJson = new(JsonSerializerDefaults.Web) {
        AllowDuplicateProperties = false,
        PropertyNameCaseInsensitive = false,
        NumberHandling = JsonNumberHandling.Strict,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        MaxDepth = 12
    };

    private async Task<ProviderDecisionResult> SharedDecisionAsync(ProviderDecisionRequest request, CancellationToken token) {
        var provider = request.Provider;
        var target = request.Target;
        if (request.OperationId == Guid.Empty || request.Images.Count != 0 || string.IsNullOrWhiteSpace(request.Input) ||
            request.Input.Length > SharedDecisionRequest.MaximumInput || request.Instructions?.Length > DecisionQuestionPolicy.MaximumText ||
            request.RevalidateAsync is null || request.AuthorizeProbeAsync is null ||
            DecisionModelPolicy.Resolve(provider, target) is not { DecisionOnly: true, LocalOnly: false, SupportsImages: false } ||
            httpClientSelector is null || !httpClientSelector.TryGetClient(provider, out var client)) {
            throw new InvalidOperationException("A current shared text decision assignment and source transport are required.");
        }
        DecisionQuestionPolicy.Validate(request.Questions);
        var payload = new SharedDecisionRequest(request.OperationId, target.Model, target.Protocol,
            request.Input, request.Questions, request.Instructions);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(payload, SharedDecisionJson);
        if (bytes.Length > SharedDecisionRequest.MaximumBytes) {
            throw new InvalidOperationException("The shared decision exceeds the request limit.");
        }
        await request.AuthorizeProbeAsync(token).ConfigureAwait(false);
        using var message = new HttpRequestMessage { Method = HttpMethod.Post, Content = new ByteArrayContent(bytes) };
        message.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ResolveCredential(provider).ApiKey);
        await BindSharedMediaAsync(message, provider, target.Model, AgentProviderOperationKind.Decide, token, client).ConfigureAwait(false);
        await request.RevalidateAsync(token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        request.SharedLease?.HandOff();
        using var response = await client.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        if (response.StatusCode != HttpStatusCode.OK) {
            throw new HttpRequestException("The publisher did not release the decision. Do not retry automatically.", null, response.StatusCode);
        }
        if (response.Content.Headers.ContentType?.MediaType != "application/json") {
            throw new ProviderDecisionResponseException();
        }
        await response.Content.LoadIntoBufferAsync(SharedDecisionRequest.MaximumBytes, token).ConfigureAwait(false);
        var body = await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false);
        request.ResponseReceived?.Invoke();
        SharedDecisionResponse? result;
        try {
            result = JsonSerializer.Deserialize<SharedDecisionResponse>(body, SharedDecisionJson);
        } catch (JsonException) {
            throw new ProviderDecisionResponseException();
        }
        if (result is null || result.RequestId != payload.RequestId || result.Model != payload.Model ||
            result.InputTokens < 0 || result.OutputTokens < 0 || result.CachedInputTokens < 0 ||
            result.CachedInputTokens > result.InputTokens || result.Answers.Count != payload.Questions.Count) {
            throw new ProviderDecisionResponseException();
        }
        request.ConfirmUsage?.Invoke(new(HistoryUsageState.Complete, result.InputTokens, result.OutputTokens, result.CachedInputTokens, 0));
        for (var i = 0; i < result.Answers.Count; i++) {
            DecisionProtocolCodec.ValidateNativeAnswer(payload.Questions[i], result.Answers[i]);
        }
        await request.AuthorizeProbeAsync(token).ConfigureAwait(false);
        return new(result.Answers, result.InputTokens, result.OutputTokens, result.CachedInputTokens, 0);
    }
}
