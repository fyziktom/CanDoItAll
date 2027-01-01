using CanDoItAll.Modules.Collaboration;
using CanDoItAll.Processes.Abstractions;
using CanDoItAll.Processes.Application;
using CanDoItAll.Processes.Projections;
using CanDoItAll.Processes.Runtime;
using CanDoItAll.Web.Collaboration;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CanDoItAll.Tests.Integration.Runtime;

public sealed class PrivateConversationAdviceTests {
    [Fact]
    public async Task Rework_advice_is_private_idempotent_attempt_bound_and_does_not_execute_a_decision() {
        await using var app = await TestApplication.CreateAsync();
        var factory = app.Services.GetRequiredService<IDbContextFactory<PrivateConversationDbContext>>();
        var requester = new ConversationPerson(Guid.NewGuid(), "Requester");
        var reviewer = new ConversationPerson(Guid.NewGuid(), "Reviewer");
        var other = new ConversationPerson(Guid.NewGuid(), "Other");
        ConversationPerson[] people = [requester, reviewer, other];
        ConversationPerson[] operators = [requester, reviewer];
        var incident = new ProcessReworkIncident(ProcessRunId.New(), ProcessRunId.New(), ProcessStepInstanceId.New(),
            1, ProcessRuntimeStepStatus.Blocked);
        var second = incident with { RunId = ProcessRunId.New() };
        ProcessReworkIncident[] live = [incident, second];
        var owner = Connect(requester);
        var peer = Connect(reviewer);
        var third = Connect(other);
        var action = new ProcessRuntimeOperatorActionProjection(incident.RunId.Value, incident.StepInstanceId.Value,
            "step", "Blocked", "owner", "Owner", "Runner", ProcessRuntimeOperatorActionKind.RequestRework, "Rework",
            "Sensitive diagnostic", true, null);
        var prepared = await owner.Links.PrepareAsync(action, "", default);
        Assert.Equal(incident, prepared.Incident);
        Assert.Equal(reviewer, Assert.Single(prepared.People));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => third.Links.PrepareAsync(action, "", default));
        await Assert.ThrowsAsync<ConversationRejectedException>(() => owner.Links.PrepareAsync(action with {
            Kind = ProcessRuntimeOperatorActionKind.CancelRun
        }, "", default));
        await Assert.ThrowsAsync<ConversationRejectedException>(() => owner.Advice.AskAsync(incident, other.UserId, default));
        Assert.Empty(await owner.Conversations.ListAsync());

        var sent = await owner.Advice.AskAsync(incident, reviewer.UserId, default);
        Assert.Equal(sent, await Connect(requester).Advice.AskAsync(incident, reviewer.UserId, default));
        var first = Assert.Single((await peer.Conversations.OpenAsync(sent.ConversationId))!.Messages);
        Assert.DoesNotContain(action.Summary, first.Body, StringComparison.Ordinal);
        var reference = Assert.IsType<ConversationReference>(first.Reference);
        Assert.Equal(SharedAdviceLinks.Reference(incident), reference);
        var link = Assert.IsType<ConversationLink>(await peer.Links.ResolveAsync(reference, default));
        Assert.Contains(incident.RunId.ToString(), link.Route, StringComparison.OrdinalIgnoreCase);
        Assert.Null(await third.Conversations.OpenAsync(sent.ConversationId));
        Assert.Equal(1, await peer.Conversations.UnreadAsync());
        var reply = Guid.NewGuid();
        await peer.Advice.RecommendAsync(sent.ConversationId, sent.MessageId, reply, "Review the inputs", default);
        await peer.Advice.RecommendAsync(sent.ConversationId, sent.MessageId, reply, "Review the inputs", default);
        var recommendations = (await owner.Conversations.OpenAsync(sent.ConversationId))!.Messages;
        Assert.Equal(2, recommendations.Count);
        var response = reference with { Kind = ConversationTargetKind.ProcessRecommendation };
        Assert.Equal(response, recommendations[1].Reference);
        Assert.Equal(link.Route, (await owner.Links.ResolveAsync(response, default))?.Route);
        await Assert.ThrowsAsync<ConversationRejectedException>(() => owner.Advice.RecommendAsync(sent.ConversationId,
            recommendations[1].MessageId, Guid.NewGuid(), "Do not reply recursively", default));
        Assert.Equal("Recommendation: Review the inputs", recommendations[1].Body);
        Assert.Equal(ProcessRuntimeStepStatus.Blocked, live[0].StepStatus);
        var returned = Assert.Single(await owner.Advice.ReceivedAsync(incident, default));
        Assert.Equal(recommendations[1].MessageId, returned.MessageId);
        Assert.Equal(incident.RequestOperatorReview(requester.UserId, reviewer.UserId).EventId, returned.RequestSubmissionId);
        Assert.Empty(await peer.Advice.ReceivedAsync(incident, default));
        Assert.Empty(await owner.Advice.ReceivedAsync(second, default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => third.Advice.ReceivedAsync(incident, default));
        await Task.WhenAll(
            peer.Advice.RecommendAsync(sent.ConversationId, sent.MessageId, Guid.NewGuid(), "Check the output", default),
            Connect(reviewer).Advice.RecommendAsync(sent.ConversationId, sent.MessageId, Guid.NewGuid(), "Check the input", default));
        Assert.Equal(3, (await owner.Advice.ReceivedAsync(incident, default)).Select(reply => reply.MessageId).Distinct().Count());
        operators = [requester];
        Assert.Empty(await owner.Advice.ReceivedAsync(incident, default));
        operators = [requester, reviewer];

        var nextRun = await owner.Advice.AskAsync(second, reviewer.UserId, default);
        Assert.Equal(sent.ConversationId, nextRun.ConversationId);
        Assert.NotEqual(sent.MessageId, nextRun.MessageId);
        Assert.NotEqual(reference, SharedAdviceLinks.Reference(second));
        var nextAttempt = incident with { AttemptNumber = 2 };
        live = [nextAttempt, second];
        Assert.Null(await peer.Links.ResolveAsync(reference, default));
        await Assert.ThrowsAsync<ConversationRejectedException>(() => owner.Advice.ReceivedAsync(incident, default));
        Assert.Empty(await owner.Advice.ReceivedAsync(nextAttempt, default));
        await Assert.ThrowsAsync<ConversationRejectedException>(() =>
            peer.Advice.RecommendAsync(sent.ConversationId, sent.MessageId, Guid.NewGuid(), "Too late", default));
        await Assert.ThrowsAsync<ConversationRejectedException>(() => owner.Advice.AskAsync(incident, reviewer.UserId, default));
        var retry = await owner.Advice.AskAsync(nextAttempt, reviewer.UserId, default);
        Assert.NotEqual(sent.MessageId, retry.MessageId);
        operators = [requester];
        await Assert.ThrowsAsync<ConversationRejectedException>(() => owner.Advice.AskAsync(nextAttempt, reviewer.UserId, default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => peer.Links.ResolveAsync(SharedAdviceLinks.Reference(second), default));
        Assert.Equal(6, (await owner.Conversations.OpenAsync(sent.ConversationId))!.Messages.Count);

        (SharedAdviceLinks Links, PrivateConversationService Conversations, SharedConversationAdvice Advice) Connect(ConversationPerson actor) {
            var accounts = new Accounts(actor, people);
            var links = new SharedAdviceLinks(accounts, _ => Task.FromResult<IReadOnlyList<ConversationPerson>>(operators),
                (id, _) => Task.FromResult<IReadOnlyList<ProcessReworkIncident>>(live.Where(row => row.RunId == id).ToArray()));
            var conversations = new PrivateConversationService(factory, accounts, new Links(links), TimeProvider.System);
            return (links, conversations, new(links, conversations, new(factory, accounts)));
        }
    }

    private sealed class Accounts(ConversationPerson actor, ConversationPerson[] people) : IConversationAccounts {
        public Task<ConversationPerson> RequireCurrentAsync(CancellationToken token = default) => Task.FromResult(actor);
        public Task<ConversationPerson?> FindAsync(Guid userId, CancellationToken token = default) =>
            Task.FromResult(people.SingleOrDefault(item => item.UserId == userId));
        public Task<IReadOnlyList<ConversationPerson>> SearchAsync(string query, CancellationToken token = default) =>
            throw new NotSupportedException();
    }

    private sealed class Links(SharedAdviceLinks advice) : IConversationLinks {
        public Task<ConversationLink?> ResolveAsync(ConversationReference reference, CancellationToken token = default) =>
            advice.ResolveAsync(reference, token);
        public Task<IReadOnlyList<ConversationLink>> SearchAsync(string query, CancellationToken token = default) =>
            throw new NotSupportedException();
    }
}
