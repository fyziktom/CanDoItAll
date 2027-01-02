using CanDoItAll.AppComponents.Navigation;
using CanDoItAll.Collaboration.UI;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Logging;

namespace CanDoItAll.Modules.Collaboration.Pages;

public sealed class PrivateConversationSession(
    IPrivateConversations owner,
    IConversationAccounts accounts,
    IConversationLinks links,
    ILogger<PrivateConversationSession> logger,
    Action changed,
    Action<ConversationLocation, UrlHistoryMode> publish,
    Action<string> navigate,
    Func<Task> refreshBadge,
    IDataProtectionProvider protection,
    IConversationSearchPolicy? searchPolicy = null,
    IConversationAgentDirectory? directory = null,
    IConversationRounds? rounds = null,
    TimeProvider? clock = null) : IPrivateConversationsView, IDisposable {
    private readonly ConversationSearchPages pages = new(owner, protection, searchPolicy, clock ?? TimeProvider.System);
    private readonly CancellationTokenSource lifetime = new();
    private readonly Dictionary<Guid, ConversationComposer> drafts = [];
    private readonly Dictionary<Guid, ConversationPosition> positions = [];
    private CancellationTokenSource? pending;
    private ConversationLocation location = new();
    private string? readError;
    private string? commandError;
    private bool disposed;

    public bool IsPersonal => accounts.IsPersonal;
    public ConversationPerson? Actor { get; private set; }
    public IReadOnlyList<ConversationSummary> Items { get; private set; } = [];
    public ConversationSummary? Invitation { get; private set; }
    public ConversationDetail? Detail { get; private set; }
    public ConversationComposer? Composer { get; private set; }
    public ConversationPicker Picker { get; private set; } = new(ConversationPanel.None);
    public ConversationPicker? SearchPanel { get; private set; }
    public bool RestoringSearch => Loading && location.Search is not null && SearchPanel is null;
    public Guid? Anchor => location.MessageId;
    public long JumpVersion { get; private set; }
    public ConversationSummaryDestination? SummaryDestination => location.SummaryDestination;
    public ConversationPosition? Position => Detail is { } detail && positions.TryGetValue(detail.Summary.ConversationId, out var position)
        && position.MembershipId == detail.Summary.MembershipId ? position : null;
    public bool Archived => location.Archived;
    public int Offset => (location.ListPage - 1) * CollaborationListWindow.Size;
    public bool Saving { get; private set; }
    public bool Loading { get; private set; }
    public bool Dirty => Composer?.IsDirty == true || drafts.Count > 0 ||
        Picker.Panel == ConversationPanel.New && (Picker.SelectedAgents.Count > 0 || Picker.Recipients.Count > 0 || !string.IsNullOrWhiteSpace(Picker.Title));
    public string? Error => readError ?? commandError;

    public Task ApplyAsync(ConversationLocation next) {
        if (disposed) {
            return Task.CompletedTask;
        }
        if (next.Search is null || next.Search != location.Search || SearchPanel?.HasCurrentHits != true) {
            SearchPanel = null;
        }
        if (location.Archived != next.Archived || location.ListPage != next.ListPage) {
            Items = [];
        }
        if (Detail is not null && location.ConversationId == next.ConversationId &&
            location.MessageId == next.MessageId && location.Search != next.Search) {
            CloseTool();
        } else {
            ResetSelection();
        }
        location = next;
        commandError = null;
        return next.StartWithAgents ? BeginAgentChatAsync() : ReadAsync();
    }

    private async Task BeginAgentChatAsync() {
        await RefreshAsync();
        if (!disposed && location.StartWithAgents && Actor is not null) {
            location = location with { StartWithAgents = false };
            publish(location, UrlHistoryMode.Replace);
            await ShowAsync(ConversationPanel.New, startWithAgents: true);
        }
    }

    public Task SelectAsync(Guid? conversationId, Guid? messageId = null) {
        if (disposed) {
            return Task.CompletedTask;
        }
        var next = location with { ConversationId = conversationId, MessageId = messageId };
        publish(next, UrlHistoryMode.Push);
        return ApplyAsync(next);
    }

    public Task ListAsync(bool archived, int offset) {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        var next = location with {
            Search = null, ConversationId = null, MessageId = null,
            Archived = archived, ListPage = offset / CollaborationListWindow.Size + 1
        };
        publish(next, UrlHistoryMode.Push);
        return ApplyAsync(next);
    }

    private void ResetSelection() {
        if (Detail is { } detail && Composer is { IsDirty: true } draft) {
            drafts[detail.Summary.ConversationId] = draft;
        }
        Detail = null;
        Invitation = null;
        Composer = null;
        CloseTool();
    }

    private void CloseTool() => Picker = SearchPanel ?? new(ConversationPanel.None);

    public Task RefreshAsync() {
        pages.Clear();
        return ReadAsync();
    }
    public Task PollAsync() => pending is null && !Saving ? ReadAsync(quiet: true) : Task.CompletedTask;

    public void Remember(Guid membershipId, Guid? messageId, double offset) {
        if (disposed || Detail is not { } detail || detail.Summary.MembershipId != membershipId || !double.IsFinite(offset)) {
            return;
        }
        var id = detail.Summary.ConversationId;
        if (messageId is null) {
            positions.Remove(id);
        } else if (detail.Messages.Any(entry => entry.MessageId == messageId)) {
            positions[id] = new(membershipId, messageId.Value, offset);
        }
    }

    public Task PageAsync(ConversationDetail detail, CollaborationMessageWindow window) =>
        Detail == detail && !Loading && !Saving ? ReadAsync(window) : Task.CompletedTask;

    private CollaborationMessageWindow RefreshWindow(ConversationDetail? previous) {
        if (previous is null) {
            return Anchor is { } anchor ? CollaborationMessageWindow.Around(anchor) : CollaborationMessageWindow.Latest;
        }
        if (previous.Messages.Count == 0) {
            return CollaborationMessageWindow.Latest;
        }
        var visible = Position?.MessageId ?? Anchor;
        var index = visible is null ? previous.Messages.Count : previous.Messages.TakeWhile(entry => entry.MessageId != visible).Count();
        var pageEnd = Math.Min(index + CollaborationMessageWindow.Size, previous.Messages.Count);
        if (!previous.HasNewer && pageEnd == previous.Messages.Count) {
            return CollaborationMessageWindow.Latest;
        }
        return CollaborationMessageWindow.Before(previous.Messages[pageEnd - 1].Sequence + 1);
    }

    private Task ReadAsync(CollaborationMessageWindow? window = null, bool quiet = false) {
        var previous = Detail;
        var requested = window ?? RefreshWindow(previous);
        return QueryAsync(async token => {
            var actor = await accounts.RequireCurrentAsync(token);
            var items = await owner.ListAsync(Archived, Offset, token);
            token.ThrowIfCancellationRequested();
            if (!quiet && IsPersonal && !Archived && location is { ConversationId: null, MessageId: null, StartWithAgents: false, SummaryDestination: null, Search: null } &&
                items.FirstOrDefault() is { Membership: ConversationMembership.Active } recent) {
                location = location with { ConversationId = recent.ConversationId };
                publish(location, UrlHistoryMode.Replace);
            }
            var listed = items.FirstOrDefault(item => item.ConversationId == location.ConversationId);
            var invite = listed is { Membership: ConversationMembership.Invited } ? listed : null;
            var resume = previous is null && Anchor is null && window is null && Actor?.UserId == actor.UserId &&
                location.ConversationId is { } selectedId && positions.TryGetValue(selectedId, out var savedPosition) &&
                (listed is null || listed.MembershipId == savedPosition.MembershipId) ? savedPosition : null;
            if (previous is not null && listed is not null && previous.Summary.MembershipId != listed.MembershipId) {
                requested = CollaborationMessageWindow.Latest;
            } else if (resume is not null) {
                requested = CollaborationMessageWindow.Around(resume.MessageId);
            }
            var current = location.ConversationId is { } id && invite is null
                ? await owner.OpenAsync(id, requested, token) : null;
            token.ThrowIfCancellationRequested();
            if (window is null && requested.Direction == CollaborationMessageDirection.Before && previous is { HasNewer: false } &&
                current is not null && current.Summary.UpdatedAtUtc != previous.Summary.UpdatedAtUtc &&
                current.Summary.MembershipId == previous.Summary.MembershipId) {
                var latest = await owner.OpenAsync(current.Summary.ConversationId, CollaborationMessageWindow.Latest, token);
                token.ThrowIfCancellationRequested();
                previous = Merge(previous, current, requested.Direction);
                current = latest;
                requested = CollaborationMessageWindow.Latest;
            }
            if (resume is not null && invite is null && current?.Summary.MembershipId != resume.MembershipId && location.ConversationId is { } reopened) {
                positions.Remove(reopened);
                current = await owner.OpenAsync(reopened, CollaborationMessageWindow.Latest, token);
                token.ThrowIfCancellationRequested();
            }

            await RequireActorAsync(actor.UserId, token);
            if (Actor is not null && Actor.UserId != actor.UserId) {
                ClearPrivateState();
                previous = null;
            }
            var countsChanged = Items.Sum(item => item.UnreadCount) != items.Sum(item => item.UnreadCount);
            Actor = actor;
            Items = items;
            Invitation = invite;
            readError = null;
            foreach (var item in items) {
                if (drafts.TryGetValue(item.ConversationId, out var draft) && draft.MembershipId != item.MembershipId) {
                    drafts.Remove(item.ConversationId);
                }
                if (positions.TryGetValue(item.ConversationId, out var point) && point.MembershipId != item.MembershipId) {
                    positions.Remove(item.ConversationId);
                }
            }
            if (current is null) {
                if (location.ConversationId is { } missing) {
                    if (previous is not null && invite is null) {
                        Items = items.Where(item => item.ConversationId != missing).ToArray();
                    }
                    if (Anchor is null || listed is not { Membership: ConversationMembership.Active }) {
                        drafts.Remove(missing);
                        positions.Remove(missing);
                    }
                    Detail = null;
                    Composer = null;
                    if (Picker.Panel is not (ConversationPanel.New or ConversationPanel.Search)) {
                        CloseTool();
                    }
                    readError = invite is null ? "This conversation or message is unavailable." : null;
                }
            } else {
                var summary = current.Summary;
                if (window?.Direction == CollaborationMessageDirection.Latest || Anchor.HasValue && previous is null ||
                    positions.TryGetValue(summary.ConversationId, out var point) && point.MembershipId != summary.MembershipId) {
                    positions.Remove(summary.ConversationId);
                }
                if (previous?.Summary.MembershipId != summary.MembershipId) {
                    CloseTool();
                    Composer = drafts.Remove(summary.ConversationId, out var saved) && saved.MembershipId == summary.MembershipId
                        ? saved : new(summary.MembershipId);
                }
                Detail = previous is not null && window?.Direction != CollaborationMessageDirection.Latest
                    ? Merge(previous, current, requested.Direction) : current;
                if (window?.Direction == CollaborationMessageDirection.Latest) {
                    JumpVersion++;
                }
                if (Anchor is { } selected && (window?.Direction == CollaborationMessageDirection.Latest || !Detail.Messages.Any(entry => entry.MessageId == selected))) {
                    location = location with { ConversationId = summary.ConversationId, MessageId = null };
                    publish(location, UrlHistoryMode.Replace);
                }
            }
            if (location.Search is { } search) {
                await RestoreSearchAsync(actor.UserId, search, token);
            }
            if (Picker is { Searched: true } picker && picker.Panel != ConversationPanel.Search &&
                picker.Panel is not (ConversationPanel.Ask or ConversationPanel.Members or ConversationPanel.Agents) &&
                picker.Step != AgentWizardStep.Choose) {
                await PopulateAsync(picker, picker.AppliedQuery, token);
            }
            if (countsChanged) {
                await RefreshBadgeAsync();
            }
        }, quiet, workspace: true);
    }

    private static ConversationDetail Merge(ConversationDetail previous, ConversationDetail page, CollaborationMessageDirection direction) {
        if (previous.Summary.MembershipId != page.Summary.MembershipId || previous.Messages.Count == 0 || page.Messages.Count == 0) {
            return page;
        }
        if (page.Messages[0].Sequence > previous.Messages[^1].Sequence + 1 ||
            direction == CollaborationMessageDirection.Latest && previous.HasNewer) {
            return page with { Messages = previous.Messages, HasOlder = previous.HasOlder, HasNewer = true };
        }
        var combined = page.Messages.Concat(previous.Messages).DistinctBy(item => item.MessageId).OrderBy(item => item.Sequence);
        var entries = (direction == CollaborationMessageDirection.Before
            ? combined.Take(CollaborationHistory.VisibleHistoryLimit) : combined.TakeLast(CollaborationHistory.VisibleHistoryLimit)).ToArray();
        return page with {
            Messages = entries,
            HasOlder = entries[0].Sequence == page.Messages[0].Sequence ? page.HasOlder :
                previous.HasOlder || entries[0].Sequence > previous.Messages[0].Sequence,
            HasNewer = entries[^1].Sequence == page.Messages[^1].Sequence ? page.HasNewer :
                previous.HasNewer || entries[^1].Sequence < previous.Messages[^1].Sequence
        };
    }

    private async Task RequireActorAsync(Guid? expectedId, CancellationToken token) {
        token.ThrowIfCancellationRequested();
        if (expectedId is null || (await accounts.RequireCurrentAsync(token)).UserId != expectedId) {
            throw new UnauthorizedAccessException();
        }
        token.ThrowIfCancellationRequested();
    }

    private async Task QueryAsync(Func<CancellationToken, Task> query, bool quiet = false, bool workspace = false) {
        if (disposed) {
            return;
        }
        pending?.Cancel();
        using var source = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        pending = source;
        Loading = !quiet;
        if (!quiet) {
            changed();
        }
        try {
            if (!workspace) {
                await RequireActorAsync(Actor?.UserId, source.Token);
            }
            await query(source.Token);
        } catch (OperationCanceledException) when (source.IsCancellationRequested) {
        } catch (Exception exception) {
            if (!source.IsCancellationRequested) {
                if (exception is UnauthorizedAccessException) {
                    ClearPrivateState();
                    readError = "Sign in to use private conversations.";
                } else if (workspace) {
                    ClearSearch();
                    ResetSelection();
                    Items = [];
                    readError = "Conversations could not be loaded. Refresh to retry.";
                    logger.LogWarning(exception, "Private conversation read failed.");
                } else {
                    if (Picker.Panel == ConversationPanel.Search) {
                        pages.Clear();
                        Picker.ResetPages();
                        Picker.Searched = false;
                    }
                    commandError = exception is ConversationRejectedException ? exception.Message : "Search failed. Please retry.";
                    logger.LogWarning(exception, "Private conversation lookup failed.");
                }
            }
        } finally {
            if (!disposed && pending == source) {
                pending = null;
                Loading = false;
                changed();
            }
        }
    }

    public Task ShowAsync(ConversationPanel panel, ConversationEntry? entry = null) => ShowAsync(panel, false, entry);

    private Task ShowAsync(ConversationPanel panel, bool startWithAgents, ConversationEntry? entry = null) {
        commandError = null;
        if (panel == ConversationPanel.None) {
            if (Picker.Panel == ConversationPanel.Search) {
                SearchPanel = null;
                if (location.Search is not null) {
                    location = location with { Search = null };
                    publish(location, UrlHistoryMode.Push);
                }
            }
            CloseTool();
        } else {
            Picker = new(panel, entry);
            if (panel == ConversationPanel.Search) {
                SearchPanel = Picker;
            }
        }
        if (panel == ConversationPanel.New && (IsPersonal || startWithAgents)) {
            Picker.Kind = ConversationKind.Group;
            Picker.Step = AgentWizardStep.Choose;
        }
        if (panel is ConversationPanel.Agents or ConversationPanel.Ask && Detail is { } detail) {
            Picker.SelectedAgents.UnionWith(detail.Agents.Where(agent => agent.SponsorId == Actor?.UserId).Select(agent => agent.Id));
        }
        changed();
        return panel is not (ConversationPanel.None or ConversationPanel.Search or ConversationPanel.Tag)
            ? FindAsync(Picker) : Task.CompletedTask;
    }

    public async Task<IReadOnlyList<string>> SuggestTagsAsync(string prefix, CancellationToken token) {
        var actor = Actor?.UserId;
        var suggestions = await owner.SuggestTagsAsync(prefix, token);
        await RequireActorAsync(actor, token);
        return suggestions;
    }

    public Task FindAsync(ConversationPicker picker, int hitOffset = 0) {
        if (picker != Picker || picker.Panel == ConversationPanel.Search && (!picker.Tags.CanSubmit || !picker.Tags.Commit())) {
            return Task.CompletedTask;
        }
        commandError = null;
        if (picker.Panel == ConversationPanel.Search && Actor is { } actor) {
            return QueryAsync(token => SearchAsync(actor.UserId, picker, hitOffset, token));
        }
        return QueryAsync(token => PopulateAsync(picker, picker.SearchQuery, token));
    }

    private async Task RestoreSearchAsync(Guid actor, ConversationSearchLocation search, CancellationToken token) {
        if (SearchPanel is null) {
            if (pages.Restore(actor, search.Filter) is not { } tags) {
                location = location with { Search = null };
                publish(location, UrlHistoryMode.Replace);
                commandError = "This tag search is no longer available for this account. Choose tags to search again.";
                return;
            }
            SearchPanel = new(ConversationPanel.Search) { Match = search.Match, ResultTab = search.Tab, AppliedTags = tags };
            SearchPanel.Tags.Replace(tags);
            SearchPanel.RestorePages((search.MessagePage - 1) * CollaborationMessageWindow.Size,
                (search.ChatPage - 1) * CollaborationMessageWindow.Size);
            CloseTool();
        }
        var picker = SearchPanel;
        if (picker.AppliedTags.Count == 0) {
            return;
        }
        var number = search.Tab == ConversationResultTab.Messages ? search.MessagePage : search.ChatPage;
        var page = await pages.ReadAsync(actor, picker.AppliedTags, search.Match, search.Tab, (number - 1) * CollaborationMessageWindow.Size, token);
        await RequireActorAsync(actor, token);
        if (picker == SearchPanel && location.Search == search) {
            SetPage(picker, page, search);
        }
    }

    private async Task SearchAsync(Guid actor, ConversationPicker picker, int offset, CancellationToken token) {
        var tags = picker.Tags.Selected;
        var match = picker.Match;
        var tab = picker.ResultTab;
        var page = await pages.ReadAsync(actor, tags, match, tab, offset, token);
        await RequireActorAsync(actor, token);
        if (SearchPanel != picker || tab != picker.ResultTab || !picker.IsSearch(match, tags)) {
            return;
        }
        var previous = picker.IsSearch(picker.AppliedMatch, picker.AppliedTags) ? location.Search : null;
        var search = previous ?? new ConversationSearchLocation(pages.Protect(actor, tags), match, tab);
        var number = offset / CollaborationMessageWindow.Size + 1;
        search = tab == ConversationResultTab.Messages
            ? search with { Tab = tab, MessagePage = number }
            : search with { Tab = tab, ChatPage = number };
        location = location with { Search = search };
        publish(location, UrlHistoryMode.Push);
        picker.AppliedTags = tags;
        SetPage(picker, page, search);
    }

    private void SetPage(ConversationPicker picker, ConversationSearchPages.Page page, ConversationSearchLocation search) {
        picker.Results = page.Messages ?? new([], false);
        picker.ChatResults = page.Chats ?? new([], false);
        picker.ResultPosition = page.Position;
        picker.PositionCapacity = pages.Capacity;
        picker.AppliedMatch = search.Match;
        picker.AppliedTab = search.Tab;
        picker.RestorePages((search.MessagePage - 1) * CollaborationMessageWindow.Size,
            (search.ChatPage - 1) * CollaborationMessageWindow.Size);
        picker.Searched = true;
    }

    private async Task PopulateAsync(ConversationPicker picker, string query, CancellationToken token) {
        var actor = Actor?.UserId;
        switch (picker.Panel) {
            case ConversationPanel.Ask when Detail is { } detail && Composer is { } composer:
                picker.Round = ConversationRound.Review(detail, composer.SubmissionId, composer.Body ?? string.Empty);
                picker.RoundSource = detail;
                picker.FilesBefore = detail.HasOlder ? detail.Messages.FirstOrDefault()?.Sequence : null;
                break;
            case ConversationPanel.Agents or ConversationPanel.Members:
            case ConversationPanel.New when picker.Step == AgentWizardStep.Choose:
                var agents = directory is null ? [] : await directory.ListAsync(token);
                await RequireActorAsync(actor, token);
                picker.Agents = agents;
                break;
            case ConversationPanel.New when IsPersonal:
                break;
            case ConversationPanel.New or ConversationPanel.Invite:
                var people = await accounts.SearchAsync(query, token);
                await RequireActorAsync(actor, token);
                picker.People = people.Where(person => person.UserId != Actor?.UserId &&
                    (picker.Panel == ConversationPanel.New || Detail?.Members.All(member => member.Person.UserId != person.UserId) == true)).ToArray();
                break;
            case ConversationPanel.Link:
                var targets = await links.SearchAsync(query, token);
                await RequireActorAsync(actor, token);
                picker.Links = targets;
                break;
        }
        picker.AppliedQuery = query;
        picker.Searched = true;
    }

    public Task OpenLinkAsync(ConversationEntry entry) {
        if (entry.Reference is null || Detail is not { } detail ||
            !detail.Messages.Any(item => item.MessageId == entry.MessageId && item.Reference == entry.Reference)) {
            return Task.CompletedTask;
        }
        commandError = null;
        return QueryAsync(async token => {
            var source = await owner.OpenAsync(detail.Summary.ConversationId, CollaborationMessageWindow.Around(entry.MessageId), token);
            token.ThrowIfCancellationRequested();
            var allowed = source?.Summary.MembershipId == detail.Summary.MembershipId &&
                source.Messages.Any(item => item.MessageId == entry.MessageId && item.Reference == entry.Reference);
            var link = allowed ? await links.ResolveAsync(entry.Reference, token) : null;
            await RequireActorAsync(Actor?.UserId, token);
            if (link is null || !link.Route.StartsWith('/') || link.Route.StartsWith("//", StringComparison.Ordinal) || link.Route.Contains('\\')) {
                commandError = "This item is unavailable.";
                return;
            }
            navigate(link.Route);
        });
    }

    public Task EarlierFilesAsync(ConversationPicker picker) {
        if (rounds is null || Picker != picker || Loading || Saving || picker.FilesBefore is not { } before ||
            picker.Round is not { } round || round.Membership != Detail?.Summary.MembershipKey) {
            return Task.CompletedTask;
        }
        commandError = null;
        return QueryAsync(async token => {
            var page = await rounds.EarlierFilesAsync(round.Membership, before, token);
            token.ThrowIfCancellationRequested();
            if (Picker == picker && round.Membership == Detail?.Summary.MembershipKey) {
                picker.EarlierFiles.AddRange(page);
                picker.FilesBefore = page.Length == CollaborationMessageWindow.Size ? page[^1].Sequence : null;
            }
        });
    }

    public Task ReviewRoundAsync(ConversationPicker picker, int quoteLimit, Guid? toggleFile = null) {
        if (rounds is null || Picker != picker || Loading || Saving || picker.RoundSource is not { } source ||
            picker.Round is not { } round || round.Membership != Detail?.Summary.MembershipKey) {
            return Task.CompletedTask;
        }
        commandError = null;
        return QueryAsync(async token => {
            var files = picker.Evidence.ToList();
            if (toggleFile is { } messageId && files.RemoveAll(file => file.Asset.MessageId == messageId) == 0) {
                if (files.Count >= ConversationRound.MaximumFiles ||
                    !source.Messages.Any(entry => entry.MessageId == messageId && entry.Attachment is not null) &&
                    !picker.EarlierFiles.Any(file => file.MessageId == messageId)) {
                    throw new ConversationRejectedException("Check the chat files selected for this question.");
                }
                files.Add(await rounds.ReviewFileAsync(round.Membership, messageId, token));
            }
            token.ThrowIfCancellationRequested();
            if (Picker == picker && round.Membership == Detail?.Summary.MembershipKey) {
                picker.Round = ConversationRound.Review(source, round.SubmissionId, round.Question, quoteLimit,
                    files.Select(file => file.Asset).ToArray(), picker.EarlierFiles);
                picker.Evidence = files;
            }
        });
    }

    public Task ConfirmAgentsAsync(ConversationPicker picker) {
        if (rounds is null || Picker != picker || Detail is not { } detail || Composer is not { } composer || picker.Unconfirmed) {
            return Task.CompletedTask;
        }
        var agents = picker.SelectedAgents.ToArray();
        return SaveAsync(async token => {
            if (picker.Panel == ConversationPanel.Agents) {
                await rounds.SetAgentsAsync(detail.Summary.MembershipKey, agents, token);
            } else if (picker.Panel == ConversationPanel.Ask && picker.Round is { } request &&
                request.SubmissionId == composer.SubmissionId && request.Question == composer.Body?.Trim() && composer.Reference is null) {
                var submitted = composer.Body;
                commandError = await rounds.ExecuteAsync(request, agents, token);
                RetireDraft(detail.Summary.ConversationId, composer, submitted, null);
            } else {
                throw new ConversationRejectedException("The draft changed. Review the question again.");
            }
            if (Picker == picker) {
                CloseTool();
            }
        }, () => picker.Unconfirmed = true, picker.Panel == ConversationPanel.Ask ? detail.Summary.MembershipKey : null);
    }

    public Task StartAsync(ConversationPicker picker) {
        if (picker != Picker || picker.Panel != ConversationPanel.New) {
            return Task.CompletedTask;
        }
        var request = new StartConversation(picker.SubmissionId, picker.Kind, picker.Title?.Trim() ?? string.Empty,
            picker.Recipients.Select(person => person.UserId).ToArray(), picker.SelectedAgents.ToArray());
        return SaveAsync(async token => {
            var id = await owner.StartAsync(request, token);
            if (!disposed && Picker == picker) {
                SearchPanel = null;
                ResetSelection();
                location = location with { ConversationId = id, MessageId = null, Search = null, Archived = false, ListPage = 1 };
                publish(location, UrlHistoryMode.Push);
            }
        }, () => picker.Unconfirmed = true);
    }

    public Task ChangeAsync(ConversationSummary summary, ConversationMembershipChange change, Guid? userId = null, Guid? targetMembershipId = null) {
        if (!Selected(summary)) {
            return Task.CompletedTask;
        }
        return SaveAsync(async token => {
            await owner.ChangeMembershipAsync(summary.MembershipKey, change, userId, targetMembershipId, token);
            pages.Clear();
            if (change == ConversationMembershipChange.Leave) {
                drafts.Remove(summary.ConversationId);
                positions.Remove(summary.ConversationId);
                if (Selected(summary)) {
                    Composer = null;
                    ResetSelection();
                    location = location with { ConversationId = null, MessageId = null };
                    publish(location, UrlHistoryMode.Replace);
                }
            } else if (Selected(summary)) {
                CloseTool();
            }
        });
    }

    public Task MarkReadAsync(ConversationDetail detail) =>
        Detail == detail && !detail.HasNewer && detail.Messages.Count > 0
            ? SaveAsync(token => owner.MarkReadAsync(detail.Summary.MembershipKey, detail.Messages[^1].MessageId, token))
            : Task.CompletedTask;

    public Task ArchiveAsync(ConversationSummary summary) => Selected(summary)
        ? SaveAsync(token => owner.ArchiveAsync(summary.MembershipKey, !summary.Archived, token)) : Task.CompletedTask;

    private bool Selected(ConversationSummary summary) => !disposed &&
        (Detail?.Summary.MembershipKey == summary.MembershipKey || Invitation?.MembershipKey == summary.MembershipKey);

    public Task SendAsync(ConversationComposer composer) {
        if (Detail is not { } detail || Composer != composer || Picker.Panel == ConversationPanel.Link || string.IsNullOrWhiteSpace(composer.Body)) {
            return Task.CompletedTask;
        }
        var request = new SendConversationMessage(detail.Summary.ConversationId, composer.SubmissionId, composer.Body, composer.Reference, composer.MembershipId);
        return SaveAsync(async token => {
            await owner.SendAsync(request, token);
            RetireDraft(request.ConversationId, composer, request.Body, request.Reference);
        }, () => composer.Unconfirmed = true, detail.Summary.MembershipKey);
    }

    private void RetireDraft(Guid conversationId, ConversationComposer submitted, string? body, ConversationReference? reference) {
        var next = new ConversationComposer(submitted.MembershipId) {
            Body = submitted.Body == body ? null : submitted.Body,
            Reference = submitted.Reference == reference ? null : submitted.Reference
        };
        if (Composer == submitted) {
            Composer = next;
        } else if (drafts.GetValueOrDefault(conversationId) == submitted) {
            if (next.IsDirty) {
                drafts[conversationId] = next;
            } else {
                drafts.Remove(conversationId);
            }
        }
    }

    public void Discard(ConversationComposer composer) {
        if (!Saving && Composer == composer) {
            Composer = new(composer.MembershipId);
            commandError = null;
            changed();
        }
    }

    public Task TagAsync(ConversationPicker picker) {
        if (Detail is not { } detail || Picker != picker || picker.Entry is not { } entry) {
            return Task.CompletedTask;
        }
        if (!picker.Tags.CanSubmit || !picker.Tags.Commit()) {
            return Task.CompletedTask;
        }
        var tags = picker.Tags.Selected;
        var count = picker.TagCount;
        return SaveAsync(async token => {
            await owner.TagManyAsync(detail.Summary.ConversationId, entry.MessageId, tags, count, token);
            pages.Clear();
            if (Picker == picker) {
                ResetSelection();
                location = location with { ConversationId = detail.Summary.ConversationId, MessageId = entry.MessageId };
                publish(location, UrlHistoryMode.Replace);
            }
        });
    }

    private async Task SaveAsync(Func<CancellationToken, Task> save, Action? uncertain = null,
        ConversationMembershipKey? sentFrom = null) {
        if (disposed || Saving) {
            return;
        }
        pending?.Cancel();
        Saving = true;
        commandError = null;
        var actor = Actor?.UserId;
        changed();
        try {
            await RequireActorAsync(actor, lifetime.Token);
            await save(lifetime.Token);
        } catch (UnauthorizedAccessException) {
            ClearPrivateState();
            readError = "Sign in to use private conversations.";
            return;
        } catch (ConversationRejectedException error) {
            commandError = error.Message;
            return;
        } catch (Exception error) {
            if (!disposed) {
                uncertain?.Invoke();
                commandError = "The save could not be confirmed. Check the conversation before trying again.";
                logger.LogWarning(error, "Private conversation command could not be confirmed.");
            }
            return;
        } finally {
            Saving = false;
            if (!disposed) {
                changed();
            }
        }
        if (!disposed) {
            if (sentFrom is { } sent && Detail is { } active && active.Summary.MembershipKey == sent &&
                (active.HasNewer || Anchor.HasValue || Position is not null)) {
                await ReadAsync(CollaborationMessageWindow.Latest);
            } else {
                await ReadAsync();
            }
            await RefreshBadgeAsync();
        }
    }

    private async Task RefreshBadgeAsync() {
        try {
            await refreshBadge();
        } catch (Exception error) {
            logger.LogWarning(error, "Could not refresh the private conversation badge.");
        }
    }

    private void ClearSearch() {
        pages.Clear();
        SearchPanel = null;
    }

    private void ClearPrivateState() {
        ClearSearch();
        ResetSelection();
        Actor = null;
        drafts.Clear();
        positions.Clear();
        Items = [];
        commandError = null;
    }

    public void Dispose() {
        disposed = true;
        lifetime.Cancel();
        lifetime.Dispose();
        ClearPrivateState();
    }
}
