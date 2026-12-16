using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Maf;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Tools.Documents;
using ClosedXML.Excel;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using Microsoft.Extensions.AI;
using System.Text;
using System.Text.Json;
using A = DocumentFormat.OpenXml.Drawing;
using C = DocumentFormat.OpenXml.Drawing.Charts;

namespace CanDoItAll.Tests.Unit.AgentFramework;

public sealed class PresentationDocumentTests {
    private const string Vector = """<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 400 200"><rect width="400" height="200" fill="#234567"/></svg>""";
    private const string Png = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=";

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Key_findings_have_separate_editable_text_boxes_in_reading_order(int count) {
        var points = new[] { "Úspora energie", "Rychlejší dodání", "Přesnější odhad", "Snížení ztrát" }[..count];
        var bytes = PresentationDocumentService.Create([new("Výsledky", string.Join('\n', points))], new Dictionary<string, byte[]>());
        using var input = new MemoryStream(bytes);
        using var deck = PresentationDocument.Open(input, false);
        Assert.Empty(new OpenXmlValidator(FileFormatVersions.Office2019).Validate(deck));
        var slide = Assert.Single(deck.PresentationPart!.SlideParts).Slide!;
        var boxes = slide.Descendants<DocumentFormat.OpenXml.Presentation.Shape>().Skip(1).ToArray();
        Assert.Equal(count, boxes.Length);
        Assert.Equal(count, boxes.Select(shape => (shape.ShapeProperties!.Transform2D!.Offset!.X!.Value,
            shape.ShapeProperties.Transform2D.Offset.Y!.Value)).Distinct().Count());
        Assert.Equal(points, Assert.Single(PresentationDocumentService.Preview(bytes)).Paragraphs);
    }

    [Fact]
    public void A_single_conclusion_has_a_prominent_editable_text_box() {
        const string takeaway = "Zkušební provoz zahájíme po schválení výsledků měření na vlastních vzorcích.";
        var bytes = PresentationDocumentService.Create(
            [new("Výběr technologie", "Srovnání"), new("Závěr", takeaway)], new Dictionary<string, byte[]>());
        using var input = new MemoryStream(bytes);
        using var deck = PresentationDocument.Open(input, false);
        Assert.Empty(new OpenXmlValidator(FileFormatVersions.Office2019).Validate(deck));
        var run = deck.PresentationPart!.SlideParts.SelectMany(part => part.Slide!.Descendants<A.Run>())
            .Single(item => item.InnerText == takeaway);
        Assert.True(run.RunProperties!.Bold!.Value);
        Assert.Equal(3600, run.RunProperties.FontSize!.Value);
    }

    [Fact]
    public void Creates_valid_PowerPoint_with_editable_text_and_embedded_images() {
        var bytes = PresentationDocumentService.Create(
            [new("Rozpočet", "Původní < 200\r\nNový & schválený", "totals.svg"), new("Zahrada", "Nabídka", "garden.png"), new("Shrnutí", "Hotovo")],
            new Dictionary<string, byte[]> { ["totals.svg"] = Encoding.UTF8.GetBytes(Vector), ["garden.png"] = Convert.FromBase64String(Png) });

        using var input = new MemoryStream(bytes);
        using var deck = PresentationDocument.Open(input, false);
        Assert.Empty(new OpenXmlValidator(FileFormatVersions.Office2019).Validate(deck));
        var types = deck.PresentationPart!.SlideParts.SelectMany(slide => slide.ImageParts).Select(image => image.ContentType).Order().ToArray();
        Assert.Equal(["image/png", "image/svg+xml"], types);
        var preview = PresentationDocumentService.Preview(bytes);
        Assert.StartsWith("data:image/svg+xml;base64,", Assert.Single(preview[0].Images), StringComparison.Ordinal);
        Assert.StartsWith("data:image/png;base64,", Assert.Single(preview[1].Images), StringComparison.Ordinal);
        Assert.Equal([
            new PresentationSlideSummary(1, "Rozpočet\nPůvodní < 200\nNový & schválený", 1),
            new PresentationSlideSummary(2, "Zahrada\nNabídka", 1),
            new PresentationSlideSummary(3, "Shrnutí\nHotovo", 0)
        ], PresentationDocumentService.Inspect(bytes));
    }

    [Fact]
    public void Creates_a_cover_lists_and_a_native_table_with_separate_speaker_notes() {
        var bytes = PresentationDocumentService.Create([
            new("Dodání", "Dvě nabídky") { Notes = "For the presenter only." },
            new("Varianty", "| Zdroj | Dní |\n|---|---:|\n| Αθήνα | 16 |\n| 東京 | 24 |") { Notes = "Druhý snímek" },
            new("Rozpočet", "- Práce\n- Služby"),
            new("Další postup", "1. Vyhodnotit\n2. Objednat")
        ], new Dictionary<string, byte[]>());

        using var stream = new MemoryStream(bytes);
        using var deck = PresentationDocument.Open(stream, false);
        Assert.Empty(new OpenXmlValidator(FileFormatVersions.Office2019).Validate(deck));
        var parts = deck.PresentationPart!.SlideParts.ToArray();
        Assert.Single(parts, part => part.Slide!.CommonSlideData!.Background is not null);
        var table = Assert.Single(parts.SelectMany(part => part.Slide!.Descendants<A.Table>()));
        Assert.Equal(3, table.Elements<A.TableRow>().Count());
        Assert.Equal(2, table.TableGrid!.Elements<A.GridColumn>().Count());
        Assert.Equal(2, parts.Sum(part => part.Slide!.Descendants<A.CharacterBullet>().Count()));
        Assert.Equal(2, parts.Sum(part => part.Slide!.Descendants<A.AutoNumberedBullet>().Count()));
        var notes = parts.Select(part => part.NotesSlidePart?.NotesSlide?.InnerText).OfType<string>().ToArray();
        Assert.Contains("For the presenter only.", notes);
        Assert.Contains("Druhý snímek", notes);
        var summaries = PresentationDocumentService.Inspect(bytes);
        var preview = PresentationDocumentService.Preview(bytes);
        Assert.Equal("Dvě nabídky", Assert.Single(preview[0].Paragraphs));
        Assert.Equal("Druhý snímek", preview[1].Notes);
        Assert.Equal("東京", Assert.Single(preview[1].Tables)[2][0]);
        Assert.Equal("Dodání\nDvě nabídky", summaries[0].Text);
        Assert.Equal("Varianty\nZdroj\nDní\nΑθήνα\n16\n東京\n24", summaries[1].Text);
    }

    [Fact]
    public void Fits_wide_glyphs_before_render_and_rejects_text_too_dense_to_read() {
        var item = new string('田', 44);
        var body = string.Join("\n", Enumerable.Repeat($"- {item}", 8));
        var images = new Dictionary<string, byte[]>();
        var bytes = PresentationDocumentService.Create([new("測定結果", body)], images);
        using var stream = new MemoryStream(bytes);
        using var deck = PresentationDocument.Open(stream, false);
        var slide = Assert.Single(deck.PresentationPart!.SlideParts).Slide!;
        var bullets = slide.Descendants<A.Paragraph>().Where(p => p.InnerText == item).ToArray();
        Assert.Equal(8, bullets.Length);
        Assert.All(bullets, bullet => Assert.InRange(Assert.Single(bullet.Descendants<A.RunProperties>()).FontSize!.Value, 1000, 1700));
        var tooManyLines = string.Join("\n", Enumerable.Repeat("Line", 80));
        Assert.Throws<ArgumentException>(() => PresentationDocumentService.Create([new("Title", tooManyLines)], images));
    }

    [Fact]
    public void Native_chart_keeps_the_cache_and_embedded_workbook_in_sync() {
        var bytes = PresentationDocumentService.Create(
            [new("Lead time", "Chart: Days\nAlpha | 31.5\n'23 | 21\n=Gamma | 0")], new Dictionary<string, byte[]>());
        using var stream = new MemoryStream(bytes);
        using var deck = PresentationDocument.Open(stream, false);
        Assert.Empty(new OpenXmlValidator(FileFormatVersions.Office2019).Validate(deck));
        var part = Assert.Single(Assert.Single(deck.PresentationPart!.SlideParts).ChartParts);
        var series = Assert.Single(part.ChartSpace!.Descendants<C.BarChartSeries>());
        Assert.Equal(["Data!$B$1", "Data!$A$2:$A$4", "Data!$B$2:$B$4"], series.Descendants<C.Formula>().Select(formula => formula.Text));
        Assert.Empty(part.ExternalRelationships);
        using var data = part.EmbeddedPackagePart!.GetStream(FileMode.Open, FileAccess.Read);
        using var workbook = new XLWorkbook(data);
        var sheet = workbook.Worksheet("Data");
        Assert.Equal("Days", sheet.Cell("B1").GetString());
        Assert.Equal("Alpha", sheet.Cell("A2").GetString());
        Assert.Equal("'23", sheet.Cell("A3").GetString());
        Assert.Equal("=Gamma", sheet.Cell("A4").GetString());
        Assert.False(sheet.Cell("A4").HasFormula);
        var preview = Assert.Single(PresentationDocumentService.Preview(bytes));
        var bars = Assert.Single(preview.Charts);
        Assert.Equal("Days", bars.Name);
        Assert.Equal(31.5, bars.Items[0].Value);
        Assert.Equal("=Gamma", bars.Items[2].Label);
        Assert.Equal(31.5, sheet.Cell("B2").GetDouble());
        Assert.Equal(21, sheet.Cell("B3").GetDouble());
        Assert.Equal(0, sheet.Cell("B4").GetDouble());
        Assert.Equal("Lead time\nDays\nAlpha | 31.5\n'23 | 21\n=Gamma | 0", Assert.Single(PresentationDocumentService.Inspect(bytes)).Text);
    }

    [Theory]
    [InlineData("| A | B |\n| a |")]
    [InlineData("| A | B | C | D | E |\n| 1 | 2 | 3 | 4 | 5 |")]
    [InlineData("Chart: Price\nA | 12.5")]
    [InlineData("Chart: Price\nA | =1+2\nB | 4")]
    [InlineData("Chart: Price\nA | 2,25\nB | 4")]
    [InlineData("Chart: Price\nA | 1234567890123456\nB | 4")]
    public void Rejects_inconsistent_tables_and_ambiguous_chart_data(string body) {
        Assert.Throws<ArgumentException>(() => PresentationDocumentService.Create([new("Title", body)], new Dictionary<string, byte[]>()));
    }

    [Fact]
    public void Enforces_notes_limits_and_rejects_combining_charts_with_images() {
        var oversized = new PresentationSlide("Title", "Example") { Notes = new string('A', PresentationDocumentService.MaxNotesLength + 1) };
        Assert.Throws<ArgumentException>(() => PresentationDocumentService.Create([oversized], new Dictionary<string, byte[]>()));
        Assert.Throws<ArgumentException>(() => PresentationDocumentService.Create(
            [new("Title", "Chart: EUR\nA | 4\nB | 12", "second.png")], new Dictionary<string, byte[]> { ["second.png"] = Convert.FromBase64String(Png) }));
    }

    [Theory]
    [InlineData("<script/>")]
    [InlineData("<image href='outside.png'/>")]
    [InlineData("<g onclick='example'/>")]
    [InlineData("<rect fill='url(external.svg)'/>")]
    [InlineData("<foreignObject/>")]
    public void Rejects_active_or_externally_referenced_SVG(string element) {
        var image = Encoding.UTF8.GetBytes(Vector.Replace("</svg>", element + "</svg>", StringComparison.Ordinal));
        Assert.Throws<InvalidDataException>(() => PresentationDocumentService.Create(
            [new("Slide", "", "chart.svg")], new Dictionary<string, byte[]> { ["chart.svg"] = image }));
    }

    [Fact]
    public void Rejects_missing_images_invalid_content_and_unbounded_slides() {
        var empty = new Dictionary<string, byte[]>();
        Assert.Throws<ArgumentException>(() => PresentationDocumentService.Create([new("A", "", "missing.png")], empty));
        Assert.Throws<ArgumentException>(() => PresentationDocumentService.Create(
            Enumerable.Repeat(new PresentationSlide("A", ""), PresentationDocumentService.MaxSlides + 1).ToArray(), empty));
        Assert.Throws<InvalidDataException>(() => PresentationDocumentService.Inspect([1, 2, 3]));
        Assert.Throws<InvalidDataException>(() => PresentationDocumentService.Create(
            [new("A", "", "bad.png")], new Dictionary<string, byte[]> { ["bad.png"] = [1, 2, 3] }));
    }

    [Fact]
    public async Task Tool_accepts_nested_slide_arguments_and_reads_back_artifact_with_receipts() {
        var directory = Directory.CreateTempSubdirectory("cdia-presentations-");
        try {
            var plugin = CreatePlugin(directory.FullName);
            File.WriteAllText(Path.Combine(directory.FullName, "chart.svg"), Vector);
            var writer = AIFunctionFactory.Create(plugin.Write, ToolContractCatalog.WorkspaceWritePresentation);
            var arguments = new AIFunctionArguments {
                ["presentationPath"] = "report.pptx",
                ["slides"] = JsonSerializer.Deserialize<JsonElement>("""[{"title":"Offer","body":"Total 500","imagePath":"chart.svg"}]""")
            };
            var written = JsonSerializer.SerializeToElement(await writer.InvokeAsync(arguments));
            Assert.True(written.GetProperty("succeeded").GetBoolean());

            var read = plugin.Inspect("report.pptx");
            Assert.Equal(new PresentationSlideSummary(1, "Offer\nTotal 500", 1), Assert.Single(read.Slides));
            Assert.Equal(ToolContractCatalog.WorkspaceInspectPresentation, read.Receipt.Operation);
            Assert.False(read.Receipt.MutatesWorkspace);
            Assert.Throws<AgentToolConflictException>(() => plugin.Write("report.pptx", [new("Changed", "700")]));
            Assert.Equal(read.Slides, plugin.Inspect("report.pptx").Slides);
            var replacement = plugin.Write("report.pptx", [new("Changed", "700")], overwrite: true);
            Assert.True(replacement.Receipt.MutatesWorkspace);
            Assert.Equal(ToolContractCatalog.WorkspaceWritePresentation, replacement.Receipt.Operation);
            Assert.Equal("application/vnd.openxmlformats-officedocument.presentationml.presentation", Assert.Single(replacement.Receipt.ArtifactReferences).ContentType);
            Assert.Equal("Changed\n700", Assert.Single(plugin.Inspect("report.pptx").Slides).Text);
        } finally {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void Uses_workspace_guards_for_input_images_inspection_and_writes() {
        var directory = Directory.CreateTempSubdirectory("cdia-presentations-");
        try {
            var plugin = CreatePlugin(directory.FullName);
            var restricted = CreatePlugin(directory.FullName, canWrite: false);
            Assert.Throws<WorkspaceToolAccessDeniedException>(() => restricted.Write("report.pptx", [new("A", "B")]));
            Assert.Throws<AgentToolInputValidationException>(() => plugin.Write("report.txt", [new("A", "B")]));
            Assert.Throws<AgentToolInputValidationException>(() => plugin.Write("../outside.pptx", [new("A", "B")]));
            Assert.Throws<AgentToolInputValidationException>(() => plugin.Inspect("../outside.pptx"));
            Assert.Throws<AgentToolInputValidationException>(() => plugin.Write("report.pptx", [new("A", "B", "../outside.svg")]));
            Assert.Throws<AgentToolInputValidationException>(() => plugin.Write("report.pptx", [new("A", "B", "missing.svg")]));
            Assert.False(File.Exists(Path.Combine(directory.FullName, "report.pptx")));
        } finally {
            directory.Delete(recursive: true);
        }
    }

    private static WorkspacePresentationRuntimePlugin CreatePlugin(string root, bool canWrite = true)
        => new(root, TestWorkspaceServices.PhysicalPathPolicyFactory, WorkspaceScopeDescriptor.Sandbox,
            new AgentWorkspaceToolAccessSettings { CanReadFiles = true, CanWriteFiles = canWrite }, TestExternalTargetPathRegistry.Create());
}
