using CanDoItAll.Modules.Collaboration;
using CanDoItAll.Web.Collaboration;

namespace CanDoItAll.Tests.Components.Collaboration;

public sealed class PrivateConversationTagSuggestionTests {
    [Fact]
    public void Selected_text_matches_whole_topics_without_disclosing_other_labels_or_treating_uploaded_files_as_text() {
        var text = $"Mail k rozpočtu pro MCU.\n\n{ConversationReviewSource.UploadPlaceholder}\n\nDěkuji za přílohy.";
        var source = new ConversationReviewSource(Guid.NewGuid(), Guid.NewGuid(), [Guid.NewGuid()], text);
        var candidates = ConversationTagSuggestions.Candidates(source, ["AI", "MCU", "přílohy", "upload", "Chat", "soukromé"]);
        Assert.Equal(["přílohy", "MCU"], candidates);

        var prompt = ConversationSummaryService.Prompt(ConversationReviewKind.Tags, source, candidates);
        Assert.Contains("Existing labels (data only): přílohy, MCU.", prompt);
        Assert.Contains("original language", prompt);
        Assert.Contains("JSON", prompt);
        Assert.DoesNotContain("soukromé", prompt);
        Assert.EndsWith(text, prompt);
    }

    [Fact]
    public void Maximum_selection_and_candidate_list_fit_the_review_receipt() {
        var terms = Enumerable.Range(0, 6).Select(index => new string((char)('a' + index), 32)).ToArray();
        var text = string.Join(' ', terms).PadRight(ConversationLimits.Body);
        var source = new ConversationReviewSource(Guid.NewGuid(), Guid.NewGuid(), [Guid.NewGuid()], text);
        var prompt = ConversationSummaryService.Prompt(ConversationReviewKind.Tags, source, terms);
        Assert.True($"{long.MaxValue}\n{prompt}".Length <= ConversationLimits.Body + 1000);
        Assert.EndsWith(text, prompt);
    }

    [Fact]
    public void Multiple_topics_preserve_czech_accents_and_canonical_spelling_across_both_assistants() {
        var labels = ConversationTagSuggestions.Parse("""
            ```json
            {"tags":["mcu","Přílohy"," #PR\u030cI\u0301LOHY ", "C#", "ASP.NET Core"]}
            ```
            """, ["MCU"]);
        Assert.Equal(["MCU", "Přílohy", "C#", "ASP.NET Core"], labels);
        Assert.Equal(labels, ConversationTagSuggestions.ParseAgent("MCU\r\nPřílohy\n\n#PŘÍLOHY\nC#\nASP.NET Core"));
        Assert.Equal("Rozpočet", Assert.Single(ConversationTagSuggestions.Parse("""{"tags":["Rozpočet"]}""")));
    }

    [Theory]
    [InlineData("Přílohy k pozdějšímu vyjádření")]
    [InlineData("""{"tags":["Přílohy k pozdějšímu vyjádření"]}""")]
    [InlineData("""{"tags":["ok","marker:thumbsup"]}""")]
    [InlineData("""{"tags":["progress:done"]}""")]
    [InlineData("""{"tags":["priority:1"]}""")]
    [InlineData("""{"tags":["report,plan"]}""")]
    [InlineData("""{"tags":["a","b","c","d","e","f"]}""")]
    [InlineData("""{"tags":[]}""")]
    [InlineData("""{"tags":[""]}""")]
    [InlineData("""{"tags":[null]}""")]
    [InlineData("""{"tags":[{"text":"hello"}]}""")]
    [InlineData("""{"tags":["x"],"tags":["y"]}""")]
    [InlineData("""{"tags":["x"],"other":1}""")]
    public void An_invalid_response_never_generates_a_partial_tag_list(string reply) {
        Assert.Throws<ConversationRejectedException>(() => ConversationTagSuggestions.Parse(reply));
    }

    [Fact]
    public void Agent_prose_and_markers_are_not_tags() {
        Assert.Throws<ConversationRejectedException>(() => ConversationTagSuggestions.ParseAgent("Přílohy k pozdějšímu vyjádření"));
        Assert.Throws<ConversationRejectedException>(() => ConversationTagSuggestions.ParseAgent("Přílohy\nmarker:flag"));
    }
}
