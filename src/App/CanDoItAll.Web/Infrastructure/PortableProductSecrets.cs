using System.Security.Cryptography;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Installer.Contracts;
using Microsoft.AspNetCore.DataProtection.AuthenticatedEncryption.ConfigurationModel;
using Microsoft.AspNetCore.DataProtection.XmlEncryption;
using Microsoft.Extensions.Logging.Abstractions;

namespace CanDoItAll.Web.Infrastructure;

internal sealed class PortableProductSecrets : IDisposable {
    private const int MaximumBytes = 4 * 1024 * 1024;
    private static readonly XNamespace Protection = "http://schemas.asp.net/2015/03/dataProtection";
    private readonly AesGcm cipher;
    private readonly string context;

    internal PortableProductSecrets(ProductTransferRequest transfer) {
        byte[] key = Convert.FromBase64String(transfer.MaterialKey ?? throw new InvalidDataException("Missing transfer material key."));
        try {
            if (key.Length != 32) {
                throw new InvalidDataException("Invalid transfer material key.");
            }
            cipher = new AesGcm(key, 16);
        } finally {
            CryptographicOperations.ZeroMemory(key);
        }
        context = $"CanDoItAll/transfer/1/{transfer.SourceInstanceId:D}/{transfer.SourceDatasetNamespace:D}/";
    }

    internal void Seal(string path, string purpose, byte[] clear) {
        try {
            if (clear.Length is 0 or > MaximumBytes) {
                throw new InvalidDataException("Invalid transfer material size.");
            }
            byte[] bytes = new byte[28 + clear.Length];
            RandomNumberGenerator.Fill(bytes.AsSpan(0, 12));
            cipher.Encrypt(bytes.AsSpan(0, 12), clear, bytes.AsSpan(28), bytes.AsSpan(12, 16), Encoding.UTF8.GetBytes(context + purpose));
            File.WriteAllBytes(path, bytes);
        } finally {
            CryptographicOperations.ZeroMemory(clear);
        }
    }

    internal byte[] Open(string path, string purpose) {
        if (new FileInfo(path).Length is <= 28 or > MaximumBytes + 28) {
            throw new InvalidDataException("Invalid sealed transfer material.");
        }
        byte[] bytes = File.ReadAllBytes(path);
        byte[] clear = new byte[bytes.Length - 28];
        cipher.Decrypt(bytes.AsSpan(0, 12), bytes.AsSpan(28), bytes.AsSpan(12, 16), clear, Encoding.UTF8.GetBytes(context + purpose));
        return clear;
    }

    internal static byte[] PortableKey(string path) {
        if (!DataProtectionKeyRingProtection.SupportsCurrentUserDpapi || new FileInfo(path).Length is <= 0 or > MaximumBytes) {
            throw new InvalidDataException("A Windows DPAPI key file is required.");
        }
        using var input = File.OpenRead(path);
        var xml = ReadXml(input);
        if (CheckKey(xml, path)) {
            var wrapped = xml.Descendants(Protection + "encryptedSecret").Single();
            RequireType((string?)wrapped.Attribute("decryptorType"), typeof(DpapiXmlDecryptor));
            var plain = new DpapiXmlDecryptor().Decrypt(wrapped.Elements().Single());
            ValidateMaster(plain);
            wrapped.ReplaceWith(plain);
        }
        return Encoding.UTF8.GetBytes(xml.ToString(SaveOptions.DisableFormatting));
    }

    internal static void InstallKey(string path, byte[] clear) {
        try {
            if (!DataProtectionKeyRingProtection.SupportsCurrentUserDpapi) {
                throw new PlatformNotSupportedException("Imported product keys require Windows DPAPI.");
            }
            using var input = new MemoryStream(clear, writable: false);
            var xml = ReadXml(input);
            if (CheckKey(xml, path)) {
                var master = xml.Descendants("masterKey").Single();
                ValidateMaster(master);
                if (xml.Descendants(Protection + "encryptedSecret").Any()) {
                    throw new InvalidDataException("Unexpected nested key wrapping.");
                }
                var wrapped = new DpapiXmlEncryptor(false, NullLoggerFactory.Instance).Encrypt(master);
                master.ReplaceWith(new XElement(Protection + "encryptedSecret",
                    new XAttribute("decryptorType", typeof(DpapiXmlDecryptor).AssemblyQualifiedName!), wrapped.EncryptedElement));
            }
            File.WriteAllText(path, xml.ToString(SaveOptions.DisableFormatting));
        } finally {
            CryptographicOperations.ZeroMemory(clear);
        }
    }

    private static XElement ReadXml(Stream input) {
        using var reader = XmlReader.Create(input, new() { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = MaximumBytes });
        return XElement.Load(reader, LoadOptions.PreserveWhitespace);
    }

    private static bool CheckKey(XElement xml, string path) {
        string name = Path.GetFileNameWithoutExtension(path);
        if (xml.Name == "revocation" && name.StartsWith("revocation-", StringComparison.Ordinal) &&
            xml.Descendants().All(e => e.Name.LocalName is "key" or "revocationDate" or "reason") &&
            !xml.DescendantsAndSelf().Attributes().Any(a => a.Name.LocalName.EndsWith("Type", StringComparison.OrdinalIgnoreCase))) {
            return false;
        }
        if (xml.Name != "key" || !Guid.TryParseExact((string?)xml.Attribute("id"), "D", out var id) ||
            !string.Equals(name, $"key-{id:D}", StringComparison.OrdinalIgnoreCase) || (string?)xml.Attribute("version") != "1") {
            throw new InvalidDataException("Unsupported product key-ring metadata.");
        }
        var outer = xml.Elements("descriptor").Single();
        RequireType((string?)outer.Attribute("deserializerType"), typeof(AuthenticatedEncryptorDescriptorDeserializer));
        if (xml.DescendantsAndSelf().Attributes().Any(a => a.Name.LocalName.EndsWith("Type", StringComparison.OrdinalIgnoreCase) &&
            !(a.Parent == outer && a.Name == "deserializerType") && !(a.Parent?.Name == Protection + "encryptedSecret" && a.Name == "decryptorType"))) {
            throw new InvalidDataException("Unsupported custom Data Protection descriptor.");
        }
        return true;
    }

    private static void RequireType(string? name, Type expected) {
        string[] pieces = (name ?? "").Split(',', StringSplitOptions.TrimEntries);
        if (pieces.Length < 2 || pieces[0] != expected.FullName || pieces[1] != expected.Assembly.GetName().Name) {
            throw new InvalidDataException("Unsupported product key protection provider.");
        }
    }

    private static void ValidateMaster(XElement xml) {
        if (xml.Name != "masterKey" || xml.Elements().Single().Name != "value" || xml.Value.Length is < 16 or > 1024) {
            throw new InvalidDataException("Invalid product master key.");
        }
    }

    public void Dispose() => cipher.Dispose();
}
