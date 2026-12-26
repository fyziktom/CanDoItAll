using System.ComponentModel;
using System.Text.Json;
using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Providers;
using CanDoItAll.Modules.Workspace.ApiAccess;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Inspector = CanDoItAll.Modules.AgentFramework.ProviderManagement.IProviderModelInspector;
using Op = CanDoItAll.AgentFramework.Models.AgentProviderOperationKind;

namespace CanDoItAll.Web.Api;

internal static partial class InferenceApi {
    private const string Operations = "Operation. 0 ListModels, 1 CompleteChat, 2 AnalyzeImage, 3 GenerateImage, 4 EditImage, 5 TranscribeSpeech, 6 SynthesizeSpeech, 7 TestHealth, 8 CreateOrUpdateModel, 9 Decide, 10 RemoteBatch, 11 TranscribeRealtimeSpeech, 12 SynthesizeRealtimeSpeech. Only inference operations are selectable.";

    [Description("One enabled inference service and model. Availability reflects the instance running inference.")]
    internal sealed record Option(
        [property: Description("Stable provider profile ID on this instance.")] Guid ProviderId,
        [property: Description("Display name of the connection.")] string Name,
        [property: Description("Operation approved for this model.")] Op Operation,
        [property: Description("Exact local or published model identifier.")] string Model,
        [property: Description("True when this is the service default.")] bool IsDefault,
        [property: Description("Allowed speaker IDs for synthesis. Empty for other operations.")] IReadOnlyList<string> Voices,
        [property: Description("Last observation, without making a provider request.")] InferenceReadiness Availability);

    [Description("Check one enabled inference service without submitting an inference request.")]
    internal sealed record Check(
        [property: Description("Operation to check.")] Op Operation,
        [property: Description("Exact configured model ID.")] string Model,
        [property: Description("Optional voice or protocol variant.")] string? Variant);

    [Description("Revision of the saved connection to inspect.")]
    internal sealed record Discovery([property: Description("Concurrency token from the provider editor.")] Guid ExpectedConcurrencyToken);

    [Description("Read-only provider inventory. A partial response cannot establish that a model is missing.")]
    internal sealed record Inventory(
        [property: Description("Catalog completeness or reason for failure.")] string Status,
        [property: Description("Listed model identifiers. Listing does not enable a model.")] string[] Models,
        [property: Description("UTC time at which the inventory was collected.")] DateTimeOffset CheckedAtUtc,
        [property: Description("Discovered speech models with available speakers. These are suggestions and do not grant access.")] SpeechInventory[] SpeechModels);

    [Description("Speech model and speakers reported by a Voice HTTP server.")]
    internal sealed record SpeechInventory(
        [property: Description("Model ID or Piper voice name.")] string Id,
        [property: Description("Speaker identifiers for this model. An empty array means the server chooses.")] IReadOnlyList<string> Voices);

    internal static void MapInferenceApi(this RouteGroupBuilder api) {
        var direct = api.MapGroup("/inference").WithTags("Inference")
            .WithApiSection(ApiAccessScopeNames.InvokeProviders, ApiAccessScopeNames.InvokeProviders);
        direct.MapGet("/options", DirectOptionsAsync).WithName("ListInferenceOptions")
            .DescribeApi("List models enabled for direct inference.",
                "Reads approved services and cached availability. Requires api.providers.invoke and never calls a provider.",
                "Allowed operations and models, filtered by the requested trust and availability constraints.")
            .Produces<Option[]>().ProducesApiErrors(400, 401, 403);

        var management = api.MapGroup("/agents/providers/{providerId:guid}").WithTags("Agents")
            .WithApiSection(ApiAccessScopeNames.ManageProviders, ApiAccessScopeNames.ManageProviders);
        management.MapPost("/availability-checks", CheckAsync).WithName("CheckInferenceAvailability")
            .DescribeApi("Check availability of an enabled model.",
                "Uses only the saved connection and non-billable metadata. Requires api.providers.manage.",
                "Observed readiness for this model on this instance.", "The exact operation, model and optional variant to check.")
            .Produces<InferenceReadiness>().ProducesApiErrors(400, 401, 403, 404, 409);
        management.MapPost("/model-discoveries", DiscoverAsync).WithName("DiscoverInferenceModels")
            .DescribeApi("Read the inventory of a saved provider.",
                "Checks the provider revision and lists models without changing the connection, prices, or enabled services. Requires api.providers.manage.",
                "Returned model IDs and the status of the provider listing.", "Concurrency token of the saved connection under review.")
            .Produces<Inventory>().ProducesApiErrors(400, 401, 403, 404, 409);

        api.MapGroup("/agents").WithTags("Agents").WithApiSection(ApiAccessScopeNames.ReadAgents, ApiAccessScopeNames.WriteAgents)
            .MapGet("/{agentId:guid}/inference-options", AgentOptionsAsync).RequireAvailableAgent()
            .WithName("ListAgentInferenceOptions").WithApiPermission(ApiAccessScopeNames.WriteAgents)
            .DescribeApi("List allowed inference targets for an agent editor.",
                "Requires access to edit the selected agent. Does not return credentials, endpoint URLs or configurations.",
                "Services and models for the requested agent editor operation.")
            .Produces<Option[]>().ProducesApiErrors(400, 401, 403, 404);

        MapMedia("/chat/completions", Op.CompleteChat, "CompleteProviderChat", "Send a text prompt to an approved chat model.");
        MapMedia("/images/analysis", Op.AnalyzeImage, "AnalyzeProviderImage", "Analyze uploaded images.");
        MapMedia("/images/generations", Op.GenerateImage, "GenerateProviderImage", "Generate an image with an enabled model.");
        MapMedia("/images/edits", Op.EditImage, "EditProviderImage", "Edit an uploaded image with an enabled model.");
        MapMedia("/audio/transcriptions", Op.TranscribeSpeech, "TranscribeProviderAudio", "Transcribe a recording.");
        MapMedia("/audio/speech", Op.SynthesizeSpeech, "SynthesizeProviderAudio", "Read text aloud.");
        MapMedia("/audio/realtime-speech", Op.SynthesizeRealtimeSpeech, "SynthesizeRealtimeProviderAudio", "Read text aloud with a Realtime model.");

        void MapMedia(string path, Op operation, string name, string summary) {
            var route = direct.MapPost("/{providerId:guid}" + path,
                ([Description("Local ID of an enabled provider profile.")] Guid providerId, HttpContext context, CancellationToken token) =>
                    InvokeDirectAsync(context, providerId, operation, token))
                .DisableAntiforgery().WithApiPermission(ApiAccessScopeNames.InvokeProviders).WithName(name)
                .DescribeApi(summary, "Requires api.providers.invoke. The exact model must be enabled for this operation. A successful dispatch may incur charges.",
                    $"Result of the authorized {operation} request.", $"Model and input for {operation}. Credentials are resolved by the server.")
                .ProducesApiErrors(400, 401, 403, 404, 409, 413, 415, 422, 429, 502, 503)
                .DescribeApiResponse(422, "The configured policy or provider rejected this inference input.")
                .DescribeApiResponse(502, "The selected inference service failed to complete the request. Check its operation history before retrying.");
            DescribeMedia(route, operation);
        }
    }

    internal static void DescribeMedia(RouteHandlerBuilder route, Op operation) {
        if (operation == Op.CompleteChat) {
            route.Accepts<ChatBody>("application/json").Produces<ProviderTestChatResult>();
        } else if (operation == Op.AnalyzeImage) {
            route.Accepts<ImageEdit>("multipart/form-data").Produces<AnalysisResult>();
        } else if (InferenceServices.IsSpeech(operation)) {
            route.Accepts<SpeechBody>("application/json").Produces<byte[]>(200, "audio/wav", "audio/mpeg");
        } else if (operation == Op.TranscribeSpeech) {
            route.Accepts<RecordingBody>("multipart/form-data").Produces<AgentVoiceTranscriptionApiResponse>();
        } else {
            route.Produces<ImageResult>();
            if (operation == Op.EditImage) {
                route.Accepts<ImageEdit>("multipart/form-data");
            } else {
                route.Accepts<ImageBody>("application/json");
            }
        }
    }

    private static async Task<IResult> AgentOptionsAsync(
        [Description("Agent whose configuration is being edited.")] Guid agentId,
        [Description(Operations)] Op operation,
        IAgentFrameworkWorkspaceService workspace, IProviderRuntimeProfileSource profiles, IInferenceAvailability availability,
        CancellationToken token) {
        await workspace.GetAgentEditorAsync(agentId, token);
        return await OptionsAsync(profiles, availability, operation, false, false, false, false, false, token);
    }

    private static Task<IResult> DirectOptionsAsync(
        [Description(Operations)] Op operation,
        [Description("Show providers trusted for private data only.")] bool? privateOnly,
        [Description("Show targets on the inference host only.")] bool? hostOnly,
        [Description("Require a verified internet-independent target.")] bool? withoutInternet,
        [Description("Require a current successful availability observation.")] bool? readyOnly,
        IProviderRuntimeProfileSource profiles, IInferenceAvailability availability, CancellationToken token) =>
        OptionsAsync(profiles, availability, operation, true, privateOnly == true, hostOnly == true,
            withoutInternet == true, readyOnly == true, token);

    private static async Task<IResult> OptionsAsync(IProviderRuntimeProfileSource profiles, IInferenceAvailability availability,
        Op operation, bool direct, bool privateOnly, bool hostOnly, bool withoutInternet, bool readyOnly, CancellationToken token) {
        if (!InferenceServices.IsInference(operation)) {
            return Results.BadRequest();
        }
        withoutInternet |= availability.Offline;
        readyOnly |= availability.Offline;
        var options = new List<Option>();
        foreach (var provider in await profiles.ListProvidersAsync(token)) {
            if (direct && !Explicit(provider)) {
                continue;
            }
            foreach (var model in InferenceServices.Models(provider, operation)) {
                var voices = InferenceServices.Voices(provider, operation, model);
                var isDefault = model == InferenceServices.DefaultModel(provider, operation);
                if (voices.Count == 0) {
                    AddOption(availability.Inspect(provider, operation, model), []);
                } else {
                    foreach (var group in voices.GroupBy(voice => availability.Inspect(provider, operation, model, voice))) {
                        AddOption(group.Key, group.ToArray());
                    }
                }

                void AddOption(InferenceReadiness observation, IReadOnlyList<string> speakers) {
                    if (observation.Matches(privateOnly, hostOnly, withoutInternet, readyOnly)) {
                        options.Add(new(provider.Id, provider.Name, operation, model, isDefault, speakers, observation));
                    }
                }
            }
        }
        return Results.Ok(options);
    }

    private static bool Explicit(ProviderProfile profile) =>
        profile.Kind == ProviderKind.VoiceHttp || InferenceServices.Read(profile.ConfigurationJson) is not null;

    private static async Task<IResult> CheckAsync([Description("Saved provider profile ID.")] Guid providerId,
        Check check, IProviderRuntimeProfileSource profiles, IInferenceAvailability availability, CancellationToken token) {
        var profile = await profiles.GetProviderAsync(providerId, token);
        if (profile is null) {
            return Results.NotFound();
        }
        if (!InferenceServices.IsInference(check.Operation) || !InferenceServices.Models(profile, check.Operation).Contains(check.Model, StringComparer.Ordinal)) {
            return Results.BadRequest();
        }
        return Results.Ok(await availability.CheckAsync(profile, check.Operation, check.Model, check.Variant, token));
    }

    private static async Task<IResult> DiscoverAsync([Description("Saved provider profile ID.")] Guid providerId, Discovery request,
        Inspector inspector, HttpContext context, CancellationToken token) {
        try {
            var check = await AuthorityAsync(context, ApiAccessScopeNames.ManageProviders, token);
            var inventory = await inspector.InspectAsync(providerId, request.ExpectedConcurrencyToken, check, token);
            await check(token);
            return Results.Ok(new Inventory(inventory.Status.ToString(), inventory.Models.Select(item => item.Id).ToArray(), inventory.CheckedAtUtc,
                inventory.SpeechModels.Select(item => new SpeechInventory(item.Id, item.Voices)).ToArray()));
        } catch (Exception error) when (error is UnauthorizedAccessException or WebCurrentPrincipalDeniedException) {
            return Results.StatusCode(403);
        } catch (InvalidOperationException) {
            return Results.Conflict();
        }
    }

    internal static async Task<Func<CancellationToken, ValueTask>> AuthorityAsync(HttpContext context, string permission, CancellationToken token) {
        var options = context.RequestServices.GetRequiredService<IOptions<ApiAccessOptions>>().Value;
        var principals = context.RequestServices.GetRequiredService<WebCurrentPrincipalResolver>();
        var original = options.Authorization.Enabled ? await principals.ResolveHttpAsync(token) : null;
        return async cancellation => {
            cancellation.ThrowIfCancellationRequested();
            if (!options.Enabled || options.Authorization.Enabled != (original is not null)) {
                throw new UnauthorizedAccessException();
            }
            if (original is not null) {
                var current = await principals.ResolveHttpAsync(cancellation);
                if (current.Stamp != original.Stamp) {
                    throw new UnauthorizedAccessException();
                }
                await principals.RequireScopeAsync(current, permission, permission, cancellation);
            }
        };
    }

    [Description("Single user prompt. Credentials, message roles and runtime settings are server controlled.")]
    private sealed record ChatBody(
        [property: Description("Enabled chat model ID.")] string Model,
        [property: Description("Text prompt, at most 32000 characters.")] string Prompt);

    private static async Task<IResult> InvokeDirectAsync(HttpContext context, Guid providerId, Op operation, CancellationToken token) {
        try {
            var check = await AuthorityAsync(context, ApiAccessScopeNames.InvokeProviders, token);
            return await InvokeMediaAsync(context, providerId, operation, null, null, null, check, token);
        } catch (WebCurrentPrincipalDeniedException) {
            return Results.StatusCode(403);
        }
    }

    internal static Task<IResult> InvokeSharedAsync(HttpContext context, Guid providerProfileId, Op operation, string model,
        string publishedModel, IReadOnlyList<string> allowedVoices, Func<CancellationToken, ValueTask> revalidate, CancellationToken token) =>
        InvokeMediaAsync(context, providerProfileId, operation, model, publishedModel, allowedVoices, revalidate, token);

    private static async Task<IResult> InvokeMediaAsync(HttpContext context, Guid providerId, Op operation, string? actualModel,
        string? publishedModel, IReadOnlyList<string>? speakers, Func<CancellationToken, ValueTask> check, CancellationToken token) {
        try {
            var maximum = operation switch {
                Op.AnalyzeImage or Op.EditImage => 17 * 1024 * 1024,
                Op.TranscribeSpeech => CanDoItAll.AgentFramework.Voice.AgentVoiceInputCapacity.MaximumRequestBytes,
                _ => 256 * 1024
            };
            if (context.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } size) {
                size.MaxRequestBodySize = Math.Min(size.MaxRequestBodySize ?? maximum, maximum);
            }
            var profiles = context.RequestServices.GetRequiredService<IProviderRuntimeProfileSource>();
            var profile = await profiles.GetProviderAsync(providerId, token);
            if (profile is null || !Explicit(profile) || !InferenceServices.Supports(profile, operation)) {
                return Results.NotFound();
            }
            var original = ProviderConfigurationFingerprintFactory.Create(profile);
            async ValueTask Revalidate(CancellationToken cancellation) {
                await check(cancellation);
                var current = await profiles.GetProviderAsync(providerId, cancellation);
                if (current is not { IsEnabled: true } || ProviderConfigurationFingerprintFactory.Create(current) != original) {
                    throw new UnauthorizedAccessException();
                }
            }
            async Task<VoiceTarget> Resolve(string requested, CancellationToken cancellation) {
                var model = actualModel ?? requested;
                if (publishedModel is not null && requested != publishedModel || !InferenceServices.Allows(profile, operation, model)) {
                    throw new UnauthorizedAccessException();
                }
                await Revalidate(cancellation);
                var policy = context.RequestServices.GetRequiredService<IInferenceExecutionPolicy>();
                var voices = InferenceServices.Voices(profile, operation, model);
                var permitted = voices.Where(voice => (speakers is null || speakers.Contains(voice, StringComparer.Ordinal)) &&
                    policy.Allows(profile, operation, model, voice)).ToArray();
                if (voices.Count == 0 ? !policy.Allows(profile, operation, model) : permitted.Length == 0) {
                    throw new UnauthorizedAccessException();
                }
                return new(providerId, model, permitted, Revalidate);
            }
            if (operation == Op.CompleteChat) {
                if (!context.Request.HasJsonContentType() || context.Request.ContentLength is 0 or > 262144) {
                    return Results.BadRequest();
                }
                var input = await context.Request.ReadFromJsonAsync<ChatBody>(ImageJson, token);
                if (input is null || !DecisionModelPolicy.ValidModel(input.Model) ||
                    string.IsNullOrWhiteSpace(input.Prompt) || input.Prompt.Length > 32000) {
                    return Results.BadRequest();
                }
                var target = await Resolve(input.Model, token);
                var service = context.RequestServices.GetRequiredService<CanDoItAll.Modules.AgentFramework.ProviderManagement.IProviderRuntimeAdministrationService>();
                var (approved, denied) = await PromptProtectionApi.AuthorizeProviderAsync(context, new(target.Model,
                    "Answer the user's request.", [], input.Prompt), Guid.CreateVersion7());
                if (denied is not null) {
                    return denied;
                }
                async ValueTask CheckCall(CancellationToken cancellation) {
                    await Revalidate(cancellation);
                    await approved!.RevalidateAsync!(cancellation);
                }
                await CheckCall(token);
                var response = await service.RunProviderTestChatAsync(providerId, approved! with { AuthorizedConfiguration = original, RevalidateAsync = CheckCall }, token);
                await CheckCall(token);
                context.RequestServices.GetRequiredService<IInferenceAvailability>().ObserveSuccess(profile, operation, target.Model);
                return Results.Ok(response);
            }
            return InferenceServices.IsVoice(operation)
                ? await InvokeVoiceAsync(context, operation, Resolve, token)
                : await InvokeImageAsync(context, profile, operation, Resolve, token);
        } catch (Exception error) when (error is UnauthorizedAccessException or WebCurrentPrincipalDeniedException) {
            return Results.StatusCode(403);
        } catch (BadHttpRequestException error) when (error.StatusCode == StatusCodes.Status413PayloadTooLarge) {
            return Results.StatusCode(413);
        } catch (Exception error) when (error is InvalidDataException or JsonException or BadHttpRequestException or FormatException or OverflowException) {
            return Results.BadRequest();
        } catch (Exception error) when (error is HttpRequestException or InvalidOperationException or TimeoutException ||
            error is OperationCanceledException && !token.IsCancellationRequested) {
            context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(nameof(InferenceApi))
                .LogWarning("Inference {Operation} on provider {ProviderId} failed ({Failure})", operation, providerId, error.GetType().Name);
            return Results.StatusCode(502);
        }
    }
}
