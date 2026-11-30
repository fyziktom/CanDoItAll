using System.IO.Compression;
using System.Security.Cryptography;
using CanDoItAll.Installer.Core;
using Xunit;

namespace CanDoItAll.Installer.Tests;

public sealed class PortableArchiveTests : IDisposable {
    private readonly string root = Directory.CreateTempSubdirectory().FullName;
    private readonly string phrase = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));

    [Fact]
    public void EncryptedArchiveTransfersBinaryFilesUnicodeAndEmptyFolders() {
        var source = Directory.CreateDirectory(Path.Combine(root, "source")).FullName;
        Directory.CreateDirectory(Path.Combine(source, "empty"));
        var cases = RandomNumberGenerator.GetBytes(384_123);
        File.WriteAllBytes(Path.Combine(source, "příloha.bin"), cases);
        var archive = Path.Combine(root, "portable.zip");
        var operation = Guid.NewGuid();
        var instance = Guid.NewGuid();
        var otherFile = archive + "." + operation.ToString("N") + ".partial";
        File.WriteAllText(otherFile, "unrelated");
        PortableArchive.Write(archive, source, operation, instance, phrase);
        Assert.Equal("unrelated", File.ReadAllText(otherFile));
        Assert.Throws<IOException>(() => PortableArchive.Write(archive, source, operation, instance, phrase));
        Assert.Empty(Directory.EnumerateFiles(root, ".candoitall-transfer-*.partial"));
        var confirmed = PortableArchive.Inspect(archive, phrase);
        Assert.Equal(instance, confirmed.Instance);
        Assert.Equal(operation, confirmed.Operation);
        using (var envelope = ZipFile.OpenRead(archive)) {
            Assert.Equal(2, envelope.Entries.Count);
            Assert.DoesNotContain(envelope.Entries, entry => entry.FullName.Contains("příloha", StringComparison.Ordinal));
        }
        var target = Directory.CreateDirectory(Path.Combine(root, "other machine")).FullName;
        PortableArchive.Extract(archive, phrase, confirmed.Fingerprint, target);
        Assert.Equal(cases, File.ReadAllBytes(Path.Combine(target, "příloha.bin")));
        Assert.True(Directory.Exists(Path.Combine(target, "empty")));
        Assert.False(File.Exists(Path.Combine(target, ".payload")));
    }

    [Fact]
    public void WrongPassphraseChangedFingerprintAndTamperingFailBeforeExtraction() {
        var source = Directory.CreateDirectory(Path.Combine(root, "source")).FullName;
        File.WriteAllText(Path.Combine(source, "private"), "workspace content");
        var target = Directory.CreateDirectory(Path.Combine(root, "target")).FullName;
        var archive = Path.Combine(root, "portable.zip");
        PortableArchive.Write(archive, source, Guid.NewGuid(), Guid.NewGuid(), phrase);
        var fingerprint = PortableArchive.Inspect(archive, phrase).Fingerprint;
        Assert.Throws<InvalidDataException>(() => PortableArchive.Extract(archive, phrase + "x", fingerprint, target));
        Assert.Throws<InvalidDataException>(() => PortableArchive.Extract(archive, phrase, new string('0', 64), target));
        using (var envelope = ZipFile.Open(archive, ZipArchiveMode.Update)) {
            using var tag = envelope.Entries.Single(entry => entry.Length == 32).Open();
            tag.Write(new byte[32]);
        }
        Assert.Throws<InvalidDataException>(() => PortableArchive.Extract(archive, phrase, fingerprint, target));
        Assert.Empty(Directory.EnumerateFileSystemEntries(target));
    }

    public void Dispose() => Directory.Delete(root, recursive: true);
}
