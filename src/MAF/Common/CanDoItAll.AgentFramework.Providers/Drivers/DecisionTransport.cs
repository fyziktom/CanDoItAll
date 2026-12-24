using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using CanDoItAll.AgentFramework.Models;

namespace CanDoItAll.AgentFramework.Providers;

internal static class DecisionTransport {
    public static async Task<ProviderDecisionResult> SendAsync(HttpClient client, ProviderDecisionRequest request,
        DecisionProtocol protocol, string endpoint, CancellationToken cancellationToken, Func<ProviderDriverCredential>? credential = null) {
        if (request.Target.Protocol != protocol || DecisionModelPolicy.Resolve(request.Provider, request.Target) is not { } binding ||
            request.Images.Count > 0 && !binding.SupportsImages ||
            !Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") ||
            uri.UserInfo.Length > 0 || uri.Query.Length > 0 || uri.Fragment.Length > 0 ||
            !uri.IsLoopback && protocol == DecisionProtocol.OpenAI && uri.Scheme != Uri.UriSchemeHttps) {
            throw new InvalidOperationException("The selected provider does not allow this decision operation.");
        }
        DecisionQuestionPolicy.Validate(request.Questions);
        if (binding.LocalOnly) {
            if (request.AuthorizeProbeAsync is { } authorize) {
                await authorize(cancellationToken).ConfigureAwait(false);
            }
            await VerifyLocalModelAsync(client, uri, request.Target.Model, cancellationToken).ConfigureAwait(false);
        }
        using var message = new HttpRequestMessage(HttpMethod.Post, uri) {
            Content = JsonContent.Create(DecisionProtocolCodec.Encode(request))
        };
        if (credential is not null) {
            message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", credential().ApiKey);
        }
        if (request.RevalidateAsync is not null) {
            await request.RevalidateAsync(cancellationToken).ConfigureAwait(false);
        }
        cancellationToken.ThrowIfCancellationRequested();
        request.SharedLease?.HandOff();
        using var response = await client.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        request.ResponseReceived?.Invoke();
        response.EnsureSuccessStatusCode();
        await response.Content.LoadIntoBufferAsync(2 * 1024 * 1024, cancellationToken).ConfigureAwait(false);
        var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
        return DecisionProtocolCodec.Decode(request, bytes);
    }

    private static async Task VerifyLocalModelAsync(HttpClient client, Uri endpoint, string model, CancellationToken token) {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(endpoint, "/api/show")) {
            Content = JsonContent.Create(new { model, verbose = false })
        };
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await response.Content.LoadIntoBufferAsync(8 * 1024 * 1024, token).ConfigureAwait(false);
        using var document = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false),
            new JsonDocumentOptions { AllowDuplicateProperties = false });
        var root = document.RootElement;
        if (root.TryGetProperty("remote_model", out _) || root.TryGetProperty("remote_host", out _) ||
            !root.TryGetProperty("capabilities", out var capabilities) ||
            !capabilities.EnumerateArray().Any(capability => capability.GetString() == "decision")) {
            throw new InvalidOperationException("The selected model has no verified local decision capability.");
        }
    }

    public static void EnsureComplete(JsonElement root, bool responsesApi) {
        if (responsesApi) {
            if (root.GetProperty("status").GetString() != "completed") {
                throw new ProviderDecisionResponseException();
            }
            var messages = root.GetProperty("output").EnumerateArray()
                .Where(item => item.GetProperty("type").GetString() == "message").ToArray();
            if (messages.Length != 1 || messages[0].GetProperty("status").GetString() != "completed") {
                throw new ProviderDecisionResponseException();
            }
            var parts = messages[0].GetProperty("content");
            if (parts.GetArrayLength() != 1 || parts[0].GetProperty("type").GetString() != "output_text") {
                throw new ProviderDecisionResponseException(parts.EnumerateArray().Any(item => item.GetProperty("type").GetString() == "refusal"));
            }
            return;
        }
        var choices = root.GetProperty("choices");
        if (choices.GetArrayLength() != 1 || choices[0].GetProperty("finish_reason").GetString() != "stop") {
            throw new ProviderDecisionResponseException();
        }
        if (choices[0].GetProperty("message").TryGetProperty("refusal", out var refusal) && refusal.ValueKind != JsonValueKind.Null) {
            throw new ProviderDecisionResponseException(true);
        }
    }
}
