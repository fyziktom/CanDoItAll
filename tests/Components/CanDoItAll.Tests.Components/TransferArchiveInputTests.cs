using Bunit;
using CanDoItAll.Web.Components.Collaboration;

namespace CanDoItAll.Tests.Components;

public sealed class TransferArchiveInputTests {
    [Fact]
    public async Task The_picker_accepts_input_only_after_the_browser_is_ready_and_the_form_is_enabled() {
        using var context = new BunitContext();
        var initialize = context.JSInterop.SetupVoid("Blazor._internal.InputFile.init", _ => true);
        var picker = context.Render<TransferArchiveInput>();
        var input = picker.Find("input[type=file]");
        Assert.Single(initialize.Invocations);
        Assert.True(input.HasAttribute("disabled"));
        Assert.Equal(".zip", input.GetAttribute("accept"));

        initialize.SetVoidResult();
        await picker.WaitForAssertionAsync(() => Assert.False(picker.Find("input").HasAttribute("disabled")));
        picker.Render(parameters => parameters.Add(component => component.Disabled, true));
        Assert.True(picker.Find("input").HasAttribute("disabled"));
        picker.Render(parameters => parameters.Add(component => component.Disabled, false));
        Assert.False(picker.Find("input").HasAttribute("disabled"));
        Assert.Single(initialize.Invocations);
    }
}
