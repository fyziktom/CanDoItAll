using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CanDoItAll.AgentFramework.Models;

namespace CanDoItAll.AgentFramework.Providers;

public sealed record InferenceProbeResult(InferenceState State, string Reason, TimeSpan? RetryAfter = null, bool Remote = false);

public interface IInferenceReadinessProbe {
    ProviderKind Kind { get; }
    Task<InferenceProbeResult> ReadAsync(ProviderProfile profile, OfflineVerification verification, CancellationToken token);
}

public sealed class OllamaReadinessProbe(HttpClient client) : IInferenceReadinessProbe {
    public ProviderKind Kind => ProviderKind.Ollama;

    public async Task<InferenceProbeResult> ReadAsync(ProviderProfile profile, OfflineVerification verification, CancellationToken token) {
        var endpoint = profile.BaseUrl.TrimEnd('/');
        using var list = new HttpRequestMessage(HttpMethod.Get, $"{endpoint}/api/tags");
        using var tags = await ReadinessMetadata.ReadAsync(client, list, token);
        var item = tags.RootElement.GetProperty("models").EnumerateArray()
            .FirstOrDefault(entry => entry.GetProperty("name").GetString() == verification.Model);
        if (item.ValueKind == JsonValueKind.Undefined) {
            return new(InferenceState.Unavailable, "Model is not installed");
        }
        if (!item.TryGetProperty("digest", out var digest) || string.IsNullOrWhiteSpace(digest.GetString()) ||
            verification.Digest != null && digest.GetString() != verification.Digest) {
            return new(InferenceState.Limited, "Confirm the installed model revision");
        }
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{endpoint}/api/show") {
            Content = JsonContent.Create(new { model = verification.Model })
        };
        using var show = await ReadinessMetadata.ReadAsync(client, request, token);
        var root = show.RootElement;
        if (root.TryGetProperty("remote_model", out _) || root.TryGetProperty("remote_host", out _)) {
            return new(InferenceState.Unavailable, "This model requires a remote service", Remote: true);
        }
        var expected = verification.Operation switch {
            AgentProviderOperationKind.CompleteChat => "completion",
            AgentProviderOperationKind.AnalyzeImage => "vision",
            AgentProviderOperationKind.Decide => "decision",
            _ => null
        };
        return expected != null && root.TryGetProperty("capabilities", out var capabilities) &&
            capabilities.EnumerateArray().Any(item => item.GetString() == expected)
            ? new(InferenceState.Ready, "Installed model and operation confirmed")
            : new(InferenceState.Limited, "Model capability not confirmed");
    }
}

public sealed class ComfyUiReadinessProbe(HttpClient client) : IInferenceReadinessProbe {
    public ProviderKind Kind => ProviderKind.ComfyUi;

    public async Task<InferenceProbeResult> ReadAsync(ProviderProfile profile, OfflineVerification verification, CancellationToken token) {
        var options = ComfyUiProviderOptions.FromProvider(profile);
        options.Validate();
        if (string.IsNullOrWhiteSpace(options.WorkflowTemplateJson)) {
            return new(InferenceState.Limited, "Verify this file-based workflow with an explicit generation test");
        }
        using var workflow = JsonDocument.Parse(options.WorkflowTemplateJson);
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{profile.BaseUrl.TrimEnd('/')}/object_info");
        using var info = await ReadinessMetadata.ReadAsync(client, request, token);
        var modelFound = false;
        foreach (var node in workflow.RootElement.EnumerateObject()) {
            var name = node.Value.GetProperty("class_type").GetString();
            if (name is null || !info.RootElement.TryGetProperty(name, out var nodeInfo)) {
                return new(InferenceState.Unavailable, "A required workflow node is missing");
            }
            var inputs = nodeInfo.GetProperty("input").GetProperty("required");
            foreach (var input in node.Value.GetProperty("inputs").EnumerateObject()) {
                if (input.Value.ValueKind != JsonValueKind.String ||
                    !input.Value.GetString()!.EndsWith(".safetensors", StringComparison.OrdinalIgnoreCase)) {
                    continue;
                }
                if (!inputs.TryGetProperty(input.Name, out var values) || values.ValueKind != JsonValueKind.Array ||
                    values.GetArrayLength() == 0 || values[0].ValueKind != JsonValueKind.Array ||
                    !values[0].EnumerateArray().Any(value => value.GetString() == input.Value.GetString())) {
                    return new(InferenceState.Unavailable, "A required model file is missing");
                }
                modelFound |= input.Value.GetString() == verification.Model;
            }
        }
        return modelFound ? new(InferenceState.Ready, "Workflow nodes and model files confirmed")
            : new(InferenceState.Limited, "Template model not confirmed");
    }
}

public sealed class InferenceProbeFailure(InferenceProbeResult result) : Exception(result.Reason) {
    public InferenceProbeResult Result => result;
}

internal static class ReadinessMetadata {
    public static async Task<JsonDocument> ReadAsync(HttpClient client, HttpRequestMessage request, CancellationToken token) {
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
        if (!response.IsSuccessStatusCode) {
            var reason = response.StatusCode switch {
                HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => "Access denied",
                HttpStatusCode.TooManyRequests => "Rate limited",
                HttpStatusCode.NotFound => "Metadata endpoint not available",
                _ => "Metadata service unavailable"
            };
            var retry = response.Headers.RetryAfter;
            throw new InferenceProbeFailure(new(InferenceState.Limited, reason, retry?.Delta ?? retry?.Date - DateTimeOffset.UtcNow));
        }
        await response.Content.LoadIntoBufferAsync(8 * 1024 * 1024, token);
        return JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(token),
            new JsonDocumentOptions { AllowDuplicateProperties = false });
    }
}
