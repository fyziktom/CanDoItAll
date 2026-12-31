using Bunit;
using CanDoItAll.Collaboration.UI;
using CanDoItAll.Collaboration.UiSandbox;
using CanDoItAll.Components.BaseLib;
using CanDoItAll.Modules.Collaboration;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;

namespace CanDoItAll.Tests.Components.Collaboration;

public sealed class CollaborationSurfaceTests : BunitContext {
    public CollaborationSurfaceTests() {
        Services.AddCanDoItAllBaseLib();
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    [Theory]
    [InlineData(CollaborationScenario.Loading, "loading")]
    [InlineData(CollaborationScenario.Empty, "ready")]
    [InlineData(CollaborationScenario.FailedLoad, "failed")]
    [InlineData(CollaborationScenario.StaleRefresh, "stale")]
    [InlineData(CollaborationScenario.MissingThread, "ready")]
    [InlineData(CollaborationScenario.LongTranscript, "ready")]
    public void Real_children_render_reachable_scenario_states(CollaborationScenario scenario, string phase) {
        using var view = new CollaborationScenarioWorkspace(scenario, () => { });
        var cut = Render<CollaborationWorkspaceSurface>(parameters => parameters.Add(item => item.View, view));
        Assert.Equal(phase, cut.Find("[data-testid=collaboration-workspace]").GetAttribute("data-phase"));
        Assert.Single(cut.FindComponents<ListDetailShell>());
        Assert.Single(cut.FindComponents<Tabs>());
        if (scenario == CollaborationScenario.MissingThread) {
            Assert.Contains("Thread not found", cut.Markup);
        }
        if (scenario == CollaborationScenario.LongTranscript) {
            Assert.Equal(CollaborationMessageWindow.Size, cut.FindAll("[data-testid=collaboration-thread-message-item]").Count);
            Assert.Contains("Messages 251–300 of 300", cut.Markup);
            Assert.Empty(cut.FindAll("script"));
            Assert.Contains("&lt;script&gt;", cut.Markup);
        }
        if (scenario is CollaborationScenario.Loading or CollaborationScenario.FailedLoad) {
            Assert.DoesNotContain("Inbox is empty", cut.Markup);
        }
    }

    [Fact]
    public async Task Discussion_keeps_sender_time_message_kind_and_accessible_controls_together() {
        var cut = Render<CanDoItAll.Collaboration.UiSandbox.Components.Home>();
        var history = cut.Find("[data-testid=collaboration-transcript]");
        Assert.Equal("Message history", history.GetAttribute("aria-label"));
        Assert.Equal("0", history.GetAttribute("tabindex"));
        Assert.Equal("Message kind", cut.Find("[data-testid=collaboration-reply-kind]").GetAttribute("aria-label"));
        Assert.Equal("Reply", cut.Find("[data-testid=collaboration-reply-message]").GetAttribute("aria-label"));
        Assert.Equal("false", cut.Find("[data-testid=collaboration-filter-unread]").GetAttribute("aria-pressed"));
        var initials = cut.FindComponents<Avatar>().Select(avatar => avatar.Instance.FallbackText).Distinct().ToArray();
        Assert.Equal(new string?[] { "AM", "EN", "Lo" }, initials);
        Assert.Empty(cut.FindAll("article img"));
        var thread = cut.FindComponent<CollaborationWorkspaceSurface>().Instance.View.Workspace!.SelectedThread!;
        var days = thread.Messages.Select(message => message.CreatedAtUtc.LocalDateTime.Date).Distinct().Count();
        Assert.Equal(days, cut.FindAll("[data-testid=collaboration-day]").Count);
        Assert.DoesNotContain("Messages 1–8 of 8", cut.Markup);
        Assert.True(cut.Find("[data-latest]").HasAttribute("hidden"));
        Assert.All(cut.FindAll("article time"), time => {
            Assert.False(string.IsNullOrWhiteSpace(time.GetAttribute("title")));
            Assert.Equal(time.GetAttribute("title"), time.GetAttribute("aria-label"));
        });

        await cut.InvokeAsync(() => cut.Find("[data-testid=collaboration-filter-unread]").ClickAsync(new MouseEventArgs()));
        Assert.Equal("true", cut.Find("[data-testid=collaboration-filter-unread]").GetAttribute("aria-pressed"));
        await cut.InvokeAsync(() => cut.FindAll("[data-testid=collaboration-inbox-item] button")
            .Single(button => button.TextContent.Contains("Approval needed", StringComparison.Ordinal)).ClickAsync(new MouseEventArgs()));
        var message = cut.Find("article[data-testid=collaboration-thread-message-item]");
        Assert.Contains("Local operator", message.TextContent);
        Assert.Contains("Escalation", message.TextContent);
        Assert.NotNull(message.QuerySelector("time[datetime]"));
    }

    [Fact]
    public async Task Participant_cards_use_the_recorded_contributors_and_close_on_selection_change() {
        var cut = Render<CanDoItAll.Collaboration.UiSandbox.Components.Home>();
        var view = cut.FindComponent<CollaborationWorkspaceSurface>().Instance.View;
        await cut.InvokeAsync(() => cut.Find("[data-testid=collaboration-participants]").ClickAsync(new MouseEventArgs()));
        var dialog = cut.Find("[data-testid=collaboration-participants-dialog]");
        Assert.Equal(3, cut.FindAll("[data-testid=collaboration-participant]").Count);
        Assert.Contains("Eva Nováková", dialog.TextContent);
        Assert.Contains("QA", dialog.TextContent);
        Assert.DoesNotContain("local-user", dialog.TextContent);
        Assert.Empty(dialog.QuerySelectorAll("img"));
        await cut.InvokeAsync(() => view.SelectAsync(view.Workspace!.Threads[1].ThreadId));
        Assert.Empty(cut.FindAll("[data-testid=collaboration-participants-dialog]"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Chat_navigation_requires_the_host_grant_and_does_not_post_a_message(bool allowed) {
        using var view = new CollaborationScenarioWorkspace(CollaborationScenario.Representative, () => { });
        var before = view.Workspace;
        var cut = Render<CollaborationWorkspaceSurface>(parameters => parameters.Add(item => item.View, view)
            .Add(item => item.Chats, allowed ? new CollaborationChatLinks("/conversations", "/conversations?new=agents") : null));
        await cut.InvokeAsync(() => cut.Find("[data-testid=collaboration-create-toggle]").ClickAsync(new MouseEventArgs()));
        if (allowed) {
            Assert.Equal("/conversations", cut.Find("[data-testid=collaboration-conversations]").GetAttribute("href"));
            Assert.Equal("/conversations?new=agents", cut.Find("[data-testid=collaboration-new-chat]").GetAttribute("href"));
            Assert.Equal("/conversations?new=agents", cut.Find("[data-testid=collaboration-start-chat]").GetAttribute("href"));
        } else {
            Assert.Empty(cut.FindAll("[data-testid=collaboration-conversations], [data-testid=collaboration-new-chat], [data-testid=collaboration-start-chat]"));
        }
        Assert.Same(before, view.Workspace);
        Assert.Equal(CollaborationDraftStatus.Clean, view.DraftStatus);
    }

    [Fact]
    public void Shared_process_context_json_collapses_without_hiding_the_decision_or_user_content() {
        using var view = new CollaborationScenarioWorkspace(CollaborationScenario.ProcessApproval, () => { });
        var original = view.Workspace!.SelectedThread!;
        var cut = Render<CollaborationTranscript>(parameters => parameters.Add(item => item.View, view).Add(item => item.Thread, original));
        var details = cut.Find("[data-testid=collaboration-project-context]");
        Assert.False(details.HasAttribute("open"));
        Assert.Contains("NodeTitle", details.TextContent);
        Assert.Empty(cut.FindAll("script"));
        Assert.Contains("Approver: Release lead", cut.Markup);
        var userPost = original.Messages[0] with { AuthorKind = CollaborationMessageAuthorKind.User };
        cut.Render(parameters => parameters.Add(item => item.Thread, original with { Messages = [userPost] }));
        Assert.Empty(cut.FindAll("[data-testid=collaboration-project-context]"));
        Assert.Equal(userPost.Body, cut.Find("article p").TextContent);
    }

    [Fact]
    public async Task Paging_both_ways_limits_rendered_messages_and_preserves_the_reply() {
        var cut = Render<CanDoItAll.Collaboration.UiSandbox.Components.Home>();
        await cut.InvokeAsync(() => cut.Find("[data-testid=collaboration-scenario]").Change(nameof(CollaborationScenario.LongTranscript)));
        var view = cut.FindComponent<CollaborationWorkspaceSurface>().Instance.View;
        var draft = view.Reply;
        await cut.InvokeAsync(() => cut.Find("[data-testid=collaboration-reply-message]").Input("Reply in progress"));
        for (var page = 0; page < 5; ++page) {
            await ClickAsync("collaboration-history-older");
        }
        Assert.Empty(cut.FindAll("[data-testid=collaboration-history-older]"));
        Assert.True(cut.Find("[data-testid=collaboration-mark-read]").HasAttribute("disabled"));
        Assert.Equal("Mark all as read", cut.Find("[data-testid=collaboration-mark-read]").GetAttribute("aria-label"));
        AssertRange(1, CollaborationHistory.VisibleHistoryLimit);
        await ClickAsync("collaboration-refresh");
        AssertRange(1, CollaborationHistory.VisibleHistoryLimit);
        await ClickAsync("collaboration-history-newer");
        AssertRange(51, CollaborationHistory.VisibleHistoryLimit);
        Assert.Empty(cut.FindAll("[data-testid=collaboration-history-newer]"));
        Assert.False(cut.Find("[data-testid=collaboration-mark-read]").HasAttribute("disabled"));
        await ClickAsync("collaboration-history-older");
        await ClickAsync("collaboration-history-latest");
        AssertRange(251, CollaborationMessageWindow.Size);
        Assert.Same(draft, view.Reply);
        Assert.Equal("Reply in progress", draft.Model.MessageBody);
        Assert.True(view.Workspace!.SelectedThread!.IsUnread);

        Task ClickAsync(string testId) => cut.InvokeAsync(() => cut.Find($"[data-testid={testId}]").ClickAsync(new MouseEventArgs()));

        void AssertRange(int first, int count) {
            var rows = cut.FindAll("[data-testid=collaboration-thread-message-item]");
            Assert.Equal(Enumerable.Range(first, count).Select(index => index.ToString()), rows.Select(row => row.GetAttribute("data-sequence")));
            Assert.Equal(count, rows.Select(row => row.GetAttribute("data-message-id")).Distinct().Count());
        }
    }

    [Fact]
    public async Task Delayed_history_failure_keeps_the_transcript_and_supports_retry() {
        var cut = Render<CanDoItAll.Collaboration.UiSandbox.Components.Home>();
        await cut.InvokeAsync(() => cut.Find("[data-testid=collaboration-scenario]").Change(nameof(CollaborationScenario.DelayedHistory)));
        var view = cut.FindComponent<CollaborationWorkspaceSurface>().Instance.View;
        var initial = view.Workspace!.SelectedThread;

        await RequestPageAsync();
        Assert.Same(initial, view.Workspace.SelectedThread);
        Assert.Contains("page load failed", cut.Find("[data-testid=collaboration-history-error]").TextContent);
        await RequestPageAsync();
        Assert.Empty(cut.FindAll("[data-testid=collaboration-history-error]"));
        Assert.Equal(2 * CollaborationMessageWindow.Size, view.Workspace.SelectedThread!.Messages.Count);

        async Task RequestPageAsync() {
            var pending = cut.InvokeAsync(() => cut.Find("[data-testid=collaboration-history-older]").ClickAsync(new MouseEventArgs()));
            cut.WaitForAssertion(() => Assert.True(cut.Find("[data-testid=collaboration-history-older]").HasAttribute("disabled")));
            Assert.True(cut.Find("[data-testid=collaboration-history-latest]").HasAttribute("disabled"));
            Assert.Equal(CollaborationReadState.Ready, view.ReadState);
            await cut.InvokeAsync(() => cut.Find("[data-testid=collaboration-complete-pending]").ClickAsync(new MouseEventArgs()));
            await pending;
        }
    }

    [Fact]
    public async Task Closed_thread_allows_review_navigation_and_discard_but_no_reply() {
        var cut = Render<CanDoItAll.Collaboration.UiSandbox.Components.Home>();
        await cut.InvokeAsync(() => cut.Find("[data-testid=collaboration-scenario]").Change(nameof(CollaborationScenario.ClosedThread)));
        var view = cut.FindComponent<CollaborationWorkspaceSurface>().Instance.View;
        Assert.Contains("This thread is closed", cut.Markup);
        Assert.True(cut.Find("[data-testid=collaboration-reply-kind]").HasAttribute("disabled"));
        Assert.True(cut.Find("[data-testid=collaboration-reply-message]").HasAttribute("readonly"));
        Assert.True(cut.Find("[data-testid=collaboration-reply-submit]").HasAttribute("disabled"));
        Assert.False(cut.Find("[data-testid=collaboration-reply-form] fieldset").HasAttribute("disabled"));
        await cut.InvokeAsync(() => cut.Find("[data-testid=collaboration-reply-form]").SubmitAsync());
        Assert.Single(view.Workspace!.SelectedThread!.Messages);
        Assert.Equal("Unsent reply", view.Reply.Model.MessageBody);
        await cut.InvokeAsync(() => cut.Find("[data-testid=collaboration-open-context]").ClickAsync(new MouseEventArgs()));
        Assert.Contains("/scheduler", cut.Find("[data-testid=collaboration-sandbox-navigation]").TextContent);
        await cut.InvokeAsync(() => cut.FindAll("[data-testid=collaboration-reply-form] button")
            .Single(button => button.TextContent.Trim() == "Clear").ClickAsync(new MouseEventArgs()));
        Assert.Empty(view.Reply.Model.MessageBody);
        Assert.Equal(CollaborationDraftStatus.Clean, view.DraftStatus);
    }

    [Fact]
    public async Task Both_forms_validate_required_and_bounded_fields_through_real_edit_forms() {
        var cut = Render<CanDoItAll.Collaboration.UiSandbox.Components.Home>();
        await cut.InvokeAsync(() => cut.Find("[data-testid=collaboration-scenario]").Change(nameof(CollaborationScenario.InvalidDraft)));
        var view = cut.FindComponent<CollaborationWorkspaceSurface>().Instance.View;
        await cut.InvokeAsync(() => cut.Find("[data-testid=collaboration-create-toggle]").ClickAsync(new MouseEventArgs()));
        await cut.InvokeAsync(() => cut.Find("[data-testid=collaboration-create-form]").SubmitAsync());
        Assert.Contains("The Subject field is required.", cut.Markup);
        Assert.Contains("The MessageBody field is required.", cut.Markup);
        await cut.InvokeAsync(() => cut.Find("[data-testid=collaboration-thread-subject]").Input(new string('a', 241)));
        await cut.InvokeAsync(() => cut.Find("[data-testid=collaboration-create-form]").SubmitAsync());
        var context = view.NewThread.Context;
        Assert.NotEmpty(context.GetValidationMessages(context.Field(nameof(CollaborationThreadEditorModel.Subject))));
        Assert.NotEmpty(context.GetValidationMessages(context.Field(nameof(CollaborationThreadEditorModel.MessageBody))));
        await cut.InvokeAsync(() => {
            cut.Find("[data-testid=collaboration-thread-subject]").Input("Review request");
            cut.Find("[data-testid=collaboration-thread-message]").Input("Please review.");
        });
        await cut.InvokeAsync(() => cut.Find("[data-testid=collaboration-create-form]").SubmitAsync());
        await cut.InvokeAsync(() => {
            cut.Find("[data-testid=collaboration-thread-context-label]").Input(new string('b', 201));
            cut.Find("[data-testid=collaboration-thread-context-route]").Input(new string('c', 501));
        });
        await cut.InvokeAsync(() => cut.Find("[data-testid=collaboration-create-form]").SubmitAsync());
        Assert.NotEmpty(context.GetValidationMessages(context.Field(nameof(CollaborationThreadEditorModel.ContextLabel))));
        Assert.NotEmpty(context.GetValidationMessages(context.Field(nameof(CollaborationThreadEditorModel.ContextRoute))));
        Assert.Equal(2, cut.FindAll("[data-testid=collaboration-create-form] .validation-message").Count);
        await cut.InvokeAsync(() => cut.Find("[data-testid=collaboration-keep]").ClickAsync(new MouseEventArgs()));
        await cut.InvokeAsync(() => cut.Find("[data-testid=collaboration-reply-form]").SubmitAsync());
        Assert.Contains("The MessageBody field is required.", cut.Find("[data-testid=collaboration-reply-form]").TextContent);
        var invalidContext = view.Reply.Context;
        Assert.NotEmpty(invalidContext.GetValidationMessages());
        await cut.InvokeAsync(() => cut.FindAll("[data-testid=collaboration-reply-form] button")
            .Single(button => button.TextContent.Trim() == "Clear").ClickAsync(new MouseEventArgs()));
        Assert.NotSame(invalidContext, view.Reply.Context);
        Assert.Empty(view.Reply.Context.GetValidationMessages());
        Assert.DoesNotContain("The MessageBody field is required.", cut.Find("[data-testid=collaboration-reply-form]").TextContent);
        Assert.All(cut.FindAll("[data-testid=collaboration-reply-form] .validation-message"),
            message => Assert.True(string.IsNullOrWhiteSpace(message.TextContent), message.TextContent));
        Assert.False(view.Reply.Context.IsModified());
        Assert.Equal(3, view.Workspace!.Threads.Count);
    }

    [Fact]
    public async Task Create_validation_and_edit_context_survive_section_unmount_and_return() {
        var cut = Render<CanDoItAll.Collaboration.UiSandbox.Components.Home>();
        var surface = cut.FindComponent<CollaborationWorkspaceSurface>();
        var view = surface.Instance.View;
        await cut.InvokeAsync(() => cut.Find("[data-testid=collaboration-create-toggle]").ClickAsync(new MouseEventArgs()));
        await cut.InvokeAsync(() => cut.Find("[data-testid=collaboration-create-form]").SubmitAsync());
        var draft = view.NewThread;
        var messages = draft.Context.GetValidationMessages().ToArray();
        Assert.NotEmpty(messages);
        await cut.InvokeAsync(() => cut.Find("[data-testid=collaboration-keep]").ClickAsync(new MouseEventArgs()));
        Assert.Empty(cut.FindAll("[data-testid=collaboration-thread-subject]"));
        await cut.InvokeAsync(() => view.SetSectionAsync(CollaborationSection.Threads));
        await cut.InvokeAsync(() => view.SetSectionAsync(CollaborationSection.Inbox));
        await cut.InvokeAsync(() => cut.Find("[data-testid=collaboration-create-toggle]").ClickAsync(new MouseEventArgs()));
        Assert.Same(draft, view.NewThread);
        Assert.Equal(messages, draft.Context.GetValidationMessages());
        Assert.Contains("The Subject field is required.", cut.Markup);
    }

    [Fact]
    public async Task Admitted_save_disables_only_its_form_and_enter_plus_click_cannot_duplicate_it() {
        var cut = Render<CanDoItAll.Collaboration.UiSandbox.Components.Home>();
        await cut.InvokeAsync(() => cut.Find("[data-testid=collaboration-scenario]").Change(nameof(CollaborationScenario.AdmittedSave)));
        var view = cut.FindComponent<CollaborationWorkspaceSurface>().Instance.View;
        var before = view.Workspace!.Threads.Count;
        await OpenReviewAsync(cut);
        var submit = cut.InvokeAsync(() => cut.Find("[data-testid=collaboration-create-form]").SubmitAsync());
        cut.WaitForAssertion(() => Assert.True(cut.Find("[data-testid=collaboration-create-form] fieldset").HasAttribute("disabled")));
        Assert.False(cut.Find("[data-testid=collaboration-reply-form] fieldset").HasAttribute("disabled"));
        await cut.InvokeAsync(() => cut.Find("[data-testid=collaboration-create-form]").SubmitAsync());
        await cut.InvokeAsync(() => cut.Find("[data-testid=collaboration-complete-pending]").ClickAsync(new MouseEventArgs()));
        await submit;
        Assert.Equal(before + 1, view.Workspace!.Threads.Count);
    }

    [Fact]
    public async Task Committed_warning_refresh_reconciles_once_and_owner_refusal_preserves_text() {
        var cut = Render<CanDoItAll.Collaboration.UiSandbox.Components.Home>();
        await cut.InvokeAsync(() => cut.Find("[data-testid=collaboration-scenario]").Change(nameof(CollaborationScenario.SavedWithRefreshWarning)));
        var view = cut.FindComponent<CollaborationWorkspaceSurface>().Instance.View;
        await OpenReviewAsync(cut);
        await cut.InvokeAsync(() => cut.Find("[data-testid=collaboration-create-form]").SubmitAsync());
        Assert.Contains("Saved successfully", cut.Markup);
        Assert.NotNull(view.NewThread.SavedThreadId);
        await cut.InvokeAsync(() => cut.Find("[data-testid=collaboration-refresh]").ClickAsync(new MouseEventArgs()));
        Assert.Equal(4, view.Workspace!.Threads.Count);
        await cut.InvokeAsync(() => cut.Find("[data-testid=collaboration-scenario]").Change(nameof(CollaborationScenario.OwnerRefusal)));
        view = cut.FindComponent<CollaborationWorkspaceSurface>().Instance.View;
        var draft = view.NewThread;
        await OpenReviewAsync(cut);
        await cut.InvokeAsync(() => cut.Find("[data-testid=collaboration-create-form]").SubmitAsync());
        Assert.Same(draft, view.NewThread);
        Assert.Equal("Draft collaboration item", draft.Model.Subject);
        Assert.Contains("owner refused", cut.Find("[data-testid=collaboration-create-error]").TextContent);
    }

    private static async Task OpenReviewAsync(IRenderedComponent<CanDoItAll.Collaboration.UiSandbox.Components.Home> cut) {
        await cut.InvokeAsync(() => cut.Find("[data-testid=collaboration-create-toggle]").ClickAsync(new MouseEventArgs()));
        await cut.InvokeAsync(() => cut.Find("[data-testid=collaboration-create-form]").SubmitAsync());
        Assert.Equal("Unsent scenario text.", cut.Find("[data-testid=collaboration-preview]").TextContent);
    }
}
