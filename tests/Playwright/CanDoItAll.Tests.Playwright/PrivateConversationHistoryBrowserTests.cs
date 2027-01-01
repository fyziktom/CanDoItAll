using System.Globalization;
using CanDoItAll.Modules.Collaboration;
using Microsoft.Playwright;

namespace CanDoItAll.Tests.Playwright;

public sealed partial class SharedWorkspaceBrowserTests {
    [Fact]
    public async Task Private_conversations_revisit_paged_tag_results_and_reply_after_an_arrival_in_archived_history() {
        const string tag = "Expediční kontrola";
        const string decision = "Gate two needs a second inspector.";
        const string late = "The second inspector is available after six.";
        const string draft = "I will book the extra inspection.";
        const int size = CollaborationMessageWindow.Size;
        await using var host = new ApiAccessProductionHost();
        var password = ApiAccessProductionHost.Secret();
        await CreatePrivatePairAsync(host, password);
        using var playwright = await Microsoft.Playwright.Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync();
        var options = new BrowserNewContextOptions { IgnoreHTTPSErrors = true, ViewportSize = new() { Width = 1920, Height = 1080 } };
        await using var writers = await browser.NewContextAsync(options);
        await using var readers = await browser.NewContextAsync(options);
        var author = await OpenPrivatePairAsync(writers, host, password);
        await SendDiscussionLineAsync(author, "Opening inspection log for the evening shift.");
        await SendDiscussionLineAsync(author, decision);
        await SendDiscussionLineAsync(author, "First vehicle has arrived.");
        var rows = author.GetByTestId("private-message");
        var target = await rows.Nth(1).GetAttributeAsync("data-message-id");
        Assert.False(string.IsNullOrWhiteSpace(target));
        await rows.Last.GetByTestId("private-tag").ClickAsync();
        var name = author.GetByTestId("private-tag-name");
        await name.FillAsync(tag);
        await author.GetByTestId("private-tag-last-2").ClickAsync();
        await author.GetByTestId("private-tag-end").SelectOptionAsync(target!);
        await Assertions.Expect(name).ToHaveValueAsync(tag);
        await Assertions.Expect(author.GetByTestId("private-tag-count")).ToHaveValueAsync("2");
        await author.GetByTestId("private-tag-save").ClickAsync();
        await Assertions.Expect(author.GetByTestId("private-topic")).ToHaveCountAsync(2);
        await Assertions.Expect(rows.Last.GetByTestId("private-topic")).ToHaveCountAsync(0);
        for (var number = 2; number <= size; number++) {
            await SendDiscussionLineAsync(author, $"Vehicle {number} cleared the gate.");
        }
        await rows.Last.GetByTestId("private-tag").ClickAsync();
        await name.FillAsync(tag);
        await author.GetByTestId("private-tag-count").FillAsync(size.ToString(CultureInfo.InvariantCulture));
        await author.GetByTestId("private-tag-count").BlurAsync();
        await author.GetByTestId("private-tag-save").ClickAsync();
        await Assertions.Expect(author.GetByTestId("private-topic")).ToHaveCountAsync(size, new() { Timeout = 20000 });

        var peer = await SignInAsync(readers, host, "peer", password);
        await OpenPageAsync(peer, "Conversations");
        await WaitForDiscussionAsync(peer);
        var contact = peer.GetByTestId("private-contact-choice");
        await contact.ClickAsync();
        var composer = peer.GetByTestId("private-compose");
        await composer.FillAsync(draft);
        await peer.GetByTestId("private-archive").ClickAsync();
        await Assertions.Expect(contact).ToHaveCountAsync(0);
        await peer.GetByTestId("private-archived").ClickAsync();
        await contact.ClickAsync();
        await Assertions.Expect(composer).ToHaveValueAsync(draft);
        await peer.GetByTestId("private-topic").Last.ClickAsync();
        var hits = peer.GetByTestId("private-hit");
        await Assertions.Expect(hits).ToHaveCountAsync(size);
        await Assertions.Expect(hits.Filter(new() { HasText = decision })).ToHaveCountAsync(0);
        var search = peer.GetByTestId("private-search-query");
        await search.FillAsync("No matching tag");
        await Assertions.Expect(hits).ToHaveCountAsync(0);
        await search.FillAsync(tag.ToUpperInvariant());
        await peer.GetByTestId("private-search-submit").ClickAsync();
        var next = peer.GetByTestId("private-search-next");
        await next.ClickAsync();
        await Assertions.Expect(hits).ToHaveCountAsync(2);
        await Assertions.Expect(next).ToBeDisabledAsync();
        await peer.GetByTestId("private-refresh").ClickAsync();
        await Assertions.Expect(hits).ToHaveCountAsync(2);
        await peer.GetByTestId("private-search-previous").ClickAsync();
        await Assertions.Expect(hits).ToHaveCountAsync(size);
        await next.ClickAsync();
        await Assertions.Expect(hits).ToHaveCountAsync(2);
        await CaptureConversationAsync(peer, "history-tag-page");
        await hits.Filter(new() { HasText = decision }).ClickAsync();
        await peer.WaitForURLAsync($"**messageId={target}**");
        var transcript = peer.GetByTestId("private-transcript");
        var anchor = transcript.Locator("[aria-current='true'][data-message-id]");
        await Assertions.Expect(anchor).ToHaveAttributeAsync("data-message-id", target!);
        await Assertions.Expect(anchor).ToBeInViewportAsync();
        await Assertions.Expect(peer.GetByTestId("private-mark-read")).ToBeDisabledAsync();
        await Assertions.Expect(composer).ToHaveValueAsync(draft);

        await SendDiscussionLineAsync(author, late);
        await Assertions.Expect(peer.Locator("[data-history-notice]")).ToBeVisibleAsync(new() { Timeout = 30000 });
        await Assertions.Expect(transcript).Not.ToContainTextAsync(late);
        await Assertions.Expect(anchor).ToBeInViewportAsync();
        await Assertions.Expect(peer.GetByTestId("private-archive")).ToContainTextAsync("Archive");
        await Assertions.Expect(composer).ToHaveValueAsync(draft);
        await CaptureConversationAsync(peer, "history-arrival");
        await peer.GetByTestId("private-send").ClickAsync();
        var messages = peer.GetByTestId("private-message");
        await Assertions.Expect(messages.Last).ToContainTextAsync(draft, new() { Timeout = 20000 });
        await Assertions.Expect(messages.Last).ToBeInViewportAsync();
        await Assertions.Expect(transcript).ToContainTextAsync(late);
        await Assertions.Expect(anchor).ToHaveCountAsync(0);
        await Assertions.Expect(composer).ToHaveValueAsync(string.Empty);
        await Assertions.Expect(peer.GetByTestId("private-mark-read")).ToBeEnabledAsync();
        await peer.GetByTestId("private-mark-read").ClickAsync();
        await Assertions.Expect(peer.GetByTestId("private-mark-read")).ToBeDisabledAsync();
        await peer.GetByTestId("private-inbox").ClickAsync();
        await Assertions.Expect(contact).ToHaveCountAsync(1);
        await Assertions.Expect(contact).Not.ToContainTextAsync("unread");
        await contact.ClickAsync();
        await Assertions.Expect(messages.Filter(new() { HasText = draft })).ToHaveCountAsync(1);
        await Assertions.Expect(composer).ToHaveValueAsync(string.Empty);
        await Assertions.Expect(author.GetByTestId("private-message").Last).ToContainTextAsync(draft, new() { Timeout = 30000 });
        await ExpectDiscussionViewportAsync(peer);
        await CaptureConversationAsync(peer, "history-reply");
    }
}
