using System.ComponentModel;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Modules.AgentFramework.ProviderManagement;
using CanDoItAll.Modules.Workspace.ApiAccess;
using CanDoItAll.SharedProviders.Abstractions;
using Microsoft.AspNetCore.Mvc;

namespace CanDoItAll.Web.Api;

internal static class SharedMediaApi {
    public static void MapSharedMediaAdministration(this RouteGroupBuilder access) {
        const string path = "/shared-providers/{id:guid}/media";
        access.MapGet(path, ([Description("Local provider profile identifier.")] Guid id, SharedMediaPublisher publisher,
                CancellationToken token) => publisher.ReadAsync(id, token))
            .WithName("ReadSharedMediaAssignments")
            .DescribeApi("Read shared media assignments", "Requires the configured administrator session. Version one publication remains independent.",
                "Current provider and publication revisions and assigned machines.")
            .Produces<SharedMediaAssignments>().ProducesApiErrors(400, 401, 403, 404, 503);
        access.MapPut(path, ReplaceAsync).WithName("ReplaceSharedMediaAssignments")
            .DescribeApi("Replace shared media assignments",
                "Requires the configured administrator session. Assignments are per machine, operation, model and voice. Revoking all assignments leaves version one unchanged.",
                "Updated assignments and revisions.", "Original revisions, legacy sharing acknowledgment and the complete intended selection.")
            .Produces<SharedMediaAssignments>().ProducesApiErrors(400, 401, 403, 404, 409, 503);
        const string imports = "/shared-sources/{id:guid}/media";
        access.MapGet(imports, ([Description("Identifier of an existing verified shared source.")] Guid id,
                SharedMediaConsumer consumer, CancellationToken token) => consumer.PreviewAsync(id, token))
            .WithName("PreviewSharedMedia")
            .DescribeApi("Preview shared media services", "Requires the configured administrator session. Reads the version two catalog using the saved source credential and checks the instance identity.",
                "Current source revision, assigned offers and local selections.")
            .Produces<SharedMediaPreview>().ProducesApiErrors(400, 401, 403, 404, 503);
        access.MapPut(imports, ApproveAsync).WithName("ApproveSharedMedia")
            .DescribeApi("Approve or remove imported media services", "Requires the configured administrator session. Confirms the exact remote offer and preserves the local profile identity. Removing a selection does not require a live source.",
                "Updated local provider and import revision.", "Current source and import revisions, publication and selected media services.")
            .Produces<SharedMediaSelection>().ProducesApiErrors(400, 401, 403, 404, 409, 503);
    }

    private static async Task<IResult> ApproveAsync([Description("Identifier of an existing verified shared source.")] Guid id,
        SharedMediaApproval approval, SharedMediaConsumer consumer, WebCurrentPrincipalResolver principals, CancellationToken token) {
        async ValueTask Validate(CancellationToken cancellation) {
            if ((await principals.ResolveHttpAsync(cancellation)).Credential?.Kind != ApiCredentialKind.AdministratorSession) {
                throw new UnauthorizedAccessException();
            }
        }
        try {
            return Results.Ok(await consumer.ApplyAsync(id, approval, Validate, token));
        } catch (SharedProviderConcurrencyException) {
            return ApiAccessEndpoints.Error(409, "Review the current remote offer and local selection.", "shared-provider.changed");
        }
    }

    private static async Task<IResult> ReplaceAsync([Description("Local provider profile identifier.")] Guid id,
        SharedMediaAssignmentChange change, SharedMediaPublisher publisher, WebCurrentPrincipalResolver principals,
        IApiTokenRegistry registry, TimeProvider clock, CancellationToken token) {
        async ValueTask Validate(CancellationToken cancellation) {
            if ((await principals.ResolveHttpAsync(cancellation)).Credential?.Kind != ApiCredentialKind.AdministratorSession) {
                throw new UnauthorizedAccessException();
            }
            foreach (var grant in change.Grants) {
                if (await registry.FindAsync(grant.CredentialId, cancellation) is not { Kind: ApiCredentialKind.Machine } credential ||
                    credential.GetStatus(clock.GetUtcNow()) != ApiTokenStatus.Active ||
                    !credential.Scopes.Contains(ApiAccessScopeNames.ReadSharedProviderCatalog, StringComparer.Ordinal)) {
                    throw new ArgumentException("The selected machine cannot read a shared catalog.", nameof(change));
                }
            }
        }
        try {
            return Results.Ok(await publisher.ReplaceAsync(id, change, Validate, token));
        } catch (SharedProviderConcurrencyException) {
            return ApiAccessEndpoints.Error(409, "Review the current provider and legacy publication settings.", "shared-provider.changed");
        }
    }

    public static void MapSharedMediaCatalog(this IEndpointRouteBuilder endpoints) {
        endpoints.MapGet(SharedProviderRoutes.ServicesCatalog, CatalogAsync)
            .WithName("ReadSharedMediaCatalog").WithTags("Shared Providers")
            .RequireAuthorization(ApiAuthorizationPolicies.ReadSharedProviderServices)
            .DescribeApi("Read assigned media services", "Requires an active managed machine credential with the exact catalog read scope. The private ETag covers only this credential's projection.",
                "Assigned version two services and routing identifiers.")
            .Produces<SharedMediaCatalog>().Produces(304).ProducesApiErrors(401, 403, 503)
            .DescribeApiResponse(304, "The assigned catalog has not changed since the supplied If-None-Match value. Reuse this machine's cached catalog.");
    }

    private static async Task<IResult> CatalogAsync(HttpContext context, WebCurrentPrincipalResolver principals,
        SharedMediaPublisher publisher, CancellationToken token) {
        SharedProviderApiResponseWriter.ApplyCommonHeaders(context);
        if (await MachineAsync(principals, ApiAccessScopeNames.ReadSharedProviderCatalog, token) is not { } id) {
            return Results.Forbid();
        }
        var catalog = await publisher.CatalogAsync(id, token);
        if (await MachineAsync(principals, ApiAccessScopeNames.ReadSharedProviderCatalog, token) != id) {
            return Results.Forbid();
        }
        var etag = $"\"{Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(
            System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new { id, catalog })))}\"";
        context.Response.Headers.ETag = etag;
        context.Response.Headers.Vary = "Authorization";
        return context.Request.Headers.IfNoneMatch.Contains(etag) ? Results.StatusCode(304) : Results.Ok(catalog);
    }

    public static void MapSharedMediaInference(this IEndpointRouteBuilder endpoints) {
        Map("/audio/transcriptions", SharedMediaOperation.TranscribeSpeech, AgentProviderOperationKind.TranscribeSpeech);
        Map("/audio/speech", SharedMediaOperation.SynthesizeSpeech, AgentProviderOperationKind.SynthesizeSpeech);
        Map(SharedMediaRoute.RealtimeSpeech, SharedMediaOperation.SynthesizeRealtimeSpeech, AgentProviderOperationKind.SynthesizeRealtimeSpeech);
        Map(SharedMediaRoute.RealtimeTranscriptions, SharedMediaOperation.TranscribeRealtimeSpeech, AgentProviderOperationKind.TranscribeRealtimeSpeech);
        Map("/images/generations", SharedMediaOperation.GenerateImage, AgentProviderOperationKind.GenerateImage);
        Map("/images/edits", SharedMediaOperation.EditImage, AgentProviderOperationKind.EditImage);
        Map(SharedMediaRoute.Decisions, SharedMediaOperation.Decide, AgentProviderOperationKind.Decide);

        void Map(string path, SharedMediaOperation operation, AgentProviderOperationKind kind) {
            RouteHandlerBuilder Protect(RouteHandlerBuilder route) => route.WithTags("Shared Providers")
                .RequireAuthorization(ApiAuthorizationPolicies.InvokeSharedProviderServices)
                .DescribeApiResponse(415, "Use the request media type documented for this shared operation.")
                .DescribeApiResponse(422, "The configured policy or provider rejected this inference input.")
                .DescribeApiResponse(429, "The shared service is at capacity. Wait before submitting a new request.")
                .DescribeApiResponse(502, "The shared provider failed to complete the request. Check its operation history before retrying.");
            RouteHandlerBuilder Register(string method, string suffix = "") => Protect(endpoints.MapMethods(SharedMediaRoute.Route + path + suffix, [method], (
                    [FromHeader(Name = SharedMediaRoute.ModelHeader), Description("Opaque model identifier from the version two catalog.")] string model,
                    [FromHeader(Name = SharedMediaRoute.RevisionHeader), Description("Current public revision of the target publication.")] string revision,
                    HttpContext context, WebCurrentPrincipalResolver principals, SharedMediaPublisher publisher, CancellationToken token) =>
                    InvokeAsync(context, operation, model, revision, principals, publisher, token)));
            Register(HttpMethods.Head).WithName($"CheckSharedMedia{operation}")
                .DescribeApi($"Check permission for shared {operation}", "Checks the current machine assignment and publication revision before any media transfer. Does not invoke a model.",
                    "An empty response confirms the current authorization.")
                .Produces(204).ProducesApiErrors(400, 401, 403, 409, 503);
            if (operation == SharedMediaOperation.TranscribeRealtimeSpeech) {
                Register(HttpMethods.Post, "/sessions").WithName("StartSharedMediaRealtimeTranscription")
                    .DescribeApi("Reserve a shared live transcription session",
                        "Requires api.shared-providers.v2.invoke and a current assignment. Reserve a single upload on this host within 30 seconds. No request body.",
                        "A one-use session identifier and deadline for this machine, published model and revision.")
                    .Produces<VoiceRealtimeTicket>().ProducesApiErrors(400, 401, 403, 409, 429, 503);
                Protect(endpoints.MapPost(SharedMediaRoute.Route + path + "/sessions/{sessionId:guid}/audio", StreamAsync))
                    .WithName("StreamSharedMediaRealtimeTranscription")
                    .WithMetadata(new RequestSizeLimitAttribute(AgentVoiceApi.LiveLimit))
                    .Accepts<byte[]>(AgentVoiceApi.PcmContentType).Produces<AgentVoiceTranscriptionApiResponse>()
                    .Produces<VoiceRealtimeEvent>(StatusCodes.Status200OK, AgentVoiceApi.StreamContentType)
                    .ProducesApiErrors(400, 401, 403, 409, 413, 415, 429, 502, 503)
                    .DescribeApi("Upload audio for a shared live transcription",
                        "Requires api.shared-providers.v2.invoke and the original machine assignment. Send 100 ms to 120 seconds of mono 24 kHz signed 16-bit little-endian PCM. Charges may apply on interruption. Do not retry.",
                        "JSON returns the final transcript and public model ID. With Accept: application/x-ndjson, previews replace the previous text. " +
                        "Only a final event confirms success. Discard the preview on error or an incomplete stream. Use HTTP/2 for simultaneous upload and preview.",
                        "Raw contiguous mono PCM samples in playback order.");
                return;
            }
            if (operation == SharedMediaOperation.Decide) {
                SharedDecisionApi.Describe(Register(HttpMethods.Post).WithName("SharedMediaDecide")
                    .DescribeApi("Request a shared structured decision",
                        "Requires api.shared-providers.v2.invoke and an exact machine, service and model assignment. Send text only. Reusing a requestId returns HTTP 409. Do not retry after uncertain delivery.",
                        "Structured decision for the assigned public model.", "Text, questions, the selected protocol, the public model ID and a required unique requestId.")
                    .ProducesApiErrors(400, 401, 403, 409, 413, 415, 422, 429, 502, 503));
                return;
            }
            var route = Register(HttpMethods.Post).WithName($"SharedMedia{operation}")
                .DescribeApi($"Invoke shared {operation}", "Requires a currently assigned machine credential with api.shared-providers.v2.invoke. Send the same model in the header and body. Do not retry an uncertain paid operation.",
                    "Synchronous provider result.", "OpenAI-compatible body with the assigned model identifier.")
                .ProducesApiErrors(400, 401, 403, 409, 413, 415, 422, 429, 502, 503);
            InferenceApi.DescribeMedia(route, kind);
        }
    }

    private static Task<IResult> StreamAsync(
        [Description("Single-use session identifier issued by this host to the authenticated machine.")] Guid sessionId,
        [FromHeader(Name = SharedMediaRoute.ModelHeader), Description("Opaque transcription model identifier used for the reservation.")] string model,
        [FromHeader(Name = SharedMediaRoute.RevisionHeader), Description("Public revision used for the reservation.")] string revision,
        [FromHeader(Name = SharedMediaRoute.LanguageHeader), Description("Optional language code for the recording, such as cs.")] string? language,
        HttpContext context, WebCurrentPrincipalResolver principals, SharedMediaPublisher publisher, CancellationToken token) =>
        InvokeAsync(context, SharedMediaOperation.TranscribeRealtimeSpeech, model, revision, principals, publisher, token, sessionId);

    private static async Task<IResult> InvokeAsync(HttpContext context, SharedMediaOperation operation, string model, string revision,
        WebCurrentPrincipalResolver principals, SharedMediaPublisher publisher, CancellationToken token, Guid? sessionId = null) {
        SharedProviderApiResponseWriter.ApplyInferenceHeaders(context);
        const string scope = ApiAccessScopeNames.InvokeSharedProviderServices;
        if (await MachineAsync(principals, scope, token) is not { } credentialId) {
            return Results.Forbid();
        }
        if (revision.Length != 64 || !SharedProviderRoutingModelIdCodec.TryParse(model, out _, out var route)) {
            return Results.BadRequest();
        }
        var target = await publisher.ResolveAsync(credentialId, route.PublicationId.Value, revision, operation, model, token);
        if (target is null) {
            return Results.Conflict();
        }
        if (HttpMethods.IsHead(context.Request.Method)) {
            return Results.NoContent();
        }
        async ValueTask Revalidate(CancellationToken cancellation) {
            if (await MachineAsync(principals, scope, cancellation) != credentialId ||
                await publisher.ResolveAsync(credentialId, route.PublicationId.Value, revision, operation, model, cancellation) is not { } current ||
                current.ProfileId != target.ProfileId || current.Model != target.Model) {
                throw new UnauthorizedAccessException("The shared media assignment is no longer valid.");
            }
        }
        try {
            await Revalidate(token);
            if (operation == SharedMediaOperation.TranscribeRealtimeSpeech) {
                if (sessionId is null && context.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpRequestBodyDetectionFeature>()?.CanHaveBody == true) {
                    return Results.BadRequest();
                }
                return await AgentVoiceApi.InvokeSharedRealtimeAsync(context, target.ProfileId, target.Model, model,
                    revision, Revalidate, sessionId, token);
            }
            if (operation == SharedMediaOperation.Decide) {
                return await SharedDecisionApi.InvokeAsync(context, target.ProfileId, target.Model, model, Revalidate, token);
            }
            return await InferenceApi.InvokeSharedAsync(context, target.ProfileId, target.Operation, target.Model, model,
                target.Voices, Revalidate, token);
        } catch (UnauthorizedAccessException) {
            return Results.Forbid();
        }
    }

    private static async Task<Guid?> MachineAsync(WebCurrentPrincipalResolver principals, string scope, CancellationToken token) {
        try {
            var principal = await principals.ResolveHttpAsync(token);
            return principal.Credential is { Kind: ApiCredentialKind.Machine } machine &&
                machine.Scopes.Contains(scope, StringComparer.Ordinal) ? machine.Id : null;
        } catch (WebCurrentPrincipalDeniedException) {
            return null;
        }
    }
}
