using CanDoItAll.Infrastructure.Persistence;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Common;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Definitions;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Persistence.Entities;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Persistence.Repositories;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Ports;
using CanDoItAll.RemoteInstances;
using Microsoft.EntityFrameworkCore;
using System.Data;

namespace CanDoItAll.AgentFramework.Llm.SimpleChats.Persistence.ReadModels;

public sealed class EfLlmChatDefinitionReadStore(SimpleChatsDbContext dbContext) : ILlmChatDefinitionReadStore, ILlmChatTemplateSummaryReader
{
    public async Task<IReadOnlyList<LlmChatTemplateSummary>> ListAsync(IReadOnlySet<Guid> sharedIds, CancellationToken token) {
        if (sharedIds.Count == 0) {
            return [];
        }
        var ids = sharedIds.ToArray();
        return await ShareableDefinitions.Where(row => ids.Contains(row.Id))
            .OrderBy(row => row.Name).ThenBy(row => row.Id)
            .Select(row => new LlmChatTemplateSummary(row.Id, row.Name, row.Summary,
                row.AvatarImageUrl.StartsWith(LlmChatDefinitionValidation.EmbeddedAvatarPrefix) ? null : row.AvatarImageUrl,
                row.AvatarImageUrl.StartsWith(LlmChatDefinitionValidation.EmbeddedAvatarPrefix), row.UpdatedAtUtc, row.CurrentRevision))
            .ToArrayAsync(token);
    }

    public Task<LlmChatTemplateAvatar?> ReadAvatarAsync(Guid id, CancellationToken token) =>
        ShareableDefinitions.Where(row => row.Id == id && row.AvatarImageUrl.StartsWith(LlmChatDefinitionValidation.EmbeddedAvatarPrefix))
            .Select(row => new LlmChatTemplateAvatar(row.AvatarImageUrl, row.CurrentRevision)).SingleOrDefaultAsync(token);

    private IQueryable<LlmChatDefinitionRow> ShareableDefinitions => dbContext.Set<LlmChatDefinitionRow>().AsNoTracking()
        .Where(row => row.Status == LlmChatDefinitionStatus.Active || row.Status == LlmChatDefinitionStatus.Draft)
        .Where(row => dbContext.Set<LlmChatDefinitionRevisionRow>().Any(revision =>
            revision.DefinitionId == row.Id && revision.Revision == row.CurrentRevision &&
            revision.DecisionProtocol == null && revision.DecisionThreshold == null));

    public async Task<LlmChatDefinitionReadModel?> TryGetAsync(
        LlmChatDefinitionId id,
        CancellationToken cancellationToken = default)
    {
        await using var snapshot = dbContext.Database.IsRelational() && dbContext.Database.CurrentTransaction is null
            ? await dbContext.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken).ConfigureAwait(false)
            : null;
        var row = await JoinRevision(
                dbContext.Set<LlmChatDefinitionRow>()
                    .AsNoTracking()
                    .Where(definition => definition.Id == id.Value))
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (row is null)
        {
            return null;
        }

        var tags = await LoadTagsAsync([id.Value], cancellationToken).ConfigureAwait(false);
        return Map(row.Definition, row.Revision, tags);
    }

    public async Task<LlmChatPage<LlmChatDefinitionReadModel, LlmChatDefinitionCursor>> ListPageAsync(
        int take,
        LlmChatDefinitionCursor? cursor,
        LlmChatDefinitionStatus? status,
        string? searchText = null,
        IReadOnlyList<string>? tagFilters = null,
        CancellationToken cancellationToken = default,
        IReadOnlySet<Guid>? unavailableDefinitionIds = null,
        LlmChatSharingSnapshot? sharing = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(take, 1);
        var query = dbContext.Set<LlmChatDefinitionRow>().AsNoTracking();
        if (unavailableDefinitionIds is { Count: > 0 }) {
            var excluded = unavailableDefinitionIds.ToArray();
            query = query.Where(item => !excluded.Contains(item.Id));
        }
        if (status is { } value)
        {
            query = query.Where(item => item.Status == value);
        }

        var normalizedSearchText = searchText?.Trim() ?? string.Empty;
        sharing ??= LlmChatSharingSnapshot.Default;
        var shared = sharing.Published.ToArray();
        var apiUnavailable = sharing.ApiUnavailable.ToArray();
        if (normalizedSearchText.Length > 0)
        {
            var searchPattern = $"%{EscapeLikePattern(normalizedSearchText)}%";
            var matchesShared = DefinitionSharingTags.Shared.Contains(normalizedSearchText, StringComparison.OrdinalIgnoreCase);
            var matchesApi = DefinitionSharingTags.Api.Contains(normalizedSearchText, StringComparison.OrdinalIgnoreCase);
            query = query.Where(item =>
                matchesShared && shared.Contains(item.Id) ||
                matchesApi && !apiUnavailable.Contains(item.Id) ||
                EF.Functions.ILike(item.Name, searchPattern, "\\") ||
                EF.Functions.ILike(item.Summary, searchPattern, "\\") ||
                dbContext.Set<LlmChatDefinitionTagRow>().Any(tag =>
                    tag.DefinitionId == item.Id &&
                    tag.Tag.Trim().ToLower() != DefinitionSharingTags.Api && tag.Tag.Trim().ToLower() != DefinitionSharingTags.Shared &&
                    EF.Functions.ILike(tag.Tag, searchPattern, "\\")));
        }

        foreach (var tag in tagFilters ?? [])
        {
            query = tag.Trim().ToLowerInvariant() switch {
                DefinitionSharingTags.Shared => query.Where(item => shared.Contains(item.Id)),
                DefinitionSharingTags.Api => query.Where(item => !apiUnavailable.Contains(item.Id)),
                var custom => query.Where(item => dbContext.Set<LlmChatDefinitionTagRow>().Any(candidate =>
                    candidate.DefinitionId == item.Id && candidate.Tag == custom))
            };
        }

        if (cursor is { } position)
        {
            query = query.Where(item =>
                item.UpdatedAtUtc < position.UpdatedAtUtc ||
                item.UpdatedAtUtc == position.UpdatedAtUtc &&
                item.Id.CompareTo(position.DefinitionId.Value) > 0);
        }

        var pageQuery = query
            .OrderByDescending(item => item.UpdatedAtUtc)
            .ThenBy(item => item.Id)
            .Take(checked(take + 1));
        var rows = await JoinRevision(pageQuery)
            .ToArrayAsync(cancellationToken)
            .ConfigureAwait(false);
        var pageRows = rows.Take(take).ToArray();
        var tags = await LoadTagsAsync(
            [.. pageRows.Select(item => item.Definition.Id)],
            cancellationToken).ConfigureAwait(false);
        var items = pageRows
            .Select(item => Map(item.Definition, item.Revision, tags))
            .ToArray();
        LlmChatDefinitionCursor? nextCursor = rows.Length > take && pageRows.Length > 0
            ? new LlmChatDefinitionCursor(
                pageRows[^1].Definition.UpdatedAtUtc,
                new LlmChatDefinitionId(pageRows[^1].Definition.Id))
            : null;
        return new LlmChatPage<LlmChatDefinitionReadModel, LlmChatDefinitionCursor>(items, nextCursor);
    }

    private IQueryable<DefinitionRow> JoinRevision(IQueryable<LlmChatDefinitionRow> definitions)
        => from definition in definitions
           join revision in dbContext.Set<LlmChatDefinitionRevisionRow>().AsNoTracking()
               on new { DefinitionId = definition.Id, Revision = definition.CurrentRevision }
               equals new { revision.DefinitionId, revision.Revision }
           select new DefinitionRow(definition, revision);

    private async Task<IReadOnlyDictionary<Guid, IReadOnlyList<string>>> LoadTagsAsync(
        IReadOnlyList<Guid> definitionIds,
        CancellationToken cancellationToken)
    {
        if (definitionIds.Count == 0)
        {
            return new Dictionary<Guid, IReadOnlyList<string>>();
        }

        var rows = await dbContext.Set<LlmChatDefinitionTagRow>()
            .AsNoTracking()
            .Where(row => definitionIds.Contains(row.DefinitionId))
            .OrderBy(row => row.DefinitionId)
            .ThenBy(row => row.Tag)
            .Select(row => new { row.DefinitionId, row.Tag })
            .ToArrayAsync(cancellationToken)
            .ConfigureAwait(false);
        return rows
            .GroupBy(row => row.DefinitionId)
            .ToDictionary(
                group => group.Key,
                IReadOnlyList<string> (group) => [.. group.Select(row => row.Tag)]);
    }

    private static LlmChatDefinitionReadModel Map(
        LlmChatDefinitionRow definition,
        LlmChatDefinitionRevisionRow revision,
        IReadOnlyDictionary<Guid, IReadOnlyList<string>> tags)
        => new(
            LlmChatPersistenceMapper.ToDomain(definition),
            LlmChatPersistenceMapper.ToDomain(revision),
            tags.GetValueOrDefault(definition.Id) ?? []);

    internal static string EscapeLikePattern(string value)
        => value
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal);

    private sealed record DefinitionRow(
        LlmChatDefinitionRow Definition,
        LlmChatDefinitionRevisionRow Revision);
}
