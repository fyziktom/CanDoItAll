using CanDoItAll.AppComponents.Navigation;
using CanDoItAll.Modules.Collaboration.Pages;

namespace CanDoItAll.Tests.Unit.Collaboration;

public sealed class ConversationSummaryLocationTests {
    [Fact]
    public void A_pinned_destination_round_trips_before_and_after_conversation_selection() {
        var codec = new ConversationLocationCodec();
        var target = new ConversationSummaryDestination(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var landing = new ConversationLocation(SummaryDestination: target);
        var first = codec.Href(PrivateConversationsPage.RoutePath, landing);
        Assert.Equal($"/conversations?summaryProject={target.ProjectId:D}&summaryLifetime={target.LifetimeId:D}&summaryParent={target.ParentId:D}", first);
        Assert.Equal(landing, codec.Read(UrlQuery.FromUri(first)));
        var selected = landing with { ConversationId = Guid.NewGuid(), MessageId = Guid.NewGuid() };
        Assert.Equal(selected, codec.Read(UrlQuery.FromUri(codec.Href(PrivateConversationsPage.RoutePath, selected))));
        var root = landing with { SummaryDestination = target with { ParentId = null } };
        Assert.Equal(root, codec.Read(UrlQuery.FromUri(codec.Href(PrivateConversationsPage.RoutePath, root))));
    }

    [Fact]
    public void Invalid_or_duplicate_destinations_never_silently_select_the_project_root() {
        var codec = new ConversationLocationCodec();
        var project = Guid.NewGuid();
        var lifetime = Guid.NewGuid();
        var conversation = Guid.NewGuid();
        var target = $"summaryProject={project:D}&summaryLifetime={lifetime:D}";
        foreach (var invalid in new[] {
            $"summaryProject={project:D}", $"summaryLifetime={lifetime:D}", $"{target}&summaryParent=bad",
            $"{target}&summaryParent={Guid.Empty:D}", $"{target}&summaryParent={Guid.NewGuid():D}&summaryParent={Guid.NewGuid():D}",
            $"{target}&summaryProject={project:D}", $"{target}&summaryLifetime={lifetime:D}"
        }) {
            var state = codec.Read(UrlQuery.Parse($"?conversationId={conversation:D}&{invalid}"));
            Assert.Equal(new ConversationLocation(conversation), state);
        }
    }
}
