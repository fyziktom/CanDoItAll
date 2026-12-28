using Bunit;
using Bunit.TestDoubles;
using CanDoItAll.AppComponents;
using CanDoItAll.AppComponents.Navigation;
using CanDoItAll.Components.BaseLib;
using CanDoItAll.Modules.Prompts;
using CanDoItAll.Modules.Prompts.Components;
using CanDoItAll.Modules.Prompts.Pages;
using CanDoItAll.SharedKernel;
using CanDoItAll.Tests.Components.AgentFramework;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;

namespace CanDoItAll.Tests.Components.Prompts;

public sealed class PromptGalleryPageTests
{
    [Fact]
    public void Curator_context_is_active_before_chat_opens_and_is_released_with_the_page()
    {
        var launcher = new RecordingCuratorLauncher();
        using var context = CreateContext(new ScriptedPromptGalleryService(), launcher);

        var cut = RenderPage(context);
        var button = cut.WaitForElement("[data-testid='prompt-gallery-prompts-curator-open']");

        Assert.Equal($"Open {launcher.Presentation.Name}", button.GetAttribute("aria-label"));
        Assert.DoesNotContain(launcher.Presentation.Name, button.TextContent, StringComparison.Ordinal);
        var avatarImageUrl = Assert.IsType<string>(launcher.Presentation.AvatarImageUrl);
        Assert.Contains(avatarImageUrl, button.InnerHtml, StringComparison.Ordinal);
        Assert.Equal(1, launcher.ActivateCount);
        Assert.Equal(1, launcher.ContextLease.SynchronizeCount);
        Assert.Equal(1, launcher.PresentationCount);
        Assert.Equal(["activate", "synchronize", "presentation"], launcher.Events);

        var tooltipTarget = Assert.IsAssignableFrom<AngleSharp.Dom.IElement>(button.ParentElement);
        tooltipTarget.TriggerEvent("onmouseenter", new MouseEventArgs { ClientX = 120, ClientY = 80 });

        var tooltip = context.Services.GetRequiredService<TooltipService>().Current;
        Assert.Equal($"Open {launcher.Presentation.Name}", tooltip?.Text);
        Assert.Equal(TooltipPosition.Bottom, tooltip?.Options.Position);
        Assert.Equal("prompt-gallery-prompts-curator-tooltip", tooltip?.Options.TestId);

        button.Click();

        cut.WaitForAssertion(() => Assert.Equal(1, launcher.OpenCount));
        Assert.Equal(["activate", "synchronize", "presentation", "open"], launcher.Events);
        Assert.Contains(
            context.Services.GetRequiredService<NotificationService>().Messages,
            notification => notification.Summary == "Chat ready");

        cut.FindComponent<PromptGalleryPage>().Render();

        Assert.Equal(1, launcher.ActivateCount);
        Assert.Equal(2, launcher.ContextLease.SynchronizeCount);
        Assert.Equal(1, launcher.PresentationCount);

        cut.FindComponent<PromptGalleryPage>().Instance.Dispose();

        Assert.Equal(1, launcher.ContextLease.DisposeCount);
    }

    [Fact]
    public void Curator_action_remains_visible_and_retries_a_transient_presentation_failure()
    {
        var launcher = new RecordingCuratorLauncher
        {
            RemainingPresentationFailures = 1
        };
        using var context = CreateContext(new ScriptedPromptGalleryService(), launcher);

        var cut = RenderPage(context);

        cut.WaitForAssertion(() => Assert.Equal(1, launcher.PresentationCount));
        var button = cut.Find("[data-testid='prompt-gallery-prompts-curator-open']");
        Assert.False(button.HasAttribute("disabled"));
        Assert.Equal("Open Prompts Curator Agent", button.GetAttribute("aria-label"));
        Assert.Equal(0, launcher.OpenCount);

        button.Click();

        cut.WaitForAssertion(() =>
        {
            Assert.Equal(2, launcher.PresentationCount);
            Assert.Equal(1, launcher.OpenCount);
            Assert.Equal(
                $"Open {launcher.Presentation.Name}",
                cut.Find("[data-testid='prompt-gallery-prompts-curator-open']").GetAttribute("aria-label"));
        });
    }

    [Fact]
    public void Curator_context_activation_failure_does_not_block_the_gallery()
    {
        var gallery = new ScriptedPromptGalleryService();
        var launcher = new RecordingCuratorLauncher { ActivationFailure = new InvalidOperationException("Registry offline.") };
        using var context = CreateContext(gallery, launcher);
        var notifications = context.Services.GetRequiredService<NotificationService>();

        var cut = RenderPage(context);

        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("[data-testid='prompt-gallery-grid']")));
        Assert.Single(gallery.Queries);
        Assert.Contains(notifications.Messages, message => message.Summary == "Unable to prepare Prompts Curator");
        cut.FindComponent<PromptGalleryPage>().Render();
        Assert.Equal(1, launcher.ActivateCount);
        Assert.Single(notifications.Messages, message => message.Summary == "Unable to prepare Prompts Curator");
    }

    [Fact]
    public async Task PromptId_location_owns_the_editor_and_closing_a_deep_link_replaces_it_with_the_list()
    {
        var gallery = new ScriptedPromptGalleryService();
        var knownId = Guid.NewGuid();
        var missingId = Guid.NewGuid();
        gallery.GetItem = id => Task.FromResult(id == knownId
            ? Result<PromptGalleryItemDetails>.Success(ScriptedPromptGalleryService.Details(id))
            : Result<PromptGalleryItemDetails>.Failure(Error.Failure("Prompt Gallery item was not found.", "prompts.gallery.not-found")));
        var back = new ScriptedBack();
        using var context = CreateContext(gallery, new UnavailableCuratorLauncher(), back);
        var navigation = Navigation(context);
        navigation.NavigateTo($"/prompt-gallery?promptId={knownId:D}");

        var cut = RenderPage(context);
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("[data-testid='prompt-gallery-editor-title']")));
        Assert.Equal([knownId], gallery.GetItemCalls);
        var entries = navigation.History.Count;

        cut.Find("[data-testid='prompt-gallery-editor-cancel']").Click();
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll("[data-testid='prompt-gallery-item-editor']")));

        // A deep link has no parent entry: closing replaces the location instead of leaving the page through Back.
        Assert.Equal("/prompt-gallery", Location(navigation));
        Assert.Equal(entries, navigation.History.Count);
        Assert.Equal(0, back.Calls);

        // An echo of the same location on rerender does not reopen the closed editor.
        cut.FindComponent<PromptGalleryPage>().Render();
        Assert.Empty(cut.FindAll("[data-testid='prompt-gallery-item-editor']"));

        await cut.InvokeAsync(() => navigation.NavigateTo($"/prompt-gallery?promptId={knownId:D}"));
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("[data-testid='prompt-gallery-editor-title']")));
        Assert.Equal([knownId, knownId], gallery.GetItemCalls);

        // Back to the list location closes the addressed editor.
        await cut.InvokeAsync(() => navigation.NavigateTo("/prompt-gallery"));
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll("[data-testid='prompt-gallery-item-editor']")));

        // A missing item is a failed target with its own retry, never a new empty draft.
        await cut.InvokeAsync(() => navigation.NavigateTo($"/prompt-gallery?promptId={missingId:D}"));
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("[data-testid='prompt-gallery-editor-retry']")));
        Assert.Empty(cut.FindAll("[data-testid='prompt-gallery-item-editor']"));
        Assert.Equal(missingId, cut.FindComponent<PromptGalleryItemEditorHost>().Instance.CurrentTarget);

        await cut.InvokeAsync(() => navigation.NavigateTo($"/prompt-gallery?promptId={knownId:D}"));
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("[data-testid='prompt-gallery-editor-title']")));
        Assert.Equal(knownId, cut.FindComponent<PromptGalleryItemEditorHost>().Instance.CurrentTarget);
    }

    [Fact]
    public void A_blocked_section_change_keeps_the_private_suite_and_its_unsaved_input_until_discard() {
        using var context = CreateContext(new ScriptedPromptGalleryService(), new UnavailableCuratorLauncher());
        var navigation = Navigation(context);
        navigation.NavigateTo("/prompt-gallery?tab=test-cases");
        var cut = RenderPage(context);
        cut.WaitForElement("[data-testid='prompt-suite-new']").Click();
        cut.Find("[data-testid='prompt-suite-title']").Input("Local cases");
        var owner = cut.FindComponent<PromptTestSuiteHost>().Instance;
        void SelectAllItems() => cut.FindAll("[data-testid='prompt-gallery-tabs'] button")
            .Single(button => button.TextContent.Trim() == "All items").Click();

        SelectAllItems();

        cut.WaitForElement("[data-testid='prompt-suite-error']");
        Assert.Equal("/prompt-gallery?tab=test-cases", Location(navigation));
        Assert.Same(owner, cut.FindComponent<PromptTestSuiteHost>().Instance);
        Assert.Equal("Local cases", cut.Find("[data-testid='prompt-suite-title']").GetAttribute("value"));

        cut.Find("[data-testid='prompt-suite-back']").Click();
        cut.Find("[data-testid='prompt-suite-discard']").Click();
        SelectAllItems();
        cut.WaitForElement("[data-testid='prompt-gallery-grid']");
        Assert.Equal("/prompt-gallery", Location(navigation));
        Assert.Empty(cut.FindComponents<PromptTestSuiteHost>());
    }

    [Fact]
    public async Task A_tab_url_that_ignores_promptId_cannot_silently_close_a_dirty_editor() {
        using var context = CreateContext(new ScriptedPromptGalleryService(), new UnavailableCuratorLauncher());
        var navigation = Navigation(context);
        var id = Guid.NewGuid();
        var location = $"/prompt-gallery?promptId={id:D}";
        navigation.NavigateTo(location);
        var cut = RenderPage(context);
        cut.WaitForElement("[data-testid='prompt-gallery-editor-title']").Input("Local changes");

        await cut.InvokeAsync(() => navigation.NavigateTo($"{location}&tab=test-cases"));
        cut.WaitForElement("[data-testid='prompt-dirty-continue']").Click();

        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll("[data-testid='prompt-dirty-close-dialog']")));
        Assert.Equal(location, Location(navigation));
        var editor = cut.FindComponent<PromptGalleryItemEditorHost>().Instance;
        Assert.Equal(id, editor.CurrentTarget);
        Assert.Equal("Local changes", editor.Surface!.CurrentForm!.Title);
    }

    [Fact]
    public async Task A_superseded_navigation_dismisses_its_discard_question_without_approving_the_next_close() {
        using var context = CreateContext(new ScriptedPromptGalleryService(), new UnavailableCuratorLauncher());
        var navigation = Navigation(context);
        var location = $"/prompt-gallery?promptId={Guid.NewGuid():D}";
        navigation.NavigateTo(location);
        var cut = RenderPage(context);
        cut.WaitForElement("[data-testid='prompt-gallery-editor-title']").Input("Local changes");

        await cut.InvokeAsync(() => navigation.NavigateTo("/agents"));
        cut.WaitForElement("[data-testid='prompt-dirty-close-dialog']");
        await cut.InvokeAsync(() => navigation.NavigateTo($"{location}&q=local"));

        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll("[data-testid='prompt-dirty-close-dialog']")));
        Assert.Equal($"{location}&q=local", Location(navigation));
        cut.Find("[data-testid='prompt-gallery-editor-cancel']").Click();
        cut.WaitForElement("[data-testid='prompt-dirty-continue']").Click();
        Assert.Equal("Local changes", cut.FindComponent<PromptGalleryItemEditorHost>().Instance.Surface!.CurrentForm!.Title);
    }

    [Fact]
    public void Editing_from_the_list_pushes_the_prompt_and_close_returns_through_history()
    {
        var gallery = new ScriptedPromptGalleryService();
        var back = new ScriptedBack();
        using var context = CreateContext(gallery, new UnavailableCuratorLauncher(), back);
        var navigation = Navigation(context);
        navigation.NavigateTo("/prompt-gallery?kind=part");
        var cut = RenderPage(context);
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("[data-testid='prompt-gallery-edit']")));
        var itemId = Assert.Single(cut.FindComponent<PromptGallerySearchHost>().Instance.Presentation.Items).Id;
        var entries = navigation.History.Count;

        cut.Find("[data-testid='prompt-gallery-edit']").Click();

        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("[data-testid='prompt-gallery-editor-title']")));
        Assert.Equal($"/prompt-gallery?promptId={itemId:D}&kind=part", Location(navigation));
        Assert.Equal(entries + 1, navigation.History.Count);

        cut.Find("[data-testid='prompt-gallery-editor-cancel']").Click();

        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll("[data-testid='prompt-gallery-item-editor']")));
        Assert.Equal(1, back.Calls);
        cut.WaitForAssertion(() => Assert.Equal("/prompt-gallery?kind=part", Location(navigation)));
        Assert.Single(gallery.Queries);
    }

    [Fact]
    public async Task First_save_of_a_new_item_addresses_its_editor_without_a_new_entry()
    {
        var gallery = new ScriptedPromptGalleryService();
        var savedId = Guid.NewGuid();
        gallery.SaveDraft = _ => Task.FromResult(Result<PromptDraftSaveReceipt>.Success(new PromptDraftSaveReceipt(savedId, DateTimeOffset.UnixEpoch)));
        using var context = CreateContext(gallery, new UnavailableCuratorLauncher(), new ScriptedBack());
        var navigation = Navigation(context);
        navigation.NavigateTo("/prompt-gallery");
        var cut = RenderPage(context);
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("[data-testid='prompt-gallery-grid']")));
        var entries = navigation.History.Count;

        cut.Find("button[aria-label='New item']").Click();
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("[data-testid='prompt-gallery-editor-title']")));
        Assert.Equal("/prompt-gallery", Location(navigation));
        cut.Find("[data-testid='prompt-gallery-editor-title']").Change("Addressed draft");
        cut.Find("[data-testid='prompt-gallery-editor-content']").Change("Body");
        await cut.Find("form").SubmitAsync();

        cut.WaitForAssertion(() => Assert.Equal($"/prompt-gallery?promptId={savedId:D}", Location(navigation)));
        Assert.Equal(entries, navigation.History.Count);
        Assert.Equal(savedId, cut.FindComponent<PromptGalleryItemEditorHost>().Instance.CurrentTarget);
    }

    [Fact]
    public void Explicit_filters_push_typed_search_replaces_and_a_location_restores_filters_and_page()
    {
        var gallery = new ScriptedPromptGalleryService
        {
            Search = (query, _) => Task.FromResult(ScriptedPromptGalleryService.Page(query, [ScriptedPromptGalleryService.Item()], 100))
        };
        using var context = CreateContext(gallery, new UnavailableCuratorLauncher(), new ScriptedBack());
        var navigation = Navigation(context);
        navigation.NavigateTo("/prompt-gallery");
        var cut = RenderPage(context);
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("[data-testid='prompt-gallery-grid']")));
        var entries = navigation.History.Count;

        cut.Find("[data-testid='prompt-gallery-kind-filter']").Change("Part");

        cut.WaitForAssertion(() => Assert.Equal("/prompt-gallery?kind=part", Location(navigation)));
        Assert.Equal(entries + 1, navigation.History.Count);

        cut.Find("[data-testid='prompt-gallery-search']").Input("brief");

        cut.WaitForAssertion(() =>
        {
            Assert.Equal("/prompt-gallery?q=brief&kind=part", Location(navigation));
            Assert.Equal("brief", gallery.Queries[^1].Text);
        }, TimeSpan.FromSeconds(5));
        Assert.Equal(entries + 1, navigation.History.Count);
        var queries = gallery.Queries.Count;

        navigation.NavigateTo("/prompt-gallery?status=final&page=3");

        cut.WaitForAssertion(() =>
        {
            Assert.Equal(queries + 1, gallery.Queries.Count);
            var query = gallery.Queries[^1];
            Assert.Equal(PromptArtifactStatus.Final, query.Status);
            Assert.Null(query.Kind);
            Assert.Equal(string.Empty, query.Text ?? string.Empty);
            Assert.Equal(2, query.PageIndex);
        });
        Assert.Equal(2, cut.FindComponent<PromptGallerySearchHost>().Instance.Presentation.PageIndex);
    }

    [Fact]
    public async Task Editor_commit_refreshes_the_list_in_place_and_preserves_filters()
    {
        var gallery = new ScriptedPromptGalleryService();
        var savedId = Guid.NewGuid();
        gallery.SaveDraft = _ => Task.FromResult(Result<PromptDraftSaveReceipt>.Success(new PromptDraftSaveReceipt(savedId, DateTimeOffset.UnixEpoch)));
        using var context = CreateContext(gallery, new UnavailableCuratorLauncher());
        // The committed filters live in the URL, which the page writes only at its own route.
        context.Services.GetRequiredService<NavigationManager>().NavigateTo("/prompt-gallery");
        var cut = RenderPage(context);
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("[data-testid='prompt-gallery-grid']")));
        var searchHost = cut.FindComponent<PromptGallerySearchHost>().Instance;

        cut.Find("[data-testid='prompt-gallery-kind-filter']").Change("Part");
        cut.WaitForAssertion(() => Assert.Equal(2, gallery.Queries.Count));

        cut.Find("button[aria-label='New part']").Click();
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("[data-testid='prompt-gallery-editor-title']")));
        cut.Find("[data-testid='prompt-gallery-editor-title']").Change("Created from page");
        cut.Find("[data-testid='prompt-gallery-editor-content']").Change("Body");
        await cut.Find("form").SubmitAsync();
        cut.WaitForAssertion(() => Assert.Equal(savedId, cut.FindComponent<PromptGalleryItemEditorHost>().Instance.CurrentTarget));
        Assert.Contains("Edit Gallery item", cut.Markup, StringComparison.Ordinal);
        Assert.Equal(PromptGalleryItemKind.Part, Assert.Single(gallery.SavedDrafts).Kind);
        Assert.Equal(3, gallery.Queries.Count);

        cut.Find("[data-testid='prompt-gallery-editor-cancel']").Click();

        cut.WaitForAssertion(() => Assert.Equal(3, gallery.Queries.Count));
        Assert.Equal(PromptGalleryItemKind.Part, gallery.Queries[^1].Kind);
        Assert.Same(searchHost, cut.FindComponent<PromptGallerySearchHost>().Instance);
        Assert.Empty(cut.FindAll("[data-testid='prompt-gallery-item-editor']"));
    }

    [Fact]
    public void Cancelling_an_untouched_editor_does_not_reload_the_list()
    {
        var gallery = new ScriptedPromptGalleryService();
        using var context = CreateContext(gallery, new UnavailableCuratorLauncher());
        var cut = RenderPage(context);
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("[data-testid='prompt-gallery-edit']")));

        cut.Find("[data-testid='prompt-gallery-edit']").Click();
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("[data-testid='prompt-gallery-editor-title']")));
        cut.Find("[data-testid='prompt-gallery-editor-cancel']").Click();

        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll("[data-testid='prompt-gallery-item-editor']")));
        Assert.Single(gallery.Queries);
    }

    [Fact]
    public async Task Slow_curator_presentation_blocks_neither_the_gallery_nor_the_promptId_request()
    {
        var gallery = new ScriptedPromptGalleryService();
        var knownId = Guid.NewGuid();
        var launcher = new ControllableCuratorLauncher();
        using var context = CreateContext(gallery, launcher);
        context.Services.GetRequiredService<NavigationManager>().NavigateTo($"/prompt-gallery?promptId={knownId:D}");

        var cut = RenderPage(context);

        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("[data-testid='prompt-gallery-grid']")));
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("[data-testid='prompt-gallery-editor-title']")));
        Assert.Equal([knownId], gallery.GetItemCalls);
        Assert.Equal(1, launcher.PresentationCount);
        var button = cut.Find("[data-testid='prompt-gallery-prompts-curator-open']");
        Assert.True(button.HasAttribute("disabled"));
        Assert.Equal("Open Prompts Curator Agent", button.GetAttribute("aria-label"));

        await cut.InvokeAsync(() => launcher.Presentation.SetResult(launcher.KnownPresentation));

        cut.WaitForAssertion(() =>
        {
            var ready = cut.Find("[data-testid='prompt-gallery-prompts-curator-open']");
            Assert.False(ready.HasAttribute("disabled"));
            Assert.Equal($"Open {launcher.KnownPresentation.Name}", ready.GetAttribute("aria-label"));
        });
    }

    [Theory]
    [InlineData("success", false)]
    [InlineData("failure", false)]
    [InlineData("cancelled", true)]
    public async Task Late_presentation_outcome_after_disposal_is_suppressed_and_the_lease_is_released_once(string outcome, bool honorsCancellation)
    {
        var launcher = new ControllableCuratorLauncher { HonorsCancellation = honorsCancellation };
        using var context = CreateContext(new ScriptedPromptGalleryService(), launcher);
        var notifications = context.Services.GetRequiredService<NotificationService>();
        var cut = RenderPage(context);
        cut.WaitForAssertion(() => Assert.Equal(1, launcher.PresentationCount));
        var page = cut.FindComponent<PromptGalleryPage>().Instance;

        // The real render/dispose cycle runs through the renderer; the lease goes with the page.
        await context.DisposeComponentsAsync();
        Assert.Equal(1, launcher.ContextLease.DisposeCount);

        switch (outcome)
        {
            case "success":
                launcher.Presentation.SetResult(launcher.KnownPresentation);
                break;
            case "failure":
                launcher.Presentation.SetException(new InvalidOperationException("Late presentation failure."));
                break;
            default:
                // A cancellation-honouring launcher already observed the page lifetime token.
                Assert.True(launcher.LastPresentationToken.IsCancellationRequested);
                launcher.Presentation.SetResult(launcher.KnownPresentation);
                break;
        }

        await Task.Yield();
        // A second dispose of the same instance is idempotent: the lease is released exactly once.
        page.Dispose();

        Assert.Empty(notifications.Messages);
        Assert.Equal(1, launcher.ContextLease.DisposeCount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Late_open_outcome_after_disposal_publishes_nothing(bool fail)
    {
        var launcher = new ControllableCuratorLauncher();
        launcher.Presentation.SetResult(launcher.KnownPresentation);
        using var context = CreateContext(new ScriptedPromptGalleryService(), launcher);
        var notifications = context.Services.GetRequiredService<NotificationService>();
        var cut = RenderPage(context);
        var button = cut.WaitForElement("[data-testid='prompt-gallery-prompts-curator-open']:not([disabled])");

        button.Click();
        cut.WaitForAssertion(() => Assert.Equal(1, launcher.OpenCount));
        Assert.Empty(notifications.Messages);

        await context.DisposeComponentsAsync();
        if (fail)
        {
            launcher.Open.SetException(new InvalidOperationException("Late open failure."));
        }
        else
        {
            launcher.Open.SetResult();
        }

        await Task.Yield();

        Assert.Empty(notifications.Messages);
        Assert.Equal(1, launcher.ContextLease.DisposeCount);
    }

    [Fact]
    public async Task Open_failure_while_alive_is_reported_and_the_next_click_retries()
    {
        var launcher = new ControllableCuratorLauncher();
        launcher.Presentation.SetResult(launcher.KnownPresentation);
        using var context = CreateContext(new ScriptedPromptGalleryService(), launcher);
        var notifications = context.Services.GetRequiredService<NotificationService>();
        var cut = RenderPage(context);
        cut.WaitForElement("[data-testid='prompt-gallery-prompts-curator-open']:not([disabled])").Click();
        cut.WaitForAssertion(() => Assert.Equal(1, launcher.OpenCount));

        await cut.InvokeAsync(() => launcher.Open.SetException(new InvalidOperationException("Chat host offline.")));

        cut.WaitForAssertion(() => Assert.Single(notifications.Messages, message => message.Summary == "Unable to open Prompts Curator"));
        launcher.ResetOpen();
        cut.WaitForElement("[data-testid='prompt-gallery-prompts-curator-open']:not([disabled])").Click();
        cut.WaitForAssertion(() => Assert.Equal(2, launcher.OpenCount));
        await cut.InvokeAsync(() => launcher.Open.SetResult());

        cut.WaitForAssertion(() => Assert.Single(notifications.Messages, message => message.Summary == "Chat ready"));
        Assert.Equal(0, launcher.ContextLease.DisposeCount);
    }

    private static IRenderedComponent<AppToolbarActionsTestHost> RenderPage(BunitContext context) {
        RenderFragment pageContent = builder => {
            builder.OpenComponent<PromptGalleryPage>(0);
            builder.CloseComponent();
        };
        return context.Render<AppToolbarActionsTestHost>(parameters => parameters
            .Add(component => component.ChildContent, pageContent));
    }

    private static BunitContext CreateContext(ScriptedPromptGalleryService gallery, IPromptGalleryCuratorLauncher launcher, ScriptedBack? back = null)
    {
        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddCanDoItAllBaseLib();
        context.Services.AddScoped<AppToolbarState>();
        context.Services.AddSingleton<IPromptGalleryService>(gallery);
        context.Services.AddSingleton<IPromptTestSuiteService>(new PromptTestSuiteHostTests.Suites());
        CanDoItAll.Tests.Support.PromptGalleryUiTestAccess.Register(context.Services);
        context.Services.AddSingleton(launcher);
        var history = back ?? new ScriptedBack();
        history.Context = context;
        context.Services.AddSingleton<IAppNavigationHistory>(history);
        context.SetRendererInfo(new RendererInfo("Server", isInteractive: true));
        return context;
    }

    private static BunitNavigationManager Navigation(BunitContext context)
        => Assert.IsType<BunitNavigationManager>(context.Services.GetRequiredService<NavigationManager>());

    private static string Location(NavigationManager navigation) => "/" + navigation.ToBaseRelativePath(navigation.Uri);

    // Browser Back: the previous entry becomes the location again, with the entry state it was created with.
    private sealed class ScriptedBack : IAppNavigationHistory
    {
        public BunitContext? Context { get; set; }

        public int Calls { get; private set; }

        public ValueTask BackAsync(CancellationToken cancellationToken = default)
        {
            Calls++;
            var navigation = Navigation(Context ?? throw new InvalidOperationException("The test context is not attached."));
            var previous = navigation.History.Skip(1).FirstOrDefault();
            navigation.NavigateTo(previous?.Uri ?? navigation.BaseUri, new NavigationOptions { HistoryEntryState = previous?.Options.HistoryEntryState });
            return ValueTask.CompletedTask;
        }
    }

    private sealed class UnavailableCuratorLauncher : IPromptGalleryCuratorLauncher
    {
        public bool IsAvailable => false;

        public IPromptGalleryCuratorContextLease ActivateContext() => throw new InvalidOperationException("Unavailable.");

        public Task<PromptGalleryCuratorPresentation> GetPresentationAsync(CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("Unavailable.");

        public Task OpenAsync(CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("Unavailable.");
    }

    private sealed class RecordingCuratorLauncher : IPromptGalleryCuratorLauncher
    {
        public bool IsAvailable => true;

        public int ActivateCount { get; private set; }

        public int OpenCount { get; private set; }

        public int PresentationCount { get; private set; }

        public int RemainingPresentationFailures { get; set; }

        public Exception? ActivationFailure { get; init; }

        public PromptGalleryCuratorPresentation Presentation { get; } = new(
            "Canonical Prompts Curator",
            "/images/agents/canonical-prompts-curator.png");

        public RecordingCuratorContextLease ContextLease { get; } = new();

        public List<string> Events { get; } = [];

        public IPromptGalleryCuratorContextLease ActivateContext()
        {
            ActivateCount++;
            Events.Add("activate");
            if (ActivationFailure is not null)
            {
                throw ActivationFailure;
            }

            ContextLease.Synchronized = () => Events.Add("synchronize");
            return ContextLease;
        }

        public Task<PromptGalleryCuratorPresentation> GetPresentationAsync(
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            PresentationCount++;
            Events.Add("presentation");
            if (RemainingPresentationFailures > 0)
            {
                RemainingPresentationFailures--;
                throw new InvalidOperationException("Transient curator presentation failure.");
            }

            return Task.FromResult(Presentation);
        }

        public Task OpenAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            OpenCount++;
            Events.Add("open");
            return Task.CompletedTask;
        }
    }

    // Launcher whose presentation read and chat open complete only when the test says so.
    private sealed class ControllableCuratorLauncher : IPromptGalleryCuratorLauncher
    {
        public bool IsAvailable => true;

        public bool HonorsCancellation { get; init; }

        public int PresentationCount { get; private set; }

        public int OpenCount { get; private set; }

        public CancellationToken LastPresentationToken { get; private set; }

        public TaskCompletionSource<PromptGalleryCuratorPresentation> Presentation { get; } = new();

        public TaskCompletionSource Open { get; private set; } = new();

        public PromptGalleryCuratorPresentation KnownPresentation { get; } = new(
            "Canonical Prompts Curator",
            "/images/agents/canonical-prompts-curator.png");

        public RecordingCuratorContextLease ContextLease { get; } = new();

        public IPromptGalleryCuratorContextLease ActivateContext() => ContextLease;

        public Task<PromptGalleryCuratorPresentation> GetPresentationAsync(CancellationToken cancellationToken = default)
        {
            PresentationCount++;
            LastPresentationToken = cancellationToken;
            return HonorsCancellation ? Presentation.Task.WaitAsync(cancellationToken) : Presentation.Task;
        }

        public Task OpenAsync(CancellationToken cancellationToken = default)
        {
            OpenCount++;
            return HonorsCancellation ? Open.Task.WaitAsync(cancellationToken) : Open.Task;
        }

        public void ResetOpen() => Open = new TaskCompletionSource();
    }

    private sealed class RecordingCuratorContextLease : IPromptGalleryCuratorContextLease
    {
        public int SynchronizeCount { get; private set; }

        public int DisposeCount { get; private set; }

        public Action? Synchronized { get; set; }

        public void SynchronizeNavigation()
        {
            SynchronizeCount++;
            Synchronized?.Invoke();
        }

        public void Dispose()
        {
            DisposeCount++;
        }
    }
}
