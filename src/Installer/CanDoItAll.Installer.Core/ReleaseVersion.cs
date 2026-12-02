using NuGet.Versioning;

namespace CanDoItAll.Installer.Core;

public static class ReleaseVersion {
    public static void ValidateTransition(InstallerAction action, string installed, string installedHash, ReleaseManifest candidate, string hash) {
        if (action is not (InstallerAction.Update or InstallerAction.Repair)) {
            return;
        }
        if (candidate.Release == installed) {
            if (hash != installedHash) {
                throw new InvalidDataException("A different distribution already uses the installed version. Use the original installer.");
            }
            return;
        }
        if (action == InstallerAction.Repair) {
            throw new InvalidOperationException($"Reinstall requires version {installed}. Choose Update to install a newer version.");
        }
        if (candidate.Version < 2 || !SemanticVersion.TryParse(candidate.Release, out var next)) {
            throw new InvalidDataException("Updating requires a versioned distribution.");
        }
        // Pre-versioning installations recorded their source commit as the release identifier.
        if (installed.Length == 40 && installed.All(char.IsAsciiHexDigit)) {
            return;
        }
        if (!SemanticVersion.TryParse(installed, out var current) || VersionComparer.VersionRelease.Compare(next, current) <= 0) {
            throw new InvalidOperationException($"Version {candidate.Release} must be newer than the installed version {installed}.");
        }
    }
}
