using CanDoItAll.Installer.Setup;
using Xunit;

namespace CanDoItAll.Installer.Tests;

public sealed class ManagerSetupTests : IDisposable {
    private const string PackageId = "CanDoItAll.InstanceManager";
    private const string Desktop = "CanDoItAll.Installer.Desktop.exe";
    private const string Release = "0.6.2-beta.1";
    private const int ProcessId = 123;
    private const string Marker = "[launcher] Unique launch marker";
    private const string Setup = "CanDoItAll-abc-Setup.exe";
    private const string Rename = "[setup:123] [10:01:23] [INFO] Renaming existing directory to 'Manager.backup' to allow rollback...";
    private const string Failure = "[setup:123] [10:01:27] [ERROR] An error has occurred: Failed to remove existing application directory";
    private const string Success = "[setup:123] [10:01:30] [INFO] Installation completed successfully!";
    private readonly string root = Directory.CreateTempSubdirectory().FullName;
    private string Updater => Path.Combine(root, "Update.exe");
    private string Manager => Path.Combine(root, "current", Desktop);
    private string Manifest => Path.Combine(root, "current", "sq.version");
    private string Log => Path.Combine(root, "setup.log");

    [Fact]
    public void MissingEmptyAndSoleDeadMarkerDestinationsAllowFreshInstallation() {
        var missing = Path.Combine(root, "missing");
        Assert.Equal(default, ManagerInstallation.Read(missing));
        Assert.False(Directory.Exists(missing));
        Assert.Equal(default, ManagerInstallation.Read(root));
        File.WriteAllText(Path.Combine(root, ".dead"), "");
        Assert.Equal(default, ManagerInstallation.Read(root));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OneDamagedExecutablePreservesTheInstalledVersionForRepair(bool updater) {
        WriteInstallation();
        Assert.Equal((Release, false), ManagerInstallation.Read(root));
        string path = updater ? Updater : Manager;
        File.WriteAllText(path, "");
        Assert.Equal((Release, true), ManagerInstallation.Read(root));
        File.Delete(path);
        Assert.Equal((Release, true), ManagerInstallation.Read(root));
    }

    [Fact]
    public void AManifestAloneDoesNotAuthorizeReplacement() {
        WriteInstallation();
        File.WriteAllText(Updater, "");
        File.WriteAllText(Manager, "");
        Assert.Throws<InvalidDataException>(() => ManagerInstallation.Read(root));
        File.Delete(Updater);
        File.Delete(Manager);
        Assert.Throws<InvalidDataException>(() => ManagerInstallation.Read(root));
    }

    [Theory]
    [InlineData(".dead")]
    [InlineData(".portable")]
    public void ConflictingMarkersBlockEvenRecognizedManagers(string marker) {
        WriteInstallation();
        File.WriteAllText(Path.Combine(root, marker), "");
        Assert.Throws<InvalidDataException>(() => ManagerInstallation.Read(root));
    }

    [Fact]
    public void UnknownContentsAndUnreadableManifestsBlockReplacement() {
        File.WriteAllText(Updater, "unrelated");
        Assert.Throws<InvalidDataException>(() => ManagerInstallation.Read(root));
        WriteInstallation();
        File.WriteAllText(Manifest, "<package>");
        Assert.Throws<InvalidDataException>(() => ManagerInstallation.Read(root));
    }

    [Theory]
    [InlineData("Other.Package", Desktop, Release)]
    [InlineData(PackageId, "Other.exe", Release)]
    [InlineData(PackageId, Desktop, "invalid")]
    public void ReplacementRequiresExactManagerIdentityAndVersion(string id, string executable, string version) {
        WriteInstallation(id, executable, version);
        Assert.Throws<InvalidDataException>(() => ManagerInstallation.Read(root));
    }

    [Fact]
    public void LinkedManagerCannotBeMistakenForAMissingExecutable() {
        WriteInstallation();
        File.Delete(Manager);
        File.CreateSymbolicLink(Manager, Updater);
        Assert.Throws<InvalidDataException>(() => ManagerInstallation.Read(root));
    }

    [Theory]
    [InlineData(5)]
    [InlineData(32)]
    [InlineData(33)]
    public void AccessOrSharingErrorsDuringRollbackRenameAllowRetry(int code) {
        Assert.Equal(SetupPhase.RenameBlocked, ReadAttempt(Rename, Retry(code), Failure));
    }

    [Fact]
    public void ABlockedRenameRequiresAllThreeSignals() {
        Assert.Equal(SetupPhase.Failed, ReadAttempt(Retry(5), Failure));
        Assert.Equal(SetupPhase.Failed, ReadAttempt(Rename, Failure));
        Assert.Equal(SetupPhase.Failed, ReadAttempt(Rename, Retry(50), Failure));
        Assert.Equal(SetupPhase.Unknown, ReadAttempt(Rename, Retry(5)));
    }

    [Fact]
    public void FailureAfterReplacementBeganCannotTriggerAnotherAttempt() {
        const string preparing = "[setup:123] [10:01:26] [INFO] Preparing and cleaning installation directory...";
        Assert.Equal(SetupPhase.Failed, ReadAttempt(Rename, Retry(5), preparing, Failure));
    }

    [Fact]
    public void UnrelatedProcessesCannotAuthorizeAnotherAttempt() {
        var unrelated = Retry(5).Replace("[setup:123]", "[setup:1234]");
        Assert.Equal(SetupPhase.Failed, ReadAttempt(Rename, unrelated, Failure));
    }

    [Fact]
    public void ReusedProcessIdOnlyCountsAfterTheLaunchMarker() {
        File.WriteAllLines(Log, new[] { "Předchozí pokus", Rename, Retry(5), Failure, Marker });
        Assert.Equal(SetupPhase.Unknown, VelopackAttempt.Read(Log, Marker, ProcessId, Setup));
    }

    [Fact]
    public void RotationDuringRenameStillRequiresTheCurrentLaunchMarker() {
        File.WriteAllLines(Log + ".old", new[] { Marker, Rename });
        File.WriteAllLines(Log, new[] { Retry(5), Failure });
        Assert.Equal(SetupPhase.RenameBlocked, VelopackAttempt.Read(Log, Marker, ProcessId, Setup));
        Assert.Equal(SetupPhase.Unknown, VelopackAttempt.Read(Log, "other launch", ProcessId, Setup));
    }

    [Fact]
    public void NonfatalErrorsDoNotMaskACompletedInstallation() {
        Assert.Equal(SetupPhase.Completed, ReadAttempt("[setup:123] [10:01:29] [ERROR] Hook timed out", Success));
    }

    [Fact]
    public void RelaunchedInstallerMustMatchTheUniqueExecutable() {
        const string location = """[setup:456] [10:01:28] [INFO]     Location: "D:\\Temp\\CanDoItAll-abc-Setup.exe" """;
        string completion = Success.Replace("[setup:123]", "[setup:456]");
        Assert.Equal(SetupPhase.Unknown, ReadAttempt(location.TrimEnd().Replace("abc", "def"), completion));
        Assert.Equal(SetupPhase.Completed, ReadAttempt(location.TrimEnd(), completion));
    }

    private SetupPhase ReadAttempt(params string[] lines) {
        File.WriteAllLines(Log, lines.Prepend(Marker));
        return VelopackAttempt.Read(Log, Marker, ProcessId, Setup);
    }

    private void WriteInstallation(string id = PackageId, string executable = Desktop, string version = Release) {
        Directory.CreateDirectory(Path.Combine(root, "current"));
        File.WriteAllText(Updater, "updater");
        File.WriteAllText(Manager, "manager");
        File.WriteAllText(Manifest, $"""
            <package xmlns="http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd">
              <metadata><id>{id}</id><mainExe>{executable}</mainExe><version>{version}</version></metadata>
            </package>
            """);
    }

    private static string Retry(int code) =>
        $$"""[setup:123] [10:01:23] [WARN] Retrying operation in 1000ms... (error was: Some(Os { code: {{code}}, kind: PermissionDenied, message: "Access is denied." }))""";

    public void Dispose() => Directory.Delete(root, recursive: true);
}
