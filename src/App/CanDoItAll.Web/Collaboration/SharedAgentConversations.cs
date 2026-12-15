using CanDoItAll.AgentFramework.Components;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Conversations.Components.Presentation;
using CanDoItAll.Conversations.Shell;
using CanDoItAll.Web.Components.Collaboration;

namespace CanDoItAll.Web.Collaboration;

internal sealed class SharedAgentConversations(SharedProjectAssistant assistant, IConversationShellCoordinator shell,
    ILogger<SharedAgentConversations> logger) : IConversationShellContributor {
    private static readonly ConversationPresentationKey Start = new(nameof(Start));
    private static readonly ConversationPresentationKey Resume = new(nameof(Resume));
    private static readonly ConversationPresentationKey Close = new(nameof(Close));
    private readonly Dictionary<string, Window> windows = [];
    private IReadOnlyList<ConversationShellParticipant> available = [];
    private IReadOnlyDictionary<ConversationPresentationKey, AgentDefinition> agents = new Dictionary<ConversationPresentationKey, AgentDefinition>();
    private string? failure;
    private long generation;

    public bool HasParticipants => windows.Count > 0 || available.Count > 0;

    public void Reset() {
        generation++;
        ProjectId = null;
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
    public Guid? ProjectId { get; set; }

    public Task InitializeAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public async Task RefreshAsync(CancellationToken token) {
        var version = ++generation;
        try {
            var catalog = await assistant.ListAsync(token);
            if (version != generation || token.IsCancellationRequested) {
                return;
            }
            agents = catalog.Agents.Where(item => catalog.Executable.Contains(item.Id))
                .OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(item => AgentParticipantPresentationMapper.AgentKey(item.Id));
            var teams = catalog.Teams.SelectMany(team => team.AgentIds.Select(id => (id, team.Name)))
                .ToLookup(item => item.id, item => item.Name);
            available = agents.Values.Select(agent => new ConversationShellParticipant(SourceId, Kind,
                AgentParticipantPresentationMapper.MapCompactItem(agent, false, false, "assigned-conversation-agent",
                    $"floating-agent-chat-agent-list-select-{agent.Id:N}",
                    [new(Start, $"Start a new chat with {agent.Name}", "add_comment", "assigned-open-chat")],
                    teams: teams[agent.Id], showModel: false))).ToArray();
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
        foreach (var item in windows.Values.Where(item => !agents.ContainsKey(item.Participant)).ToArray()) {
            CloseWindow(item.Id);
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public ConversationShellContributorSnapshot Snapshot() => new(available,
        windows.Values.Select(item => new ConversationShellActiveItem(SourceId, Kind,
            new(new(item.Id), item.Name, [], [new(Resume, "Open", "open_in_new"), new(Close, "End session", "close")]))).ToArray(),
        windows.Values.Select(item => item.Descriptor).ToArray(), [new($"{available.Count} available", PresentationTone.Default)],
        failure, RefreshAsync);

    public Task HandleParticipantActionAsync(ParticipantActionRequest request, CancellationToken cancellationToken = default) =>
        request.ActionKey == Start ? OpenAsync(request.ParticipantKey, ProjectId, cancellationToken) : Task.CompletedTask;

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
        var id = Guid.NewGuid().ToString("N");
        var descriptor = new ConversationShellWindowDescriptor(new(SourceId, id), Kind, "floating-agent-chat-window",
            $"Chat with {agent.Name}", "Active agent chat", agent.Name, agent.RoleTitle, typeof(SharedAgentWindowContent),
            new Dictionary<string, object> {
                [nameof(SharedAgentWindowContent.Agent)] = agent,
                [nameof(SharedAgentWindowContent.WindowId)] = id,
                [nameof(SharedAgentWindowContent.InitialProject)] = project!
            }, keepContentMounted: true) {
            Avatar = AgentParticipantPresentationMapper.MapAvatar(agent)
        };
        windows.Add(id, new(id, agent.Name, participant, descriptor));
        shell.HideCatalog();
        shell.FocusWindow(SourceId, id);
    }

    public Task HandleActiveActionAsync(ConversationActionRequest request, CancellationToken cancellationToken = default) {
        if (windows.ContainsKey(request.ItemKey.Value)) {
            if (request.ActionKey == Resume) {
                shell.HideCatalog();
                shell.FocusWindow(SourceId, request.ItemKey.Value);
            } else if (request.ActionKey == Close) {
                CloseWindow(request.ItemKey.Value);
            }
        }
        return Task.CompletedTask;
    }

    public Task HandleWindowCloseAsync(string windowId, CancellationToken cancellationToken = default) {
        CloseWindow(windowId);
        return Task.CompletedTask;
    }

    public void CloseWindow(string id) {
        if (windows.Remove(id)) {
            shell.ClearFocusedWindow(SourceId, id);
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    private sealed record Window(string Id, string Name, ConversationPresentationKey Participant, ConversationShellWindowDescriptor Descriptor);
}
