using CanDoItAll.Modules.Collaboration;
using CanDoItAll.Modules.Collaboration.Pages;
using CanDoItAll.Web.Collaboration;
using Microsoft.AspNetCore.Components;

namespace CanDoItAll.Web.Components.Collaboration;

public partial class PrivateConversationTools {
    [Parameter, EditorRequired] public PrivateConversationsPage.ToolContext Context { get; set; } = default!;
    [CascadingParameter] private SharedShellSession? Shell { get; set; }

    private void SelectTaskProject(ConversationLink selected) {
        if (TaskProject?.Reference != selected.Reference) {
            projects = [selected];
            projectId = selected.Reference.Id;
            ProjectChanged();
        }
    }

    private enum Tool { None, Project, Agents, Voice, Links, Review, Advice }

    private bool CanRecommend => Context.Detail.Summary.Kind == ConversationKind.Direct && Shell?.Account.UserId is { } actor &&
        Context.Detail.Messages.Any(entry => entry.Author.UserId != actor && entry.Reference?.Kind == ConversationTargetKind.ProcessRun);

    private string PanelTitle => panel switch {
        Tool.Project => "Create a project task",
        Tool.Agents => "Review with agents",
        Tool.Links => "My shared transcripts",
        _ => "Conversation update"
    };

    private string Expanded(Tool tool) => panel == tool ? "true" : "false";

    private void ChangePanel(Tool next) {
        if (panel != next) {
            ResetPanel();
            panel = next;
        }
    }

    private Task ToggleAsync(Tool tool, Func<Task> show) {
        if (panel == tool) {
            Close();
            return Task.CompletedTask;
        }
        ChangePanel(tool);
        return RunAsync(show);
    }

    private sealed class Response(ConversationAgent agent) {
        public ConversationAgent Agent { get; } = agent;
        public Guid Operation { get; init; } = Guid.NewGuid();
        public ConversationAgentVote? Vote { get; set; }
        public bool Retryable { get; set; }
        public ConversationSuggestion? Reply { get; set; }
        public AgentTags? Tags { get; set; }
        public AgentTags? CombinedTags { get; set; }
        public string Status { get; set; } = "Queued";
    }

    private readonly CancellationTokenSource lifetime = new();
    private Tool panel;
    private bool busy;
    private string? status;
    private IReadOnlyList<ConversationAgent> choices = [];
    private readonly List<ConversationAgent> selected = [];
    private IReadOnlyList<ConversationSessionChoice> sessions = [];
    private IReadOnlyList<ConversationExcerpt> answers = [];
    private IReadOnlyList<Response> results = [];
    private Guid sessionId;
    private Guid agentId;
    private ConversationPurpose purpose;
    private string question = string.Empty;
    private int count;
    private Guid agentThrough;
    private ConversationDetail? agentPage;
    private readonly List<ConversationEvidence> agentEvidence = [];
    private ConversationReview? review;
    private bool AgentPageChanged => SourcesChanged(agentPage);
    private bool CanAsk => !busy && review is not null && !AgentPageChanged && selected.Count is >= 1 and <= 3 &&
        (purpose == ConversationPurpose.Question ? !string.IsNullOrWhiteSpace(question) : review.Text.Length > 0 || agentEvidence.Count > 0);

    private async Task RunAsync(Func<Task> operation) {
        if (busy || lifetime.IsCancellationRequested) {
            return;
        }
        busy = true;
        status = null;
        try {
            await operation();
        } catch (OperationCanceledException) when (lifetime.IsCancellationRequested) {
        } catch (UnauthorizedAccessException) {
            Close();
            status = "Access changed. Reopen the conversation and check your permissions.";
        } catch (ConversationRejectedException error) {
            status = error.Message;
        } catch (Exception error) {
            Logger.LogWarning("Conversation tool {Tool} failed ({Failure}).", panel, error.GetType().Name);
            status = "The request could not be confirmed. Check the destination before trying again.";
        } finally {
            busy = false;
        }
    }

    private async Task ShowAgentsAsync() {
        choices = await Agents.AvailableAsync(lifetime.Token);
        participants = (await Actions.Ledger.ParticipantsAsync(Context.Detail.Summary.MembershipId, lifetime.Token)).ToHashSet();
        agentId = choices.FirstOrDefault()?.Id ?? Guid.Empty;
        RefreshAgentSource();
        ObserveTopic();
    }

    private void RefreshAgentSource() {
        var page = Context.Detail;
        if (agentPage is not null && agentPage.Summary.MembershipKey != page.Summary.MembershipKey) {
            Close();
            status = "Conversation access changed. Reopen agent tools.";
            return;
        }
        var removed = agentEvidence.RemoveAll(item => !page.Messages.Any(entry =>
            entry.MessageId == item.Asset.MessageId && entry.Reference == item.Asset.Reference &&
            (entry.Attachment?.Name == item.Asset.Name || item.Asset.Reference is not null)));
        agentPage = page;
        agentThrough = page.Messages.LastOrDefault()?.MessageId ?? Guid.Empty;
        Capture();
        if (removed > 0 && review is not null) {
            status = "Some selected files are outside this page. Review the file selection before sending.";
        }
    }

    private Task ToggleAgentFileAsync(Guid messageId) => ToggleEvidenceAsync(messageId, agentPage, review, agentEvidence);

    private void Capture() {
        review = null;
        if (agentPage is null) {
            return;
        }
        try {
            count = Math.Min(count, MessageLimit(agentPage, agentThrough));
            review = ConversationReview.ForTask(agentPage, count, count == 0 ? null : agentThrough);
            status = null;
        } catch (ConversationRejectedException error) {
            status = error.Message;
        }
    }

    private void ClearHistory() {
        ResetShare();
        sessions = [];
        answers = [];
        sessionId = Guid.Empty;
    }

    private async Task LoadHistoryAsync() {
        ClearHistory();
        sessions = await Agents.HistoryAsync(agentId, lifetime.Token);
        if (sessions.Count == 0) {
            status = "No accessible conversations with this agent.";
        }
    }

    private Task LoadAnswersAsync() => ReadAnswersAsync(null);

    private Task ReadAnswersAsync(int? before) => RunAsync(async () => {
        ResetShare();
        answers = [];
        if (sessionId != Guid.Empty) {
            answers = await Agents.AnswersAsync(agentId, sessionId, lifetime.Token, before);
            olderAnswers = before.HasValue;
        }
    });

    private async Task CopyExcerptAsync(ConversationExcerpt answer) {
        var draft = Context.AppendDraft;
        var text = await Actions.ReviewExcerptAsync(Context.Detail.Summary, answer, lifetime.Token);
        await draft.InvokeAsync(text);
        status = "Answer copied to the draft. Review it before sharing.";
    }

    private async Task CopyReplyAsync(ConversationAgent agent, ConversationSuggestion reply) {
        var draft = Context.AppendDraft;
        await Actions.RequireAgentAsync(Context.Detail.Summary, agent.Id, lifetime.Token);
        await draft.InvokeAsync($"{agent.Name} — {reply.Text}");
    }

    private async Task AskAsync() {
        if (review is not { } source || selected.Count is < 1 or > 3) {
            return;
        }
        if (AgentPageChanged) {
            throw new ConversationRejectedException("The conversation changed. Review the messages and files again.");
        }
        var batch = Guid.NewGuid();
        var page = Context.Detail;
        var kind = purpose;
        var instruction = question;
        var evidence = agentEvidence.Select(item => item.Asset).ToArray();
        var responses = selected.Select(agent => new Response(agent)).ToArray();
        results = results.Where(item => item.Reply is not null).TakeLast(7).Concat(responses).ToArray();
        selected.Clear();
        var token = lifetime.Token;
        foreach (var result in responses) {
            token.ThrowIfCancellationRequested();
            result.Status = "Working";
            StateHasChanged();
            try {
                var reply = await Actions.AskAsync(source, kind, instruction, result.Agent.Id, result.Operation, token, batch, evidence);
                result.Reply = reply;
                result.Status = Cost(reply);
            } catch (ConversationRejectedException error) {
                result.Status = error.Message;
                result.Retryable = true;
            } catch (UnauthorizedAccessException) {
                result.Status = "Agent or conversation access changed.";
            } catch (Exception error) when (!token.IsCancellationRequested) {
                Logger.LogWarning("Agent request could not be confirmed for {AgentId} ({Failure}).", result.Agent.Id, error.GetType().Name);
                result.Status = "Outcome unconfirmed. Check usage before starting a new request.";
            }
        }
        if (kind == ConversationPurpose.Tags) {
            PrepareTags(page, source, evidence, responses);
        }
    }

    private void Close() {
        question = string.Empty;
        ResetPanel();
    }

    private void ResetPanel() {
        EndTaskSource();
        taskAgents = [];
        StopTopics();
        grants = null;
        panel = Tool.None;
        ClearHistory();
        choices = [];
        results = [];
        selected.Clear();
        count = 0;
        agentPage = null;
        agentEvidence.Clear();
        review = null;
        status = null;
    }

    public void Dispose() {
        if (Shell is not null) {
            Shell.Reviewing -= RecheckAgentAccessAsync;
        }
        StopTopics();
        lifetime.Cancel();
        lifetime.Dispose();
    }
}
