using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Maf;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Tools.Documents;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using Microsoft.Extensions.AI;
using System.Text;
using System.Text.Json;

namespace CanDoItAll.Tests.Unit.AgentFramework;

public sealed class PresentationDocumentTests {
    private const string Vector = """<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 400 200"><rect width="400" height="200" fill="#234567"/></svg>""";
    private const string Png = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=";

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
        Assert.Equal([
            new PresentationSlideSummary(1, "Rozpočet\nPůvodní < 200\nNový & schválený", 1),
            new PresentationSlideSummary(2, "Zahrada\nNabídka", 1),
            new PresentationSlideSummary(3, "Shrnutí\nHotovo", 0)
        ], PresentationDocumentService.Inspect(bytes));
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
