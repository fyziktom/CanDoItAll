using System.Security.Cryptography;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Tools.Documents;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.Workbench;
using Microsoft.EntityFrameworkCore;
using ClosedXML.Excel;
using Microsoft.Playwright;

namespace CanDoItAll.Tests.Playwright;

public sealed partial class SharedWorkspaceBrowserTests {
    private static async Task AddProjectDocumentsAsync(IPage page, string url, TransferScannerFixture scanner) {
        var sample = await page.Context.NewPageAsync();
        await sample.SetContentAsync("<h1>Quote ORCHID73</h1><p>Garden materials. Total 187 EUR.</p>");
        var pdf = await sample.PdfAsync();
        await sample.CloseAsync();
        var deck = PresentationDocumentService.Create([new("Delivery", "Reference LIME85")], new Dictionary<string, byte[]>());
        foreach (var payload in new FilePayload[] {
            new() { Name = "quote.pdf", MimeType = AgentPromptFile.Pdf, Buffer = pdf },
            new() { Name = "summary.pptx", MimeType = AgentPromptFile.Presentation, Buffer = deck }
        }) {
            await page.GotoAsync(url);
            await page.GetByTestId("resources-add-file").ClickAsync();
            var picker = await page.RunAndWaitForFileChooserAsync(() => page.GetByTestId("project-file-input").ClickAsync());
            await picker.SetFilesAsync(payload);
            await Assertions.Expect(page.GetByTestId("project-file-dialog")).ToContainTextAsync(payload.Name);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var scanned = scanner.VerifyScanAsync(Convert.ToHexString(SHA256.HashData(payload.Buffer)), true, timeout.Token);
            await page.GetByTestId("attach-project-file").ClickAsync();
            await Assertions.Expect(page.GetByTestId("project-file-dialog")).ToHaveCountAsync(0, new() { Timeout = 15000 });
            await scanned;
        }
    }

    private static async Task VerifyReplyExportsAsync(IPage page, TransferScannerFixture scanner, WorkbenchDbContext db,
        string host, Project project, bool live) {
        var chat = page.GetByTestId("assigned-agent-thread");
        async Task<byte[]> ShareAsync(string format, string name, string extension, string? replacement) {
            await chat.GetByTestId("export-reply").ClickAsync();
            var dialog = page.GetByTestId("reply-file-dialog");
            var content = dialog.GetByLabel("Reply file content");
            Assert.Contains("ORCHID73", await content.InputValueAsync(), StringComparison.Ordinal);
            await dialog.GetByLabel("Reply file format").SelectOptionAsync(format);
            await dialog.GetByLabel("Reply file name").FillAsync(name);
            if (replacement is not null) {
                await content.FillAsync(replacement);
            }
            if (live) {
                await CaptureChatAsync(page, "share-" + name);
            }
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var scan = scanner.ScanGeneratedFileAsync(timeout.Token);
            await dialog.GetByTestId("save-reply-file").ClickAsync();
            var fileName = name + extension;
            await Assertions.Expect(chat.GetByTestId("export-confirmed")).ToContainTextAsync(fileName, new() { Timeout = 20000 });
            var row = await db.Set<ProjectObjectRecord>().AsNoTracking().SingleAsync(item => item.ProjectId == project.Id && item.Title == fileName);
            var download = await page.Context.APIRequest.GetAsync($"{host}/team/attachments/{project.Id:D}/{project.LifetimeId:D}/{row.Id:D}");
            Assert.Equal(200, download.Status);
            var bytes = await download.BodyAsync();
            Assert.Equal(await scan, Convert.ToHexString(SHA256.HashData(bytes)));
            return bytes;
        }
        var workbook = await ShareAsync("Spreadsheet", "Comparison", ".xlsx", live ? null : "|Code|Delta|\n|ORCHID73|53|\n|=2+3|005|\n||10.50|");
        using var stream = new MemoryStream(workbook);
        using var book = new XLWorkbook(stream);
        var sheet = book.Worksheet(1);
        Assert.Equal("ORCHID73", sheet.Cell("A2").GetString());
        Assert.Equal(53, sheet.Cell(live ? "C2" : "B2").GetDouble());
        if (!live) {
            Assert.False(sheet.Cell("A3").HasFormula);
            Assert.Equal("=2+3", sheet.Cell("A3").GetString());
            Assert.Equal("005", sheet.Cell("B3").GetString());
            Assert.True(sheet.Cell("A4").IsEmpty());
            Assert.Equal(10.5, sheet.Cell("B4").GetDouble());
        }
        var slides = await ShareAsync("Presentation", "Garden", ".pptx", "Quote ORCHID73\nGarden materials\n---\nReview\nDifference 53 EUR");
        var presentation = PresentationDocumentService.Inspect(slides);
        Assert.Equal(2, presentation.Count);
        Assert.Contains("Difference 53 EUR", presentation[1].Text, StringComparison.Ordinal);
    }

    private static async Task VerifyProjectDocumentAsync(IPage page, bool live) {
        var chat = page.GetByTestId("assigned-agent-thread");
        var message = chat.GetByTestId("chat-prompt-input");
        var prompt = live
            ? "Read the quote identifier and total from the PDF and the budget from the spreadsheet. Calculate the absolute difference. Return exactly two lines of pipe-separated values. First line Code|Budget|Difference. Second line identifier|integer budget|integer difference. No units, markdown, fences or other text."
            : "Return only the quote identifier in the PDF.";
        await message.FillAsync(prompt);
        var picker = chat.GetByLabel("Project document", new() { Exact = true });
        await picker.SelectOptionAsync(new SelectOptionValue { Label = "No attachment" });
        await picker.SelectOptionAsync(new SelectOptionValue { Label = "quote.pdf" });
        await Assertions.Expect(message).ToHaveValueAsync(prompt);
        if (live) {
            using var book = new XLWorkbook();
            var sheet = book.AddWorksheet("Materials");
            sheet.Cell("A1").Value = "Budget EUR";
            sheet.Cell("A2").Value = 134;
            using var data = new MemoryStream();
            book.SaveAs(data);
            var file = new FilePayload { Name = "budget.xlsx", MimeType = AgentPromptFile.Sheet, Buffer = data.ToArray() };
            await chat.GetByTestId("chat-file-attachment-input").SetInputFilesAsync(file);
            await Assertions.Expect(chat.GetByTestId("assigned-images")).ToContainTextAsync(file.Name);
            await CaptureChatAsync(page, "project-pdf-and-xlsx");
        }
        await chat.GetByTestId("chat-send-button").ClickAsync();
        var replies = chat.GetByTestId("conversation-message");
        await Assertions.Expect(replies.Last).ToContainTextAsync("ORCHID73", new() { Timeout = live ? 90000 : 10000 });
        await Assertions.Expect(replies.First).ToContainTextAsync("quote.pdf");
        if (live) {
            await Assertions.Expect(replies.Last).ToContainTextAsync("134");
            await Assertions.Expect(replies.Last).ToContainTextAsync("53");
            await CaptureChatAsync(page, "project-pdf-comparison");
        }
    }
}
