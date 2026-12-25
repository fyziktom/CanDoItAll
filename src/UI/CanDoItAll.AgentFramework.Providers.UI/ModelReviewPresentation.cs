using CanDoItAll.AgentFramework.Models;

namespace CanDoItAll.AgentFramework.Providers.UI;

public enum ModelUseKind {
    Profile, AgentChat, AgentImages, AgentDecision, Component, Workflow, SimpleChat, Recording, LiveMicrophone, Playback,
    Process, FirewallInput, FirewallOutput, WorkflowImage, WorkflowAgent, ScheduledWorkflow, ScheduledProcess, AgentVoice
}

public readonly record struct ModelUseKey(ModelUseKind Kind, Guid Owner, string? Location = null);

public enum ModelCheck { Offline, Listed, Missing, Unavailable, Unsupported, Restricted, Unresolved }

public sealed record ModelOption(string Id, string Pricing);

public sealed record ModelUse(
    ModelUseKey Key,
    string Name,
    Guid? ProviderId,
    string ProviderName,
    string Stored,
    string Effective,
    AgentProviderOperationKind Operation,
    bool Active,
    bool Inherited,
    ModelCheck Check,
    string Detail,
    string? Retirement,
    string? Suggested,
    DateTimeOffset? CheckedAt,
    string Pricing,
    IReadOnlyList<ModelOption> Choices,
    string? EditorHref,
    string Guidance,
    ModelUseKey? Dependency = null) {
    public bool NeedsReview => Retirement is not null || Check is ModelCheck.Missing or ModelCheck.Restricted or
        ModelCheck.Unresolved or ModelCheck.Unavailable;

    public string CheckLabel => Check switch {
        ModelCheck.Unsupported => "No catalog",
        ModelCheck.Offline => "Saved settings only",
        ModelCheck.Unavailable => "Catalog unavailable",
        ModelCheck.Missing => "Not listed",
        _ => Check.ToString()
    };

    public string OperationLabel => Operation switch {
        AgentProviderOperationKind.TranscribeSpeech => "File transcription",
        AgentProviderOperationKind.TranscribeRealtimeSpeech => "Live transcription",
        AgentProviderOperationKind.SynthesizeSpeech => "HTTP speech",
        AgentProviderOperationKind.SynthesizeRealtimeSpeech => "Realtime speech",
        AgentProviderOperationKind.CompleteChat => "Chat",
        AgentProviderOperationKind.AnalyzeImage => "Image analysis",
        AgentProviderOperationKind.GenerateImage => "Image generation",
        AgentProviderOperationKind.EditImage => "Image editing",
        AgentProviderOperationKind.Decide => "Decision",
        _ => Operation.ToString()
    };

    public string Purpose => Key.Kind switch {
        ModelUseKind.Profile => "Provider default",
        ModelUseKind.AgentChat => "Agent chat",
        ModelUseKind.AgentImages => "Agent image tool",
        ModelUseKind.AgentDecision => "Agent decision tool",
        ModelUseKind.Workflow => "Workflow node",
        ModelUseKind.SimpleChat => "Simple Chat",
        ModelUseKind.Component => "Workflow component",
        ModelUseKind.Recording => "Voice · recordings",
        ModelUseKind.LiveMicrophone => "Voice · live microphone",
        ModelUseKind.Playback => "Voice · playback",
        ModelUseKind.Process => "Process step",
        ModelUseKind.FirewallInput => "Prompt firewall · input",
        ModelUseKind.FirewallOutput => "Prompt firewall · output",
        ModelUseKind.WorkflowImage => "Workflow image step",
        ModelUseKind.WorkflowAgent => "Workflow agent step",
        ModelUseKind.ScheduledWorkflow => "Scheduled workflow",
        ModelUseKind.ScheduledProcess => "Scheduled process decision",
        _ => throw new ArgumentOutOfRangeException()
    };
}

public sealed record ModelReviewReport(string Revision, DateTimeOffset CreatedAtUtc, IReadOnlyList<ModelUse> Uses,
    IReadOnlyList<string> Limitations) {
    public IReadOnlyList<ModelRepairHistoryItem> History { get; init; } = [];
}

public enum ModelRepairState { Saved, SavedWithWarning, Conflict, Rejected, Unconfirmed, Skipped }

public sealed record ModelRepairOutcome(ModelUseKey Key, ModelRepairState State, string Detail);

public sealed record ModelRepairResult(ModelRepairState State, string Detail, IReadOnlyList<ModelRepairOutcome>? Outcomes = null);

public sealed record ModelReviewQuery(Guid? ProviderId, bool VerifyCatalogs);

public sealed record ModelRepairIntent(ModelUseKey Key, string Model, Guid? Reverses = null);

public sealed record ModelRepairHistoryItem(Guid Operation, ModelUseKey Key, DateTimeOffset StartedAtUtc,
    string Previous, string Requested, ModelRepairState State, bool CanRestore, bool IsRestore) {
    public string Outcome => State switch {
        ModelRepairState.Saved => "Verified save",
        ModelRepairState.SavedWithWarning => "Verified save · refresh failed",
        ModelRepairState.Conflict => "Conflict · no change",
        ModelRepairState.Rejected => "Rejected · no change",
        _ => "Unconfirmed · check the saved agent in its editor before making another change"
    };
}
