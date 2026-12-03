using CanDoItAll.Editing.UI;
using CanDoItAll.Processes.Projections;

namespace CanDoItAll.Processes.UI;

public enum ProcessNodeSettingsSection {
    Details, Operations, Contracts, Roles, Routes, Artifacts, Subprocess
}

public sealed record ProcessNodeSettingsTarget(
    ProcessDefinitionCanvasNodeKind Kind, ProcessDefinitionStepKey? Step, ProcessDefinitionRoleKey? Role,
    ProcessDefinitionArtifactExpectationKey? Artifact) {
    public static ProcessNodeSettingsTarget? Resolve(ProcessDefinitionCanvasEditorNodeProjection node) {
        var step = node.ReferenceOwnerStepKey ?? node.StepKey;
        return node.Kind switch {
            ProcessDefinitionCanvasNodeKind.Role when node.RoleKey.HasValue => new(node.Kind, null, node.RoleKey, null),
            ProcessDefinitionCanvasNodeKind.Artifact when step.HasValue && !string.IsNullOrWhiteSpace(node.ArtifactKey)
                => new(node.Kind, step, null, new ProcessDefinitionArtifactExpectationKey(node.ArtifactKey)),
            ProcessDefinitionCanvasNodeKind.Step or ProcessDefinitionCanvasNodeKind.BranchRouter or ProcessDefinitionCanvasNodeKind.SubprocessBoundary
                when step.HasValue => new(node.Kind, step, null, null),
            _ => null
        };
    }

    public ProcessNodeSettingsSection InitialSection => Kind switch {
        ProcessDefinitionCanvasNodeKind.BranchRouter => ProcessNodeSettingsSection.Routes,
        ProcessDefinitionCanvasNodeKind.Artifact => ProcessNodeSettingsSection.Artifacts,
        ProcessDefinitionCanvasNodeKind.SubprocessBoundary => ProcessNodeSettingsSection.Subprocess,
        _ => ProcessNodeSettingsSection.Details
    };
}

public sealed class ProcessNodeSettingsState {
    public NodeSettingsWindowSet<ProcessDefinitionCanvasNodeKey> Windows { get; } = new();
    private readonly Dictionary<ProcessDefinitionCanvasNodeKey, ProcessNodeSettingsTarget> targets = [];
    private readonly Dictionary<ProcessDefinitionCanvasNodeKey, ProcessNodeSettingsSection> sections = [];
    private readonly Dictionary<ProcessDefinitionStepKey, ProcessStepEditorState> steps = [];
    private readonly Dictionary<ProcessDefinitionRoleKey, ProcessRoleEditorState> roles = [];
    private (ProcessWorkspaceShellScope Scope, ProcessDefinitionCatalogItemKey Definition)? owner;
    public ProcessNodeSettingsTarget Target(ProcessDefinitionCanvasNodeKey key) => targets[key];
    public ProcessNodeSettingsSection Section(ProcessDefinitionCanvasNodeKey key) => sections[key];
    public void SetSection(ProcessDefinitionCanvasNodeKey key, ProcessNodeSettingsSection section) => sections[key] = section;
    public ProcessStepEditorState Step(ProcessDefinitionStepKey key) => steps[key];
    public ProcessRoleEditorState Role(ProcessDefinitionRoleKey key) => roles[key];
    public bool TryGetRole(ProcessDefinitionRoleKey key, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out ProcessRoleEditorState? state)
        => roles.TryGetValue(key, out state);

    public void Open(ProcessDefinitionCanvasEditorNodeProjection node, ProcessDefinitionEditorProjection editor, ProcessWorkspaceShellScope scope) {
        Bind(scope, editor.DefinitionKey);
        var target = ProcessNodeSettingsTarget.Resolve(node);
        if (target is null || !Exists(target, editor)) {
            return;
        }
        if (target.Step is { } step && !steps.ContainsKey(step)) {
            var state = new ProcessStepEditorState { Scope = scope, StepEditor = editor.StepEditor!, RoleOptions = editor.RoleEditor?.Roles ?? [], RebaseUnchangedStep = true };
            state.Observe();
            state.SelectStep(step);
            steps.Add(step, state);
        }
        if (target.Role is { } role && !roles.ContainsKey(role)) {
            var state = new ProcessRoleEditorState { Scope = scope, RoleEditor = editor.RoleEditor!, PinnedToRole = true };
            state.Observe();
            state.SelectRole(role);
            roles.Add(role, state);
        }
        targets[node.NodeKey] = target;
        if (!Windows.Contains(node.NodeKey)) {
            sections[node.NodeKey] = target.InitialSection;
        }
        Windows.Open(node.NodeKey);
    }

    public void Reconcile(ProcessDefinitionEditorProjection editor, ProcessWorkspaceShellScope scope) {
        Bind(scope, editor.DefinitionKey);
        if (editor.Canvas is null) {
            return;
        }
        var current = editor.Canvas.Nodes.ToDictionary(node => node.NodeKey, ProcessNodeSettingsTarget.Resolve);
        foreach (var (key, target) in targets.ToArray()) {
            if (current.GetValueOrDefault(key) != target || !Exists(target, editor)) {
                Windows.Close(key);
                targets.Remove(key);
                sections.Remove(key);
            }
        }
        if (editor.StepEditor is { } stepEditor) {
            foreach (var (key, state) in steps.ToArray()) {
                if (stepEditor.StepDrafts.Any(draft => draft.Basic.StepKey == key)) {
                    state.StepEditor = stepEditor;
                    state.RoleOptions = editor.RoleEditor?.Roles ?? [];
                    state.Observe();
                } else {
                    steps.Remove(key);
                }
            }
        }
        if (editor.RoleEditor is { } roleEditor) {
            foreach (var (key, state) in roles.ToArray()) {
                if (roleEditor.Roles.Any(role => role.RoleKey == key)) {
                    state.RoleEditor = roleEditor;
                    state.Observe();
                } else {
                    roles.Remove(key);
                }
            }
        }
    }

    public void Accept(ProcessDefinitionStepKey key, ProcessDefinitionStepEditorProjection projection) => steps.GetValueOrDefault(key)?.Accept(projection);
    public void Report(ProcessDefinitionStepKey key, ProcessDefinitionStepCommandReceipt receipt) {
        if (steps.TryGetValue(key, out var state)) {
            state.CommandNotice = $"{receipt.Status}: {receipt.Summary}";
        }
    }
    public void Accept(ProcessDefinitionRoleKey key, ProcessDefinitionRoleEditorProjection projection) => roles.GetValueOrDefault(key)?.Accept(projection);
    public void Report(ProcessDefinitionRoleKey key, ProcessDefinitionRoleCommandReceipt receipt) {
        if (roles.TryGetValue(key, out var state) && state.IsSubmitting) {
            state.CommandNotice = $"{receipt.Status}: {receipt.Summary}";
        }
    }

    public void DetachCommands() {
        foreach (var state in steps.Values) {
            state.ExecuteCommand = default;
        }
        foreach (var state in roles.Values) {
            state.ExecuteCommand = default;
        }
    }

    private void Bind(ProcessWorkspaceShellScope scope, ProcessDefinitionCatalogItemKey definition) {
        if (owner == (scope, definition)) {
            return;
        }
        Windows.Clear();
        steps.Clear();
        roles.Clear();
        sections.Clear();
        targets.Clear();
        owner = (scope, definition);
    }

    internal static bool Exists(ProcessNodeSettingsTarget target, ProcessDefinitionEditorProjection editor) {
        if (target.Role is { } role) {
            return editor.RoleEditor?.Roles.Any(item => item.RoleKey == role) == true;
        }
        var step = editor.StepEditor?.StepDrafts.FirstOrDefault(item => item.Basic.StepKey == target.Step);
        return step is not null && (target.Artifact is null || step.ArtifactExpectations.Any(item => item.ArtifactKey == target.Artifact));
    }
}
