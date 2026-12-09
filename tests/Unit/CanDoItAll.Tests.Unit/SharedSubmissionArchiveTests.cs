using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.SharedKernel;

namespace CanDoItAll.Tests.Unit;

public sealed class SharedSubmissionArchiveTests {
    [Theory]
    [InlineData(null, true)]
    [InlineData("https://team.example:8443/", true)]
    [InlineData("http://team.example/", false)]
    [InlineData("/team", false)]
    [InlineData("https://team.example/elsewhere", false)]
    [InlineData("https://viewer@team.example/", false)]
    [InlineData("https://team.example/?ticket=sample", false)]
    [InlineData("https://team.example/#section", false)]
    public void Personal_destination_accepts_only_an_optional_https_origin(string? address, bool valid) {
        var options = new SharedTransferOptions { DestinationOrigin = address is null ? null : new Uri(address, UriKind.RelativeOrAbsolute) };
        Assert.Equal(valid, options.HasValidDestination());
    }

    [Theory]
    [InlineData("complete")]
    [InlineData("parent-cycle")]
    [InlineData("dangling-link")]
    [InlineData("unbound-asset")]
    [InlineData("unassigned-person")]
    public void Destination_validates_the_relationships_independently_of_the_archive_hash(string scenario) {
        var person = new ProjectTransferPerson(Guid.NewGuid(), "Sample assignee", null, null);
        var task = new ProjectSubmissionNode("task", ProjectObjectType.WorkItem, ProjectObjectSubtypePolicy.Task, "Review", "", "", "",
            null, "", 0, 0, 0, 0, null, null, null);
        var asset = task with { Key = "file", Type = ProjectObjectType.File, Subtype = "", Parent = task.Key };
        var path = "assets/file/note.txt";
        var manifest = new SharedSubmissionManifest(1, SharedSubmissionKind.Project, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "Example",
            [new(PersonalProjectSubmission.DefinitionPath, 1, ""), new(path, 1, "")], [person]);
        var graph = new ProjectSubmissionDefinition(Guid.NewGuid(), new("Example", "", "", ProjectStatus.Draft, "", null), [], [],
            [task, asset], [new(task.Key, asset.Key, ProjectObjectLinkKind.Uses)], [new(asset.Key, path)],
            [new(task.Key, person.Id, true, "", null, null, null)]);
        if (scenario == "complete") {
            Assert.Equal(new ReviewedProjectGraph(2, 1, 1, 1), ProjectSubmissionGraph.Validate(manifest, graph));
            return;
        }
        var invalid = scenario switch {
            "parent-cycle" => graph with { Nodes = [task with { Parent = asset.Key }, asset] },
            "dangling-link" => graph with { Links = [new(task.Key, "absent", ProjectObjectLinkKind.Uses)] },
            "unbound-asset" => graph with { Attachments = [] },
            "unassigned-person" => graph with { Assignments = [] },
            _ => throw new ArgumentOutOfRangeException(nameof(scenario))
        };
        Assert.Throws<InvalidDataException>(() => ProjectSubmissionGraph.Validate(manifest, invalid));
    }

    [Fact]
    public async Task Identical_content_has_a_stable_envelope_and_script_risk_is_reported_by_name_or_content() {
        var profile = Guid.NewGuid();
        var id = Guid.NewGuid();
        var revision = Guid.NewGuid();
        SharedSubmissionContent[] files = [new("files/job.ps1", "# harmless fixture"u8.ToArray()), new("files/notes.txt", "#!fixture"u8.ToArray())];
        var first = await SharedSubmissionArchive.CreateAsync(SharedSubmissionKind.Project, profile, id, revision, "Proposal", files, default);
        var second = await SharedSubmissionArchive.CreateAsync(SharedSubmissionKind.Project, profile, id, revision, "Proposal", files.Reverse().ToArray(), default);
        Assert.Equal(first, second);
        var reviewed = await SharedSubmissionArchive.InspectAsync(first, default);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(first)), reviewed.Digest);
        Assert.All(reviewed.Files, file => Assert.Equal(SharedFileReview.ExecutableOrScript, file.Review));
    }

    [Theory]
    [InlineData("wrong-digest")]
    [InlineData("unlisted-entry")]
    [InlineData("alias")]
    [InlineData("future-version")]
    [InlineData("workflow-digest-on-project")]
    public async Task Inconsistent_submission_is_rejected_before_staging(string defect) {
        var bytes = "ordinary fixture"u8.ToArray();
        var hash = Convert.ToHexString(SHA256.HashData(bytes));
        var manifest = new SharedSubmissionManifest(defect == "future-version" ? 2 : 1, SharedSubmissionKind.Project, Guid.NewGuid(), Guid.NewGuid(),
            Guid.NewGuid(), "Proposal", [new("notes.txt", bytes.Length, defect == "wrong-digest" ? new string('0', 64) : hash)],
            NativeWorkflowDigest: defect == "workflow-digest-on-project" ? hash : null);
        using var output = new MemoryStream();
        using (var archive = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true)) {
            await AddAsync(archive, SharedSubmissionArchive.ManifestPath, JsonSerializer.SerializeToUtf8Bytes(manifest, JsonSerializerOptions.Web));
            await AddAsync(archive, "notes.txt", bytes);
            if (defect is "unlisted-entry" or "alias") {
                await AddAsync(archive, defect == "alias" ? "NOTES.TXT" : "extra.txt", bytes);
            }
        }
        await Assert.ThrowsAsync<InvalidDataException>(() => SharedSubmissionArchive.InspectAsync(output.ToArray(), default));
    }

    private static async Task AddAsync(ZipArchive archive, string path, byte[] bytes) {
        await using var stream = archive.CreateEntry(path).Open();
        await stream.WriteAsync(bytes);
    }
}
