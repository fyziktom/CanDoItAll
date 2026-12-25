using System.ComponentModel;
using System.Runtime.CompilerServices;
using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Providers;
using CanDoItAll.AgentFramework.Voice;
using CanDoItAll.Modules.Workspace.ApiAccess;
using Microsoft.AspNetCore.Mvc;

namespace CanDoItAll.Web.Api;

internal static partial class AgentVoiceApi {
    private const int FrameSize = 4800;
    internal const int LiveLimit = 1200 * FrameSize;
    internal const string PcmContentType = "application/octet-stream";
    private const string ProviderIdDescription = "ID of the provider with enabled Realtime transcription.";
    private const string AgentIdDescription = "ID of an API-enabled agent whose microphone uses Realtime transcription.";
    private const string SessionDescription = "Unexpired single-use session ID issued to this caller on this route.";

    private static void MapRealtime(RouteGroupBuilder group, RouteGroupBuilder agentVoice) {
        var direct = group.MapGroup("/inference/{providerId:guid}/realtime")
            .WithApiSection(ApiAccessScopeNames.InvokeProviders, ApiAccessScopeNames.InvokeProviders)
            .WithTags("Inference").DisableAntiforgery();
        Session(agentVoice.MapPost("/realtime/sessions", StartAgentRealtimeAsync)
            .WithName("StartAgentVoiceRealtime").RequireAvailableAgent(), ApiAccessScopeNames.ExecuteAgents);
        Session(direct.MapPost("/sessions", StartProviderRealtimeAsync)
            .WithName("StartProviderVoiceRealtime"), ApiAccessScopeNames.InvokeProviders);
        Stream(agentVoice.MapPost("/realtime/sessions/{sessionId:guid}/audio", StreamAgentRealtimeAsync)
            .WithName("StreamAgentVoiceRealtime").RequireAvailableAgent(), ApiAccessScopeNames.ExecuteAgents);
        Stream(direct.MapPost("/sessions/{sessionId:guid}/audio", StreamProviderRealtimeAsync)
            .WithName("StreamProviderVoiceRealtime"), ApiAccessScopeNames.InvokeProviders);

        static void Session(RouteHandlerBuilder route, string scope) => route.WithApiPermission(scope)
            .Produces<VoiceRealtimeTicket>().ProducesApiErrors(400, 401, 403, 409, 429, 503)
            .DescribeApi("Reserve a live transcription session.",
                $"Requires {scope}. Issues a single-use local session for the current caller. Post audio within 30 seconds. " +
                "No audio is sent at this step. A disabled microphone or incompatible route is rejected.",
                "Session ID and expiration on this host.");

        static void Stream(RouteHandlerBuilder route, string scope) => route.WithApiPermission(scope)
            .WithMetadata(new RequestSizeLimitAttribute(LiveLimit))
            .Accepts<byte[]>(PcmContentType).Produces<AgentVoiceTranscriptionApiResponse>()
            .ProducesApiErrors(400, 401, 403, 409, 413, 415, 429, 503)
            .DescribeApi("Stream live microphone frames and receive the final transcript.",
                $"Requires {scope}. Uses one live session on the issuing host. Upload raw 24 kHz mono signed 16-bit " +
                "little-endian PCM without a container, from 100 ms to 120 seconds. A 10-second read timeout applies. " +
                "Provider charges may apply to frames sent before interruption. No retries or chat submission.",
                "Only the final transcript and selected model.", "Contiguous raw PCM samples in playback order.");
    }

    private static Task<IResult> StartAgentRealtimeAsync(
        [Description(AgentIdDescription)] Guid agentId, HttpContext context, CancellationToken cancellationToken) =>
        RealtimeAsync(context, agentId, null, null, null, cancellationToken);

    private static Task<IResult> StreamAgentRealtimeAsync(
        [Description(AgentIdDescription)] Guid agentId, [Description(SessionDescription)] Guid sessionId,
        HttpContext context, CancellationToken cancellationToken) =>
        RealtimeAsync(context, agentId, null, sessionId, null, cancellationToken);

    private static Task<IResult> StartProviderRealtimeAsync(
        [Description(ProviderIdDescription)] Guid providerId,
        [FromQuery, Description("Exact enabled Realtime transcription model.")] string model,
        HttpContext context, CancellationToken cancellationToken) =>
        RealtimeAsync(context, null, providerId, null, model, cancellationToken);

    private static Task<IResult> StreamProviderRealtimeAsync(
        [Description(ProviderIdDescription)] Guid providerId, [Description(SessionDescription)] Guid sessionId,
        HttpContext context, CancellationToken cancellationToken) =>
        RealtimeAsync(context, null, providerId, sessionId, null, cancellationToken);

    internal static Task<IResult> InvokeSharedRealtimeAsync(HttpContext context, Guid providerId, string model,
        string publishedModel, string revision, Func<CancellationToken, ValueTask> revalidate, Guid? sessionId,
        CancellationToken token) =>
        RealtimeAsync(context, null, providerId, sessionId, model, token, new(publishedModel, revision, revalidate));

    private sealed record Publication(string Model, string Revision, Func<CancellationToken, ValueTask> Revalidate);

    private static async Task<IResult> RealtimeAsync(HttpContext context, Guid? agentId, Guid? providerId,
        Guid? sessionId, string? model, CancellationToken token, Publication? publication = null) {
        const AgentProviderOperationKind operation = AgentProviderOperationKind.TranscribeRealtimeSpeech;
        var services = context.RequestServices;
        var workspace = services.GetRequiredService<IAgentFrameworkWorkspaceService>();
        var sessions = services.GetRequiredService<VoiceRealtimeSessions>();
        var caller = ProviderHistoryRequestContext.Caller(context);
        try {
            await ApiStreamAuthorization.EnsureActiveAsync(context, token);
            var direct = publication?.Revalidate ?? (providerId.HasValue
                ? await InferenceApi.AuthorityAsync(context, ApiAccessScopeNames.InvokeProviders, token)
                : null);
            if (direct is not null) {
                await direct(token);
            }
            var session = sessionId is { } sid ? sessions.Consume(sid, caller, agentId, providerId) : null;
            var agent = agentId.HasValue ? await ReadAgentAsync(workspace, agentId.Value, token) : null;
            var access = agent is null ? null : AgentVoiceAccessMetadata.Read(agent.ConfigurationJson);
            if (agentId.HasValue) {
                if (agent is null) {
                    return AgentApiAvailability.NotFound();
                }
                await VerifyVoiceAsync(workspace, context, agent, access, token);
            } else {
                var provider = await services.GetRequiredService<IProviderRuntimeProfileSource>().GetProviderAsync(providerId!.Value, token);
                model ??= session?.Model;
                if (provider is null || publication is not null && provider.IsSourceManaged ||
                    InferenceServices.Read(provider.ConfigurationJson) is null || string.IsNullOrWhiteSpace(model) ||
                    !InferenceServices.Allows(provider, operation, model)) {
                    throw new AgentVoiceException(AgentVoiceFailureKind.CapabilityUnavailable, "Realtime transcription is unavailable.");
                }
                var language = publication is not null && sessionId.HasValue
                    ? context.Request.Headers[SharedMediaRoute.LanguageHeader].ToString() : string.Empty;
                if (language.Length > 32 || language.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-')) {
                    throw new AgentVoiceException(AgentVoiceFailureKind.InvalidInput, "Invalid language.");
                }
                access = new AgentVoiceAccessSettings {
                    CanUseVoiceMode = true,
                    Routing = new() {
                        Microphone = new() {
                            IsEnabled = true, ProviderProfileId = provider.Id, DriverKind = AgentVoiceDriverKind.OpenAiRealtime,
                            Model = model, Language = language
                        }
                    }
                };
            }

            var target = await services.GetRequiredService<IAgentVoiceService>().PrepareMicrophoneAsync(access, agent?.ProviderProfileId, token);
            if (target.Key is null || target.Settings.MicrophoneMode != AgentVoiceMicrophoneMode.Live ||
                target.Settings.LiveSpeechToText.DriverKind != AgentVoiceDriverKind.OpenAiRealtime) {
                throw new AgentVoiceException(AgentVoiceFailureKind.CapabilityUnavailable, "The selected microphone does not support live transcription.");
            }
            var selection = new VoiceRealtimeSessions.Selection(caller, agentId, agent?.UpdatedAtUtc, target.Key,
                target.Settings.LiveSpeechToText.Model, target.Settings.UpdatedAtUtc, publication?.Model, publication?.Revision);
            context.Response.Headers.CacheControl = "no-store";
            if (session is null) {
                return Results.Ok(sessions.Issue(selection));
            }
            if (session != selection) {
                throw new AgentVoiceException(AgentVoiceFailureKind.AccessDenied, "Voice configuration changed.");
            }
            if (!string.Equals(context.Request.ContentType, PcmContentType, StringComparison.OrdinalIgnoreCase)) {
                return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
            }
            if (context.Request.ContentLength > LiveLimit) {
                return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
            }
            if (context.Request.ContentLength is { } length && (length < FrameSize || length % 2 != 0)) {
                return ApiEndpointResults.BadRequest("Supply 100 ms or more of complete PCM samples.", InputInvalidCode);
            }
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(140));
            InferenceApi.VoiceTarget? approved = null;
            if (direct is not null) {
                var initial = new InferenceApi.VoiceTarget(target.Key.ProviderProfileId, selection.Model, [], direct);
                var (inspected, rejected) = await InferenceApi.InspectMediaAsync(context, initial, string.Empty, true, timeout.Token);
                if (rejected is not null) {
                    return rejected;
                }
                approved = inspected;
            }
            async ValueTask VerifyAsync(CancellationToken cancellation) {
                await VerifyVoiceAsync(workspace, context, agent, access, cancellation);
                if (approved is not null) {
                    await approved.Revalidate(cancellation);
                }
            }
            var result = await services.GetRequiredService<IAgentLiveTranscriptionService>().TranscribeAsync(
                ReadFramesAsync(context.Request.Body, timeout.Token), VerifyAsync,
                caller, target.Settings, timeout.Token, target.Key);
            await VerifyAsync(token);
            if (approved is not null) {
                var (_, blocked) = await InferenceApi.InspectMediaAsync(context, approved, result.Text, false, token);
                if (blocked is not null) {
                    return blocked;
                }
            }
            return Results.Ok(new AgentVoiceTranscriptionApiResponse(result.Text, publication?.Model ?? result.Model));
        } catch (Exception error) when (error is UnauthorizedAccessException or WebCurrentPrincipalDeniedException) {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        } catch (BadHttpRequestException error) when (error.StatusCode == StatusCodes.Status413PayloadTooLarge) {
            return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
        } catch (Exception error) when (IsVoiceFailure(error, token)) {
            return VoiceFailure(context, error, services.GetRequiredService<ILoggerFactory>(), operation, agentId);
        }
    }

    private static async IAsyncEnumerable<byte[]> ReadFramesAsync(Stream stream, [EnumeratorCancellation] CancellationToken token) {
        var received = 0;
        while (true) {
            var frame = new byte[FrameSize];
            using var idle = CancellationTokenSource.CreateLinkedTokenSource(token);
            idle.CancelAfter(TimeSpan.FromSeconds(10));
            var count = await stream.ReadAtLeastAsync(frame, frame.Length, throwOnEndOfStream: false, idle.Token);
            received += count;
            if (received > LiveLimit || received < FrameSize || count % 2 != 0) {
                throw new AgentVoiceException(AgentVoiceFailureKind.InvalidInput, "Invalid live audio stream.");
            }
            if (count == 0) {
                yield break;
            }
            yield return count == FrameSize ? frame : frame[..count];
        }
    }
}
