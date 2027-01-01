using CanDoItAll.AppComponents.Navigation;
using CanDoItAll.Modules.Collaboration;
using CanDoItAll.Modules.Processes.Pages;
using CanDoItAll.Processes.Abstractions;
using CanDoItAll.Processes.Application;
using CanDoItAll.Processes.Projections;

namespace CanDoItAll.Web.Collaboration;

internal sealed class SharedAdviceLinks(IConversationAccounts accounts,
    Func<CancellationToken, Task<IReadOnlyList<ConversationPerson>>> readOperators,
    Func<ProcessRunId, CancellationToken, Task<IReadOnlyList<ProcessReworkIncident>>> readIncidents) {
    private const string Unavailable = "This request is unavailable. Refresh the process and check operator access.";

    internal static ConversationReference Reference(ProcessReworkIncident incident) =>
        new(ConversationTargetKind.ProcessRun, incident.RunId.Value, LifetimeId: incident.IncidentId);

    internal async Task<(ProcessReworkIncident Incident, IReadOnlyList<ConversationPerson> People)> PrepareAsync(
        ProcessRuntimeOperatorActionProjection action, string search, CancellationToken token) {
        if (action.Kind != ProcessRuntimeOperatorActionKind.RequestRework || !action.IsEnabled ||
            action.RunId == Guid.Empty || action.StepInstanceId == Guid.Empty) {
            throw new ConversationRejectedException(Unavailable);
        }
        var (actor, operators) = await OperatorsAsync(token);
        var incidents = await readIncidents(new(action.RunId), token);
        var current = incidents.SingleOrDefault(item => item.RunId.Value == action.RunId && item.StepInstanceId.Value == action.StepInstanceId)
            ?? throw new ConversationRejectedException(Unavailable);
        var people = operators.Where(person => person.UserId != actor &&
                person.DisplayName.Contains(search.Trim(), StringComparison.OrdinalIgnoreCase))
            .OrderBy(person => person.DisplayName, StringComparer.OrdinalIgnoreCase).ThenBy(person => person.UserId)
            .Take(ConversationLimits.Members).ToArray();
        return (current, people);
    }

    internal async Task<Guid> RequirePairAsync(ConversationReference reference, Guid recipient, CancellationToken token) {
        var (actor, operators) = await OperatorsAsync(token);
        if (reference.Kind != ConversationTargetKind.ProcessRun || recipient == actor || !operators.Any(person => person.UserId == recipient) ||
            await CurrentAsync(reference, token) is null) {
            throw new ConversationRejectedException(Unavailable);
        }
        return actor;
    }

    internal async Task<(Guid Actor, Guid[] Reviewers)> ReviewersAsync(ProcessReworkIncident incident, CancellationToken token) {
        var (actor, operators) = await OperatorsAsync(token);
        if (await CurrentAsync(Reference(incident), token) != incident) {
            throw new ConversationRejectedException(Unavailable);
        }
        return (actor, operators.Where(person => person.UserId != actor).Select(person => person.UserId).ToArray());
    }

    public async Task<ConversationLink?> ResolveAsync(ConversationReference reference, CancellationToken token) {
        await OperatorsAsync(token);
        if (await CurrentAsync(reference, token) is not { } incident) {
            return null;
        }
        var route = LiveProcessesUrlCodec.Instance.Href("/processes/live",
            new LiveProcessesUrlState(RunId: incident.RunId.Value, Dialog: LiveProcessesDialog.Run));
        return new(reference, $"Rework review · attempt {incident.AttemptNumber}", route);
    }

    private async Task<ProcessReworkIncident?> CurrentAsync(ConversationReference reference, CancellationToken token) {
        if (reference.Kind is not (ConversationTargetKind.ProcessRun or ConversationTargetKind.ProcessRecommendation) || reference.Id == Guid.Empty ||
            reference.ProjectId.HasValue || !reference.LifetimeId.HasValue) {
            return null;
        }
        var request = reference with { Kind = ConversationTargetKind.ProcessRun };
        return (await readIncidents(new(reference.Id), token)).SingleOrDefault(item => Reference(item) == request);
    }

    private async Task<(Guid Actor, IReadOnlyList<ConversationPerson> Operators)> OperatorsAsync(CancellationToken token) {
        var actor = await accounts.RequireCurrentAsync(token);
        var operators = await readOperators(token);
        if (actor.UserId == Guid.Empty || !operators.Any(person => person.UserId == actor.UserId)) {
            throw new UnauthorizedAccessException();
        }
        return (actor.UserId, operators);
    }
}

internal sealed class SharedConversationAdvice(SharedAdviceLinks links, IPrivateConversations conversations,
    ConversationAdviceReader advice) {
    public async Task<IReadOnlyList<ConversationRecommendation>> ReceivedAsync(ProcessReworkIncident incident, CancellationToken token) {
        var (actor, reviewers) = await links.ReviewersAsync(incident, token);
        var replies = await advice.ReadAsync(SharedAdviceLinks.Reference(incident), actor, reviewers, token);
        var (current, available) = await links.ReviewersAsync(incident, token);
        if (current != actor) {
            throw new UnauthorizedAccessException();
        }
        return replies.Where(reply => available.Contains(reply.ReviewerId) &&
            incident.RequestOperatorReview(actor, reply.ReviewerId).EventId == reply.RequestSubmissionId).ToArray();
    }

    public async Task<(Guid ConversationId, Guid MessageId)> AskAsync(ProcessReworkIncident incident, Guid recipient, CancellationToken token) {
        var reference = SharedAdviceLinks.Reference(incident);
        var actor = await links.RequirePairAsync(reference, recipient, token);
        var request = incident.RequestOperatorReview(actor, recipient);
        var id = await conversations.StartAsync(new(request.EventId, ConversationKind.Direct, string.Empty, [request.ReviewerId]), token);
        if (await links.RequirePairAsync(reference, request.ReviewerId, token) != request.RequesterId) {
            throw new UnauthorizedAccessException();
        }
        var message = await conversations.SendAsync(new(id, request.EventId, request.OperatorMessage, reference), token);
        return (id, message);
    }

    public async Task RecommendAsync(Guid conversationId, Guid requestId, Guid submissionId, string text, CancellationToken token) {
        var detail = await conversations.OpenAsync(conversationId, CollaborationMessageWindow.Around(requestId), token);
        if (detail?.Summary.Kind != ConversationKind.Direct ||
            detail.Messages.SingleOrDefault(entry => entry.MessageId == requestId) is not {
                Reference: { Kind: ConversationTargetKind.ProcessRun } reference
            } request ||
            string.IsNullOrWhiteSpace(text)) {
            throw new ConversationRejectedException("Choose a current request and enter your recommendation.");
        }
        await links.RequirePairAsync(reference, request.Author.UserId, token);
        var response = reference with { Kind = ConversationTargetKind.ProcessRecommendation };
        await conversations.SendAsync(new(conversationId, submissionId, $"Recommendation: {text.Trim()}", response,
            detail.Summary.MembershipId), token);
    }
}
