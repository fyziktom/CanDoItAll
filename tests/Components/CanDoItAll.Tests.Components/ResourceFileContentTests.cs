using Bunit;
using CanDoItAll.Components.BaseLib;
using CanDoItAll.FileTools.FileInteraction;
using CanDoItAll.FileTools.FileInteraction.Components;
using CanDoItAll.FileTools.FileInteraction.Spreadsheet;
using CanDoItAll.FileTools.FileInteraction.Spreadsheet.Components;
using CanDoItAll.Resources.UI;
using ClosedXML.Excel;
using Microsoft.Extensions.DependencyInjection;

namespace CanDoItAll.Tests.Components.Shell;

public sealed class ResourceFileContentTests {
    [Fact]
    public async Task Workbook_preview_displays_stored_cells_without_launching_a_browser_download() {
        using var context = CreateContext();
        using var workbook = new XLWorkbook();
        var sheet = workbook.AddWorksheet("Materials");
        sheet.Cell("A1").Value = "Garden budget";
        sheet.Cell("B1").Value = 134;
        using var stream = new MemoryStream();
        workbook.SaveAs(stream);

        var cut = Open(context, "budget.xlsx", FileInteractionSpreadsheetExtensions.XlsxMediaType, stream.ToArray());

        var interaction = cut.FindComponent<FileInteraction>();
        await interaction.WaitForAssertionAsync(() => Assert.Single(interaction.FindComponents<SpreadsheetFileView>()));
        var spreadsheet = interaction.FindComponent<SpreadsheetFileView>();
        await spreadsheet.WaitForAssertionAsync(() => {
            var grid = spreadsheet.Find("[data-testid='spreadsheet-grid']");
            Assert.Contains("Garden budget", grid.TextContent, StringComparison.Ordinal);
            Assert.Contains("134", grid.TextContent, StringComparison.Ordinal);
            Assert.Empty(cut.FindAll("iframe"));
        }, TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task Unsupported_document_keeps_the_download_action_and_explains_why_no_preview_is_available() {
        using var context = CreateContext();

        var cut = Open(context, "summary.pptx", "application/vnd.openxmlformats-officedocument.presentationml.presentation", [1, 2, 3]);

        var interaction = cut.FindComponent<FileInteraction>();
        await interaction.WaitForAssertionAsync(() => {
            var notice = interaction.Find("[data-testid='interaction-metadata-view']");
            Assert.Contains("summary.pptx", notice.TextContent, StringComparison.Ordinal);
            Assert.NotNull(cut.Find("a[download][href='/project-file']"));
            Assert.Empty(cut.FindAll("iframe"));
        });
    }

    private static BunitContext CreateContext() {
        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddLogging();
        context.Services.AddCanDoItAllBaseLib();
        context.Services.AddFileInteractionComponents(builder => builder.AddBuiltIns().AddMetadataFallback().AddSpreadsheet());
        return context;
    }

    private static IRenderedComponent<ResourceFileContent> Open(BunitContext context, string name, string mediaType, byte[] content) {
        var request = new FileInteractionRequest(new FileReference("project", "file"), name, FileInteractionMode.View, mediaType, content.Length);
        return context.Render<ResourceFileContent>(parameters => parameters
            .Add(component => component.BrowserLabel, "Resources")
            .Add(component => component.Preview, request)
            .Add(component => component.Content, new ContentSource(content, mediaType))
            .Add(component => component.DownloadUrl, "/project-file"));
    }

    private sealed class ContentSource(byte[] content, string mediaType) : IFileContentSource {
        public ValueTask<FileContentLease> OpenReadAsync(FileContentReadRequest request, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new FileContentLease(new MemoryStream(content, writable: false), mediaType, content.Length));
    }
}
