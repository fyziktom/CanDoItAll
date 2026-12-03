using CanDoItAll.Processes.Projections;

namespace CanDoItAll.Processes.UI;

public sealed partial class ProcessStepEditorState {
    public IReadOnlyList<ProcessDefinitionArtifactExpectationProjection> RouteArtifacts(ProcessDefinitionStepKey? owner)
        => owner is null || owner == SelectedStepKey ? ArtifactExpectations : ResolveDraft(owner.Value)?.ArtifactExpectations ?? [];

    public string? FieldError {
        get {
            foreach (var outcome in BranchOutcomes) {
                var target = outcome.RouteTarget;
                if (target.Kind == ProcessDefinitionRouteTargetKind.SpecificStep && target.StepKey is null) {
                    return $"Choose a destination step for {outcome.Title}.";
                }
                if (target.StepKey is { } step && !StepEditor.Steps.Any(item => item.StepKey == step)) {
                    return $"The destination step for {outcome.Title} is unavailable.";
                }
                if (target.Kind == ProcessDefinitionRouteTargetKind.WaitForArtifact &&
                    !RouteArtifacts(target.StepKey).Any(item => item.ArtifactKey == target.ArtifactExpectationKey)) {
                    return $"Choose the expected artifact for {outcome.Title}.";
                }
            }
            return null;
        }
    }

    public void ChangeOutcome(ProcessDefinitionBranchOutcomeKey key, Func<ProcessDefinitionBranchOutcomeProjection, ProcessDefinitionBranchOutcomeProjection> change) {
        var index = BranchOutcomes.FindIndex(row => row.OutcomeKey == key);
        if (index >= 0) {
            BranchOutcomes[index] = change(BranchOutcomes[index]);
        }
    }

    public void ChangeArtifact(ProcessDefinitionArtifactExpectationKey key, Func<ProcessDefinitionArtifactExpectationProjection, ProcessDefinitionArtifactExpectationProjection> change) {
        var index = ArtifactExpectations.FindIndex(row => row.ArtifactKey == key);
        if (index >= 0) {
            ArtifactExpectations[index] = change(ArtifactExpectations[index]);
        }
    }

    public void ChangeBinding(ProcessDefinitionStepRoleBindingProjection binding, Func<ProcessDefinitionStepRoleBindingProjection, ProcessDefinitionStepRoleBindingProjection> change) {
        var index = RoleBindings.FindIndex(row => row.RoleKey == binding.RoleKey && row.ResponsibilityKind == binding.ResponsibilityKind);
        if (index >= 0) {
            RoleBindings[index] = change(RoleBindings[index]);
        }
    }
}
