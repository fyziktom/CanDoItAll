using CanDoItAll.Processes.Projections;
using CanDoItAll.Processes.Templates;

namespace CanDoItAll.Processes.Application;

public sealed partial class ProcessDefinitionCanvasEditorProjectionService
{
    private const double StepWidth = 256;
    private const double StepHeight = 200;
    private const double BranchWidth = 276;
    private const double BranchHeight = 188;
    private const double RoleWidth = 268;
    private const double RoleHeight = 184;
    private const double ArtifactWidth = 240;
    private const double ArtifactHeight = 180;
    private const double SubprocessWidth = 288;
    private const double SubprocessHeight = 200;
    private const double Margin = 48;
    private const string VersionConflictSummary = "Canvas command was rejected because the definition canvas projection changed before submission.";

    private readonly ProcessTemplatePackLoader templatePackLoader;
    private readonly IProcessProjectionClock clock;
    private readonly ProcessCanvasAuthoringAdapter? authoring;
    private readonly object stateGate = new();
    private readonly Dictionary<ProcessDefinitionCanvasStateKey, ProcessDefinitionCanvasSnapshot> snapshots = [];

    public ProcessDefinitionCanvasEditorProjectionService(IProcessProjectionClock clock)
        : this(new ProcessTemplatePackLoader(), clock)
    {
    }

    public ProcessDefinitionCanvasEditorProjectionService(
        ProcessTemplatePackLoader templatePackLoader,
        IProcessProjectionClock clock,
        ProcessCanvasAuthoringAdapter? authoring = null)
    {
        this.templatePackLoader = templatePackLoader ?? throw new ArgumentNullException(nameof(templatePackLoader));
        this.clock = clock ?? throw new ArgumentNullException(nameof(clock));
        this.authoring = authoring;
    }

    internal void InitializeAuthored(ProcessAuthoringSession session) {
        var summary = templatePackLoader.ProjectDefinition(session.Content.Definition, session.Content.RoleResources);
        var snapshot = CreateTemplateSnapshot(session.Scope, summary, null);
        var restored = ProcessAuthoringCanvasLayout.Restore(snapshot.Nodes, snapshot.Edges, session.Content.References);
        snapshots[ProcessDefinitionCanvasStateKey.From(session.Scope, new(session.Address.DefinitionKey), null)] = snapshot with {
            VersionToken = new(session.Token), Nodes = restored.Nodes, Edges = restored.Edges
        };
    }

    public Task<ProcessDefinitionCanvasEditorProjection> GetCanvasAsync(
        ProcessWorkspaceShellScope scope,
        ProcessDefinitionCatalogItemKey definitionKey,
        CancellationToken cancellationToken = default,
        ProcessProjectionProjectBinding? projectBinding = null)
    {
        if (authoring is not null) {
            return authoring.ReadAsync(scope, definitionKey, cancellationToken);
        }

        cancellationToken.ThrowIfCancellationRequested();
        ValidateScope(scope, projectBinding);

        ProcessDefinitionCanvasEditorProjection projection;
        lock (stateGate)
        {
            var stateKey = ProcessDefinitionCanvasStateKey.From(scope, definitionKey, projectBinding);
            if (snapshots.TryGetValue(stateKey, out var snapshot))
            {
                projection = CreateProjection(snapshot, lastReceipt: null);
            }
            else
            {
                var created = CreateTemplateSnapshot(scope, FindTemplateDefinition(definitionKey), projectBinding);
                snapshots[stateKey] = created;
                projection = CreateProjection(created, lastReceipt: null);
            }
        }

        return Task.FromResult(projection);
    }

    public Task<ProcessDefinitionCanvasCommandResult> ExecuteCommandAsync(
        ProcessDefinitionCanvasCommand command,
        CancellationToken cancellationToken = default,
        ProcessProjectionProjectBinding? projectBinding = null)
    {
        if (authoring is not null) {
            return authoring.ExecuteAsync(command, cancellationToken);
        }

        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(command.Scope);
        ValidateScope(command.Scope, projectBinding);

        ProcessDefinitionCanvasCommandResult result;
        lock (stateGate)
        {
            var stateKey = ProcessDefinitionCanvasStateKey.From(command.Scope, command.DefinitionKey, projectBinding);
            var baseline = snapshots.TryGetValue(stateKey, out var existing)
                ? existing
                : CreateTemplateSnapshot(command.Scope, FindTemplateDefinition(command.DefinitionKey), projectBinding);
            snapshots.TryAdd(stateKey, baseline);
            var observedAtUtc = clock.GetUtcNow();

            if (command.ExpectedVersionToken is not { } expected)
            {
                result = CreateRejectedResult(
                    baseline,
                    command.CommandKind,
                    observedAtUtc,
                    "Canvas command was rejected because the expected definition canvas version is required.");
                return Task.FromResult(result);
            }

            if (expected != baseline.VersionToken)
            {
                result = CreateRejectedResult(
                    baseline,
                    command.CommandKind,
                    observedAtUtc,
                    VersionConflictSummary);
                return Task.FromResult(result);
            }

            if (command.NodeTitle is { } title &&
                (command.CommandKind is not (ProcessDefinitionCanvasCommandKind.AddStep or ProcessDefinitionCanvasCommandKind.AddArtifactExpectation) ||
                 !ProcessDefinitionCanvasCommand.IsValidNodeTitle(title))) {
                return Task.FromResult(CreateRejectedResult(baseline, command.CommandKind, observedAtUtc,
                    $"New step and artifact titles must contain 1–{ProcessDefinitionCanvasCommand.MaxNodeTitleLength} characters on one line."));
            }
            if (command.BindingRoleKey is not null && command.CommandKind != ProcessDefinitionCanvasCommandKind.AddRoleBinding) {
                return Task.FromResult(CreateRejectedResult(baseline, command.CommandKind, observedAtUtc,
                    "A binding role can only be specified when adding a role binding."));
            }

            result = command.CommandKind switch
            {
                ProcessDefinitionCanvasCommandKind.MoveNodes => ExecuteMoveNodes(stateKey, baseline, command, observedAtUtc),
                ProcessDefinitionCanvasCommandKind.AddStep => ExecuteAddStep(stateKey, baseline, command, observedAtUtc),
                ProcessDefinitionCanvasCommandKind.AddBranchRouter => ExecuteAddBranchRouter(stateKey, baseline, command, observedAtUtc),
                ProcessDefinitionCanvasCommandKind.AddRoleBinding => ExecuteAddRoleBinding(stateKey, baseline, command, observedAtUtc),
                ProcessDefinitionCanvasCommandKind.AddArtifactExpectation => ExecuteAddArtifactExpectation(stateKey, baseline, command, observedAtUtc),
                ProcessDefinitionCanvasCommandKind.AddSubprocessBoundary => ExecuteAddSubprocessBoundary(stateKey, baseline, command, observedAtUtc),
                ProcessDefinitionCanvasCommandKind.CloneArtifactReference => ExecuteCloneArtifactReference(stateKey, baseline, command, observedAtUtc),
                ProcessDefinitionCanvasCommandKind.CloneRoleReference => ExecuteCloneRoleReference(stateKey, baseline, command, observedAtUtc),
                ProcessDefinitionCanvasCommandKind.Recompose => ExecuteRecompose(stateKey, baseline, command, observedAtUtc),
                _ => throw new ArgumentOutOfRangeException(nameof(command), command.CommandKind, "Unknown definition canvas command.")
            };
        }

        return Task.FromResult(result);
    }
}
