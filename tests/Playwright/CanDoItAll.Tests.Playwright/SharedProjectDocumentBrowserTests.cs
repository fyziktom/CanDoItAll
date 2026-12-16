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
        if (live) {
            await CheckGeneratedDeckAsync(page, scanner, db, project, host);
            await VerifyAdditionalSourcesAsync(chat);
        }
    }

    private static async Task VerifyAdditionalSourcesAsync(ILocator chat) {
        var input = chat.GetByTestId("chat-prompt-input");
        var send = chat.GetByTestId("chat-send-button");
        var page = chat.Page;
        var messages = chat.GetByTestId("conversation-message");
        var start = await messages.CountAsync();
        await input.FillAsync("Read Comparison.xlsx and quote.pdf. Create an XLSX with the quote code, budget and difference. Add it to this project.");
        var share = chat.GetByLabel("Add generated XLSX to project");
        await Assertions.Expect(share).ToBeCheckedAsync();
        await share.UncheckAsync();
        await input.PressAsync("End");
        await input.PressAsync("Space");
        await Assertions.Expect(share).Not.ToBeCheckedAsync();
        await send.ClickAsync();
        await Assertions.Expect(messages.Nth(start)).ToContainTextAsync("Comparison.xlsx", new() { Timeout = 180000 });
        await Assertions.Expect(messages.Nth(start)).ToContainTextAsync("quote.pdf");
        await Assertions.Expect(page.GetByTestId("project-document-confirmation")).ToHaveCountAsync(0);
        await Assertions.Expect(chat.GetByTestId("export-confirmed")).ToHaveCountAsync(0);
        var file = await page.RunAndWaitForDownloadAsync(() => chat.GetByTestId("download-document").ClickAsync());
        using var stream = new MemoryStream(await File.ReadAllBytesAsync(await file.PathAsync()));
        using var workbook = new XLWorkbook(stream);
        var values = workbook.Worksheet(1).CellsUsed().Select(cell => cell.GetString()).ToArray();
        Assert.Contains("ORCHID73", values);
        Assert.Contains("53", values);
        const string followUp = "Create a TXT with only the original quote identifier and the budget from the same sources.";
        await input.FillAsync(followUp);
        await Assertions.Expect(input).ToHaveValueAsync(followUp);
        await Assertions.Expect(send).ToBeEnabledAsync();
        await send.ClickAsync();
        await Assertions.Expect(messages.Nth(start + 2)).ToContainTextAsync("Comparison.xlsx", new() { Timeout = 180000 });
        await Assertions.Expect(messages.Nth(start + 3)).ToContainTextAsync("ORCHID73", new() { Timeout = 90000 });
        await Assertions.Expect(messages.Nth(start + 3)).ToContainTextAsync("134");
        await Assertions.Expect(chat.GetByTestId("export-confirmed")).ToHaveCountAsync(0);
        await CaptureChatAsync(page, "follow-up-documents");
    }

    private static async Task CheckGeneratedDeckAsync(IPage page, TransferScannerFixture scanner, WorkbenchDbContext db, Project project, string host) {
        var chat = page.GetByTestId("assigned-agent-thread");
        await chat.GetByTestId("chat-prompt-input").FillAsync(
            "Create a three-slide PPTX based on the PDF. Include the quote code and the total in EUR. Add it to this project.");
        await Assertions.Expect(page.GetByLabel("Add generated PPTX to project")).ToBeCheckedAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        var scanned = scanner.ScanGeneratedFileAsync(timeout.Token);
        await chat.GetByTestId("chat-send-button").ClickAsync();
        await Assertions.Expect(chat.GetByTestId("chat-execution-stream")).ToContainTextAsync("Drafting PowerPoint slides", new() { Timeout = 30000 });
        await Assertions.Expect(chat.GetByTestId("chat-prompt-input")).Not.ToBeEditableAsync();
        await CaptureChatAsync(page, "draft-presentation");
        await Assertions.Expect(chat.GetByTestId("chat-execution-summary")).ToBeVisibleAsync(new() { Timeout = 210000 });
        await Assertions.Expect(chat.GetByTestId("export-confirmed")).ToContainTextAsync(".pptx");
        await Assertions.Expect(page.GetByTestId("project-document-confirmation")).ToHaveCountAsync(0);
        await CaptureChatAsync(page, "added-presentation");
        var download = await page.RunAndWaitForDownloadAsync(() => chat.GetByTestId("download-presentation").ClickAsync());
        var content = await File.ReadAllBytesAsync(await download.PathAsync());
        Assert.Equal(await scanned, Convert.ToHexString(SHA256.HashData(content)));
        var created = await db.Set<ProjectObjectRecord>().AsNoTracking().SingleAsync(item =>
            item.ProjectId == project.Id && item.Title == download.SuggestedFilename);
        var response = await page.Context.APIRequest.GetAsync($"{host}/team/attachments/{project.Id:D}/{project.LifetimeId:D}/{created.Id:D}");
        Assert.Equal(200, response.Status);
        Assert.Equal(content, await response.BodyAsync());
        var slides = PresentationDocumentService.Inspect(content);
        Assert.Equal(3, slides.Count);
        Assert.Contains(slides, slide => slide.Text.Contains("ORCHID73", StringComparison.Ordinal));
        Assert.Contains(slides, slide => slide.Text.Contains("187", StringComparison.Ordinal));

        var reopened = await page.Context.NewPageAsync();
        try {
            await reopened.GotoAsync(host + "/");
            await reopened.GetByTestId("shell-agent-chats-action").ClickAsync();
            await reopened.GetByRole(AriaRole.Button, new() { Name = "Open chat history for Portfolio assistant" }).ClickAsync();
            await reopened.GetByTestId("agent-thread-history-row").Filter(new() { HasText = "Read the quote identifier" }).ClickAsync();
            var restored = reopened.GetByTestId("download-presentation");
            await Assertions.Expect(restored).ToBeVisibleAsync(new() { Timeout = 20000 });
            var restoredDownload = await reopened.RunAndWaitForDownloadAsync(() => restored.ClickAsync());
            Assert.Equal(download.SuggestedFilename, restoredDownload.SuggestedFilename);
            Assert.Equal(slides, PresentationDocumentService.Inspect(await File.ReadAllBytesAsync(await restoredDownload.PathAsync())));
            await CaptureChatAsync(reopened, "restored-presentation");
            await reopened.GotoAsync($"{host}/resources?project={project.Id:D}");
            await reopened.GetByText(download.SuggestedFilename, new() { Exact = true }).First.DblClickAsync();
            var preview = reopened.GetByTestId("slide-preview");
            await Assertions.Expect(preview).ToContainTextAsync("Slide 1 of 3");
            await preview.GetByRole(AriaRole.Button, new() { Name = "Next slide" }).ClickAsync();
            await Assertions.Expect(preview).ToContainTextAsync("Slide 2 of 3");
            await CaptureChatAsync(reopened, "slide-preview");
            await preview.GetByRole(AriaRole.Button, new() { Name = "Previous slide" }).ClickAsync();
            await Assertions.Expect(preview).ToContainTextAsync("Slide 1 of 3");
        } finally {
            await reopened.CloseAsync();
        }
    }

    private static async Task CancelFileChoiceAsync(ILocator dialog, ILocator chat, string draft) {
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Keep editing" }).ClickAsync();
        await Assertions.Expect(dialog).ToHaveCountAsync(0);
        var input = chat.GetByTestId("chat-prompt-input");
        await Assertions.Expect(input).ToHaveValueAsync(draft);
        var send = chat.GetByTestId("chat-send-button");
        await Assertions.Expect(send).ToBeEnabledAsync();
        await input.FillAsync("");
        await Assertions.Expect(input).ToHaveValueAsync("");
        await Assertions.Expect(send).ToBeDisabledAsync();
    }

    private static async Task CheckDocumentAccessAsync(ILocator window) {
        const string question = "Máme v projektu pdf. co v něm je?";
        var input = window.GetByTestId("chat-prompt-input");
        await input.FillAsync(question);
        await window.GetByTestId("chat-send-button").ClickAsync();
        var notice = window.Page.GetByTestId("project-document-confirmation");
        await Assertions.Expect(notice).ToContainTextAsync("quote.pdf");
        await Assertions.Expect(notice).ToContainTextAsync("Send files to model");
        await Assertions.Expect(notice.GetByTestId("send-with-project-file")).ToHaveCountAsync(0);
        await CancelFileChoiceAsync(notice, window, question);
    }

    private static async Task CheckSwitchDocumentAsync(IPage page) {
        const string question = "Máme v projektu PDF. Co v něm je?";
        var chat = page.GetByTestId("assigned-agent-thread");
        var input = chat.GetByTestId("chat-prompt-input");
        await input.FillAsync(question);
        await chat.GetByTestId("chat-send-button").ClickAsync();
        var choice = page.GetByTestId("project-document-confirmation");
        await Assertions.Expect(choice).ToContainTextAsync("selection.txt");
        await Assertions.Expect(choice.GetByLabel("File to send")).ToContainTextAsync("quote.pdf");
        await Assertions.Expect(choice).ToContainTextAsync("new thread");
        await CancelFileChoiceAsync(choice, chat, question);
        await Assertions.Expect(chat.GetByTestId("conversation-message")).ToHaveCountAsync(2);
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
        await Assertions.Expect(picker).ToHaveValueAsync("");
        await picker.SelectOptionAsync(Guid.Empty.ToString("D"));
        await Assertions.Expect(picker).ToHaveValueAsync(Guid.Empty.ToString("D"));
        await Assertions.Expect(picker).ToContainTextAsync("quote.pdf");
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
        var confirmation = page.GetByTestId("project-document-confirmation");
        var replies = chat.GetByTestId("conversation-message");
        await Assertions.Expect(replies.Last).ToContainTextAsync("ORCHID73", new() { Timeout = live ? 90000 : 10000 });
        await Assertions.Expect(confirmation).ToHaveCountAsync(0);
        await Assertions.Expect(replies.First).ToContainTextAsync("quote.pdf");
        await Assertions.Expect(chat.GetByTestId("chat-execution-summary")).ToContainTextAsync("Reply saved to history");
        await Assertions.Expect(chat.Page.GetByTestId("floating-agent-chat-run-state")).ToHaveTextAsync("Completed");
        if (live) {
            await Assertions.Expect(replies.Last).ToContainTextAsync("134");
            await Assertions.Expect(replies.Last).ToContainTextAsync("53");
            await CaptureChatAsync(page, "project-pdf-comparison");
        }
        const string other = "Is revised.pdf available?";
        await message.FillAsync(other);
        await chat.GetByTestId("chat-send-button").ClickAsync();
        await Assertions.Expect(confirmation).ToContainTextAsync("This thread uses quote.pdf");
        await Assertions.Expect(confirmation.GetByTestId("send-with-project-file")).ToHaveCountAsync(0);
        await CancelFileChoiceAsync(confirmation, chat, other);
    }
}
