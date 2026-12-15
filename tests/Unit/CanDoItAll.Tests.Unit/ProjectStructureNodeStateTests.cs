using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.SharedKernel;

namespace CanDoItAll.Tests.Unit.Workbench;

public sealed class ProjectStructureNodeStateTests {
    [Theory]
    [InlineData("notes.txt", "text")]
    [InlineData("review.pdf", "pdf")]
    [InlineData("estimates.xlsx", "excel")]
    [InlineData("plan.md", "markdown")]
    public void Uploaded_file_keeps_the_beta_profile_and_edit_identity_of_its_stored_kind(string name, string subtype) {
        var row = new ProjectObjectRecord {
            ProjectId = Guid.NewGuid(),
            NodeKey = "custom:attachment",
            ObjectType = ProjectObjectType.File,
            Binding = ProjectNodeBindingState.Empty with { MediaOriginalFileName = name }
        };
        var legacy = ProjectWorkbenchNodeMapper.MapStructureNode(row);
        var expected = ProjectStructureNodeStateGuard.Capture(legacy,
            new ProjectWriteAdmission(Guid.NewGuid(), row.ProjectId, Guid.NewGuid()));
        ProjectStructureNodeStateGuard.EnsureCurrent(expected, row);
        Assert.Equal(string.Empty, legacy.ObjectSubtype);
        Assert.Equal(new ProjectObjectVisualProfile("rect", "#14b8a6", "FI", "File", ProjectObjectPaletteKeys.Info), legacy.VisualProfile);
        Assert.Equal(["Uploaded"], legacy.Badges);

        row.ObjectSubtype = subtype;
        Assert.Throws<ProjectStructureEditConflictException>(() => ProjectStructureNodeStateGuard.EnsureCurrent(expected, row));
        var native = ProjectWorkbenchNodeMapper.MapStructureNode(row);
        Assert.Equal(subtype, native.ObjectSubtype);
        Assert.Equal(ProjectNodeKindRegistry.ResolveVisualProfile(ProjectObjectType.File, subtype, row.Status), native.VisualProfile);
        Assert.Equal([ProjectNodeKindRegistry.ResolveSubtypeBadge(ProjectObjectType.File, subtype), "Uploaded"], native.Badges);
    }

    [Fact]
    public void Legacy_marker_projection_and_canonical_row_have_the_same_expectation() {
        var row = new ProjectObjectRecord {
            ProjectId = Guid.NewGuid(), NodeKey = "custom:legacy-marker", ObjectType = ProjectObjectType.Note,
            MetadataJson = """{"markerSet":{"markers":[{"icon":"flag","tone":"red","label":"Review"}]}}"""
        };
        var mapped = ProjectWorkbenchNodeMapper.MapStructureNode(row);
        var displayed = mapped with { Markers = ProjectNodeLegacyMetadata.ReadLegacyMarkers(row.MetadataJson) };
        Assert.NotEmpty(displayed.Markers);
        var expected = ProjectStructureNodeStateGuard.Capture(displayed,
            new ProjectWriteAdmission(Guid.NewGuid(), row.ProjectId, Guid.NewGuid()));
        ProjectStructureNodeStateGuard.EnsureCurrent(expected, row);
        row.Notes = "Changed after read";
        Assert.Throws<ProjectStructureEditConflictException>(() => ProjectStructureNodeStateGuard.EnsureCurrent(expected, row));
    }
}
