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
        Assert.Equal(extension, SharedDocumentRequest.Inputs(prompt, null, []).FirstOrDefault()?.Format);
        Assert.Equal(slides, SharedDocumentRequest.RequestedFormat(prompt) == ReplyDocumentFormat.Presentation);
    }

    [Theory]
    [InlineData("Vytvoř textový soubor se seznamem nářadí.")]
    [InlineData("Create a plain text file listing the tools.")]
    public void A_new_text_file_is_an_output_even_without_a_name(string prompt) {
        Assert.Equal(ReplyDocumentFormat.Text, SharedDocumentRequest.RequestedFormat(prompt));
        Assert.Empty(SharedDocumentRequest.Inputs(prompt, null, []));
        Assert.Equal("Dílna.txt", SharedReplyDocument.Create(ReplyDocumentFormat.Text, "Dílna.TXT", "Kladivo").Name);
        Assert.Throws<ArgumentException>(() => SharedReplyDocument.Create(ReplyDocumentFormat.Text, ".txt", "Kladivo"));
    }

    [Theory]
    [InlineData("Vytvoř textový soubor s názvem dilna.txt a obsahem Předání potvrzeno.")]
    [InlineData("Create a new file named inventory.txt listing the keys.")]
    [InlineData("Vytvoř soubor klice.txt a napiš do něj Dvě sady.")]
    public void A_requested_output_name_is_not_an_input_document(string prompt) {
        Assert.Equal(ReplyDocumentFormat.Text, SharedDocumentRequest.RequestedFormat(prompt));
        Assert.Empty(SharedDocumentRequest.Inputs(prompt, null, []));
        var input = Assert.Single(SharedDocumentRequest.Inputs("Create a text file named result.txt from notes.txt", null, []));
        Assert.True(input.Matches("notes.txt"));
    }

    [Fact]
    public void An_unspecified_subject_can_be_clarified_without_a_generated_document() {
        Assert.Equal("Co má obsahovat?", SharedGeneratedDocument.Clarification("""{"clarification":"Co má obsahovat?","name":"","text":""}"""));
        Assert.Null(SharedGeneratedDocument.Clarification("""{"clarification":null,"name":"notes","text":"Check"}"""));
        Assert.Throws<InvalidDataException>(() => SharedGeneratedDocument.Clarification("""{"clarification":42}"""));
    }

    [Fact]
    public void Named_reference_never_selects_an_unrelated_file_of_the_same_type() {
        var request = SharedDocumentRequest.Inputs("Compare revised.pdf", null, []).Single();
        Assert.False(request.Matches("quote.pdf"));
        Assert.False(request.Matches("vised.pdf"));
        Assert.True(request.Matches("REVISED.PDF"));
    }

    [Theory]
    [InlineData("Udělej z toho pptx prezentaci a přidej ji jako asset do projektu", true)]
    [InlineData("Create a PPTX based on the PDF. Add it to this project.", true)]
    [InlineData("Vytvoř XLSX a ulož jej do projektu.", true)]
    [InlineData("Create a PPTX. Do not add it to this project.", false)]
    [InlineData("Create a private PPTX. Add it to the project.", false)]
    [InlineData("Create a PPTX and add it to the project only if approved.", false)]
    [InlineData("Připrav prezentaci a neukládej ji do projektu.", false)]
    [InlineData("Připrav prezentaci. Pokud to půjde, přidej ji do projektu.", false)]
    [InlineData("Explain ‘add it to this project’ in a PPTX", false)]
    [InlineData("Create a PPTX. Add it to another project.", false)]
    [InlineData("Create a PPTX about how teams add it to this project.", false)]
    [InlineData("Create a PPTX with the phrase add it to this project.", false)]
    [InlineData("Create a PPTX. Add it to the project Atlas.", false)]
    [InlineData("Create a PPTX. Should I add it to this project?", false)]
    public void Only_unambiguous_commands_offer_to_share_the_new_document(string text, bool expected) =>
        Assert.Equal(expected, SharedDocumentRequest.RequestsProjectCopy(text));

    [Theory]
    [InlineData("Z PDF vytvoř Excel a ulož jej do projektu", "XLSX", "PDF")]
    [InlineData("Create a Markdown summary from this.pdf and plan.xlsx", "MD", "PDF,XLSX")]
    [InlineData("Z Excelu vytvoř prezentaci", "PPTX", "XLSX")]
    [InlineData("Vytvoř PPTX z PDF a Excelu", "PPTX", "PDF,XLSX")]
    [InlineData("Generate a TXT from a.pptx and b.pptx", "TXT", "PPTX,PPTX")]
    [InlineData("Compare budget.xlsx and quote.pdf", null, "XLSX,PDF")]
    public void Separates_the_generated_format_from_all_named_and_generic_inputs(string text, string? output, string inputs) {
        Assert.Equal(output, SharedDocumentRequest.RequestedFormat(text)?.Extension());
        Assert.Equal(inputs, string.Join(',', SharedDocumentRequest.Inputs(text, null, []).Select(request => request.Format)));
    }

    [Fact]
    public void Saves_spreadsheet_as_values_and_retains_secondary_document_proofs() {
        var report = SharedGeneratedDocument.Parse(ReplyDocumentFormat.Spreadsheet,
            """{"name":"Comparison","rows":[["Price","Code","Note"],["125.50","005","=1+1"]]}""");
        var turn = new SharedAssistantTurn("Create an XLSX", "Comparison") {
            Generated = report, Sources = [new(Guid.NewGuid(), "binding", "content")]
        };
        var restored = JsonSerializer.Deserialize<SharedAssistantTurn>(JsonSerializer.Serialize(turn))!;
        Assert.Equal(turn.Sources, restored.Sources);
        var file = restored.Generated!.Render();
        Assert.Equal("Comparison.xlsx", file.Name);
        using var stream = new MemoryStream(file.Content);
        using var workbook = new ClosedXML.Excel.XLWorkbook(stream);
        var sheet = workbook.Worksheet(1);
        Assert.Equal(125.5, sheet.Cell("A2").GetDouble());
        Assert.Equal("005", sheet.Cell("B2").GetString());
        Assert.False(sheet.Cell("C2").HasFormula);
        Assert.Throws<InvalidDataException>(() => SharedGeneratedDocument.Parse(ReplyDocumentFormat.Spreadsheet,
            """{"name":"Comparison","rows":[["A","B"],["X"]]}"""));
        var legacy = JsonSerializer.Deserialize<SharedAssistantTurn>("""{"Question":"Q","Answer":"A","Presentation":{"Name":"Review","Text":"Title"}}""");
        Assert.Equal("Review.pptx", legacy!.Generated!.Render().Name);
    }

    [Fact]
    public void Existing_attachments_take_precedence() {
        var bound = new SharedAttachment(Guid.NewGuid(), "quote.pdf", "test");
        Assert.Empty(SharedDocumentRequest.Inputs("Přečti PDF", bound, []));
        var upload = new LlmAttachment("new.pdf", "application/pdf", new byte[] { 1 });
        Assert.Empty(SharedDocumentRequest.Inputs("Přečti new.pdf", null, [upload]));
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
        var turn = new SharedAssistantTurn("Create a PPTX", "Review") { Generated = deck };
        Assert.Equal(deck, JsonSerializer.Deserialize<SharedAssistantTurn>(JsonSerializer.Serialize(turn))!.Generated);
        Assert.Throws<ArgumentException>(() => (deck with { Name = "../other" }).Render());
        Assert.Throws<InvalidDataException>(() => SharedPresentation.Parse("{}"));
    }
}
