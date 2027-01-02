using CanDoItAll.AgentFramework.Llm.SimpleChats.Components;
using CanDoItAll.Collaboration.UI;
using CanDoItAll.Modules.Collaboration;
using CanDoItAll.Modules.Collaboration.Pages;
using CanDoItAll.Web.Collaboration;
using Microsoft.AspNetCore.Components;

namespace CanDoItAll.Web.Components.Collaboration;

public partial class PrivateConversationSummaryTools {
    [Parameter, EditorRequired] public PrivateConversationsPage.ToolContext Context { get; set; } = default!;
    [Parameter, EditorRequired] public EventCallback<string> PrepareTask { get; set; }
    [Parameter] public EventCallback<ConversationFollowUp> PrepareFollowUp { get; set; }
    [Inject] private ConversationWorkflowRunner Workflows { get; set; } = default!;
    [Inject] private ConversationProjectFiles Files { get; set; } = default!;

    private ConversationReviewRange? workflowRange;
    private ConversationWorkflowChoice[] workflows = [];
    private Guid workflowVersion;
    private readonly List<ConversationEvidence> evidence = [];
    private string workflowInput = string.Empty;
    private ConversationWorkflowPlan? plan;
    private ConversationFollowUp[] followUps = [];
    private bool HasWorkflowInput => workflowRange is { } range &&
        (range.Transcript.Length > 0 || evidence.Count > 0) && workflowInput.Length <= ConversationWorkflowPlan.InputLimit;

    private readonly CancellationTokenSource lifetime = new();
    private bool busy;
    private bool open;
    private bool publishing;
    private bool submitted;
    private Guid first;
    private Guid last;
    private long? earlier;
    private int index;
    private bool combined;
    private ConversationReviewSource? whole;
    private ConversationReviewSource[] sections = [];
    private readonly List<string> completed = [];
    [Inject] private Microsoft.Extensions.Options.IOptions<ConversationDefaults> Defaults { get; set; } = default!;
    [Inject] private IConversationAgentRuntime Agents { get; set; } = default!;
    [Inject] private ConversationAgentActions Actions { get; set; } = default!;
    private Guid agentId;
    private IReadOnlyList<ConversationAgent> agents = [];
    private ConversationSuggestion? agentAnswer;
    private Guid definition;
    private int RecentCount => Math.Min(Defaults.Value.SummaryMessages, Context.Detail.Messages.Count);
    private string Stage => saved is not null ? "Saved" : destinations is not null ? "3 · Publish" :
        source is null ? "1 · Select messages" : "2 · Review draft";
    private ConversationTagDraft tags = new();
    private string[] candidates = [];
    private string Prompt => ConversationSummaryService.Prompt(kind, source!, candidates);
    private bool CanAskAgent => source is not null && source.Messages.Length <= ConversationRound.MaximumMessages &&
        Prompt.Length <= ConversationRound.MaximumCharacters;
    private bool Generated => proposal is not null || agentAnswer is not null;
    private string? rangeLabel;

    private void Recent(int count) {
        var messages = Context.Detail.Messages;
        if (messages.Count == 0) {
            return;
        }
        earlier = null;
        first = messages[^Math.Min(messages.Count, count)].MessageId;
        last = messages[^1].MessageId;
    }

    private void ModelChanged() => agentId = Guid.Empty;
    private void AgentChanged() => definition = Guid.Empty;
    private Guid project;
    private Guid publication;
    private Guid parent;
    private bool ready;
    private ConversationBlockParent[] parents = [];
    private Guid request;
    private ConversationReviewKind kind;
    private ConversationReviewSource? source;
    private ConversationProposal? proposal;
    private ConversationLink? saved;
    private ConversationLink[]? destinations;
    private LlmChatDefinitionListItem[] choices = [];
    private string text = "";
    private string search = "";
    private string title = "";
    private string? status;

    private int Limit => kind switch {
        ConversationReviewKind.TaskTitle => 200,
        _ => ConversationLimits.Body
    };
    private bool Valid => kind == ConversationReviewKind.Tags ? tags.CanSubmit : !string.IsNullOrWhiteSpace(text) && text.Length <= Limit;

    private string UsageLabel() => proposal?.Usage switch {
        { Unpriced: 0 } usage => $"{usage.Tokens} tokens · USD {usage.KnownUsd:G}",
        { } usage => $"{usage.Tokens} tokens · price unavailable",
        _ => "Check usage in Simple Chats"
    };

    [Parameter] public bool Visible { get; set; } = true;
    [Parameter] public bool Disabled { get; set; }
    [Parameter] public EventCallback<bool> ExpandedChanged { get; set; }

    private async Task ToggleAsync() {
        if (open && !Visible) {
            await ExpandedChanged.InvokeAsync(true);
            return;
        }
        if (open && (source is not null || saved is not null)) {
            await ExpandedChanged.InvokeAsync(false);
            return;
        }
        open = !open;
        Reset();
        await ExpandedChanged.InvokeAsync(open);
    }

    private void Reset() {
        workflowRange = null;
        workflowInput = string.Empty;
        workflowVersion = Guid.Empty;
        workflows = [];
        evidence.Clear();
        plan = null;
        followUps = [];
        status = null;
        Recent(RecentCount);
        agents = [];
        agentAnswer = null;
        agentId = Guid.Empty;
        rangeLabel = null;
        request = Guid.NewGuid();
        publication = Guid.NewGuid();
        definition = project = Guid.Empty;
        submitted = publishing = false;
        ready = false;
        earlier = null;
        sections = [];
        whole = null;
        index = 0;
        combined = false;
        completed.Clear();
        parent = Guid.Empty;
        parents = [];
        choices = [];
        saved = null;
        destinations = null;
        source = null;
        proposal = null;
        tags = new();
        candidates = [];
        text = title = search = "";
    }

    private async Task RunAsync(Func<Task> action) {
        if (busy || lifetime.IsCancellationRequested) {
            return;
        }
        busy = true;
        status = null;
        try {
            await action();
        } catch (OperationCanceledException) when (lifetime.IsCancellationRequested) {
        } catch (UnauthorizedAccessException) {
            Reset();
            status = "Access changed. Review the source and destination again.";
        } catch (ConversationRejectedException error) {
            status = error.Message;
        } catch (Exception error) {
            Logger.LogWarning("Conversation review {ReviewKind} failed ({ErrorType}).", kind, error.GetType().Name);
            status = "Outcome unconfirmed. Check workflow history, Simple Chats or the project before starting a new request.";
        } finally {
            busy = false;
        }
    }

    private Task CaptureAsync() => CaptureAsync(false);

    private async Task CaptureAsync(bool workflow) {
        var detail = Context.Detail;
        var start = earlier ?? detail.Messages.SingleOrDefault(row => row.MessageId == first)?.Sequence;
        var end = detail.Messages.SingleOrDefault(row => row.MessageId == last)?.Sequence;
        if (start is null || end is null || start > end) {
            throw new ConversationRejectedException("Choose an available start and end in chronological order.");
        }
        rangeLabel = $"#{start}–#{end} · {end - start + 1} messages";
        if (kind == ConversationReviewKind.Summary) {
            var range = await Reviews.SelectAsync(detail.Summary.MembershipKey, start.Value, end.Value, lifetime.Token);
            if (workflow) {
                workflows = await Workflows.ChoicesAsync(range.Whole, lifetime.Token);
                if (workflows.Length == 0) {
                    throw new ConversationRejectedException("No runnable text workflow. Check active versions and your workflow read and execute permissions.");
                }
                workflowVersion = workflows.Length == 1 ? workflows[0].VersionId : Guid.Empty;
                workflowRange = range;
                workflowInput = ConversationWorkflowPlan.Preview(range, evidence);
                source = range.Whole;
                return;
            }
            sections = range.Parts;
            whole = range.Whole;
            source = sections[0];
        } else {
            source = ConversationReviewSource.Capture(detail, first, last);
            if (kind == ConversationReviewKind.Tags) {
                candidates = await Reviews.CandidatesAsync(source, lifetime.Token);
            }
        }
        await LoadChoicesAsync();
    }

    private Task ToggleFileAsync(Guid id) => RunAsync(async () => {
        if (submitted || workflowRange is not { } range || !range.Files.Any(file => file.MessageId == id)) {
            return;
        }
        var next = evidence.Where(file => file.Asset.MessageId != id).ToList();
        if (next.Count == evidence.Count) {
            if (evidence.Count >= ConversationRound.MaximumFiles) {
                throw new ConversationRejectedException("Select up to five files.");
            }
            var file = await Files.ReviewAsync(Context.Detail.Summary.MembershipKey, id, lifetime.Token);
            if (string.IsNullOrWhiteSpace(file.Text)) {
                throw new ConversationRejectedException("Text workflows need a text or workbook extract. For images, use Ask AI and review its answer first.");
            }
            next.Add(file);
        }
        workflowInput = ConversationWorkflowPlan.Preview(range, next);
        evidence.Clear();
        evidence.AddRange(next);
    });

    private async Task RunWorkflowAsync() {
        if (submitted || !HasWorkflowInput || workflowRange is not { } range ||
            workflows.SingleOrDefault(item => item.VersionId == workflowVersion) is not { } workflow) {
            return;
        }
        var token = lifetime.Token;
        await Reviews.RequireSourceAsync(range.Whole, token);
        if (evidence.Count > 0) {
            await Files.RevalidateAsync(Context.Detail.Summary.MembershipKey, evidence.Select(file => file.Asset).ToArray(), token);
        }
        submitted = true;
        var response = await Workflows.RunAsync(workflow, range.Whole, workflowInput, request, token);
        token.ThrowIfCancellationRequested();
        plan = ConversationWorkflowPlan.Parse(response);
        text = plan.Summary;
    }

    private async Task AdvanceAsync() {
        if (!Valid || combined || sections.Length < 2) {
            return;
        }
        completed.Add(text);
        if (index + 1 == sections.Length) {
            combined = true;
            source = whole;
            text = string.Join("\n\n", completed);
            if (!Valid) {
                status = $"Shorten the draft to {Limit} characters.";
            }
            return;
        }
        index++;
        agentAnswer = null;
        agentId = Guid.Empty;
        source = sections[index];
        request = Guid.NewGuid();
        submitted = false;
        proposal = null;
        text = "";
        await LoadChoicesAsync();
    }

    private async Task LoadChoicesAsync() {
        if (submitted) {
            return;
        }
        choices = await Reviews.ChoicesAsync(source!, search, lifetime.Token);
        agents = kind == ConversationReviewKind.Summary && CanAskAgent ? await Agents.AvailableAsync(lifetime.Token) : [];
        var preferred = kind == ConversationReviewKind.Tags ? Defaults.Value.TagDefinitionId : Defaults.Value.SummaryDefinitionId;
        definition = choices.Any(item => item.DefinitionId == definition) ? definition :
            choices.SingleOrDefault(item => item.DefinitionId == preferred)?.DefinitionId ?? Guid.Empty;
        if (preferred.HasValue && definition == Guid.Empty && search.Length == 0) {
            status = "The configured Simple Chat is unavailable. Choose another source or edit the draft yourself.";
        } else if (choices.Length == 0 && agents.Count == 0) {
            status = "No matching Simple Chat or agent is available for this selection. You can still write a draft.";
        } else if (!preferred.HasValue && choices.Length == 1 && agentId == Guid.Empty) {
            definition = choices[0].DefinitionId;
        }
    }

    private async Task GenerateAsync() {
        if (text.Length > 0 || Generated || source is null) {
            return;
        }
        submitted = true;
        if (agentId != Guid.Empty) {
            if (!CanAskAgent || !agents.Any(agent => agent.Id == agentId) ||
                Context.Detail.Summary.MembershipId != source.MembershipId) {
                throw new ConversationRejectedException("Check your agent and selection.");
            }
            await Reviews.RequireSourceAsync(source, lifetime.Token);
            var response = await Actions.RequestAsync(Context.Detail.Summary, source.Messages, Prompt, agentId,
                request, request, lifetime.Token);
            await Reviews.RequireSourceAsync(source, lifetime.Token);
            agentAnswer = response;
            text = response.Text;
        } else {
            var choice = choices.Single(row => row.DefinitionId == definition);
            proposal = await Reviews.GenerateAsync(request, source, kind, choice, lifetime.Token, candidates);
            if (kind == ConversationReviewKind.Tags) {
                tags.Add(proposal.Tags);
                return;
            }
            text = proposal.Text;
        }
        if (!Valid) {
            status = $"Shorten the draft to {Limit} characters.";
        }
    }

    private async Task TagAsync() {
        if (!tags.Commit() || !tags.CanSubmit) {
            return;
        }
        await Reviews.TagAsync(source!, tags.Selected, lifetime.Token);
        await Context.Refresh.InvokeAsync();
        status = "Tags saved on the selected messages.";
    }

    private async Task ProjectsAsync() {
        if (title.Length == 0) {
            var proposed = $"{Context.Detail.Summary.Title} · Summary";
            title = proposed[..Math.Min(proposed.Length, 200)];
        }
        ready = false;
        project = Guid.Empty;
        parents = [];
        if (Context.SummaryDestination is { } destination) {
            var selected = await Links.ResolveAsync(new(ConversationTargetKind.Project, destination.ProjectId,
                LifetimeId: destination.LifetimeId), lifetime.Token) ?? throw new UnauthorizedAccessException();
            destinations = [selected];
            project = destination.ProjectId;
            await ReadParentsAsync();
            return;
        }
        destinations = [];
        parent = Guid.Empty;
    }

    private Task SelectProjectAsync(ConversationLink selected) => RunAsync(async () => {
        destinations = [selected];
        project = selected.Reference.Id;
        await ReadParentsAsync();
    });

    private async Task ReadParentsAsync() {
        ready = false;
        parents = [];
        parent = Guid.Empty;
        if (project == Guid.Empty) {
            return;
        }
        var selected = destinations!.Single(row => row.Reference.Id == project);
        parents = await Reviews.ParentsAsync(selected.Reference, lifetime.Token);
        if (Context.SummaryDestination?.ParentId is { } requested) {
            if (!parents.Any(node => node.Id == requested)) {
                throw new ConversationRejectedException("The selected parent is no longer available.");
            }
            parent = requested;
        }
        ready = true;
    }

    private async Task SaveAsync() {
        if (saved is not null || !Valid || !ready) {
            return;
        }
        publishing = true;
        var selected = destinations!.Single(row => row.Reference.Id == project);
        var container = parent == Guid.Empty ? null : parents.Single(row => row.Id == parent);
        if (Context.SummaryDestination is { } pinned && (pinned.ProjectId != project ||
            pinned.LifetimeId != selected.Reference.LifetimeId || pinned.ParentId != container?.Id)) {
            throw new UnauthorizedAccessException();
        }
        saved = await Reviews.PublishAsync(publication, source!, selected.Reference, container, title.Trim(), text, lifetime.Token);
        if (plan is not null) {
            followUps = plan.Tasks.Select(task => new ConversationFollowUp(task, selected, saved, source!, evidence.ToArray())).ToArray();
        }
    }

    public void Dispose() {
        lifetime.Cancel();
        lifetime.Dispose();
    }
}
