using CanDoItAll.Tools.Documents;
using CanDoItAll.Web.Collaboration;
using DocumentFormat.OpenXml.Packaging;

namespace CanDoItAll.Tests.Components.Shell;

public sealed class SharedPresentationTests {
    [Fact]
    public void Model_output_uses_explicit_slide_boundaries_and_notes() {
        using var schema = System.Text.Json.JsonDocument.Parse(SharedPresentation.Format.SchemaJson);
        var slide = schema.RootElement.GetProperty("properties").GetProperty("slides").GetProperty("items");
        Assert.False(slide.GetProperty("additionalProperties").GetBoolean());
        var source = SharedPresentation.Parse("""
            {"name":"Plan","slides":[{"title":"Schedule","lines":["Two steps"],"notes":"Estimate"},
            {"title":"Work","lines":["Chart: Hours","Build | 4","Inspect | 2"],"notes":""}]}
            """);
        Assert.Equal("Schedule\nTwo steps\nNotes: Estimate\n---\nWork\nChart: Hours\nBuild | 4\nInspect | 2", source.Text);
        Assert.Equal(2, PresentationDocumentService.Inspect(source.Render().Content).Count);
        Assert.Throws<InvalidDataException>(() => SharedPresentation.Parse("""
            {"name":"Plan","slides":[{"title":"Schedule","lines":["One\n---\nTwo"],"notes":""}]}
            """));
    }

    [Fact]
    public void Shared_reply_retains_comparisons_and_separates_speaker_notes() {
        var file = SharedReplyDocument.Create(ReplyDocumentFormat.Presentation, "Report", """
            # Delivery
            Two suppliers
            Notes: Reference X
            ---
            Capacity
            | Site | Daily total |
            | --- | --- |
            | North | 110 |
            | South | 140 |
            ---
            Delivery times
            Chart: Days
            North | 4
            South | 6
            Notes: Reference Y
            """);
        Assert.Equal("Report.pptx", file.Name);
        var summaries = PresentationDocumentService.Inspect(file.Content);
        Assert.Equal(3, summaries.Count);
        Assert.Equal("Delivery\nTwo suppliers", summaries[0].Text);
        Assert.Equal("Capacity\nSite\nDaily total\nNorth\n110\nSouth\n140", summaries[1].Text);
        Assert.Equal("Delivery times\nDays\nNorth | 4\nSouth | 6", summaries[2].Text);
        using var stream = new MemoryStream(file.Content);
        using var deck = PresentationDocument.Open(stream, false);
        var notes = deck.PresentationPart!.SlideParts.Select(part => part.NotesSlidePart?.NotesSlide?.InnerText).OfType<string>();
        Assert.Equal(["Reference X", "Reference Y"], notes.Order());
    }

    [Fact]
    public void Shared_reply_rejects_empty_slides_and_overlong_notes() {
        Assert.Throws<ArgumentException>(() => SharedReplyDocument.Create(ReplyDocumentFormat.Presentation, "Report", "A\n---\n  \n---\nB"));
        var oversized = "A\nNotes: " + new string('x', PresentationDocumentService.MaxNotesLength + 1);
        Assert.Throws<ArgumentException>(() => SharedReplyDocument.Create(ReplyDocumentFormat.Presentation, "Report", oversized));
    }
}
