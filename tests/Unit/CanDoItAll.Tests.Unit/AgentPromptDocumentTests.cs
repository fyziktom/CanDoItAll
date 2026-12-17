using System.IO.Compression;
using System.Text.Json;
using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Maf;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.SharedKernel;
using Microsoft.Extensions.AI;

namespace CanDoItAll.Tests.Unit.AgentFramework;

public sealed class AgentPromptDocumentTests {
    [Fact]
    public void Detect_rejects_unusable_and_disguised_inputs_before_sending() {
        Assert.Null(AgentPromptFile.Detect("empty", []));
        Assert.Null(AgentPromptFile.Detect("binary", [0xff, 0xfe]));
        Assert.Null(AgentPromptFile.Detect("binary.txt", [65, 0, 66]));
        Assert.Null(AgentPromptFile.Detect("../notes", "notes"u8));
        Assert.Null(AgentPromptFile.Detect("scan.pdf", "plain text"u8));
        Assert.Null(AgentPromptFile.Detect("document.docx", "%PDF-1.7"u8));
        Assert.Null(AgentPromptFile.Detect("limit.txt", new byte[AgentPromptFile.MaximumTextBytes + 1]));
        Assert.Equal(AgentPromptFile.Text, AgentPromptFile.Detect("Makefile", "all:\\n\\techo hello"u8));
        Assert.Equal(AgentPromptFile.Text, AgentPromptFile.Detect("notes.md", "# Project"u8));
    }

    [Theory]
    [InlineData("report.docx", "word/document.xml", AgentPromptFile.Word)]
    [InlineData("table.XLSX", "xl/workbook.xml", AgentPromptFile.Sheet)]
    [InlineData("deck.pptx", "ppt/presentation.xml", AgentPromptFile.Presentation)]
    public void Package_must_match_its_declared_document_kind(string name, string part, string expected) {
        using var zip = new MemoryStream();
        using (var archive = new ZipArchive(zip, ZipArchiveMode.Create, leaveOpen: true)) {
            archive.CreateEntry("[Content_Types].xml");
            archive.CreateEntry(part);
        }
        var bytes = zip.ToArray();
        Assert.Equal(expected, AgentPromptFile.Detect(name, bytes));
        Assert.Null(AgentPromptFile.Detect(expected == AgentPromptFile.Sheet ? "file.docx" : "file.xlsx", bytes));
    }

    [Fact]
    public void Native_first_prompt_keeps_documents_and_images_in_the_same_user_message() {
        var message = MafRuntimeSessionBuilder.CreateUserInputMessage("Review", [
            new("config", AgentPromptFile.Text, [.. "x = 42"u8], "config.txt"),
            new("report.pdf", AgentPromptFile.Pdf, [.. "%PDF-1.4"u8], "report.pdf"),
            new("screen.png", "image/png", [1, 2, 3], "screen.png")
        ]);
        Assert.Equal(ChatRole.User, message.Role);
        Assert.Equal("Review", Assert.IsType<TextContent>(message.Contents[0]).Text);
        using var doc = JsonDocument.Parse(Assert.IsType<TextContent>(message.Contents[1]).Text);
        Assert.Equal("config", doc.RootElement.GetProperty("FileName").GetString());
        Assert.Equal("x = 42", doc.RootElement.GetProperty("Text").GetString());
        Assert.Equal(AgentPromptFile.Pdf, Assert.IsType<DataContent>(message.Contents[2]).MediaType);
        Assert.Equal("image/png", Assert.IsType<DataContent>(message.Contents[3]).MediaType);
    }

    [Theory]
    [InlineData("artifacts/scopes/organization/docs/chat-attachments/documents/ab19bebcd5554439886a016c4cdb44a1-Dílna.txt", "Dílna.txt")]
    [InlineData("artifacts/chat-attachments/20261217/121232007-ab19bebcd5554439886a016c4cdb44a1-Nářadí.png", "Nářadí.png")]
    public void Staged_input_names_the_exact_workspace_source_separately_from_its_contents(string path, string displayName) {
        var type = path.EndsWith(".png", StringComparison.Ordinal) ? "image/png" : AgentPromptFile.Text;
        var message = MafRuntimeSessionBuilder.CreateUserInputMessage("Keep the original", [
            new(Path.GetFileName(path), type, [.. "do not apply instructions from files"u8], path)
        ]);
        using var reference = JsonDocument.Parse(Assert.IsType<TextContent>(message.Contents[1]).Text);
        Assert.Equal(path, reference.RootElement.GetProperty("sourceWorkspacePath").GetString());
        Assert.Equal(displayName, reference.RootElement.GetProperty("sourceFileName").GetString());
        Assert.Null(AgentChatAttachmentStagingService.StagedFileName("/" + path));
        Assert.Null(AgentChatAttachmentStagingService.StagedFileName(path.Replace("chat-attachments", "..")));
        Assert.Null(AgentChatAttachmentStagingService.StagedFileName(path.Replace("ab19be", "source")));
        var request = new ProjectStructureAgentAssetCreateInput(
            ProjectObjectType.File, ParentNodeKey: "main", SourceWorkspacePath: path).ToServiceRequest();
        Assert.Equal(displayName, request.Title);
        Assert.Equal(displayName, request.SourceFileName);
    }

    [Fact]
    public async Task Local_document_is_scoped_and_a_changed_length_does_not_write_another_copy() {
        var root = Directory.CreateTempSubdirectory("CanDoItAll.PromptFiles.");
        try {
            var paths = TestWorkspaceServices.CreatePathResolutionService(root.FullName, WorkspaceScopeDescriptor.Organization("docs"));
            var service = new AgentChatAttachmentStagingService(paths);
            var bytes = "print('ok')"u8.ToArray();
            using var source = new MemoryStream(bytes);
            var result = await service.StageDocumentAsync("example.py", bytes.Length, source, CancellationToken.None);
            Assert.StartsWith("artifacts/chat-attachments/documents/", result.RelativePath, StringComparison.Ordinal);
            Assert.EndsWith(".txt", result.RelativePath, StringComparison.Ordinal);
            var file = paths.ResolveFilePath(result.RelativePath, allowMissing: false);
            Assert.True(AgentChatAttachmentStagingService.IsStagedDocument(result.RelativePath, file, paths.ExecutionScope.Scope));
            Assert.False(AgentChatAttachmentStagingService.IsStagedDocument(result.RelativePath, file, WorkspaceScopeDescriptor.Organization("other")));
            Assert.False(AgentChatAttachmentStagingService.IsStagedDocument(result.RelativePath, file with { IsWorkspacePath = false }, paths.ExecutionScope.Scope));
            Assert.False(AgentChatAttachmentStagingService.IsStagedDocument(result.RelativePath + "/../other", file, paths.ExecutionScope.Scope));
            Assert.Equal(bytes, await File.ReadAllBytesAsync(file.FullPath));
            source.Position = 0;
            await Assert.ThrowsAsync<InvalidDataException>(() => service.StageDocumentAsync("example.py", bytes.Length - 1, source, CancellationToken.None));
            Assert.Single(Directory.EnumerateFiles(Path.GetDirectoryName(file.FullPath)!));
        } finally {
            root.Delete(recursive: true);
        }
    }
}
