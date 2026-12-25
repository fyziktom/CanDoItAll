using CanDoItAll.AgentFramework.Models;
using CanDoItAll.SharedKernel;

namespace CanDoItAll.Web.Api;

internal static partial class InferenceApi {
    internal static async ValueTask<(VoiceTarget Target, IResult? Rejection)> InspectMediaAsync(HttpContext context,
        VoiceTarget target, string text, bool attachments, CancellationToken token) {
        await target.Revalidate(token);
        var channel = context.Request.Path.StartsWithSegments(SharedMediaRoute.Route)
            ? PromptChannel.ProviderRelay : PromptChannel.ProviderTest;
        var firewall = context.RequestServices.GetRequiredService<IPromptFirewall>();
        var permission = await firewall.AuthorizeAsync(channel, () => new(channel, text, HasAttachments: attachments) {
            OperationId = Guid.CreateVersion7(),
            Credential = ProviderHistoryRequestContext.Caller(context).ToPromptCredential(),
            RevalidateAsync = target.Revalidate
        }, token);
        var decision = permission.Inspection;
        if (!decision.Allowed) {
            return (target, PromptProtectionApi.Failure(decision.StatusCode, decision.Code, decision.Message));
        }
        async ValueTask Revalidate(CancellationToken cancellation) {
            await target.Revalidate(cancellation);
            await permission.RequireCurrentAsync(cancellation);
        }
        await Revalidate(token);
        return (target with { Revalidate = Revalidate }, null);
    }
}
