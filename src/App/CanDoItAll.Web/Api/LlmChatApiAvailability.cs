using CanDoItAll.AgentFramework.Llm.SimpleChats.Ports;
using CanDoItAll.Modules.AgentFramework;

namespace CanDoItAll.Web.Api;

internal static class LlmChatApiAvailability {
    public static async ValueTask<object?> RequireOrdinaryConversationAsync(EndpointFilterInvocationContext context,
        EndpointFilterDelegate next) {
        var http = context.HttpContext;
        var conversation = RouteId("conversationId");
        var operation = RouteId("operationId");
        if ((conversation.HasValue || operation.HasValue) &&
            await http.RequestServices.GetRequiredService<ILlmChatConversationOwnership>()
                .HasPrivateOwnerAsync(conversation, operation, http.RequestAborted)) {
            return LlmChatApiResults.UnavailableConversation(operation);
        }
        object? result;
        try {
            result = await next(context);
        } catch (UnauthorizedAccessException) when (!http.Response.HasStarted) {
            return LlmChatApiResults.UnavailableConversation(operation);
        }
        if (!http.Response.HasStarted) {
            await ApiStreamAuthorization.EnsureActiveAsync(http, http.RequestAborted);
        }
        return result;

        Guid? RouteId(string key) =>
            Guid.TryParse(http.Request.RouteValues[key]?.ToString(), out var id) && id != Guid.Empty ? id : null;
    }

    public static async ValueTask<object?> RequireAvailableDefinitionAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next) {
        var request = context.HttpContext;
        if (request.Request.RouteValues.TryGetValue("definitionId", out var routeId) &&
            Guid.TryParse(routeId?.ToString(), out var id) && id != Guid.Empty) {
            var publications = request.RequestServices.GetRequiredService<RemoteTemplatePublicationStore>();
            if (!await publications.IsApiAvailableAsync(RemoteTemplateKind.SimpleChat, id, request.RequestAborted)) {
                return LlmChatApiResults.UnavailableDefinition();
            }
        }
        return await next(context);
    }
}
