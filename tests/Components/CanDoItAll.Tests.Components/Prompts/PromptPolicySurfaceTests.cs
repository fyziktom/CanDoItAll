using Bunit;
using CanDoItAll.Components.BaseLib;
using CanDoItAll.Modules.Prompts;
using CanDoItAll.Prompts.UI.Gallery;
using CanDoItAll.SharedKernel;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace CanDoItAll.Tests.Components.Prompts;

public sealed class PromptPolicySurfaceTests {
    [Fact]
    public void Output_editor_filters_channels_and_detectors_and_requires_confirmation_when_removing_a_live_rule() {
        using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddCanDoItAllBaseLib();
        var output = new PromptRule("Protect replies", [PromptChannel.SimpleChat], PromptProtection.Enforce);
        var editor = new PromptPolicyEditor(new(1, true, "Test", [], "operator", default) { OutputRules = [output] }) {
            InspectOutput = true, Reason = "Replace", Confirm = true
        };
        var cut = context.Render<PromptPolicySurface>(parameters => parameters
            .Add(component => component.Editor, editor)
            .Add(component => component.Add, EventCallback.Empty)
            .Add(component => component.Targets, EventCallback.Empty)
            .Add(component => component.Simulate, EventCallback.Empty)
            .Add(component => component.Publish, EventCallback.Empty)
            .Add(component => component.Train, EventCallback.Empty)
            .Add(component => component.Refresh, EventCallback.Empty));
        var channels = cut.Find("[data-testid='policy-channel']").TextContent;
        Assert.Contains(nameof(PromptChannel.SpeechSynthesis), channels);
        Assert.DoesNotContain(nameof(PromptChannel.Workflow), channels);
        var detectors = cut.Find("[data-testid='policy-detector']").TextContent;
        Assert.Contains(nameof(PromptDetector.Pattern), detectors);
        Assert.DoesNotContain(nameof(PromptDetector.Decision), detectors);
        Assert.Empty(cut.FindAll("[data-testid='policy-remove-output']"));
        cut.FindAll("button").Single(item => item.TextContent.Trim() == "Remove").Click();
        Assert.Empty(editor.OutputRules);
        Assert.False(editor.ReadyToPublish);
        Assert.NotNull(cut.Find("[data-testid='policy-remove-output']"));
    }
}
