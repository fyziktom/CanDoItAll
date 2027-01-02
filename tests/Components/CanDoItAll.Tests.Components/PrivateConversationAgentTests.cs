using Bunit;
using Bunit.TestDoubles;
using CanDoItAll.Collaboration.UI;
using CanDoItAll.Components.BaseLib;
using CanDoItAll.Modules.Collaboration;
using CanDoItAll.Modules.Collaboration.Pages;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.Processes.Abstractions;
using CanDoItAll.Processes.Application;
using CanDoItAll.Processes.Runtime;
using CanDoItAll.Web.Collaboration;
using CanDoItAll.Web.Components.Collaboration;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace CanDoItAll.Tests.Components.Collaboration;

[Trait("Category", "HostPlatform")]
public sealed partial class PrivateConversationAgentTests : BunitContext, IAsyncLifetime {
    private readonly Runtime runtime = new();
    private readonly ConversationAgentActions actions;
    private readonly List<string> draft = [];

    public PrivateConversationAgentTests() {
        var contexts = new MemoryContexts();
        actions = new(runtime, runtime, new(contexts, runtime, TimeProvider.System));
        seed = new(contexts, runtime, runtime, TimeProvider.System, inspectFile: (_, _) => Task.FromResult<byte[]?>(null));
        Services.AddCanDoItAllBaseLib();
        Services.AddSingleton(actions);
        Services.AddSingleton<IConversationAgentRuntime>(runtime);
        Services.AddSingleton<IConversationTaskActions>(runtime);
        Services.AddSingleton<IConversationLinks>(runtime);
        ComponentFactories.AddStub<PrivateConversationArchive>();
        ComponentFactories.AddStub<PrivateConversationSharing>();
        ComponentFactories.AddStub<ConversationProjectPicker>();
        ComponentFactories.AddStub<PrivateConversationUpload>();
        ComponentFactories.AddStub<PrivateConversationVoice>();
        ComponentFactories.AddStub<PrivateConversationSummaryTools>();
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    private readonly PrivateConversationService seed;

    async Task IAsyncLifetime.InitializeAsync() {
        var id = await seed.StartAsync(new(Guid.NewGuid(), ConversationKind.Direct, "", [runtime.Reader.UserId]));
        var messages = new List<ConversationEntry>();
        foreach (var item in runtime.Detail.Messages) {
            var messageId = await seed.SendAsync(new(id, Guid.NewGuid(), item.Body));
            messages.Add(item with { MessageId = messageId });
        }
        runtime.Detail = runtime.Detail with { Summary = Assert.Single(await seed.ListAsync()), Messages = messages };
    }

    Task IAsyncLifetime.DisposeAsync() => DisposeAsync().AsTask();

    private sealed class MemoryContexts : IDbContextFactory<PrivateConversationDbContext> {
        private readonly DbContextOptions<PrivateConversationDbContext> options = new DbContextOptionsBuilder<PrivateConversationDbContext>()
            .UseInMemoryDatabase($"agent-actions-{Guid.NewGuid():N}")
            .ConfigureWarnings(builder => builder.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options;
        public PrivateConversationDbContext CreateDbContext() => new(options);
    }

    [Fact]
    public async Task Switching_tools_retains_a_process_recommendation_and_its_in_flight_submission() {
        var actor = await runtime.RequireCurrentAsync();
        var incident = new ProcessReworkIncident(ProcessRunId.New(), ProcessRunId.New(), ProcessStepInstanceId.New(),
            1, ProcessRuntimeStepStatus.Blocked);
        var request = runtime.Detail.Messages[^1] with { Author = runtime.Reader, Reference = SharedAdviceLinks.Reference(incident) };
        runtime.Detail = runtime.Detail with { Messages = [request] };
        Services.AddCascadingValue(_ => new SharedShellSession(new(actor.UserId, "author", actor.DisplayName, false, []),
            [], null!, _ => Task.FromResult(0)));
        var permission = new TaskCompletionSource<IReadOnlyList<ConversationPerson>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var links = new SharedAdviceLinks(runtime, token => permission.Task.WaitAsync(token),
            (_, _) => Task.FromResult<IReadOnlyList<ProcessReworkIncident>>([incident]));
        Services.AddSingleton(new SharedConversationAdvice(links, runtime, new(new MemoryContexts(), runtime)));

        var cut = Tools();
        await ClickAsync(cut, "Advice");
        await ClickAsync(cut, $"Recommend a next step for message {request.Sequence}");
        await cut.InvokeAsync(() => cut.Find("[data-testid=process-recommendation-text]").Input("Check the inputs"));
        await ClickAsync(cut, "Agents");
        Assert.Empty(cut.FindAll("[data-testid=private-tool-pane] [data-testid=process-recommendation-text]"));
        await ClickAsync(cut, "Advice");
        var send = ClickAsync(cut, "Send recommendation");
        cut.WaitForAssertion(() => Assert.True(cut.Find("[data-testid=process-recommendation-send]").HasAttribute("disabled")));
        await ClickAsync(cut, "Agents");
        permission.SetResult([actor, runtime.Reader]);
        await send;
        Assert.Equal(1, runtime.Posts);
        Assert.Equal("Recommendation: Check the inputs", runtime.Post?.Body);
        Assert.Equal(ConversationTargetKind.ProcessRecommendation, runtime.Post?.Reference?.Kind);
        await ClickAsync(cut, "Advice");
        Assert.Empty(cut.FindAll("[data-testid=process-recommendation-text]"));
    }

    [Fact]
    public async Task Replaying_a_completed_or_uncertain_request_never_resends_to_the_provider() {
        var review = ConversationReview.From(runtime.Detail, 1);
        var operation = Guid.NewGuid();
        var uncertain = Guid.NewGuid();
        Task<ConversationSuggestion> Ask(ConversationAgent agent, Guid correlation) =>
            actions.AskAsync(review, ConversationPurpose.Summary, "", agent.Id, correlation, default);
        var result = await Ask(runtime.First, operation);
        Assert.Equal(result, await Ask(runtime.First, operation));
        await Assert.ThrowsAsync<TimeoutException>(() => Ask(runtime.Second, uncertain));
        await Assert.ThrowsAsync<ConversationRejectedException>(() => Ask(runtime.Second, uncertain));
        Assert.Equal(2, runtime.Calls.Count);
        var cut = Tools();
        await ClickAsync(cut, "Agents");
        await ClickAsync(cut, "My recent requests");
        Assert.Contains("Outcome unconfirmed", cut.Markup);
        Assert.Contains(result.Text, cut.Markup);
        await ClickAsync(cut, "Helpful");
        await ClickAsync(cut, "Unhelpful");
        var membership = runtime.Detail.Summary.MembershipId;
        Assert.Equal(ConversationAgentVote.Unhelpful, (await actions.Ledger.RecentAsync(membership, default))
            .Single(row => row.Id == operation).Vote);
        await ClickAsync(cut, "Clear feedback");
        Assert.Null((await actions.Ledger.RecentAsync(membership, default)).Single(row => row.Id == operation).Vote);
        Assert.Equal(2, runtime.Calls.Count);
    }

    [Fact]
    public async Task A_changed_transcript_cannot_be_approved_and_the_explicit_recipient_grant_can_be_revoked() {
        var summary = runtime.Detail.Summary;
        var reader = Assert.Single(await actions.Ledger.RecipientsAsync(summary.MembershipId, default));
        var grant = Guid.NewGuid();
        var stale = runtime.Answer with { Revision = Guid.NewGuid() };
        await Assert.ThrowsAsync<ConversationRejectedException>(() =>
            actions.ShareAsync(summary, reader.MembershipId, grant, [stale], default));
        Assert.Null(await actions.Ledger.FindAsync(grant, default));
        Assert.Equal(0, runtime.Posts);
        var cut = Tools();
        await ClickAsync(cut, "Agents");
        await ClickAsync(cut, "My history");
        await cut.InvokeAsync(() => cut.Find("[data-testid=private-agent-sessions]").Change(runtime.Answer.SessionId.ToString()));
        await ClickAsync(cut, "Share read-only");
        await cut.InvokeAsync(() => cut.Find("[data-testid=private-share-recipient]").Change(reader.MembershipId.ToString()));
        Assert.Equal(0, runtime.Posts);
        await ClickAsync(cut, "Approve and post link");
        Assert.Equal(1, runtime.Posts);
        var link = Assert.IsType<SendConversationMessage>(runtime.Post);
        Assert.Empty(link.Body);
        Assert.Equal(ConversationTargetKind.AgentTranscript, link.Reference?.Kind);
        Assert.NotNull(await actions.Ledger.FindAsync(link.Reference!.Id, default));
        await ClickAsync(cut, "Add to request");
        await cut.InvokeAsync(() => cut.Find("textarea").Change("Draft after sharing"));
        await ClickAsync(cut, "Excerpts");
        await ClickAsync(cut, "Revoke access");
        Assert.Null(await actions.Ledger.FindAsync(link.Reference.Id, default));
        await ClickAsync(cut, "Agents");
        Assert.Empty(cut.FindAll("[data-testid=private-agent-confirm]"));
        await ClickAsync(cut, "Add to request");
        Assert.Equal("Draft after sharing", cut.FindComponent<TextAreaInput>().Instance.Value);
        await ClickAsync(cut, "Agents");
        await ClickAsync(cut, "Agents");
        await ClickAsync(cut, "Add to request");
        Assert.True(string.IsNullOrEmpty(cut.FindComponent<TextAreaInput>().Instance.Value));
        Assert.Empty(runtime.Calls);
    }

    [Fact]
    public void Topics_merge_rapid_messages_once_per_conversation_without_automatic_execution() {
        var now = DateTimeOffset.UnixEpoch;
        var discussion = new ConversationAgentTopics();
        var other = new ConversationAgentTopics();
        var first = runtime.Detail.Messages[0];
        var second = runtime.Detail.Messages[1] with { Author = runtime.Reader };
        discussion.Observe(runtime.Detail with { Messages = [first] }, now);
        var independent = runtime.Detail with { Summary = runtime.Detail.Summary with { MembershipId = Guid.NewGuid() } };
        other.Observe(independent, now);
        discussion.Observe(runtime.Detail with { Messages = [first, second] }, now.AddSeconds(1));
        Assert.Null(discussion.Take(now.AddSeconds(2)));
        Assert.NotNull(other.Take(now.AddSeconds(2)));
        var batch = Assert.IsType<AgentTopicBatch>(discussion.Take(now.AddSeconds(3)));
        Assert.Equal([first, second], batch.Messages);
        discussion.Observe(runtime.Detail, now.AddSeconds(4));
        Assert.Null(discussion.Take(now.AddSeconds(7)));
        Assert.Empty(ConversationAgentTopics.Rank(batch, [runtime.Second]));
        var match = Assert.Single(ConversationAgentTopics.Rank(batch, [runtime.First with { Profile = "Approved" }, runtime.Second]));
        Assert.Equal(runtime.First.Id, match.Agent.Id);
        Assert.Empty(runtime.Calls);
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
    public void Every_supported_chat_attachment_has_a_file_type_icon() {
        foreach (var extension in SharedProjectUploads.AcceptedExtensions.Split(',')) {
            var name = "Attachment" + extension.ToUpperInvariant();
            Assert.NotEqual("attach_file", PrivateConversationAttachment.FileIcon(name));
            Assert.NotEmpty(SharedProjectUploads.ContentType(name));
        }
    }

    [Fact]
    public async Task A_file_outside_the_reviewed_messages_is_never_sent() {
        var review = ConversationReview.From(runtime.Detail, 1);
        var foreign = new ConversationTaskAsset(runtime.Detail.Messages[0].MessageId, "ledger.xlsx", "untrusted", null);
        var failure = await Assert.ThrowsAsync<ConversationRejectedException>(() => actions.AskAsync(review,
            ConversationPurpose.Question, "Compare quantities", runtime.First.Id, Guid.NewGuid(), default, evidence: [foreign]));
        Assert.Contains("selected files", failure.Message);
        Assert.Empty(runtime.Calls);
    }

    [Fact]
    public void Task_files_preserve_message_order_without_extending_the_approved_text_or_accepting_removed_evidence() {
        var first = runtime.Detail.Messages[0] with { Attachment = new("counts.csv", null) };
        var last = runtime.Detail.Messages[1] with { Attachment = new("counts.csv", null) };
        var page = runtime.Detail with { Messages = [first, last], HasNewer = true };
        var review = ConversationReview.ForTask(page, 1);
        Assert.Equal(CollaborationMessageWindow.Before(last.Sequence + 1), Assert.Single(review.Windows(null)));
        Assert.Empty(review.Text);
        Assert.Equal(last.MessageId, Assert.Single(review.MessageIds));
        var a = new ConversationTaskAsset(first.MessageId, "counts.csv", "first", null);
        var b = new ConversationTaskAsset(last.MessageId, "counts.csv", "last", null);
        Assert.Equal(new[] { first.MessageId, last.MessageId }, review.ReviewedSources(page, [b, a]));
        Assert.Equal(last.MessageId, Assert.Single(review.ReviewedSources(page, [b])));
        Assert.Equal(first.MessageId, Assert.Single(ConversationReview.ForTask(page, 0).ReviewedSources(page, [a])));
        Assert.Throws<ConversationRejectedException>(() => review.ReviewedSources(page, [a, a]));
        Assert.Throws<ConversationRejectedException>(() => review.ReviewedSources(runtime.Detail, [a]));
        Assert.Throws<ConversationRejectedException>(() => review.ReviewedSources(page, [a with { MessageId = Guid.NewGuid() }]));
    }

    [Fact]
    public async Task Merged_task_history_reads_only_selected_pages_and_rechecks_each_membership() {
        var template = runtime.Detail.Messages[0];
        var messages = Enumerable.Range(1, CollaborationMessageWindow.Size * 4).Select(number => template with {
            MessageId = Guid.NewGuid(), Sequence = number, Body = $"Text {number}",
            Attachment = number is 1 or 2 or 200 ? new("counts.csv", null) : null
        }).ToArray();
        runtime.Detail = runtime.Detail with { Messages = messages };
        var review = ConversationReview.ForTask(runtime.Detail, 2, messages[50].MessageId);
        var evidence = review.TaskFiles.Reverse().Select(entry =>
            new ConversationTaskAsset(entry.MessageId, entry.Attachment!.Name, "checked", null)).ToArray();
        var current = await actions.ReadSourcesAsync(review, evidence, default);
        Assert.Equal(new[] {
            CollaborationMessageWindow.Latest,
            CollaborationMessageWindow.Before(52),
            CollaborationMessageWindow.Before(2)
        }, runtime.RequestedWindows);
        Assert.Equal("Text 50\n\nText 51", review.Recheck(current).Text);
        Assert.Equal(new[] { messages[0].MessageId, messages[1].MessageId, messages[49].MessageId, messages[50].MessageId, messages[^1].MessageId },
            review.ReviewedSources(current, evidence));
        runtime.RequestedWindows.Clear();
        runtime.ChangeMembershipBeforePage = 2;
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => actions.ReadSourcesAsync(review, evidence, default));
        Assert.Equal(2, runtime.RequestedWindows.Count);
        Assert.Empty(runtime.Calls);
    }

    [Fact]
    public async Task Task_text_ending_at_an_earlier_message_never_shares_later_replies_and_rechecks_the_anchor() {
        var first = runtime.Detail.Messages[0];
        var later = runtime.Detail.Messages[1];
        var review = ConversationReview.ForTask(runtime.Detail, 1, first.MessageId);
        await AskAsync(review);
        var prompt = Assert.Single(runtime.Calls).Prompt;
        Assert.Contains(first.Body, prompt);
        Assert.DoesNotContain(later.Body, prompt);
        runtime.Detail = runtime.Detail with { Messages = [later] };
        await Assert.ThrowsAsync<ConversationRejectedException>(() => AskAsync(review));
        Assert.Single(runtime.Calls);
    }

    [Fact]
    public async Task Task_sources_distinguish_same_named_files_on_older_pages_and_require_review_after_paging() {
        Services.AddSingleton(Microsoft.Extensions.Options.Options.Create(new ConversationDefaults { TaskMessages = 1 }));
        var first = runtime.Detail.Messages[0] with { Attachment = new("counts.csv", null) };
        var second = first with { MessageId = Guid.NewGuid(), Sequence = 2, Author = runtime.Reader };
        var last = runtime.Detail.Messages[1] with { Sequence = 8 };
        runtime.Detail = runtime.Detail with { HasNewer = true, Messages = [first, second, last] };
        var cut = Tools();
        await ClickAsync(cut, "Task");
        await ClickAsync(cut, "Draft with AI");
        var pick = cut.FindComponent<Stub<ConversationProjectPicker>>().Instance.Parameters.Get(item => item.SelectedChanged);
        var project = Assert.Single(await ((IConversationLinks)runtime).SearchAsync(string.Empty));
        await cut.InvokeAsync(() => pick.InvokeAsync(project));
        Assert.Equal(2, cut.FindAll("[data-testid=private-task-file]").Count);
        Assert.Contains("Author · #1", cut.Find("[data-testid=private-tool-pane]").TextContent);
        Assert.Contains("Reader · #2", cut.Find("[data-testid=private-tool-pane]").TextContent);
        Assert.Equal(last.Body, cut.FindComponent<TextAreaInput>().Instance.Value);
        Assert.False(cut.Find("[data-testid=private-task-generate]").HasAttribute("disabled"));
        await cut.InvokeAsync(() => cut.Find("[data-testid=private-task-through]").Change(second.MessageId.ToString()));
        Assert.Equal(string.Empty, cut.FindComponent<TextAreaInput>().Instance.Value);
        Assert.True(cut.Find("[data-testid=private-task-generate]").HasAttribute("disabled"));

        var newer = last with { MessageId = Guid.NewGuid(), Body = "Another page", Sequence = 9 };
        runtime.Detail = runtime.Detail with { HasNewer = false, Messages = [newer] };
        var context = cut.Instance.Context with { Detail = runtime.Detail };
        cut.Render(parameters => parameters.Add(item => item.Context, context));
        Assert.True(cut.Find("[data-testid=private-task-generate]").HasAttribute("disabled"));
        await ClickAsync(cut, "Generate draft");
        Assert.Empty(runtime.Calls);
        await ClickAsync(cut, "Refresh sources");
        Assert.Empty(cut.FindAll("[data-testid=private-task-file]"));
        Assert.Equal(newer.Body, cut.FindComponent<TextAreaInput>().Instance.Value);
        Assert.False(cut.Find("[data-testid=private-task-generate]").HasAttribute("disabled"));
    }

    [Fact]
    public void Workbook_review_includes_sheet_names_offsets_and_values_and_rejects_truncated_ranges() {
        var text = Extract(4);
        Assert.Contains("Dispatch", text);
        Assert.Contains("Units", text);
        Assert.Contains("317", text);
        Assert.Contains("SEAL84", text);
        Assert.Contains("Inspection", text);
        var rejection = Assert.Throws<ConversationRejectedException>(() => Extract(505));
        Assert.Contains("smaller extract", rejection.Message);

        static string Extract(int countRow) {
            using var workbook = new ClosedXML.Excel.XLWorkbook();
            var sheet = workbook.Worksheets.Add("Dispatch");
            sheet.Cell(3, 2).Value = "Units";
            sheet.Cell(countRow, 2).Value = 317;
            workbook.Worksheets.Add("Inspection").Cell(2, 1).Value = "SEAL84";
            using var stream = new MemoryStream();
            workbook.SaveAs(stream);
            return ConversationProjectFiles.ExtractWorkbook("ledger.xlsx", stream.ToArray(), default);
        }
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
        await ClickAsync(cut, "Agents");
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

    [Fact]
    public async Task Private_history_opens_the_owned_session_and_the_authorized_project_context_without_inference() {
        var project = Guid.NewGuid();
        var lifetime = Guid.NewGuid();
        var route = $"/projects?project={project:D}&lifetime={lifetime:D}";
        runtime.Answer = runtime.Answer with { OriginRoute = route };
        var cut = Tools();
        await ClickAsync(cut, "Agents");
        await ClickAsync(cut, "My history");
        await cut.InvokeAsync(() => cut.Find("[data-testid=private-agent-sessions]").Change(runtime.Answer.SessionId.ToString()));
        var link = cut.Find("[data-testid=private-agent-origin]");
        Assert.Equal(route, link.GetAttribute("href"));
        Assert.Equal("_blank", link.GetAttribute("target"));
        await ClickAsync(cut, "Open my original chat");
        Assert.Equal((runtime.First.Id, runtime.Answer.SessionId), Assert.Single(runtime.Opened));
        Assert.Empty(runtime.Calls);
        Assert.Empty(draft);
        Assert.Equal(0, runtime.Posts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Double_dispatch_and_a_second_agent_failure_do_not_repeat_the_first_charge(bool rejected) {
        var cut = Tools();
        runtime.RejectSecond = rejected;
        await ClickAsync(cut, "Agents");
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

    [Fact]
    public async Task Agent_tags_merge_in_the_editor_and_only_save_the_reviewed_range_after_confirmation() {
        var id = runtime.Detail.Summary.ConversationId;
        await seed.SendAsync(new(id, Guid.NewGuid(), "Unrelated later message"));
        runtime.Detail = Assert.IsType<ConversationDetail>(await seed.OpenAsync(id));
        var end = runtime.Detail.Messages[1];
        runtime.DelayFirst().SetResult(new("Přílohy\nKontrola", 20, null));
        runtime.SecondReply = new("PŘÍLOHY\nRozpočet", 12, null);

        Services.AddSingleton<IPrivateConversations>(seed);
        Services.AddSingleton(new ConversationSearchScope(new EphemeralDataProtectionProvider()));
        Services.AddSingleton<IConversationAccounts>(runtime);
        Services.AddCascadingValue(_ => new ConversationTagTools(1, selection => builder => { }));
        RenderFragment<PrivateConversationsPage.ToolContext> tools = context => builder => {
            builder.OpenComponent<PrivateConversationTools>(0);
            builder.AddAttribute(1, nameof(PrivateConversationTools.Context), context);
            builder.CloseComponent();
        };
        Services.AddCascadingValue(_ => tools);
        SetRendererInfo(new RendererInfo("Server", true));
        JSInterop.SetupModule("./_content/CanDoItAll.Collaboration.UI/privateTranscript.js").Mode = JSRuntimeMode.Loose;
        JSInterop.SetupModule("./_content/CanDoItAll.Collaboration.UI/conversationTags.js").Mode = JSRuntimeMode.Loose;
        Services.GetRequiredService<NavigationManager>().NavigateTo($"/conversations?conversationId={id:D}");
        var page = Render<PrivateConversationsPage>();
        var cut = page.FindComponent<PrivateConversationTools>();
        await ClickAsync(cut, "Agents");
        await ClickAsync(cut, "Add to request");
        await cut.InvokeAsync(() => cut.Find("[data-testid=private-agent]").Change(runtime.Second.Id.ToString()));
        await ClickAsync(cut, "Add to request");
        await cut.InvokeAsync(() => cut.Find("[data-testid=private-agent-purpose]").Change(nameof(ConversationPurpose.Tags)));
        await cut.InvokeAsync(() => cut.Find("[data-testid=private-agent-history]").Change("2"));
        await cut.InvokeAsync(() => cut.Find("[data-testid=private-agent-through]").Change(end.MessageId.ToString()));
        await ClickAsync(cut, "Send request to selected agents");
        Assert.Equal(2, runtime.Calls.Count);
        Assert.All(runtime.Calls, call => Assert.DoesNotContain("Unrelated later message", call.Prompt));
        Assert.Empty(page.FindAll("[data-testid=private-tag-save]"));
        await cut.InvokeAsync(() => cut.Find("[data-testid=private-agent-tags-merge]").ClickAsync(new MouseEventArgs()));
        var picker = page.FindComponent<PrivateConversationPicker>().Instance.View.Picker;
        Assert.Equal(end.MessageId, picker.Entry?.MessageId);
        Assert.Equal(2, picker.TagCount);
        var editor = page.FindComponent<TagEditor>();
        Assert.Equal(["Přílohy", "Kontrola", "Rozpočet"], editor.Instance.Value);
        await page.InvokeAsync(() => editor.Instance.ValueChanged.InvokeAsync(["Přílohy", "Rozpočet"]));
        Assert.All(Assert.IsType<ConversationDetail>(await seed.OpenAsync(id)).Messages, message => Assert.Empty(message.Tags));
        await page.InvokeAsync(() => page.Find("[data-testid=private-tag-save]").ClickAsync(new MouseEventArgs()));
        var saved = Assert.IsType<ConversationDetail>(await seed.OpenAsync(id));
        Assert.Equal(3, saved.Messages.Count);
        Assert.All(saved.Messages.Take(2), message => Assert.Equal(new[] { "Přílohy", "Rozpočet" }, message.Tags.Order(StringComparer.Ordinal)));
        Assert.Empty(saved.Messages[2].Tags);
        Assert.Equal(2, runtime.Calls.Count);
        Assert.Equal(0, runtime.Posts);
    }

    [Fact]
    public async Task Task_drafting_limits_sources_and_never_creates_or_posts_before_confirmation() {
        Services.AddSingleton(Microsoft.Extensions.Options.Options.Create(new ConversationDefaults {
            TaskMessages = 1, TaskAgentId = runtime.First.Id
        }));
        var cut = Tools();
        await ClickAsync(cut, "Task");
        await ClickAsync(cut, "Draft with AI");
        var pick = cut.FindComponent<Stub<ConversationProjectPicker>>().Instance.Parameters.Get(item => item.SelectedChanged);
        var project = Assert.Single(await ((IConversationLinks)runtime).SearchAsync(string.Empty));
        await cut.InvokeAsync(() => pick.InvokeAsync(project));
        Assert.Empty(runtime.Calls);
        var pending = runtime.DelayFirst();
        var submit = FindButton(cut, "Generate draft");
        var sent = cut.InvokeAsync(() => submit.InvokeAsync());
        cut.WaitForAssertion(() => Assert.Single(runtime.Calls));
        await cut.InvokeAsync(() => submit.InvokeAsync());
        var call = Assert.Single(runtime.Calls);
        Assert.Contains("Approved text", call.Prompt);
        Assert.DoesNotContain("Older private text", call.Prompt);
        pending.SetResult(new("""{"title":"Check handover","description":"Review the log","acceptanceCriteria":"Sign the register","hours":2}""", 20, null));
        await sent;
        Assert.Contains("Check handover", cut.Markup);
        Assert.Equal(0, runtime.Posts);
        Assert.Empty(runtime.TaskWrites);
        await ClickAsync(cut, "Create task and link");
        var write = Assert.Single(runtime.TaskWrites);
        Assert.Equal("Check handover", write.Request.Title);
        Assert.Equal(TimeSpan.FromHours(2), write.Request.Duration);
        Assert.Contains("Sign the register", write.Details!.Notes);
    }

    [Fact]
    public async Task An_unavailable_task_default_requires_an_explicit_selection_and_manual_entry_is_still_possible() {
        Services.AddSingleton(Microsoft.Extensions.Options.Options.Create(new ConversationDefaults { TaskAgentId = Guid.NewGuid() }));
        var cut = Tools();
        await ClickAsync(cut, "Task");
        await ClickAsync(cut, "Draft with AI");
        Assert.Contains("default task agent is unavailable", cut.Markup);
        Assert.True(cut.Find("[data-testid=private-task-generate]").HasAttribute("disabled"));
        await ClickAsync(cut, "Enter manually");
        Assert.Single(cut.FindAll("[data-testid=private-task-title]"));
        Assert.Empty(runtime.Calls);
        Assert.Empty(runtime.TaskWrites);
    }

    [Fact]
    public void A_task_suggestion_cannot_select_an_ambiguous_sensitive_or_unmentioned_resource() {
        var proposal = ConversationTaskProposal.Parse("""{"title":"Review","assignee":"Marek","startUtc":"2030-02-12T09:00Z"}""");
        var person = new ProjectStructureTaskResourceOption(ProjectStructureTaskResourceKind.Person, Guid.NewGuid(), null,
            "Marek", "Person", string.Empty, false, false);
        Assert.Equal(new DateTime(2030, 2, 12, 9, 0, 0, DateTimeKind.Utc), proposal.Start());
        Assert.Null(proposal.Match("Someone will review.", [person]));
        Assert.Null(proposal.Match("Marekova will review.", [person]));
        Assert.Null(proposal.Match("Marek will review.", [person with { IsSensitive = true }]));
        Assert.Null(proposal.Match("Marek will review.", [person, person with { ResourceId = Guid.NewGuid() }]));
        Assert.Equal(person, proposal.Match("Marek will review.", [person]));
        Assert.Throws<ConversationRejectedException>(() => ConversationTaskProposal.Parse("""{"title":"Review","hours":-1}"""));
        Assert.Throws<ConversationRejectedException>(() => ConversationTaskProposal.Parse("Not a draft"));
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

    private sealed class Runtime : IConversationAgentRuntime, IPrivateConversations, IConversationLinks, IConversationTaskActions, IConversationAccounts {
        public ConversationDetail Detail { get; set; }
        public ConversationAgent First { get; } = new(Guid.NewGuid(), "Editor");
        public ConversationAgent Second { get; } = new(Guid.NewGuid(), "Reviewer");
        public ConversationExcerpt Answer { get; set; }
        public List<(Guid Agent, string Prompt, Guid Operation)> Calls { get; } = [];
        public List<IReadOnlyList<CanDoItAll.AgentFramework.Llm.Abstractions.LlmAttachment>> Files { get; } = [];
        public int CatalogRequests { get; private set; }
        public int Posts { get; private set; }
        public SendConversationMessage? Post { get; private set; }
        public ConversationPerson Reader { get; } = new(Guid.NewGuid(), "Reader");
        public bool RejectSecond { get; set; }
        public ConversationSuggestion? SecondReply { get; set; }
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

        public Task<IReadOnlyList<ConversationExcerpt>> AnswersAsync(Guid agentId, Guid sessionId, CancellationToken token, int? before = null) =>
            Task.FromResult<IReadOnlyList<ConversationExcerpt>>([Answer]);
        public List<(Guid Agent, Guid Session)> Opened { get; } = [];
        public Task OpenOwnAsync(Guid agentId, Guid sessionId, CancellationToken token) {
            Opened.Add((agentId, sessionId));
            return Task.CompletedTask;
        }
        public Task<ConversationPerson> RequireCurrentAsync(CancellationToken token = default) => Task.FromResult(Detail.Members[0].Person);
        public Task<ConversationPerson?> FindAsync(Guid userId, CancellationToken token = default) =>
            Task.FromResult<ConversationPerson?>(Reader.UserId == userId ? Reader : Detail.Members[0].Person);
        Task<IReadOnlyList<ConversationPerson>> IConversationAccounts.SearchAsync(string query, CancellationToken token) =>
            throw new NotSupportedException();

        public Action? BeforeDispatch { get; set; }

        public async Task<ConversationSuggestion> AskAsync(Guid agentId, string prompt, Guid operationId, Func<Task> revalidate, CancellationToken token,
            IReadOnlyList<CanDoItAll.AgentFramework.Llm.Abstractions.LlmAttachment>? attachments = null) {
            BeforeDispatch?.Invoke();
            await revalidate();
            Calls.Add((agentId, prompt, operationId));
            Files.Add(attachments ?? []);
            if (agentId == Second.Id) {
                if (SecondReply is { } reply) {
                    return reply;
                }
                if (RejectSecond) {
                    throw new ConversationRejectedException("Review unavailable.");
                }
                throw new TimeoutException();
            }
            return pending is null ? new("Result", 10, null) : await pending.Task;
        }

        public List<CollaborationMessageWindow> RequestedWindows { get; } = [];
        public int? ChangeMembershipBeforePage { get; set; }

        public Task<ConversationDetail?> OpenAsync(Guid conversationId, CollaborationMessageWindow window = default, CancellationToken token = default) {
            RequestedWindows.Add(window);
            if (RequestedWindows.Count == ChangeMembershipBeforePage) {
                ChangeMembership();
            }
            var entries = window.Direction == CollaborationMessageDirection.Before
                ? Detail.Messages.Where(entry => entry.Sequence < window.Sequence) : Detail.Messages;
            var page = Detail with { Messages = entries.TakeLast(CollaborationMessageWindow.Size).ToArray() };
            return Task.FromResult<ConversationDetail?>(conversationId == Detail.Summary.ConversationId ? page : null);
        }

        public Task<Guid> SendAsync(SendConversationMessage request, CancellationToken token = default) {
            ++Posts;
            Post = request;
            return Task.FromResult(Guid.NewGuid());
        }

        public Task<int> UnreadAsync(CancellationToken token = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<ConversationSummary>> ListAsync(bool archived = false, int offset = 0, CancellationToken token = default) => throw new NotSupportedException();
        public Task<Guid> StartAsync(StartConversation request, CancellationToken token = default) => throw new NotSupportedException();
        public Task ChangeMembershipAsync(ConversationMembershipKey expected, ConversationMembershipChange change, Guid? userId = null,
            Guid? targetMembershipId = null, CancellationToken token = default) => throw new NotSupportedException();
        public Task MarkReadAsync(ConversationMembershipKey expected, Guid messageId, CancellationToken token = default) => throw new NotSupportedException();
        public Task ArchiveAsync(ConversationMembershipKey expected, bool archived, CancellationToken token = default) => throw new NotSupportedException();
        public Task TagAsync(Guid conversationId, Guid messageId, string tag, int count = 1, CancellationToken token = default) => throw new NotSupportedException();
        public Task TagManyAsync(Guid conversationId, Guid messageId, IReadOnlyList<string> tags, int count = 1, CancellationToken token = default) => throw new NotSupportedException();
        public Task<ConversationHitPage> SearchTagsPageAsync(IReadOnlyList<string> tags, ConversationTagMatch match, int offset, CancellationToken token) =>
            throw new NotSupportedException();
        public Task<ConversationChatHitPage> SearchTaggedChatsPageAsync(IReadOnlyList<string> tags, ConversationTagMatch match, int offset, CancellationToken token) =>
            throw new NotSupportedException();
        public Task<bool> CanReadSearchPageAsync(IReadOnlyList<Guid> membershipIds, CancellationToken token) =>
            throw new NotSupportedException();
        public Task<IReadOnlyList<ConversationHit>> SearchAsync(string tag, CancellationToken token = default) => throw new NotSupportedException();
        public Task<ConversationHitPage> SearchPageAsync(string tag, int offset, CancellationToken token = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<string>> SuggestTagsAsync(string prefix, CancellationToken token = default) => throw new NotSupportedException();
        public List<(ConversationTaskRequest Request, ConversationTaskDetails? Details)> TaskWrites { get; } = [];
        private readonly ConversationLink project = new(new(ConversationTargetKind.Project, Guid.NewGuid(), LifetimeId: Guid.NewGuid()), "Depot", "/projects");
        Task<IReadOnlyList<ConversationLink>> IConversationLinks.SearchAsync(string query, CancellationToken token) =>
            Task.FromResult<IReadOnlyList<ConversationLink>>([project]);
        public Task<ConversationLink?> ResolveAsync(ConversationReference reference, CancellationToken token = default) => throw new NotSupportedException();
        public Task<ConversationTaskOptions> OptionsAsync(Guid projectId, Guid lifetimeId, CancellationToken token) =>
            Task.FromResult(new ConversationTaskOptions(new(Guid.NewGuid(), projectId, lifetimeId), "USD", []));
        public Task<ConversationTaskResult> CreateAsync(ConversationTaskRequest request, CancellationToken token = default,
            ConversationTaskDetails? details = null) {
            TaskWrites.Add((request, details));
            return Task.FromResult(new ConversationTaskResult(Guid.NewGuid(), true));
        }
    }
}
