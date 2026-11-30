using System.Text.Json;
using System.Text.Json.Serialization;

namespace CanDoItAll.Installer.Contracts;

public static class ProductProtocol {
    public const int Version = 1;
    public const string Command = "--installer-maintenance";
    public const string BindingFileName = "installer.binding.json";

    public static JsonSerializerOptions Json { get; } = new(JsonSerializerDefaults.Web) {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 16
    };
}

public enum ProductApiAddress { Loopback, AllIPv4 }

public sealed record ProductApiListener(ProductApiAddress Address, int Port) {
    public const string AddressSetting = "CanDoItAllInstaller:ApiAddress";
    public const string PortSetting = "CanDoItAllInstaller:ApiPort";

    public void Validate(int webPort, int? databasePort = null) {
        if (!Enum.IsDefined(Address) || Port is < 1 or > 65535 || Port == webPort || Port == databasePort) {
            throw new InvalidDataException("Choose a valid dedicated API port distinct from the application and PostgreSQL ports.");
        }
    }
}

public enum ProductProviderKind { OpenAi, Ollama }

public sealed record ProductProvider(ProductProviderKind Kind, string Name, Uri Endpoint, string Model);

public sealed record ProductApiSetup(string AdminName, bool EnableHttpAdministration);

public sealed record ProductOnboarding(string WorkspaceName, string CurrencyCode, string CurrencyCultureName,
    string PromptOutputFormat, string[] TeamKeys, ProductProvider? Provider = null, ProductApiSetup? ApiAccess = null,
    bool UpdateWorkspaceSettings = true) {
    public void ValidateStarterSelection() {
        if (TeamKeys is null || TeamKeys.Length > 64 || TeamKeys.Any(string.IsNullOrWhiteSpace)) {
            throw new InvalidDataException("Invalid starter team selection.");
        }
        if (TeamKeys.Length > 0 && (Provider is null || !Enum.IsDefined(Provider.Kind) || string.IsNullOrWhiteSpace(Provider.Model))) {
            throw new InvalidDataException("Select OpenAI or Ollama and a model to import starter teams, or clear the team selection.");
        }
    }
}

public enum ProductMaintenanceAction { Initialize, Inspect, Migrate, Validate, ApplyOnboarding, Reactivate, InspectTransfer, ExportTransfer, ImportTransfer }

public sealed record ProductTransferRequest(string Directory, Guid SourceInstanceId, Guid SourceProfileId,
    Guid SourceDatasetNamespace, string SourceFingerprint, string? MaterialKey = null) {
    public override string ToString() => $"Product transfer ({SourceInstanceId})";
}

public sealed record ProductMaintenanceRequest(int Version, ProductMaintenanceAction Action, Guid InstanceId,
    Guid OperationId, ProductOnboarding? Onboarding = null, string? ProviderApiKey = null,
    Guid? ExpectedProfileId = null, string? ExpectedProfileFingerprint = null, Guid? ExpectedDatasetNamespace = null,
    string? IpfsEndpoint = null, bool AllowSchemaChanges = true, string? ApiAdminPassword = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ProductTransferRequest? Transfer = null) {
    public override string ToString() => $"{Action} ({OperationId})";
}

public sealed record ProductMaintenanceResult(bool Succeeded, string Code, Guid? ProfileId = null,
    string? ProfileFingerprint = null, string? WorkspaceRoot = null, string[]? TeamKeys = null,
    Guid? DatasetNamespace = null, string[]? AuthoritativeRoots = null, int ProfileCount = 0,
    string[]? ReferencedSecretFiles = null, bool RequiresExternalBackup = false, bool ApiAccountsConfigured = false, bool HasRemoteStorage = false);

public sealed record ProductReleaseBinding(Guid InstanceId, string Release, string AdmissionFile);
public sealed record ProductAdmission(Guid InstanceId, string Release, bool WritesEnabled);
