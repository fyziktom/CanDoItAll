using Bunit;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Components;
using CanDoItAll.Components.OverlayLib;
using CanDoItAll.Conversations.Components;
using CanDoItAll.Conversations.Shell;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Routing;
using Microsoft.Extensions.DependencyInjection;
using static CanDoItAll.Tests.Components.LlmChats.LlmChatConversationWorkspaceTests;

namespace CanDoItAll.Tests.Components.LlmChats;

public sealed class SimpleChatsWorkspaceLifetimeTests {
    [Fact]
    public async Task Navigating_with_two_unsent_floating_drafts_keeps_the_closed_window_hidden_and_the_other_focused() {
        var first = CreateConversation();
        var second = CreateConversation(Guid.NewGuid(), "Second chat");
        var conversations = new StubConversationGateway { CreatedView = CreateView(first, []) };
        conversations.ListPages.Enqueue(new([], null));
        conversations.ListPages.Enqueue(new([first], null));
        conversations.ListPages.Enqueue(new([second, first], null));
        conversations.TranscriptPages.Enqueue(CreateView(first, []));
        conversations.TranscriptPages.Enqueue(CreateView(second, []));
        var operations = new StubOperationGateway();
        await using var context = CreateContext(conversations, operations);
        context.Services.AddSimpleChatsComponents();
        context.SetRendererInfo(new RendererInfo("Server", true));
        var navigation = context.Services.GetRequiredService<NavigationManager>();
        var shell = context.Services.GetRequiredService<IConversationShellCoordinator>();
        shell.ShowCatalog();
        var cut = context.Render<ConversationShellHost>();
        var start = $"[data-testid='floating-simple-chat-new-{first.DefinitionId:N}']";
        const string prompt = "[data-testid='llm-chat-prompt']";
        IRenderedComponent<ConversationFloatingWindow> Window(Guid id) => cut.FindComponents<ConversationFloatingWindow>()
            .Single(item => item.Instance.WindowId == LlmChatConversationShellContributor.BuildWindowId(id));

        await cut.WaitForElement(start).ClickAsync();
        var original = Window(first.ConversationId);
        await original.WaitForElement(prompt).InputAsync("Unsent transcript");
        var owner = original.FindComponent<LlmChatConversationWorkspace>().Instance;
        await cut.InvokeAsync(() => original.Instance.StateChanged.InvokeAsync(new OverlayWindowState { IsVisible = false }));
        conversations.CreatedView = CreateView(second, []);
        await cut.Find(start).ClickAsync();
        await Window(second.ConversationId).WaitForElement(prompt).InputAsync("Second draft");
        await cut.InvokeAsync(shell.HideCatalog);
        var prior = shell.Snapshot();
        Assert.Equal(LlmChatConversationShellContributor.BuildWindowId(second.ConversationId), prior.FocusedWindow?.WindowId);
        Assert.False(Window(first.ConversationId).Instance.State.IsVisible);

        await cut.InvokeAsync(() => navigation.NavigateTo("/agents?tab=agents"));

        Assert.EndsWith("/agents?tab=agents", navigation.Uri, StringComparison.Ordinal);
        Assert.Equal(prior, shell.Snapshot());
        Assert.Empty(cut.FindAll("[data-testid='llm-chat-draft-discard']"));
        Assert.True(Window(first.ConversationId).FindComponent<NavigationLock>().Instance.ConfirmExternalNavigation);
        await cut.InvokeAsync(() => shell.FocusWindow(LlmChatConversationShellContributor.SourceIdentifier,
            LlmChatConversationShellContributor.BuildWindowId(first.ConversationId)));
        var reopened = Window(first.ConversationId);
        Assert.True(reopened.Instance.State.IsVisible);
        Assert.Same(owner, reopened.FindComponent<LlmChatConversationWorkspace>().Instance);
        Assert.Equal("Unsent transcript", reopened.Find(prompt).GetAttribute("value"));
        Assert.Equal("Second draft", Window(second.ConversationId).Find(prompt).GetAttribute("value"));
        Assert.Empty(operations.Sends);
    }

    [Fact]
    public async Task Supporting_definition_view_keeps_the_same_conversation_and_unsent_composer_without_rereading_it() {
        var original = CreateConversation();
        var conversations = new StubConversationGateway();
        conversations.ListPages.Enqueue(new([original], null));
        conversations.ListPages.Enqueue(new([original], null));
        conversations.TranscriptPages.Enqueue(CreateView(original, []));
        conversations.TranscriptPages.Enqueue(CreateView(original, []));
        using var context = CreateContext(conversations, new StubOperationGateway());
        context.Services.AddSimpleChatsComponents();
        context.Services.AddSingleton<ILlmChatDefinitionEditorAccess>(new LlmChatDefinitionUiTests.StubDefinitionEditorAccess(new StubAuthorization()));
        IRenderedComponent<SimpleChatsWorkspace>? cut = null;
        var changed = EventCallback.Factory.Create<SimpleChatWorkspaceRouteState>(this, state => cut!.Render(parameters => parameters
            .Add(component => component.View, state.View)
            .Add(component => component.ConversationId, state.ConversationId)
            .Add(component => component.DefinitionId, state.DefinitionId)));
        context.SetRendererInfo(new Microsoft.AspNetCore.Components.RendererInfo("Server", true));
        cut = context.Render<SimpleChatsWorkspace>(parameters => parameters
            .Add(component => component.View, SimpleChatWorkspaceView.Conversations)
            .Add(component => component.ConversationId, original.ConversationId)
            .Add(component => component.RouteStateChanged, changed));
        var conversationOwner = cut.FindComponent<LlmChatConversationWorkspace>().Instance;
        Assert.Empty(cut.FindComponents<LlmChatDefinitionCatalogPanel>());
        await cut.WaitForElement("[data-testid='llm-chat-prompt']").InputAsync("Unsent message retained across supporting views");

        await cut.Find("[data-testid='llm-chats-tab-definitions']").ClickAsync();
        cut.WaitForAssertion(() => Assert.Single(cut.FindComponents<LlmChatDefinitionCatalogPanel>()));
        await cut.Find("[data-testid='llm-chats-tab-conversations']").ClickAsync();

        Assert.Same(conversationOwner, cut.FindComponent<LlmChatConversationWorkspace>().Instance);
        Assert.Equal("Unsent message retained across supporting views", cut.Find("[data-testid='llm-chat-prompt']").GetAttribute("value"));
        Assert.Single(conversations.TranscriptQueries);
        Assert.Single(conversations.ListQueries);
    }
}
