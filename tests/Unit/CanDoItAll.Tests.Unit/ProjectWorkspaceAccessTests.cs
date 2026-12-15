using CanDoItAll.Modules.Projects;

namespace CanDoItAll.Tests.Unit;

public sealed class ProjectWorkspaceAccessTests {
    [Theory]
    [InlineData(ProjectMemberRole.Reader, false)]
    [InlineData(ProjectMemberRole.Editor, true)]
    [InlineData(ProjectMemberRole.Manager, true)]
    public void Existing_file_grants_authorize_content_changes_only_with_structure_write_and_never_imply_model_access(
        ProjectMemberRole role, bool canWrite) {
        var account = ProjectWorkspaceAccess.AccountCeiling(true, true);
        foreach (var original in new ProjectWorkspaceFeatures?[] { null, ProjectWorkspaceAccess.ChangeFileContent,
                     ProjectWorkspaceAccess.All & ~ProjectWorkspaceFeatures.SendFilesToModel }) {
            var effective = ProjectWorkspaceAccess.Effective(role, original, account);
            Assert.Equal(canWrite, effective.HasFlag(ProjectWorkspaceAccess.ChangeFileContent));
            Assert.False(effective.HasFlag(ProjectWorkspaceAccess.ModelFileAccess));
        }
        var explicitGrant = ProjectWorkspaceAccess.Effective(role, ProjectWorkspaceAccess.All, account);
        Assert.True(explicitGrant.HasFlag(ProjectWorkspaceAccess.ModelFileAccess));
        var readOnly = ProjectWorkspaceAccess.Effective(role, ProjectWorkspaceAccess.All, ProjectWorkspaceAccess.AccountCeiling(false, false));
        Assert.False(readOnly.HasFlag(ProjectWorkspaceAccess.ChangeFileContent));
        Assert.True(readOnly.HasFlag(ProjectWorkspaceAccess.ModelFileAccess));
    }

    [Fact]
    public void Losing_files_removes_model_and_write_access_even_if_their_individual_flags_remain() {
        var withoutFiles = ProjectWorkspaceAccess.All & ~ProjectWorkspaceFeatures.Files;
        foreach (var (grant, account) in new[] { (withoutFiles, ProjectWorkspaceAccess.All), (ProjectWorkspaceAccess.All, withoutFiles) }) {
            var effective = ProjectWorkspaceAccess.Effective(ProjectMemberRole.Manager, grant, account);
            Assert.False(effective.HasFlag(ProjectWorkspaceFeatures.SendFilesToModel));
            Assert.False(effective.HasFlag(ProjectWorkspaceAccess.ChangeFileContent));
        }
    }
}
