using System.Security.Cryptography;
using CanDoItAll.Modules.Collaboration;
using CanDoItAll.Modules.CrmHr;
using CanDoItAll.Modules.Projects;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;

namespace CanDoItAll.Tests.Playwright;

public sealed partial class SharedWorkspaceBrowserTests {
    private static async Task CheckConversationUploadAsync(IPage author, IPage guest, Project project, TransferScannerFixture scanner) {
        await Assertions.Expect(author.GetByTestId("private-workspace")).ToHaveAttributeAsync("data-interactive", "true");
        await Assertions.Expect(author.GetByTestId("private-message").First).ToBeVisibleAsync(new() { Timeout = 20000 });
        var before = await author.GetByTestId("private-message").CountAsync();
        await author.GetByTestId("private-upload").ClickAsync();
        await author.GetByTestId("private-upload-to-project").ClickAsync();
        await author.GetByTestId("private-upload-project").SelectOptionAsync(project.Id.ToString("D"));
        const string name = "conversation-handover.txt";
        const string marker = "Private project file reviewed before handover";
        var bytes = System.Text.Encoding.UTF8.GetBytes(marker);
        var chooser = await author.RunAndWaitForFileChooserAsync(() => author.GetByTestId("private-upload-input").ClickAsync());
        await chooser.SetFilesAsync(new FilePayload { Name = name, MimeType = "text/plain", Buffer = bytes });
        await Assertions.Expect(author.GetByTestId("private-upload-dialog")).ToContainTextAsync(name);
        await CaptureConversationAsync(author, "upload");
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var scan = scanner.VerifyScanAsync(Convert.ToHexString(SHA256.HashData(bytes)), true, deadline.Token);
        await author.GetByTestId("private-upload-save").ClickAsync();
        await scan;
        await Assertions.Expect(author.GetByTestId("private-upload-dialog")).ToBeHiddenAsync(new() { Timeout = 30000 });
        await Assertions.Expect(author.GetByText("Linked File", new() { Exact = true })).ToBeVisibleAsync();
        await Assertions.Expect(author.GetByTestId("private-message")).ToHaveCountAsync(before);
        const string body = "See the handover file.";
        await author.GetByTestId("private-compose").FillAsync(body);
        await author.GetByTestId("private-send").ClickAsync();
        await Assertions.Expect(author.GetByTestId("private-message").Last).ToContainTextAsync(body);
        await author.GetByTestId("private-message").Last.GetByTestId("private-open-link").ClickAsync();
        var preview = author.GetByTestId("file-interaction");
        await Assertions.Expect(preview).ToBeVisibleAsync(new() { Timeout = 30000 });
        await AssertReadablePreviewAsync(preview, marker);
        Assert.Contains($"lifetime={project.LifetimeId:D}", author.Url, StringComparison.Ordinal);
        await guest.GotoAsync(author.Url);
        await Assertions.Expect(guest.GetByTestId("file-interaction")).ToHaveCountAsync(0);
        await Assertions.Expect(guest.Locator("body")).Not.ToContainTextAsync(marker);
        var wrongLifetime = author.Url.Replace(project.LifetimeId.ToString("D"), Guid.NewGuid().ToString("D"), StringComparison.Ordinal);
        await author.GotoAsync(wrongLifetime);
        await Assertions.Expect(author.GetByText("No accessible projects", new() { Exact = true })).ToBeVisibleAsync();
        await Assertions.Expect(author.GetByTestId("file-interaction")).ToHaveCountAsync(0);
    }

    private static async Task CheckConversationWorkLinksAsync(IPage author, IPage reader, ApiAccessProductionHost host, string thread) {
        await using var db = new CrmHrDbContext(new DbContextOptionsBuilder<CrmHrDbContext>()
            .UseNpgsql(host.OwnedDatabaseProfile.ConnectionString).Options);
        var contact = new Party { PartyType = PartyType.Person, DisplayName = "Meridian Reviewer", LifecycleStatus = PartyLifecycleStatus.Active };
        var hidden = new Party { PartyType = PartyType.Person, DisplayName = "Meridian Sensitive", IsSensitive = true };
        db.AddRange(contact, hidden);
        await db.SaveChangesAsync();
        await author.GotoAsync(thread);
        await Assertions.Expect(author.GetByTestId("private-workspace")).ToHaveAttributeAsync("data-interactive", "true");
        await author.GetByTestId("private-link").ClickAsync();
        await author.GetByTestId("private-link-source").SelectOptionAsync(nameof(ConversationTargetKind.Contact));
        await author.GetByTestId("private-link-query").FillAsync("Meridian");
        await author.GetByTestId("private-link-search").ClickAsync();
        var results = author.GetByTestId("private-link-result");
        await Assertions.Expect(results).ToHaveCountAsync(1);
        await Assertions.Expect(results).ToContainTextAsync(contact.DisplayName);
        await CaptureConversationAsync(author, "contact");
        await Assertions.Expect(author.GetByTestId("private-workspace")).Not.ToContainTextAsync(hidden.DisplayName);
        await results.ClickAsync();
        await Assertions.Expect(author.GetByText("Linked Contact", new() { Exact = true })).ToBeVisibleAsync();
        const string body = "Review the directory contact.";
        await author.GetByTestId("private-compose").FillAsync(body);
        await author.GetByTestId("private-send").ClickAsync();
        var message = author.GetByTestId("private-message").Last;
        await Assertions.Expect(message).ToContainTextAsync(body);
        await message.GetByTestId("private-open-link").ClickAsync();
        var target = $"{host.HttpsUrl}/conversations/contact/{contact.Id:D}";
        await author.WaitForURLAsync(target);
        await Assertions.Expect(author.GetByTestId("private-work-target")).ToHaveTextAsync(contact.DisplayName);

        await reader.GotoAsync(thread);
        await Assertions.Expect(reader.GetByTestId("private-message").Last).ToContainTextAsync(body);
        await Assertions.Expect(reader.GetByTestId("private-message").Last.GetByTestId("private-open-link")).ToHaveCountAsync(0);
        await reader.GotoAsync(target);
        await Assertions.Expect(reader.GetByTestId("private-work-unavailable")).ToBeVisibleAsync();
        await Assertions.Expect(reader.GetByTestId("private-work-target")).ToHaveCountAsync(0);

        contact.IsSensitive = true;
        await db.SaveChangesAsync();
        await author.ReloadAsync();
        await Assertions.Expect(author.GetByTestId("private-work-unavailable")).ToBeVisibleAsync();
        await author.GotoAsync(thread);
        await Assertions.Expect(author.GetByTestId("private-message").Last).ToContainTextAsync(body);
        await Assertions.Expect(author.GetByTestId("private-message").Last.GetByTestId("private-open-link")).ToHaveCountAsync(0);
    }
}
