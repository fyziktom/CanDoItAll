using CanDoItAll.Components.BaseLib;
using CanDoItAll.Modules.Collaboration;
using CanDoItAll.Modules.Collaboration.Pages;
using CanDoItAll.Web.Collaboration;
using Microsoft.AspNetCore.Components;

namespace CanDoItAll.Web.Components.Collaboration;

public partial class PrivateConversationSharing {
    [Parameter, EditorRequired] public PrivateConversationsPage.ToolContext Context { get; set; } = default!;
    [Parameter] public bool Disabled { get; set; }

    private enum Mode { Link, Person, Agent, Manage }

    private readonly CancellationTokenSource lifetime = new();
    private Mode mode;
    private bool open;
    private bool busy;
    private string? failure;
    private string? completed;
    private Guid operation;
    private long through;
    private DateTimeOffset? cutoff;
    private bool follow;
    private int days;
    private string title = string.Empty;
    private string query = string.Empty;
    private IReadOnlyList<ConversationPerson> people = [];
    private ConversationPerson? recipient;
    private ConversationShare[] links = [];
    private int offset;
    private Guid? createdLink;
    private Guid? newGroup;
    private IReadOnlyList<ConversationAgent> agents = [];
    private Guid agent;
    private Guid actor;
    private SharedThreadAgentReview? review;
    private ConversationDetail? agentView;
    private Guid firstMessage;
    private Guid lastMessage;
    private string question = string.Empty;
    private ConversationSuggestion? answer;

    private ConversationSummary Summary => Context.Detail.Summary;
    private bool Direct => Summary.Kind == ConversationKind.Direct;
    private bool CanInvite => Direct || Summary.IsOwner;
    private bool CanStartGroup => !Direct || !Context.Detail.HasNewer && !string.IsNullOrWhiteSpace(title);
    private bool AlreadyAdded => Context.Detail.Agents.Any(item => item.SponsorId == actor && item.Id == agent);
    private string Scope => follow ? "All history visible to you, including new messages until expiry" :
        cutoff is { } date ? $"History visible to you through message #{through} · {date:u}" : "No messages to share yet";

    private string Address(Guid grant) => Navigation.ToAbsoluteUri(SharedThreadRoute.Path(grant)).AbsoluteUri;

    private ButtonTone Tone(Mode choice) => mode == choice ? ButtonTone.Info : ButtonTone.Default;

    private Task OpenAsync() {
        open = true;
        return SelectAsync(Context.IsPersonal ? Mode.Agent : Mode.Link);
    }

    private void Close() {
        if (!busy) {
            open = false;
            Clear();
        }
    }

    private void Clear() {
        operation = Guid.NewGuid();
        completed = null;
        failure = null;
        recipient = null;
        createdLink = null;
        newGroup = null;
        review = null;
        answer = null;
        people = [];
        agents = [];
        links = [];
        query = string.Empty;
        title = string.Empty;
        follow = false;
        days = 7;
        agentView = null;
        question = string.Empty;
    }

    private Task SelectAsync(Mode choice) {
        if (busy) {
            return Task.CompletedTask;
        }
        Clear();
        mode = choice;
        var last = Context.Detail.Messages.LastOrDefault();
        through = last?.Sequence ?? 0;
        cutoff = last?.CreatedAtUtc;
        return mode switch {
            Mode.Link or Mode.Person => SearchAsync(),
            Mode.Agent => RunAsync(async token => {
                actor = (await Accounts.RequireCurrentAsync(token)).UserId;
                agents = await Agents.AvailableAsync(token);
                agent = agents.FirstOrDefault()?.Id ?? Guid.Empty;
                agentView = Context.Detail;
                firstMessage = agentView.Messages.LastOrDefault()?.MessageId ?? Guid.Empty;
                lastMessage = firstMessage;
            }),
            Mode.Manage => PageAsync(0),
            _ => throw new ArgumentOutOfRangeException(nameof(choice))
        };
    }

    private static string AccountCode(Guid id) => id.ToString("N")[..8];

    private string AccountLabel(ConversationPerson person) =>
        people.Any(other => other.UserId != person.UserId && string.Equals(other.DisplayName, person.DisplayName, StringComparison.OrdinalIgnoreCase))
            ? $"{person.DisplayName} · {AccountCode(person.UserId)}"
            : person.DisplayName;

    private void Choose(ConversationPerson person) {
        recipient = person;
        operation = Guid.NewGuid();
    }

    private Task SearchAsync() => RunAsync(async token => {
        recipient = null;
        people = [];
        var members = Context.Detail.Members.Select(item => item.Person.UserId).ToHashSet();
        people = (await Accounts.SearchAsync(query, token)).Where(item => !members.Contains(item.UserId)).ToArray();
    });

    private Task PageAsync(int start) => RunAsync(async token => {
        links = await Conversations.ThreadSharesAsync(Summary.MembershipKey, start, token);
        offset = start;
    });

    private Task RevokeAsync(Guid id) => RunAsync(async token => {
        await Conversations.RevokeThreadShareAsync(Summary.MembershipKey, id, token);
        links = links.Select(link => link.Id == id ? link with { RevokedAtUtc = Clock.GetUtcNow() } : link).ToArray();
    });

    private Task CreateAsync() => RunAsync(async token => {
        if (recipient is { } person) {
            createdLink = await Conversations.ShareThreadAsync(Summary.MembershipKey, person.UserId, operation, through, follow, days, token);
        }
    });

    private void ClearAgentReview() {
        review = null;
        answer = null;
        failure = null;
        operation = Guid.NewGuid();
    }

    private static string MessageLabel(ConversationEntry row) =>
        $"#{row.Sequence} · {row.Author.DisplayName} · {row.Body[..Math.Min(row.Body.Length, 60)]}";

    private Task PreviewAsync() => RunAsync(async token => {
        if (agentView is { } view) {
            var selection = SharedThreadAgentReview.Capture(view, firstMessage, lastMessage, question);
            await Reviews.RequireAsync(selection.Source, token);
            await Actions.RequireAgentAsync(view.Summary, agent, token);
            review = selection;
        }
    });

    private Task ReviewAsync() => RunAsync(async token => {
        if (review is { } selection && agentView is { } view && answer is null) {
            await Reviews.RequireAsync(selection.Source, token);
            var reply = await Actions.RequestAsync(view.Summary, selection.Source.Messages, selection.Prompt, agent, operation, operation, token);
            await Reviews.RequireAsync(selection.Source, token);
            answer = reply;
        }
    });

    private Task AddAsync() => RunAsync(async token => {
        if (Direct) {
            newGroup = await Conversations.ContinueInGroupAsync(new(Summary.MembershipKey, operation, through, title,
                mode == Mode.Person ? recipient?.UserId : null, mode == Mode.Agent ? agent : null), token);
            completed = "Group created. The original direct conversation remains private.";
        } else if (mode == Mode.Agent) {
            await Conversations.AddAgentAsync(Summary.MembershipKey, agent, token);
            completed = "Agent added. Use Ask AI to review the text before sending it to the agent.";
        } else if (mode == Mode.Person && recipient is { } person) {
            await Conversations.InviteWithHistoryAsync(Summary.MembershipKey, person.UserId, token);
            completed = $"Invited {person.DisplayName} with access to the group history after acceptance.";
        }
        if (completed is not null && !token.IsCancellationRequested) {
            await Context.Refresh.InvokeAsync();
        }
    });

    private async Task RunAsync(Func<CancellationToken, Task> operationAsync) {
        if (busy || !open || lifetime.IsCancellationRequested) {
            return;
        }
        busy = true;
        failure = null;
        try {
            await operationAsync(lifetime.Token);
        } catch (OperationCanceledException) when (lifetime.IsCancellationRequested) {
        } catch (ConversationRejectedException rejected) {
            failure = rejected.Message;
        } catch (UnauthorizedAccessException) {
            Clear();
            failure = "Access changed. Reopen the conversation to check your permissions.";
        } catch (Exception error) {
            Logger.LogWarning("Could not confirm conversation sharing action {Action} ({Failure}).", mode, error.GetType().Name);
            failure = "The result could not be confirmed. Check My links, Participants or agent usage before retrying.";
        } finally {
            busy = false;
        }
    }

    public void Dispose() {
        lifetime.Cancel();
        lifetime.Dispose();
    }
}
