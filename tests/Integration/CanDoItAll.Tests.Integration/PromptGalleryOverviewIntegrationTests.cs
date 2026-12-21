using CanDoItAll.Modules.Prompts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CanDoItAll.Tests.Integration;

public sealed class PromptGalleryOverviewIntegrationTests {
    [Theory]
    [InlineData(1001)]
    [InlineData(10001)]
    public async Task Active_groups_have_exact_totals_and_bounded_drill_down_even_when_memberships_overlap(int active) {
        await using var app = await TestApplication.CreateAsync();
        await using var scope = app.Services.CreateAsyncScope();
        var overview = scope.ServiceProvider.GetRequiredService<IPromptGalleryOverviewService>();
        var before = await overview.ReadAsync(new());
        await using var db = await scope.ServiceProvider.GetRequiredService<IDbContextFactory<PromptsDbContext>>().CreateDbContextAsync();
        var prefix = Guid.NewGuid().ToString("N");
        var tags = Enumerable.Range(0, 12).Select(i => new PromptTag {
            Name = $"{prefix}-{i:D2}",
            NameKey = $"{prefix}-{i:D2}".ToUpperInvariant()
        }).ToArray();
        db.AddRange(tags);
        var items = Enumerable.Range(0, active + 1).Select(i => new PromptArtifact {
            Title = $"{prefix} item {i:D4}",
            Phase = prefix,
            SourceGroupName = prefix,
            Kind = i < 200 ? PromptGalleryItemKind.Part : PromptGalleryItemKind.FullPrompt,
            Status = i < 300 ? PromptArtifactStatus.Draft : PromptArtifactStatus.Final,
            IsArchived = i == active,
            UpdatedAtUtc = DateTimeOffset.UnixEpoch.AddSeconds(i)
        }).ToArray();
        db.AddRange(items);
        db.AddRange(tags.Select(tag => new PromptArtifactTag { PromptArtifactId = items[0].Id, PromptTagId = tag.Id }));
        db.Add(new PromptArtifactTag { PromptArtifactId = items[1].Id, PromptTagId = tags[0].Id });
        db.Add(new PromptArtifactTag { PromptArtifactId = items[^1].Id, PromptTagId = tags[0].Id });
        await db.SaveChangesAsync();

        var source = await overview.ReadAsync(new(Search: prefix));
        Assert.Equal(before.Active + active, source.Active);
        Assert.Equal(before.Archived + 1, source.Archived);
        Assert.Equal(before.Drafts + 300, source.Drafts);
        Assert.Equal(before.Parts + 200, source.Parts);
        var expected = new PromptOverviewGroup(prefix, active, 300, 200);
        Assert.Equal(expected, Assert.Single(source.Groups));
        var phase = await overview.ReadAsync(new(PromptOverviewAxis.Phase, Search: prefix));
        Assert.Equal(expected, Assert.Single(phase.Groups));
        var members = await overview.ReadAsync(new(PromptOverviewAxis.Phase, prefix, PageIndex: int.MaxValue));
        Assert.Equal(active, members.Matches);
        Assert.Equal(active / PromptOverviewRequest.PageSize, members.Request.PageIndex);
        Assert.Equal(items[0].Id, Assert.Single(members.Members).Id);
        var drafts = await overview.ReadAsync(new(Group: prefix, Search: " ITEM 02 ", Status: PromptArtifactStatus.Draft));
        Assert.Equal(100, drafts.Matches);
        Assert.Equal(PromptOverviewRequest.PageSize, drafts.Members.Count);
        Assert.Equal(items[299].Id, drafts.Members[0].Id);

        var first = await overview.ReadAsync(new(PromptOverviewAxis.Tag, Search: prefix));
        Assert.Equal(12, first.Matches);
        Assert.Equal(PromptOverviewRequest.PageSize, first.Groups.Count);
        Assert.Equal(new PromptOverviewGroup(tags[0].Name, 2, 2, 2), first.Groups[0]);
        var last = await overview.ReadAsync(first.Request with { PageIndex = 1 });
        Assert.Equal(2, last.Groups.Count);
        Assert.Equal(12, first.Groups.Concat(last.Groups).Select(group => group.Name).Distinct().Count());
        var tagged = await overview.ReadAsync(new(PromptOverviewAxis.Tag, tags[0].Name));
        Assert.Equal([items[1].Id, items[0].Id], tagged.Members.Select(item => item.Id));
        var untagged = await overview.ReadAsync(new(PromptOverviewAxis.Tag, "", prefix));
        Assert.Equal(active - 2, untagged.Matches);

        await Assert.ThrowsAsync<ArgumentException>(() => overview.ReadAsync(new(PageIndex: -1)));
        await Assert.ThrowsAsync<ArgumentException>(() => overview.ReadAsync(new(Search: new string('x', 201))));
    }
}
