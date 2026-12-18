using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.SharedKernel;

namespace CanDoItAll.Tests.Unit;

public sealed class SharedSubmissionArchiveTests {
    [Fact]
    public void A_native_structure_link_is_portable_only_within_its_own_project_and_kind() {
        var node = new ProjectObjectRecord { ProjectId = Guid.NewGuid(), ObjectType = ProjectObjectType.WorkItem };
        var link = new ProjectNodeBindingRecord { Route = $"/projects/{node.ProjectId:D}/structure", ExternalArtifactKind = nameof(ProjectObjectType.WorkItem) };
        Assert.True(PersonalProjectSubmission.IsLocalBinding(node, link));
        link.ExternalArtifactId = Guid.NewGuid();
        Assert.False(PersonalProjectSubmission.IsLocalBinding(node, link));
        link.ExternalArtifactId = null;
        link.ExternalArtifactKind = nameof(ProjectObjectType.File);
        Assert.False(PersonalProjectSubmission.IsLocalBinding(node, link));
        link.ExternalArtifactKind = nameof(ProjectObjectType.WorkItem);
        link.Route = $"/projects/{Guid.NewGuid():D}/structure";
        Assert.False(PersonalProjectSubmission.IsLocalBinding(node, link));
    }

    [Fact]
    public void Creating_a_project_does_not_grant_structure_or_schedule_rights() {
        var task = new ProjectSubmissionNode("a", ProjectObjectType.WorkItem, ProjectObjectSubtypePolicy.Task, "Prepare", "", "", "",
            null, "", 0, 0, 0, 0, null, null, null);
        var graph = new ProjectSubmissionDefinition(Guid.NewGuid(), new("Example", "", "", ProjectStatus.Draft, "", null), [], [],
            [task, task with { Key = "b", Title = "Inspect" }], []);
        var restricted = ProjectWorkspaceFeatures.EditStructure | ProjectWorkspaceFeatures.Gantt;
        Assert.Contains("Edit structure", ReviewedProjectDrafts.MissingPermission(graph, ProjectWorkspaceAccess.Read));
        Assert.Null(ReviewedProjectDrafts.MissingPermission(graph, restricted));
        Assert.Contains("Edit schedule", ReviewedProjectDrafts.MissingPermission(graph with { Nodes = [task with { Duration = 3600 }] }, restricted));
        var dependency = new ProjectSubmissionLink("b", "a", ProjectObjectLinkKind.DependsOn);
        var scheduled = graph with { Links = [dependency] };
        Assert.Contains("Edit schedule", ReviewedProjectDrafts.MissingPermission(scheduled, restricted));
        Assert.Null(ReviewedProjectDrafts.MissingPermission(scheduled, restricted | ProjectWorkspaceFeatures.EditSchedule));
        Assert.Null(ProjectSubmissionGraph.GetDraftBlock(scheduled));
        Assert.Contains("Duplicate", ProjectSubmissionGraph.GetDraftBlock(graph with { Links = [dependency, dependency] }));
        Assert.Contains("cycle", ProjectSubmissionGraph.GetDraftBlock(graph with { Links = [dependency, new("a", "b", dependency.Kind)] }));
    }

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
    [InlineData("duplicate-assignment")]
    [InlineData("invalid-allocation")]
    [InlineData("invalid-dates")]
    [InlineData("non-file")]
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
            var review = ProjectSubmissionGraph.Validate(manifest, graph);
            Assert.Equal((2, 1, 1, 1), (review.Nodes, review.Links, review.Attachments, review.Assignments));
            Assert.Null(review.DraftBlock);
            Assert.Contains("Files", ReviewedProjectDrafts.MissingPermission(graph, ProjectWorkspaceFeatures.EditStructure));
            Assert.Null(ReviewedProjectDrafts.MissingPermission(graph, ProjectWorkspaceAccess.All));
            var proposed = new ProjectPersonChoice(person.Id, Guid.NewGuid());
            var destination = person with { Id = proposed.Target };
            var approval = new SharedTransferApproval(Guid.NewGuid(), "", "", false, "", TransferScanVerdict.Clean);
            var plan = new ReviewedProjectDraftPlan(null, null, 0, 0, 0, 0, 0, null, null, null, 0);
            var transfer = new ApprovedProject(null!, approval, manifest, graph, [], plan, [new(person, destination, false)]);
            Assert.Throws<TransferTicketException>(() => ReviewedProjectDrafts.RequirePlan(transfer, null, false, [proposed]));
            Assert.Throws<TransferTicketException>(() => ReviewedProjectDrafts.RequirePlan(transfer, null, true, []));
            Assert.Throws<TransferTicketException>(() => ReviewedProjectDrafts.RequirePlan(transfer, null, true, [new(person.Id, person.Id)]));
            ReviewedProjectDrafts.RequirePlan(transfer, null, true, [proposed]);
            return;
        }
        var invalid = scenario switch {
            "parent-cycle" => graph with { Nodes = [task with { Parent = asset.Key }, asset] },
            "dangling-link" => graph with { Links = [new(task.Key, "absent", ProjectObjectLinkKind.Uses)] },
            "unbound-asset" => graph with { Attachments = [] },
            "duplicate-assignment" => graph with { Assignments = [graph.Assignments![0], graph.Assignments[0]] },
            "invalid-allocation" => graph with { Assignments = [graph.Assignments![0] with { Allocation = 120 }] },
            "invalid-dates" => graph with { Assignments = [graph.Assignments![0] with { Starts = DateTimeOffset.UnixEpoch.AddMinutes(5) }] },
            "non-file" => graph with { Attachments = [new(task.Key, path)] },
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
