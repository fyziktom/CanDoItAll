using Bunit;
using CanDoItAll.Collaboration.UI;
using CanDoItAll.Components.BaseLib;
using CanDoItAll.Modules.Collaboration;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;

namespace CanDoItAll.Tests.Components.Collaboration;

public sealed class PrivateConversationSurfaceTests : BunitContext {
    public PrivateConversationSurfaceTests() {
        Services.AddCanDoItAllBaseLib();
        JSInterop.Mode = JSRuntimeMode.Loose;
        JSInterop.SetupModule("./_content/CanDoItAll.Collaboration.UI/privateTranscript.js").Mode = JSRuntimeMode.Loose;
        JSInterop.SetupModule("./_content/CanDoItAll.Collaboration.UI/conversationTags.js").Mode = JSRuntimeMode.Loose;
    }

    [Fact]
    public async Task Changing_the_end_of_a_tag_range_retains_the_typed_tag_and_count() {
        var view = Workspace.AgentChat();
        var cut = Render<PrivateConversationsSurface>(parameters => parameters.Add(surface => surface.View, view));
        await cut.InvokeAsync(() => cut.FindAll("[data-testid=private-tag]")[1].ClickAsync(new MouseEventArgs()));
        Assert.Same(view.Detail.Messages[1], view.Picker.Entry);
        cut.Render();
        await cut.InvokeAsync(() => cut.Find("[data-testid=private-tag-name]").Input("Inspection shift"));
        await cut.InvokeAsync(() => cut.Find("[data-testid=private-tag-last-2]").ClickAsync(new MouseEventArgs()));
        var first = view.Detail.Messages[0];
        await cut.InvokeAsync(() => cut.Find("[data-testid=private-tag-end]").Change(first.MessageId.ToString()));
        Assert.Same(first, view.Picker.Entry);
        Assert.Equal("Inspection shift", view.Picker.Tags.Pending);
        Assert.Equal(2, view.Picker.TagCount);
    }

    [Fact]
    public void Tag_drafts_preserve_markers_and_do_not_drop_a_pending_label_at_the_batch_limit() {
        var draft = new ConversationTagDraft();
        Assert.True(draft.Add(["Přílohy", "  PR\u030cI\u0301LOHY ", "C#", "Pro    vedení"]));
        draft.Toggle("marker:flag");
        Assert.Equal(["Přílohy", "C#", "Pro vedení", "marker:flag"], draft.Selected);
        Assert.True(draft.Add(Enumerable.Range(1, ConversationLimits.TagBatch - 4).Select(i => $"item-{i}").ToArray()));
        draft.Pending = "DPH";
        Assert.False(draft.CanSubmit);
        Assert.NotNull(draft.Error);
        Assert.False(draft.Commit());
        Assert.Equal("DPH", draft.Pending);
        draft.Toggle("marker:flag");
        Assert.True(draft.CanSubmit);
        Assert.True(draft.Commit());
        Assert.Empty(draft.Pending);
        Assert.Null(draft.Error);
        Assert.Equal("DPH", draft.Selected[^1]);
    }

    [Fact]
    public async Task Editing_a_tag_search_hides_the_previous_hits_and_pager() {
        var view = new Workspace();
        await view.ShowAsync(ConversationPanel.Search);
        view.Picker.Tags.Add(["Inspection"]);
        view.Picker.AppliedTags = view.Picker.Tags.Selected;
        view.Picker.Searched = true;
        view.Picker.Results = new([new(view.Detail.Summary.ConversationId, view.Detail.Messages[0].MessageId,
            "First chat", "Safety inspection")], true);
        var cut = Render<PrivateConversationsSurface>(parameters => parameters.Add(surface => surface.View, view));
        Assert.Single(cut.FindAll("[data-testid=private-hit]"));
        await cut.InvokeAsync(() => cut.Find("[data-testid=private-search-next]").ClickAsync(new MouseEventArgs()));
        Assert.Equal(CollaborationMessageWindow.Size, view.Picker.HitOffset);
        view.Loading = true;
        cut.Render();
        await cut.InvokeAsync(() => cut.Find("[data-testid=private-search-previous]").ClickAsync(new MouseEventArgs()));
        Assert.Equal(0, view.Picker.HitOffset);
        await cut.InvokeAsync(() => cut.Find("[data-testid=private-search-query]").Input("Different tag"));
        Assert.Empty(cut.FindAll("[data-testid=private-hit]"));
        Assert.Empty(cut.FindAll("[data-testid=private-search-next]"));
    }

    [Fact]
    public void A_link_only_task_message_explains_lost_access_and_removes_the_open_action() {
        var view = new Workspace();
        var entry = new ConversationEntry(Guid.NewGuid(), 20, new(Guid.NewGuid(), "Sender"), string.Empty, DateTimeOffset.UnixEpoch,
            [], new(ConversationTargetKind.Task, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()));
        var cut = Render<PrivateConversationTranscript>(parameters => parameters.Add(item => item.View, view)
            .Add(item => item.Detail, view.Detail with { Messages = [entry] }));
        Assert.Single(cut.FindAll("[data-testid=private-open-link]"));
        Assert.Empty(cut.FindAll("[data-testid=private-link-unavailable]"));

        cut.Render(parameters => parameters.Add(item => item.Detail, view.Detail with { Messages = [entry with { Reference = null }] }));
        Assert.Empty(cut.FindAll("[data-testid=private-open-link]"));
        Assert.Contains("Check your access with the sender", cut.Find("[data-testid=private-link-unavailable]").TextContent);
    }

    [Fact]
    public async Task Message_body_stays_text_and_actions_use_the_original_rendered_entry_and_editor() {
        var view = new Workspace();
        var cut = Render<PrivateConversationsSurface>(parameters => parameters.Add(surface => surface.View, view));
        Assert.Empty(cut.FindAll("script"));
        Assert.Contains("<script>body</script>", cut.Find("[data-testid=private-message]").TextContent);
        Assert.True(cut.Find("[data-testid=private-mark-read]").HasAttribute("disabled"));
        Assert.Empty(cut.FindAll("[data-testid=private-open-link]"));
        await cut.InvokeAsync(() => cut.Find("[data-testid=private-older]").ClickAsync(new MouseEventArgs()));
        Assert.Equal(CollaborationMessageWindow.Before(20), view.Page);
        await cut.InvokeAsync(() => cut.Find("[data-testid=private-newer]").ClickAsync(new MouseEventArgs()));
        Assert.Equal(CollaborationMessageWindow.After(20), view.Page);
        await cut.InvokeAsync(() => cut.Find("[data-testid=private-compose]").Input("Unsent reply"));
        await cut.InvokeAsync(() => cut.Find("[data-testid=private-send]").ClickAsync(new MouseEventArgs()));
        Assert.Same(view.Composer, view.Sent);
        Assert.Equal("Unsent reply", view.Sent!.Body);
        await cut.InvokeAsync(() => cut.Find("[data-testid=private-tag]").ClickAsync(new MouseEventArgs()));
        Assert.Same(Assert.Single(view.Detail.Messages), view.Picker.Entry);
        cut.Render();
        Assert.Single(cut.FindAll("[data-testid=private-picker]"));
        Assert.Equal("Unsent reply", view.Composer.Body);
        foreach (var count in new[] { 1, 2, 3, 5 }) {
            await cut.InvokeAsync(() => cut.Find($"[data-testid=private-tag-last-{count}]").ClickAsync(new MouseEventArgs()));
            Assert.Equal(count, view.Picker.TagCount);
        }
        await cut.InvokeAsync(() => cut.Find("[data-testid=private-tag-name]").Input("Review"));
        await cut.InvokeAsync(() => cut.Find("[data-testid=private-tag-save]").ClickAsync(new MouseEventArgs()));
        Assert.Same(view.Picker, view.Tagged);
        Assert.Equal("Review", view.Tagged!.Tags.Pending);
    }

    [Fact]
    public async Task Topic_chip_searches_the_exact_tag_without_replacing_the_current_draft() {
        var view = new Workspace();
        var cut = Render<PrivateConversationsSurface>(parameters => parameters.Add(surface => surface.View, view));
        await cut.InvokeAsync(() => cut.Find("[data-testid=private-compose]").Input("Local draft"));
        await cut.InvokeAsync(() => cut.Find("[data-testid=private-topic]").ClickAsync(new MouseEventArgs()));
        Assert.Equal(ConversationPanel.Search, view.Picker.Panel);
        Assert.Same(view.Picker, view.Searched);
        Assert.Equal("Release review", Assert.Single(view.Searched!.Tags.Selected));
        Assert.Equal("Local draft", view.Composer.Body);
    }

    [Fact]
    public async Task Switching_link_source_invalidates_a_matching_term_and_preserves_the_original_query() {
        var view = new Workspace();
        await view.ShowAsync(ConversationPanel.Link);
        view.Picker.Query = "Meridian";
        view.Picker.AppliedQuery = "Meridian";
        view.Picker.Searched = true;
        view.Picker.Links = [new(new(ConversationTargetKind.Project, Guid.NewGuid(), LifetimeId: Guid.NewGuid()), "Meridian", "/projects")];
        var cut = Render<PrivateConversationPicker>(parameters => parameters.Add(picker => picker.View, view));
        Assert.Single(cut.FindAll("[data-testid=private-link-result]"));
        await cut.InvokeAsync(() => cut.Find("[data-testid=private-link-source]").Change(nameof(ConversationTargetKind.Contact)));
        Assert.Empty(cut.FindAll("[data-testid=private-link-result]"));
        await cut.InvokeAsync(() => cut.Find("[data-testid=private-link-search]").ClickAsync(new MouseEventArgs()));
        Assert.Equal("contact:Meridian", view.Searched!.SearchQuery);
        Assert.Equal("Meridian", view.Picker.Query);
    }

    [Fact]
    public async Task Attach_closes_the_picker_safely_before_its_parent_reconciles() {
        var view = new Workspace();
        await view.ShowAsync(ConversationPanel.Link);
        var reference = new ConversationReference(ConversationTargetKind.Project, Guid.NewGuid(), LifetimeId: Guid.NewGuid());
        view.Picker.Links = [new(reference, "My project", "/projects")];
        view.Picker.Searched = true;
        var cut = Render<PrivateConversationPicker>(parameters => parameters.Add(picker => picker.View, view));
        await cut.InvokeAsync(() => cut.Find("[data-testid=private-link-result]").ClickAsync(new MouseEventArgs()));
        Assert.Equal(reference, view.Composer.Reference);
        Assert.Equal(ConversationPanel.None, view.Picker.Panel);
        Assert.Empty(cut.FindAll("[data-testid=private-link-result]"));
    }

    [Fact]
    public async Task Direct_and_group_creation_only_admit_the_displayed_recipients() {
        var view = new Workspace();
        var cut = Render<PrivateConversationsSurface>(parameters => parameters.Add(surface => surface.View, view));
        await cut.InvokeAsync(() => cut.Find("[data-testid=private-new]").ClickAsync(new MouseEventArgs()));
        Assert.True(cut.Find("[data-testid=private-create]").HasAttribute("disabled"));
        await cut.InvokeAsync(() => cut.Find("[data-testid=private-directory-user]").ClickAsync(new MouseEventArgs()));
        Assert.False(cut.Find("[data-testid=private-create]").HasAttribute("disabled"));
        await cut.InvokeAsync(() => cut.Find("[data-testid=private-kind]").Change(nameof(ConversationKind.Group)));
        Assert.Empty(view.Picker.Recipients);
        await cut.InvokeAsync(() => cut.Find("[data-testid=private-directory-user]").ClickAsync(new MouseEventArgs()));
        Assert.True(cut.Find("[data-testid=private-create]").HasAttribute("disabled"));
        await cut.InvokeAsync(() => cut.Find("[data-testid=private-subject]").Input("Release planning"));
        await cut.InvokeAsync(() => cut.Find("[data-testid=private-create]").ClickAsync(new MouseEventArgs()));
        Assert.Same(view.Picker, view.Started);
        Assert.Equal("Release planning", view.Started!.Title);
        Assert.Equal("Recipient", Assert.Single(view.Started.Recipients).DisplayName);
    }

    [Fact]
    public async Task An_invitation_with_files_is_opt_in_and_changing_between_namesakes_resets_consent() {
        var view = Workspace.AgentChat();
        await view.ShowAsync(ConversationPanel.Invite);
        var first = new ConversationPerson(Guid.NewGuid(), "Alex Reviewer");
        var second = first with { UserId = Guid.NewGuid() };
        view.Picker.People = [first, second];
        var cut = Render<PrivateConversationPicker>(parameters => parameters.Add(picker => picker.View, view));
        const string history = "[data-testid=private-invite-history]";
        const string people = "[data-testid=private-directory-user]";
        const string scope = "[data-testid=private-invite-scope]";
        Assert.True(cut.Find(history).HasAttribute("disabled"));
        Assert.Contains(first.UserId.ToString("N")[..8], cut.FindAll(people)[0].TextContent);
        Assert.Contains(second.UserId.ToString("N")[..8], cut.FindAll(people)[1].TextContent);
        await cut.InvokeAsync(() => cut.FindAll(people)[0].ClickAsync(new MouseEventArgs()));
        Assert.Contains("after they accept", cut.Find(scope).TextContent);
        await cut.InvokeAsync(() => cut.Find(history).Change(true));
        Assert.Contains("download all chat attachments", cut.Find(scope).TextContent);
        await cut.InvokeAsync(() => cut.FindAll(people)[1].ClickAsync(new MouseEventArgs()));
        Assert.Contains("after they accept", cut.Find(scope).TextContent);
        await cut.InvokeAsync(() => cut.Find("[data-testid=private-invite-confirm]").ClickAsync(new MouseEventArgs()));
        Assert.Equal((ConversationMembershipChange.Invite, second.UserId), view.Change);
        await cut.InvokeAsync(() => cut.Find(history).Change(true));
        await cut.InvokeAsync(() => cut.Find("[data-testid=private-invite-confirm]").ClickAsync(new MouseEventArgs()));
        Assert.Equal((ConversationMembershipChange.InviteWithHistory, second.UserId), view.Change);
    }

    [Fact]
    public async Task Dismiss_during_creation_keeps_the_pending_submission_and_ignores_a_stale_dialog() {
        var view = new Workspace { Saving = true };
        await view.ShowAsync(ConversationPanel.New);
        var pending = view.Picker;
        var cut = Render<PrivateConversationPicker>(parameters => parameters.Add(picker => picker.View, view));
        var dialog = cut.FindComponent<Dialog>().Instance;
        var previous = dialog.OnClose;
        await cut.InvokeAsync(dialog.OnDialogDismissRequested);
        Assert.Same(pending, view.Picker);

        view.Saving = false;
        await view.ShowAsync(ConversationPanel.Link);
        var current = view.Picker;
        await cut.InvokeAsync(() => previous.InvokeAsync());
        Assert.Same(current, view.Picker);
        cut.Render();
        await cut.InvokeAsync(cut.FindComponent<Dialog>().Instance.OnDialogDismissRequested);
        Assert.Equal(ConversationPanel.None, view.Picker.Panel);
    }

    [Fact]
    public async Task Personal_wizard_limits_selection_and_keeps_the_title_and_agents_when_going_back() {
        var view = new Workspace { IsPersonal = true };
        var cut = Render<PrivateConversationsSurface>(parameters => parameters.Add(surface => surface.View, view));
        await cut.InvokeAsync(() => cut.Find("[data-testid=private-new]").ClickAsync(new MouseEventArgs()));
        Assert.True(cut.Find("[data-testid=private-next]").HasAttribute("disabled"));
        Assert.Empty(cut.FindAll("[data-testid=private-kind]"));
        const string choice = "[data-testid=private-agent-choice]";
        for (var index = 0; index < ConversationRound.MaximumAgents; index++) {
            await cut.InvokeAsync(() => cut.FindAll(choice)[index].ClickAsync(new MouseEventArgs()));
        }
        Assert.True(cut.FindAll(choice)[^1].HasAttribute("disabled"));
        const string search = "input[aria-label='Find an agent']";
        await cut.InvokeAsync(() => cut.Find(search).Input("AUDIT"));
        var filtered = Assert.Single(cut.FindAll(choice));
        Assert.Contains("Dana", filtered.TextContent);
        Assert.Equal("true", filtered.GetAttribute("aria-pressed"));
        await cut.InvokeAsync(() => filtered.ClickAsync(new MouseEventArgs()));
        await cut.InvokeAsync(() => cut.Find(search).Input(string.Empty));
        Assert.False(cut.FindAll(choice)[^1].HasAttribute("disabled"));
        await cut.InvokeAsync(() => cut.Find("[data-testid=private-next]").ClickAsync(new MouseEventArgs()));
        Assert.Empty(cut.FindAll("[data-testid=private-directory-query]"));
        Assert.True(cut.Find("[data-testid=private-create]").HasAttribute("disabled"));
        await cut.InvokeAsync(() => cut.Find("[data-testid=private-subject]").Input("Release review"));
        var back = cut.FindAll("[data-testid=private-picker] button").Single(button => button.TextContent.Contains("Back to agents"));
        await cut.InvokeAsync(() => back.ClickAsync(new MouseEventArgs()));
        Assert.Collection(cut.FindAll($"{choice}[aria-pressed=true]"),
            first => Assert.Contains("Alex", first.TextContent),
            second => Assert.Contains("Toni", second.TextContent));
        await cut.InvokeAsync(() => cut.Find("[data-testid=private-next]").ClickAsync(new MouseEventArgs()));
        await cut.InvokeAsync(() => cut.Find("[data-testid=private-create]").ClickAsync(new MouseEventArgs()));
        Assert.Same(view.Picker, view.Started);
        Assert.Equal("Release review", view.Started!.Title);
        Assert.Empty(view.Started.Recipients);
        Assert.True(view.Started.SelectedAgents.SetEquals([view.Cards[0].Id, view.Cards[2].Id]));
    }

    [Fact]
    public async Task Shared_wizard_can_create_a_group_with_one_agent_and_an_invited_person() {
        var view = new Workspace();
        var cut = Render<PrivateConversationsSurface>(parameters => parameters.Add(surface => surface.View, view));
        await cut.InvokeAsync(() => cut.Find("[data-testid=private-new]").ClickAsync(new MouseEventArgs()));
        await cut.InvokeAsync(() => cut.Find("[data-testid=private-kind-agents]").ClickAsync(new MouseEventArgs()));
        await cut.InvokeAsync(() => cut.Find("[data-testid=private-agent-choice]").ClickAsync(new MouseEventArgs()));
        await cut.InvokeAsync(() => cut.Find("[data-testid=private-next]").ClickAsync(new MouseEventArgs()));
        await cut.InvokeAsync(() => cut.Find("[data-testid=private-subject]").Input("Budget"));
        Assert.False(cut.Find("[data-testid=private-create]").HasAttribute("disabled"));
        await cut.InvokeAsync(() => cut.Find("[data-testid=private-directory-user]").ClickAsync(new MouseEventArgs()));
        await cut.InvokeAsync(() => cut.Find("[data-testid=private-create]").ClickAsync(new MouseEventArgs()));
        Assert.Same(view.Picker, view.Started);
        Assert.Equal(ConversationKind.Group, view.Started!.Kind);
        Assert.Equal(view.Cards[0].Id, Assert.Single(view.Started.SelectedAgents));
        Assert.Equal("Recipient", Assert.Single(view.Started.Recipients).DisplayName);
    }

    [Fact]
    public async Task Participants_show_the_authorized_agent_image_and_initials_for_an_agent_outside_my_directory() {
        var view = Workspace.AgentChat();
        var cut = Render<PrivateConversationsSurface>(parameters => parameters.Add(surface => surface.View, view));
        var members = cut.Find("[data-testid=private-members]");
        Assert.Contains("4 participants", members.TextContent);
        await cut.InvokeAsync(() => members.ClickAsync(new MouseEventArgs()));
        Assert.Contains("Owner", cut.Find("[data-testid=private-member]").TextContent);
        Assert.Collection(cut.FindAll("[data-testid=private-agent-member]"),
            mine => {
                Assert.Contains("Added by you", mine.TextContent);
                Assert.Equal(view.Cards[0].AvatarUrl, mine.QuerySelector("img")?.GetAttribute("src"));
            },
            theirs => {
                Assert.Contains("Observer", theirs.TextContent);
                Assert.Contains("CS", theirs.TextContent);
                Assert.Null(theirs.QuerySelector("img"));
            });
    }

    [Fact]
    public void Agent_replies_show_the_agent_name_and_badge_and_never_execute_message_markup() {
        var view = Workspace.AgentChat();
        var cut = Render<PrivateConversationsSurface>(parameters => parameters.Add(surface => surface.View, view));
        Assert.Contains("You", cut.Find("[data-author-kind=person] header").TextContent);
        var reply = cut.Find("[data-author-kind=agent]");
        Assert.Equal(view.Cards[0].Id.ToString("D"), reply.GetAttribute("data-agent-id"));
        Assert.Contains("incoming", reply.ClassList);
        Assert.Contains("Alex", reply.TextContent);
        Assert.Contains("AI", reply.TextContent);
        Assert.Contains("<script>reply</script>", reply.TextContent);
        Assert.Null(reply.QuerySelector("script"));
    }

    [Fact]
    public async Task Ask_preview_can_use_an_earlier_upload_without_including_recent_text() {
        var view = Workspace.AgentChat();
        var cut = Render<PrivateConversationsSurface>(parameters => parameters.Add(surface => surface.View, view));
        await cut.InvokeAsync(() => cut.Find("[data-testid=private-compose]").Input("Check batch."));
        await cut.InvokeAsync(() => cut.Find("[data-testid=private-ask]").ClickAsync(new MouseEventArgs()));
        await cut.InvokeAsync(() => cut.Find("[data-testid=private-ask-earlier]").ClickAsync(new MouseEventArgs()));
        Assert.DoesNotContain("earlier.xlsx", cut.Find("[data-testid=private-ask-preview]").TextContent);
        await cut.InvokeAsync(() => cut.Find("[data-testid=private-ask-file]").Change(true));
        await cut.InvokeAsync(() => cut.Find("[data-testid=private-ask-count]").Change("0"));
        var preview = cut.Find("[data-testid=private-ask-preview]").TextContent;
        Assert.Contains("Check batch.", preview);
        Assert.Contains("earlier.xlsx", preview);
        Assert.DoesNotContain("reply", preview);
        Assert.Contains("Cells from the workbook", cut.Find("[data-testid=private-ask-extract]").OuterHtml);
        Assert.Contains("0 quoted · 1 file", cut.Find("[data-testid=private-picker]").TextContent);
        Assert.DoesNotContain("1 files", cut.Find("[data-testid=private-picker]").TextContent);
        Assert.Single(view.Picker.Round!.ContextIds);
        await cut.InvokeAsync(() => cut.Find("[data-testid=private-ask-file]").Change(false));
        Assert.Equal("Check batch.", cut.Find("[data-testid=private-ask-preview]").TextContent);
        Assert.Empty(view.Picker.Round!.ContextIds);
        Assert.Null(view.Confirmed);
    }

    [Fact]
    public async Task Ask_preview_only_offers_my_agents_and_requires_confirmation_before_sharing_the_draft() {
        var view = Workspace.AgentChat();
        var cut = Render<PrivateConversationsSurface>(parameters => parameters.Add(surface => surface.View, view));
        Assert.True(cut.Find("[data-testid=private-ask]").HasAttribute("disabled"));
        const string question = "Check this claim.";
        await cut.InvokeAsync(() => cut.Find("[data-testid=private-compose]").Input(question));
        await cut.InvokeAsync(() => cut.Find("[data-testid=private-ask]").ClickAsync(new MouseEventArgs()));
        var review = ConversationRound.Review(view.Detail, view.Composer.SubmissionId, question);
        Assert.Equal(review.Prompt, cut.Find("[data-testid=private-ask-preview]").TextContent);
        var toggle = Assert.Single(cut.FindAll("[data-testid=private-picker] button[aria-pressed]"));
        Assert.Contains("Alex", toggle.TextContent);
        await cut.InvokeAsync(() => toggle.ClickAsync(new MouseEventArgs()));
        Assert.True(cut.Find("[data-testid=private-ask-confirm]").HasAttribute("disabled"));
        await cut.InvokeAsync(() => cut.Find("[data-testid=private-ask-cancel]").ClickAsync(new MouseEventArgs()));
        Assert.Equal(ConversationPanel.None, view.Picker.Panel);
        Assert.Null(view.Confirmed);
        Assert.Null(view.Sent);
        Assert.Equal(question, view.Composer.Body);
        cut.Render();
        await cut.InvokeAsync(() => cut.Find("[data-testid=private-ask]").ClickAsync(new MouseEventArgs()));
        await cut.InvokeAsync(() => cut.Find("[data-testid=private-ask-confirm]").ClickAsync(new MouseEventArgs()));
        Assert.Same(view.Picker, view.Confirmed);
        Assert.Equal(view.Cards[0].Id, Assert.Single(view.Confirmed!.SelectedAgents));
        Assert.Equal(review.Prompt, view.Confirmed.Round!.Prompt);
    }

    private sealed class Workspace : IPrivateConversationsView {
        public ConversationPerson Actor { get; } = new(Guid.NewGuid(), "Author");
        public IReadOnlyList<ConversationSummary> Items => [Detail.Summary];
        public ConversationSummary? Invitation => null;
        public ConversationDetail Detail { get; private set; }
        public Guid? Anchor => null;
        public long JumpVersion => 0;
        public ConversationPosition? Position => null;
        public void Remember(Guid membershipId, Guid? messageId, double offset) => throw new NotSupportedException();
        public ConversationComposer Composer { get; }
        public bool IsPersonal { get; init; }
        public ConversationPicker? Confirmed { get; private set; }
        public ConversationAgentCard[] Cards { get; } = [
            new(Guid.NewGuid(), "Alex", "/images/alex.png", "Planner"),
            new(Guid.NewGuid(), "Dana", null, "Audit"),
            new(Guid.NewGuid(), "Toni", null, "Analysis"),
            new(Guid.NewGuid(), "Morgan", null, "Review")
        ];
        public ConversationPicker Picker { get; private set; } = new(ConversationPanel.None);
        public bool Archived => false;
        public int Offset => 0;
        public bool Loading { get; set; }
        public bool Saving { get; set; }
        public bool Dirty => Composer.IsDirty;
        public string? Error => null;
        public ConversationComposer? Sent { get; private set; }
        public ConversationPicker? Started { get; private set; }
        public ConversationPicker? Searched { get; private set; }
        public ConversationPicker? Tagged { get; private set; }
        public (ConversationMembershipChange Action, Guid User) Change { get; private set; }
        public CollaborationMessageWindow Page { get; private set; }

        public Workspace() {
            var summary = new ConversationSummary(Guid.NewGuid(), ConversationKind.Direct, "Sample", ConversationMembership.Active,
                false, false, 1, DateTimeOffset.UnixEpoch, Guid.NewGuid());
            Detail = new(summary, [], [new(Guid.NewGuid(), 20, Actor, "<script>body</script>", DateTimeOffset.UnixEpoch, ["Release review"], null)], true, true);
            Composer = new(summary.MembershipId);
        }

        public static Workspace AgentChat() {
            var view = new Workspace();
            var actor = view.Actor;
            var peer = new ConversationPerson(Guid.NewGuid(), "Observer");
            var card = view.Cards[0];
            var summary = view.Detail.Summary with { Kind = ConversationKind.Group, IsOwner = true };
            var response = new ConversationEntry(Guid.NewGuid(), 21, new(actor.UserId, card.Name), "<script>reply</script>",
                DateTimeOffset.UnixEpoch, [], AgentId: card.Id);
            view.Detail = new(summary, [new(actor, ConversationMembership.Active, true), new(peer, ConversationMembership.Active, false)],
                [.. view.Detail.Messages, response], true, false) {
                Agents = [new(card.Id, card.Name, actor.UserId), new(Guid.NewGuid(), "Casey Smith", peer.UserId)]
            };
            return view;
        }

        public Task EarlierFilesAsync(ConversationPicker picker) {
            picker.EarlierFiles.Add(new(Guid.NewGuid(), 1, "Pat", "earlier.xlsx"));
            picker.FilesBefore = null;
            return Task.CompletedTask;
        }

        public Task ReviewRoundAsync(ConversationPicker picker, int quoteLimit, Guid? toggleFile = null) {
            if (toggleFile.HasValue) {
                picker.Evidence = picker.Evidence.Count == 0
                    ? [new(new(toggleFile.Value, "earlier.xlsx", "reviewed", null), "Cells from the workbook", null)] : [];
            }
            picker.Round = ConversationRound.Review(Detail, Composer.SubmissionId, Composer.Body!, quoteLimit,
                picker.Evidence.Select(item => item.Asset).ToArray(), picker.EarlierFiles);
            return Task.CompletedTask;
        }

        public Task ConfirmAgentsAsync(ConversationPicker picker) {
            Confirmed = picker;
            return Task.CompletedTask;
        }

        public Task PageAsync(ConversationDetail detail, CollaborationMessageWindow window) {
            Assert.Same(Detail, detail);
            Page = window;
            return Task.CompletedTask;
        }

        public Task ShowAsync(ConversationPanel panel, ConversationEntry? entry = null) {
            Picker = new(panel, entry) { People = [new(Guid.NewGuid(), "Recipient")], Agents = Cards };
            if (panel == ConversationPanel.New && IsPersonal) {
                Picker.Step = AgentWizardStep.Choose;
                Picker.Kind = ConversationKind.Group;
            }
            if (panel == ConversationPanel.Ask) {
                Picker.SelectedAgents.UnionWith(Detail.Agents.Where(agent => agent.SponsorId == Actor.UserId).Select(agent => agent.Id));
                Picker.Round = ConversationRound.Review(Detail, Composer.SubmissionId, Composer.Body!);
                Picker.FilesBefore = Detail.HasOlder ? Detail.Messages.First().Sequence : null;
            }
            return Task.CompletedTask;
        }

        public Task StartAsync(ConversationPicker picker) {
            Started = picker;
            return Task.CompletedTask;
        }

        public Task SendAsync(ConversationComposer composer) {
            Sent = composer;
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<string>> SuggestTagsAsync(string prefix, CancellationToken token) =>
            Task.FromResult<IReadOnlyList<string>>([]);

        public Task TagAsync(ConversationPicker picker) {
            Tagged = picker;
            return Task.CompletedTask;
        }

        public Task RefreshAsync() => throw new NotSupportedException();
        public Task SelectAsync(Guid? conversationId, Guid? messageId = null) => throw new NotSupportedException();
        public Task ListAsync(bool archived, int offset) => throw new NotSupportedException();
        public Task FindAsync(ConversationPicker picker, int hitOffset = 0) {
            Searched = picker;
            picker.HitOffset = hitOffset;
            return Task.CompletedTask;
        }

        public Task ChangeAsync(ConversationSummary summary, ConversationMembershipChange change, Guid? userId = null, Guid? targetMembershipId = null) {
            Assert.Equal(Detail.Summary, summary);
            Change = (change, userId ?? throw new ArgumentNullException(nameof(userId)));
            return Task.CompletedTask;
        }
        public Task MarkReadAsync(ConversationDetail detail) => throw new NotSupportedException();
        public Task ArchiveAsync(ConversationSummary summary) => throw new NotSupportedException();
        public Task OpenLinkAsync(ConversationEntry entry) => throw new NotSupportedException();
        public void Discard(ConversationComposer composer) => throw new NotSupportedException();
    }
}
