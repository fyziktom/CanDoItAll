using System.Buffers.Binary;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text.Json;

namespace CanDoItAll.Installer.Windows;

[SupportedOSPlatform("windows")]
internal static class PostgresArchive {
    private sealed record Metadata(int Version, PostgresIdentity Database, long CiphertextLength, byte[] Digest, byte[] Key, byte[] IV,
        string? TrigramOwner = null);
    private const int MaxFooter = 32 * 1024;

    public static async Task WriteAsync(string path, Guid instance, PostgresIdentity identity, Func<Stream, Task> writeDump,
        Func<Stream, Task> verifyDump, CancellationToken ct, string? trigramOwner = null) {
        string destination = PostgresFiles.CheckedPath(path);
        string pending = destination + "." + Guid.NewGuid().ToString("N") + ".partial";
        try {
            using var aes = Aes.Create();
            await using (var file = new FileStream(pending, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None)) {
                await using (var encrypted = new CryptoStream(file, aes.CreateEncryptor(), CryptoStreamMode.Write, leaveOpen: true)) {
                    await writeDump(encrypted);
                    await encrypted.FlushFinalBlockAsync(ct);
                }
                long length = file.Position;
                file.Position = 0;
                byte[] digest = await SHA256.HashDataAsync(file, ct);
                var key = new Metadata(1, identity, length, digest, aes.Key, aes.IV, trigramOwner);
                byte[] clear = JsonSerializer.SerializeToUtf8Bytes(key);
                byte[] footer;
                try {
                    footer = ProtectedData.Protect(clear, instance.ToByteArray(), DataProtectionScope.CurrentUser);
                } finally {
                    CryptographicOperations.ZeroMemory(clear);
                    CryptographicOperations.ZeroMemory(key.Key);
                }
                await file.WriteAsync(footer, ct);
                byte[] size = new byte[sizeof(int)];
                BinaryPrimitives.WriteInt32LittleEndian(size, footer.Length);
                await file.WriteAsync(size, ct);
                file.Flush(true);
            }
            await ReadAsync(pending, instance, identity, (source, _) => verifyDump(source), ct);
            File.Move(pending, destination);
        } finally {
            File.Delete(pending);
        }
    }

    public static async Task ReadAsync(string path, Guid instance, PostgresIdentity identity, Func<Stream, string?, Task> readDump, CancellationToken ct) {
        await using var file = new FileStream(PostgresFiles.CheckedPath(path), FileMode.Open, FileAccess.Read, FileShare.Read);
        if (file.Length <= sizeof(int)) {
            throw new InvalidDataException("The database checkpoint is truncated.");
        }
        byte[] size = new byte[sizeof(int)];
        file.Seek(-sizeof(int), SeekOrigin.End);
        await file.ReadExactlyAsync(size, ct);
        int footerLength = BinaryPrimitives.ReadInt32LittleEndian(size);
        if (footerLength is <= 0 or > MaxFooter || footerLength + sizeof(int) >= file.Length) {
            throw new InvalidDataException("Invalid database checkpoint footer.");
        }
        long length = file.Length - footerLength - sizeof(int);
        file.Position = length;
        byte[] footer = new byte[footerLength];
        await file.ReadExactlyAsync(footer, ct);
        byte[] clear = ProtectedData.Unprotect(footer, instance.ToByteArray(), DataProtectionScope.CurrentUser);
        Metadata header;
        try {
            header = JsonSerializer.Deserialize<Metadata>(clear) ?? throw new InvalidDataException("Missing database checkpoint metadata.");
        } finally {
            CryptographicOperations.ZeroMemory(clear);
        }
        try {
            if (header.Version != 1 || header.CiphertextLength != length || header.Database != identity) {
                throw new InvalidDataException("The checkpoint belongs to a different database, cluster or installation.");
            }
            file.Position = 0;
            byte[] digest = await SHA256.HashDataAsync(new CiphertextStream(file, length), ct);
            if (!CryptographicOperations.FixedTimeEquals(header.Digest, digest)) {
                throw new InvalidDataException("The encrypted database checkpoint failed its integrity check.");
            }
            file.Position = 0;
            using var aes = Aes.Create();
            using var decrypted = new CryptoStream(new CiphertextStream(file, length), aes.CreateDecryptor(header.Key, header.IV), CryptoStreamMode.Read);
            await readDump(decrypted, header.TrigramOwner);
        } finally {
            CryptographicOperations.ZeroMemory(header.Key);
        }
    }

    private sealed class CiphertextStream(Stream input, long length) : Stream {
        private long remaining = length;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length { get; } = length;
        public override long Position { get => Length - remaining; set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count) {
            int read = input.Read(buffer, offset, (int)Math.Min(count, remaining));
            remaining -= read;
            return read;
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) {
            int read = await input.ReadAsync(buffer[..(int)Math.Min(buffer.Length, remaining)], cancellationToken);
            remaining -= read;
            return read;
        }

        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
