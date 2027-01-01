using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.Modules.Workspace.ApiAccess;
using Microsoft.Playwright;

namespace CanDoItAll.Tests.Playwright;

public sealed partial class SharedWorkspaceBrowserTests {
    [Fact]
    public async Task Private_chat_files_are_scanned_previewed_and_downloaded_without_a_project() {
        await using var shared = new ApiAccessProductionHost();
        var password = ApiAccessProductionHost.Secret();
        using var scanner = new TransferScannerFixture();
        var settings = SharedSettings(shared);
        settings[SharedTransferOptions.SectionName + ":LocalClamAvPort"] = scanner.Port.ToString(System.Globalization.CultureInfo.InvariantCulture);
        await shared.StartAsync(password, overrides: settings, readinessPath: "/health");
        using var login = await shared.Client.PostAsJsonAsync("/api/access/login", new ApiLoginRequest("admin", password));
        login.EnsureSuccessStatusCode();
        var bearer = (await login.Content.ReadFromJsonAsync<ApiLoginResult>())!.Token;
        shared.ProtectSecrets(bearer);
        shared.Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        const string reviewer = "Kim Reviewer";
        foreach (var (username, display) in new[] { ("writer", "Alex Writer"), ("reader", "Robin Reader"), ("reviewer", reviewer) }) {
            using var created = await shared.Client.PostAsJsonAsync("/api/access/users", new ApiUserCreateRequest(username, display, password, true, []));
            created.EnsureSuccessStatusCode();
        }
        shared.Client.DefaultRequestHeaders.Authorization = null;

        using var playwright = await Microsoft.Playwright.Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync();
        var options = new BrowserNewContextOptions { IgnoreHTTPSErrors = true, ViewportSize = new() { Width = 1600, Height = 1000 } };
        await using var writers = await browser.NewContextAsync(options);
        await using var readers = await browser.NewContextAsync(options);
        await using var reviewers = await browser.NewContextAsync(options);
        var author = await SignInAsync(writers, shared, "writer", password);
        var reader = await SignInAsync(readers, shared, "reader", password);
        var guest = await SignInAsync(reviewers, shared, "reviewer", password);
        await StartFileDiscussionAsync(author, "Robin Reader");
        var direct = author.Url;
        const string draft = "This unsent note stays private.";
        await author.GetByTestId("private-compose").FillAsync(draft);

        const string marker = "Confirm dock 14 at the morning inspection.";
        var text = new FilePayload { Name = "inspection.txt", MimeType = "text/plain", Buffer = Encoding.UTF8.GetBytes(marker) };
        var image = new FilePayload {
            Name = "sample.png", MimeType = "image/png",
            Buffer = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=")
        };
        await SendDiscussionFileAsync(author, text, scanner);
        await SendDiscussionFileAsync(author, image, scanner);
        await Assertions.Expect(author.GetByTestId("private-message")).ToHaveCountAsync(2);
        await Assertions.Expect(author.GetByTestId("private-compose")).ToHaveValueAsync(draft);

        await reader.GotoAsync(direct);
        await WaitForDiscussionAsync(reader);
        await Assertions.Expect(reader.GetByTestId("private-title")).ToHaveTextAsync("Alex Writer");
        var attachments = reader.GetByTestId("private-attachment");
        await Assertions.Expect(attachments).ToHaveCountAsync(2);
        await Assertions.Expect(reader.GetByTestId("private-transcript")).Not.ToContainTextAsync(draft);
        await CaptureConversationAsync(reader, "chat-files");
        await VerifyDiscussionFileAsync(reader, 0, text, "chat-file-preview");
        await VerifyDiscussionFileAsync(reader, 1, image);

        var revised = new FilePayload { Name = text.Name, MimeType = text.MimeType, Buffer = "Correction: inspect dock 28."u8.ToArray() };
        await SendDiscussionFileAsync(reader, revised, scanner);
        await SendDiscussionLineAsync(reader, image.Name);
        await Assertions.Expect(author.GetByTestId("private-message")).ToHaveCountAsync(4, new() { Timeout = 30000 });
        await Assertions.Expect(author.GetByTestId("private-compose")).ToHaveValueAsync(draft);
        await InviteIntoFileGroupAsync(author, guest, reviewer, "Inspection review", fileCount: 3, includeFiles: true);
        await Assertions.Expect(guest.GetByTestId("private-transcript")).Not.ToContainTextAsync(draft);
        await Assertions.Expect(guest.GetByTestId("private-message").First).ToContainTextAsync("Alex Writer");
        await Assertions.Expect(guest.GetByTestId("private-message").Nth(2)).ToContainTextAsync("Robin Reader");
        await VerifyReviewedFilesAsync();
        await CaptureConversationAsync(guest, "group-files");
        await SendDiscussionLineAsync(guest, "Review completed.");
        await guest.GotoAsync(direct);
        await Assertions.Expect(guest.GetByTestId("private-error")).ToContainTextAsync("unavailable");
        await Assertions.Expect(guest.GetByTestId("private-attachment")).ToHaveCountAsync(0);
        await reader.ReloadAsync();
        await WaitForDiscussionAsync(reader);
        await Assertions.Expect(reader.GetByTestId("private-message")).ToHaveCountAsync(4);
        await VerifyDiscussionFileAsync(reader, 2, revised);

        await author.GotoAsync(direct);
        await WaitForDiscussionAsync(author);
        await InviteIntoFileGroupAsync(author, guest, reviewer, "Text handover", fileCount: 3, includeFiles: false);
        await Assertions.Expect(guest.GetByTestId("private-attachment")).ToHaveCountAsync(0);
        await Assertions.Expect(guest.GetByTestId("private-message").Filter(new() { HasText = "Attachment omitted" })).ToHaveCountAsync(3);
        await Assertions.Expect(guest.GetByTestId("private-transcript")).Not.ToContainTextAsync(text.Name);
        await guest.GetByTestId("private-share-thread").ClickAsync();
        var dialog = guest.GetByTestId("private-share-dialog");
        await Assertions.Expect(dialog).ToBeVisibleAsync();
        await Assertions.Expect(guest.GetByTestId("share-query")).ToBeEnabledAsync();
        await Assertions.Expect(guest.GetByTestId("share-mode-files")).ToHaveCountAsync(0);
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Close", Exact = true }).ClickAsync();
        await Assertions.Expect(dialog).ToHaveCountAsync(0);
        var later = new FilePayload { Name = "direct-only.txt", MimeType = text.MimeType, Buffer = "Private follow-up."u8.ToArray() };
        await SendDiscussionFileAsync(reader, later, scanner);
        await ReviewMissingAsync(3);
        await author.GetByTestId("share-group-files").UncheckAsync();
        await Assertions.Expect(author.GetByTestId("share-restore-files")).ToBeDisabledAsync();
        await author.GetByTestId("share-include-file").Nth(2).CheckAsync();
        await Assertions.Expect(author.GetByTestId("share-group-scope")).ToContainTextAsync("1 of 3 selected");
        await CaptureConversationAsync(author, "group-files-recovery");
        await RestoreAsync(1);
        await Assertions.Expect(guest.GetByTestId("private-message").First).ToContainTextAsync("Attachment omitted");
        await VerifyDiscussionFileAsync(guest, 2, revised);
        await ReviewMissingAsync(2);
        await RestoreAsync(3);
        await guest.ReloadAsync();
        await WaitForDiscussionAsync(guest);
        await VerifyReviewedFilesAsync();

        async Task ReviewMissingAsync(int count) {
            await author.GetByTestId("private-share-thread").ClickAsync();
            await author.GetByTestId("share-mode-files").ClickAsync();
            await Assertions.Expect(author.GetByTestId("share-missing-files")).ToContainTextAsync($"{count} files");
            await Assertions.Expect(author.GetByTestId("share-include-file")).ToHaveCountAsync(count);
            await Assertions.Expect(author.GetByTestId("private-share-dialog")).Not.ToContainTextAsync(later.Name);
        }

        async Task RestoreAsync(int expectedFiles) {
            await author.GetByTestId("share-restore-files").ClickAsync();
            await Assertions.Expect(author.GetByTestId("share-complete")).ToBeVisibleAsync();
            await Assertions.Expect(author.GetByTestId("share-mode-manage")).ToBeEnabledAsync();
            var share = author.GetByTestId("private-share-dialog");
            await share.GetByRole(AriaRole.Button, new() { Name = "Close", Exact = true }).ClickAsync();
            await Assertions.Expect(share).ToHaveCountAsync(0);
            await Assertions.Expect(guest.GetByTestId("private-attachment")).ToHaveCountAsync(expectedFiles, new() { Timeout = 25000 });
        }

        async Task VerifyReviewedFilesAsync() {
            await Assertions.Expect(guest.GetByTestId("private-message")).ToHaveCountAsync(4);
            await Assertions.Expect(guest.GetByTestId("private-attachment")).ToHaveCountAsync(3);
            await VerifyDiscussionFileAsync(guest, 0, text);
            await VerifyDiscussionFileAsync(guest, 1, image);
            await VerifyDiscussionFileAsync(guest, 2, revised);
            var plain = guest.GetByTestId("private-message").Last;
            await Assertions.Expect(plain).ToContainTextAsync(image.Name);
            await Assertions.Expect(plain.GetByTestId("private-attachment")).ToHaveCountAsync(0);
        }
    }

    private static async Task SendDiscussionFileAsync(IPage sender, FilePayload upload, TransferScannerFixture? scanner = null) {
        await sender.GetByTestId("private-upload").ClickAsync();
        await Assertions.Expect(sender.GetByTestId("private-upload-chat")).ToHaveAttributeAsync("aria-pressed", "true");
        await Assertions.Expect(sender.GetByTestId("private-upload-project")).ToHaveCountAsync(0);
        var chooser = await sender.RunAndWaitForFileChooserAsync(() => sender.GetByTestId("private-upload-input").ClickAsync());
        await chooser.SetFilesAsync(upload);
        var dialog = sender.GetByTestId("private-upload-dialog");
        await Assertions.Expect(dialog).ToContainTextAsync(upload.Name);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var scan = scanner?.VerifyScanAsync(Convert.ToHexString(SHA256.HashData(upload.Buffer)), true, timeout.Token);
        await sender.GetByTestId("private-upload-save").ClickAsync();
        if (scan is not null) {
            await scan;
        }
        await Assertions.Expect(dialog).ToBeHiddenAsync(new() { Timeout = 30000 });
        await Assertions.Expect(sender.GetByTestId("private-attachment").Last).ToContainTextAsync(upload.Name);
    }

    private static async Task StartFileDiscussionAsync(IPage sender, string recipient) {
        await OpenPageAsync(sender, "Conversations");
        await WaitForDiscussionAsync(sender);
        await sender.GetByTestId("private-new").ClickAsync();
        await sender.GetByTestId("private-directory-user").Filter(new() { HasText = recipient }).ClickAsync();
        await sender.GetByTestId("private-create").ClickAsync();
        await Assertions.Expect(sender.GetByTestId("private-title")).ToHaveTextAsync(recipient);
    }

    private static async Task InviteIntoFileGroupAsync(IPage owner, IPage guest, string recipient, string title, int fileCount, bool includeFiles) {
        await Assertions.Expect(owner.GetByTestId("private-attachment")).ToHaveCountAsync(fileCount);
        var direct = owner.Url;
        await owner.GetByTestId("private-share-thread").ClickAsync();
        await owner.GetByTestId("share-mode-person").ClickAsync();
        await owner.GetByTestId("share-person").Filter(new() { HasText = recipient }).ClickAsync();
        await owner.GetByTestId("share-group-title").FillAsync(title);
        var files = owner.GetByTestId("share-group-files");
        await Assertions.Expect(files).ToBeCheckedAsync();
        var scope = owner.GetByTestId("share-group-scope");
        await Assertions.Expect(scope).ToContainTextAsync($"{fileCount} of {fileCount} selected");
        if (!includeFiles) {
            await files.UncheckAsync();
            await Assertions.Expect(scope).ToContainTextAsync($"0 of {fileCount} selected");
        }
        await Assertions.Expect(owner.GetByTestId("share-invite")).ToBeEnabledAsync();
        await CaptureConversationAsync(owner, includeFiles ? "group-files-invite" : "group-text-invite");
        await owner.GetByTestId("share-invite").ClickAsync();
        await owner.GetByTestId("share-open-group").ClickAsync();
        await Assertions.Expect(owner.GetByTestId("private-title")).ToHaveTextAsync(title);
        Assert.NotEqual(direct, owner.Url);
        await Assertions.Expect(owner.GetByTestId("private-attachment")).ToHaveCountAsync(includeFiles ? fileCount : 0);
        await guest.GotoAsync(owner.Url);
        await WaitForDiscussionAsync(guest);
        await Assertions.Expect(guest.GetByTestId("private-accept")).ToBeVisibleAsync();
        await Assertions.Expect(guest.GetByTestId("private-message")).ToHaveCountAsync(0);
        await Assertions.Expect(guest.GetByTestId("private-attachment")).ToHaveCountAsync(0);
        await guest.GetByTestId("private-accept").ClickAsync();
        await Assertions.Expect(guest.GetByTestId("private-compose")).ToBeVisibleAsync();
        await guest.ReloadAsync();
        await WaitForDiscussionAsync(guest);
        await Assertions.Expect(guest.GetByTestId("private-title")).ToHaveTextAsync(title);
        await Assertions.Expect(guest.GetByTestId("private-attachment")).ToHaveCountAsync(includeFiles ? fileCount : 0);
    }

    private static async Task VerifyDiscussionFileAsync(IPage reader, int index, FilePayload upload, string? screenshot = null,
        string? worksheetValue = null) {
        var attachment = reader.GetByTestId("private-message").Nth(index).GetByTestId("private-attachment");
        await Assertions.Expect(attachment).ToContainTextAsync(upload.Name);
        if (upload.MimeType == "image/png") {
            var thumbnail = attachment.Locator("img");
            await Assertions.Expect(thumbnail).ToBeVisibleAsync();
            Assert.True(await thumbnail.EvaluateAsync<bool>("image => image.decode().then(() => image.naturalWidth > 0 && image.naturalHeight > 0)"));
        }
        await attachment.ClickAsync();
        var preview = reader.GetByTestId("private-file-dialog");
        var viewer = preview.GetByTestId("file-interaction");
        await Assertions.Expect(viewer).ToHaveAttributeAsync("data-state", "loaded", new() { Timeout = 30000 });
        await Assertions.Expect(preview).ToBeVisibleAsync();
        await Assertions.Expect(viewer).ToBeVisibleAsync();
        if (upload.MimeType == "text/plain") {
            await AssertReadablePreviewAsync(viewer, Encoding.UTF8.GetString(upload.Buffer));
        }
        if (worksheetValue is not null) {
            var worksheet = viewer.GetByTestId("spreadsheet-grid");
            await Assertions.Expect(worksheet).ToBeVisibleAsync(new() { Timeout = 90000 });
            await Assertions.Expect(worksheet).ToContainTextAsync(worksheetValue);
        }
        if (screenshot is not null) {
            await CaptureConversationAsync(reader, screenshot);
        }
        var download = await reader.RunAndWaitForDownloadAsync(() => preview.GetByTestId("private-file-download").ClickAsync());
        Assert.Equal(upload.Name, download.SuggestedFilename);
        await using var stream = await download.CreateReadStreamAsync();
        using var copy = new MemoryStream();
        await stream.CopyToAsync(copy);
        Assert.Equal(upload.Buffer, copy.ToArray());
        await reader.Keyboard.PressAsync("Escape");
        await Assertions.Expect(preview).ToBeHiddenAsync();
    }
}
