using CanDoItAll.Components.BaseLib;
using CanDoItAll.Modules.Collaboration;
using CanDoItAll.Modules.Collaboration.Pages;
using CanDoItAll.Web.Collaboration;
using Microsoft.AspNetCore.Components;

namespace CanDoItAll.Web.Components.Collaboration;

public partial class PrivateConversationSharing {
    [Parameter, EditorRequired] public PrivateConversationsPage.ToolContext Context { get; set; } = default!;
    [Parameter] public bool Disabled { get; set; }

    private enum Mode { Link, Person, Agent, Manage, Files }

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
    private bool includeHistory;
    private GroupFileRecovery? recovery;
    private GroupHistoryFile[]? files;
    private readonly HashSet<Guid> selectedFiles = [];
    private int fileOffset;
    private const int FilesPerPage = 5;
    private IReadOnlyList<ConversationAgent> agents = [];
    private Guid agent;
    private Guid actor;
    private SharedThreadAgentReview? review;
    private bool privateRequest;
    private ConversationEntry[] privateFiles = [];
    private readonly List<ConversationEvidence> privateEvidence = [];
    private bool HasPrivateSource => review?.HasText == true || privateEvidence.Count > 0;
    private ConversationDetail? agentView;
    private Guid firstMessage;
    private Guid lastMessage;
    private string question = string.Empty;
    private ConversationSuggestion? answer;

    private ConversationSummary Summary => Context.Detail.Summary;
    private bool Direct => Summary.Kind == ConversationKind.Direct;
    private bool CanInvite => Direct || Summary.IsOwner;
    private bool CanStartGroup => !Direct || files is not null && !Context.Detail.HasNewer &&
        !string.IsNullOrWhiteSpace(title) && !OverFileLimit;
    private long FileBytes => files?.Where(file => selectedFiles.Contains(file.MessageId)).Sum(file => (long)file.Bytes) ?? 0;
    private bool OverFileLimit => FileBytes > PrivateConversationService.MaximumGroupFileBytes;
    private static string FileCount(int count) => count == 1 ? "1 file" : $"{count} files";
    private bool AudienceCurrent => recovery is not null &&
        recovery.Audience.ToHashSet().SetEquals(Context.Detail.Members.Select(member => member.MembershipId.GetValueOrDefault()));
    private static string SizeLabel(long bytes) => bytes switch {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{bytes / 1024d:0.#} KiB",
        _ => $"{bytes / (1024d * 1024):0.#} MiB"
    };
    private bool AlreadyAdded => Context.Detail.Agents.Any(item => item.SponsorId == actor && item.Id == agent);
    private string Scope => follow ? "All history visible to you, including new messages until expiry" :
        cutoff is { } date ? $"History visible to you through message #{through} · {date:u}" : "No messages to share yet";

    private string Address(Guid grant) => Navigation.ToAbsoluteUri(SharedThreadRoute.Path(grant)).AbsoluteUri;

    private ButtonTone Tone(Mode choice) => mode == choice ? ButtonTone.Info : ButtonTone.Default;

    private Task OpenAsync() {
        open = true;
        recovery = null;
        return SelectAsync(Context.IsPersonal ? Mode.Agent : Mode.Link);
    }

    private void Close() {
        if (!busy) {
            open = false;
            Clear();
        }
    }

    private void Clear() {
        privateRequest = false;
        privateFiles = [];
        privateEvidence.Clear();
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
        files = null;
        selectedFiles.Clear();
        fileOffset = 0;
        includeHistory = true;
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
            Mode.Link or Mode.Person => RunAsync(async token => {
                await SearchPeopleAsync(token);
                if (mode == Mode.Link && Summary.IsOwner) {
                    recovery = await Conversations.MissingGroupFilesAsync(Summary.MembershipKey, token);
                } else if (mode == Mode.Person) {
                    await LoadDirectFilesAsync(token);
                }
            }),
            Mode.Files => RunAsync(async token => {
                recovery = await Conversations.MissingGroupFilesAsync(Summary.MembershipKey, token);
                files = recovery?.Files ?? [];
                SelectAllFiles(true);
            }),
            Mode.Agent => RunAsync(async token => {
                actor = (await Accounts.RequireCurrentAsync(token)).UserId;
                agents = await Agents.AvailableAsync(token);
                agent = agents.FirstOrDefault()?.Id ?? Guid.Empty;
                agentView = Context.Detail;
                firstMessage = agentView.Messages.LastOrDefault()?.MessageId ?? Guid.Empty;
                lastMessage = firstMessage;
                await LoadDirectFilesAsync(token);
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

    private Task SearchAsync() => RunAsync(SearchPeopleAsync);

    private async Task SearchPeopleAsync(CancellationToken token) {
        recipient = null;
        people = [];
        var members = Context.Detail.Members.Select(item => item.Person.UserId).ToHashSet();
        people = (await Accounts.SearchAsync(query, token)).Where(item => !members.Contains(item.UserId)).ToArray();
    }

    private async Task LoadDirectFilesAsync(CancellationToken token) {
        if (Direct && !Context.Detail.HasNewer) {
            files = await Conversations.ReviewDirectFilesAsync(Summary.MembershipKey, through, token);
            SelectAllFiles(true);
        }
    }

    private void SelectAllFiles(bool include) {
        selectedFiles.Clear();
        if (include && files is not null) {
            selectedFiles.UnionWith(files.Select(item => item.MessageId));
        }
        operation = Guid.NewGuid();
    }

    private void SelectFile(Guid id, bool include) {
        if (include) {
            selectedFiles.Add(id);
        } else {
            selectedFiles.Remove(id);
        }
        operation = Guid.NewGuid();
    }

    private Task RestoreFilesAsync() => RunAsync(async token => {
        if (recovery is not null && AudienceCurrent && selectedFiles.Count > 0 && !OverFileLimit) {
            await Conversations.RestoreGroupFilesAsync(recovery, selectedFiles.ToArray(), token);
            completed = $"Added {FileCount(selectedFiles.Count)} to the original group messages.";
            recovery = null;
            await Context.Refresh.InvokeAsync();
        }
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

    private void ChoosePurpose(bool ask) {
        if (privateRequest != ask) {
            privateRequest = ask;
            ClearAgentReview();
        }
    }

    private void ClearAgentReview() {
        privateFiles = [];
        privateEvidence.Clear();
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
            privateFiles = view.Messages.Where(row => row.Attachment is not null && selection.Source.Messages.Contains(row.MessageId)).ToArray();
            review = selection;
        }
    });

    private Task TogglePrivateFileAsync(Guid id) => RunAsync(async token => {
        if (!privateRequest || review is null || answer is not null || !privateFiles.Any(row => row.MessageId == id)) {
            return;
        }
        if (privateEvidence.RemoveAll(item => item.Asset.MessageId == id) > 0) {
            operation = Guid.NewGuid();
            return;
        }
        if (privateEvidence.Count >= ConversationRound.MaximumFiles) {
            throw new ConversationRejectedException("Select up to five files.");
        }
        var evidence = await Actions.ReviewFileAsync(Summary.MembershipKey, id, token);
        token.ThrowIfCancellationRequested();
        privateEvidence.Add(evidence);
        operation = Guid.NewGuid();
    });

    private Task ReviewAsync() => RunAsync(async token => {
        if (review is { } selection && agentView is { } view && answer is null && HasPrivateSource) {
            await Reviews.RequireAsync(selection.Source, token);
            var chosen = privateEvidence.OrderBy(file => Array.IndexOf(selection.Source.Messages, file.Asset.MessageId))
                .Select(file => file.Asset).ToArray();
            var reply = await Actions.RequestAsync(view.Summary, selection.Source.Messages, selection.Prompt, agent, operation, operation, token, chosen);
            await Reviews.RequireAsync(selection.Source, token);
            answer = reply;
        }
    });

    private Task AddAsync() => RunAsync(async token => {
        if (Direct) {
            newGroup = await Conversations.ContinueInGroupAsync(new(Summary.MembershipKey, operation, through, title,
                mode == Mode.Person ? recipient?.UserId : null, mode == Mode.Agent ? agent : null, selectedFiles.ToArray()), token);
            completed = selectedFiles.Count == 0 ? "Group created. The original direct conversation remains private." :
                $"Group created with {FileCount(selectedFiles.Count)}. The original direct conversation remains private.";
        } else if (mode == Mode.Agent) {
            await Conversations.AddAgentAsync(Summary.MembershipKey, agent, token);
            completed = "Agent added. Use Ask AI to choose the messages and files to send.";
        } else if (mode == Mode.Person && recipient is { } person) {
            var change = includeHistory ? ConversationMembershipChange.InviteWithHistory : ConversationMembershipChange.Invite;
            await Conversations.ChangeMembershipAsync(Summary.MembershipKey, change, person.UserId, token: token);
            completed = includeHistory ? $"Invited {person.DisplayName} with access to the group history after acceptance." :
                $"Invited {person.DisplayName} to see only messages sent after acceptance.";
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
