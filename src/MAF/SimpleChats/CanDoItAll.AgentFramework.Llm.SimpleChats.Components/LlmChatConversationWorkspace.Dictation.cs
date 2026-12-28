using CanDoItAll.AgentFramework.Components;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Conversations;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Definitions;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Ports;
using CanDoItAll.AgentFramework.Llm.SimpleChats.UI;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.ProviderHistory;
using CanDoItAll.Conversations.Components;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;

namespace CanDoItAll.AgentFramework.Llm.SimpleChats.Components;

public partial class LlmChatConversationWorkspace {
    [Inject] private IEnumerable<ChatDictationServices> DictationServices { get; set; } = [];
    [Inject] private IEnumerable<ILlmChatUiConversationScope> ConversationScopes { get; set; } = [];
    [Inject] private IEnumerable<ILlmChatExecutionAuthority> ExecutionAuthorities { get; set; } = [];
    [CascadingParameter] private ConversationWindowVisibility WindowVisibility { get; set; }

    private ChatDictationServices? dictation;
    private LlmChatEditorOpening? microphoneOpening;
    private LlmChatVoiceSettings? voiceSettings;
    private IReadOnlyList<ChatMicrophoneOption> microphones = [];
    private Guid? selectedMicrophone;
    private bool showLanguage;
    private string? microphoneLanguage;
    private string SelectedLanguage => microphoneLanguage ?? microphones.FirstOrDefault(item => item.Key == selectedMicrophone)?.Route.Language ?? string.Empty;
    private DictationSession? recording;
    private string microphoneError = string.Empty;

    private sealed class DictationSession(long generation, LlmChatEditorOpening opening, Guid providerId, VoiceDraft draft) : IDisposable {
        public VoiceDraft Draft => draft;
        public long Generation => generation;
        public LlmChatEditorOpening Opening => opening;
        public Guid ConversationId { get; } = opening.Target!.Value;
        public Guid ProviderId => providerId;
        public string Owner { get; } = Guid.NewGuid().ToString("N");
        public BrowserVoiceCapture Capture { get; } = new();
        public CancellationTokenSource Lifetime { get; } = CancellationTokenSource.CreateLinkedTokenSource(opening.Lifetime);
        public HistoryCaller? Caller { get; set; }
        public DictationPhase Phase { get; set; } = DictationPhase.Starting;
        public string Transcript { get; set; } = string.Empty;

        public void Dispose() {
            Lifetime.Cancel();
            Capture.Dispose();
            Lifetime.Dispose();
        }
    }

    private bool CanDictate => !disposed && !WindowVisibility.IsHidden && accessSession.IsCurrent &&
        controller is { Authorization.CanExecute: true, SelectedConversation: { Status: LlmChatConversationStatus.Active,
            ActiveOperationId: null } selected } && microphoneOpening is { IsCurrent: true } && microphoneOpening.Target == selected.ConversationId;

    private DictationPresentation? DictationState => !CanDictate || microphones.Count == 0 && microphoneError.Length == 0 ? null :
        new([.. microphones.Select(item => new MicrophoneChoice(item.Key, item.Label))], selectedMicrophone,
            recording?.Phase ?? DictationPhase.Idle, recording?.Phase switch {
                DictationPhase.Starting => "Connecting · Wait for the microphone",
                DictationPhase.Recording => recording.Capture.RecordingStatus(recording.Draft.CanSend(draftPrompt, 0, draftRevision)),
                DictationPhase.Finishing => "Mic off · Finishing transcript…",
                _ => microphoneError
            }, recording?.Capture.LiveMonitorId, recording?.Transcript ?? string.Empty) {
                Language = SelectedLanguage, ShowLanguage = showLanguage,
                AutoSendRecording = recording?.Capture.AutoSendRecording == true && recording.Draft.CanSend(draftPrompt, 0, draftRevision)
            };

    private async Task RefreshAvailabilityAsync() {
        var generation = controller!.SelectionGeneration;
        await controller.RefreshAvailabilityAsync();
        await LoadMicrophonesAsync(generation);
    }

    private async Task LoadMicrophonesAsync(long generation) {
        if (dictation is not { Available: true } || !controller!.IsCurrentSelection(generation) ||
            !controller.Authorization.CanExecute || controller.SelectedConversation is not { Status: LlmChatConversationStatus.Active } selected) {
            return;
        }
        var previous = microphones.FirstOrDefault(item => item.Key == selectedMicrophone);
        var previousSettings = voiceSettings;
        await RetireMicrophoneAsync();
        if (!controller.IsCurrentSelection(generation)) {
            return;
        }
        try {
            var result = await Conversations.GetVoiceAsync(selected.ConversationId);
            if (!controller.IsCurrentSelection(generation) || result.Value is not { IsEnabled: true, Microphone: { } route } settings) {
                return;
            }
            var opening = await accessSession.OpenMicrophoneAsync(selected.ConversationId, CancellationToken.None);
            if (!controller.IsCurrentSelection(generation)) {
                accessSession.Retire(opening);
                return;
            }
            microphoneOpening = opening;
            var options = await dictation.GetOptionsAsync(opening.Lifetime);
            await accessSession.AuthorizeMicrophoneAsync(opening, selected.ConversationId, opening.Lifetime);
            if (opening == microphoneOpening && controller.IsCurrentSelection(generation)) {
                voiceSettings = settings;
                microphones = options.Choices;
                var preferred = settings == previousSettings && previous is not null ? previous.Route : route;
                selectedMicrophone = microphones.FirstOrDefault(item => item.Matches(preferred))?.Key;
                microphoneLanguage = route.Language;
                if (selectedMicrophone is null) {
                    microphoneError = "The selected microphone is unavailable. Choose another service or check Voice in this chat’s settings.";
                }
            }
        } catch (Exception exception) when (exception is UnauthorizedAccessException or OperationCanceledException) {
            Logger.LogDebug("Simple Chat microphones unavailable for selection {Generation} with {FailureType}", generation, exception.GetType().Name);
        } catch (Exception exception) {
            Logger.LogWarning("Could not list Simple Chat microphones for selection {Generation} with {FailureType}", generation, exception.GetType().Name);
            if (controller.IsCurrentSelection(generation)) {
                microphoneError = "Microphone services unavailable · Reload this conversation to try again.";
            }
        }
    }

    private bool Owns(DictationSession session) => recording == session && CanDictate && microphoneOpening == session.Opening &&
        controller!.IsCurrentSelection(session.Generation) && controller.SelectedConversation?.ProviderModel.ProviderId == session.ProviderId;

    private async ValueTask VerifyMicrophoneAsync(DictationSession session, CancellationToken token) {
        token.ThrowIfCancellationRequested();
        if (!Owns(session)) {
            throw new UnauthorizedAccessException("The microphone target changed.");
        }
        await accessSession.AuthorizeMicrophoneAsync(session.Opening, session.ConversationId, token);
        var current = await Conversations.GetVoiceAsync(session.ConversationId, token);
        if (!Owns(session) || current.IsFailure || current.Value != voiceSettings) {
            throw new UnauthorizedAccessException("The microphone target changed.");
        }
    }

    private async Task HandleDictationAsync(ConversationWorkspaceIntent intent) {
        if (disposed || controller is null || !controller.IsCurrentSelection(intent.Generation)) {
            return;
        }
        if (intent.Action == ConversationWorkspaceAction.CancelRecording) {
            await EndDictationAsync();
            return;
        }
        if (!CanDictate || controller.IsMutating || dialogCommandPending || recording is { Phase: not DictationPhase.Recording }) {
            return;
        }
        if (intent.Action == ConversationWorkspaceAction.SelectMicrophone) {
            if (recording is null && microphones.Any(item => item.Key == intent.MicrophoneId)) {
                selectedMicrophone = intent.MicrophoneId;
                microphoneLanguage = null;
                microphoneError = string.Empty;
            }
            return;
        }
        if (microphones.FirstOrDefault(item => item.Key == selectedMicrophone) is not { } option) {
            return;
        }
        if (intent.Action == ConversationWorkspaceAction.ToggleLanguage) {
            if (recording is null) {
                showLanguage = !showLanguage;
            }
            return;
        }
        if (intent.Action == ConversationWorkspaceAction.SelectLanguage) {
            if (recording is null && showLanguage && intent.MicrophoneId == selectedMicrophone && intent.Text is { } language) {
                microphoneLanguage = language;
                microphoneError = string.Empty;
            }
            return;
        }
        if (SelectedLanguage.Length > 32 || SelectedLanguage.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-')) {
            microphoneError = "Choose a language or check the language code.";
            return;
        }
        showLanguage = false;
        var session = recording ??= new(intent.Generation, microphoneOpening!, controller.SelectedConversation!.ProviderModel.ProviderId,
            VoiceDraft.Capture(draftPrompt, 0, draftRevision));
        var token = session.Lifetime.Token;
        ValueTask Verify(CancellationToken ct) => VerifyMicrophoneAsync(session, ct);
        try {
            if (session.Phase == DictationPhase.Recording) {
                session.Phase = DictationPhase.Finishing;
                session.Transcript = string.Empty;
                var result = await dictation!.StopAsync(session.Capture, session.Owner, Verify, session.Caller, token);
                if (!Owns(session)) {
                    return;
                }
                if (string.IsNullOrWhiteSpace(result.Text)) {
                    await EndDictationAsync("No speech detected · Try again");
                    return;
                }
                var merged = session.Draft.Append(draftPrompt, 0, draftRevision, result.Text);
                draftPrompt = merged.Text;
                draftRevision++;
                composerKey++;
                if (result.AutoSendRecording && merged.Send) {
                    await SendDraftAsync(session.Generation, draftPrompt, draftRevision, session);
                }
                if (recording == session) {
                    await EndDictationAsync();
                }
                return;
            }
            microphoneError = string.Empty;
            session.Caller = await accessSession.ResolveMicrophoneCallerAsync(session.ConversationId, token);
            await dictation!.StartAsync(session.Capture, session.Owner, Verify, session.ProviderId, option, SelectedLanguage,
                voiceSettings!.AutoSendRecording, !session.Draft.WasEmpty, session.Caller,
                text => _ = InvokeAsync(() => {
                    if (Owns(session) && session.Phase == DictationPhase.Recording) {
                        session.Transcript = text;
                        StateHasChanged();
                    }
                }), token);
            if (!Owns(session)) {
                if (recording == session) {
                    await EndDictationAsync();
                }
                return;
            }
            session.Phase = DictationPhase.Recording;
            _ = session.Capture.ObserveLiveFailureAsync(error => InvokeAsync(async () => {
                await FailDictationAsync(session, error);
                if (!disposed) {
                    StateHasChanged();
                }
            }));
        } catch (Exception exception) {
            await FailDictationAsync(session, exception);
        }
    }

    private async Task FailDictationAsync(DictationSession session, Exception error) {
        if (recording != session) {
            return;
        }
        if (error is OperationCanceledException) {
            await EndDictationAsync();
            return;
        }
        Logger.LogWarning("Simple Chat dictation failed in {Phase} with {FailureType}", session.Phase, error.GetType().Name);
        await EndDictationAsync(error is UnauthorizedAccessException ? "Mic off · Access changed. Reopen this chat." :
            BrowserVoiceCapture.ErrorMessage(error, session.Phase == DictationPhase.Starting));
    }

    private Task RetireMicrophoneAsync() {
        voiceSettings = null;
        microphones = [];
        selectedMicrophone = null;
        microphoneLanguage = null;
        showLanguage = false;
        accessSession.Retire(microphoneOpening);
        microphoneOpening = null;
        return EndDictationAsync();
    }

    private async Task EndDictationAsync(string error = "") {
        microphoneError = error;
        if (recording is not { } session) {
            return;
        }
        recording = null;
        session.Dispose();
        try {
            await dictation!.ReleaseAsync(session.Owner);
        } catch (Exception exception) {
            Logger.LogWarning("Could not release Simple Chat microphone with {FailureType}", exception.GetType().Name);
        }
    }
}
