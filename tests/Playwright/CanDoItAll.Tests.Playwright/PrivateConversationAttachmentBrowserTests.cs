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
        foreach (var (username, display) in new[] { ("writer", "Alex Writer"), ("reader", "Robin Reader") }) {
            using var created = await shared.Client.PostAsJsonAsync("/api/access/users", new ApiUserCreateRequest(username, display, password, true, []));
            created.EnsureSuccessStatusCode();
        }
        shared.Client.DefaultRequestHeaders.Authorization = null;

        using var playwright = await Microsoft.Playwright.Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync();
        var options = new BrowserNewContextOptions { IgnoreHTTPSErrors = true, ViewportSize = new() { Width = 1600, Height = 1000 } };
        await using var writers = await browser.NewContextAsync(options);
        await using var readers = await browser.NewContextAsync(options);
        var author = await SignInAsync(writers, shared, "writer", password);
        var reader = await SignInAsync(readers, shared, "reader", password);
        await OpenPageAsync(author, "Conversations");
        await Assertions.Expect(author.GetByTestId("private-workspace")).ToHaveAttributeAsync("data-interactive", "true");
        await author.GetByTestId("private-new").ClickAsync();
        await author.GetByTestId("private-directory-user").Filter(new() { HasText = "Robin Reader" }).ClickAsync();
        await author.GetByTestId("private-create").ClickAsync();
        await Assertions.Expect(author.GetByTestId("private-title")).ToHaveTextAsync("Robin Reader");
        const string draft = "This unsent note stays private.";
        await author.GetByTestId("private-compose").FillAsync(draft);

        const string marker = "Confirm dock 14 at the morning inspection.";
        var text = new FilePayload { Name = "inspection.txt", MimeType = "text/plain", Buffer = Encoding.UTF8.GetBytes(marker) };
        var image = new FilePayload {
            Name = "sample.png", MimeType = "image/png",
            Buffer = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=")
        };
        await SendFileAsync(text);
        await SendFileAsync(image);
        await Assertions.Expect(author.GetByTestId("private-message")).ToHaveCountAsync(2);
        await Assertions.Expect(author.GetByTestId("private-compose")).ToHaveValueAsync(draft);

        await reader.GotoAsync(author.Url);
        await Assertions.Expect(reader.GetByTestId("private-workspace")).ToHaveAttributeAsync("data-interactive", "true");
        await Assertions.Expect(reader.GetByTestId("private-title")).ToHaveTextAsync("Alex Writer");
        var attachments = reader.GetByTestId("private-attachment");
        await Assertions.Expect(attachments).ToHaveCountAsync(2);
        await Assertions.Expect(reader.GetByTestId("private-transcript")).Not.ToContainTextAsync(draft);
        var thumbnail = attachments.Filter(new() { HasText = image.Name }).Locator("img");
        await Assertions.Expect(thumbnail).ToBeVisibleAsync();
        Assert.True(await thumbnail.EvaluateAsync<bool>("image => image.decode().then(() => image.naturalWidth > 0 && image.naturalHeight > 0)"));
        await CaptureConversationAsync(reader, "chat-files");
        foreach (var upload in new[] { text, image }) {
            await attachments.Filter(new() { HasText = upload.Name }).ClickAsync();
            var preview = reader.GetByTestId("private-file-dialog");
            var viewer = preview.GetByTestId("file-interaction");
            await Assertions.Expect(viewer).ToHaveAttributeAsync("data-state", "loaded", new() { Timeout = 30000 });
            if (upload == text) {
                await AssertReadablePreviewAsync(viewer, marker);
                await CaptureConversationAsync(reader, "chat-file-preview");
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

        async Task SendFileAsync(FilePayload upload) {
            await author.GetByTestId("private-upload").ClickAsync();
            await Assertions.Expect(author.GetByTestId("private-upload-chat")).ToBeVisibleAsync();
            await Assertions.Expect(author.GetByTestId("private-upload-project")).ToHaveCountAsync(0);
            var chooser = await author.RunAndWaitForFileChooserAsync(() => author.GetByTestId("private-upload-input").ClickAsync());
            await chooser.SetFilesAsync(upload);
            await Assertions.Expect(author.GetByTestId("private-upload-dialog")).ToContainTextAsync(upload.Name);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var scan = scanner.VerifyScanAsync(Convert.ToHexString(SHA256.HashData(upload.Buffer)), true, timeout.Token);
            await author.GetByTestId("private-upload-save").ClickAsync();
            await scan;
            await Assertions.Expect(author.GetByTestId("private-upload-dialog")).ToBeHiddenAsync();
            await Assertions.Expect(author.GetByTestId("private-attachment").Last).ToContainTextAsync(upload.Name);
        }
    }
}
