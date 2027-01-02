using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace CanDoItAll.Collaboration.UI;

public sealed class ConversationListPosition {
    private (string? Element, Guid Key) mounted;

    public async Task RestoreAsync(IJSRuntime js, ElementReference element, Guid key, int? capacity = null) {
        if (key == Guid.Empty || element.Id is null || mounted == (element.Id, key)) {
            return;
        }
        mounted = (element.Id, key);
        try {
            await using var module = await js.InvokeAsync<IJSObjectReference>("import", "./_content/CanDoItAll.Collaboration.UI/listPosition.js");
            if (mounted == (element.Id, key)) {
                await module.InvokeVoidAsync("restore", element, key.ToString("N"), capacity);
            }
        } catch (JSDisconnectedException) {
            if (mounted == (element.Id, key)) {
                mounted = default;
            }
        }
    }
}
