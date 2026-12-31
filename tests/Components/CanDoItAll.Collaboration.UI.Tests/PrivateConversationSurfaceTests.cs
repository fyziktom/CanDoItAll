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
        await cut.InvokeAsync(() => cut.Find("[data-testid=private-tag-name]").Input("Review"));
        await cut.InvokeAsync(() => cut.Find("[data-testid=private-tag-save]").ClickAsync(new MouseEventArgs()));
        Assert.Same(view.Picker, view.Tagged);
        Assert.Equal("Review", view.Tagged!.Query);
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

    private sealed class Workspace : IPrivateConversationsView {
        public ConversationPerson Actor { get; } = new(Guid.NewGuid(), "Author");
        public IReadOnlyList<ConversationSummary> Items => [Detail.Summary];
        public ConversationSummary? Invitation => null;
        public ConversationDetail Detail { get; }
        public Guid? Anchor => null;
        public ConversationPosition? Position => null;
        public void Remember(Guid membershipId, Guid? messageId, double offset) => throw new NotSupportedException();
        public ConversationComposer Composer { get; }
        public ConversationPicker Picker { get; private set; } = new(ConversationPanel.None);
        public bool Archived => false;
        public int Offset => 0;
        public bool Loading => false;
        public bool Saving => false;
        public bool Dirty => Composer.IsDirty;
        public string? Error => null;
        public ConversationComposer? Sent { get; private set; }
        public ConversationPicker? Started { get; private set; }
        public ConversationPicker? Tagged { get; private set; }
        public CollaborationMessageWindow Page { get; private set; }

        public Workspace() {
            var summary = new ConversationSummary(Guid.NewGuid(), ConversationKind.Direct, "Sample", ConversationMembership.Active,
                false, false, 1, DateTimeOffset.UnixEpoch, Guid.NewGuid());
            Detail = new(summary, [], [new(Guid.NewGuid(), 20, Actor, "<script>body</script>", DateTimeOffset.UnixEpoch, [], null)], true, true);
            Composer = new(summary.MembershipId);
        }

        public Task PageAsync(ConversationDetail detail, CollaborationMessageWindow window) {
            Assert.Same(Detail, detail);
            Page = window;
            return Task.CompletedTask;
        }

        public Task ShowAsync(ConversationPanel panel, ConversationEntry? entry = null) {
            Picker = new(panel, entry) { People = [new(Guid.NewGuid(), "Recipient")] };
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

        public Task TagAsync(ConversationPicker picker) {
            Tagged = picker;
            return Task.CompletedTask;
        }

        public Task RefreshAsync() => throw new NotSupportedException();
        public Task SelectAsync(Guid? conversationId, Guid? messageId = null) => throw new NotSupportedException();
        public Task ListAsync(bool archived, int offset) => throw new NotSupportedException();
        public Task FindAsync(ConversationPicker picker) => throw new NotSupportedException();
        public Task ChangeAsync(ConversationSummary summary, ConversationMembershipChange change, Guid? userId = null, Guid? targetMembershipId = null) => throw new NotSupportedException();
        public Task MarkReadAsync(ConversationDetail detail) => throw new NotSupportedException();
        public Task ArchiveAsync(ConversationSummary summary) => throw new NotSupportedException();
        public Task OpenLinkAsync(ConversationEntry entry) => throw new NotSupportedException();
        public void Discard(ConversationComposer composer) => throw new NotSupportedException();
    }
}
