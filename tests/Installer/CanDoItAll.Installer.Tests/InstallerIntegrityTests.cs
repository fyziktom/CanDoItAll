using System.Text.Json;
using CanDoItAll.Installer.Core;
using Xunit;

namespace CanDoItAll.Installer.Tests;

public sealed class InstallerIntegrityTests : IDisposable {
    private readonly string root = Directory.CreateTempSubdirectory().FullName;

    [Fact]
    public void WindowsManifestNamesRefuseAmbiguousPaths() {
        foreach (var entry in new[] { "../x", "one/../../x", "/x", "x\\y", "file:stream", "AUX.log", "NUL", "COM1",
                "foo.", "foo ", "x//y", "C:/Windows", "name?.txt" }) {
            Assert.Throws<InvalidDataException>(() => InstallationFiles.Below(root, entry));
        }
        Assert.Equal(Path.Combine(root, "café", "config.json"), InstallationFiles.Below(root, "café/config.json"));
    }

    [Fact]
    public void PayloadAuthenticatesEveryFileAndRefusesChangedStaging() {
        string source = Path.Combine(root, "source");
        string target = Path.Combine(root, "target");
        Directory.CreateDirectory(Path.Combine(source, "empty"));
        File.WriteAllText(Path.Combine(source, "app.dll"), "working release");
        var expected = InstallationFiles.Inventory(source);
        InstallationFiles.CopyVerified(source, target, expected);
        InstallationFiles.VerifyInventory(InstallationFiles.Inventory(target), expected.Files);
        Assert.True(Directory.Exists(Path.Combine(target, "empty")));
        File.WriteAllText(Path.Combine(target, "app.dll"), "changed release");
        Assert.Throws<InvalidDataException>(() => InstallationFiles.CopyVerified(source, target, expected));
        Assert.Throws<InvalidDataException>(() => InstallationFiles.VerifyInventory(InstallationFiles.Inventory(target), expected.Files));
    }

    [Fact]
    public void PackageRejectsCaseCollisionsAndUnlistedLibraries() {
        var file = new StoredFile("core.dll", 3, new string('A', 64));
        Assert.Throws<InvalidDataException>(() => InstallationFiles.VerifyInventory(new([], [file]),
            [file, file with { Path = "CORE.DLL" }]));
        Assert.Throws<InvalidDataException>(() => InstallationFiles.VerifyInventory(new([], [file, file with { Path = "other.dll" }]), [file]));
    }

    [Fact]
    public void ProtocolRejectsDuplicatePropertiesUnknownActionsAndHiddenSettings() {
        foreach (var input in new[] { """{"action":"install","action":"restore"}""", """{"action":"unrecognized"}""",
                """{"action":4}""", """{"action":"inspect","shellCommand":"test"}""" }) {
            Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<InstallerRequest>(input, InstallerJson.Options));
        }
        var value = new InstallerRequest { Action = InstallerAction.Install, ProviderApiKey = "sensitive-example" };
        Assert.DoesNotContain(value.ProviderApiKey, value.ToString());
    }

    [Fact]
    public void DurableMetadataReplacementPublishesACompleteNewRevision() {
        string path = Path.Combine(root, "selection.json");
        InstallationFiles.Write(path, new InstallerReply(InstallerOutcome.Pending, "saved", Phase: "Closed"));
        using var previous = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        InstallationFiles.Write(path, new InstallerReply(InstallerOutcome.Ready, "verified", Phase: "Finished"));
        Assert.Equal("Finished", InstallationFiles.Read<InstallerReply>(path).Phase);
        Assert.Equal("Closed", JsonSerializer.Deserialize<InstallerReply>(previous, InstallerJson.Options)!.Phase);
        Assert.Single(Directory.EnumerateFiles(root));
    }

    public void Dispose() => Directory.Delete(root, recursive: true);
}
