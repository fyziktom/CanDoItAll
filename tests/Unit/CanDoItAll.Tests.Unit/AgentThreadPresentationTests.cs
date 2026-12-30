using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Modules.AgentFramework.Pages.Components;

namespace CanDoItAll.Tests.Unit.AgentFramework;

public sealed class AgentThreadPresentationTests {
    [Theory]
    [InlineData(0, "", "No messages captured yet.")]
    [InlineData(2, " \t\n", "Open this thread to read the messages.")]
    [InlineData(2, "  Status\n    updated 📎 ", "Status updated 📎")]
    public void Thread_list_provides_readable_text_for_every_preview(int count, string preview, string expected) {
        var session = Session(count, preview);
        var thread = AgentThreadPresentationMapper.Map(session, session.Id);

        Assert.Equal(expected, thread.Preview);
        Assert.Equal(expected, thread.TooltipText);
        Assert.True(thread.IsSelected);
    }

    [Fact]
    public void Thread_list_bounds_preview_and_keeps_the_full_tooltip() {
        var prefix = new string('p', 87);
        var session = Session(1, prefix + "📎 details");
        var thread = AgentThreadPresentationMapper.Map(session, null);

        Assert.Equal(prefix + "...", thread.Preview);
        Assert.Equal(session.LastMessagePreview, thread.TooltipText);
        Assert.Contains(session.LastMessagePreview, thread.SearchText);
    }

    private static ChatSessionSummaryRecord Session(int count, string preview)
        => new(Guid.NewGuid(), Guid.NewGuid(), "Review", DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch,
            count, preview, 0, false);
}
