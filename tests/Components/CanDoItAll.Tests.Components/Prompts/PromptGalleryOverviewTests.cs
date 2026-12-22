using Bunit;
using CanDoItAll.Components.BaseLib;
using CanDoItAll.Modules.Prompts;
using CanDoItAll.Modules.Prompts.Components;
using CanDoItAll.Prompts.UI.Gallery;
using CanDoItAll.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace CanDoItAll.Tests.Components.Prompts;

public sealed class PromptGalleryOverviewTests {
    [Fact]
    public void Group_search_paging_drill_down_and_back_preserve_the_overview_selection() {
        var overview = new Overview();
        using var context = CreateContext(overview);
        Guid? opened = null;
        var cut = context.Render<PromptGalleryOverviewHost>(builder => builder
            .Add(component => component.AllowEdit, true)
            .Add(component => component.OpenItem, id => opened = id));

        cut.FindAll(Id("axis"))[1].Click();
        cut.Find(Id("search")).Input("risk");
        cut.Find(Id("apply")).Click();
        cut.Find(Id("next")).Click();
        var selection = new PromptOverviewRequest(PromptOverviewAxis.Tag, Search: "risk", PageIndex: 1);
        Assert.Equal(selection, overview.Last);
        Assert.Contains("11–11", cut.Find(Id("range")).TextContent);
        Assert.Equal("4", cut.Find("[role='meter']").GetAttribute("aria-valuenow"));
        Assert.Equal("9", cut.Find("[role='meter']").GetAttribute("aria-valuemax"));
        cut.Find(Id("group")).Click();
        Assert.Equal(new PromptOverviewRequest(PromptOverviewAxis.Tag, "risk"), overview.Last);
        cut.Find(Id("status")).Change(nameof(PromptArtifactStatus.Draft));
        cut.Find(Id("search")).Input("policy");
        cut.Find(Id("apply")).Click();
        Assert.Equal(new PromptOverviewRequest(PromptOverviewAxis.Tag, "risk", "policy", Status: PromptArtifactStatus.Draft), overview.Last);
        cut.Find(Id("member")).Click();
        Assert.Equal(overview.Id, opened);
        cut.Find(Id("back")).Click();
        Assert.Equal(selection, overview.Last);
        Assert.Equal("risk", cut.Find(Id("search")).GetAttribute("value"));
    }

    [Fact]
    public void Global_counts_open_exact_filters_and_read_only_members_have_no_editor_action() {
        using var context = CreateContext(new Overview());
        PromptGalleryFilterValues? applied = null;
        var cut = context.Render<PromptGalleryOverviewHost>(builder => builder
            .Add(component => component.Browse, filters => applied = filters));
        Assert.Contains("1970-01-01 00:00:00 UTC", cut.Find(Id("snapshot")).TextContent);
        Assert.Contains("totals: 5", cut.Find(Id("snapshot")).TextContent);
        cut.Find(Id("drafts")).Click();
        Assert.Equal(PromptArtifactStatus.Draft, applied!.Status);
        cut.Find(Id("finals")).Click();
        Assert.Equal(PromptArtifactStatus.Final, applied!.Status);
        cut.Find(Id("parts")).Click();
        Assert.Equal(PromptGalleryItemKind.Part, applied!.Kind);
        Assert.Null(applied.Status);
        cut.Find(Id("group")).Click();
        Assert.NotEqual("BUTTON", cut.Find(Id("member")).TagName);
    }

    [Fact]
    public void Failed_reads_hide_rows_and_revoked_access_prevents_another_query() {
        var access = new PromptGalleryUiTestAccess();
        var overview = new Overview();
        using var context = CreateContext(overview, access);
        var cut = context.Render<PromptGalleryOverviewHost>();
        overview.Fail = true;
        cut.Find(Id("refresh")).Click();
        Assert.Empty(cut.FindAll(Id("group")));
        Assert.DoesNotContain("backend-detail", cut.Markup);
        overview.Fail = false;
        cut.Find(Id("retry")).Click();
        Assert.NotEmpty(cut.FindAll(Id("group")));
        access.Allowed = false;
        cut.Find(Id("refresh")).Click();
        cut.WaitForAssertion(() => Assert.Contains("Gallery access changed", cut.Markup));
        Assert.Empty(cut.FindAll(Id("group")));
        Assert.Equal(3, overview.Calls);
    }

    private static string Id(string name) => $"[data-testid='prompt-overview-{name}']";

    private static BunitContext CreateContext(Overview service, PromptGalleryUiTestAccess? access = null) {
        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddCanDoItAllBaseLib();
        context.Services.AddSingleton<IPromptGalleryOverviewService>(service);
        PromptGalleryUiTestAccess.Register(context.Services, access: access);
        return context;
    }

    private sealed class Overview : IPromptGalleryOverviewService {
        public Guid Id { get; } = Guid.NewGuid();
        public int Calls { get; private set; }
        public bool Fail { get; set; }
        public PromptOverviewRequest? Last { get; private set; }

        public Task<PromptGalleryOverview> ReadAsync(PromptOverviewRequest request, CancellationToken cancellationToken) {
            Calls++;
            if (Fail) {
                throw new InvalidOperationException("backend-detail");
            }
            Last = request;
            return Task.FromResult(request.Group is null
                ? new PromptGalleryOverview(request, DateTimeOffset.UnixEpoch, 5, 9, 1, 3, 11, [new("risk", 4, 1, 2)], [])
                : new PromptGalleryOverview(request, DateTimeOffset.UnixEpoch, 5, 9, 1, 3, 1, [],
                    [new(Id, "Review policy", PromptGalleryItemKind.FullPrompt, PromptArtifactStatus.Draft, 2, DateTimeOffset.UnixEpoch)]));
        }
    }
}
