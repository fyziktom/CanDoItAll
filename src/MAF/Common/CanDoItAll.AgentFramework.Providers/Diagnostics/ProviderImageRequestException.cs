using System.Net;
using System.Text.Json;

namespace CanDoItAll.AgentFramework.Providers;

public sealed class ProviderImageRequestException : HttpRequestException {
    private const int MaxErrorBytes = 16 * 1024;

    private ProviderImageRequestException(string reason)
        : base($"The image provider rejected the request (HTTP 400). {reason}", null, HttpStatusCode.BadRequest) { }

    internal static async Task<HttpRequestException> FromResponseAsync(HttpResponseMessage response, CancellationToken cancellationToken) {
        var status = response.StatusCode;
        var fallback = new HttpRequestException($"OpenAI image generation failed with HTTP {(int)status}.", null, status);
        if (status != HttpStatusCode.BadRequest || response.Content.Headers.ContentLength is not (> 0 and <= MaxErrorBytes)) {
            return fallback;
        }

        // Only mapped categories may cross the failure boundary. Provider text can contain the prompt or credentials.
        try {
            var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
            using var document = JsonDocument.Parse(bytes);
            if (document.RootElement.ValueKind != JsonValueKind.Object ||
                !document.RootElement.TryGetProperty("error", out var error) || error.ValueKind != JsonValueKind.Object) {
                return fallback;
            }

            string? ReadString(string name) => error.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : null;

            var reason = ReadString("code") switch {
                "content_policy_violation" or "moderation_blocked" => "The provider blocked the image under its content policy.",
                "model_not_found" or "invalid_model" => "Check the selected image model and access to it.",
                _ => ReadString("param") switch {
                    "model" => "Check the selected image model.",
                    "size" => "Check the requested image dimensions.",
                    "quality" => "Check the requested quality for this model.",
                    "output_format" or "output_compression" => "Check the output format and compression.",
                    "image" or "image[]" or "mask" => "Check the input image or mask.",
                    "prompt" => "Check the image prompt.",
                    _ => null
                }
            };
            return reason is null ? fallback : new ProviderImageRequestException(reason);
        } catch (JsonException) {
            return fallback;
        }
    }
}
