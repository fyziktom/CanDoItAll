using CanDoItAll.AgentFramework.Components;
using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Components.BaseLib;
using CanDoItAll.Modules.AgentFramework;
using CanDoItAll.Modules.AgentFramework.Pages.Components;
using CanDoItAll.Conversations.Components.Presentation;
using CanDoItAll.Conversations.Shell;
using CanDoItAll.Web.Components.Collaboration;

namespace CanDoItAll.Web.Collaboration;

internal sealed class SharedAgentConversations(SharedProjectAssistant assistant, IConversationShellCoordinator shell,
    SharedAgentHistory history, DialogService dialogs, NotificationService notifications, TimeProvider clock,
    IFloatingAgentChatSettingsService preferences,
    ILogger<SharedAgentConversations> logger) : IConversationShellContributor {
    // The workspace registry also tracks privileged automation runs. Assigned chats have a separate lifetime.
    private readonly ActiveAgentChatRegistry active = new(clock);
    private FloatingAgentChatSettings? settings;
    private readonly Dictionary<ConversationPresentationKey, HistoryPicker> selecting = [];
    private readonly Dictionary<string, Window> windows = [];
    private IReadOnlyList<ConversationShellParticipant> available = [];
    private IReadOnlyDictionary<ConversationPresentationKey, AgentDefinition> agents = new Dictionary<ConversationPresentationKey, AgentDefinition>();
    private string? failure;
    private long generation;

    public bool HasParticipants => windows.Count > 0 || available.Count > 0;

    public void Reset() {
        generation++;
        settings = null;
        ProjectId = null;
        foreach (var pending in selecting.Values.ToArray()) {
            pending.Owner.Cancel();
        }
        failure = null;
        agents = new Dictionary<ConversationPresentationKey, AgentDefinition>();
        available = [];
        foreach (var id in windows.Keys.ToArray()) {
            CloseWindow(id);
        }
    }

    public string SourceId => nameof(SharedAgentConversations);
    public ConversationParticipantKind Kind => ConversationParticipantKind.Agent;
    public event EventHandler? Changed;
    internal event Func<AgentChatHandleId, Task>? Hiding;
    public Guid? ProjectId { get; set; }

    public Task InitializeAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public async Task RefreshAsync(CancellationToken token) {
        var version = ++generation;
        try {
            var catalog = await assistant.ListAsync(token);
            var policy = settings ?? await preferences.GetSettingsAsync(token);
            if (version != generation || token.IsCancellationRequested) {
                return;
            }
            settings = policy;
            agents = catalog.Agents.Where(item => catalog.Executable.Contains(item.Id))
                .OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(item => AgentParticipantPresentationMapper.AgentKey(item.Id));
            var teams = catalog.Teams.SelectMany(team => team.AgentIds.Select(id => (id, team.Name)))
                .ToLookup(item => item.id, item => item.Name);
            available = agents.Select(item => AgentConversationShellUi.Participant(SourceId, item.Value, item.Key, false,
                teams: teams[item.Value.Id], itemTestId: "assigned-conversation-agent", startTestId: "assigned-open-chat")).ToArray();
            failure = null;
        } catch (OperationCanceledException) when (token.IsCancellationRequested) {
            return;
        } catch (Exception error) {
            if (version != generation) {
                return;
            }
            logger.LogWarning("Cannot load assigned chat participants ({Failure}).", error.GetType().Name);
            failure = "Agent access could not be verified. Refresh to retry.";
            agents = new Dictionary<ConversationPresentationKey, AgentDefinition>();
            available = [];
        }
        foreach (var pending in selecting.Where(pair => !agents.ContainsKey(pair.Key)).ToArray()) {
            pending.Value.Owner.Cancel();
        }
        foreach (var item in windows.Values.Where(item => !agents.ContainsKey(item.Participant)).ToArray()) {
            CloseWindow(item.Id);
        }
        if (settings is not null) {
            Prune(settings);
        }
        Changed?.Invoke(this, EventArgs.Empty);
        foreach (var (key, picker) in selecting.ToArray()) {
            if (picker.Visible is not { Count: > 0 } visible || picker.Owner.IsCancellationRequested) {
                continue;
            }
            IReadOnlyList<ChatSessionSummaryRecord> allowed;
            try {
                allowed = await history.ListAsync(picker.AgentId, token);
            } catch (OperationCanceledException) when (token.IsCancellationRequested) {
                return;
            } catch (Exception error) {
                logger.LogWarning("Cannot revalidate agent history for {AgentId} ({Failure}).", picker.AgentId, error.GetType().Name);
                allowed = [];
            }
            if (version != generation || token.IsCancellationRequested) {
                return;
            }
            if (selecting.GetValueOrDefault(key) == picker && picker.Visible is not null &&
                !visible.IsSubsetOf(allowed.Select(item => item.Id))) {
                picker.Owner.Cancel();
                notifications.Warning("History closed", "Available conversations changed. Open history again to see the current list.");
            }
        }
    }

    public ConversationShellContributorSnapshot Snapshot() =>
        new(available, active.Snapshot().Select(ActiveItem).ToArray(),
            windows.Values.Select(item => item.Descriptor).ToArray(), [new($"{available.Count} available", PresentationTone.Default)],
            failure, RefreshAsync);

    private ConversationShellActiveItem ActiveItem(ActiveAgentChat chat) {
        var window = windows[chat.HandleId.ToString()];
        var item = AgentActiveChatPresentationMapper.Map(chat, new(window.Id));
        return new(SourceId, Kind, item with { DisplayName = window.DisplayName });
    }

    public async Task HandleParticipantActionAsync(ParticipantActionRequest request, CancellationToken cancellationToken = default) {
        if (request.ActionKey == AgentConversationShellUi.NewChat) {
            await OpenAsync(request.ParticipantKey, ProjectId, cancellationToken);
            return;
        }
        if (request.ActionKey != AgentConversationShellUi.History ||
            !agents.TryGetValue(request.ParticipantKey, out var agent) || selecting.ContainsKey(request.ParticipantKey)) {
            return;
        }
        using var owner = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var picker = new HistoryPicker(agent.Id, owner);
        selecting.Add(request.ParticipantKey, picker);
        try {
            var sessions = await history.ListAsync(agent.Id, owner.Token);
            var focused = shell.Snapshot().FocusedWindow;
            var current = windows.Values.FirstOrDefault(item => item.Participant == request.ParticipantKey && item.Descriptor.Key == focused);
            picker.Visible = sessions.Take(AgentThreadHistoryDialog.MaxThreadCount).Select(item => item.Id).ToHashSet();
            var selected = await AgentConversationShellUi.SelectThreadAsync(dialogs, agent, sessions, current?.SessionId, owner.Token);
            picker.Visible = null;
            if (selected is not Guid sessionId || owner.IsCancellationRequested) {
                return;
            }
            await OpenOwnedThreadAsync(agent.Id, sessionId, owner.Token);
        } catch (OperationCanceledException) when (owner.IsCancellationRequested) {
        } catch (Exception error) {
            logger.LogWarning("Cannot open assigned agent history for {AgentId} ({Failure}).", agent.Id, error.GetType().Name);
            failure = "This history could not be opened. Check your current access and refresh the catalog.";
            Changed?.Invoke(this, EventArgs.Empty);
        } finally {
            selecting.Remove(request.ParticipantKey);
        }
    }

    internal async Task OpenOwnedThreadAsync(Guid agentId, Guid sessionId, CancellationToken token) {
        var key = AgentParticipantPresentationMapper.AgentKey(agentId);
        var thread = await history.ReadAsync(agentId, sessionId, token);
        token.ThrowIfCancellationRequested();
        if (!agents.TryGetValue(key, out var agent)) {
            throw new UnauthorizedAccessException();
        }
        var opened = windows.Values.FirstOrDefault(item => item.Participant == key && item.SessionId == sessionId);
        if (opened is not null) {
            active.Show(opened.Handle);
            shell.FocusWindow(SourceId, opened.Id);
        } else {
            OpenWindow(key, agent, thread.ProjectId, thread);
        }
    }

    public async Task OpenAsync(ConversationPresentationKey participant, Guid? project, CancellationToken token) {
        await RefreshAsync(token);
        if (token.IsCancellationRequested) {
            return;
        }
        if (!agents.TryGetValue(participant, out var agent)) {
            failure ??= "This agent is no longer available.";
            shell.ShowCatalog();
            return;
        }
        OpenWindow(participant, agent, project, null);
    }

    private void Prune(FloatingAgentChatSettings policy) {
        if (active.PruneExpired(policy) > 0) {
            RemoveExpiredWindows();
        }
    }

    private void RemoveExpiredWindows() {
        var retained = active.Snapshot().Select(item => item.HandleId).ToHashSet();
        foreach (var window in windows.Values.Where(item => !retained.Contains(item.Handle)).ToArray()) {
            CloseWindow(window.Id);
        }
    }

    private void OpenWindow(ConversationPresentationKey participant, AgentDefinition agent, Guid? project, SharedAgentThread? thread) {
        var policy = settings ?? throw new InvalidOperationException("Agent chat settings have not been loaded.");
        Prune(policy);
        if (windows.Count >= policy.MaximumActiveChats) {
            notifications.Warning("Chat limit reached", $"Stop an inactive chat before opening another. You can keep {policy.MaximumActiveChats} chats active.");
            return;
        }
        var chat = active.Open(new(agent.Id, agent.Name, agent.RoleTitle, agent.AvatarImageUrl), null, policy);
        var handle = chat.HandleId;
        var id = handle.ToString();
        var descriptor = AgentConversationShellUi.Window<SharedAgentWindowContent>(new(SourceId, id), chat.Agent,
            new Dictionary<string, object> {
                [nameof(SharedAgentWindowContent.Agent)] = agent,
                [nameof(SharedAgentWindowContent.Handle)] = handle,
                [nameof(SharedAgentWindowContent.InitialProject)] = project!
            });
        windows.Add(id, new(participant, descriptor, handle) {
            Restored = thread, SessionId = thread?.SessionId, Persisted = thread?.Revision is not null
        });
        RemoveExpiredWindows();
        shell.FocusWindow(SourceId, id);
    }

    public SharedAgentThread? TakeRestoredThread(AgentChatHandleId handle) {
        var window = windows[handle.ToString()];
        var restored = window.Restored;
        window.Restored = null;
        return restored;
    }

    public void Update(AgentChatHandleId handle, Guid sessionId, string title, string? projectName, bool persisted, bool busy, bool draft) {
        if (!windows.TryGetValue(handle.ToString(), out var window)) {
            return;
        }
        var state = busy ? ActiveAgentChatRunState.Running : ActiveAgentChatRunState.Idle;
        var chat = active.Snapshot().Single(item => item.HandleId == handle);
        window.Persisted = persisted;
        var name = projectName is null ? $"{chat.Agent.Name} · {title}" : $"{chat.Agent.Name} · {projectName} · {title}";
        if (window.SessionId == sessionId && window.DisplayName == name && chat.HasUnsentDraft == draft && chat.RunState == state) {
            return;
        }
        window.SessionId = sessionId;
        window.DisplayName = name;
        active.SetDraftPending(handle, draft);
        active.SetRunState(handle, state);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public Task HandleActiveActionAsync(ConversationActionRequest request, CancellationToken cancellationToken = default) {
        if (windows.TryGetValue(request.ItemKey.Value, out var window)) {
            if (AgentActiveChatPresentationMapper.ResolveAction(request.ActionKey) == AgentActiveChatPresentationAction.Stop) {
                return HandleWindowCloseAsync(request.ItemKey.Value, cancellationToken);
            }
            return RevealAsync(window, cancellationToken);
        }
        return Task.CompletedTask;
    }

    private async Task RevealAsync(Window window, CancellationToken token) {
        var requested = shell.Snapshot();
        var session = window.SessionId;
        var agentId = active.Snapshot().Single(item => item.HandleId == window.Handle).Agent.AgentId;
        try {
            if (window.Persisted && session is { } id) {
                await history.ReadAsync(agentId, id, token);
            } else {
                await assistant.RequireAgentAsync(agentId, token);
            }
        } catch (OperationCanceledException) when (token.IsCancellationRequested) {
            return;
        } catch (Exception error) {
            logger.LogWarning("Cannot revalidate active chat for {AgentId} ({Failure}).", agentId, error.GetType().Name);
            if (window.SessionId == session) {
                Revoke(window.Handle);
            }
            return;
        }
        if (!token.IsCancellationRequested && shell.Snapshot().CanReveal(window.Descriptor.Key, requested) &&
            windows.ContainsKey(window.Id) && window.Closing is null && window.SessionId == session) {
            active.Show(window.Handle);
            shell.FocusWindow(SourceId, window.Id);
        }
    }

    public async Task HandleWindowCloseAsync(string windowId, CancellationToken cancellationToken = default) {
        if (!windows.TryGetValue(windowId, out var window) || window.Closing is not null) {
            return;
        }
        using var owner = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        window.Closing = owner;
        ActiveAgentChat Snapshot() => active.Snapshot().Single(item => item.HandleId == window.Handle) with { ChatSessionId = window.SessionId };
        var presented = Snapshot();
        try {
            var decision = await AgentConversationShellUi.ConfirmCloseAsync(dialogs, presented, owner.Token);
            if (owner.IsCancellationRequested) {
                return;
            }
            if (decision == FloatingAgentChatCloseDecision.KeepActive) {
                if (Hiding is { } hiding) {
                    foreach (var handler in hiding.GetInvocationList().Cast<Func<AgentChatHandleId, Task>>()) {
                        await handler(window.Handle);
                    }
                }
                if (!windows.ContainsKey(windowId)) {
                    return;
                }
                active.KeepActive(window.Handle);
                shell.ClearFocusedWindow(SourceId, windowId);
            } else if (decision == FloatingAgentChatCloseDecision.Stop && presented.CanStop && Snapshot() == presented) {
                CloseWindow(windowId);
            }
        } catch (OperationCanceledException) when (owner.IsCancellationRequested) {
        } finally {
            window.Closing = null;
        }
    }

    public void Revoke(AgentChatHandleId handle) {
        if (windows.ContainsKey(handle.ToString())) {
            CloseWindow(handle.ToString());
            notifications.Warning("Conversation closed", "Access could not be verified. Reopen the chat to check current permissions.");
        }
    }

    private void CloseWindow(string id) {
        if (windows.Remove(id, out var window)) {
            window.Closing?.Cancel();
            if (active.Snapshot().Any(chat => chat.HandleId == window.Handle && !chat.CanStop)) {
                active.SetRunState(window.Handle, ActiveAgentChatRunState.Idle);
            }
            active.Stop(window.Handle);
            shell.ClearFocusedWindow(SourceId, id);
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    private sealed class HistoryPicker(Guid agentId, CancellationTokenSource owner) {
        public Guid AgentId => agentId;
        public CancellationTokenSource Owner => owner;
        public HashSet<Guid>? Visible { get; set; }
    }

    private sealed class Window(ConversationPresentationKey participant, ConversationShellWindowDescriptor descriptor, AgentChatHandleId handle) {
        public string Id => descriptor.Key.WindowId;
        public ConversationPresentationKey Participant => participant;
        public ConversationShellWindowDescriptor Descriptor => descriptor;
        public AgentChatHandleId Handle => handle;
        public string DisplayName { get; set; } = descriptor.Title;
        public Guid? SessionId { get; set; }
        public bool Persisted { get; set; }
        public SharedAgentThread? Restored { get; set; }
        public CancellationTokenSource? Closing { get; set; }
    }
}
