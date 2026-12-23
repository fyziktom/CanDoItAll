namespace CanDoItAll.AgentFramework.Providers;

public static class ProviderChatDispatch {
    public static async ValueTask<ProviderChatCompletionRequest> PrepareDispatchAsync(
        this ProviderChatCompletionRequest request, IProviderChatDriver driver, CancellationToken token) {
        token.ThrowIfCancellationRequested();
        if (request.RevalidateAsync is null || driver.RevalidatesBeforeSend) {
            return request;
        }

        await request.RevalidateAsync(token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        return request with { RevalidateAsync = null };
    }

    internal static async Task<HttpResponseMessage> SendChatAsync(this ProviderChatCompletionRequest request,
        HttpClient client, HttpRequestMessage message, HttpCompletionOption completion, CancellationToken token) {
        token.ThrowIfCancellationRequested();
        if (request.RevalidateAsync is not null) {
            await request.RevalidateAsync(token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
        }
        request.SharedLease?.HandOff();
        return await client.SendAsync(message, completion, token).ConfigureAwait(false);
    }
}
