using CanDoItAll.AgentFramework.Llm.SimpleChats.Common;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Components;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Operations;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Ports;
using CanDoItAll.AgentFramework.ProviderHistory;

namespace CanDoItAll.Tests.Components.LlmChats;

public sealed class LlmChatMicrophoneAccessTests {
    [Fact]
    public async Task Local_microphone_is_bound_to_one_selection_even_after_returning_to_the_same_chat() {
        var id = Guid.NewGuid();
        var other = Guid.NewGuid();
        await using var session = Create();
        await session.OpenCatalogAsync();
        await session.OpenSelectionAsync(id);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => session.OpenMicrophoneAsync(other, default));
        var opening = await session.OpenMicrophoneAsync(id, default);
        Assert.Null(await session.ResolveMicrophoneCallerAsync(id, default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => session.OpenMicrophoneAsync(id, default));
        await session.OpenSelectionAsync(other);
        Assert.False(opening.IsCurrent);
        await session.OpenSelectionAsync(id);
        var replacement = await session.OpenMicrophoneAsync(id, default);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => session.AuthorizeMicrophoneAsync(opening, id, default).AsTask());
        session.Retire(replacement);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => session.ResolveMicrophoneCallerAsync(id, default));
    }

    [Fact]
    public async Task Account_microphone_requires_an_execution_authority_to_attribute_the_caller() {
        var id = Guid.NewGuid();
        await using var session = Create(new Account(id));
        await session.OpenCatalogAsync();
        await session.OpenSelectionAsync(id);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => session.OpenMicrophoneAsync(id, default));
    }

    [Fact]
    public async Task Account_microphone_resolves_the_conversation_owner_and_rechecks_access_while_streaming() {
        var id = Guid.NewGuid();
        var account = new Account(id);
        await using var session = Create(account, account);
        await session.OpenCatalogAsync();
        await session.OpenSelectionAsync(id);
        var opening = await session.OpenMicrophoneAsync(id, default);
        Assert.Same(account.Caller, await session.ResolveMicrophoneCallerAsync(id, default));
        account.Allowed = false;
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => session.AuthorizeMicrophoneAsync(opening, id, default).AsTask());
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => session.ResolveMicrophoneCallerAsync(id, default));
    }

    [Fact]
    public async Task Switching_chat_during_ownership_validation_rejects_the_pending_microphone_opening() {
        var id = Guid.NewGuid();
        var account = new Account(id);
        await using var session = Create(account, account);
        await session.OpenCatalogAsync();
        await session.OpenSelectionAsync(id);
        account.OnAccess = () => session.OpenSelectionAsync(Guid.NewGuid());
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => session.OpenMicrophoneAsync(id, default));
    }

    private static LlmChatConversationAccessSession Create(ILlmChatUiConversationScope? scope = null, ILlmChatExecutionAuthority? authority = null)
        => new(new LlmChatConversationWorkspaceTests.StubConversationEditorAccess(), () => Task.CompletedTask, () => Task.CompletedTask,
            scope, authority);

    private sealed class Account(Guid id) : ILlmChatUiConversationScope, ILlmChatExecutionAuthority {
        private readonly Guid owner = Guid.NewGuid();
        public HistoryCaller Caller { get; } = new(HistoryAuthenticationKind.LegacyAuthenticated, Subject: "account");
        public bool Allowed { get; set; } = true;
        public Func<Task>? OnAccess { get; set; }
        public ValueTask<Guid> CurrentOwnerAsync(CancellationToken token) => ValueTask.FromResult(owner);

        public async Task<bool> CanAccessAsync(Guid? conversationId, Guid? operationId, CancellationToken token) {
            if (OnAccess is { } onAccess) {
                await onAccess();
            }
            return Allowed && conversationId == id && operationId is null;
        }

        public ValueTask<HistoryCaller> ResolveOwnerAsync(LlmChatConversationId conversation, Guid ownerAccountId, CancellationToken token) {
            Assert.Equal(new LlmChatConversationId(id), conversation);
            Assert.Equal(owner, ownerAccountId);
            return ValueTask.FromResult(Caller);
        }

        public ValueTask RequireAsync(LlmChatOperation operation, LlmChatDefinitionId definition, bool protectedTransfer, CancellationToken token)
            => throw new NotSupportedException();
    }
}
