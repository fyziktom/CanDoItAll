using CanDoItAll.SharedKernel;

namespace CanDoItAll.Web.Collaboration;

internal sealed class PersonalTransferNavigation : IShellNavigationContributor {
    public IEnumerable<ShellNavigationContribution> GetShellNavigationContributions() {
        yield return new(nameof(PersonalTransferNavigation), SharedWorkspaceNavigation.ProjectsPath,
            new("Prepare transfer", SharedWorkspaceNavigation.LegacyPath, "drive_file_move",
                "Prepare a project or workflow for a shared workspace.", PinnedByDefault: false));
    }
}
