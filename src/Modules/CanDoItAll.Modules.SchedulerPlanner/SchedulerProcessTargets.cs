using System.Text.Json;
using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Workflows.Abstractions;
using CanDoItAll.Processes.Abstractions;
using CanDoItAll.Processes.Application;
using CanDoItAll.Processes.Builder;
using CanDoItAll.Processes.Projections;
using CanDoItAll.Processes.Runtime;

namespace CanDoItAll.Modules.SchedulerPlanner;

internal sealed record SchedulerProcessInput(int Version, SchedulerProcessOptions Options, ProcessLaunchAuthority Authority,
    Dictionary<string, string> Variables) {
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private const string FormatName = "scheduler-process-launch";
    public string Format => FormatName;

    internal string Serialize() => JsonSerializer.Serialize(this, Json);

    internal static SchedulerProcessInput? Read(string input) {
        using var document = JsonDocument.Parse(string.IsNullOrWhiteSpace(input) ? "{}" : input);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("format", out var format) ||
            format.ValueKind != JsonValueKind.String || format.GetString() != FormatName) {
            return null;
        }
        if (!root.TryGetProperty("version", out var version) || version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out var value) || value != 1) {
            throw new SchedulerPlanValidationException("Unsupported saved process schedule version.");
        }
        var saved = root.Deserialize<SchedulerProcessInput>(Json);
        if (saved?.Options is null || saved.Variables is null || saved.Authority?.Principal is not ProcessLaunchPrincipal.LocalOperator { Surface: ProcessLaunchOperatorSurface.UserInterface } ||
            saved.Authority.ProjectAdmission?.ProjectId != saved.Options.ProjectId || !Enum.IsDefined(saved.Options.StaffingMode)) {
            throw new SchedulerPlanValidationException("The process schedule is missing its original operator or project scope.");
        }
        return saved;
    }

    internal static string EditorInput(SchedulerPlan plan) => plan.TargetKind == SchedulerPlanTargetKind.Process && Read(plan.InputJson) is { } saved
        ? JsonSerializer.Serialize(saved.Variables, Json) : plan.InputJson;

    internal static Dictionary<string, string> VariablesFrom(string input) {
        using var document = JsonDocument.Parse(string.IsNullOrWhiteSpace(input) ? "{}" : input);
        if (document.RootElement.ValueKind != JsonValueKind.Object) {
            throw new SchedulerPlanValidationException("Process inputs must be a JSON object containing text values.");
        }
        var variables = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in document.RootElement.EnumerateObject()) {
            var key = entry.Name.Trim();
            if (key.Length == 0 || entry.Value.ValueKind != JsonValueKind.String || !variables.TryAdd(key, entry.Value.GetString()!)) {
                throw new SchedulerPlanValidationException("Each process input must have a unique name and a text value.");
            }
        }
        if (variables.ContainsKey(ProcessRuntimeLaunchVariables.ProjectId) || variables.ContainsKey(ProcessRuntimeLaunchVariables.ProjectNodeId) ||
            variables.ContainsKey(ProcessRuntimeLaunchVariables.ParentProcessRunId) || variables.ContainsKey(ProcessRuntimeLaunchVariables.ParentProcessStepId)) {
            throw new SchedulerPlanValidationException("A scheduled process takes its project scope from the schedule and starts a root run.");
        }
        return variables;
    }
}

public sealed class SchedulerProcessTargets(ProcessDefinitionCatalogProjectionService catalog, ProcessLaunchApplicationService launcher,
    IProcessLaunchOperatorAuthoritySource operators, IProcessLaunchAuthorityPolicy authorities, IProcessPreparedLaunchStore preparations,
    ProcessTeamHistory history, IWorkflowScheduledAuthorityPolicy schedules, IProjectStructureRuntimeGateway projects) {
    public async Task<SchedulerProcessChoices> ChoicesAsync(Guid targetId, Guid? projectId, SchedulerTeamCursor? cursor, CancellationToken token) {
        var caller = await operators.CaptureUserInterfaceAsync(projectId, token);
        var page = await history.ListAsync(new(targetId), projectId, caller.ProjectAdmission,
            cursor is null ? null : new(cursor.EndedAtUtc, new(cursor.RunId)), token);
        var scopes = await projects.ListProjectsAsync(token);
        var targets = await ListAsync(projectId, token);
        await authorities.RequireCurrentAsync(caller, token);
        return new(scopes.Select(project => new SchedulerProcessChoice(project.Id, project.Name)).ToArray(), targets,
            page.Teams.Select(team => new SchedulerProcessChoice(team.RunId.Value, $"{team.EndedAtUtc:g} UTC · {team.Disposition} · {team.RunId.Value:D}")).ToArray(),
            page.NextCursor is { } next ? new(next.EndedAtUtc, next.RunId.Value) : null);
    }
    public async Task<IReadOnlyList<SchedulerTargetOption>> ListAsync(Guid? projectId, CancellationToken token) {
        var caller = await operators.CaptureUserInterfaceAsync(projectId, token);
        var scope = projectId is { } project ? ProcessWorkspaceShellScope.ForProject(project) : ProcessWorkspaceShellScope.Global;
        var definitions = await catalog.GetCompleteCatalogItemsAsync(scope, cancellationToken: token);
        await authorities.RequireCurrentAsync(caller, token);
        return definitions.Where(item => item.ExecutableSource != ProcessDefinitionExecutableSource.Unavailable)
            .Select(item => new SchedulerTargetOption(SchedulerPlanTargetKind.Process,
                ProcessDefinitionCatalogProjectionService.CreateDefinitionId(item.Key).Value, null, item.Name, item.Summary, item.Criticality)).ToArray();
    }

    internal async Task<string> AdmitAsync(SchedulerPlanEditorModel editor, SchedulerProcessInput? original, CancellationToken token) {
        var options = editor.ProcessOptions ?? new();
        if (editor.TargetVersionId.HasValue) {
            throw new SchedulerPlanValidationException("Choose a published process definition. Each new occurrence resolves its current version.");
        }
        if (!Enum.IsDefined(options.StaffingMode) || options.ProjectId == Guid.Empty || options.PreviousTeamRunId == Guid.Empty) {
            throw new SchedulerPlanValidationException("Choose a supported staffing mode and valid optional project and previous run identifiers.");
        }
        if (editor.StructureAuthority is not { Channel: WorkflowStructureAuthorityChannel.LocalOperator, OperatorSurface: WorkflowStructureOperatorSurface.UserInterface,
                AgentGovernance: null, ProcessAuthority: null, SchedulerAuthority: null } source) {
            throw new SchedulerPlanValidationException("A process schedule requires a current local operator.");
        }
        var variables = SchedulerProcessInput.VariablesFrom(editor.InputJson);
        var caller = await operators.CaptureUserInterfaceAsync(options.ProjectId, token);
        if (caller.DatabaseProfileId != source.DatabaseProfileId || original is not null && original.Authority.DatabaseProfileId != caller.DatabaseProfileId ||
            original?.Options.ProjectId is { } prior && prior == options.ProjectId && original.Authority.ProjectAdmission != caller.ProjectAdmission) {
            throw new SchedulerPlanValidationException("The saved database profile or project lifetime changed. Create a new schedule in the current scope.");
        }
        if (options.PreviousTeamRunId is { } runId) {
            try {
                await history.ReadAsync(new(runId), new(editor.TargetId), options.ProjectId, caller.ProjectAdmission, token);
            } catch (InvalidOperationException exception) {
                throw new SchedulerPlanValidationException(exception.Message, exception);
            }
        }
        return new SchedulerProcessInput(1, options, caller, variables).Serialize();
    }

    public async Task<ProcessExecutableDefinitionClosure> ReadScheduledDefinitionAsync(SchedulerPlan plan, Guid profileId,
        CancellationToken token) {
        if (plan.TargetKind != SchedulerPlanTargetKind.Process || plan.TargetVersionId.HasValue ||
            SchedulerFireSnapshot.ParseAuthority(plan.StructureAuthorityJson) is not {
                Channel: WorkflowStructureAuthorityChannel.LocalOperator, OperatorSurface: WorkflowStructureOperatorSurface.UserInterface,
                AgentGovernance: null, ProcessAuthority: null, SchedulerAuthority: null
            } structure || structure.DatabaseProfileId != profileId ||
            SchedulerProcessInput.Read(plan.InputJson) is not { } saved || saved.Authority.DatabaseProfileId != profileId ||
            saved.Authority.Schedule is not null) {
            throw new SchedulerPlanValidationException("Review the original process schedule and its operator before checking models.");
        }
        var projectId = saved.Options.ProjectId;
        var caller = await operators.CaptureInteractiveLaunchAsync(projectId, token);
        if (caller.DatabaseProfileId != profileId || caller.ProjectAdmission != saved.Authority.ProjectAdmission) {
            throw new UnauthorizedAccessException();
        }
        await authorities.RequireCurrentAsync(saved.Authority, token);
        var closure = await launcher.ResolveForPreparationAsync(null, new(plan.TargetId), projectId, caller.ProjectAdmission, token);
        if (closure is null || closure.DatabaseProfileId != profileId || closure.ProjectId != projectId.GetValueOrDefault() ||
            closure.ProjectLifetimeId != (caller.ProjectAdmission?.LifetimeId ?? Guid.Empty) ||
            closure.Definitions.Values.Any(item => item.DatabaseProfileId != profileId ||
                item.ProjectId != Guid.Empty && (item.ProjectId != closure.ProjectId || item.ProjectLifetimeId != closure.ProjectLifetimeId))) {
            throw new UnauthorizedAccessException();
        }
        await authorities.RequireCurrentAsync(caller, token);
        await authorities.RequireCurrentAsync(saved.Authority, token);
        return closure;
    }

    public async Task<SchedulerTargetLaunchResult> LaunchAsync(SchedulerPlan plan, SchedulerTargetLaunchContext context, CancellationToken token) {
        var saved = SchedulerProcessInput.Read(plan.InputJson) ?? throw new SchedulerPlanValidationException("Open and save the previous process schedule to authorize its execution.");
        if (context.StructureAuthority is not { Channel: WorkflowStructureAuthorityChannel.LocalOperator, OperatorSurface: WorkflowStructureOperatorSurface.UserInterface,
                AgentGovernance: null, ProcessAuthority: null, SchedulerAuthority: { } source } caller || caller.DatabaseProfileId != saved.Authority.DatabaseProfileId) {
            throw new UnauthorizedAccessException("The process fire has no matching scheduled operator.");
        }
        var occurrenceAuthority = saved.Authority with { Schedule = new(source.PlanId, source.FireAdmissionId, source.AuthorityFingerprint) };
        var intent = new ProcessLaunchIntentId(context.PlanRunId);
        var input = new ProcessLaunchRequest(null, new(plan.TargetId), null, saved.Options.ProjectId, null, "scheduler", saved.Variables, true, true) {
            CallerIntentId = intent, StaffingMode = saved.Options.StaffingMode, PreviousTeamRunId = saved.Options.PreviousTeamRunId is { } previous ? new(previous) : null
        };
        await authorities.RequireCurrentAsync(saved.Authority, token);
        var replay = await ProcessLaunchProducerRequests.FindReplayAsync(input, occurrenceAuthority, preparations, token);
        if (replay?.PreparedAdmissionId is { } existing) {
            var observed = await launcher.GetLaunchStatusAsync(existing, occurrenceAuthority, token);
            if (observed.AcceptedRunId.HasValue) {
                return Observe(observed);
            }
        }
        if (!context.MayLaunch) {
            throw new SchedulerPlanValidationException("The process occurrence was not accepted before the schedule was disabled.");
        }
        await schedules.RequireCurrentAsync(source, token);
        var request = replay ?? input with {
            Authority = occurrenceAuthority, ProjectAdmission = occurrenceAuthority.ProjectAdmission,
            ResolvedDefinitions = await launcher.ResolveForPreparationAsync(null, input.ProcessDefinitionId, input.ProjectId, occurrenceAuthority.ProjectAdmission, token),
            ProducerInputFingerprint = ProcessLaunchProducerRequests.InputFingerprint(input, occurrenceAuthority)
        };
        if (request.PreparedAdmissionId is null) {
            var preview = await launcher.PreviewAsync(request, token);
            if (preview.Stage is ProcessLaunchStage.Blocked or ProcessLaunchStage.Failed || preview.Observation is null) {
                throw Failed(preview);
            }
            request = request with { PreparedAdmissionId = preview.Observation.AdmissionId };
        }
        await schedules.RequireCurrentAsync(source, token);
        await authorities.RequireCurrentAsync(saved.Authority, token);
        var result = await launcher.LaunchAsync(request, token);
        if (result.Stage is ProcessLaunchStage.Blocked or ProcessLaunchStage.Failed || result.Observation?.AcceptedRunId is null) {
            throw Failed(result);
        }
        return Observe(result.Observation);
    }

    private static SchedulerTargetLaunchException Failed(ProcessLaunchResult result) =>
        new($"Scheduled process {result.Stage}: {string.Join(" ", result.Warnings)}", SchedulerPlanRunRetryCategory.NoAction,
            SchedulerPlanRunRoutes.Failed, result.RunId?.Value, SchedulerPlanTargetKind.Process);

    private static SchedulerTargetLaunchResult Observe(ProcessLaunchObservation observation) {
        var runId = observation.AcceptedRunId!.Value.Value;
        var state = observation.ContinuationState;
        if (state is ProcessLaunchContinuationState.Failed or ProcessLaunchContinuationState.ReconciliationRequired) {
            throw new SchedulerTargetLaunchException($"Accepted process {runId:D} requires attention: {state}.", SchedulerPlanRunRetryCategory.NoAction,
                SchedulerPlanRunRoutes.Failed, runId, SchedulerPlanTargetKind.Process);
        }
        return state == ProcessLaunchContinuationState.Started
            ? new(SchedulerPlanTargetKind.Process, runId, state.ToString(), "The scheduled process started.")
            : new(SchedulerPlanTargetKind.Process, runId, state.ToString(), "Process accepted. Start confirmation is pending.",
                SchedulerPlanRunDispatchStatus.ObservationPending, SchedulerPlanRunRoutes.Processed, SchedulerPlanRunRetryCategory.TransientExternalFailure) {
                RequiresObservation = true
            };
    }
}
