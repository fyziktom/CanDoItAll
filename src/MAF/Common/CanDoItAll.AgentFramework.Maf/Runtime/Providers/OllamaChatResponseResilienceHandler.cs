using System.Net;
using System.Text;
using System.Text.Json;
using CanDoItAll.AgentFramework.Core;

namespace CanDoItAll.AgentFramework.Maf;

internal sealed class OllamaChatResponseException : HttpRequestException
{
    public OllamaChatResponseException(
        HttpStatusCode statusCode,
        string providerDetail,
        bool isTransient)
        : base(
            BuildMessage(statusCode, providerDetail),
            inner: null,
            statusCode)
    {
        ProviderDetail = providerDetail;
        IsTransient = isTransient;
    }

    public bool IsTransient { get; }

    public string ProviderDetail { get; }

    private static string BuildMessage(
        HttpStatusCode statusCode,
        string providerDetail)
    {
        var detail = string.IsNullOrWhiteSpace(providerDetail)
            ? "The provider returned no diagnostic detail."
            : $"Provider detail: {providerDetail}";
        return $"Ollama chat request failed with HTTP {(int)statusCode} ({statusCode}). {detail}";
    }
}

internal sealed class OllamaChatResponseResilienceHandler(HttpMessageHandler innerHandler) : DelegatingHandler(innerHandler) {
    private const int MaximumProviderDetailCharacters = 1_200;

    private static readonly HashSet<HttpStatusCode> RetryableStatusCodes =
    [
        HttpStatusCode.RequestTimeout,
        HttpStatusCode.InternalServerError,
        HttpStatusCode.BadGateway,
        HttpStatusCode.ServiceUnavailable,
        HttpStatusCode.GatewayTimeout
    ];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) {
        var response = await base.SendAsync(request, cancellationToken);
        if (response.IsSuccessStatusCode || request.Method != HttpMethod.Post ||
            request.RequestUri?.AbsolutePath.EndsWith("/api/chat", StringComparison.OrdinalIgnoreCase) != true) {
            return response;
        }

        using (response) {
            var detail = await ReadProviderDetailAsync(response, cancellationToken);
            throw new OllamaChatResponseException(response.StatusCode, detail, RetryableStatusCodes.Contains(response.StatusCode));
        }
    }

    private static async Task<string> ReadProviderDetailAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        string rawBody;
        var wasTruncated = false;
        try
        {
            await using var contentStream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var reader = new StreamReader(
                contentStream,
                Encoding.UTF8,
                detectEncodingFromByteOrderMarks: true,
                leaveOpen: false);
            var buffer = new char[MaximumProviderDetailCharacters + 1];
            var charactersRead = await reader.ReadBlockAsync(
                buffer.AsMemory(),
                cancellationToken);
            rawBody = new string(
                buffer,
                0,
                Math.Min(charactersRead, MaximumProviderDetailCharacters));
            if (charactersRead > MaximumProviderDetailCharacters)
            {
                wasTruncated = true;
            }
        }
        catch (Exception exception) when (
            exception is IOException or InvalidOperationException)
        {
            rawBody = response.ReasonPhrase ?? string.Empty;
        }

        var trimmedBody = rawBody.TrimStart();
        string providerDetail;
        if (trimmedBody.StartsWith('{') || trimmedBody.StartsWith('['))
        {
            providerDetail = wasTruncated
                ? "The provider returned an oversized JSON error body; its contents were omitted."
                : TryReadErrorProperty(rawBody);
            if (string.IsNullOrWhiteSpace(providerDetail))
            {
                providerDetail = "The provider returned malformed JSON error detail or no string 'error' field.";
            }
        }
        else
        {
            providerDetail = wasTruncated
                ? rawBody + "…"
                : rawBody;
        }

        var compactDetail = string.Join(
            ' ',
            providerDetail.Split(
                ['\r', '\n', '\t'],
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        var redactedDetail = WorkflowExecutorRedaction.RedactText(compactDetail);
        return redactedDetail.Length <= MaximumProviderDetailCharacters
            ? redactedDetail
            : redactedDetail[..MaximumProviderDetailCharacters] + "…";
    }

    private static string TryReadErrorProperty(string responseBody)
    {
        if (string.IsNullOrWhiteSpace(responseBody))
        {
            return string.Empty;
        }

        try
        {
            using var document = JsonDocument.Parse(responseBody);
            return document.RootElement.ValueKind == JsonValueKind.Object &&
                   document.RootElement.TryGetProperty("error", out var error) &&
                   error.ValueKind == JsonValueKind.String
                ? error.GetString() ?? string.Empty
                : string.Empty;
        }
        catch (JsonException)
        {
            return string.Empty;
        }
    }
}
