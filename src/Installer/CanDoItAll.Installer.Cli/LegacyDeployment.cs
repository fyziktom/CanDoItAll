using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text.Json;
using CanDoItAll.Installer.Core;

namespace CanDoItAll.Installer.Cli;

[SupportedOSPlatform("windows")]
internal static class LegacyDeployment {
    private static readonly string[] Retained = [
        "Api:Enabled", "Api:OpenApiEnabled", "Api:SwaggerUiEnabled", "Api:Authorization:Enabled",
        "Api:Authorization:Issuer", "Api:Authorization:Audience", "Api:Authorization:SigningKey",
        "Api:Authorization:DefaultTokenLifetimeMinutes", "Api:Authorization:MaxTokenLifetimeMinutes",
        "Api:UserAuthentication:Enabled", "Api:UserAuthentication:TokenLifetimeMinutes",
        "Api:UserAuthentication:AllowLoopbackHttp", "Api:BootstrapAdmin:UserName", "Api:BootstrapAdmin:PasswordHash",
        "Api:AccessManagement:Enabled", "SecretVault:Provider", "SecretVault:ApplicationName", "SecretVault:VaultPath",
        "SecretVault:UsageProfile", "DataProtection:KeyProtection:Provider",
        "ControlPlane:DataProtectionKeysPath", "ControlPlane:StateRootPath", "CANDOITALL_HOST_BINDING_ID"
    ];

    public static string FileName(InstanceState state) => Path.Combine(state.State, "legacy-deployment.dpapi");

    public static void Capture(InstanceState state, InstanceIdentity instance) {
        if (instance.LegacyRoot is not { } original || File.Exists(FileName(state))) {
            return;
        }
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var fileName in new[] { "appsettings.json", "appsettings.Production.json" }) {
            var source = InstallationFiles.Below(original, "app/" + fileName);
            if (!File.Exists(source)) {
                if (fileName == "appsettings.json") {
                    throw new InvalidDataException("The original application's deployment configuration is missing.");
                }
                continue;
            }
            using var file = File.OpenRead(source);
            using var document = JsonDocument.Parse(file, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            foreach (var name in Retained) {
                if (Find(document.RootElement, name) is { } value) {
                    values[name.Replace(":", "__", StringComparison.Ordinal)] = value;
                }
            }
        }
        foreach (var name in Retained) {
            var environmentName = name.Replace(":", "__", StringComparison.Ordinal);
            if (Environment.GetEnvironmentVariable(environmentName) is { } value) {
                values[environmentName] = value;
            }
        }
        foreach (var key in new[] { "SecretVault__Provider", "DataProtection__KeyProtection__Provider" }) {
            if (values.TryGetValue(key, out var protection) && !string.Equals(protection, "Auto", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(protection, "Dpapi", StringComparison.OrdinalIgnoreCase)) {
                throw new InvalidOperationException("The original installation uses a different key-protection provider. Coordinate its recovery before adoption.");
            }
        }
        var plain = JsonSerializer.SerializeToUtf8Bytes(values);
        try {
            InstallationFiles.WriteBytes(FileName(state), ProtectedData.Protect(plain, instance.Id.ToByteArray(), DataProtectionScope.CurrentUser));
        } finally {
            CryptographicOperations.ZeroMemory(plain);
        }
    }

    public static void Apply(InstanceState state, InstanceIdentity instance, IDictionary<string, string?> environment) {
        var bytes = File.ReadAllBytes(InstallationFiles.Physical(FileName(state)));
        var plain = ProtectedData.Unprotect(bytes, instance.Id.ToByteArray(), DataProtectionScope.CurrentUser);
        try {
            var values = JsonSerializer.Deserialize<Dictionary<string, string>>(plain) ?? throw new InvalidDataException("Missing original deployment settings.");
            foreach (var key in Retained.Select(name => name.Replace(":", "__", StringComparison.Ordinal))) {
                if (values.TryGetValue(key, out var value)) {
                    environment[key] = value;
                }
            }
        } finally {
            CryptographicOperations.ZeroMemory(plain);
        }
    }

    private static string? Find(JsonElement current, string qualified) {
        foreach (var key in qualified.Split(':')) {
            if (current.ValueKind != JsonValueKind.Object) {
                return null;
            }
            var property = current.EnumerateObject().FirstOrDefault(p => string.Equals(p.Name, key, StringComparison.OrdinalIgnoreCase));
            current = property.Value;
        }
        return current.ValueKind is JsonValueKind.String or JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False ?
            current.ToString() : null;
    }
}
