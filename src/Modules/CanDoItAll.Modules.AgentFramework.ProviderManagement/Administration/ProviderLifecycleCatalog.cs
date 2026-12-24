using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using CanDoItAll.AgentFramework.Models;
using Microsoft.Extensions.Configuration;

namespace CanDoItAll.Modules.AgentFramework.ProviderManagement;

internal sealed class ProviderLifecycleCatalog(IConfiguration configuration, TimeProvider? clock = null) : IProviderLifecycleCatalog {
    private sealed record SignedPackage(byte[] Payload, byte[] Signature);
    private const int MaxLength = 1024 * 1024;
    private static readonly JsonSerializerOptions Format = new() {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true
    };

    private readonly Lock gate = new();
    private ProviderLifecyclePackage current = ProviderLifecyclePackage.Bundled;
    private byte[]? accepted;

    public ProviderLifecycleSnapshot Capture() {
        var today = DateOnly.FromDateTime((clock ?? TimeProvider.System).GetUtcNow().UtcDateTime);
        var folder = configuration["ProviderLifecycle:Directory"];
        var publicKey = configuration["ProviderLifecycle:PublicKey"];
        if (string.IsNullOrWhiteSpace(folder) && string.IsNullOrWhiteSpace(publicKey)) {
            return ProviderLifecyclePackage.Bundled.Capture(today);
        }
        if (string.IsNullOrWhiteSpace(folder) || string.IsNullOrWhiteSpace(publicKey) || !Path.IsPathFullyQualified(folder)) {
            return ProviderLifecyclePackage.Bundled.Capture(today, "Configure both the local lifecycle directory and the trusted public key.");
        }
        lock (gate) {
            try {
                using var key = ECDsa.Create();
                var encoded = Convert.FromBase64String(publicKey);
                key.ImportSubjectPublicKeyInfo(encoded, out var read);
                if (read != encoded.Length || key.KeySize != 256) {
                    throw new InvalidDataException();
                }
                using var lease = new FileStream(Path.Combine(folder, "catalog.lock"), FileMode.OpenOrCreate,
                    FileAccess.ReadWrite, FileShare.None);
                var last = Path.Combine(folder, "accepted.json");
                if (File.Exists(last)) {
                    Load(last, key, today, null);
                }
                var incoming = Path.Combine(folder, "candidate.json");
                if (File.Exists(incoming)) {
                    Load(incoming, key, today, last);
                }
                return current.Capture(today);
            } catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or
                       JsonException or CryptographicException or FormatException or ArgumentException) {
                return current.Capture(today, "Lifecycle package rejected or unavailable. Check its signature, dates, revision and directory access. The last validated rules remain in use.");
            }
        }
    }

    private void Load(string path, ECDsa key, DateOnly today, string? save) {
        using var stream = File.OpenRead(path);
        if (stream.Length is 0 or > MaxLength) {
            throw new InvalidDataException();
        }
        var bytes = new byte[(int)stream.Length];
        stream.ReadExactly(bytes);
        var signed = JsonSerializer.Deserialize<SignedPackage>(bytes, Format) ?? throw new JsonException();
        if (!key.VerifyData(signed.Payload, signed.Signature, HashAlgorithmName.SHA256,
            DSASignatureFormat.IeeeP1363FixedFieldConcatenation)) {
            throw new CryptographicException();
        }
        if (accepted is not null && signed.Payload.AsSpan().SequenceEqual(accepted)) {
            return;
        }
        var data = ProviderLifecyclePackage.Read(new MemoryStream(signed.Payload));
        if (save is null && data.Revision < ProviderLifecyclePackage.Bundled.Revision) {
            return;
        }
        if (data.Revision <= current.Revision || data.VerifiedOn > today || data.VerifiedOn < current.VerifiedOn ||
            save is not null && data.ValidThrough < today) {
            throw new InvalidDataException();
        }
        if (save is not null) {
            var pending = save + ".pending";
            using (var output = new FileStream(pending, FileMode.Create, FileAccess.Write, FileShare.None)) {
                output.Write(bytes);
                output.Flush(flushToDisk: true);
            }
            File.Move(pending, save, overwrite: true);
        }
        current = data;
        accepted = signed.Payload;
    }
}
