using CanDoItAll.AgentFramework.Llm.Abstractions;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Application;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Ports;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Common;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Conversations;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Definitions;
using CanDoItAll.SharedKernel;
using Microsoft.Extensions.Logging;

namespace CanDoItAll.AgentFramework.Llm.SimpleChats.Components;

public sealed record LlmChatConversationListItem(
    Guid ConversationId,
    Guid DefinitionId,
    int DefinitionRevision,
    string Title,
    string DefinitionName,
    LlmConversationProviderSnapshot ProviderModel,
    LlmChatConversationStatus Status,
    LlmChatConversationOrigin Origin,
    long ConcurrencyToken,
    long TranscriptRevision,
    Guid? ActiveOperationId,
    DateTimeOffset UpdatedAtUtc) {
    public LlmChatUsage? Usage { get; init; }
}

public sealed record LlmChatMessageListItem(
    Guid EntryId,
    Guid TurnId,
    LlmMessageRole Role,
    string Text,
    DateTimeOffset CreatedAtUtc,
    string Model);

public sealed record LlmChatConversationView(
    LlmChatConversationListItem Conversation,
    IReadOnlyList<LlmChatMessageListItem> Messages,
    LlmChatTranscriptCursor? NextMessageCursor);

public interface ILlmChatConversationUiGateway
{
    Task<LlmChatUiResult<LlmChatVoiceSettings>> GetVoiceAsync(Guid conversationId, CancellationToken cancellationToken = default);

    Task<LlmChatUiResult<LlmChatPage<LlmChatConversationListItem, LlmChatConversationCursor>>> ListPageAsync(
        LlmChatConversationQuery query,
        CancellationToken cancellationToken = default);

    Task<LlmChatUiResult<LlmChatConversationView>> GetAsync(
        Guid conversationId,
        LlmChatTranscriptQuery transcriptQuery,
        CancellationToken cancellationToken = default);

    Task<LlmChatUiResult<LlmChatConversationView>> CreateAsync(
        Guid definitionId,
        string title,
        CancellationToken cancellationToken = default);

    Task<LlmChatUiResult<LlmChatConversationView>> RenameAsync(
        Guid conversationId,
        string title,
        long expectedConcurrencyToken,
        long expectedTranscriptRevision,
        CancellationToken cancellationToken = default);

    Task<LlmChatUiResult<LlmChatConversationView>> ArchiveAsync(
        Guid conversationId,
        long expectedConcurrencyToken,
        CancellationToken cancellationToken = default);
}

public sealed class LlmChatConversationUiGateway(
    ILlmChatConversationApplicationService conversations,
    ILlmChatUiAuthorizationFacade authorization,
    ILogger<LlmChatConversationUiGateway> logger,
    ILlmChatUiConversationScope? scope = null,
    ILlmChatUsage? usage = null, Models.IInferenceCatalog? availability = null) : ILlmChatConversationUiGateway
{
    public async Task<LlmChatUiResult<LlmChatVoiceSettings>> GetVoiceAsync(Guid conversationId, CancellationToken cancellationToken = default) {
        if (!await authorization.IsAllowedAsync(LlmChatUiPermission.Execute, cancellationToken)) {
            return LlmChatUiResultMapper.Forbidden<LlmChatVoiceSettings>(LlmChatUiPermission.Execute);
        }
        if (!TryCreateId(conversationId, out var id) ||
            scope is not null && !await scope.CanAccessAsync(conversationId, null, cancellationToken)) {
            return LlmChatUiResultMapper.Invalid<LlmChatVoiceSettings>("Select a valid Simple Chat conversation.");
        }
        var result = await conversations.GetAsync(id, cancellationToken).ConfigureAwait(false);
        if (result.IsSuccess && result.Value!.Conversation.Status != LlmChatConversationStatus.Active) {
            return LlmChatUiResultMapper.Invalid<LlmChatVoiceSettings>("The conversation is read-only.");
        }
        return LlmChatUiResultMapper.Map(result, details => details.Voice ?? new LlmChatVoiceSettings(false));
    }

    public async Task<LlmChatUiResult<LlmChatPage<LlmChatConversationListItem, LlmChatConversationCursor>>> ListPageAsync(
        LlmChatConversationQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (!await authorization.IsAllowedAsync(LlmChatUiPermission.Read, cancellationToken))
        {
            return LlmChatUiResultMapper.Forbidden<LlmChatPage<LlmChatConversationListItem, LlmChatConversationCursor>>(
                LlmChatUiPermission.Read);
        }

        if (scope is not null) {
            query = query with { OwnerAccountId = await scope.CurrentOwnerAsync(cancellationToken) };
        }
        var selection = availability is { Filtering: true }
            ? await availability.ReadAsync(cancellationToken, Models.InferenceAudience.Conversations) : null;
        while (true) {
            var result = await conversations.ListPageAsync(query, cancellationToken).ConfigureAwait(false);
            var page = LlmChatUiResultMapper.Map(result, source => new LlmChatPage<LlmChatConversationListItem, LlmChatConversationCursor>(
                [.. source.Items.Where(item => selection is null ||
                    item.Conversation.Status == LlmChatConversationStatus.Active &&
                    selection.Includes(item.ProviderModel.ProviderId, Models.AgentProviderOperationKind.CompleteChat, item.ProviderModel.Model))
                    .Select(ToListItem)], source.NextCursor));
            if (selection is null || page.Value is not { Items.Count: 0, NextCursor: { } cursor } || cursor == query.Cursor) {
                return page;
            }
            query = new(query.Take, query.DefinitionId, cursor) {
                Filter = query.Filter,
                OwnerAccountId = query.OwnerAccountId,
                UnavailableDefinitionIds = query.UnavailableDefinitionIds
            };
        }
    }

    public async Task<LlmChatUiResult<LlmChatConversationView>> GetAsync(
        Guid conversationId,
        LlmChatTranscriptQuery transcriptQuery,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(transcriptQuery);
        if (!await authorization.IsAllowedAsync(LlmChatUiPermission.Read, cancellationToken))
        {
            return LlmChatUiResultMapper.Forbidden<LlmChatConversationView>(LlmChatUiPermission.Read);
        }

        if (!TryCreateId(conversationId, out var id) ||
            scope is not null && !await scope.CanAccessAsync(conversationId, null, cancellationToken))
        {
            return LlmChatUiResultMapper.Invalid<LlmChatConversationView>("Select a valid Simple Chat conversation.");
        }

        var result = await conversations.GetAsync(id, transcriptQuery, cancellationToken).ConfigureAwait(false);
        var mapped = LlmChatUiResultMapper.Map(result, ToView);
        if (usage is null || mapped.Value is not { } view || view.Messages.Count == 0) {
            return mapped;
        }
        Guid? owner = scope is null ? null : await scope.CurrentOwnerAsync(cancellationToken);
        var summary = await usage.SummarizeAsync(owner, conversationId, DateTimeOffset.MinValue, cancellationToken);
        return LlmChatUiResult<LlmChatConversationView>.Success(view with {
            Conversation = view.Conversation with { Usage = summary }
        }, mapped.Warning);
    }

    public async Task<LlmChatUiResult<LlmChatConversationView>> CreateAsync(
        Guid definitionId,
        string title,
        CancellationToken cancellationToken = default)
    {
        if (!await authorization.IsAllowedAsync(LlmChatUiPermission.Manage, cancellationToken))
        {
            return LlmChatUiResultMapper.Forbidden<LlmChatConversationView>(LlmChatUiPermission.Manage);
        }

        if (definitionId == Guid.Empty)
        {
            return LlmChatUiResultMapper.Invalid<LlmChatConversationView>("Select a valid Simple Chat definition.");
        }

        Guid? owner = scope is null ? null : await scope.CurrentOwnerAsync(cancellationToken);
        return await WriteAsync(() => conversations.CreateAsync(
            new(new(definitionId), title, LlmChatConversationOrigin.Application) { OwnerAccountId = owner },
            cancellationToken));
    }

    public async Task<LlmChatUiResult<LlmChatConversationView>> RenameAsync(
        Guid conversationId,
        string title,
        long expectedConcurrencyToken,
        long expectedTranscriptRevision,
        CancellationToken cancellationToken = default)
    {
        if (!await authorization.IsAllowedAsync(LlmChatUiPermission.Manage, cancellationToken))
        {
            return LlmChatUiResultMapper.Forbidden<LlmChatConversationView>(LlmChatUiPermission.Manage);
        }

        if (!TryCreateId(conversationId, out var id) ||
            scope is not null && !await scope.CanAccessAsync(conversationId, null, cancellationToken))
        {
            return LlmChatUiResultMapper.Invalid<LlmChatConversationView>("Select a valid Simple Chat conversation.");
        }

        return await WriteAsync(() => conversations.RenameAsync(
            new(id, title, expectedConcurrencyToken, expectedTranscriptRevision),
            cancellationToken));
    }

    public async Task<LlmChatUiResult<LlmChatConversationView>> ArchiveAsync(
        Guid conversationId,
        long expectedConcurrencyToken,
        CancellationToken cancellationToken = default)
    {
        if (!await authorization.IsAllowedAsync(LlmChatUiPermission.Manage, cancellationToken))
        {
            return LlmChatUiResultMapper.Forbidden<LlmChatConversationView>(LlmChatUiPermission.Manage);
        }

        if (!TryCreateId(conversationId, out var id) ||
            scope is not null && !await scope.CanAccessAsync(conversationId, null, cancellationToken))
        {
            return LlmChatUiResultMapper.Invalid<LlmChatConversationView>("Select a valid Simple Chat conversation.");
        }

        return await WriteAsync(() => conversations.ArchiveAsync(
            new(id, expectedConcurrencyToken),
            cancellationToken));
    }

    private async Task<LlmChatUiResult<LlmChatConversationView>> WriteAsync(Func<Task<Result<LlmChatConversationDetails>>> write) {
        try {
            return LlmChatUiResultMapper.Map(await write().ConfigureAwait(false), ToView);
        } catch (LlmChatCommittedException<Result<LlmChatConversationDetails>> exception) when (exception.Accepted.IsSuccess) {
            var accepted = exception.Accepted.Value!;
            logger.LogWarning("Conversation {ConversationId} committed; secondary processing failed with {FailureType}.",
                accepted.Conversation.Id.Value, exception.InnerException?.GetType().Name);
            return LlmChatUiResult<LlmChatConversationView>.Success(ToView(accepted),
                "The conversation change is saved, but updates require a refresh. Do not repeat the command to reconcile.");
        }
    }

    private static bool TryCreateId(Guid value, out LlmChatConversationId id)
    {
        if (value == Guid.Empty)
        {
            id = default;
            return false;
        }

        id = new(value);
        return true;
    }

    private static LlmChatConversationListItem ToListItem(LlmChatConversationDetails details)
        => new(
            details.Conversation.Id.Value,
            details.Conversation.DefinitionId.Value,
            details.Conversation.DefinitionRevision.Value,
            details.Conversation.Title,
            details.DefinitionName,
            details.ProviderModel,
            details.Conversation.Status,
            details.Conversation.Origin,
            details.Conversation.ConcurrencyToken,
            details.Transcript.TranscriptRevision,
            details.ActiveOperationId?.Value,
            details.Conversation.UpdatedAtUtc);

    private static LlmChatConversationView ToView(LlmChatConversationDetails details)
        => new(
            ToListItem(details),
            [.. details.TranscriptMessages
                .Where(message => message.Role is LlmMessageRole.User or LlmMessageRole.Assistant)
                .Select(message => new LlmChatMessageListItem(
                    message.EntryId,
                    message.TurnId,
                    message.Role,
                    message.Text,
                    message.CreatedAtUtc,
                    message.Model))],
            details.NextMessageCursor);
}
