using Bunit;
using CanDoItAll.Components.BaseLib;
using CanDoItAll.Processes.Projections;
using CanDoItAll.Processes.UI;
using CanDoItAll.Processes.UiSandbox;
using Microsoft.Extensions.DependencyInjection;

namespace CanDoItAll.Tests.Components.ProcessesUI;

public sealed class ProcessStepFieldTests {
    [Fact]
    public void An_artifact_wait_requires_an_artifact_from_the_chosen_producer() {
        using var context = new BunitContext();
        context.Services.AddCanDoItAllBaseLib();
        var state = CreateState();
        var form = context.Render<ProcessStepRouteFields>(p => p.Add(c => c.State, state));
        form.Find("select").Change(nameof(ProcessDefinitionRouteTargetKind.WaitForArtifact));
        Assert.Contains("expected artifact", state.FieldError, StringComparison.OrdinalIgnoreCase);
        var artifact = state.ArtifactExpectations.First();
        var pickers = form.FindComponents<SelectInput<string>>();
        pickers.Last().Find("select").Change(artifact.ArtifactKey.Value);
        Assert.Null(state.FieldError);
        var draft = state.CreateDraft();
        Assert.Equal(artifact.ArtifactKey, draft.BranchOutcomes[0].RouteTarget.ArtifactExpectationKey);
        form.Find("select").Change(nameof(ProcessDefinitionRouteTargetKind.SpecificStep));
        Assert.Null(state.CreateDraft().BranchOutcomes[0].RouteTarget.ArtifactExpectationKey);
        Assert.Contains("destination step", state.FieldError, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void An_artifact_address_opens_only_its_own_fields_and_preserves_its_other_values() {
        using var context = new BunitContext();
        context.Services.AddCanDoItAllBaseLib();
        var state = CreateState();
        var original = state.ArtifactExpectations.First();
        var second = original with { ArtifactKey = new("other"), Title = "Other artifact" };
        state.ArtifactExpectations.Add(second);
        var form = context.Render<ProcessStepArtifactFields>(p => p.Add(c => c.State, state).Add(c => c.ArtifactKey, second.ArtifactKey));
        Assert.Empty(form.FindAll($"[data-testid='{ProcessStepEditorState.BuildArtifactTitleTestId(original.ArtifactKey)}']"));
        form.Find($"[data-testid='{ProcessStepEditorState.BuildArtifactTitleTestId(second.ArtifactKey)}']").Input("Changed output");
        Assert.Equal(original, state.ArtifactExpectations[0]);
        Assert.Equal(second with { Title = "Changed output" }, state.CreateDraft().ArtifactExpectations[1]);
    }

    private static ProcessStepEditorState CreateState() {
        ProcessStepEditorState state = new() { Scope = ProcessWorkspaceShellScope.Global, StepEditor = ProcessScenarioData.CreateStepEditor(new("blazor-app-delivery")) };
        state.Observe();
        return state;
    }
}
