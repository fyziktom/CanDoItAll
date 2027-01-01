using CanDoItAll.AgentFramework.Llm.Abstractions;
using Catalog = CanDoItAll.AgentFramework.Models.IInferenceCatalog;
using Operation = CanDoItAll.AgentFramework.Models.AgentProviderOperationKind;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Application;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Common;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Definitions;
using CanDoItAll.SharedKernel;
using Microsoft.Extensions.Logging;

namespace CanDoItAll.AgentFramework.Llm.SimpleChats.Components;

public enum LlmChatUiResponseFormatKind
{
    Text,
    Json,
    JsonSchema
}

public sealed record LlmChatDefinitionMutation(
    string Name,
    string Summary,
    string AvatarImageUrl,
    string SystemPrompt,
    Guid ProviderProfileId,
    string Model,
    double? Temperature,
    LlmChatThinkingEffort? ThinkingEffort,
    string ModelParameterConfigurationJson,
    TimeSpan? Timeout,
    LlmChatUiResponseFormatKind ResponseFormat,
    string SchemaJson,
    string SchemaName,
    string SchemaDescription,
    string RevisionReason,
    IReadOnlyList<string> Tags,
    LlmChatDecisionPreset? Decision = null,
    LlmChatVoiceSettings? Voice = null);

public sealed record LlmChatDefinitionListItem(
    Guid DefinitionId,
    string Name,
    string Summary,
    string AvatarImageUrl,
    LlmChatDefinitionStatus Status,
    int Revision,
    long ConcurrencyToken,
    DateTimeOffset UpdatedAtUtc,
    IReadOnlyList<string> Tags,
    LlmChatDecisionPreset? Decision = null) {
    public string Model { get; init; } = string.Empty;
}

public sealed record LlmChatDefinitionEditor(
    LlmChatDefinitionListItem Definition,
    string SystemPrompt,
    Guid ProviderProfileId,
    string ProviderName,
    string Model,
    double? Temperature,
    LlmChatThinkingEffort? ThinkingEffort,
    string ModelParameterConfigurationJson,
    TimeSpan? Timeout,
    LlmChatUiResponseFormatKind ResponseFormat,
    string SchemaJson,
    string SchemaName,
    string SchemaDescription,
    string RevisionReason,
    LlmChatVoiceSettings? Voice = null);

public interface ILlmChatDefinitionUiGateway
{
    Task<LlmChatUiResult<LlmChatPage<LlmChatDefinitionListItem, LlmChatDefinitionCursor>>> ListPageAsync(
        LlmChatDefinitionQuery query,
        CancellationToken cancellationToken = default);

    Task<LlmChatUiResult<LlmChatDefinitionListItem>> GetAsync(
        Guid definitionId,
        CancellationToken cancellationToken = default);

    Task<LlmChatUiResult<LlmChatDefinitionEditor>> GetEditorAsync(
        Guid definitionId,
        CancellationToken cancellationToken = default);

    Task<LlmChatUiResult<LlmChatDefinitionEditor>> CreateAsync(
        LlmChatDefinitionMutation mutation,
        CancellationToken cancellationToken = default);

    Task<LlmChatUiResult<LlmChatDefinitionEditor>> UpdateAsync(
        Guid definitionId,
        LlmChatDefinitionMutation mutation,
        long expectedConcurrencyToken,
        CancellationToken cancellationToken = default);

    Task<LlmChatUiResult<LlmChatDefinitionListItem>> ChangeStatusAsync(
        Guid definitionId,
        LlmChatDefinitionStatus status,
        long expectedConcurrencyToken,
        CancellationToken cancellationToken = default);
}

public sealed class LlmChatDefinitionUiGateway(
    ILlmChatDefinitionApplicationService definitions,
    ILlmChatUiAuthorizationFacade authorization,
    ILlmChatDefinitionCatalogInvalidator catalogInvalidator, ILogger<LlmChatDefinitionUiGateway> logger,
    Catalog? availability = null) : ILlmChatDefinitionUiGateway
{
    public async Task<LlmChatUiResult<LlmChatPage<LlmChatDefinitionListItem, LlmChatDefinitionCursor>>> ListPageAsync(
        LlmChatDefinitionQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (!await authorization.IsAllowedAsync(LlmChatUiPermission.Read, cancellationToken))
        {
            return LlmChatUiResultMapper.Forbidden<LlmChatPage<LlmChatDefinitionListItem, LlmChatDefinitionCursor>>(
                LlmChatUiPermission.Read);
        }

        var selection = availability is { Filtering: true }
            ? await availability.ReadAsync(cancellationToken, Models.InferenceAudience.SimpleChats) : null;
        while (true) {
            var result = await definitions.ListPageAsync(query, cancellationToken).ConfigureAwait(false);
            var page = LlmChatUiResultMapper.Map(result, source => new LlmChatPage<LlmChatDefinitionListItem, LlmChatDefinitionCursor>(
                [.. source.Items.Where(item => selection is null ||
                    item.Definition.Status == LlmChatDefinitionStatus.Active && selection.Includes(item.Revision.ProviderProfileId,
                        item.Revision.Decision is null ? Operation.CompleteChat : Operation.Decide, item.Revision.Model)).Select(ToListItem)],
                source.NextCursor));
            if (selection is null || page.Value is not { Items.Count: 0, NextCursor: { } cursor } || cursor == query.Cursor) {
                return page;
            }
            query = new(query.Take, query.Status, cursor, query.SearchText, query.Tags) {
                OnlyApiAvailable = query.OnlyApiAvailable,
                UnavailableDefinitionIds = query.UnavailableDefinitionIds
            };
        }
    }

    public async Task<LlmChatUiResult<LlmChatDefinitionListItem>> GetAsync(
        Guid definitionId,
        CancellationToken cancellationToken = default)
    {
        if (!await authorization.IsAllowedAsync(LlmChatUiPermission.Read, cancellationToken))
        {
            return LlmChatUiResultMapper.Forbidden<LlmChatDefinitionListItem>(LlmChatUiPermission.Read);
        }

        if (!TryCreateId(definitionId, out var id))
        {
            return LlmChatUiResultMapper.Invalid<LlmChatDefinitionListItem>("Select a valid Simple Chat definition.");
        }

        var result = await definitions.GetAsync(id, cancellationToken).ConfigureAwait(false);
        return LlmChatUiResultMapper.Map(result, ToListItem);
    }

    public async Task<LlmChatUiResult<LlmChatDefinitionEditor>> GetEditorAsync(
        Guid definitionId,
        CancellationToken cancellationToken = default)
    {
        if (!await authorization.IsAllowedAsync(LlmChatUiPermission.Manage, cancellationToken))
        {
            return LlmChatUiResultMapper.Forbidden<LlmChatDefinitionEditor>(LlmChatUiPermission.Manage);
        }

        if (!TryCreateId(definitionId, out var id))
        {
            return LlmChatUiResultMapper.Invalid<LlmChatDefinitionEditor>("Select a valid Simple Chat definition.");
        }

        var result = await definitions.GetAsync(id, cancellationToken).ConfigureAwait(false);
        return LlmChatUiResultMapper.Map(result, ToEditor);
    }

    public async Task<LlmChatUiResult<LlmChatDefinitionEditor>> CreateAsync(
        LlmChatDefinitionMutation mutation,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(mutation);
        if (!await authorization.IsAllowedAsync(LlmChatUiPermission.Manage, cancellationToken))
        {
            return LlmChatUiResultMapper.Forbidden<LlmChatDefinitionEditor>(LlmChatUiPermission.Manage);
        }

        return await WriteAsync(() => definitions.CreateAsync(new CreateLlmChatDefinitionCommand(
            mutation.Name,
            mutation.Summary,
            mutation.AvatarImageUrl,
            mutation.SystemPrompt,
            mutation.ProviderProfileId,
            mutation.Model,
            ToSettings(mutation),
            mutation.Timeout,
            ToResponseFormat(mutation),
            mutation.RevisionReason,
            mutation.Tags, mutation.Decision, mutation.Voice), cancellationToken), ToEditor, static editor => editor.Definition).ConfigureAwait(false);
    }

    public async Task<LlmChatUiResult<LlmChatDefinitionEditor>> UpdateAsync(
        Guid definitionId,
        LlmChatDefinitionMutation mutation,
        long expectedConcurrencyToken,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(mutation);
        if (!await authorization.IsAllowedAsync(LlmChatUiPermission.Manage, cancellationToken))
        {
            return LlmChatUiResultMapper.Forbidden<LlmChatDefinitionEditor>(LlmChatUiPermission.Manage);
        }

        if (!TryCreateId(definitionId, out var id))
        {
            return LlmChatUiResultMapper.Invalid<LlmChatDefinitionEditor>("Select a valid Simple Chat definition.");
        }

        return await WriteAsync(() => definitions.UpdateAsync(new UpdateLlmChatDefinitionCommand(
            id,
            mutation.Name,
            mutation.Summary,
            mutation.AvatarImageUrl,
            mutation.SystemPrompt,
            mutation.ProviderProfileId,
            mutation.Model,
            ToSettings(mutation),
            mutation.Timeout,
            ToResponseFormat(mutation),
            mutation.RevisionReason,
            expectedConcurrencyToken,
            mutation.Tags, mutation.Decision, mutation.Voice), cancellationToken), ToEditor, static editor => editor.Definition).ConfigureAwait(false);
    }

    public async Task<LlmChatUiResult<LlmChatDefinitionListItem>> ChangeStatusAsync(
        Guid definitionId,
        LlmChatDefinitionStatus status,
        long expectedConcurrencyToken,
        CancellationToken cancellationToken = default)
    {
        if (!await authorization.IsAllowedAsync(LlmChatUiPermission.Manage, cancellationToken))
        {
            return LlmChatUiResultMapper.Forbidden<LlmChatDefinitionListItem>(LlmChatUiPermission.Manage);
        }

        if (!TryCreateId(definitionId, out var id))
        {
            return LlmChatUiResultMapper.Invalid<LlmChatDefinitionListItem>("Select a valid Simple Chat definition.");
        }

        return await WriteAsync(() => definitions.ChangeStatusAsync(
            new ChangeLlmChatDefinitionStatusCommand(id, status, expectedConcurrencyToken),
            cancellationToken), ToListItem, static definition => definition).ConfigureAwait(false);
    }

    private async Task<LlmChatUiResult<T>> WriteAsync<T>(Func<Task<Result<LlmChatDefinitionDetails>>> write,
        Func<LlmChatDefinitionDetails, T> map, Func<T, LlmChatDefinitionListItem> identity) {
        LlmChatUiResult<T> result;
        try {
            result = LlmChatUiResultMapper.Map(await write().ConfigureAwait(false), map);
        } catch (LlmChatCommittedException<Result<LlmChatDefinitionDetails>> exception) when (exception.Accepted.IsSuccess) {
            logger.LogWarning("Simple Chat definition {DefinitionId} is saved; secondary update failed with {FailureType}.",
                exception.Accepted.Value!.Definition.Id.Value, exception.InnerException?.GetType().Name);
            result = LlmChatUiResult<T>.Success(map(exception.Accepted.Value), exception.Message);
        }
        return InvalidateCatalogAfterSuccess(result, identity);
    }

    private LlmChatUiResult<T> InvalidateCatalogAfterSuccess<T>(
        LlmChatUiResult<T> result,
        Func<T, LlmChatDefinitionListItem> resolveDefinition)
    {
        if (result is { IsSuccess: true, Value: { } value })
        {
            try {
                catalogInvalidator.Invalidate(resolveDefinition(value));
            } catch (Exception exception) {
                logger.LogWarning("Simple Chat definition {DefinitionId} is saved; local catalog notification failed with {FailureType}.",
                    resolveDefinition(value).DefinitionId, exception.GetType().Name);
                return LlmChatUiResult<T>.Success(value, "The definition is saved, but catalog updates require a refresh. Do not repeat the save to reconcile.");
            }
        }

        return result;
    }

    private static bool TryCreateId(Guid value, out LlmChatDefinitionId id)
    {
        if (value == Guid.Empty)
        {
            id = default;
            return false;
        }

        id = new(value);
        return true;
    }

    private static LlmChatDefinitionListItem ToListItem(LlmChatDefinitionDetails details)
        => new(
            details.Definition.Id.Value,
            details.Definition.Name,
            details.Definition.Summary,
            details.Definition.AvatarImageUrl,
            details.Definition.Status,
            details.Definition.CurrentRevision.Value,
            details.Definition.ConcurrencyToken,
            details.Definition.UpdatedAtUtc,
            details.EffectiveTags, details.Revision.Decision) { Model = details.Revision.Model };

    private static LlmChatDefinitionEditor ToEditor(LlmChatDefinitionDetails details)
    {
        var revision = details.Revision;
        var (kind, schemaJson, schemaName, schemaDescription) = FromResponseFormat(revision.ResponseFormat);
        return new(
            ToListItem(details),
            revision.SystemPrompt,
            revision.ProviderProfileId,
            revision.ProviderName,
            revision.Model,
            revision.Settings.Temperature,
            LlmChatThinkingEffortMapper.FromProvider(revision.Settings.ThinkingEffort),
            revision.Settings.ModelParameterConfigurationJson,
            revision.Timeout,
            kind,
            schemaJson,
            schemaName,
            schemaDescription,
            revision.Reason,
            details.Definition.Voice);
    }

    private static LlmModelSettings ToSettings(LlmChatDefinitionMutation mutation)
        => new(mutation.Temperature, mutation.ModelParameterConfigurationJson)
        {
            ThinkingEffort = LlmChatThinkingEffortMapper.ToProvider(mutation.ThinkingEffort)
        };

    private static LlmResponseFormat? ToResponseFormat(LlmChatDefinitionMutation mutation)
        => mutation.ResponseFormat switch
        {
            LlmChatUiResponseFormatKind.Text => null,
            LlmChatUiResponseFormatKind.Json => new(true),
            LlmChatUiResponseFormatKind.JsonSchema => new(
                true,
                mutation.SchemaJson,
                mutation.SchemaName,
                mutation.SchemaDescription),
            _ => throw new ArgumentOutOfRangeException(
                nameof(mutation),
                mutation.ResponseFormat,
                "Unknown response format.")
        };

    private static (LlmChatUiResponseFormatKind Kind, string SchemaJson, string SchemaName, string SchemaDescription)
        FromResponseFormat(LlmResponseFormat? format)
        => format switch
        {
            null or { RequireJson: false } => (LlmChatUiResponseFormatKind.Text, string.Empty, string.Empty, string.Empty),
            { SchemaJson.Length: 0 } => (LlmChatUiResponseFormatKind.Json, string.Empty, string.Empty, string.Empty),
            _ => (
                LlmChatUiResponseFormatKind.JsonSchema,
                format.SchemaJson,
                format.SchemaName,
                format.SchemaDescription)
        };
}
