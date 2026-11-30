using System.Security.Cryptography;
using System.Text.Json;
using CanDoItAll.Infrastructure;
using CanDoItAll.Infrastructure.Configuration;
using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Installer.Contracts;
using CanDoItAll.Modules.Workspace.ApiAccess;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace CanDoItAll.Web.Infrastructure;

internal static class InstalledApiAccess {
    private const string FileName = "installer-api.json";
    private const string Purpose = "CanDoItAll.Installer.ApiAccess.v1";
    private sealed record Envelope(int Version, string ProtectedSettings);
    private sealed record Settings(ProductApiSetup Setup, string PasswordHash, string SigningKey) {
        public override string ToString() => "Installed API account configuration";
    }

    internal static bool Load(IConfiguration configuration, IHostEnvironment host, Guid instanceId) {
        var options = configuration.GetSection("ControlPlane").Get<ControlPlaneOptions>() ?? new();
        var paths = new ControlPlanePathResolver(Options.Create(options), host, new DurableFileWriter(new PhysicalFileSystemPathPolicyFactory()));
        var envelope = Read(paths.ResolveRootPathForRead());
        if (envelope is null) {
            if (configuration.GetValue<bool>($"{InstalledHostAdmission.Config}:RequireApiAccess")) {
                throw new InvalidDataException("The installed API account configuration is missing.");
            }
            return false;
        }
        var registry = new ServiceCollection();
        DataProtectionKeyRingProtection.ConfigureExistingReader(registry.AddDataProtection(), configuration, host,
            ControlPlanePathDefaults.ResolveDataProtectionKeysPath(host, options));
        using var reader = registry.BuildServiceProvider();
        Apply(configuration, Decode(reader.GetRequiredService<IDataProtectionProvider>(), instanceId, envelope));
        return true;
    }

    internal static void Enable(IServiceProvider services, ProductApiSetup setup, string? password, Guid instanceId) {
        string admin = ApiIdentityRules.UserName(setup.AdminName);
        var configuration = services.GetRequiredService<IConfiguration>();
        string root = services.GetRequiredService<IControlPlanePathResolver>().ResolveRootPathForRead();
        var provider = services.GetRequiredService<IDataProtectionProvider>();
        var envelope = Read(root);
        var hasher = new ApiPasswordService();
        if (envelope is not null) {
            var previous = Decode(provider, instanceId, envelope);
            if (previous.Setup != setup || password is { Length: > 0 } &&
                hasher.Verify(previous.PasswordHash, password) == PasswordVerificationResult.Failed) {
                throw new InvalidOperationException("The existing API account setup differs from this request.");
            }
            Apply(configuration, previous);
            return;
        }
        var external = configuration.GetSection(ApiAccessOptions.SectionName).Get<ApiAccessOptions>() ?? new();
        if (external.Authorization.Enabled || external.UserAuthentication.Enabled || external.AccessManagement.Enabled ||
            !string.IsNullOrWhiteSpace(external.Authorization.SigningKey) ||
            !string.IsNullOrWhiteSpace(configuration["Api:Authorization:SigningKeyFile"]) ||
            !string.IsNullOrWhiteSpace(external.BootstrapAdmin.PasswordHash)) {
            throw new InvalidOperationException("This instance already owns API credentials outside managed onboarding.");
        }
        var normalized = setup with { AdminName = admin };
        var settings = new Settings(normalized, hasher.Hash(password ?? throw new InvalidDataException("Enter the API account password.")),
            Convert.ToBase64String(RandomNumberGenerator.GetBytes(48)));
        Apply(configuration, settings);
        var protectedSettings = provider.CreateProtector(Purpose, instanceId.ToString("D")).Protect(JsonSerializer.Serialize(settings, ProductProtocol.Json));
        services.GetRequiredService<DurableFileWriter>().WriteText(root, Path.Combine(root, FileName),
            JsonSerializer.Serialize(new Envelope(ProductProtocol.Version, protectedSettings), ProductProtocol.Json),
            DurableFileWriteOptions.CreateNew with { RequirePrivateUnixMode = true });
    }

    private static Envelope? Read(string root) {
        try {
            return InstalledHostAdmission.Read<Envelope>(Path.Combine(root, FileName));
        } catch (IOException ex) when (ex is FileNotFoundException or DirectoryNotFoundException) {
            return null;
        }
    }

    internal static void RebindTransferred(string privateControlRoot, IDataProtectionProvider provider, Guid sourceInstance,
        Guid targetInstance, DurableFileWriter files) {
        if (Read(privateControlRoot) is not { } envelope) {
            return;
        }
        var settings = Decode(provider, sourceInstance, envelope);
        string protectedSettings = provider.CreateProtector(Purpose, targetInstance.ToString("D")).Protect(JsonSerializer.Serialize(settings, ProductProtocol.Json));
        files.WriteText(privateControlRoot, Path.Combine(privateControlRoot, FileName),
            JsonSerializer.Serialize(new Envelope(ProductProtocol.Version, protectedSettings), ProductProtocol.Json), DurableFileWriteOptions.Private);
    }

    private static Settings Decode(IDataProtectionProvider provider, Guid instanceId, Envelope envelope) {
        if (envelope.Version != ProductProtocol.Version) {
            throw new InvalidDataException("Unsupported installed API account settings.");
        }
        var plaintext = provider.CreateProtector(Purpose, instanceId.ToString("D")).Unprotect(envelope.ProtectedSettings);
        return JsonSerializer.Deserialize<Settings>(plaintext, ProductProtocol.Json) ??
            throw new InvalidDataException("Invalid protected API account settings.");
    }

    private static void Apply(IConfiguration configuration, Settings settings) {
        configuration["Api:Enabled"] = "true";
        configuration["Api:Authorization:Enabled"] = "true";
        configuration["Api:Authorization:SigningKey"] = settings.SigningKey;
        configuration["Api:UserAuthentication:Enabled"] = "true";
        configuration["Api:UserAuthentication:AllowLoopbackHttp"] = "true";
        configuration["Api:AccessManagement:Enabled"] = settings.Setup.EnableHttpAdministration.ToString();
        configuration["Api:BootstrapAdmin:UserName"] = settings.Setup.AdminName;
        configuration["Api:BootstrapAdmin:PasswordHash"] = settings.PasswordHash;
        if (ApiAccessOptions.Validate(configuration.GetSection(ApiAccessOptions.SectionName).Get<ApiAccessOptions>()!).Count != 0) {
            throw new InvalidDataException("The installed API account settings do not meet the product contract.");
        }
    }
}
