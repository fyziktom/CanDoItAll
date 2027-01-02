using Bunit;
using CanDoItAll.AgentFramework.Llm.Abstractions;
using CanDoItAll.Components.BaseLib;
using CanDoItAll.Conversations.Shell;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Application;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Common;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Conversations;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Definitions;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Components;
using CanDoItAll.AgentFramework.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace CanDoItAll.Tests.Components.LlmChats;

public sealed class LlmChatConversationShellContributorTests
{
    [Fact]
    public async Task Starting_from_a_reviewed_definition_and_resuming_history_validate_identity_before_opening() {
        var definition = new LlmChatDefinitionListItem(Guid.NewGuid(), "Review assistant", "", "",
            LlmChatDefinitionStatus.Active, 4, 6, DateTimeOffset.UnixEpoch, []);
        var chat = new LlmChatConversationListItem(Guid.NewGuid(), definition.DefinitionId, definition.Revision,
            "Delivery review", definition.Name, new(Guid.NewGuid(), "Local", ProviderKind.Ollama, "qwen3:4b"),
            LlmChatConversationStatus.Active, LlmChatConversationOrigin.Application, 1, 0, null, DateTimeOffset.UnixEpoch);
        var gateway = new StubConversationGateway(chat);
        using var context = new BunitContext();
        context.Services.AddLogging();
        context.Services.AddCanDoItAllBaseLib();
        context.Services.AddConversationShell();
        var shell = context.Services.GetRequiredService<IConversationShellCoordinator>();
        await using var contributor = new LlmChatConversationShellContributor(new StubDefinitionGateway(definition),
            gateway, new AllowAllAuthorization(), new LlmChatDefinitionCatalogInvalidationHub(), shell,
            context.Services.GetRequiredService<DialogService>(), context.Services.GetRequiredService<NotificationService>(),
            new LlmChatConversationWorkspaceTests.StubConversationEditorAccess(), NullLogger<LlmChatConversationShellContributor>.Instance);
        var outdated = definition with { Revision = 3 };
        Assert.True((await contributor.StartWindowAsync(outdated, chat.Title, default)).IsFailure);
        Assert.Null(gateway.CreatedDefinitionId);
        Assert.Empty(contributor.Snapshot().Windows);
        Assert.True((await contributor.StartWindowAsync(definition, chat.Title, default)).IsSuccess);
        var window = Assert.Single(contributor.Snapshot().Windows);
        await contributor.HandleWindowCloseAsync(window.Key.WindowId);
        Assert.True((await contributor.ResumeWindowAsync(Guid.NewGuid(), definition.DefinitionId, default)).IsFailure);
        Assert.True((await contributor.ResumeWindowAsync(chat.ConversationId, Guid.NewGuid(), default)).IsFailure);
        gateway.CreateResult = chat with { Origin = LlmChatConversationOrigin.Api };
        Assert.True((await contributor.ResumeWindowAsync(chat.ConversationId, definition.DefinitionId, default)).IsFailure);
        Assert.Null(shell.Snapshot().FocusedWindow);
        gateway.CreateResult = chat;
        Assert.True((await contributor.ResumeWindowAsync(chat.ConversationId, definition.DefinitionId, default)).IsSuccess);
        Assert.Equal(window.Key, shell.Snapshot().FocusedWindow);
        Assert.Single(contributor.Snapshot().Windows);
    }

    [Fact]
    public async Task Unknown_command_history_has_an_accessible_acknowledgment_and_never_executes_the_command() {
        var conversations = new LlmChatConversationWorkspaceTests.StubConversationGateway();
        using var context = LlmChatConversationWorkspaceTests.CreateContext(conversations, new LlmChatConversationWorkspaceTests.StubOperationGateway());
        context.SetRendererInfo(new Microsoft.AspNetCore.Components.RendererInfo("Server", true));
        var host = context.Render<DialogHost>();
        var dialogs = context.Services.GetRequiredService<DialogService>();
        var completion = dialogs.OpenAsync<LlmChatFloatingHistoryDialog>("Review conversation history", new Dictionary<string, object?> {
            [nameof(LlmChatFloatingHistoryDialog.RequiresAcknowledgement)] = true
        });
        try {
            var checkbox = host.WaitForElement("[data-testid='floating-simple-chat-history-acknowledge']");
            var labelId = checkbox.GetAttribute("aria-labelledby");
            Assert.False(string.IsNullOrWhiteSpace(labelId));
            Assert.Contains("I inspected this history", host.Find($"[id='{labelId}']").TextContent, StringComparison.Ordinal);
            Assert.True(host.Find("[data-testid='floating-simple-chat-history-reviewed']").HasAttribute("disabled"));
            await checkbox.ChangeAsync(true);
            await host.Find("[data-testid='floating-simple-chat-history-reviewed']").ClickAsync();
            Assert.Equal(LlmChatFloatingHistoryResolution.CommandsReviewed,
                Assert.IsType<LlmChatFloatingHistoryResolution>(await completion));
            Assert.Equal(0, conversations.CreateCalls + conversations.ArchiveCalls);
        } finally {
            foreach (var dialog in dialogs.Dialogs.ToArray()) {
                await dialog.CloseAsync(false);
            }
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Original_catalog_access_retirement_hides_cached_content_without_rebinding_or_reading_another_dataset(bool expiredOnOpen) {
        var definition = new LlmChatDefinitionListItem(Guid.NewGuid(), "Protected definition", "", "",
            LlmChatDefinitionStatus.Active, 1, 1, DateTimeOffset.UnixEpoch, []);
        var definitions = new StubDefinitionGateway(definition);
        var conversations = new StubConversationGateway(null);
        using var context = LlmChatConversationWorkspaceTests.CreateContext(conversations, new LlmChatConversationWorkspaceTests.StubOperationGateway());
        var access = (LlmChatConversationWorkspaceTests.StubConversationEditorAccess)context.Services.GetRequiredService<ILlmChatConversationEditorAccess>();
        await using var contributor = new LlmChatConversationShellContributor(definitions, conversations, new AllowAllAuthorization(),
            new LlmChatDefinitionCatalogInvalidationHub(), context.Services.GetRequiredService<IConversationShellCoordinator>(),
            context.Services.GetRequiredService<DialogService>(), context.Services.GetRequiredService<NotificationService>(),
            expiredOnOpen ? new UnavailableLlmChatConversationEditorAccess() : access, NullLogger<LlmChatConversationShellContributor>.Instance);
        await contributor.InitializeAsync();
        if (!expiredOnOpen) {
            Assert.Single(contributor.Snapshot().Available);
            access.Epoch++;
        }

        await contributor.Snapshot().Refresh!(CancellationToken.None);
        await contributor.InitializeAsync();
        await contributor.Snapshot().Refresh!(CancellationToken.None);

        Assert.Empty(contributor.Snapshot().Available);
        Assert.Empty(contributor.Snapshot().Active);
        Assert.Empty(contributor.Snapshot().Windows);
        Assert.Contains("Original conversation access changed", contributor.Snapshot().FailureMessage, StringComparison.Ordinal);
        Assert.Equal(expiredOnOpen ? 0 : 1, access.Openings.Count);
        Assert.Equal(expiredOnOpen ? 0 : 1, definitions.ListCalls);
        Assert.Equal(expiredOnOpen ? 0 : 1, conversations.ListCalls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Retiring_a_contributor_cancels_only_its_open_dialog_without_archiving_or_focusing(bool archive) {
        var definition = new LlmChatDefinitionListItem(Guid.NewGuid(), "Same name", string.Empty, string.Empty,
            LlmChatDefinitionStatus.Active, 1, 1, DateTimeOffset.UnixEpoch, []);
        var conversation = new LlmChatConversationListItem(Guid.NewGuid(), definition.DefinitionId, 1, "Same name", definition.Name,
            new LlmConversationProviderSnapshot(Guid.NewGuid(), "Pinned", ProviderKind.OpenAi, "model"),
            LlmChatConversationStatus.Active, LlmChatConversationOrigin.Application, 1, 0, null, DateTimeOffset.UnixEpoch);
        using var context = new BunitContext();
        context.Services.AddLogging();
        context.Services.AddCanDoItAllBaseLib();
        context.Services.AddConversationShell();
        var dialogs = context.Services.GetRequiredService<DialogService>();
        var shell = context.Services.GetRequiredService<IConversationShellCoordinator>();
        await using var contributor = new LlmChatConversationShellContributor(new StubDefinitionGateway(definition),
            new StubConversationGateway(conversation), new AllowAllAuthorization(), new LlmChatDefinitionCatalogInvalidationHub(),
            shell, dialogs, context.Services.GetRequiredService<NotificationService>(), new LlmChatConversationWorkspaceTests.StubConversationEditorAccess(), NullLogger<LlmChatConversationShellContributor>.Instance);
        await contributor.InitializeAsync();
        var participant = Assert.Single(contributor.Snapshot().Available).Presentation;
        await contributor.HandleParticipantActionAsync(new(participant.Participant.Key,
            participant.Actions.Single(action => action.Key.Value == "new-chat").Key));
        var active = Assert.Single(contributor.Snapshot().Active).Presentation;
        await contributor.HandleWindowCloseAsync(Assert.Single(contributor.Snapshot().Windows).Key.WindowId);
        var actionTask = archive
            ? contributor.HandleActiveActionAsync(new(active.Key, active.Actions.Single(action => action.Key.Value == "archive").Key, active.Version))
            : contributor.HandleParticipantActionAsync(new(participant.Participant.Key,
                participant.Actions.Single(action => action.Key.Value == "history").Key));
        Assert.Single(dialogs.Dialogs);
        var second = dialogs.OpenAsync<LlmChatFloatingHistoryDialog>("Unrelated");
        await contributor.DisposeAsync();
        await actionTask.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Null(shell.Snapshot().FocusedWindow);
        Assert.Single(dialogs.Dialogs);
        Assert.False(second.IsCompleted);
        await dialogs.Dialogs.Single().CloseAsync();
        await second;
    }

    [Fact]
    public async Task Retired_contributor_does_not_start_the_second_catalog_read_or_publish_late_definitions() {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var definitions = new StubDefinitionGateway(new(Guid.NewGuid(), "Held", string.Empty, string.Empty,
            LlmChatDefinitionStatus.Active, 1, 1, DateTimeOffset.UtcNow, [])) { Delay = release.Task };
        var conversations = new StubConversationGateway(null);
        using var context = new BunitContext();
        context.Services.AddLogging();
        context.Services.AddCanDoItAllBaseLib();
        context.Services.AddConversationShell();
        await using var contributor = new LlmChatConversationShellContributor(definitions, conversations,
            new AllowAllAuthorization(), new LlmChatDefinitionCatalogInvalidationHub(),
            context.Services.GetRequiredService<IConversationShellCoordinator>(), context.Services.GetRequiredService<DialogService>(),
            context.Services.GetRequiredService<NotificationService>(), new LlmChatConversationWorkspaceTests.StubConversationEditorAccess(), NullLogger<LlmChatConversationShellContributor>.Instance);
        var initialization = contributor.InitializeAsync();
        Assert.Equal(1, definitions.ListCalls);
        await contributor.DisposeAsync();
        release.TrySetResult();
        var failure = await Record.ExceptionAsync(() => initialization.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.True(failure is null or OperationCanceledException);
        Assert.Equal(0, conversations.ListCalls);
        Assert.Empty(contributor.Snapshot().Available);
    }

    [Fact]
    public async Task Create_hide_and_reopen_use_durable_conversation_identity_without_ambient_context()
    {
        var definitionId = Guid.NewGuid();
        var conversationId = Guid.NewGuid();
        var definition = new LlmChatDefinitionListItem(
            definitionId,
            "Research assistant",
            "Summarizes research.",
            string.Empty,
            LlmChatDefinitionStatus.Active,
            7,
            3,
            DateTimeOffset.Parse("2026-08-17T12:00:00Z"),
            ["research"]);
        var createdConversation = new LlmChatConversationListItem(
            conversationId,
            definitionId,
            7,
            "Research assistant chat",
            definition.Name,
            new LlmConversationProviderSnapshot(
                Guid.NewGuid(),
                "Pinned OpenAI",
                ProviderKind.OpenAi,
                "gpt-5.4-mini"),
            LlmChatConversationStatus.Active,
            LlmChatConversationOrigin.Application,
            4,
            0,
            null,
            DateTimeOffset.Parse("2026-08-17T12:01:00Z"));
        var definitions = new StubDefinitionGateway(definition);
        var conversations = new StubConversationGateway(createdConversation);
        using var context = new BunitContext();
        context.Services.AddLogging();
        context.Services.AddCanDoItAllBaseLib();
        context.Services.AddConversationShell();
        var shell = context.Services.GetRequiredService<IConversationShellCoordinator>();
        var catalogInvalidator = new LlmChatDefinitionCatalogInvalidationHub();
        await using var contributor = new LlmChatConversationShellContributor(
            definitions,
            conversations,
            new AllowAllAuthorization(),
            catalogInvalidator,
            shell,
            context.Services.GetRequiredService<DialogService>(),
            context.Services.GetRequiredService<NotificationService>(),
            new LlmChatConversationWorkspaceTests.StubConversationEditorAccess(), NullLogger<LlmChatConversationShellContributor>.Instance);

        await contributor.InitializeAsync();

        var initial = contributor.Snapshot();
        var available = Assert.Single(initial.Available);
        Assert.Equal(ConversationParticipantKind.Chat, available.Kind);
        Assert.Contains(initial.StatusBadges, badge => badge.Text == "No application context");
        Assert.Empty(initial.Windows);

        var createAction = available.Presentation.Actions.Single(action => action.Key.Value == "new-chat");
        await contributor.HandleParticipantActionAsync(
            new(available.Presentation.Participant.Key, createAction.Key));

        Assert.Equal(definitionId, conversations.CreatedDefinitionId);
        var open = contributor.Snapshot();
        var window = Assert.Single(open.Windows);
        var staleArchive = contributor.HandleActiveActionAsync(new(open.Active[0].Presentation.Key,
            open.Active[0].Presentation.Actions.Single(action => action.Key.Value == "archive").Key,
            open.Active[0].Presentation.Version + 1));
        try {
            Assert.True(staleArchive.IsCompleted);
            Assert.Empty(context.Services.GetRequiredService<DialogService>().Dialogs);
        } finally {
            foreach (var dialog in context.Services.GetRequiredService<DialogService>().Dialogs.ToArray()) {
                await dialog.CloseAsync(false);
            }
            await staleArchive;
        }
        conversations.ListedConversations = [createdConversation with { Title = "Peer renamed conversation", ConcurrencyToken = 5 }];
        await contributor.Snapshot().Refresh!(CancellationToken.None);
        Assert.Equal("Peer renamed conversation", Assert.Single(contributor.Snapshot().Active).Presentation.DisplayName);
        Assert.Equal(5, Assert.Single(contributor.Snapshot().Active).Presentation.Version);
        Assert.Equal(conversationId, window.Parameters[nameof(LlmChatFloatingConversationContent.ConversationId)]);
        Assert.Single(window.Parameters);
        Assert.Equal(
            new ConversationShellWindowKey(
                LlmChatConversationShellContributor.SourceIdentifier,
                LlmChatConversationShellContributor.BuildWindowId(conversationId)),
            shell.Snapshot().FocusedWindow);

        await contributor.HandleWindowCloseAsync(window.Key.WindowId);

        var hidden = contributor.Snapshot();
        var active = Assert.Single(hidden.Active);
        Assert.True(Assert.Single(hidden.Windows).KeepContentMounted);
        Assert.Null(shell.Snapshot().FocusedWindow);

        var openAction = active.Presentation.Actions.Single(action => action.Key.Value == "open");
        await contributor.HandleActiveActionAsync(new(active.Presentation.Key, openAction.Key, active.Presentation.Version));

        Assert.Single(contributor.Snapshot().Windows);
        Assert.Equal(window.Key, shell.Snapshot().FocusedWindow);

        conversations.CreateResult = createdConversation with { ConversationId = Guid.NewGuid() };
        await contributor.HandleParticipantActionAsync(new(available.Presentation.Participant.Key, createAction.Key));
        var both = contributor.Snapshot();
        Assert.Equal(2, both.Windows.Count);
        Assert.All(both.Windows, item => Assert.True(shell.Snapshot().IsOpen(item.Key)));
        Assert.All(both.Active, item => Assert.Contains(item.Presentation.Badges, badge => badge.Text == "Open"));
        await contributor.HandleWindowCloseAsync(window.Key.WindowId);
        Assert.False(shell.Snapshot().IsOpen(window.Key));
        var other = both.Windows.Single(item => item.Key != window.Key);
        Assert.True(shell.Snapshot().IsOpen(other.Key));
        Assert.Contains(contributor.Snapshot().Active.Single(item => item.Presentation.Key == active.Presentation.Key)
            .Presentation.Badges, badge => badge.Text == "Kept active");

        shell.FocusWindow(window.Key.SourceId, window.Key.WindowId);
        Assert.True(shell.Snapshot().IsOpen(other.Key));
        Assert.All(contributor.Snapshot().Active, item => Assert.Contains(item.Presentation.Badges, badge => badge.Text == "Open"));
    }

    [Fact]
    public async Task Definition_hint_marks_the_catalog_stale_until_an_explicit_bounded_refresh()
    {
        var definition = new LlmChatDefinitionListItem(
            Guid.NewGuid(),
            "Draft assistant",
            "Becomes available after activation.",
            string.Empty,
            LlmChatDefinitionStatus.Draft,
            1,
            1,
            DateTimeOffset.Parse("2026-08-18T10:00:00Z"),
            ["draft"]);
        var definitions = new StubDefinitionGateway(definition);
        var conversations = new StubConversationGateway(null);
        var catalogInvalidator = new LlmChatDefinitionCatalogInvalidationHub();
        using var context = new BunitContext();
        context.Services.AddLogging();
        context.Services.AddCanDoItAllBaseLib();
        context.Services.AddConversationShell();
        await using var contributor = new LlmChatConversationShellContributor(
            definitions,
            conversations,
            new AllowAllAuthorization(),
            catalogInvalidator,
            context.Services.GetRequiredService<IConversationShellCoordinator>(),
            context.Services.GetRequiredService<DialogService>(),
            context.Services.GetRequiredService<NotificationService>(),
            new LlmChatConversationWorkspaceTests.StubConversationEditorAccess(), NullLogger<LlmChatConversationShellContributor>.Instance);

        await contributor.InitializeAsync();
        Assert.Empty(contributor.Snapshot().Available);

        definitions.Definition = definition with
        {
            Status = LlmChatDefinitionStatus.Active,
            ConcurrencyToken = 2,
            Decision = new LlmChatDecisionPreset(DecisionProtocol.Ollama, 0.5),
            UpdatedAtUtc = DateTimeOffset.Parse("2026-08-18T10:01:00Z")
        };
        var refreshed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        contributor.Changed += (_, _) => refreshed.TrySetResult();

        catalogInvalidator.Invalidate(definitions.Definition);
        await refreshed.Task.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Empty(contributor.Snapshot().Available);
        Assert.True(contributor.Snapshot().UpdatesAvailable);
        Assert.Equal(1, definitions.ListCalls);
        Assert.Equal(1, conversations.ListCalls);
        await contributor.Snapshot().Refresh!(CancellationToken.None);
        var available = Assert.Single(contributor.Snapshot().Available);
        Assert.Equal(definition.Name, available.Presentation.Participant.DisplayName);
        Assert.Contains(available.Presentation.Participant.Badges, badge => badge.Text == "Decision");
        Assert.Equal(2, definitions.ListCalls);
        Assert.Equal(2, conversations.ListCalls);
        Assert.False(contributor.Snapshot().UpdatesAvailable);
    }

    private sealed class AllowAllAuthorization : ILlmChatUiAuthorizationFacade
    {
        public ValueTask<LlmChatUiAuthorizationSnapshot> GetAsync(
            CancellationToken cancellationToken = default)
            => ValueTask.FromResult(new LlmChatUiAuthorizationSnapshot(true, true, true));

        public ValueTask<bool> IsAllowedAsync(
            LlmChatUiPermission permission,
            CancellationToken cancellationToken = default)
            => ValueTask.FromResult(true);
    }

    private sealed class StubDefinitionGateway(LlmChatDefinitionListItem definition)
        : ILlmChatDefinitionUiGateway
    {
        public LlmChatDefinitionListItem Definition { get; set; } = definition;

        public int ListCalls { get; private set; }

        public Task Delay { get; init; } = Task.CompletedTask;

        public async Task<LlmChatUiResult<LlmChatPage<LlmChatDefinitionListItem, LlmChatDefinitionCursor>>> ListPageAsync(
            LlmChatDefinitionQuery query,
            CancellationToken cancellationToken = default)
        {
            ListCalls++;
            await Delay;
            return LlmChatUiResult<LlmChatPage<LlmChatDefinitionListItem, LlmChatDefinitionCursor>>.Success(new([Definition], null));
        }

        public Task<LlmChatUiResult<LlmChatDefinitionListItem>> GetAsync(
            Guid definitionId,
            CancellationToken cancellationToken = default)
            => Task.FromResult(LlmChatUiResult<LlmChatDefinitionListItem>.Success(Definition));

        public Task<LlmChatUiResult<LlmChatDefinitionEditor>> GetEditorAsync(
            Guid definitionId,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<LlmChatUiResult<LlmChatDefinitionEditor>> CreateAsync(
            LlmChatDefinitionMutation mutation,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<LlmChatUiResult<LlmChatDefinitionEditor>> UpdateAsync(
            Guid definitionId,
            LlmChatDefinitionMutation mutation,
            long expectedConcurrencyToken,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<LlmChatUiResult<LlmChatDefinitionListItem>> ChangeStatusAsync(
            Guid definitionId,
            LlmChatDefinitionStatus status,
            long expectedConcurrencyToken,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }

    private sealed class StubConversationGateway(LlmChatConversationListItem? createdConversation)
        : ILlmChatConversationUiGateway
    {
        public Task<LlmChatUiResult<LlmChatVoiceSettings>> GetVoiceAsync(Guid conversationId, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Guid? CreatedDefinitionId { get; private set; }
        public LlmChatConversationListItem? CreateResult { get; set; } = createdConversation;

        public int ListCalls { get; private set; }
        public IReadOnlyList<LlmChatConversationListItem> ListedConversations { get; set; } = [];

        public Task<LlmChatUiResult<LlmChatPage<LlmChatConversationListItem, LlmChatConversationCursor>>> ListPageAsync(
            LlmChatConversationQuery query,
            CancellationToken cancellationToken = default)
        {
            ListCalls++;
            return Task.FromResult(
                LlmChatUiResult<LlmChatPage<LlmChatConversationListItem, LlmChatConversationCursor>>.Success(
                    new(ListedConversations, null)));
        }

        public Task<LlmChatUiResult<LlmChatConversationView>> GetAsync(
            Guid conversationId,
            LlmChatTranscriptQuery transcriptQuery,
            CancellationToken cancellationToken = default)
            => Task.FromResult(LlmChatUiResult<LlmChatConversationView>.Success(new(CreateResult!, [], null)));

        public Task<LlmChatUiResult<LlmChatConversationView>> CreateAsync(
            Guid definitionId,
            string title,
            CancellationToken cancellationToken = default)
        {
            CreatedDefinitionId = definitionId;
            if (CreateResult is null)
            {
                throw new NotSupportedException();
            }

            return Task.FromResult(LlmChatUiResult<LlmChatConversationView>.Success(
                new(CreateResult, [], null)));
        }

        public Task<LlmChatUiResult<LlmChatConversationView>> RenameAsync(
            Guid conversationId,
            string title,
            long expectedConcurrencyToken,
            long expectedTranscriptRevision,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<LlmChatUiResult<LlmChatConversationView>> ArchiveAsync(
            Guid conversationId,
            long expectedConcurrencyToken,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }
}
