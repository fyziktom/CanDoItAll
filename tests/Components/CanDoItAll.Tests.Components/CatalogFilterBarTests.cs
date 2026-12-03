using Bunit;
using CanDoItAll.AppComponents;
using CanDoItAll.Components.BaseLib;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;

namespace CanDoItAll.Tests.Components.Shell;

public sealed class CatalogFilterBarTests : BunitContext {
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Explicit_search_commits_once_and_cancels_the_typing_delay(bool pressEnter) {
        Services.AddCanDoItAllBaseLib();
        JSInterop.Mode = JSRuntimeMode.Loose;
        var inputReceived = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseInput = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var submissions = 0;
        var cut = Render<CatalogFilterBar>(parameters => parameters
            .Add(bar => bar.SearchLabel, "Search definitions")
            .Add(bar => bar.SearchChanged, async text => {
                inputReceived.SetResult(text);
                await releaseInput.Task;
            })
            .Add(bar => bar.OnSearchSubmit, () => { submissions++; }));

        var typing = cut.InvokeAsync(() => cut.FindComponent<TextInput>().Instance.ValueChanged.InvokeAsync("review"));
        Assert.Equal("review", await inputReceived.Task.WaitAsync(TimeSpan.FromSeconds(5)));
        try {
            if (pressEnter) {
                await cut.Find("input").KeyDownAsync(new KeyboardEventArgs { Key = "Enter" });
            } else {
                await cut.Find("button").ClickAsync();
            }
        } finally {
            releaseInput.TrySetResult();
        }
        await typing;
        Assert.Equal(1, submissions);
    }

    [Fact]
    public async Task Restored_query_cancels_the_pending_search_and_the_next_input_commits_after_typing() {
        Services.AddCanDoItAllBaseLib();
        JSInterop.Mode = JSRuntimeMode.Loose;
        var inputReceived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseInput = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var submissions = 0;
        var cut = Render<CatalogFilterBar>(parameters => parameters
            .Add(bar => bar.SearchLabel, "Search definitions")
            .Add(bar => bar.SearchChanged, async _ => {
                inputReceived.TrySetResult();
                await releaseInput.Task;
            })
            .Add(bar => bar.OnSearchSubmit, () => { submissions++; }));

        var staleInput = cut.InvokeAsync(() => cut.FindComponent<TextInput>().Instance.ValueChanged.InvokeAsync("uncommitted"));
        await inputReceived.Task.WaitAsync(TimeSpan.FromSeconds(5));
        try {
            cut.Render(parameters => parameters.Add(bar => bar.Search, "restored").Add(bar => bar.SearchRevision, 1));
        } finally {
            releaseInput.TrySetResult();
        }
        await staleInput;
        Assert.Equal(0, submissions);

        await cut.InvokeAsync(() => cut.FindComponent<TextInput>().Instance.ValueChanged.InvokeAsync("latest"));
        Assert.Equal(1, submissions);
    }
}
