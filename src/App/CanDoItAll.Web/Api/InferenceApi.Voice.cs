using System.ComponentModel;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Providers;
using CanDoItAll.AgentFramework.Voice;

namespace CanDoItAll.Web.Api;

internal static partial class InferenceApi {
    internal sealed record VoiceTarget(Guid ProviderProfileId, string Model, IReadOnlyList<string> AllowedVoices,
        Func<CancellationToken, ValueTask> Revalidate);

    [Description("One recording for transcription. Multipart form data, no remote URLs.")]
    private sealed record RecordingBody(
        [property: Description("Exact model ID.")] string Model,
        [property: Description("One recording of up to 25 MiB. Supply matching filename and content type.")] IFormFile File,
        [property: Description("Optional language code, such as cs.")] string? Language,
        [property: JsonPropertyName("response_format"), Description("Optional, only json is supported.")] string? ResponseFormat);

    [Description("Synthesize text using one explicitly enabled speech model and speaker.")]
    private sealed record SpeechBody(
        [property: Description("Exact enabled speech model ID.")] string Model,
        [property: Description("Text to speak, up to 4096 UTF-16 code units.")] string Input,
        [property: Description("Allowed speaker ID. Omit only if the profile explicitly delegates selection to the voice server.")] string? Voice,
        [property: JsonPropertyName("response_format"), Description("Optional audio format. Only wav is supported.")] string? ResponseFormat);

    private static readonly JsonSerializerOptions SpeechBodyOptions = new(JsonSerializerDefaults.Web) {
        PropertyNameCaseInsensitive = false,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    internal static async Task<IResult> InvokeVoiceAsync(HttpContext context, AgentProviderOperationKind operation,
        Func<string, CancellationToken, Task<VoiceTarget>> resolve, CancellationToken token) {
        const int maxSpeechBytes = 64 * 1024;
        var request = context.Request;
        var services = context.RequestServices;
        var transcribe = operation == AgentProviderOperationKind.TranscribeSpeech;
        var maximum = transcribe ? AgentVoiceInputCapacity.MaximumRequestBytes : maxSpeechBytes;
        if (request.ContentLength > maximum) {
            return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
        }
        if (request.ContentLength == 0) {
            return InvalidInput();
        }
        var length = checked((int)(request.ContentLength ?? maximum));
        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        AgentVoiceAudioChunk? audio = null;
        SpeechBody? body = null;
        string publishedModel;
        IDisposable? reservation = null;
        try {
            try {
                if (transcribe) {
                    if (!MediaTypeHeaderValue.TryParse(request.ContentType, out var media) ||
                        !string.Equals(media.MediaType, "multipart/form-data", StringComparison.OrdinalIgnoreCase)) {
                        return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
                    }
                    var boundary = media.Parameters.FirstOrDefault(item => item.Name.Equals("boundary", StringComparison.OrdinalIgnoreCase))?.Value?.Trim('"');
                    if (string.IsNullOrWhiteSpace(boundary) || boundary.Length > 128) {
                        return InvalidInput();
                    }
                    var subject = context.User.FindFirst("sub")?.Value ?? context.User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? string.Empty;
                    reservation = services.GetRequiredService<AgentVoiceInputCapacity>()
                        .Reserve(subject, Math.Min(length, AgentVoiceInputCapacity.MaximumAudioBytes), length);
                    audio = (await AgentVoiceApi.ReadAudioAsync(request, boundary, length, token, fields)).Single();
                    if (fields.GetValueOrDefault("response_format") is not (null or "json") ||
                        fields.GetValueOrDefault("language") is { } lang &&
                            (lang.Length > 32 || lang.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-'))) {
                        return InvalidInput();
                    }
                    publishedModel = fields.GetValueOrDefault("model") ?? string.Empty;
                } else {
                    if (!request.HasJsonContentType()) {
                        return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
                    }
                    var bytes = new byte[length + 1];
                    var read = await request.Body.ReadAtLeastAsync(bytes, bytes.Length, throwOnEndOfStream: false, token);
                    if (read > length) {
                        return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
                    }
                    body = JsonSerializer.Deserialize<SpeechBody>(bytes.AsSpan(0, read), SpeechBodyOptions);
                    if (body is null || string.IsNullOrWhiteSpace(body.Input) || body.Input.Length > AgentVoiceApi.MaximumTextCharacters ||
                        body.Voice is not null && string.IsNullOrWhiteSpace(body.Voice) ||
                        body.ResponseFormat is not (null or AgentVoiceDefaults.WaveFormat)) {
                        return InvalidInput();
                    }
                    publishedModel = body.Model;
                }
                if (string.IsNullOrWhiteSpace(publishedModel) || publishedModel.Length > 256 || publishedModel != publishedModel.Trim()) {
                    return InvalidInput();
                }
            } catch (Exception error) when (error is InvalidDataException or JsonException or EndOfStreamException) {
                return InvalidInput();
            } catch (AgentVoiceException error) {
                return Failure(error);
            }

            var initial = await resolve(publishedModel, token);
            var (target, rejection) = await InspectMediaAsync(context, initial, body?.Input ?? string.Empty, audio is not null, token);
            if (rejection is not null) {
                return rejection;
            }
            await target.Revalidate(token);
            var provider = await services.GetRequiredService<IProviderRuntimeProfileSource>().GetProviderAsync(target.ProviderProfileId, token);
            if (provider is null || !InferenceServices.Allows(provider, operation, target.Model)) {
                return InvalidInput();
            }
            if (body is not null && (body.Voice is { } speaker
                ? !target.AllowedVoices.Contains(speaker, StringComparer.Ordinal)
                : provider.Kind != ProviderKind.VoiceHttp || VoiceHttpConfiguration.Read(provider).Voices.Length != 0)) {
                return InvalidInput();
            }
            var route = new AgentVoiceRoute {
                IsEnabled = true, ProviderProfileId = provider.Id, Model = target.Model,
                DriverKind = operation == AgentProviderOperationKind.SynthesizeRealtimeSpeech ? AgentVoiceDriverKind.OpenAiRealtime :
                    provider.Kind == ProviderKind.VoiceHttp ? AgentVoiceDriverKind.VoiceHttp : AgentVoiceDriverKind.OpenAi,
                VoiceId = body?.Voice ?? string.Empty, Language = fields.GetValueOrDefault("language") ?? string.Empty
            };
            var access = new AgentVoiceAccessSettings {
                CanUseVoiceMode = true, Routing = transcribe ? new() { Files = route } : new() { Speech = route }
            };
            var voice = services.GetRequiredService<IAgentVoiceService>();
            var caller = ProviderHistoryRequestContext.Caller(context);
            context.Response.Headers.CacheControl = "no-store";
            try {
                if (audio is not null) {
                    var result = await voice.TranscribeAsync(new(audio.AudioBytes, audio.FileName, audio.ContentType) {
                        AgentVoiceAccess = access, Caller = caller, RevalidateAsync = target.Revalidate
                    }, token);
                    var (_, blocked) = await InspectMediaAsync(context, target, result.Text, false, token);
                    return blocked ?? Results.Ok(new AgentVoiceTranscriptionApiResponse(result.Text, publishedModel));
                }
                var speech = await voice.SynthesizeAsync(new(body!.Input, access) {
                    Caller = caller, RevalidateAsync = target.Revalidate
                }, token);
                await target.Revalidate(token);
                return Results.Bytes(speech.AudioBytes, speech.ContentType);
            } catch (Exception error) when (error is not WebCurrentPrincipalDeniedException && AgentVoiceApi.IsVoiceFailure(error, token)) {
                return Failure(error);
            }
        } finally {
            reservation?.Dispose();
        }

        static IResult InvalidInput() => ApiEndpointResults.BadRequest("Check the voice input, model, speaker and response format.", "inference.voice-input-invalid");
        IResult Failure(Exception error) => AgentVoiceApi.VoiceFailure(context, error, services.GetRequiredService<ILoggerFactory>(), operation);
    }
}
