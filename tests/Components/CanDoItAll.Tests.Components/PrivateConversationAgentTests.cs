using Bunit;
using CanDoItAll.Components.BaseLib;
using CanDoItAll.Modules.Collaboration;
using CanDoItAll.Modules.Collaboration.Pages;
using CanDoItAll.Web.Collaboration;
using CanDoItAll.Web.Components.Collaboration;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;

namespace CanDoItAll.Tests.Components.Collaboration;

public sealed class PrivateConversationAgentTests : BunitContext {
    private readonly Runtime runtime = new();
    private readonly ConversationAgentActions actions;
    private readonly List<string> draft = [];

    public PrivateConversationAgentTests() {
        actions = new(runtime, runtime);
        Services.AddCanDoItAllBaseLib();
        Services.AddSingleton(actions);
        Services.AddSingleton<IConversationAgentRuntime>(runtime);
        Services.AddSingleton<IConversationTaskActions>(runtime);
        Services.AddSingleton<IConversationLinks>(runtime);
        ComponentFactories.AddStub<ProcessRecommendation>();
        ComponentFactories.AddStub<PrivateConversationArchive>();
        ComponentFactories.AddStub<PrivateConversationVoice>();
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    [Fact]
    public async Task Revocation_before_provider_dispatch_blocks_disclosure() {
        var review = ConversationReview.From(runtime.Detail, 1);
        runtime.BeforeDispatch = () => runtime.Detail = runtime.Detail with {
            Summary = runtime.Detail.Summary with { MembershipId = Guid.NewGuid() }
        };
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => AskAsync(review));
        Assert.Empty(runtime.Calls);
    }

    [Fact]
    public async Task Combined_prompt_limit_accounts_for_instructions_before_dispatch() {
        var source = runtime.Detail.Messages[^1] with { Body = new string('a', 3999) };
        runtime.Detail = runtime.Detail with { Messages = [source] };
        var review = ConversationReview.From(runtime.Detail, 1);
        var rejection = await Assert.ThrowsAsync<ConversationRejectedException>(() => AskAsync(review));
        Assert.Contains("4,000", rejection.Message);
        Assert.Empty(runtime.Calls);
    }

    [Fact]
    public async Task Only_reviewed_text_is_shared_and_a_changed_message_blocks_dispatch() {
        var review = ConversationReview.From(runtime.Detail, 1);
        await AskAsync(review);
        var prompt = Assert.Single(runtime.Calls).Prompt;
        Assert.Contains("Approved text", prompt);
        Assert.DoesNotContain("Older private text", prompt);
        var last = runtime.Detail.Messages[^1];
        runtime.Detail = runtime.Detail with { Messages = [last with { Body = "Different text" }] };
        await Assert.ThrowsAsync<ConversationRejectedException>(() => AskAsync(review));
        runtime.Detail = runtime.Detail with { Messages = [last with { MessageId = Guid.NewGuid() }] };
        await Assert.ThrowsAsync<ConversationRejectedException>(() => AskAsync(review));
        Assert.Single(runtime.Calls);
    }

    [Fact]
    public async Task Revocation_while_a_charge_is_pending_withholds_the_reply_and_blocks_replay() {
        var review = ConversationReview.From(runtime.Detail, 1);
        var pending = runtime.DelayFirst();
        var charge = AskAsync(review);
        Assert.Single(runtime.Calls);
        runtime.ChangeMembership();
        pending.SetResult(new("Confidential suggestion", 30, 0.02m));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => charge);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => AskAsync(review));
        Assert.Single(runtime.Calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Private_history_is_never_posted_and_only_a_current_answer_can_enter_the_draft(bool stale) {
        var cut = Tools();
        Assert.Empty(runtime.Calls);
        Assert.Equal(0, runtime.CatalogRequests);
        await ClickAsync(cut, "Agent tools");
        await ClickAsync(cut, "My history");
        var option = cut.Find($"option[value='{runtime.Answer.SessionId}']");
        await cut.InvokeAsync(() => option.ParentElement!.Change(runtime.Answer.SessionId.ToString()));
        Assert.Contains(runtime.Answer.Answer, cut.Markup);
        Assert.Empty(draft);
        if (stale) {
            runtime.Answer = runtime.Answer with { Revision = Guid.NewGuid() };
        }
        await ClickAsync(cut, "Copy this answer to my draft");
        Assert.Empty(runtime.Calls);
        if (stale) {
            Assert.Empty(draft);
            Assert.Contains("source changed", cut.Find("[data-testid=private-tools-status]").TextContent);
        } else {
            Assert.Equal(runtime.Answer.Answer, Assert.Single(draft));
        }
        Assert.Equal(0, runtime.Posts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Double_dispatch_and_a_second_agent_failure_do_not_repeat_the_first_charge(bool rejected) {
        var cut = Tools();
        runtime.RejectSecond = rejected;
        await ClickAsync(cut, "Agent tools");
        await ClickAsync(cut, "Add to request");
        await cut.InvokeAsync(() => cut.Find("[data-testid=private-agent]").Change(runtime.Second.Id.ToString()));
        await ClickAsync(cut, "Add to request");
        await cut.InvokeAsync(() => cut.Find("textarea").Change("A request without history"));
        Assert.Empty(runtime.Calls);
        var pending = runtime.DelayFirst();
        var submit = FindButton(cut, "Send request to selected agents");
        var firstClick = cut.InvokeAsync(() => submit.InvokeAsync());
        cut.WaitForAssertion(() => Assert.Single(runtime.Calls));
        await cut.InvokeAsync(() => submit.InvokeAsync());
        Assert.Single(runtime.Calls);
        pending.SetResult(new("Approved suggestion", 30, 0.02m));
        await firstClick;
        Assert.Equal(2, runtime.Calls.Count);
        Assert.NotEqual(runtime.Calls[0].Operation, runtime.Calls[1].Operation);
        Assert.All(runtime.Calls, call => Assert.Equal("A request without history", call.Prompt));
        Assert.Empty(draft);
        Assert.Contains("Approved suggestion", cut.Markup);
        Assert.Empty(cut.FindAll("[data-testid=private-agent-confirm]"));
        await cut.InvokeAsync(() => submit.InvokeAsync());
        Assert.Equal(2, runtime.Calls.Count);
        await ClickAsync(cut, "Add suggestion to draft");
        Assert.Contains("Approved suggestion", Assert.Single(draft));
        Assert.Equal(0, runtime.Posts);
    }

    private Task<ConversationSuggestion> AskAsync(ConversationReview review) => actions.AskAsync(review,
        ConversationPurpose.Summary, string.Empty, runtime.First.Id, Guid.NewGuid(), CancellationToken.None);

    private IRenderedComponent<PrivateConversationTools> Tools() {
        var append = EventCallback.Factory.Create<string>(this, (string text) => draft.Add(text));
        var context = new PrivateConversationsPage.ToolContext(runtime.Detail, Guid.NewGuid(), append, default);
        return Render<PrivateConversationTools>(parameters => parameters.Add(item => item.Context, context));
    }

    private static EventCallback FindButton(IRenderedComponent<PrivateConversationTools> cut, string text) =>
        cut.FindComponents<Button>().Single(button => button.Instance.Text == text).Instance.Click;

    private static Task ClickAsync(IRenderedComponent<PrivateConversationTools> cut, string text) =>
        cut.InvokeAsync(() => FindButton(cut, text).InvokeAsync(new MouseEventArgs()));

    private sealed class Runtime : IConversationAgentRuntime, IPrivateConversations, IConversationLinks, IConversationTaskActions {
        public ConversationDetail Detail { get; set; }
        public ConversationAgent First { get; } = new(Guid.NewGuid(), "Editor");
        public ConversationAgent Second { get; } = new(Guid.NewGuid(), "Reviewer");
        public ConversationExcerpt Answer { get; set; }
        public List<(Guid Agent, string Prompt, Guid Operation)> Calls { get; } = [];
        public int CatalogRequests { get; private set; }
        public int Posts { get; private set; }
        public bool RejectSecond { get; set; }
        private TaskCompletionSource<ConversationSuggestion>? pending;

        public Runtime() {
            var member = new ConversationPerson(Guid.NewGuid(), "Author");
            Detail = new(new(Guid.NewGuid(), ConversationKind.Direct, "Discussion", ConversationMembership.Active, false, false, 0, DateTimeOffset.UnixEpoch, Guid.NewGuid()),
                [new(member, ConversationMembership.Active, false)],
                [new(Guid.NewGuid(), 1, member, "Older private text", DateTimeOffset.UnixEpoch, []),
                 new(Guid.NewGuid(), 2, member, "Approved text", DateTimeOffset.UnixEpoch, [])], false, false);
            Answer = new(First.Id, Guid.NewGuid(), Guid.NewGuid(), 0, "Private answer");
        }

        public TaskCompletionSource<ConversationSuggestion> DelayFirst() =>
            pending = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void ChangeMembership() =>
            Detail = Detail with { Summary = Detail.Summary with { MembershipId = Guid.NewGuid() } };

        public Task<IReadOnlyList<ConversationAgent>> AvailableAsync(CancellationToken token) {
            ++CatalogRequests;
            return Task.FromResult<IReadOnlyList<ConversationAgent>>([First, Second]);
        }

        public Task<IReadOnlyList<ConversationSessionChoice>> HistoryAsync(Guid agentId, CancellationToken token) =>
            Task.FromResult<IReadOnlyList<ConversationSessionChoice>>([new(Answer.SessionId, "Private history")]);

        public Task<IReadOnlyList<ConversationExcerpt>> AnswersAsync(Guid agentId, Guid sessionId, CancellationToken token) =>
            Task.FromResult<IReadOnlyList<ConversationExcerpt>>([Answer]);

        public Action? BeforeDispatch { get; set; }

        public async Task<ConversationSuggestion> AskAsync(Guid agentId, string prompt, Guid operationId, Func<Task> revalidate, CancellationToken token) {
            BeforeDispatch?.Invoke();
            await revalidate();
            Calls.Add((agentId, prompt, operationId));
            if (agentId == Second.Id) {
                if (RejectSecond) {
                    throw new ConversationRejectedException("Review unavailable.");
                }
                throw new TimeoutException();
            }
            return pending is null ? new("Result", 10, null) : await pending.Task;
        }

        public Task<ConversationDetail?> OpenAsync(Guid conversationId, CollaborationMessageWindow window = default, CancellationToken token = default) =>
            Task.FromResult<ConversationDetail?>(conversationId == Detail.Summary.ConversationId ? Detail : null);

        public Task<Guid> SendAsync(SendConversationMessage request, CancellationToken token = default) {
            ++Posts;
            throw new NotSupportedException();
        }

        public Task<int> UnreadAsync(CancellationToken token = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<ConversationSummary>> ListAsync(bool archived = false, int offset = 0, CancellationToken token = default) => throw new NotSupportedException();
        public Task<Guid> StartAsync(StartConversation request, CancellationToken token = default) => throw new NotSupportedException();
        public Task ChangeMembershipAsync(ConversationMembershipKey expected, ConversationMembershipChange change, Guid? userId = null,
            Guid? targetMembershipId = null, CancellationToken token = default) => throw new NotSupportedException();
        public Task MarkReadAsync(Guid conversationId, Guid messageId, CancellationToken token = default) => throw new NotSupportedException();
        public Task ArchiveAsync(ConversationMembershipKey expected, bool archived, CancellationToken token = default) => throw new NotSupportedException();
        public Task TagAsync(Guid conversationId, Guid messageId, string tag, int count = 1, CancellationToken token = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<ConversationHit>> SearchAsync(string tag, CancellationToken token = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<string>> SuggestTagsAsync(string prefix, CancellationToken token = default) => throw new NotSupportedException();
        Task<IReadOnlyList<ConversationLink>> IConversationLinks.SearchAsync(string query, CancellationToken token) => throw new NotSupportedException();
        public Task<ConversationLink?> ResolveAsync(ConversationReference reference, CancellationToken token = default) => throw new NotSupportedException();
        public Task<ConversationTaskResult> CreateAsync(ConversationTaskRequest request, CancellationToken token = default) => throw new NotSupportedException();
    }
}
