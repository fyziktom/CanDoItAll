using CanDoItAll.Modules.Prompts;
using CanDoItAll.Prompts.UI.Gallery;
using CanDoItAll.SharedKernel;

namespace CanDoItAll.Tests.Unit.Prompts;

public sealed class PromptPolicyEditorTests {
    private static readonly PromptRule Output = new("reply", [PromptChannel.SimpleChat], PromptProtection.Enforce);
    private static readonly PromptPolicy Active = new(7, true, "Published", [], "operator", default) { OutputRules = [Output] };

    [Fact]
    public void Editing_the_input_keeps_the_output_and_rejects_duplicate_names_without_mutating_the_draft() {
        var editor = new PromptPolicyEditor(Active) { Name = "request", Channel = PromptChannel.Decision };
        editor.Add(PromptFirewall.Validate);
        var draft = editor.Draft();
        Assert.Equal(7, draft.ExpectedRevision);
        Assert.Equal("request", Assert.Single(draft.Rules).Name);
        Assert.Same(Output, Assert.Single(draft.OutputRules!));
        Assert.False(editor.RemovingOutput);
        editor.Name = "reply";
        Assert.Throws<PromptPolicyInvalid>(() => editor.Add(PromptFirewall.Validate));
        Assert.Single(editor.Rules);
        Assert.Same(Output, Assert.Single(editor.OutputRules));
        editor.Remove(Assert.Single(editor.Rules));
        Assert.Empty(editor.Rules);
        Assert.Same(Output, Assert.Single(editor.Draft().OutputRules!));
        Assert.Single(draft.Rules);
    }

    [Fact]
    public void Removal_and_restoration_require_a_fresh_confirmation_before_deleting_published_output_rules() {
        var editor = new PromptPolicyEditor(Active) { Reason = "Retire", Confirm = true };
        Assert.True(editor.ReadyToPublish);
        editor.Remove(Output);
        Assert.Empty(editor.Draft().OutputRules!);
        Assert.True(editor.RemovingOutput);
        Assert.False(editor.Confirm);
        editor.Confirm = true;
        Assert.False(editor.ReadyToPublish);
        editor.ConfirmRemoval = true;
        Assert.True(editor.ReadyToPublish);
        editor.Restore(Active);
        Assert.False(editor.RemovingOutput);
        Assert.False(editor.ConfirmRemoval);
        Assert.Same(Output, Assert.Single(editor.OutputRules));
        editor.Restore(PromptPolicy.Initial);
        Assert.True(editor.RemovingOutput);
        Assert.False(editor.ReadyToPublish);
        Assert.Empty(editor.Draft().OutputRules!);
    }

    [Fact]
    public void Switching_to_output_only_offers_supported_local_methods_and_never_carries_private_scope_into_the_projection() {
        var agent = Guid.NewGuid();
        var editor = new PromptPolicyEditor(PromptPolicy.Initial) {
            Channel = PromptChannel.AgentChat, Agent = agent.ToString(), Detector = PromptDetector.Decision,
            HasAttachments = true, Name = "spoken", Sample = "Read a public note."
        };
        Assert.Null(editor.Draft().OutputRules);
        Assert.False(editor.ChannelAvailable(PromptChannel.SpeechSynthesis));
        editor.InspectOutput = true;
        Assert.Equal(PromptChannel.SimpleChat, editor.Channel);
        Assert.Equal(PromptDetector.Pattern, editor.Detector);
        Assert.True(editor.ChannelAvailable(PromptChannel.SpeechSynthesis));
        Assert.False(editor.ChannelAvailable(PromptChannel.AgentChat));
        editor.Channel = PromptChannel.SpeechSynthesis;
        editor.Add(PromptFirewall.Validate);
        Assert.Equal(PromptOutputKind.SpeechText, editor.SimulationKind);
        Assert.Null(editor.Input().AgentId);
        Assert.False(editor.Input().HasAttachments);
        Assert.Null(Assert.Single(editor.OutputRules).AgentId);
        Assert.Empty(editor.Rules);
        editor.InspectOutput = false;
        Assert.Null(editor.SimulationKind);
        Assert.Equal(agent, editor.Input().AgentId);
        Assert.True(editor.Input().HasAttachments);
    }
}
