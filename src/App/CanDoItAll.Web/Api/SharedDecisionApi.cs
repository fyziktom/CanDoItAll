using System.Text.Json;
using System.Text.Json.Serialization;
using CanDoItAll.AgentFramework.Llm.Abstractions;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Providers;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;

namespace CanDoItAll.Web.Api;

internal static class SharedDecisionApi {
    internal sealed record Admission(Guid RequestId, string PublishedModel, DecisionModelBinding Binding,
        Func<CancellationToken, ValueTask> Revalidate);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) {
        AllowDuplicateProperties = false,
        PropertyNameCaseInsensitive = false,
        NumberHandling = JsonNumberHandling.Strict,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        MaxDepth = 12
    };

    internal static void Describe(RouteHandlerBuilder route) =>
        route.WithMetadata(new RequestSizeLimitAttribute(SharedDecisionRequest.MaximumBytes))
            .Accepts<SharedDecisionRequest>("application/json").Produces<SharedDecisionResponse>();

    internal static async Task<IResult> InvokeAsync(HttpContext context, Guid providerId, string model, string publishedModel,
        Func<CancellationToken, ValueTask> revalidate, CancellationToken token) {
        if (!context.Request.HasJsonContentType()) {
            return Results.StatusCode(415);
        }
        if (context.Request.ContentLength > SharedDecisionRequest.MaximumBytes) {
            return Results.StatusCode(413);
        }
        if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } size) {
            size.MaxRequestBodySize = Math.Min(size.MaxRequestBodySize ?? SharedDecisionRequest.MaximumBytes, SharedDecisionRequest.MaximumBytes);
        }
        var profiles = context.RequestServices.GetRequiredService<IProviderRuntimeProfileSource>();
        var provider = await profiles.GetProviderAsync(providerId, token);
        if (provider is null || DecisionModelPolicy.PublishedBinding(provider, model) is not { } binding ||
            !context.RequestServices.GetRequiredService<IInferenceExecutionPolicy>().Allows(provider, AgentProviderOperationKind.Decide, model)) {
            return Results.Conflict();
        }
        SharedDecisionRequest? body;
        try {
            body = await context.Request.ReadFromJsonAsync<SharedDecisionRequest>(Json, token);
        } catch (BadHttpRequestException error) when (error.StatusCode == StatusCodes.Status413PayloadTooLarge) {
            return Results.StatusCode(413);
        } catch (Exception error) when (error is JsonException or BadHttpRequestException or InvalidDataException) {
            return Results.BadRequest();
        }
        if (body is null || body.RequestId == Guid.Empty || body.Model != publishedModel || body.Protocol != binding.Protocol ||
            string.IsNullOrWhiteSpace(body.Input) || body.Input.Length > SharedDecisionRequest.MaximumInput) {
            return Results.BadRequest();
        }
        await revalidate(token);
        var request = new DecisionApiRequest(new(providerId, model, binding.Protocol), body.Input, body.Questions,
            body.Instructions, AllowExternal: !binding.LocalOnly);
        return await DecisionHttpExecution.ExecuteRequestAsync(request, context, null,
            context.RequestServices.GetRequiredService<WebCurrentPrincipalResolver>(),
            context.RequestServices.GetRequiredService<IDecisionInvocationPort>(), token,
            new(body.RequestId, publishedModel, binding, revalidate));
    }
}
