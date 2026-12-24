using Bunit;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Providers.UI;
using CanDoItAll.Components.BaseLib;
using Microsoft.Extensions.DependencyInjection;

namespace CanDoItAll.Tests.Components.AgentFramework;

public sealed class ModelReviewSurfaceTests {
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Earlier_changes_are_never_retried_and_restoring_requires_new_confirmation(bool verified) {
        using var context = Context();
        var agent = new ModelUse(new(ModelUseKind.AgentChat, Guid.NewGuid()), "Agent", Guid.NewGuid(), "Profile",
            "new", "new", AgentProviderOperationKind.CompleteChat, true, false, ModelCheck.Listed, "Listed", null,
            null, DateTimeOffset.UnixEpoch, "Current price", [new("old", "Previous price")], null, "Review");
        var change = new ModelRepairHistoryItem(Guid.NewGuid(), agent.Key, DateTimeOffset.UnixEpoch,
            "old", "new", verified ? ModelRepairState.Saved : ModelRepairState.Unconfirmed, verified, false);
        var report = new ModelReviewReport("test", DateTimeOffset.UnixEpoch, [agent], []) { History = [change] };
        ModelRepairIntent? sent = null;
        var cut = context.Render<ModelReviewSurface>(parameters => parameters
            .Add(c => c.Report, report)
            .Add(c => c.Apply, intents => sent = Assert.Single(intents)));
        cut.Find("[data-testid='model-review-history']").Click();
        Assert.Null(sent);
        if (!verified) {
            Assert.Contains("No changes will be retried automatically", cut.Markup);
            Assert.Empty(cut.FindAll("[data-testid='model-review-restore']"));
            return;
        }
        cut.Find("[data-testid='model-review-restore']").Click();
        Assert.Null(sent);
        Assert.Contains("Previous price", cut.Markup);
        Assert.Contains("Current price", cut.Markup);
        cut.Find("[data-testid='model-review-save']").Click();
        Assert.Equal(new ModelRepairIntent(agent.Key, "old", change.Operation), sent);
    }

    [Fact]
    public void Review_starts_offline_and_preserves_the_selected_profile() {
        using var context = Context();
        var provider = Guid.NewGuid();
        ModelReviewQuery? sent = null;
        var cut = context.Render<ModelReviewSurface>(parameters => parameters
            .Add(c => c.Profiles, new ModelReviewProfile[] { new(provider, "Provider") })
            .Add(c => c.InitialProvider, provider)
            .Add(c => c.Scan, query => sent = query));
        Assert.Null(sent);
        cut.Find("[data-testid='model-review-scan']").Click();
        Assert.Equal(new ModelReviewQuery(provider, false), sent);
        cut.Find("[data-testid='model-review-live']").Change(true);
        cut.Find("[data-testid='model-review-scan']").Click();
        Assert.Equal(new ModelReviewQuery(provider, true), sent);
    }

    [Fact]
    public void No_replacement_is_preselected_and_compare_does_not_save() {
        using var context = Context();
        var key = new ModelUseKey(ModelUseKind.AgentChat, Guid.NewGuid());
        var row = new ModelUse(key, "Agent", Guid.NewGuid(), "Profile", "", "old", AgentProviderOperationKind.CompleteChat,
            true, true, ModelCheck.Listed, "Listed", "Retirement scheduled", "new", DateTimeOffset.UnixEpoch,
            "Original price", [new("new", "New price")], null, "Check tools.");
        ModelRepairIntent? sent = null;
        var cut = context.Render<ModelReviewSurface>(parameters => parameters
            .Add(c => c.Report, new ModelReviewReport("test", DateTimeOffset.UnixEpoch, [row], []))
            .Add(c => c.Apply, intents => sent = Assert.Single(intents)));
        cut.Find("[data-testid='model-review-choose']").Click();
        Assert.True(cut.Find("[data-testid='model-review-compare']").HasAttribute("disabled"));
        cut.Find("[data-testid='model-review-replacement']").Change("new");
        cut.Find("[data-testid='model-review-compare']").Click();
        Assert.Null(sent);
        Assert.Contains("Original price", cut.Markup);
        Assert.Contains("New price", cut.Markup);
        Assert.Contains("stop following provider defaults", cut.Markup);
        cut.Find("[data-testid='model-review-save']").Click();
        Assert.Equal(new ModelRepairIntent(key, "new"), sent);
    }

    [Fact]
    public void Additional_agents_require_explicit_selection_on_the_same_provider_and_are_shown_before_save() {
        using var context = Context();
        var first = new ModelUse(new(ModelUseKind.AgentChat, Guid.NewGuid()), "Agent A", Guid.NewGuid(), "Profile",
            "old", "old", AgentProviderOperationKind.CompleteChat, true, false, ModelCheck.Listed, "Listed", null,
            null, DateTimeOffset.UnixEpoch, "Original", [new("new", "Updated")], null, "Review");
        var second = first with { Key = new(ModelUseKind.AgentChat, Guid.NewGuid()), Name = "Agent B" };
        var other = second with { Key = new(ModelUseKind.AgentChat, Guid.NewGuid()), Name = "Agent C", ProviderId = Guid.NewGuid() };
        IReadOnlyList<ModelRepairIntent>? submitted = null;
        var cut = context.Render<ModelReviewSurface>(parameters => parameters
            .Add(c => c.Report, new ModelReviewReport("test", DateTimeOffset.UnixEpoch, [first, second, other], []))
            .Add(c => c.Apply, intents => submitted = intents));
        cut.Find("[data-testid='model-review-choose']").Click();
        cut.Find("[data-testid='model-review-replacement']").Change("new");
        var additional = Assert.Single(cut.FindAll("[data-testid='model-review-add-agent']"));
        Assert.False(additional.HasAttribute("checked"));
        additional.Change(true);
        cut.Find("[data-testid='model-review-compare']").Click();
        Assert.Contains("Agent B", cut.Markup);
        Assert.DoesNotContain("Agent C", cut.Markup);
        Assert.Null(submitted);
        cut.Find("[data-testid='model-review-save']").Click();
        Assert.Equal(new[] { first.Key, second.Key }, submitted!.Select(item => item.Key));
    }

    private static BunitContext Context() {
        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddCanDoItAllBaseLib();
        return context;
    }
}
