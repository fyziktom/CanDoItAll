using System.Collections.Immutable;
using CanDoItAll.AgentFramework.UI.Chat;
using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Components;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Voice;
using CanDoItAll.Components.BaseLib;
using CanDoItAll.Conversations.Components;
using CanDoItAll.Conversations.Components.Presentation;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;

namespace CanDoItAll.Modules.AgentFramework.Pages.Components;

using IProviderRuntimeAdministrationService = CanDoItAll.Modules.AgentFramework.ProviderManagement.IProviderRuntimeAdministrationService;

public partial class AgentChatPanel : IAsyncDisposable {
    private const string UpdatingWorkspaceContextRunState = "Preparing context";

    private readonly object voiceOwnerGate = new();
    private readonly CancellationTokenSource viewLifetime = new();
    private CancellationToken viewLifetimeToken;
    private AgentChatHandleId? activeOperationHandle;
    private CancellationTokenSource voiceOperationCancellation = new();
    private string voiceOwnerId = Guid.NewGuid().ToString("N");
    private long voiceOwnerGeneration;
    private bool hasBrowserVoiceOwner;

    [CascadingParameter]
    private ConversationWindowVisibility WindowVisibility { get; set; }

    [Parameter]
    public Guid? PreferredAgentId { get; set; }

    [Parameter]
    public AgentDefinition? PreferredAgent { get; set; }

    [Parameter]
    public EventCallback<AgentDefinition?> SelectedAgentChanged { get; set; }

    [Parameter]
    public EventCallback<AgentChatContextAccessState> ContextAccessStateChanged { get; set; }

    [Parameter]
    public Guid? PreferredSessionId { get; set; }

    [Parameter]
    public AgentChatHandleId? ActiveChatHandleId { get; set; }

    [Parameter]
    public ActiveAgentChatRunState PersistedActiveChatRunState { get; set; }

    [Parameter]
    public AgentExecutionActivityStreamId? PersistedActivityStreamId { get; set; }

    [Parameter]
    public Guid? PersistedExecutionRunId { get; set; }

    [Parameter]
    public AgentChatPanelDisplayMode DisplayMode { get; set; }

    [Parameter]
    public bool HasProjectPlanningContext { get; set; }

    [Inject]
    public IAgentFrameworkWorkspaceService WorkspaceService { get; set; } = default!;

    [Inject]
    public IProviderRuntimeAdministrationService ProviderRuntimeAdministrationService { get; set; } = default!;

    [Inject]
    public IAgentVoiceService VoiceService { get; set; } = default!;
    [Inject] private IEnumerable<IAgentLiveTranscriptionService> LiveTranscription { get; set; } = [];
    private readonly BrowserVoiceCapture microphone = new();

    [Inject]
    public IAgentChatAttachmentStagingService AttachmentStagingService { get; set; } = default!;

    [Inject]
    public IFloatingAgentChatCoordinator FloatingChatCoordinator { get; set; } = default!;

    [Inject]
    public IAgentChatLauncher ChatLauncher { get; set; } = default!;

    [Inject]
    public IAgentChatExecutionOrchestrator ChatExecutionOrchestrator { get; set; } = default!;

    [Inject]
    public IAgentExecutionProfileGenerationSource ProfileGenerationSource { get; set; } = default!;

    [Inject]
    public IJSRuntime JsRuntime { get; set; } = default!;

    [Inject]
    public DialogService DialogService { get; set; } = default!;

    [Inject]
    public NotificationService NotificationService { get; set; } = default!;

    [Inject]
    public ILogger<AgentChatPanel> Logger { get; set; } = default!;

    [Inject]
    public AgentChatSubmissionRetention Submissions { get; set; } = default!;

    [Inject] private IEnumerable<IInferenceCatalog> InferenceCatalogs { get; set; } = [];
    private AgentChatSession chatSession = default!;
    private IReadOnlyList<AgentDefinition> agents => chatSession.Agents;
    private IReadOnlyList<ProviderProfile> providers => chatSession.Providers;
    private IReadOnlyCollection<Guid> privateAgentIds => chatSession.PrivateAgentIds;
    private ChatAgentWorkspaceSnapshot? workspace => chatSession.Workspace;
    private IReadOnlyList<ExecutionLogEntry> executionLog => chatSession.ExecutionLog;
    private IReadOnlyList<AgentRunMetric> metrics => chatSession.Metrics;
    private AgentDefinition? selectedAgent => chatSession.Agent;
    private Guid? selectedAgentId => chatSession.Agent?.Id;
    private Guid? selectedSessionId => chatSession.Workspace?.SelectedSessionId;
    private long publishedAgentRevision;
    private (Guid? Agent, Guid? Session, AgentDefinition? Preferred, AgentChatPanelDisplayMode Mode)? parameterTarget;
    private long effectOwner;
    private long composerGeneration;
    private CancellationTokenSource? attachmentRead;
    private bool switchDialogOpen;

    private AgentChatNavigationPresentation NavigationPresentation => new() {
        Generation = chatSession.Generation,
        Focused = IsFocusedFloating,
        IsLoading = chatSession.IsLoading,
        IsBusy = isBusy,
        HasAgents = agents.Count > 0,
        Agent = selectedAgent is { } agent ? new(agent.Id, agent.Name, agent.AvatarImageUrl, ResolveAgentInitials(agent)) : null,
        ErrorMessage = workspace is null ? chatSession.ErrorMessage : "",
        Threads = ThreadPresentations.ToImmutableArray()
    };

    private Task HandleNavigationIntentAsync(AgentChatNavigationIntent intent) => !chatSession.IsCurrent(intent.Generation)
        ? Task.CompletedTask : intent.Action switch {
            AgentChatNavigationAction.SwitchAgent => OpenAgentSwitchDialogAsync(),
            AgentChatNavigationAction.Refresh => RefreshAsync(),
            AgentChatNavigationAction.NewThread => CreateThreadAsync(),
            AgentChatNavigationAction.SelectThread when intent.SessionId is { } id => SelectSessionAsync(id),
            _ => Task.CompletedTask
        };

    private bool reportedDraftPending;
    private bool HasComposerDraft => draftPrompt.Length > 0 || draftAttachmentPaths.Count > 0;
    private void ProtectUnsentDraft() {
        if (!IsFocusedFloating || ActiveChatHandleId is not { } handle || reportedDraftPending == HasComposerDraft) {
            return;
        }
        FloatingChatCoordinator.SetDraftPending(handle, HasComposerDraft);
        reportedDraftPending = HasComposerDraft;
    }
    private bool CanChangeThread() {
        if (!HasComposerDraft) {
            return true;
        }
        SetMessage("Draft retained", "warning", "Send or clear your draft before switching the current thread.");
        return false;
    }
    private string draftPrompt = string.Empty;
    private string pendingUserPrompt = string.Empty;
    private DateTimeOffset? pendingUserCreatedAtUtc;
    private IReadOnlyList<string> draftAttachmentPaths = [];
    private bool isBusy;
    private int composerKey;
    private string runStateText = string.Empty;
    private string runStateTone = "neutral";
    private bool isVoiceModeEnabled;
    private bool isVoiceStarting;
    private string liveTranscript = string.Empty;
    private bool isVoiceRecording;
    private VoiceDraft voiceDraft;
    private bool isVoiceTranscribing;
    private bool isVoiceSpeaking;
    private bool isDisposed;
    private AgentChatContextAccessState? publishedAccessState;
    private string voiceStatusText = string.Empty;
    private string voiceStatusTone = "neutral";
    private Task trackedChatOperation = Task.CompletedTask;
    private AgentChatSessionBlockedException? sessionStartRejection;
    private AgentExecutionActivityStreamId? activeActivityStreamId;
    private (AgentExecutionActivityStreamId? Stream, Guid? Run, ActiveAgentChatRunState State)? observedExecution;
    private (Guid RunId, Guid? ApprovalEntryId)? settledWorkspaceRefresh;
    private Guid? activeWorkspaceRefreshRunId;
    private readonly HashSet<Guid> sessionsWithVoiceIdentifierOmissionNotice = [];
    private bool hasVoiceIdentifierOmissionNoticeWithoutSession;

    private IReadOnlyList<ConversationThreadPresentation> ThreadPresentations
        => workspace?.Sessions
            .Select(session => AgentThreadPresentationMapper.Map(session, selectedSessionId))
            .ToArray() ?? [];

    private bool CanOpenRuntimeDetails
        => workspace?.SelectedRun is not null ||
           executionLog.Count > 0 ||
           metrics.Count > 0;

    private bool IsChatInteractionBusy
        => isBusy || chatSession.IsLoading ||
           PersistedActiveChatRunState == ActiveAgentChatRunState.Running ||
           workspace?.SelectedRun is { State: ExecutionState.WaitingOnTool, PendingApprovals.Count: 0, CompletedAtUtc: null } &&
               workspace.SelectedRun.ToolAdmission?.PlanningDecision is null && !IsWaitingForEffectContinuation ||
           workspace?.SelectedRun?.State is
               ExecutionState.Preparing or
               ExecutionState.Running or
               ExecutionState.Persisting;

    private string? SelectedAgentProviderKind
        => selectedAgent?.ProviderProfileId is { } providerProfileId
            ? providers.FirstOrDefault(provider => provider.Id == providerProfileId)?.Kind.ToString()
            : null;

    private bool BlocksNewMessage
        => isBusy || isVoiceStarting || isVoiceRecording || isVoiceTranscribing ||
           chatSession.PlanningReview?.HasUnsettledWork == true ||
           Submissions.Snapshot().Any(item => MatchesSubmissionTarget(item) && item.State == AgentChatSubmissionState.Unconfirmed) ||
           effectLeaseReleaseUnconfirmed ||
           effectActivityFinalizationFailed ||
           effectRecovery is not null ||
           !trackedChatOperation.IsCompleted ||
           PersistedActiveChatRunState != ActiveAgentChatRunState.Idle ||
           workspace?.SelectedRun?.State is
               ExecutionState.Preparing or
               ExecutionState.Running or
               ExecutionState.WaitingOnTool or
               ExecutionState.Persisting;

    private bool CanShowRunRecovery => recoveryTarget is { } target &&
        target.AgentId == selectedAgentId && target.ChatSessionId == selectedSessionId &&
        (effectRecovery is null || effectRecovery.Latest.Counts.EligibleOwnerEffects > 0);

    private bool IsRunRecoveryBlocked => !CanShowRunRecovery || IsChatInteractionBusy || !trackedChatOperation.IsCompleted ||
        effectLeaseReleaseUnconfirmed || effectRecovery?.LeaseReleaseUnconfirmed == true ||
        effectActivityFinalizationFailed || effectRecovery?.ActivityFinalizationFailed == true ||
        PersistedActiveChatRunState is ActiveAgentChatRunState.Running or ActiveAgentChatRunState.AwaitingApproval ||
        workspace?.SelectedRun?.State == ExecutionState.WaitingOnTool && !IsWaitingForEffectContinuation ||
        workspace?.SelectedRun?.PendingApprovals.Count > 0 || !chatSession.IsCurrent(chatSession.Generation) ||
        recoveryTarget!.Stream.DatabaseProfileGeneration != ProfileGenerationSource.GetGeneration();

    private AgentVoiceAccessSettings SelectedAgentVoiceAccess
        => selectedAgent is null
            ? new AgentVoiceAccessSettings()
            : AgentVoiceAccessMetadata.Read(selectedAgent.ConfigurationJson);

    private bool CanUseSelectedAgentVoiceMode
        => SelectedAgentVoiceAccess.CanUseVoiceMode;

    private string CurrentVoiceStatus => isVoiceRecording
        ? microphone.RecordingStatus(voiceDraft.CanSend(draftPrompt, draftAttachmentPaths.Count, composerGeneration))
        : voiceStatusText;

    private bool IsFocusedFloating
        => DisplayMode == AgentChatPanelDisplayMode.FocusedFloating;

    protected override void OnInitialized() {
        viewLifetimeToken = viewLifetime.Token;
        chatSession = new(WorkspaceService, ProviderRuntimeAdministrationService, ProfileGenerationSource, Logger, InferenceCatalogs.SingleOrDefault());
        WorkspaceService.ExecutionUpdated += HandleExecutionUpdated;
        Submissions.Changed += HandleSubmissionsChanged;
    }

    protected override async Task OnParametersSetAsync() {
        if (isDisposed) {
            return;
        }
        if (WindowVisibility.IsHidden && HasVoiceOwnerActivity()) {
            SetVoiceStatus("Audio off", "neutral");
            await ResetVoiceOwnerAsync();
            if (isDisposed) {
                return;
            }
        }
        var execution = (PersistedActivityStreamId, PersistedExecutionRunId, PersistedActiveChatRunState);
        var executionChanged = observedExecution != execution;
        observedExecution = execution;
        var requested = (PreferredAgentId, PreferredSessionId, PreferredAgent, DisplayMode);
        if (parameterTarget == requested) {
            if (PersistedActivityStreamId is not null) {
                activeActivityStreamId = PersistedActivityStreamId;
                if (executionChanged && !isBusy && trackedChatOperation.IsCompleted &&
                        selectedAgentId is { } agentId && selectedSessionId is { } sessionId) {
                    await LoadTargetAsync(agentId, sessionId, refreshCatalog: false, throwOnFailure: false,
                        runId: PersistedExecutionRunId, preserveEffects: true);
                }
            }
            return;
        }
        var previous = parameterTarget;
        parameterTarget = requested;
        if (previous.HasValue && chatSession.MatchesAccepted(PreferredAgentId, PreferredSessionId)
            && previous.Value.Preferred == PreferredAgent && previous.Value.Mode == DisplayMode) {
            return;
        }
        await LoadTargetAsync(PreferredAgentId ?? (IsFocusedFloating ? null : selectedAgentId), PreferredSessionId,
            refreshCatalog: true, throwOnFailure: false, runId: PersistedExecutionRunId, usePreferredAgent: true);
        activeActivityStreamId = PersistedActivityStreamId ?? activeActivityStreamId;
    }

    private Task LoadAsync() => LoadTargetAsync(PreferredAgentId ?? selectedAgentId,
        PreferredSessionId ?? selectedSessionId, refreshCatalog: true, throwOnFailure: false);

    private async Task PublishAgentObservationAsync(long generation) {
        if (!chatSession.IsCurrent(generation) || publishedAgentRevision == chatSession.AgentRevision) {
            return;
        }
        publishedAgentRevision = chatSession.AgentRevision;
        await SelectedAgentChanged.InvokeAsync(selectedAgent);
    }

    private void ResetTargetEffects() {
        RetireHistoricalReceiptRead();
        effectOwner++;
        composerGeneration++;
        attachmentRead?.Cancel();
        attachmentRead = null;
        trackedChatOperation = Task.CompletedTask;
        sessionStartRejection = null;
        recoveryTarget = null;
        effectRecovery = null;
        effectLeaseReleaseUnconfirmed = false;
        effectActivityFinalizationFailed = false;
        pendingUserPrompt = "";
        effectRecoveryProfile = null;
        draftPrompt = "";
        draftAttachmentPaths = [];
        composerKey++;
        ProtectUnsentDraft();
        isBusy = false;
        activeActivityStreamId = null;
        settledWorkspaceRefresh = null;
        activeWorkspaceRefreshRunId = null;
        switchDialogOpen = false;
        runStateText = "";
        runStateTone = "neutral";
    }

    private async Task RefreshAsync() {
        await LoadAsync();
    }

    private Task SelectAgentAsync(Guid agentId)
        => agentId != selectedAgentId && !CanChangeThread() ? Task.CompletedTask
            : LoadTargetAsync(agentId, null, refreshCatalog: false, throwOnFailure: false);

    private Task SelectSessionAsync(Guid sessionId) => selectedAgentId is { } agentId
        ? sessionId != selectedSessionId && !CanChangeThread() ? Task.CompletedTask
            : LoadTargetAsync(agentId, sessionId, refreshCatalog: false, throwOnFailure: false) : Task.CompletedTask;

    private async Task CreateThreadAsync() {
        if (selectedAgentId is not { } agentId || isBusy || !IsFocusedFloating && !CanChangeThread()) {
            return;
        }
        var generation = chatSession.Generation;
        var owner = ++effectOwner;
        var handle = ActiveChatHandleId;
        isBusy = true;
        try {
            if (handle.HasValue) {
                await ChatLauncher.StartNewChatAsync(agentId);
                return;
            }
            var created = await WorkspaceService.GetOrCreateChatSessionAsync(agentId);
            if (!chatSession.IsCurrent(generation) || owner != effectOwner) {
                return;
            }
            await LoadTargetAsync(agentId, created.Id, refreshCatalog: false, throwOnFailure: true);
            if (chatSession.IsCurrent(generation + 1) && chatSession.MatchesAccepted(agentId, created.Id)) {
                SetMessage("Ready", "success", "New thread created.");
            }
        } catch (Exception exception) {
            LogOperationFailure(exception, agentId, null, handle, "create thread", false);
            if (owner == effectOwner && !isDisposed) {
                SetMessage("Attention", "danger", "The thread could not be created. Refresh before trying again.");
            }
        } finally {
            if (owner == effectOwner) {
                isBusy = false;
            }
        }
    }

    private (Type Render, Type Logger)? submissionNotificationFailure;

    private void HandleSubmissionsChanged() => _ = RefreshSubmissionsAsync();

    private async Task RefreshSubmissionsAsync() {
        try {
            if (!isDisposed) {
                await InvokeAsync(StateHasChanged);
            }
        } catch (Exception failure) {
            try {
                Logger.LogWarning("Retained chat submissions could not be rendered. AgentId={AgentId} FailureType={FailureType}.",
                    selectedAgentId, failure.GetType().Name);
            } catch (Exception diagnosticFailure) {
                submissionNotificationFailure = (failure.GetType(), diagnosticFailure.GetType());
            }
        }
    }

    private bool MatchesSubmissionTarget(AgentChatSubmission submission)
        => !isDisposed && submission.AgentId == selectedAgentId && submission.SessionId == selectedSessionId &&
           submission.HandleId == ActiveChatHandleId && submission.ProfileGeneration == ProfileGenerationSource.GetGeneration() &&
           (submission.Stream is null || submission.Stream.DatabaseProfileGeneration == submission.ProfileGeneration);

    private bool CanRestoreSubmission(AgentChatSubmission submission)
        => MatchesSubmissionTarget(submission) && submission.Stream is not null && submission.State == AgentChatSubmissionState.NotSent &&
           !isBusy && trackedChatOperation.IsCompleted && string.IsNullOrEmpty(draftPrompt) && draftAttachmentPaths.Count == 0;

    private void RestoreSubmittedDraftIfUnchanged(Guid submissionId, long submittedComposerGeneration) {
        var retained = Submissions.Snapshot().SingleOrDefault(item => item.Id == submissionId);
        if (retained?.Stream is not null && MatchesSubmissionTarget(retained) && composerGeneration == submittedComposerGeneration &&
                string.IsNullOrEmpty(draftPrompt) && draftAttachmentPaths.Count == 0) {
            RestoreSubmissionCore(retained);
        }
    }

    private void RestoreSubmission(AgentChatSubmission submission) {
        if (CanRestoreSubmission(submission)) {
            RestoreSubmissionCore(submission);
        }
    }

    private void RestoreSubmissionCore(AgentChatSubmission submission) {
        if (Submissions.TryTakeNotSent(submission, out var retained)) {
            draftPrompt = retained!.Draft;
            draftAttachmentPaths = retained.AttachmentPaths;
            composerGeneration++;
            composerKey++;
            ProtectUnsentDraft();
        }
    }

    private Task HandleDraftPromptChangedAsync(string value) {
        draftPrompt = value;
        composerGeneration++;
        ProtectUnsentDraft();
        return Task.CompletedTask;
    }

    private Task InsertPromptGalleryContentAsync(string content, long generation) {
        if (!chatSession.IsCurrent(generation)) {
            return Task.CompletedTask;
        }
        ArgumentException.ThrowIfNullOrWhiteSpace(content);
        composerGeneration++;
        var normalizedContent = content.Trim();
        draftPrompt = string.IsNullOrWhiteSpace(draftPrompt)
            ? normalizedContent
            : $"{draftPrompt.TrimEnd()}{Environment.NewLine}{Environment.NewLine}{normalizedContent}";
        composerKey++;
        ProtectUnsentDraft();
        return Task.CompletedTask;
    }

    private Task SendMessageAsync() => SendMessageCoreAsync(null);

    private string? ProjectPlanningUnavailableReason() {
        if (selectedAgent is null) {
            return "Select an agent to plan project tasks.";
        }
        if (IsFocusedFloating) {
            if (!HasProjectPlanningContext) {
                return "Open Project Structure and follow its context to plan tasks.";
            }
            var access = AgentProjectStructureAccessMetadata.Read(selectedAgent.ConfigurationJson);
            if (!selectedAgent.Permissions.CanUseTools || !(access.CanWrite || access.CanWriteTasks)) {
                return "Task planning requires permission to use tools and write project tasks.";
            }
        }
        if (draftAttachmentPaths.Count > 0) {
            return "Remove attachments before planning project tasks.";
        }
        return string.IsNullOrWhiteSpace(draftPrompt) ? "Enter a prompt to plan project tasks." : null;
    }

    private Task SendMessageCoreAsync(AgentPlanningOwner? planningOwner) {
        if (!selectedAgentId.HasValue) {
            SetMessage("Heads up", "warning", "Select a technical agent before sending a prompt.");
            return Task.CompletedTask;
        }

        if (BlocksNewMessage) {
            SetMessage(
                "Chat is still active",
                "warning",
                IsWaitingForEffectContinuation
                    ? "The original run still requires explicit continuation. Keep the current draft while checking its receipts."
                    : PersistedActiveChatRunState == ActiveAgentChatRunState.AwaitingApproval ||
                workspace?.SelectedRun?.PendingApprovals.Count > 0
                    ? "Resolve the pending approval before sending another prompt."
                    : "Wait for the current execution to finish before sending another prompt.");
            SynchronizeActiveChatRunState();
            return Task.CompletedTask;
        }

        if (planningOwner is not null && ProjectPlanningUnavailableReason() is { } reason) {
            SetMessage("Task planning unavailable", "info", reason);
            return Task.CompletedTask;
        }

        var prompt = BuildPromptWithAttachments();
        if (string.IsNullOrWhiteSpace(prompt)) {
            SetMessage("Heads up", "warning", "Enter a prompt before sending it.");
            return Task.CompletedTask;
        }

        var executionAgentId = selectedAgentId.Value;
        var executionSessionId = selectedSessionId;
        var executionWorkspaceGeneration = chatSession.Generation;
        var executionHandleId = ActiveChatHandleId;
        var executionAttachmentPaths = draftAttachmentPaths.Select(RelativeAttachmentPath.NormalizeOrNull).OfType<string>().ToImmutableArray();
        if (!Submissions.TryReserve(executionAgentId, executionSessionId, executionHandleId,
                ProfileGenerationSource.GetGeneration(), draftPrompt, prompt, executionAttachmentPaths, out var submission, planningOwner)) {
            SetMessage("Submitted prompts retained", "warning",
                "Review or discard a retained submission before sending more. Your current draft has not changed.");
            return Task.CompletedTask;
        }
        if (!TryBeginChatOperation(executionHandleId)) {
            Submissions.Complete(submission!.Id);
            SetMessage("Chat is still active", "warning", "Wait for the current execution to finish before sending another prompt.");
            return Task.CompletedTask;
        }

        sessionStartRejection = null;
        recoveryTarget = null;
        effectRecovery = null;
        pendingUserCreatedAtUtc = DateTimeOffset.UtcNow;
        effectRecoveryProfile = null;
        pendingUserPrompt = draftPrompt;
        draftPrompt = string.Empty;
        draftAttachmentPaths = [];
        var submittedComposerGeneration = ++composerGeneration;
        composerKey++;
        ProtectUnsentDraft();
        runStateText = UpdatingWorkspaceContextRunState;
        runStateTone = "info";
        StateHasChanged();
        trackedChatOperation = RunMessageOperationAsync(
            executionAgentId,
            executionSessionId,
            executionWorkspaceGeneration,
            executionHandleId,
            prompt,
            executionAttachmentPaths,
            submission!,
            submittedComposerGeneration,
            effectOwner);
        return Task.CompletedTask;
    }

    private async Task RunMessageOperationAsync(
        Guid executionAgentId,
        Guid? executionSessionId,
        long executionWorkspaceGeneration,
        AgentChatHandleId? executionHandleId,
        string prompt,
        IReadOnlyList<string> attachmentPaths,
        AgentChatSubmission submission,
        long submittedComposerGeneration,
        long owner) {
        var executionCompleted = false;
        var submissionObserved = false;
        var continuationWorkspaceGeneration = executionWorkspaceGeneration;
        AgentExecutionActivityStreamId? executionStreamId = null;
        try {
            viewLifetimeToken.ThrowIfCancellationRequested();
            var operation = ChatExecutionOrchestrator.StartSendMessage(
                new AgentChatSendRequest(
                    executionAgentId,
                    executionSessionId,
                    prompt) {
                    AttachmentPaths = attachmentPaths,
                    ConversationHandleId = executionHandleId,
                    PlanningOwner = submission.PlanningOwner
                });
            Submissions.BindStream(submission.Id, operation.StreamId);
            activeActivityStreamId = operation.StreamId;
            executionStreamId = operation.StreamId;
            var completion = Submissions.ObserveAsync(submission.Id, operation.Completion);
            submissionObserved = true;
            await RefreshSubmissionsAsync();
            var result = await completion.WaitAsync(viewLifetimeToken);
            executionCompleted = true;
            if (!IsOperationTargetCurrent(
                    executionAgentId,
                    executionSessionId,
                    executionHandleId,
                    owner)) {
                LogDetachedCompletion(executionAgentId, result.ChatSessionId, executionHandleId, "send");
                return;
            }

            if (result.EffectContinuation is { } continuation) {
                ObserveEffectContinuation(continuation, executionAgentId, result.ChatSessionId, operation.StreamId);
            }
            continuationWorkspaceGeneration = unchecked(chatSession.Generation + 1);
            await LoadWorkspaceAsync(executionAgentId, result.ChatSessionId,
                result.State == ExecutionState.WaitingOnTool ? result.ExecutionRunId : null);
            if (chatSession.Generation != continuationWorkspaceGeneration ||
                selectedAgentId != executionAgentId ||
                selectedSessionId != result.ChatSessionId) {
                return;
            }

            if (result.EffectContinuation is not null) {
                ShowEffectContinuation();
                return;
            }
            SetMessage("Ready", "success", "Prompt sent through the integrated runtime.");
            if (isVoiceModeEnabled && SelectedAgentVoiceAccess.Routing?.Speech?.IsEnabled != false &&
                result.AssistantMessage is { Content: var spokenContent } && !string.IsNullOrWhiteSpace(spokenContent)) {
                await SpeakTextAsync(spokenContent);
            }
        } catch (OperationCanceledException) when (viewLifetimeToken.IsCancellationRequested) {
            return;
        } catch (Exception exception) when (exception is AgentExecutionActivityPublicationException { HasEffectOutcome: true } or
                AgentEffectReconciliationIncompleteException or AgentEffectReconciliationCleanupException or AgentEffectReconciliationLeaseException or
                AgentToolReceiptAccessDeniedException or AgentToolReceiptReadUnavailableException) {
            if (!submissionObserved) {
                Submissions.RecordFailure(submission.Id, exception);
            }
            if (executionStreamId is not null && IsOperationTargetCurrent(executionAgentId, executionSessionId, executionHandleId, owner) &&
                    executionStreamId.DatabaseProfileGeneration == ProfileGenerationSource.GetGeneration()) {
                ObserveEffectFailure(exception, executionAgentId, executionSessionId, executionStreamId);
            } else {
                LogDetachedOperationFailure(exception, executionAgentId, executionSessionId, executionHandleId, "send");
            }
        } catch (AgentChatAdmissionRejectedException exception) when (!executionCompleted) {
            var originalTarget = exception.AgentId == executionAgentId && exception.ChatSessionId == executionSessionId;
            if (!submissionObserved) {
                Submissions.RecordFailure(submission.Id, exception);
            }
            if (originalTarget && IsOperationTargetCurrent(executionAgentId, executionSessionId, executionHandleId, owner)) {
                RestoreSubmittedDraftIfUnchanged(submission.Id, submittedComposerGeneration);
                ResolveRunState();
                SetMessage("Prompt not sent", "warning", exception.Message);
            }
            LogOperationFailure(exception, executionAgentId, executionSessionId, executionHandleId, "send", false);
        } catch (AgentChatSessionBlockedException exception) when (!executionCompleted) {
            if (!submissionObserved) {
                Submissions.RecordFailure(submission.Id, exception);
            }
            Logger.LogWarning(
                "Agent chat start was rejected. AgentId={AgentId} ChatSessionId={ChatSessionId} ExecutionRunId={ExecutionRunId} Reason={Reason}.",
                exception.AgentId, exception.ChatSessionId, exception.ExecutionRunId, exception.Reason);
            if (exception.AgentId == executionAgentId &&
                exception.ChatSessionId == executionSessionId &&
                executionStreamId?.DatabaseProfileGeneration == ProfileGenerationSource.GetGeneration() &&
                chatSession.IsCurrent(chatSession.Generation) &&
                IsOperationTargetCurrent(executionAgentId, executionSessionId, executionHandleId, owner)) {
                RestoreSubmittedDraftIfUnchanged(submission.Id, submittedComposerGeneration);
                sessionStartRejection = exception;
                if (exception.Reason == AgentChatSessionBlockReason.UnresolvedEffects) {
                    recoveryTarget = new(exception.AgentId, exception.ChatSessionId, exception.ExecutionRunId, executionStreamId);
                }
                ResolveRunState();
                SetMessage("Prompt not sent", "warning", exception.Message);
            }
        } catch (AgentChatRunFailedException exception) {
            if (!submissionObserved) {
                Submissions.RecordFailure(submission.Id, exception);
            }
            if (isDisposed) {
                LogDetachedRunFailure(exception, executionHandleId, "send");
                return;
            }
            if (exception.AgentId == executionAgentId &&
                (!executionSessionId.HasValue ||
                 exception.ChatSessionId == executionSessionId) &&
                IsOperationTargetCurrent(
                    executionAgentId,
                    executionSessionId,
                    executionHandleId,
                    owner)) {
                var reloadGeneration = chatSession.Generation;
                var workspaceReloaded = await TryReloadFailedWorkspaceAsync(exception);
                if (WasFailedRunReloadSuperseded(reloadGeneration) ||
                    selectedAgentId != exception.AgentId ||
                    selectedSessionId != exception.ChatSessionId) {
                    LogInactiveSelectionRunFailure(
                        exception,
                        executionHandleId,
                        "send");
                    return;
                }

                SetMessage(
                    "Attention",
                    "danger",
                    BuildFailedRunMessage(
                        exception.SanitizedDisplayMessage,
                        workspaceReloaded));
                return;
            }

            LogInactiveSelectionRunFailure(
                exception,
                executionHandleId,
                "send");
        } catch (Exception exception) {
            if (!submissionObserved) {
                Submissions.RecordFailure(submission.Id, exception);
            }
            if (isDisposed) {
                LogDetachedOperationFailure(exception, executionAgentId, executionSessionId, executionHandleId, "send");
                return;
            }
            LogOperationFailure(
                exception,
                executionAgentId,
                executionSessionId,
                executionHandleId,
                "send",
                executionCompleted);
            if (IsOperationWorkspaceCurrent(
                    executionAgentId,
                    executionSessionId,
                    continuationWorkspaceGeneration)) {
                ResolveRunState();
                SetMessage(
                    executionCompleted ? "Refresh needed" : "Attention",
                    executionCompleted ? "warning" : "danger",
                    executionCompleted
                        ? "The prompt completed, but the latest thread state could not be loaded. Reload this thread to see the persisted result."
                        : "The outcome is unconfirmed. The original submission is retained; inspect the original activity before sending another prompt.");
            }
        } finally {
            if (owner == effectOwner && !isDisposed) {
                pendingUserPrompt = string.Empty;
                isBusy = false;
                if (runStateText == UpdatingWorkspaceContextRunState) {
                    ResolveRunState();
                }
            }

            await FinishChatOperationAsync(executionHandleId, executionAgentId, executionSessionId, "send", owner);
        }
    }

    private Task HandleApprovalDecisionsAsync(IReadOnlyList<PendingToolApprovalDecision> decisions)
        => StartApprovalOperation(decisions, autoApprovePendingToolCalls: false);

    private Task ApproveConversationAsync()
        => StartApprovalOperation(decisions: null, autoApprovePendingToolCalls: true);

    private Task StartRunRecoveryAsync() {
        if (IsRunRecoveryBlocked) {
            return Task.CompletedTask;
        }
        var target = recoveryTarget!;
        var handleId = ActiveChatHandleId;
        if (!TryBeginChatOperation(handleId)) {
            return Task.CompletedTask;
        }
        trackedChatOperation = RunRecoveryOperationAsync(target, handleId, effectOwner);
        return Task.CompletedTask;
    }

    private async Task RunRecoveryOperationAsync(AgentChatRecoveryTarget rejection, AgentChatHandleId? handleId, long owner) {
        await Task.Yield();
        var rejectedStreamId = rejection.Stream;
        AgentExecutionActivityStreamId? recoveryActivityStream = null;
        var executionCompleted = false;
        bool IsCurrent() => IsOperationTargetCurrent(rejection.AgentId, rejection.ChatSessionId, handleId, owner) &&
            rejectedStreamId.DatabaseProfileGeneration == ProfileGenerationSource.GetGeneration();
        try {
            if (!IsCurrent()) {
                return;
            }
            var operation = ChatExecutionOrchestrator.StartRunRecovery(rejection.AgentId, rejection.ChatSessionId,
                rejection.ExecutionRunId, rejectedStreamId);
            recoveryActivityStream = operation.StreamId;
            activeActivityStreamId = operation.StreamId;
            await InvokeAsync(StateHasChanged);
            var result = await operation.Completion.WaitAsync(viewLifetimeToken);
            executionCompleted = true;
            if (!IsCurrent()) {
                LogDetachedCompletion(rejection.AgentId, rejection.ChatSessionId, handleId, "recovery");
                return;
            }
            if (result.ExecutionRunId != rejection.ExecutionRunId || result.ChatSessionId != rejection.ChatSessionId) {
                throw new InvalidOperationException("Recovery returned a result for another run or thread.");
            }
            if (result.EffectContinuation is { } continuation) {
                ObserveEffectContinuation(continuation, rejection.AgentId, rejection.ChatSessionId, rejectedStreamId);
            }
            var expectedGeneration = unchecked(chatSession.Generation + 1);
            await LoadWorkspaceAsync(rejection.AgentId, rejection.ChatSessionId, rejection.ExecutionRunId,
                rejectedStreamId.DatabaseProfileGeneration);
            if (!IsCurrent() || !chatSession.IsCurrent(expectedGeneration)) {
                LogDetachedCompletion(rejection.AgentId, rejection.ChatSessionId, handleId, "recovery readback");
                return;
            }
            if (workspace?.SelectedRun is not { } saved || saved.Id != rejection.ExecutionRunId) {
                SetMessage("Refresh needed", "warning", "Recovery finished, but the original run could not be loaded. Refresh this thread to inspect its state.");
                return;
            }
            if (result.EffectContinuation is not null) {
                ShowEffectContinuation();
            } else if (saved.State == ExecutionState.Completed && saved.ToolAdmission?.HasUnresolvedEffects != true ||
                saved.State == ExecutionState.WaitingOnTool && saved.PendingApprovals.Count > 0) {
                sessionStartRejection = null;
                recoveryTarget = null;
                effectRecovery = null;
                effectRecoveryProfile = null;
                ResolveRunState();
                SetMessage(saved.State == ExecutionState.WaitingOnTool ? "Approval needed" : "Ready",
                    saved.State == ExecutionState.WaitingOnTool ? "warning" : "success",
                    saved.State == ExecutionState.WaitingOnTool ? "Review the original run's pending approvals." : "The original run was recovered. Your draft is ready to send.");
            } else {
                SetMessage("Recovery needs attention", "warning", "The original run still needs attention. Inspect its persisted state before retrying.");
            }
        } catch (OperationCanceledException) when (viewLifetimeToken.IsCancellationRequested) {
            return;
        } catch (AgentExecutionActivityPublicationException exception) when (exception.HasEffectOutcome) {
            if (IsCurrent()) {
                ObserveEffectFailure(exception, rejection.AgentId, rejection.ChatSessionId, rejectedStreamId,
                    recoveryActivityStream ?? throw new InvalidOperationException("Receipt recovery did not capture its activity attempt."));
            }
        } catch (AgentEffectReconciliationLeaseException exception) {
            if (IsCurrent()) {
                ObserveEffectFailure(exception, rejection.AgentId, rejection.ChatSessionId, rejectedStreamId);
            }
        } catch (AgentEffectReconciliationCleanupException exception) {
            if (IsCurrent()) {
                ObserveEffectFailure(exception, rejection.AgentId, rejection.ChatSessionId, rejectedStreamId);
            }
        } catch (AgentEffectReconciliationIncompleteException exception) {
            LogOperationFailure(exception, rejection.AgentId, rejection.ChatSessionId, handleId, "receipt-recovery", false);
            if (IsCurrent()) {
                ObserveEffectContinuation(exception.Continuation, rejection.AgentId, rejection.ChatSessionId, rejectedStreamId);
                if (exception.LeaseReleaseUnconfirmed) {
                    ObserveLeaseReleaseUnconfirmed();
                }
                ShowEffectContinuation();
            }
        } catch (AgentToolReceiptAccessDeniedException exception) {
            LogOperationFailure(exception, rejection.AgentId, rejection.ChatSessionId, handleId, "receipt-recovery", false);
            if (IsCurrent()) {
                ObserveReceiptReadFailure(AgentChatReceiptReadState.Denied);
            }
        } catch (AgentToolReceiptReadUnavailableException exception) {
            LogOperationFailure(exception, rejection.AgentId, rejection.ChatSessionId, handleId, "receipt-recovery", false);
            if (IsCurrent()) {
                ObserveReceiptReadFailure(AgentChatReceiptReadState.Unavailable);
            }
        } catch (Exception exception) {
            LogOperationFailure(exception, rejection.AgentId, rejection.ChatSessionId, handleId, "recovery", executionCompleted);
            if (IsCurrent()) {
                SetMessage(executionCompleted ? "Refresh needed" : "Recovery needs attention", "warning",
                    executionCompleted ? "Recovery finished, but its persisted state could not be loaded. Refresh this thread." :
                        "The original run could not be recovered. Inspect its persisted state before retrying.");
            }
        } finally {
            if (owner == effectOwner && !isDisposed) {
                isBusy = false;
            }
            await FinishChatOperationAsync(handleId, rejection.AgentId, rejection.ChatSessionId, "recovery", owner,
                rejectedStreamId.DatabaseProfileGeneration);
        }
    }

    private Task StartApprovalOperation(
        IReadOnlyList<PendingToolApprovalDecision>? decisions,
        bool autoApprovePendingToolCalls) {
        if (!selectedAgentId.HasValue || !selectedSessionId.HasValue) {
            return Task.CompletedTask;
        }

        var executionAgentId = selectedAgentId.Value;
        var executionSessionId = selectedSessionId.Value;
        var executionWorkspaceGeneration = chatSession.Generation;
        var executionHandleId = ActiveChatHandleId;
        var capturedDecisions = decisions?.ToImmutableArray() ?? workspace?.SelectedRun?.PendingApprovals
            .Select(item => new PendingToolApprovalDecision(item.ApprovalId, true)).ToImmutableArray() ?? [];
        if (capturedDecisions.IsEmpty) {
            return Task.CompletedTask;
        }
        if (!TryBeginChatOperation(executionHandleId)) {
            return Task.CompletedTask;
        }

        trackedChatOperation = RunApprovalOperationAsync(
            executionAgentId,
            executionSessionId,
            executionWorkspaceGeneration,
            executionHandleId,
            capturedDecisions,
            autoApprovePendingToolCalls,
            effectOwner);
        return Task.CompletedTask;
    }

    private async Task RunApprovalOperationAsync(
        Guid executionAgentId,
        Guid executionSessionId,
        long executionWorkspaceGeneration,
        AgentChatHandleId? executionHandleId,
        IReadOnlyList<PendingToolApprovalDecision> decisions,
        bool autoApprovePendingToolCalls,
        long owner) {
        await Task.Yield();
        var executionCompleted = false;
        var continuationWorkspaceGeneration = executionWorkspaceGeneration;
        var approved = true;
        AgentExecutionActivityStreamId? executionStreamId = null;
        try {
            viewLifetimeToken.ThrowIfCancellationRequested();
            var effectiveDecisions = decisions;
            if (effectiveDecisions.Count == 0) {
                return;
            }

            approved = effectiveDecisions.All(item => item.Approved);
            var operation = ChatExecutionOrchestrator.StartApprovalContinuation(
                executionAgentId,
                executionSessionId,
                effectiveDecisions,
                autoApprovePendingToolCalls);
            executionStreamId = operation.StreamId;
            if (owner == effectOwner && !isDisposed) {
                activeActivityStreamId = operation.StreamId;
                await InvokeAsync(StateHasChanged);
            }
            var result = await operation.Completion.WaitAsync(viewLifetimeToken);
            executionCompleted = true;
            if (!IsOperationTargetCurrent(
                    executionAgentId,
                    executionSessionId,
                    executionHandleId,
                    owner)) {
                LogDetachedCompletion(executionAgentId, executionSessionId, executionHandleId, "approval");
                return;
            }

            if (result.EffectContinuation is { } continuation) {
                ObserveEffectContinuation(continuation, executionAgentId, executionSessionId, operation.StreamId);
            }
            continuationWorkspaceGeneration = unchecked(chatSession.Generation + 1);
            await LoadWorkspaceAsync(executionAgentId, executionSessionId,
                result.State == ExecutionState.WaitingOnTool ? result.ExecutionRunId : null);
            if (chatSession.Generation != continuationWorkspaceGeneration ||
                selectedAgentId != executionAgentId ||
                selectedSessionId != executionSessionId) {
                return;
            }

            if (result.EffectContinuation is not null) {
                ShowEffectContinuation();
                return;
            }
            SetMessage(
                approved ? "Ready" : "Heads up",
                approved ? "success" : "warning",
                approved
                    ? autoApprovePendingToolCalls
                        ? "Approval resumed the run and enabled remaining approvals for the active execution."
                        : "Approval resumed the run."
                    : "The decisions were submitted; rejected proposals will not execute and the thread was refreshed.");
        } catch (OperationCanceledException) when (viewLifetimeToken.IsCancellationRequested) {
            return;
        } catch (Exception exception) when (exception is AgentExecutionActivityPublicationException { HasEffectOutcome: true } or
                AgentEffectReconciliationIncompleteException or AgentEffectReconciliationCleanupException or AgentEffectReconciliationLeaseException or
                AgentToolReceiptAccessDeniedException or AgentToolReceiptReadUnavailableException) {
            if (executionStreamId is not null && IsOperationTargetCurrent(executionAgentId, executionSessionId, executionHandleId, owner) &&
                    executionStreamId.DatabaseProfileGeneration == ProfileGenerationSource.GetGeneration()) {
                ObserveEffectFailure(exception, executionAgentId, executionSessionId, executionStreamId);
            }
        } catch (AgentChatRunFailedException exception) when (isDisposed) {
            LogDetachedRunFailure(
                exception,
                executionHandleId,
                "approval");
        } catch (Exception exception) when (isDisposed) {
            LogDetachedOperationFailure(exception, executionAgentId, executionSessionId, executionHandleId, "approval");
        } catch (AgentChatRunFailedException exception) {
            if (exception.AgentId == executionAgentId &&
                exception.ChatSessionId == executionSessionId &&
                IsOperationTargetCurrent(
                    executionAgentId,
                    executionSessionId,
                    executionHandleId,
                    owner)) {
                var reloadGeneration = chatSession.Generation;
                var workspaceReloaded = await TryReloadFailedWorkspaceAsync(exception);
                if (WasFailedRunReloadSuperseded(reloadGeneration) ||
                    selectedAgentId != exception.AgentId ||
                    selectedSessionId != exception.ChatSessionId) {
                    LogInactiveSelectionRunFailure(
                        exception,
                        executionHandleId,
                        "approval");
                    return;
                }

                SetMessage(
                    "Attention",
                    "danger",
                    BuildFailedRunMessage(
                        exception.SanitizedDisplayMessage,
                        workspaceReloaded));
                return;
            }

            LogInactiveSelectionRunFailure(
                exception,
                executionHandleId,
                "approval");
        } catch (AgentApprovalCheckpointUnavailableException exception) {
            LogOperationFailure(exception, executionAgentId, executionSessionId, executionHandleId, "approval", false);
            if (IsOperationTargetCurrent(executionAgentId, executionSessionId, executionHandleId, owner)) {
                SetMessage("Attention", "warning", exception.Message);
            }
        } catch (Exception exception) {
            LogOperationFailure(
                exception,
                executionAgentId,
                executionSessionId,
                executionHandleId,
                "approval",
                executionCompleted);
            if (IsOperationWorkspaceCurrent(
                    executionAgentId,
                    executionSessionId,
                    continuationWorkspaceGeneration)) {
                SetMessage(
                    executionCompleted ? "Refresh needed" : "Attention",
                    executionCompleted ? "warning" : "danger",
                    executionCompleted
                        ? "The approval completed, but the latest thread state could not be loaded. Reload this thread to see the persisted result."
                        : "The approval could not be completed. Retry, or inspect runtime details for the persisted failure.");
            }
        } finally {
            if (owner == effectOwner && !isDisposed) {
                isBusy = false;
            }
            await FinishChatOperationAsync(executionHandleId, executionAgentId, executionSessionId, "approval", owner);
        }
    }

    private Task CancelPendingApprovalsAsync() {
        if (workspace?.SelectedRun is not { PendingApprovals.Count: > 0, CompletedAtUtc: null } run ||
            selectedAgentId is not { } agentId || selectedSessionId is not { } sessionId ||
            !TryBeginChatOperation(ActiveChatHandleId)) {
            return Task.CompletedTask;
        }
        trackedChatOperation = CancelPendingApprovalsCoreAsync(run.Id, agentId, sessionId,
            ActiveChatHandleId, effectOwner, ProfileGenerationSource.GetGeneration());
        return trackedChatOperation;
    }

    private async Task CancelPendingApprovalsCoreAsync(Guid runId, Guid agentId, Guid sessionId,
        AgentChatHandleId? handleId, long owner, DatabaseProfileGeneration profileGeneration) {
        var committed = false;
        try {
            viewLifetimeToken.ThrowIfCancellationRequested();
            var operation = ChatExecutionOrchestrator.StartPendingApprovalCancellation(agentId, sessionId, runId);
            activeActivityStreamId = operation.StreamId;
            var result = await operation.Completion.WaitAsync(viewLifetimeToken);
            if (result.Run.Id != runId || result.Run.AgentId != agentId || result.Run.ChatSessionId != sessionId ||
                result.Run.Outcome != RunOutcome.Cancelled) {
                throw new InvalidOperationException("Cancellation returned an unexpected execution receipt.");
            }
            committed = true;
            if (!IsOperationTargetCurrent(agentId, sessionId, handleId, owner) ||
                ProfileGenerationSource.GetGeneration() != profileGeneration) {
                return;
            }
            await LoadWorkspaceAsync(agentId, sessionId);
            if (IsOperationTargetCurrent(agentId, sessionId, handleId, owner) &&
                ProfileGenerationSource.GetGeneration() == profileGeneration) {
                SetMessage("Cancelled", "warning", "The pending run was cancelled. Undispatched tools will not execute.");
            }
        } catch (OperationCanceledException) when (viewLifetimeToken.IsCancellationRequested) {
            return;
        } catch (Exception exception) {
            LogOperationFailure(exception, agentId, sessionId, handleId, "approval-cancellation", committed);
            if (IsOperationTargetCurrent(agentId, sessionId, handleId, owner) &&
                ProfileGenerationSource.GetGeneration() == profileGeneration) {
                SetMessage(committed ? "Refresh needed" : "Attention", "warning", committed
                    ? "The run was cancelled, but the thread could not be refreshed. Reopen it to read the persisted result."
                    : "Cancellation could not be confirmed. Refresh the thread before taking another action.");
            }
        } finally {
            if (owner == effectOwner && !isDisposed) {
                isBusy = false;
            }
            await FinishChatOperationAsync(handleId, agentId, sessionId, "approval-cancellation", owner, profileGeneration);
        }
    }

    private Task ApplyPlanningActionAsync(AgentPlanningActionRequest? request) {
        if (request is null || selectedAgentId is not { } agentId || !chatSession.CanApplyPlanningAction(request) ||
                !TryBeginChatOperation(ActiveChatHandleId)) {
            return Task.CompletedTask;
        }
        trackedChatOperation = ApplyPlanningActionCoreAsync(agentId, request, ActiveChatHandleId,
            effectOwner, chatSession.Generation, ProfileGenerationSource.GetGeneration());
        return Task.CompletedTask;
    }

    private async Task ApplyPlanningActionCoreAsync(Guid agentId, AgentPlanningActionRequest request,
        AgentChatHandleId? handleId, long owner, long generation, DatabaseProfileGeneration profile) {
        var confirmed = false;
        try {
            viewLifetimeToken.ThrowIfCancellationRequested();
            var operation = ChatExecutionOrchestrator.StartPlanningAction(agentId, request);
            activeActivityStreamId = operation.StreamId;
            var result = await operation.Completion.WaitAsync(viewLifetimeToken);
            if (result.Run.Id != request.Expected.ExecutionRunId || result.Run.AgentId != agentId ||
                    result.Run.ChatSessionId != request.ChatSessionId) {
                throw new InvalidOperationException("The planning action returned an unexpected execution receipt.");
            }
            confirmed = true;
            if (!chatSession.IsCurrent(generation) || !IsOperationTargetCurrent(agentId, request.ChatSessionId, handleId, owner)) {
                LogDetachedCompletion(agentId, request.ChatSessionId, handleId, "planning action");
                return;
            }
            generation = unchecked(chatSession.Generation + 1);
            await LoadWorkspaceAsync(agentId, request.ChatSessionId, request.Expected.ExecutionRunId, profile);
        } catch (OperationCanceledException) when (viewLifetimeToken.IsCancellationRequested) {
            return;
        } catch (Exception exception) {
            LogOperationFailure(exception, agentId, request.ChatSessionId, handleId, "planning action", confirmed);
            if (chatSession.IsCurrent(generation) && IsOperationTargetCurrent(agentId, request.ChatSessionId, handleId, owner)) {
                chatSession.MarkPlanningActionUnconfirmed(generation);
                SetMessage(confirmed ? "Refresh needed" : "Planning outcome unconfirmed", "warning", confirmed
                    ? "The planning action was recorded, but this view could not refresh. Reload the original run to read its current state."
                    : "The planning action could not be confirmed. Reload the original run before taking another action; your draft is preserved.");
            }
        } finally {
            if (owner == effectOwner && !isDisposed) {
                isBusy = false;
            }
            await FinishChatOperationAsync(handleId, agentId, request.ChatSessionId, "planning action", owner, profile);
        }
    }

    private bool TryBeginChatOperation(AgentChatHandleId? handleId) {
        if (isDisposed || isBusy || !trackedChatOperation.IsCompleted) {
            return false;
        }

        if (handleId.HasValue && !FloatingChatCoordinator.TryBeginOperation(handleId.Value)) {
            return false;
        }

        isBusy = true;
        activeOperationHandle = handleId;
        effectOwner++;
        return true;
    }

    private bool IsOperationTargetCurrent(
        Guid agentId,
        Guid? sessionId,
        AgentChatHandleId? handleId,
        long owner) {
        return !isDisposed &&
               owner == effectOwner &&
               ActiveChatHandleId == handleId &&
               selectedAgentId == agentId &&
               selectedSessionId == sessionId;
    }

    private bool IsOperationWorkspaceCurrent(
        Guid agentId,
        Guid? sessionId,
        long workspaceGeneration) {
        return !isDisposed &&
               workspaceGeneration == chatSession.Generation &&
               selectedAgentId == agentId &&
               selectedSessionId == sessionId;
    }

    private async Task FinishChatOperationAsync(
        AgentChatHandleId? handleId,
        Guid agentId,
        Guid? sessionId,
        string operationKind,
        long owner,
        DatabaseProfileGeneration? expectedProfileGeneration = null) {
        if (isDisposed) {
            return;
        }
        try {
            ReconcileActiveChatRunState(handleId);
            if (activeOperationHandle == handleId) {
                activeOperationHandle = null;
            }
            if (!isDisposed && owner == effectOwner) {
                trackedChatOperation = Task.CompletedTask;
            }
            if (!isDisposed && owner == effectOwner &&
                (!expectedProfileGeneration.HasValue || expectedProfileGeneration.Value == ProfileGenerationSource.GetGeneration())) {
                SynchronizeActiveChatRunState();
                await InvokeAsync(StateHasChanged);
            }
        } catch (Exception exception) {
            Logger.LogError(
                "Detached agent chat operation cleanup failed. Operation={OperationKind} AgentId={AgentId} ChatSessionId={ChatSessionId} HandleId={HandleId} FailureType={FailureType}.",
                operationKind,
                agentId,
                sessionId,
                handleId?.Value,
                exception.GetType().Name);
        }
    }

    private void LogDetachedCompletion(Guid agentId, Guid? sessionId, AgentChatHandleId? handleId, string operationKind)
        => Logger.LogInformation("Agent chat execution completed outside its original target. Operation={OperationKind} AgentId={AgentId} ChatSessionId={ChatSessionId} HandleId={HandleId}",
            operationKind, agentId, sessionId, handleId?.Value);

    private void LogDetachedOperationFailure(
        Exception exception,
        Guid agentId,
        Guid? sessionId,
        AgentChatHandleId? handleId,
        string operationKind) {
        Logger.LogWarning(
            "Detached agent chat operation finished after its panel was disposed. Operation={OperationKind} AgentId={AgentId} ChatSessionId={ChatSessionId} HandleId={HandleId} FailureType={FailureType}.",
            operationKind,
            agentId,
            sessionId,
            handleId?.Value,
            exception.GetType().Name);
    }

    private void LogOperationFailure(
        Exception exception,
        Guid agentId,
        Guid? sessionId,
        AgentChatHandleId? handleId,
        string operationKind,
        bool executionCompleted) {
        Logger.LogWarning(
            "Agent chat operation failed. Operation={OperationKind} AgentId={AgentId} ChatSessionId={ChatSessionId} HandleId={HandleId} ExecutionCompleted={ExecutionCompleted} FailureType={FailureType}.",
            operationKind,
            agentId,
            sessionId,
            handleId?.Value,
            executionCompleted,
            exception.GetType().Name);
    }

    private void LogDetachedRunFailure(
        AgentChatRunFailedException exception,
        AgentChatHandleId? handleId,
        string operationKind) {
        Logger.LogWarning(
            "Detached agent chat run failed after its panel was disposed. Operation={OperationKind} AgentId={AgentId} ChatSessionId={ChatSessionId} ExecutionRunId={ExecutionRunId} HandleId={HandleId} FailureCategory={FailureCategory}.",
            operationKind,
            exception.AgentId,
            exception.ChatSessionId,
            exception.ExecutionRunId,
            handleId?.Value,
            exception.FailureCategory);
    }

    private void LogInactiveSelectionRunFailure(
        AgentChatRunFailedException exception,
        AgentChatHandleId? handleId,
        string operationKind) {
        Logger.LogWarning(
            "Agent chat run failure did not match the active panel selection. Operation={OperationKind} AgentId={AgentId} ChatSessionId={ChatSessionId} ExecutionRunId={ExecutionRunId} SelectedAgentId={SelectedAgentId} SelectedChatSessionId={SelectedChatSessionId} HandleId={HandleId} FailureCategory={FailureCategory}.",
            operationKind,
            exception.AgentId,
            exception.ChatSessionId,
            exception.ExecutionRunId,
            selectedAgentId,
            selectedSessionId,
            handleId?.Value,
            exception.FailureCategory);
    }

    private async Task<bool> TryReloadFailedWorkspaceAsync(
        AgentChatRunFailedException exception) {
        try {
            await LoadWorkspaceAsync(
                exception.AgentId,
                exception.ChatSessionId,
                exception.ExecutionRunId);
            return !isDisposed &&
                   selectedAgentId == exception.AgentId &&
                   selectedSessionId == exception.ChatSessionId &&
                   workspace?.SelectedRun?.Id == exception.ExecutionRunId;
        } catch (Exception reloadException) {
            Logger.LogWarning(
                "Unable to reload the persisted failed agent run. AgentId={AgentId} ChatSessionId={ChatSessionId} ExecutionRunId={ExecutionRunId} FailureCategory={FailureCategory} ReloadFailureType={ReloadFailureType}.",
                exception.AgentId,
                exception.ChatSessionId,
                exception.ExecutionRunId,
                exception.FailureCategory,
                reloadException.GetType().Name);
            return false;
        }
    }

    private bool WasFailedRunReloadSuperseded(long generationBeforeReload)
        => chatSession.Generation != unchecked(generationBeforeReload + 1);

    private static string BuildFailedRunMessage(
        string sanitizedDisplayMessage,
        bool workspaceReloaded) {
        return workspaceReloaded
            ? sanitizedDisplayMessage
            : $"{sanitizedDisplayMessage} The failed run was persisted, but runtime details could not be refreshed. Reload this workspace to see the persisted failure.";
    }

    private async Task StageAttachmentsAsync() {
        if (workspace?.SelectedRun is not { } run) {
            SetMessage("Heads up", "warning", "Run a prompt first so the thread has execution artifacts to stage.");
            return;
        }
        var generation = chatSession.Generation;
        var composer = composerGeneration;
        attachmentRead?.Cancel();
        using var request = CancellationTokenSource.CreateLinkedTokenSource(chatSession.TargetCancellation);
        attachmentRead = request;
        try {
            var detail = await WorkspaceService.GetExecutionRunDetailAsync(run.Id, request.Token);
            if (!chatSession.IsCurrent(generation) || composer != composerGeneration || !ReferenceEquals(attachmentRead, request)) {
                return;
            }
            if (detail.Run.Id != run.Id || detail.Run.AgentId != selectedAgentId || detail.Run.ChatSessionId != selectedSessionId) {
                SetMessage("Attachment failed", "danger", "The artifacts do not belong to this thread.");
                return;
            }
            var artifacts = detail.Artifacts.Select(item => RelativeAttachmentPath.NormalizeOrNull(item.RelativePath)).OfType<string>()
                .Distinct(StringComparer.Ordinal).ToImmutableArray();
            draftAttachmentPaths = draftAttachmentPaths.Union(artifacts, StringComparer.Ordinal).ToImmutableArray();
            ProtectUnsentDraft();
            var omitted = detail.Artifacts.Count - artifacts.Length;
            SetMessage("Ready", omitted > 0 || artifacts.IsEmpty ? "warning" : "success", omitted > 0
                ? $"Staged {artifacts.Length} artifact path(s). Unsafe or duplicate references were omitted."
                : artifacts.IsEmpty ? "The selected run does not have persisted artifacts yet."
                : $"Staged {artifacts.Length} artifact path(s) for the next prompt.");
        } catch (Exception exception) {
            if (chatSession.IsCurrent(generation) && !request.IsCancellationRequested) {
                LogOperationFailure(exception, run.AgentId, run.ChatSessionId, ActiveChatHandleId, "read artifacts", false);
                SetMessage("Attachment failed", "danger", "The thread artifacts could not be loaded.");
            }
        } finally {
            if (ReferenceEquals(attachmentRead, request)) {
                attachmentRead = null;
            }
        }
    }

    private Task StageUploadedAttachmentFilesAsync(InputFileChangeEventArgs args) => StageFilesAsync(args, false);
    private Task StageDocumentsAsync(InputFileChangeEventArgs args) => StageFilesAsync(args, true);

    private async Task StageFilesAsync(InputFileChangeEventArgs args, bool document) {
        if (selectedAgentId is not { } agentId || isBusy) {
            return;
        }
        var generation = chatSession.Generation;
        var composer = composerGeneration;
        var sessionId = selectedSessionId;
        var owner = ++effectOwner;
        using var request = CancellationTokenSource.CreateLinkedTokenSource(chatSession.TargetCancellation);
        isBusy = true;
        try {
            var stagedPaths = new List<string>(draftAttachmentPaths);
            foreach (var file in args.GetMultipleFiles(8)) {
                await using var stream = file.OpenReadStream(AgentChatAttachmentStagingService.MaxImageAttachmentBytes, request.Token);
                var staged = document
                    ? await AttachmentStagingService.StageDocumentAsync(file.Name, file.Size, stream, request.Token)
                    : await AttachmentStagingService.StageImageAsync(file.Name, file.ContentType, file.Size, stream, request.Token);
                if (!chatSession.IsCurrent(generation) || composer != composerGeneration || request.IsCancellationRequested) {
                    return;
                }
                if (!RelativeAttachmentPath.TryNormalize(staged.RelativePath, out var relativePath)) {
                    throw new InvalidOperationException("Attachment staging returned a non-relative path.");
                }
                stagedPaths.Add(relativePath);
            }
            draftAttachmentPaths = stagedPaths.Distinct(StringComparer.Ordinal).ToImmutableArray();
            ProtectUnsentDraft();
            SetMessage("Ready", "success", $"Staged {draftAttachmentPaths.Count} attachment path(s) for the next prompt.");
        } catch (Exception exception) {
            if (chatSession.IsCurrent(generation) && !request.IsCancellationRequested) {
                LogOperationFailure(exception, agentId, sessionId, ActiveChatHandleId, "upload attachment", false);
                SetMessage("Attachment failed", "danger", document ? AgentPromptFile.Guidance : "The image could not be staged. Check its type and size before trying again.");
            }
        } finally {
            if (owner == effectOwner) {
                isBusy = false;
            }
        }
    }

    private async Task HandleSessionTitleChangedAsync(string title) {
        if (selectedAgentId is not { } agentId || selectedSessionId is not { } sessionId || isBusy ||
                workspace?.SelectedSession is not { } originalSession || originalSession.Id != sessionId) {
            return;
        }
        var generation = chatSession.Generation;
        var owner = ++effectOwner;
        var capturedTitle = title.Trim();
        isBusy = true;
        try {
            await WorkspaceService.RenameChatSessionAsync(agentId, sessionId, capturedTitle, originalSession.Title);
            if (!chatSession.IsCurrent(generation) || owner != effectOwner) {
                return;
            }
            await LoadWorkspaceAsync(agentId, sessionId);
            if (owner == effectOwner && selectedAgentId == agentId && selectedSessionId == sessionId) {
                SetMessage("Ready", "success", "Thread title updated.");
            }
        } catch (Exception exception) {
            LogOperationFailure(exception, agentId, sessionId, ActiveChatHandleId, "rename thread", false);
            if (owner == effectOwner && !isDisposed) {
                SetMessage("Attention", "danger", "The thread title could not be refreshed. Reload before trying again.");
            }
        } finally {
            if (owner == effectOwner) {
                isBusy = false;
            }
        }
    }

    private Task LoadWorkspaceAsync(Guid agentId, Guid? preferredSessionId, Guid? preferredExecutionRunId = null,
        DatabaseProfileGeneration? expectedProfileGeneration = null)
        => LoadTargetAsync(agentId, preferredSessionId, refreshCatalog: false, throwOnFailure: true,
            runId: preferredExecutionRunId, preserveEffects: true, expectedProfileGeneration: expectedProfileGeneration);

    private async Task LoadTargetAsync(Guid? agentId, Guid? sessionId, bool refreshCatalog, bool throwOnFailure,
        Guid? runId = null, bool preserveEffects = false, bool usePreferredAgent = false,
        DatabaseProfileGeneration? expectedProfileGeneration = null) {
        if (isDisposed) {
            return;
        }
        var changed = chatSession.DesiredAgentId != agentId || chatSession.DesiredSessionId != sessionId;
        RetireHistoricalReceiptRead();
        var load = chatSession.LoadAsync(agentId, sessionId, IsFocusedFloating, usePreferredAgent ? PreferredAgent : null,
            refreshCatalog, runId, expectedProfileGeneration);
        var generation = chatSession.Generation;
        if (changed && !preserveEffects) {
            ResetTargetEffects();
            SetVoiceStatus(string.Empty, "neutral");
            await ResetVoiceOwnerAsync();
        }
        if (chatSession.IsCurrent(generation)) {
            await PublishAccessStateAsync(AgentChatContextAccessState.Loading);
        }
        var accepted = await load;
        if (!chatSession.IsCurrent(generation)) {
            return;
        }
        if (!CanUseSelectedAgentVoiceMode && HasVoiceOwnerActivity()) {
            await ResetVoiceOwnerAsync();
            if (!chatSession.IsCurrent(generation)) {
                return;
            }
        }
        await PublishAgentObservationAsync(generation);
        if (!chatSession.IsCurrent(generation)) {
            return;
        }
        if (accepted) {
            ObserveCurrentEffectRead();
            ResolveRunState();
            SynchronizeActiveChatRunState();
            await PublishAccessStateAsync(AgentChatContextAccessState.Ready);
        } else {
            await PublishAccessStateAsync(AgentChatContextAccessState.Failed);
            if (throwOnFailure && chatSession.IsCurrent(generation)) {
                throw new InvalidOperationException("The requested agent workspace could not be refreshed.");
            }
        }
    }

    private async Task PublishAccessStateAsync(AgentChatContextAccessState state) {
        if (publishedAccessState == state) {
            return;
        }

        publishedAccessState = state;
        await ContextAccessStateChanged.InvokeAsync(state);
    }

    private Task OpenAgentSwitchDialogAsync() {
        _ = HandleAgentSwitchDialogAsync();
        return Task.CompletedTask;
    }

    private async Task HandleAgentSwitchDialogAsync() {
        if (isDisposed || switchDialogOpen) {
            return;
        }
        var generation = chatSession.Generation;
        switchDialogOpen = true;
        try {
            await RefreshAgentCatalogAsync();
            if (!chatSession.IsCurrent(generation)) {
                return;
            }
            var result = await DialogService.OpenAsync<AgentSwitchDialog>(
                "Switch Agent",
                new Dictionary<string, object?> {
                    [nameof(AgentSwitchDialog.Agents)] = agents,
                    [nameof(AgentSwitchDialog.SelectedAgentId)] = selectedAgentId,
                    [nameof(AgentSwitchDialog.PrivateAgentIds)] = privateAgentIds,
                    [nameof(AgentSwitchDialog.FavoriteToggled)] =
                        (Func<AgentDefinition, Task<AgentDefinition>>)(agent => ToggleAgentFavoriteAsync(agent, generation))
                },
                new DialogOptions {
                    Eyebrow = "Agent threads",
                    Subtitle = "Choose which technical agent owns the thread list.",
                    Size = ModalSize.Wide,
                    DenseChrome = true,
                    TestId = "agent-switch-dialog-modal",
                    AriaLabel = "Switch chat agent"
                }, chatSession.TargetCancellation);

            if (!chatSession.IsCurrent(generation)) {
                return;
            }
            await RefreshAgentCatalogAsync();
            if (!chatSession.IsCurrent(generation) || result is not Guid agentId || agentId == selectedAgentId) {
                return;
            }

            await InvokeAsync(async () => {
                await SelectAgentAsync(agentId);
                StateHasChanged();
            });
        } catch (Exception exception) {
            if (chatSession.IsCurrent(generation)) {
                Logger.LogWarning("Agent switch failed. FailureType={FailureType}", exception.GetType().Name);
                await InvokeAsync(() => {
                    if (chatSession.IsCurrent(generation)) {
                        SetMessage("Attention", "danger", "The agent selection could not be updated.");
                        StateHasChanged();
                    }
                });
            }
        } finally {
            if (chatSession.IsCurrent(generation)) {
                switchDialogOpen = false;
            }
        }
    }

    private async Task RefreshAgentCatalogAsync() {
        var generation = chatSession.Generation;
        if (!await chatSession.RefreshCatalogAsync(generation) || !chatSession.IsCurrent(generation)) {
            return;
        }
        if (!CanUseSelectedAgentVoiceMode && HasVoiceOwnerActivity()) {
            await ResetVoiceOwnerAsync();
        }
        await PublishAgentObservationAsync(generation);
    }

    private async Task<AgentDefinition> ToggleAgentFavoriteAsync(AgentDefinition agent, long generation) {
        try {
            return await ToggleAgentFavoriteCoreAsync(agent, generation);
        } catch (Exception exception) {
            Logger.LogWarning("Agent favorite update failed. AgentId={AgentId} FailureType={FailureType}", agent.Id, exception.GetType().Name);
            throw new InvalidOperationException("The agent favorite could not be updated. Refresh before trying again.");
        }
    }

    private async Task<AgentDefinition> ToggleAgentFavoriteCoreAsync(AgentDefinition agent, long generation) {
        if (!chatSession.IsCurrent(generation)) {
            return agent;
        }
        using var request = CancellationTokenSource.CreateLinkedTokenSource(chatSession.TargetCancellation);
        var editor = await WorkspaceService.GetAgentEditorAsync(agent.Id, request.Token);
        if (!chatSession.IsCurrent(generation)) {
            return agent;
        }
        if (editor.Id is null) {
            throw new InvalidOperationException("Agent was not found.");
        }

        if (editor.Tags.Any(AgentSpecialTags.IsFavorite)) {
            editor.Tags = editor.Tags
                .Where(item => !AgentSpecialTags.IsFavorite(item))
                .ToList();
        } else {
            editor.Tags = editor.Tags
                .Append(AgentSpecialTags.Favorite)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(item => item, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        await WorkspaceService.SaveAgentAsync(editor);
        if (!chatSession.IsCurrent(generation)) {
            return agent;
        }
        await RefreshAgentCatalogAsync();
        if (!chatSession.IsCurrent(generation)) {
            return agent;
        }
        return agents.FirstOrDefault(item => item.Id == agent.Id)
            ?? throw new InvalidOperationException("Agent was not found after saving favorite state.");
    }

    private AgentChatActionOrigin ActionOrigin => new(chatSession.Generation, selectedAgentId, selectedSessionId, workspace?.SelectedRun?.Id);

    private AgentChatActionState ActionPresentation => new(ActionOrigin, sessionStartRejection?.Message,
        CanShowRunRecovery, CanShowRunRecovery && IsRunRecoveryBlocked,
        workspace?.SelectedRun is { PendingApprovals.Count: > 0, CompletedAtUtc: null } && workspace.SelectedRun.ToolAdmission?.PlanningDecision is null,
        IsChatInteractionBusy, IsFocusedFloating, isBusy || selectedAgentId is null, CanOpenRuntimeDetails) {
        EffectRecovery = effectRecovery,
        EffectLeaseReleaseUnconfirmed = effectLeaseReleaseUnconfirmed,
        EffectActivityFinalizationFailed = effectActivityFinalizationFailed,
        HistoricalReceipts = HistoricalReceiptPresentation,
        PlanningReview = chatSession.IsCurrent(chatSession.Generation) ? chatSession.PlanningReview : null,
        PlanningReviewOpen = chatSession.PlanningReviewOpen,
        PlanningActionUnconfirmed = chatSession.PlanningActionUnconfirmed
    };

    private Task HandleActionIntentAsync(AgentChatActionIntent intent) {
        if (isDisposed || intent.Origin != ActionOrigin) {
            return Task.CompletedTask;
        }
        return intent.Action switch {
            AgentChatAction.RecoverOriginalRun => StartRunRecoveryAsync(),
            AgentChatAction.CancelPendingRun => CancelPendingApprovalsAsync(),
            AgentChatAction.NewThread => CreateThreadAsync(),
            AgentChatAction.OpenRuntime => OpenRuntimeDetailsDialogAsync(),
            AgentChatAction.ReviewSavedReceipts => ReadSavedEffectReceiptsAsync(intent.HistoricalRequest, nextPage: false),
            AgentChatAction.ReadNextSavedReceipts => ReadSavedEffectReceiptsAsync(intent.HistoricalRequest, nextPage: true),
            AgentChatAction.OpenPlanningReview => SetPlanningReviewOpenAsync(intent, true),
            AgentChatAction.ClosePlanningReview => SetPlanningReviewOpenAsync(intent, false),
            AgentChatAction.ReloadPlanningReview when !IsChatInteractionBusy && intent.PlanningExpectation == chatSession.PlanningReview?.Expected => RefreshAsync(),
            AgentChatAction.ReloadPlanningReview => Task.CompletedTask,
            AgentChatAction.ApplyPlanningAction => ApplyPlanningActionAsync(intent.PlanningRequest),
            _ => throw new ArgumentOutOfRangeException(nameof(intent))
        };
    }

    private Task SetPlanningReviewOpenAsync(AgentChatActionIntent intent, bool open) {
        if (intent.PlanningExpectation is { } expected) {
            chatSession.SetPlanningReviewOpen(expected, open);
        }
        return Task.CompletedTask;
    }

    private Task OpenRuntimeDetailsDialogAsync() {
        if (!CanOpenRuntimeDetails) {
            SetMessage("Heads up", "warning", "Send a prompt first so runtime evidence can be opened.");
            return Task.CompletedTask;
        }

        _ = ObserveRuntimeDialogAsync(DialogService.OpenAsync<AgentRuntimeDetailsDialog>(
            "Runtime details",
            new Dictionary<string, object?> {
                [nameof(AgentRuntimeDetailsDialog.Run)] = workspace?.SelectedRun,
                [nameof(AgentRuntimeDetailsDialog.ExecutionLog)] = executionLog,
                [nameof(AgentRuntimeDetailsDialog.Metrics)] = metrics,
                [nameof(AgentRuntimeDetailsDialog.RunStateText)] = runStateText,
                [nameof(AgentRuntimeDetailsDialog.RunStateTone)] = runStateTone
            },
            new DialogOptions {
                Eyebrow = "Agent runtime",
                Subtitle = BuildRuntimeDialogSubtitle(),
                Size = ModalSize.Full,
                DenseChrome = true,
                TestId = "agent-runtime-details-dialog",
                AriaLabel = "Agent runtime details",
                Style = "max-height:calc(100vh - 2rem);"
            }, chatSession.TargetCancellation), chatSession.TargetCancellation, ActionOrigin);

        return Task.CompletedTask;
    }

    private async Task ObserveRuntimeDialogAsync(Task<object?> opening, CancellationToken token, AgentChatActionOrigin origin) {
        try {
            await opening;
        } catch (OperationCanceledException) when (token.IsCancellationRequested) {
        } catch (Exception exception) {
            Logger.LogWarning("Runtime detail dialog failed ({FailureType}); agent {AgentId}, session {SessionId}, run {RunId}.",
                exception.GetType().Name, origin.AgentId, origin.SessionId, origin.RunId);
        }
    }

    private void HandleExecutionUpdated(object? sender, ExecutionLogEntry entry) {
        if (isDisposed || !ShouldAcceptExecutionEntry(entry)) {
            return;
        }

        _ = ObserveExecutionUpdateAsync(entry, chatSession.Generation);
    }

    private async Task ObserveExecutionUpdateAsync(ExecutionLogEntry entry, long generation) {
        try {
            await InvokeAsync(() => ApplyExecutionUpdateAsync(entry, generation));
        } catch (Exception exception) when (isDisposed) {
            Logger.LogDebug(
                exception,
                "Ignored an agent execution update after its chat panel was disposed. AgentId={AgentId} ChatSessionId={ChatSessionId} ExecutionRunId={ExecutionRunId} State={ExecutionState} FailureType={FailureType}.",
                entry.AgentId,
                entry.ChatSessionId,
                entry.ExecutionRunId,
                entry.State,
                exception.GetType().Name);
        } catch (Exception exception) {
            Logger.LogWarning(
                exception,
                "Unable to apply an agent execution update to the current chat panel. AgentId={AgentId} ChatSessionId={ChatSessionId} ExecutionRunId={ExecutionRunId} State={ExecutionState} FailureType={FailureType}.",
                entry.AgentId,
                entry.ChatSessionId,
                entry.ExecutionRunId,
                entry.State,
                exception.GetType().Name);
        }
    }

    private async Task ApplyExecutionUpdateAsync(ExecutionLogEntry entry, long generation) {
        if (isDisposed || !ShouldAcceptExecutionEntry(entry)) {
            return;
        }

        if (!chatSession.TryObserveExecution(entry, generation)) {
            return;
        }
        if (executionLog[0].Id != entry.Id) {
            return;
        }
        runStateText = entry.State.ToString();
        runStateTone = ResolveExecutionTone(entry.State);
        SynchronizeActiveChatRunState(entry.State);
        StateHasChanged();
        var approvalCheckpoint = AgentExecutionActivityRuntimeProgressPolicy.ResolvePhase(entry.State, entry.Phase)
            == AgentExecutionActivityPhase.AwaitingApproval;
        var settled = approvalCheckpoint || entry.State is ExecutionState.Completed or ExecutionState.Failed;
        if (!settled &&
            entry.ExecutionRunId != Guid.Empty && selectedSessionId.HasValue &&
            workspace?.SelectedRun?.Id != entry.ExecutionRunId && activeWorkspaceRefreshRunId != entry.ExecutionRunId) {
            activeWorkspaceRefreshRunId = entry.ExecutionRunId;
            try {
                await LoadWorkspaceAsync(entry.AgentId, entry.ChatSessionId, entry.ExecutionRunId);
                if (selectedAgentId != entry.AgentId || selectedSessionId != entry.ChatSessionId ||
                    workspace?.SelectedRun?.Id != entry.ExecutionRunId) {
                    return;
                }
                if (pendingUserCreatedAtUtc is { } queuedAt && workspace.SelectedSession?.Messages.Any(
                    message => message.Role == ChatMessageRole.User && message.CreatedAtUtc >= queuedAt) == true) {
                    pendingUserPrompt = "";
                    pendingUserCreatedAtUtc = null;
                }
                StateHasChanged();
            } finally {
                if (activeWorkspaceRefreshRunId == entry.ExecutionRunId) {
                    activeWorkspaceRefreshRunId = null;
                }
            }
        }
        var checkpoint = (entry.ExecutionRunId, ApprovalEntryId: approvalCheckpoint ? (Guid?)entry.Id : null);
        if (!settled || entry.ExecutionRunId == Guid.Empty || selectedSessionId is not { } sessionId ||
            isBusy || !trackedChatOperation.IsCompleted || settledWorkspaceRefresh == checkpoint) {
            return;
        }

        settledWorkspaceRefresh = checkpoint;
        try {
            await LoadWorkspaceAsync(entry.AgentId, sessionId, approvalCheckpoint ? entry.ExecutionRunId : null);
        } catch {
            if (settledWorkspaceRefresh == checkpoint) {
                settledWorkspaceRefresh = null;
            }

            throw;
        }

        if (!isDisposed &&
            selectedAgentId == entry.AgentId &&
            selectedSessionId == sessionId) {
            StateHasChanged();
        }
    }

    private bool ShouldAcceptExecutionEntry(ExecutionLogEntry entry) {
        if (selectedAgentId != entry.AgentId) {
            return false;
        }

        return !selectedSessionId.HasValue ||
               entry.ChatSessionId == selectedSessionId.Value;
    }

    private string BuildPromptWithAttachments() {
        if (draftAttachmentPaths.Count == 0) {
            return draftPrompt.Trim();
        }

        var attachmentText = string.Join(
            Environment.NewLine,
            draftAttachmentPaths.Select(RelativeAttachmentPath.NormalizeOrNull).OfType<string>().Select(item => $"- {item}"));

        return $"""
Use these workspace artifacts as input:
{attachmentText}

{draftPrompt.Trim()}
""";
    }

    private bool HasVoiceOwnerActivity() {
        lock (voiceOwnerGate) {
            return hasBrowserVoiceOwner ||
                   isVoiceModeEnabled ||
                   isVoiceRecording ||
                   isVoiceTranscribing ||
                   isVoiceSpeaking;
        }
    }

    private bool TryBeginVoiceOperation(out VoiceOperation operation) {
        lock (voiceOwnerGate) {
            if (isDisposed || WindowVisibility.IsHidden) {
                operation = default;
                return false;
            }

            hasBrowserVoiceOwner = true;
            operation = new VoiceOperation(
                voiceOwnerId,
                voiceOwnerGeneration,
                selectedAgentId,
                CancellationTokenSource.CreateLinkedTokenSource(voiceOperationCancellation.Token));
            return true;
        }
    }

    private bool IsVoiceOperationCurrent(VoiceOperation operation) {
        lock (voiceOwnerGate) {
            return !isDisposed &&
                   !operation.CancellationToken.IsCancellationRequested &&
                   operation.OwnerId == voiceOwnerId &&
                   operation.Generation == voiceOwnerGeneration &&
                   operation.AgentId == selectedAgentId;
        }
    }

    private async Task ResetVoiceOwnerAsync(bool disableVoiceMode = true) {
        string previousOwnerId;
        CancellationTokenSource previousCancellation;
        bool shouldDisposeBrowserOwner;
        lock (voiceOwnerGate) {
            if (isDisposed) {
                return;
            }

            previousOwnerId = voiceOwnerId;
            previousCancellation = voiceOperationCancellation;
            shouldDisposeBrowserOwner = hasBrowserVoiceOwner;
            voiceOwnerId = Guid.NewGuid().ToString("N");
            voiceOperationCancellation = new CancellationTokenSource();
            voiceOwnerGeneration++;
            hasBrowserVoiceOwner = false;
            isVoiceStarting = false;
            liveTranscript = string.Empty;
            isVoiceRecording = false;
            isVoiceTranscribing = false;
            isVoiceSpeaking = false;
            if (disableVoiceMode) {
                isVoiceModeEnabled = false;
            }
        }

        previousCancellation.Cancel();
        previousCancellation.Dispose();
        if (shouldDisposeBrowserOwner) {
            await DisposeVoiceOwnerInBrowserAsync(previousOwnerId);
        }
    }

    private async Task DisposeVoiceOwnerInBrowserAsync(string ownerId) {
        microphone.Release(ownerId);
        try {
            await JsRuntime.InvokeVoidAsync(
                "CanDoItAll.agentFramework.voice.disposeOwner",
                ownerId);
        } catch (JSDisconnectedException exception) {
            Logger.LogDebug(
                exception,
                "Voice owner cleanup skipped because the browser circuit disconnected. VoiceOwnerId={VoiceOwnerId}.",
                ownerId);
        } catch (JSException exception) {
            Logger.LogWarning(
                exception,
                "Voice owner cleanup failed in browser interop. VoiceOwnerId={VoiceOwnerId} FailureType={FailureType}.",
                ownerId,
                exception.GetType().Name);
        } catch (InvalidOperationException exception) {
            Logger.LogDebug(
                exception,
                "Voice owner cleanup was unavailable. VoiceOwnerId={VoiceOwnerId}.",
                ownerId);
        }
    }

    private async Task HandleVoiceModeChangedAsync(bool enabled) {
        if (isDisposed || WindowVisibility.IsHidden) {
            return;
        }

        if (!enabled) {
            await ResetVoiceOwnerAsync();
            if (!isDisposed) {
                SetVoiceStatus("Automatic playback off", "neutral");
            }

            return;
        }

        if (!CanUseSelectedAgentVoiceMode) {
            await ResetVoiceOwnerAsync();
            if (isDisposed) {
                return;
            }

            SetVoiceStatus("Voice denied", "warning", "This agent does not allow voice mode.");
            return;
        }

        isVoiceModeEnabled = true;
        SetVoiceStatus("Read replies aloud · Mic off", "primary");
    }

    private async Task CancelRecordingAsync() {
        if (!isVoiceStarting && !isVoiceRecording) {
            return;
        }
        SetVoiceStatus("Cancelled · Mic off · No message sent", "neutral");
        await ResetVoiceOwnerAsync(disableVoiceMode: false);
    }

    private async Task ToggleVoiceRecordingAsync() {
        if (isDisposed) {
            return;
        }

        if (!CanUseSelectedAgentVoiceMode) {
            SetVoiceStatus("Voice denied", "warning", "This agent does not allow voice mode.");
            return;
        }

        if (!isVoiceRecording) {
            if (isVoiceStarting || isVoiceSpeaking || isVoiceTranscribing || microphone.IsActive || !TryBeginVoiceOperation(out var operation)) {
                return;
            }

            using var request = operation;
            isVoiceStarting = true;
            liveTranscript = string.Empty;
            SetVoiceStatus("Starting microphone · Wait before speaking", "info");
            try {
                voiceDraft = VoiceDraft.Capture(draftPrompt, draftAttachmentPaths.Count, composerGeneration);
                var live = await microphone.StartAsync(JsRuntime, operation.OwnerId, VoiceService, LiveTranscription.SingleOrDefault(),
                    token => VerifyVoiceAsync(operation, token), voiceOperationCancellation.Token,
                    partial: text => ShowLiveTranscript(operation, text),
                    access: SelectedAgentVoiceAccess, chatProviderId: selectedAgent?.ProviderProfileId, draftOnly: !voiceDraft.WasEmpty);
                if (!IsVoiceOperationCurrent(operation)) {
                    return;
                }

                isVoiceModeEnabled = SelectedAgentVoiceAccess.Routing?.Speech?.IsEnabled != false;
                isVoiceRecording = true;
                SetVoiceStatus(string.Empty, "danger");
                if (live) {
                    _ = microphone.ObserveLiveFailureAsync(error => HandleLiveFailureAsync(operation, error));
                }
            } catch (Exception) when (!IsVoiceOperationCurrent(operation)) {
            } catch (OperationCanceledException) {
                SetVoiceStatus("Recording cancelled", "neutral");
            } catch (Exception exception) {
                LogVoiceFailure(exception, "record");
                SetVoiceStatus(BrowserVoiceCapture.ErrorMessage(exception, starting: true), "danger");
            } finally {
                if (IsVoiceOperationCurrent(operation)) {
                    isVoiceStarting = false;
                }
            }

            return;
        }

        await StopRecordingAndSendAsync();
    }

    private void ShowLiveTranscript(VoiceOperation operation, string text) {
        _ = InvokeAsync(() => {
            if (IsVoiceOperationCurrent(operation) && isVoiceRecording) {
                liveTranscript = text;
                StateHasChanged();
            }
        });
    }

    private async Task HandleLiveFailureAsync(VoiceOperation operation, Exception error) {
        if (!IsVoiceOperationCurrent(operation) || !isVoiceRecording) {
            return;
        }
        LogVoiceFailure(error, "stream");
        SetVoiceStatus(BrowserVoiceCapture.ErrorMessage(error), "danger");
        await ResetVoiceOwnerAsync(disableVoiceMode: false);
        if (!isDisposed) {
            StateHasChanged();
        }
    }

    private async Task StopRecordingAndSendAsync() {
        if (isDisposed) {
            return;
        }

        isVoiceRecording = false;
        liveTranscript = string.Empty;
        isVoiceTranscribing = true;
        SetVoiceStatus("Mic off · Finishing transcript", "info");
        if (!TryBeginVoiceOperation(out var operation)) {
            return;
        }

        using var request = operation;
        try {
            var result = await microphone.StopAsync(JsRuntime, operation.OwnerId, VoiceService,
                token => VerifyVoiceAsync(operation, token), operation.CancellationToken);
            if (!IsVoiceOperationCurrent(operation)) {
                return;
            }

            if (string.IsNullOrWhiteSpace(result.Text)) {
                SetVoiceStatus("No speech detected", "warning");
                return;
            }
            var merged = voiceDraft.Append(draftPrompt, draftAttachmentPaths.Count, composerGeneration, result.Text);
            draftPrompt = merged.Text;
            composerGeneration++;
            composerKey++;
            ProtectUnsentDraft();
            if (!merged.Send || !result.AutoSendRecording) {
                SetVoiceStatus(result.RequiresReview ? "Review before sending" : "Added to draft", "info",
                    result.RequiresReview ? "Private transcription. Review the chat destination before sending." : null);
                return;
            }
            isVoiceTranscribing = false;
            SetVoiceStatus("Mic off · Sending transcript", "info");
            if (!IsVoiceOperationCurrent(operation)) {
                return;
            }

            await SendMessageAsync();
        } catch (Exception) when (!IsVoiceOperationCurrent(operation)) {
        } catch (Exception exception) {
            LogVoiceFailure(exception, "transcribe");
            SetVoiceStatus(BrowserVoiceCapture.ErrorMessage(exception), "danger");
        } finally {
            if (IsVoiceOperationCurrent(operation)) {
                isVoiceTranscribing = false;
            }
        }
    }

    private ValueTask VerifyVoiceAsync(VoiceOperation operation, CancellationToken token) =>
        BrowserVoiceCapture.RequireAgentAsync(WorkspaceService, selectedAgent,
            () => IsVoiceOperationCurrent(operation) && CanUseSelectedAgentVoiceMode, token);

    private Task SpeakLatestAssistantMessageAsync() {
        if (isDisposed) {
            return Task.CompletedTask;
        }

        var latestAssistantMessage = workspace?.SelectedSession?.Messages
            .Where(message => message.Role == ChatMessageRole.Assistant)
            .OrderByDescending(message => message.CreatedAtUtc)
            .FirstOrDefault();
        if (latestAssistantMessage is null || string.IsNullOrWhiteSpace(latestAssistantMessage.Content)) {
            SetVoiceStatus("Nothing to speak", "warning", "No assistant message is available.");
            return Task.CompletedTask;
        }

        return SpeakTextAsync(latestAssistantMessage.Content);
    }

    private async Task SpeakTextAsync(string text) {
        if (isDisposed) {
            return;
        }

        if (selectedAgent is null) {
            SetVoiceStatus("No agent", "warning", "Select an agent before using text-to-speech.");
            return;
        }

        if (!TryBeginVoiceOperation(out var operation)) {
            return;
        }

        using var request = operation;
        var voiceAccess = SelectedAgentVoiceAccess;
        var suppressIdentifierOmissionNotice = ShouldSuppressIdentifierOmissionNotice();

        isVoiceSpeaking = true;
        SetVoiceStatus("Mic off · Preparing audio", "primary");
        try {
            await JsRuntime.InvokeVoidAsync(
                "CanDoItAll.agentFramework.voice.clearAudioQueueForOwner",
                operation.CancellationToken,
                operation.OwnerId);
            if (!IsVoiceOperationCurrent(operation)) {
                return;
            }

            await foreach (var synthesis in VoiceService.SynthesizeChunksAsync(new AgentVoiceSynthesisRequest(
                               text,
                               voiceAccess,
                               SuppressIdentifierOmissionNotice: suppressIdentifierOmissionNotice) {
                                   RevalidateAsync = token => VerifyVoiceAsync(operation, token)
                               },
                               operation.CancellationToken)) {
                if (!IsVoiceOperationCurrent(operation)) {
                    return;
                }

                await VerifyVoiceAsync(operation, operation.CancellationToken);
                TrackIdentifierOmissionNotice(synthesis);
                SetVoiceStatus("Mic off · Playing reply", "primary");
                StateHasChanged();
                await JsRuntime.InvokeVoidAsync(
                    "CanDoItAll.agentFramework.voice.enqueueAudioForOwner",
                    operation.CancellationToken,
                    operation.OwnerId,
                    Convert.ToBase64String(synthesis.AudioBytes),
                    synthesis.ContentType);
                if (!IsVoiceOperationCurrent(operation)) {
                    return;
                }
            }

            if (IsVoiceOperationCurrent(operation)) {
                SetVoiceStatus("Mic off · Press Record to reply", "success");
            }
        } catch (Exception) when (!IsVoiceOperationCurrent(operation)) {
        } catch (Exception exception) {
            LogVoiceFailure(exception, "speak");
            SetVoiceStatus("Speak failed", "danger", "The response audio could not be played.");
        } finally {
            if (IsVoiceOperationCurrent(operation)) {
                isVoiceSpeaking = false;
            }
        }
    }

    private bool ShouldSuppressIdentifierOmissionNotice() {
        return selectedSessionId is { } sessionId
            ? sessionsWithVoiceIdentifierOmissionNotice.Contains(sessionId)
            : hasVoiceIdentifierOmissionNoticeWithoutSession;
    }

    private void TrackIdentifierOmissionNotice(AgentVoiceSynthesisResult synthesis) {
        if (!synthesis.IdentifierOmissionNoticeIncluded) {
            return;
        }

        if (selectedSessionId is { } sessionId) {
            sessionsWithVoiceIdentifierOmissionNotice.Add(sessionId);
            return;
        }

        hasVoiceIdentifierOmissionNoticeWithoutSession = true;
    }

    private void LogVoiceFailure(Exception exception, string operation) {
        var reason = exception switch {
            BrowserVoiceCapture.InterruptedException interrupted => interrupted.Reason.ToString(),
            AgentVoiceException voice => voice.Kind.ToString(),
            _ => exception.GetType().Name
        };
        Logger.LogWarning("Agent chat voice {Operation} failed. AgentId={AgentId} FailureType={FailureType}", operation, selectedAgentId, reason);
    }

    private void SetVoiceStatus(string text, string tone, string? notification = null) {
        voiceStatusText = text;
        voiceStatusTone = tone;
        if (!string.IsNullOrWhiteSpace(notification)) {
            NotificationService.Warning(text, notification);
        }
    }

    private void ResolveRunState() {
        if (workspace?.SelectedRun is null) {
            runStateText = string.Empty;
            runStateTone = "neutral";
            return;
        }

        var run = workspace.SelectedRun;
        runStateText = IsWaitingForEffectContinuation ? "Awaiting continuation" : run.State.ToString();
        runStateTone = run.State switch {
            ExecutionState.Completed => "success",
            ExecutionState.WaitingOnTool => "warning",
            ExecutionState.Failed => "danger",
            _ => "info"
        };
    }

    private void SynchronizeActiveChatRunState(ExecutionState? executionState = null) {
        if (!ActiveChatHandleId.HasValue) {
            return;
        }

        var effectiveState = executionState ?? workspace?.SelectedRun?.State;
        var activeState = effectiveState switch {
            ExecutionState.Preparing or
            ExecutionState.Running or
            ExecutionState.Persisting => ActiveAgentChatRunState.Running,
            ExecutionState.WaitingOnTool when !isBusy && IsWaitingForEffectContinuation => ActiveAgentChatRunState.AwaitingContinuation,
            ExecutionState.WaitingOnTool when !isBusy && chatSession.PlanningReview?.State is
                AgentPlanningGenerationState.AwaitingApproval or AgentPlanningGenerationState.PausedBasisChanged => ActiveAgentChatRunState.AwaitingApproval,
            ExecutionState.WaitingOnTool => isBusy || workspace?.SelectedRun?.PendingApprovals.Count == 0
                ? ActiveAgentChatRunState.Running
                : ActiveAgentChatRunState.AwaitingApproval,
            _ => ActiveAgentChatRunState.Idle
        };
        SetActiveChatRunState(activeState);
    }

    private void SetActiveChatRunState(ActiveAgentChatRunState runState) {
        if (ActiveChatHandleId is { } handleId) {
            FloatingChatCoordinator.SetRunState(handleId, runState);
        }
    }

    private void ReconcileActiveChatRunState(AgentChatHandleId? handleId) {
        if (!handleId.HasValue) {
            return;
        }

        try {
            FloatingChatCoordinator.ReconcileRunStateAfterOperation(handleId.Value);
        } catch (ObjectDisposedException) {
        }
    }

    private static string ResolveExecutionTone(ExecutionState state) {
        return state switch {
            ExecutionState.Completed => "success",
            ExecutionState.WaitingOnTool => "warning",
            ExecutionState.Failed => "danger",
            _ => "info"
        };
    }

    private void SetMessage(string label, string tone, string value) {
        switch (tone) {
            case "success":
                NotificationService.Success(label, value);
                break;
            case "warning":
                NotificationService.Warning(label, value);
                break;
            case "danger":
                NotificationService.Error(label, value);
                break;
            default:
                NotificationService.Info(label, value);
                break;
        }
    }

    private string BuildRuntimeDialogSubtitle() {
        var agentName = selectedAgent?.Name ?? "Selected agent";
        var threadTitle = workspace?.SelectedSession?.Title ?? "No thread selected";
        return $"{agentName} / {threadTitle}";
    }

    private static string ResolveAgentInitials(AgentDefinition agent) {
        var name = string.IsNullOrWhiteSpace(agent.Name)
            ? agent.RoleTitle
            : agent.Name;

        var initials = name
            .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Take(2)
            .Select(static item => char.ToUpperInvariant(item[0]))
            .ToArray();

        return initials.Length == 0
            ? "AI"
            : new string(initials);
    }

    public async ValueTask DisposeAsync() {
        string ownerId;
        CancellationTokenSource cancellation;
        bool shouldDisposeBrowserOwner;
        lock (voiceOwnerGate) {
            if (isDisposed) {
                return;
            }

            isDisposed = true;
            RetireHistoricalReceiptRead();
            chatSession.Dispose();
            effectOwner++;
            attachmentRead?.Cancel();
            ownerId = voiceOwnerId;
            cancellation = voiceOperationCancellation;
            shouldDisposeBrowserOwner = hasBrowserVoiceOwner;
            hasBrowserVoiceOwner = false;
            voiceOwnerGeneration++;
            isVoiceModeEnabled = false;
            isVoiceRecording = false;
            isVoiceTranscribing = false;
            isVoiceSpeaking = false;
        }

        WorkspaceService.ExecutionUpdated -= HandleExecutionUpdated;
        Submissions.Changed -= HandleSubmissionsChanged;
        ReconcileActiveChatRunState(activeOperationHandle);
        activeOperationHandle = null;
        try {
            await viewLifetime.CancelAsync();
            cancellation.Cancel();
            if (shouldDisposeBrowserOwner) {
                await DisposeVoiceOwnerInBrowserAsync(ownerId);
            }
        } finally {
            viewLifetime.Dispose();
            cancellation.Dispose();
        }
    }

    private readonly record struct VoiceOperation(
        string OwnerId,
        long Generation,
        Guid? AgentId,
        CancellationTokenSource Request) : IDisposable {
        public CancellationToken CancellationToken { get; } = Request.Token;

        public void Dispose() => Request.Dispose();
    }
}
