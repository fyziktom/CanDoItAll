using System.Collections.Immutable;
using CanDoItAll.Conversations.Components.Presentation;
using Microsoft.AspNetCore.Components;

namespace CanDoItAll.AgentFramework.Llm.SimpleChats.UI;

public enum DefinitionEditorSection { Identity, Runtime, Output, Voice, Sharing }
public enum DefinitionMicrophoneKind { OpenAi, VoiceHttp, OpenAiRealtime }
public sealed record DefinitionMicrophone(Guid ProviderId, DefinitionMicrophoneKind Kind, string Model);
public sealed record DefinitionMicrophoneOption(Guid Key, string Label, DefinitionMicrophone Service, string Language);
public sealed record DefinitionVoiceChoice(bool Enabled = false, DefinitionMicrophone? Service = null,
    string Language = "", bool? AutoSendRecording = null);
public enum DefinitionEditorMode { Chat, Decision }
public enum DefinitionDecisionProtocol { Ollama, OpenAI, StructuredChat }
public sealed record DefinitionDecisionRoute(string Model, DefinitionDecisionProtocol Protocol);

public enum DefinitionEditorFormat { Text, Json, JsonSchema }
public enum DefinitionEditorEffort { None, Minimal, Low, Medium, High, ExtraHigh, Max }
public enum DefinitionEditorEffortSupport { Supported, Unsupported, Unknown }
public enum DefinitionEditorPhase { Loading, Ready, Denied, Failed }
public enum DefinitionEditorFailure { Authorization, Unavailable, InvalidTarget, Validation, Conflict, Unconfirmed }
public enum DefinitionEditorAction { Save, Cancel, Reload, ChangeStatus, DraftChanged, ApplyComparison, ConfirmDiscard, UndoComparison }

public sealed record DefinitionEditorValues {
    public string Name { get; init; } = "";
    public string Summary { get; init; } = "";
    public string AvatarImageUrl { get; init; } = "";
    public string SystemPrompt { get; init; } = "";
    public DefinitionVoiceChoice Voice { get; init; } = new();
    public DefinitionEditorMode Mode { get; init; }
    public DefinitionDecisionProtocol? Protocol { get; init; }
    public string Threshold { get; init; } = "0.5";
    public Guid? ProviderProfileId { get; init; }
    public string Model { get; init; } = "";
    public double? Temperature { get; init; }
    public string? TemperatureInput { get; init; }
    public string TemperatureText => TemperatureInput ?? Temperature?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "";
    public DefinitionEditorEffort? ThinkingEffort { get; init; }
    public string ModelParameterConfigurationJson { get; init; } = "";
    public double? TimeoutSeconds { get; init; }
    public string? TimeoutInput { get; init; }
    public string TimeoutText => TimeoutInput ?? TimeoutSeconds?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "";
    public DefinitionEditorFormat ResponseFormat { get; init; }
    public string SchemaJson { get; init; } = "";
    public string SchemaName { get; init; } = "";
    public string SchemaDescription { get; init; } = "";
    public string RevisionReason { get; init; } = "";
    public ImmutableArray<string> Tags { get; init; } = [];
    public string PendingTagInput { get; init; } = "";
}

public sealed record DefinitionEditorModel(string Model, DefinitionEditorEffortSupport Support,
    ImmutableArray<DefinitionEditorEffort> AllowedEfforts);
public sealed record DefinitionEditorProvider(ConversationProviderOption Option, ImmutableArray<DefinitionEditorModel> Models) {
    public ImmutableArray<DefinitionDecisionRoute> Decisions { get; init; } = [];
    public Func<string?, string?>? RetirementNotice { get; init; }
}
public sealed record DefinitionEditorIntent(long Generation, DefinitionEditorAction Action,
    DefinitionEditorValues? Submission = null, LlmChatDefinitionStatusFilter? Status = null, bool AcknowledgeUnconfirmed = false,
    bool ContinueToSharing = false);
public sealed record DefinitionEditorAvatarContext(DefinitionEditorValues Values, ConversationAvatarPresentation Avatar,
    EventCallback<string> Changed, bool IsBusy);

public sealed record DefinitionEditorPresentation(long Generation, Guid? Target, DefinitionEditorPhase Phase,
    DefinitionEditorValues? Source = null, DefinitionCatalogCard? Definition = null,
    ImmutableArray<DefinitionEditorProvider> Providers = default, bool ProvidersLoading = false,
    bool ProvidersUnavailable = false, bool IsSaving = false, DefinitionEditorFailure? Failure = null,
    string ValidationMessage = "", DefinitionEditorComparison? Comparison = null, bool Unconfirmed = false,
    bool ConfirmDiscard = false, bool IsComparing = false, string Notice = "", bool NeedsReview = false, bool Saved = false, bool CanUndoComparison = false) {
    public static DefinitionEditorPresentation Initial { get; } = new(0, null, DefinitionEditorPhase.Loading);
    public ImmutableArray<DefinitionMicrophoneOption> Microphones { get; init; } = [];
    public bool MicrophonesUnavailable { get; init; }
    public bool WorkspaceAutoSend { get; init; }
    public string Title => Target.HasValue ? "Edit definition" : "New definition";
    public string Error => Failure switch {
        DefinitionEditorFailure.Authorization => "Manage Simple Chats permission is required to edit reusable definitions.",
        DefinitionEditorFailure.Unavailable => "The definition could not be read. Your draft is retained; try reading current state again.",
        DefinitionEditorFailure.InvalidTarget => "Select a valid Simple Chat definition.",
        DefinitionEditorFailure.Validation => ValidationMessage,
        DefinitionEditorFailure.Conflict => "The definition changed after it was opened. Compare current state before saving again.",
        DefinitionEditorFailure.Unconfirmed => "The save outcome is unconfirmed. Your draft is retained. Review current state before starting another conditional save; this does not establish the earlier outcome.",
        _ => ""
    };
    public string ProviderError => ProvidersUnavailable ? "Provider choices could not be loaded. Existing values are retained." : "";
}

public static class DefinitionEditorTransitions {
    public static ImmutableArray<LlmChatDefinitionStatusFilter> From(LlmChatDefinitionStatusFilter status) => status switch {
        LlmChatDefinitionStatusFilter.Draft => [LlmChatDefinitionStatusFilter.Active, LlmChatDefinitionStatusFilter.Archived],
        LlmChatDefinitionStatusFilter.Active => [LlmChatDefinitionStatusFilter.Suspended, LlmChatDefinitionStatusFilter.Archived],
        LlmChatDefinitionStatusFilter.Suspended => [LlmChatDefinitionStatusFilter.Active, LlmChatDefinitionStatusFilter.Archived],
        LlmChatDefinitionStatusFilter.Archived => [],
        _ => throw new ArgumentOutOfRangeException(nameof(status))
    };
    public static string Label(LlmChatDefinitionStatusFilter status) => status switch {
        LlmChatDefinitionStatusFilter.Active => "Activate",
        LlmChatDefinitionStatusFilter.Suspended => "Suspend",
        LlmChatDefinitionStatusFilter.Archived => "Archive",
        LlmChatDefinitionStatusFilter.Draft => "Move to draft",
        _ => throw new ArgumentOutOfRangeException(nameof(status))
    };
}
