using System.Text.Json.Serialization;
using CanDoItAll.Processes.Abstractions;

namespace CanDoItAll.Processes.Runtime;

/// <summary>Identifier of a prepared process launch (its admission).</summary>
public readonly record struct ProcessLaunchAdmissionId {
    [JsonConstructor]
    public ProcessLaunchAdmissionId(Guid value) {
        if (value == Guid.Empty) {
            throw new ArgumentException("A process launch admission identifier is required.", nameof(value));
        }
        Value = value;
    }
    /// <summary>The admission identifier, a non-empty GUID.</summary>
    public Guid Value { get; }
}

public readonly record struct ProcessLaunchIntentId {
    [JsonConstructor]
    public ProcessLaunchIntentId(Guid value) {
        if (value == Guid.Empty) {
            throw new ArgumentException("A process launch intent identifier is required.", nameof(value));
        }
        Value = value;
    }
    public Guid Value { get; }
}

public enum ProcessLaunchOperatorSurface {
    UserInterface,
    Api
}

public enum ProcessLaunchSourceScopeKind {
    Sandbox,
    Project,
    Organization
}

public enum ProcessLaunchAgentOperation {
    Unspecified,
    StructureStart,
    SubprocessLaunch
}

[JsonPolymorphic(TypeDiscriminatorPropertyName = "$source")]
[JsonDerivedType(typeof(ProcessLaunchPrincipal.LocalOperator), "local-operator")]
[JsonDerivedType(typeof(ProcessLaunchPrincipal.AuthenticatedOperator), "authenticated-operator")]
[JsonDerivedType(typeof(ProcessLaunchPrincipal.AgentExecution), "agent-execution")]
public abstract record ProcessLaunchPrincipal {
    public sealed record LocalOperator(ProcessLaunchOperatorSurface Surface) : ProcessLaunchPrincipal;
    public sealed record AuthenticatedOperator(string SubjectId, DateTimeOffset ExpiresAtUtc) : ProcessLaunchPrincipal;
    public sealed record AgentExecution(ProcessLaunchAgentCeiling Ceiling,
        ProcessLaunchAgentOperation Operation = ProcessLaunchAgentOperation.Unspecified) : ProcessLaunchPrincipal;
}

public sealed record ProcessLaunchAgentCeiling(
    Guid AuthorityId,
    Guid AgentId,
    long DatabaseProfileGeneration,
    ProcessLaunchSourceScopeKind WorkspaceScopeKind,
    string WorkspaceScopeKey,
    bool ReadAllowed,
    bool MutationAllowed,
    string PolicyVersion,
    string PolicyFingerprint,
    IReadOnlyList<string> AllowedOperations,
    IReadOnlyList<string> AllowedCapabilityKeys,
    IReadOnlyList<string> WritableExternalTargetAliases,
    IReadOnlyList<string> ReadOnlyExternalTargetAliases,
    IReadOnlyList<string> AllowedManagedArtifactReadRefs,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? SchemaVersion = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ProcessProjectAdmission? SourceProjectAdmission = null) {
    public const int LegacySchemaVersion = 1;
    public const int CurrentSchemaVersion = 2;

    [JsonIgnore]
    public int EffectiveSchemaVersion => SchemaVersion ?? LegacySchemaVersion;

    internal void ValidateSourceBinding(Guid databaseProfileId) {
        if (EffectiveSchemaVersion is not (LegacySchemaVersion or CurrentSchemaVersion) ||
                EffectiveSchemaVersion == LegacySchemaVersion && SourceProjectAdmission is not null ||
                EffectiveSchemaVersion == CurrentSchemaVersion && WorkspaceScopeKind == ProcessLaunchSourceScopeKind.Project && SourceProjectAdmission is null ||
                SourceProjectAdmission is { } source && (source.DatabaseProfileId != databaseProfileId ||
                    WorkspaceScopeKind != ProcessLaunchSourceScopeKind.Project ||
                    !Guid.TryParse(WorkspaceScopeKey, out var sourceProjectId) || sourceProjectId != source.ProjectId)) {
            throw new InvalidOperationException("The saved Process Agent source has an invalid schema or project lifetime binding.");
        }
    }
}

public sealed record ProcessProjectMutationCeiling(bool CanCreateProjects, bool CanCreateSubprojects,
    bool CanChangeHierarchy, bool CanMoveNodesToSubproject, int SchemaVersion = 1) {
    public const int CurrentSchemaVersion = 1;

    [JsonIgnore]
    public bool AllowsAny => CanCreateProjects || CanCreateSubprojects || CanChangeHierarchy || CanMoveNodesToSubproject;

    public void Validate() {
        if (SchemaVersion != CurrentSchemaVersion) {
            throw new InvalidOperationException("The saved Process project-mutation ceiling has an unsupported version.");
        }
    }

    public bool IsWithin(ProcessProjectMutationCeiling current)
        => (!CanCreateProjects || current.CanCreateProjects) && (!CanCreateSubprojects || current.CanCreateSubprojects) &&
            (!CanChangeHierarchy || current.CanChangeHierarchy) && (!CanMoveNodesToSubproject || current.CanMoveNodesToSubproject);
}

public sealed record ProcessOperatorSession(Guid InstanceId, Guid ProfileId, Guid? UserId, Guid SessionId) {
    [JsonIgnore]
    public string SubjectId => UserId is { } id ? $"account:{id:D}" : "configured-administrator";
}

public sealed record ProcessLaunchAccountBinding(Guid InstanceId, Guid ProfileId, Guid UserId, Guid SessionId, Guid DefinitionId) {
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CanDoItAll.SharedKernel.ProjectCostScope? CostScope { get; init; }
}

public sealed record ProcessLaunchScheduleBinding(Guid PlanId, Guid FireAdmissionId, string AuthorityFingerprint);

public sealed record ProcessLaunchAuthority(
    ProcessLaunchPrincipal Principal,
    Guid DatabaseProfileId,
    ProcessProjectAdmission? ProjectAdmission,
    bool CanCreateTasks,
    bool CanCreateAssets,
    string PolicyFingerprint,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ProcessProjectMutationCeiling? ProjectMutations = null) {
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ProcessLaunchScheduleBinding? Schedule { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ProcessLaunchAccountBinding? Account { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ProcessOperatorSession? OperatorSession { get; init; }

    public void Validate() {
        if (OperatorSession is { } browser && (Principal is not ProcessLaunchPrincipal.AuthenticatedOperator actor ||
                browser.InstanceId == Guid.Empty || browser.SessionId == Guid.Empty || browser.UserId == Guid.Empty ||
                browser.ProfileId != DatabaseProfileId || actor.SubjectId != browser.SubjectId || Account is not null || Schedule is not null)) {
            throw new InvalidOperationException("The interactive process operator must retain its original session and profile.");
        }
        if (Account is { } account && (Principal is not ProcessLaunchPrincipal.AuthenticatedOperator human ||
                human.SubjectId != account.UserId.ToString("D") || account.ProfileId != DatabaseProfileId || account.SessionId == Guid.Empty ||
                account.InstanceId == Guid.Empty || account.UserId == Guid.Empty || account.DefinitionId == Guid.Empty ||
                CanCreateTasks || CanCreateAssets || ProjectMutations?.AllowsAny == true || Schedule is not null || ProjectAdmission is not null)) {
            throw new InvalidOperationException("The account-bound process must retain its original identity and mutation ceiling.");
        }
        ProjectMutations?.Validate();
        if (Schedule is { } schedule && (Principal is not ProcessLaunchPrincipal.LocalOperator { Surface: ProcessLaunchOperatorSurface.UserInterface } ||
                schedule.PlanId == Guid.Empty || schedule.FireAdmissionId == Guid.Empty || schedule.AuthorityFingerprint is not { Length: 64 })) {
            throw new InvalidOperationException("The scheduled process has an invalid operator or occurrence binding.");
        }
        if (DatabaseProfileId == Guid.Empty || string.IsNullOrWhiteSpace(PolicyFingerprint) || PolicyFingerprint.Length > 256 ||
                ProjectAdmission is { } admission && admission.DatabaseProfileId != DatabaseProfileId) {
            throw new InvalidOperationException("The saved process launch authority has an invalid profile or policy binding.");
        }
        switch (Principal) {
            case ProcessLaunchPrincipal.LocalOperator local when Enum.IsDefined(local.Surface):
                break;
            case ProcessLaunchPrincipal.AuthenticatedOperator authenticated when
                    !string.IsNullOrWhiteSpace(authenticated.SubjectId) && authenticated.SubjectId.Length <= 256 &&
                    authenticated.ExpiresAtUtc.Offset == TimeSpan.Zero:
                break;
            case ProcessLaunchPrincipal.AgentExecution { Ceiling: { } ceiling } source:
                ceiling.ValidateSourceBinding(DatabaseProfileId);
                if (!Enum.IsDefined(source.Operation) || ceiling.AuthorityId == Guid.Empty || ceiling.AgentId == Guid.Empty ||
                        !Enum.IsDefined(ceiling.WorkspaceScopeKind) || ceiling.DatabaseProfileGeneration < 0 ||
                        !ceiling.ReadAllowed ||
                        string.IsNullOrWhiteSpace(ceiling.PolicyVersion) || string.IsNullOrWhiteSpace(ceiling.PolicyFingerprint) ||
                        !ValidEntries(ceiling.AllowedOperations) || !ValidEntries(ceiling.AllowedCapabilityKeys) ||
                        !ValidEntries(ceiling.WritableExternalTargetAliases) || !ValidEntries(ceiling.ReadOnlyExternalTargetAliases) ||
                        ceiling.AllowedManagedArtifactReadRefs is null || ceiling.AllowedManagedArtifactReadRefs.Any(string.IsNullOrWhiteSpace) ||
                        (CanCreateTasks || CanCreateAssets || ProjectMutations?.AllowsAny == true) && !ceiling.MutationAllowed ||
                        ProjectMutations?.CanCreateProjects == true && ceiling.WorkspaceScopeKind != ProcessLaunchSourceScopeKind.Organization ||
                        ceiling.WorkspaceScopeKind == ProcessLaunchSourceScopeKind.Project &&
                            (ProjectAdmission is null || !Guid.TryParse(ceiling.WorkspaceScopeKey, out var sourceProject) ||
                                sourceProject != ProjectAdmission.ProjectId)) {
                    throw new InvalidOperationException("The saved process agent authority has an invalid or wider grant ceiling.");
                }
                break;
            default:
                throw new InvalidOperationException("The process launch has no supported trusted authority channel.");
        }
    }

    private static bool ValidEntries(IReadOnlyList<string>? entries)
        => entries is { Count: <= 500 } && entries.All(entry => !string.IsNullOrWhiteSpace(entry) && entry.Length <= 200);
}

public sealed record ProcessLaunchAdmissionReference(
    ProcessLaunchAdmissionId AdmissionId,
    string PreparationFingerprint,
    bool Execute) {
    [JsonIgnore]
    public ProcessLaunchAuthority? CurrentCallerAuthority { get; init; }
}

public sealed record ProcessExecutionProjectAuthority(
    ProcessLaunchAdmissionId AdmissionId,
    string PreparationFingerprint,
    ProcessRunId RunId,
    ProcessStepInstanceId StepInstanceId,
    string ReadinessHash);



public sealed class ProcessLaunchAuthorityRejectedException(string message) : InvalidOperationException(message);
