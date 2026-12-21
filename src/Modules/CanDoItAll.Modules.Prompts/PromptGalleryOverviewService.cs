using System.Data;
using CanDoItAll.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace CanDoItAll.Modules.Prompts;

public sealed class PromptGalleryOverviewService(IDbContextFactory<PromptsDbContext> factory, IClock clock) : IPromptGalleryOverviewService {
    public async Task<PromptGalleryOverview> ReadAsync(PromptOverviewRequest request, CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(request);
        if (!Enum.IsDefined(request.Axis) || request.PageIndex < 0 ||
            request.Search is null or { Length: > PromptOverviewRequest.MaximumSearchLength } ||
            request.Group is { Length: > 200 } ||
            request.Status is { } status && (!Enum.IsDefined(status) || request.Group is null)) {
            throw new ArgumentException("Invalid prompt overview selection.", nameof(request));
        }

        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        await using var snapshot = db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken)
            : null;
        var asOf = clock.GetUtcNow();
        var library = db.Set<PromptArtifact>().AsNoTracking();
        var totals = await library.GroupBy(item => 1).Select(group => new {
            Archived = group.Count(item => item.IsArchived),
            Active = group.Count(item => !item.IsArchived),
            Drafts = group.Count(item => !item.IsArchived && item.Status == PromptArtifactStatus.Draft),
            Parts = group.Count(item => !item.IsArchived && item.Kind == PromptGalleryItemKind.Part)
        }).SingleOrDefaultAsync(cancellationToken);

        request = request with { Search = request.Search.Trim() };
        if (totals is null || totals.Active == 0) {
            return new(request with { PageIndex = 0 }, asOf, totals?.Archived ?? 0, 0, 0, 0, 0, [], []);
        }

        var active = library.Where(item => !item.IsArchived);
        var memberships = request.Axis switch {
            PromptOverviewAxis.Phase => active.Select(item => new { Name = item.Phase, Item = item }),
            PromptOverviewAxis.Source => active.Select(item => new {
                Name = item.SourceGroupName ?? item.SourceCatalog ?? string.Empty,
                Item = item
            }),
            PromptOverviewAxis.Tag =>
                from item in active
                join link in db.Set<PromptArtifactTag>() on item.Id equals link.PromptArtifactId into links
                from link in links.DefaultIfEmpty()
                join tag in db.Set<PromptTag>() on link.PromptTagId equals tag.Id into tags
                from tag in tags.DefaultIfEmpty()
                select new { Name = tag.Name ?? string.Empty, Item = item },
            _ => throw new ArgumentOutOfRangeException(nameof(request))
        };

        var search = request.Search.ToUpperInvariant();
        if (request.Group is { } name) {
            var items = memberships.Where(row => row.Name == name).Select(row => row.Item);
            if (request.Status.HasValue) {
                items = items.Where(item => item.Status == request.Status.Value);
            }
            if (search.Length > 0) {
                items = items.Where(item => item.Title.ToUpper().Contains(search));
            }
            var count = await items.CountAsync(cancellationToken);
            var page = Clamp(request, count);
            var members = await items.OrderByDescending(item => item.UpdatedAtUtc).ThenBy(item => item.Id)
                .Skip(page.PageIndex * PromptOverviewRequest.PageSize).Take(PromptOverviewRequest.PageSize)
                .Select(item => new PromptOverviewMember(item.Id, item.Title, item.Kind, item.Status,
                    item.CurrentVersionNumber, item.UpdatedAtUtc))
                .ToListAsync(cancellationToken);
            return new(page, asOf, totals.Archived, totals.Active, totals.Drafts, totals.Parts, count, [], members);
        }

        if (search.Length > 0) {
            memberships = memberships.Where(row => row.Name.ToUpper().Contains(search));
        }
        var groups = memberships.GroupBy(row => row.Name).Select(group => new {
            Name = group.Key,
            Count = group.Count(),
            Drafts = group.Count(row => row.Item.Status == PromptArtifactStatus.Draft),
            Parts = group.Count(row => row.Item.Kind == PromptGalleryItemKind.Part)
        });
        var matches = await groups.CountAsync(cancellationToken);
        var selection = Clamp(request, matches);
        var rows = await groups.OrderByDescending(group => group.Count).ThenBy(group => group.Name)
            .Skip(selection.PageIndex * PromptOverviewRequest.PageSize).Take(PromptOverviewRequest.PageSize)
            .Select(group => new PromptOverviewGroup(group.Name, group.Count, group.Drafts, group.Parts))
            .ToListAsync(cancellationToken);
        return new(selection, asOf, totals.Archived, totals.Active, totals.Drafts, totals.Parts, matches, rows, []);
    }

    private static PromptOverviewRequest Clamp(PromptOverviewRequest request, int count) =>
        request with { PageIndex = Math.Min(request.PageIndex, Math.Max(count - 1, 0) / PromptOverviewRequest.PageSize) };
}
