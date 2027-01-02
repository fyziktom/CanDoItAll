using CanDoItAll.Collaboration.UI;
using CanDoItAll.Modules.Collaboration;
using CanDoItAll.Modules.Collaboration.Pages;
using CanDoItAll.Web.Collaboration;

namespace CanDoItAll.Web.Components.Collaboration;

public partial class PrivateConversationTools {
    private sealed record Proposal(AgentTopicMatch Match, AgentActivityReceipt Activity);

    private sealed class AgentTags(PrivateConversationsPage.TagReview request, Guid[] agents) {
        public PrivateConversationsPage.TagReview Request { get; } = request;
        public Guid[] Agents { get; } = agents;
        public ConversationTagDraft Draft { get; } = new();
    }

    private static void PrepareTags(ConversationDetail page, ConversationReview source, ConversationTaskAsset[] evidence, Response[] responses) {
        var messages = page.Messages.Where(item => evidence.Any(file => file.MessageId == item.MessageId) ||
            source.MessageIds.Contains(item.MessageId) && item.Attachment is null && !string.IsNullOrWhiteSpace(item.Body)).ToArray();
        if (messages.Length == 0) {
            return;
        }
        var ids = messages.Select(item => item.MessageId).ToArray();
        var membership = page.Summary.MembershipKey;
        foreach (var result in responses) {
            if (result.Reply is not { } reply) {
                continue;
            }
            try {
                var labels = ConversationTagSuggestions.ParseAgent(reply.Text);
                result.Tags = new(new(membership, messages[0].Sequence, ids, labels), [result.Agent.Id]);
                result.Tags.Draft.Replace(labels);
            } catch (ConversationRejectedException error) {
                result.Status += $" · {error.Message}";
            }
        }
        var accepted = responses.Where(item => item.Tags is not null).ToArray();
        if (accepted.Length < 2) {
            return;
        }
        var merged = accepted.SelectMany(item => item.Tags!.Request.Tags).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (merged.Length <= ConversationLimits.TagBatch) {
            accepted[^1].CombinedTags = new(new(membership, messages[0].Sequence, ids, merged), accepted.Select(item => item.Agent.Id).ToArray());
        } else {
            accepted[^1].Status += $" · More than {ConversationLimits.TagBatch} unique tags. Review each agent separately.";
        }
    }

    private async Task ReviewAgentTagsAsync(AgentTags tags, bool copyToDraft = false) {
        var context = Context;
        if (panel != Tool.Agents || tags.Request.Membership != context.Detail.Summary.MembershipKey ||
            !results.Any(result => result.Tags == tags || result.CombinedTags == tags)) {
            throw new ConversationRejectedException("Return to the original conversation to review these tags.");
        }
        var token = lifetime.Token;
        foreach (var id in tags.Agents) {
            await Actions.RequireAgentAsync(context.Detail.Summary, id, token);
        }
        token.ThrowIfCancellationRequested();
        if (copyToDraft) {
            if (tags.Draft.CanSubmit && tags.Draft.Commit()) {
                await context.AppendDraft.InvokeAsync(string.Join(", ", tags.Draft.Selected));
                status = "Tags copied to the draft. Review before sharing.";
            }
            return;
        }
        await context.ReviewTags.InvokeAsync(tags.Request);
    }

    private IReadOnlyList<ConversationExcerpt> shareable = [];
    private AgentShareRecipient[] recipients = [];
    private AgentShareNotice[]? grants;
    private int grantsOffset;
    private bool olderAnswers;
    private Guid recipient;
    private Guid approval;
    private int shareCount;
    private HashSet<Guid> participants = [];
    private ConversationAgentTopics topics = new();
    private CancellationTokenSource? checking;
    private readonly List<Proposal> proposals = [];
    private string? assessment;
    private readonly HashSet<Guid> dismissed = [];

    protected override void OnInitialized() {
        if (Shell is not null) {
            Shell.Reviewing += RecheckAgentAccessAsync;
        }
    }

    private async Task RecheckAgentAccessAsync(CancellationToken cancellation) {
        if (panel != Tool.Agents || busy || lifetime.IsCancellationRequested) {
            return;
        }
        using var current = CancellationTokenSource.CreateLinkedTokenSource(cancellation, lifetime.Token);
        var observed = choices;
        var previous = answers;
        var originalSessions = sessions;
        var selectedAgent = agentId;
        var changed = false;
        try {
            var available = await Agents.AvailableAsync(current.Token);
            changed = !observed.SequenceEqual(available) ||
                originalSessions.Count > 0 && !originalSessions.SequenceEqual(await Agents.HistoryAsync(selectedAgent, current.Token)) ||
                previous.Count > 0 && !previous.SequenceEqual(await Agents.AnswersAsync(selectedAgent, previous[0].SessionId,
                    current.Token, previous[0].Index + 1));
        } catch (OperationCanceledException) when (current.IsCancellationRequested) {
            return;
        } catch (Exception error) {
            Logger.LogWarning("Cannot revalidate current agent tools ({Failure}).", error.GetType().Name);
            changed = true;
        }
        if (changed && !current.IsCancellationRequested && !busy && panel == Tool.Agents &&
            observed == choices && selectedAgent == agentId && previous == answers && originalSessions == sessions) {
            Close();
            status = "Agent access or history changed. Reopen agent tools to see the current selection.";
            StateHasChanged();
        }
    }

    private static string Cost(ConversationSuggestion reply) => reply.CostUsd is { } cost
        ? $"{reply.Tokens} tokens · USD {cost:G}" : $"{reply.Tokens} tokens · cost unavailable";

    private void ResetShare() {
        shareable = [];
        recipients = [];
        recipient = Guid.Empty;
        approval = Guid.Empty;
        shareCount = 1;
    }

    private async Task PrepareShareAsync(ConversationExcerpt selectedTurn) {
        ResetShare();
        recipients = await Actions.Ledger.RecipientsAsync(Context.Detail.Summary.MembershipId, lifetime.Token);
        if (recipients.Length == 0) {
            status = "There are no other active participants.";
            return;
        }
        shareable = answers.Where(row => row.Index <= selectedTurn.Index).ToArray();
        approval = Guid.NewGuid();
    }

    private async Task ApproveShareAsync() {
        if (recipient == Guid.Empty || approval == Guid.Empty || shareCount < 1 || shareCount > shareable.Count) {
            return;
        }
        var turns = shareable.Take(shareCount).Reverse().ToArray();
        var id = approval;
        var reader = recipient;
        ResetShare();
        await Actions.ShareAsync(Context.Detail.Summary, reader, id, turns, lifetime.Token);
        status = "Read-only link posted. You can revoke access under Shared links.";
        await Context.Refresh.InvokeAsync();
    }

    private async Task ReadGrantsAsync(int offset) {
        grants = null;
        grantsOffset = offset;
        grants = await Actions.Ledger.GrantsAsync(Context.Detail.Summary.MembershipId, lifetime.Token, offset);
        if (grants.Length == 0) {
            status = "No more active links.";
        }
    }

    private async Task RevokeAsync(Guid id) {
        await Actions.Ledger.RevokeAsync(Context.Detail.Summary.MembershipId, id, lifetime.Token);
        await ReadGrantsAsync(0);
        status = "Link revoked.";
    }

    private async Task PostLinkAsync(Guid id) {
        await Actions.NotifyAsync(Context.Detail.Summary, id, lifetime.Token);
        await ReadGrantsAsync(grantsOffset);
        await Context.Refresh.InvokeAsync();
    }

    private async Task RecoverAsync() {
        var recent = await Actions.Ledger.RecentAsync(Context.Detail.Summary.MembershipId, lifetime.Token);
        var available = (await Agents.AvailableAsync(lifetime.Token)).ToDictionary(agent => agent.Id);
        results = recent.Where(row => available.ContainsKey(row.AgentId)).Select(row => {
            var result = new Response(available[row.AgentId]) { Operation = row.Id, Vote = row.Vote };
            if (row is { Stage: ConversationAgentStage.Completed, Answer: { } answer, Tokens: { } tokens }) {
                result.Reply = new(answer, tokens, row.CostUsd);
                result.Status = Cost(result.Reply);
            } else if (row.Stage == ConversationAgentStage.Rejected) {
                result.Retryable = true;
                result.Status = "Rejected. Review before trying again.";
            } else {
                result.Status = "Outcome unconfirmed. Check usage before starting a new request.";
            }
            return result;
        }).ToArray();
        if (results.Count == 0) {
            status = "No recent requests are available.";
        }
    }

    private void AddAgent(ConversationAgent agent) {
        if (busy || selected.Count >= 3 || selected.Any(item => item.Id == agent.Id)) {
            return;
        }
        selected.Add(agent);
        Dismiss(agent.Id);
    }

    private void Dismiss(Guid id) {
        dismissed.Add(id);
        proposals.RemoveAll(item => item.Match.Agent.Id == id);
    }

    private async Task ToggleParticipantAsync() {
        var enable = !participants.Contains(agentId);
        if (enable) {
            await Actions.RequireAgentAsync(Context.Detail.Summary, agentId, lifetime.Token);
        }
        await Actions.Ledger.SetParticipantAsync(Context.Detail.Summary.MembershipId, agentId, enable, lifetime.Token);
        if (enable) {
            participants.Add(agentId);
        } else {
            participants.Remove(agentId);
        }
        StopTopics();
        ObserveTopic();
    }

    private async Task VoteAsync(Guid id, ConversationAgentVote? vote) {
        await Actions.Ledger.VoteAsync(Context.Detail.Summary.MembershipId, id, vote, lifetime.Token);
        if (results.SingleOrDefault(row => row.Operation == id) is { } result) {
            result.Vote = vote;
        }
        var index = proposals.FindIndex(item => item.Activity.Id == id);
        if (index >= 0) {
            var previous = proposals[index];
            proposals[index] = previous with { Activity = previous.Activity with { Vote = vote } };
        }
    }

    protected override void OnParametersSet() => ObserveTopic();

    private void ObserveTopic() {
        if (panel != Tool.Agents || participants.Count == 0) {
            return;
        }
        topics.Observe(Context.Detail, DateTimeOffset.UtcNow);
        if (topics.Due is null) {
            if (Context.Detail.HasNewer) {
                StopTopics();
            }
            return;
        }
        proposals.Clear();
        assessment = "Checking recent messages locally…";
        if (checking is null) {
            checking = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            _ = CheckTopicsAsync(checking);
        }
    }

    private void StopTopics() {
        checking?.Cancel();
        checking = null;
        topics = new();
        proposals.Clear();
        dismissed.Clear();
        assessment = null;
    }

    private async Task CheckTopicsAsync(CancellationTokenSource work) {
        var token = work.Token;
        try {
            while (topics.Due is { } due) {
                var wait = due - DateTimeOffset.UtcNow;
                if (wait > TimeSpan.Zero) {
                    await Task.Delay(wait, token);
                }
                token.ThrowIfCancellationRequested();
                if (topics.Take(DateTimeOffset.UtcNow) is not { } batch) {
                    continue;
                }
                var membership = Context.Detail.Summary.MembershipId;
                var eligible = (await Agents.AvailableAsync(token)).Where(agent => participants.Contains(agent.Id));
                var matches = ConversationAgentTopics.Rank(batch, eligible);
                var candidates = new List<Proposal>();
                foreach (var match in matches) {
                    var request = new AgentActivityRequest(Guid.NewGuid(), match.Agent.Id, batch.LastMessageId,
                        batch.Messages.Select(item => item.MessageId).ToArray(), null);
                    if (await Actions.Ledger.ReserveAsync(membership, request, token) is { } proposal) {
                        candidates.Add(new(match, proposal));
                    }
                }
                token.ThrowIfCancellationRequested();
                if (topics.Due is null && Context.Detail.Summary.MembershipId == membership) {
                    proposals.AddRange(candidates.Where(item => !dismissed.Contains(item.Match.Agent.Id) &&
                        selected.All(agent => agent.Id != item.Match.Agent.Id)));
                    assessment = proposals.Count == 0 ? "No additional matches. You can still select an agent manually." : null;
                    dismissed.Clear();
                    StateHasChanged();
                }
            }
        } catch (OperationCanceledException) when (token.IsCancellationRequested) {
        } catch (Exception error) {
            if (!token.IsCancellationRequested) {
                Logger.LogWarning("Agent suggestions unavailable ({Failure}).", error.GetType().Name);
                assessment = "Could not check relevance. Select an agent manually.";
                StateHasChanged();
            }
        } finally {
            if (checking == work) {
                checking = null;
            }
            work.Dispose();
        }
    }
}
