using System.Text.Json;
using CanDoItAll.AgentFramework.Llm.Abstractions;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Web.Collaboration;

namespace CanDoItAll.Tests.Components.Shell;

public sealed class SharedDocumentRequestTests {
    [Theory]
    [InlineData("Máme v projektu pdf. co v něm je?", "PDF", false)]
    [InlineData("Udělej z toho pptx prezentaci a přidej ji jako asset do projektu", null, true)]
    [InlineData("Create a PPTX from the PDF", "PDF", true)]
    [InlineData("Připrav prezentaci v PowerPointu z plánu", null, true)]
    [InlineData("Přečti plan.md", "MD", false)]
    [InlineData("Read the spreadsheet budget.xlsx", "XLSX", false)]
    [InlineData("What does the existing PPTX contain?", "PPTX", false)]
    [InlineData("Kdy projekt končí?", null, false)]
    [InlineData("Return JSON", null, false)]
    public void Resolves_input_separately_from_slide_output(string prompt, string? extension, bool slides) {
        Assert.Equal(extension, SharedDocumentRequest.Input(prompt, null, [])?.Format);
        Assert.Equal(slides, SharedDocumentRequest.WantsPresentation(prompt));
    }

    [Fact]
    public void Named_reference_never_selects_an_unrelated_file_of_the_same_type() {
        var request = SharedDocumentRequest.Input("Compare revised.pdf", null, [])!;
        Assert.False(request.Matches("quote.pdf"));
        Assert.False(request.Matches("vised.pdf"));
        Assert.True(request.Matches("REVISED.PDF"));
    }

    [Fact]
    public void Existing_attachments_take_precedence() {
        var bound = new SharedAttachment(Guid.NewGuid(), "quote.pdf", "test");
        Assert.Null(SharedDocumentRequest.Input("Přečti PDF", bound, []));
        var upload = new LlmAttachment("new.pdf", "application/pdf", new byte[] { 1 });
        Assert.Null(SharedDocumentRequest.Input("Přečti new.pdf", null, [upload]));
    }

    [Fact]
    public void Automatic_binding_requires_one_authorized_file() {
        var file = new SharedAttachment(Guid.NewGuid(), "quote.pdf", "test");
        var only = new SharedProjectAssistant.DocumentChoice("PDF", [file], null);
        Assert.Equal(file, only.Automatic);
        Assert.Null((only with { Restriction = "Access denied" }).Automatic);
        Assert.Null((only with { Candidates = [file, file with { NodeId = Guid.NewGuid() }] }).Automatic);
        Assert.Null((only with { Candidates = [] }).Automatic);
    }

    [Fact]
    public void History_can_restore_source_and_rejects_invalid_presentation_names() {
        var deck = SharedPresentation.Parse("""{"name":"Review","slides":[{"title":"First slide","lines":[],"notes":""}]}""");
        var turn = new SharedAssistantTurn("Create a PPTX", "Review") { Presentation = deck };
        Assert.Equal(deck, JsonSerializer.Deserialize<SharedAssistantTurn>(JsonSerializer.Serialize(turn))!.Presentation);
        Assert.Throws<ArgumentException>(() => (deck with { Name = "../other" }).Render());
        Assert.Throws<InvalidDataException>(() => SharedPresentation.Parse("{}"));
    }
}
