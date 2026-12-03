using Bunit;
using CanDoItAll.Components.BaseLib;
using CanDoItAll.Components.OverlayLib;
using CanDoItAll.Editing.UI;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace CanDoItAll.Tests.Components;

public sealed class NodeSettingsWindowsTests : BunitContext {
    public NodeSettingsWindowsTests() {
        Services.AddCanDoItAllBaseLib();
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    [Fact]
    public async Task Open_restores_the_same_window_and_keeps_its_form_and_geometry() {
        var focus = JSInterop.SetupModule("./_content/CanDoItAll.AppComponents.NodeSettings/nodeSettingsFocus.js");
        focus.Mode = JSRuntimeMode.Loose;
        var windows = new NodeSettingsWindowSet<int>();
        var cut = RenderWindows(windows);
        await cut.InvokeAsync(() => windows.Open(1));
        var original = Assert.Single(cut.FindComponents<OverlayWindow>()).Instance;
        await cut.InvokeAsync(() => original.OnGeometryChanged(32, 40, 390, 310));
        await cut.Find("button[aria-label='Minimize window']").ClickAsync(new());
        Assert.True(original.State.IsMinimized);
        Assert.NotNull(cut.Find("[hidden] input"));

        await cut.InvokeAsync(() => windows.Open(2));
        var second = cut.FindComponents<OverlayWindow>()[1].Instance;
        Assert.NotEqual(original.WindowId, second.WindowId);
        Assert.Equal("top-right", original.DefaultPlacement);
        Assert.Equal("top-left", second.DefaultPlacement);

        await cut.InvokeAsync(() => windows.Open(1));
        Assert.Equal(2, windows.Count);
        Assert.Same(original, cut.FindComponents<OverlayWindow>()[0].Instance);
        Assert.False(original.State.IsMinimized);
        Assert.Equal(32d, original.State.Left);
        Assert.Equal(390d, original.State.Width);
        Assert.Empty(cut.FindAll("[hidden] input"));
        Assert.Equal(new[] { original.WindowId, second.WindowId, original.WindowId },
            focus.Invocations["focusWindow"].Select(call => (string?)call.Arguments[1]));
    }

    [Fact]
    public async Task Close_retires_only_the_addressed_window_and_old_callbacks_cannot_close_a_replacement() {
        var windows = new NodeSettingsWindowSet<int>();
        var closed = new List<int>();
        windows.Open(1);
        windows.Open(2);
        var cut = RenderWindows(windows, closed);
        var obsolete = cut.FindComponents<OverlayWindow>()[0].Instance.StateChanged;
        await cut.Find("[data-testid='window-1'] button[aria-label='Close Step 1']").ClickAsync(new());
        Assert.False(windows.Contains(1));
        Assert.True(windows.Contains(2));
        await cut.InvokeAsync(() => windows.Open(1));
        await cut.InvokeAsync(() => obsolete.InvokeAsync(new OverlayWindowState { IsVisible = false }));
        Assert.Equal(2, windows.Count);
        await cut.Find("[data-testid='window-2'] button[aria-label='Close Step 2']").ClickAsync(new());
        Assert.Equal([1, 2], closed);
        Assert.True(windows.Contains(1));
        Assert.False(windows.Contains(2));
    }

    [Fact]
    public async Task Different_scopes_can_reuse_the_same_key_and_retire_only_their_own_windows() {
        var first = new NodeSettingsWindowSet<int>();
        var second = new NodeSettingsWindowSet<int>();
        first.Open(1);
        first.Open(2);
        second.Open(1);
        var firstView = RenderWindows(first);
        var secondView = RenderWindows(second);
        var secondId = Assert.Single(secondView.FindComponents<OverlayWindow>()).Instance.WindowId;
        Assert.DoesNotContain(firstView.FindComponents<OverlayWindow>(), window => window.Instance.WindowId == secondId);
        await firstView.InvokeAsync(() => first.Retain(key => key == 2));
        Assert.Single(firstView.FindComponents<OverlayWindow>());
        Assert.False(first.Contains(1));
        await firstView.InvokeAsync(first.Clear);
        Assert.Empty(firstView.FindComponents<OverlayWindow>());
        Assert.True(second.Contains(1));
    }

    private IRenderedComponent<NodeSettingsWindows<int>> RenderWindows(NodeSettingsWindowSet<int> windows, List<int>? closed = null) {
        RenderFragment<int> content = key => builder => {
            builder.OpenElement(0, "input");
            builder.AddAttribute(1, "value", key.ToString(System.Globalization.CultureInfo.InvariantCulture));
            builder.CloseElement();
        };
        return Render<NodeSettingsWindows<int>>(parameters => parameters
            .Add(component => component.Windows, windows)
            .Add(component => component.Title, key => $"Step {key}")
            .Add(component => component.WindowTestId, key => $"window-{key}")
            .Add(component => component.Content, content)
            .Add(component => component.Closed, key => closed?.Add(key)));
    }
}
