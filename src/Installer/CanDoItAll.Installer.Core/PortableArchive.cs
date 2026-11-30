using System.IO.Compression;
using System.Security.Cryptography;

namespace CanDoItAll.Installer.Core;

public sealed record TransferHeader(Guid Operation, Guid Instance, string Fingerprint);

public static class PortableArchive {
    private const string Payload = "candoitall-transfer-v1.bin";
    private const string Signature = "hmac-sha256.bin";
    private const int HeaderSize = 64;
    private const int Iterations = 600_000;
    private const long MaxBytes = 512L * 1024 * 1024 * 1024;
    private const int MaxEntries = 100_000;

    public static void ValidatePassphrase(string? value) {
        if (value is not { Length: >= 12 and <= 256 } || string.IsNullOrWhiteSpace(value)) {
            throw new InvalidDataException("Choose a transfer passphrase of 12 to 256 characters.");
        }
    }

    public static TransferHeader Inspect(string path, string passphrase) {
        using var file = File.OpenRead(InstallationFiles.Physical(path));
        using var outer = new ZipArchive(file, ZipArchiveMode.Read);
        return Authenticate(outer, passphrase);
    }

    public static void Write(string target, string directory, Guid operation, Guid instance, string passphrase) {
        ValidatePassphrase(passphrase);
        var header = new byte[HeaderSize];
        RandomNumberGenerator.Fill(header.AsSpan(0, 32));
        operation.TryWriteBytes(header.AsSpan(32, 16));
        instance.TryWriteBytes(header.AsSpan(48, 16));
        var keys = Derive(passphrase, header);
        var partial = InstallationFiles.Below(Path.GetDirectoryName(InstallationFiles.Physical(target))!,
            ".candoitall-transfer-" + Guid.NewGuid().ToString("N") + ".partial");
        var created = false;
        try {
            using (var file = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None)) {
                created = true;
                using (var outer = new ZipArchive(file, ZipArchiveMode.Create, leaveOpen: true)) {
                    using var mac = new HMACSHA256(keys[32..]);
                    using var aes = Aes.Create();
                    using (var raw = outer.CreateEntry(Payload, CompressionLevel.NoCompression).Open())
                    using (var signed = new CryptoStream(raw, mac, CryptoStreamMode.Write)) {
                        signed.Write(header);
                        using var cipher = aes.CreateEncryptor(keys[..32], header[16..32]);
                        using var encrypted = new CryptoStream(signed, cipher, CryptoStreamMode.Write, leaveOpen: true);
                        using var archive = new ZipArchive(encrypted, ZipArchiveMode.Create);
                        AddTree(archive, directory);
                    }
                    using var signature = outer.CreateEntry(Signature, CompressionLevel.NoCompression).Open();
                    signature.Write(mac.Hash!);
                }
                file.Flush(true);
            }
            Inspect(partial, passphrase);
            File.Move(partial, target);
            created = false;
        } finally {
            CryptographicOperations.ZeroMemory(keys);
            if (created) {
                File.Delete(partial);
            }
        }
    }

    public static TransferHeader Extract(string path, string passphrase, string expectedFingerprint, string directory) {
        using var file = File.OpenRead(InstallationFiles.Physical(path));
        using var outer = new ZipArchive(file, ZipArchiveMode.Read);
        var verified = Authenticate(outer, passphrase);
        if (verified.Fingerprint != expectedFingerprint) {
            throw new InvalidDataException("The selected transfer ZIP has changed since review.");
        }
        using var raw = outer.GetEntry(Payload)!.Open();
        var header = new byte[HeaderSize];
        raw.ReadExactly(header);
        var keys = Derive(passphrase, header);
        try {
            using var aes = Aes.Create();
            using var cipher = aes.CreateDecryptor(keys[..32], header[16..32]);
            using var decrypted = new CryptoStream(raw, cipher, CryptoStreamMode.Read);
            using var inner = new FileStream(InstallationFiles.Below(directory, ".payload"), FileMode.CreateNew,
                FileAccess.ReadWrite, FileShare.None, 65536, FileOptions.DeleteOnClose);
            decrypted.CopyTo(inner);
            inner.Position = 0;
            using var archive = new ZipArchive(inner, ZipArchiveMode.Read);
            ExtractTree(archive, directory);
            return verified;
        } finally {
            CryptographicOperations.ZeroMemory(keys);
        }
    }

    private static TransferHeader Authenticate(ZipArchive outer, string passphrase) {
        ValidatePassphrase(passphrase);
        if (outer.Entries.Count != 2 || outer.GetEntry(Payload) is not { } payload || outer.GetEntry(Signature) is not { Length: 32 } tag ||
            payload.Length <= HeaderSize || payload.Length > MaxBytes || payload.CompressedLength != payload.Length || tag.CompressedLength != 32) {
            throw new InvalidDataException("Choose a supported CanDoItAll transfer ZIP.");
        }
        var header = new byte[HeaderSize];
        using var input = payload.Open();
        input.ReadExactly(header);
        var keys = Derive(passphrase, header);
        try {
            using var mac = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA256, keys.AsSpan(32));
            mac.AppendData(header);
            var buffer = new byte[81920];
            int count;
            long size = HeaderSize;
            while ((count = input.Read(buffer)) != 0) {
                size += count;
                if (size > payload.Length) {
                    throw new InvalidDataException("The transfer payload exceeds its declared length.");
                }
                mac.AppendData(buffer, 0, count);
            }
            using var signature = tag.Open();
            Span<byte> expected = stackalloc byte[32];
            signature.ReadExactly(expected);
            if (size != payload.Length || !CryptographicOperations.FixedTimeEquals(expected, mac.GetHashAndReset())) {
                throw new InvalidDataException("The transfer passphrase is incorrect or the archive is damaged.");
            }
            return new(new Guid(header.AsSpan(32, 16)), new Guid(header.AsSpan(48, 16)), Convert.ToHexString(expected));
        } finally {
            CryptographicOperations.ZeroMemory(keys);
        }
    }

    private static byte[] Derive(string passphrase, byte[] header) =>
        Rfc2898DeriveBytes.Pbkdf2(passphrase, header.AsSpan(0, 16), Iterations, HashAlgorithmName.SHA256, 64);

    private static void AddTree(ZipArchive archive, string directory) {
        long total = 0;
        var entries = 0;
        Add(directory);
        void Add(string root) {
            foreach (var item in new DirectoryInfo(root).EnumerateFileSystemInfos()) {
                var name = Path.GetRelativePath(directory, item.FullName).Replace(Path.DirectorySeparatorChar, '/');
                var path = InstallationFiles.Below(directory, name);
                if (++entries > MaxEntries) {
                    throw new InvalidDataException("The transfer exceeds the supported file count.");
                }
                if (item is DirectoryInfo) {
                    archive.CreateEntry(name + "/", CompressionLevel.NoCompression);
                    Add(path);
                } else {
                    using var input = File.OpenRead(path);
                    total = checked(total + input.Length);
                    if (total > MaxBytes) {
                        throw new InvalidDataException("The transfer exceeds the supported size.");
                    }
                    using var output = archive.CreateEntry(name, CompressionLevel.Fastest).Open();
                    input.CopyTo(output);
                }
            }
        }
    }

    private static void ExtractTree(ZipArchive archive, string directory) {
        if (archive.Entries.Count is 0 or > MaxEntries) {
            throw new InvalidDataException("Invalid transfer file count.");
        }
        long total = 0;
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var buffer = new byte[81920];
        foreach (var entry in archive.Entries) {
            var isDirectory = entry.FullName.EndsWith('/');
            var name = isDirectory ? entry.FullName[..^1] : entry.FullName;
            var path = InstallationFiles.Below(directory, name);
            total = checked(total + entry.Length);
            if (total > MaxBytes || !names.Add(name) || isDirectory && entry.Length != 0) {
                throw new InvalidDataException("The transfer contains duplicate entries or unsupported lengths.");
            }
            if (isDirectory) {
                Directory.CreateDirectory(path);
                continue;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            using var input = entry.Open();
            int count;
            while ((count = input.Read(buffer)) != 0) {
                if (output.Length + count > entry.Length) {
                    throw new InvalidDataException("A transfer entry exceeds its declared size.");
                }
                output.Write(buffer, 0, count);
            }
            if (output.Length != entry.Length) {
                throw new InvalidDataException("The transfer contains a truncated entry.");
            }
        }
    }
}
