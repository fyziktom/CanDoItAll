using System.Globalization;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Installer.Contracts;
using CanDoItAll.Installer.Core;

namespace CanDoItAll.Installer.Ui;

public sealed partial class WizardDraft {
    public InstallerAction Action { get; set; } = InstallerAction.Install;
    public string InstanceRoot { get; set; } = "";
    public string DisplayName { get; set; } = "CanDoItAll";
    public string DataRoot { get; set; } = "";
    public int WebPort { get; set; } = 5082;
    public bool DesktopShortcut { get; set; }
    public bool StartMenuShortcut { get; set; } = true;
    public ProductApiAddress ApiAddress { get; set; } = ProductApiAddress.Loopback;
    public int ApiPort { get; set; } = 5083;
    public PostgresMode DatabaseMode { get; set; }
    public int DatabasePort { get; set; } = 55432;
    public string NativePostgresArchive { get; set; } = "";
    public string ExternalConnectionString { get; set; } = "";
    public bool AllowExternalSchemaChanges { get; set; }
    public string LegacyInstallRoot { get; set; } = "";
    public string CheckpointPath { get; set; } = "";
    public bool ConfirmRestore { get; set; }
    public bool InstallLocalIpfs { get; set; }
    public int IpfsApiPort { get; set; } = new LocalIpfsOptions().ApiPort;
    public int IpfsControlPort { get; set; } = new LocalIpfsOptions().ControlPort;
    public string IpfsEndpoint { get; set; } = "";
    public string WorkspaceName { get; set; } = "CanDoItAll";
    public string CurrencyCode { get; set; } = "USD";
    public string CurrencyCultureName { get; set; } = "en-US";
    public string PromptOutputFormat { get; set; } = "Markdown";
    public bool EditExistingWorkspaceSettings { get; set; }
    public bool ApplyWorkspaceSettings => Action == InstallerAction.Install || EditExistingWorkspaceSettings;
    public bool ConfigureApiAccess { get; set; }
    public string ApiAdminName { get; set; } = "";
    public string ApiAdminPassword { get; set; } = "";
    public bool EnableHttpAdministration { get; set; }
    public HashSet<string> TeamKeys { get; } = new(StringComparer.Ordinal);
    public ProductProviderKind? ProviderKind { get; private set; }
    public string ProviderName { get; set; } = "";
    public string Endpoint { get; set; } = "";
    public string ApiKey { get; set; } = "";
    public string Model { get; set; } = "";
    public IReadOnlyList<string> Models { get; private set; } = [];
    public bool HasOnboarding => Action == InstallerAction.Configure || Action == InstallerAction.Install && !ImportPortable;

    public void SelectProvider(ProductProviderKind? kind) {
        if (ProviderKind == kind) {
            return;
        }

        ProviderKind = kind;
        ProviderName = kind switch {
            ProductProviderKind.OpenAi => "OpenAI",
            ProductProviderKind.Ollama => "Ollama",
            _ => ""
        };
        Endpoint = kind switch {
            ProductProviderKind.OpenAi => "https://api.openai.com/v1",
            ProductProviderKind.Ollama => "http://localhost:11434",
            _ => ""
        };
        ApiKey = "";
        InvalidateModels();
    }

    public void InvalidateModels() {
        Models = [];
        Model = "";
    }

    public async Task DiscoverModelsAsync(CancellationToken token) {
        InvalidateModels();
        if (ProviderKind is not { } kind || !Uri.TryCreate(Endpoint, UriKind.Absolute, out var endpoint)) {
            throw new ArgumentException("Enter a valid provider endpoint.");
        }

        var key = ApiKey;
        var models = await ProductModelCatalog.DiscoverAsync(kind, endpoint, key, token);
        if (ProviderKind != kind || Endpoint != endpoint.OriginalString || ApiKey != key) {
            throw new InvalidOperationException("The connection changed. Load the model list again.");
        }
        Models = models;
        if (kind == ProductProviderKind.OpenAi && ProviderLifecycleRules.IsPublicEndpoint(endpoint.AbsoluteUri) &&
            OpenAiStarterServices.RecommendChat(models) is { } recommended) {
            Model = recommended;
        }
        if (models.Count == 0) {
            throw new InvalidOperationException("The provider reported no models. Choose another provider or configure it later.");
        }
    }

    public InstallerRequest CreateRequest(bool preview, Guid operationId, string? planToken = null) {
        if (string.IsNullOrWhiteSpace(InstanceRoot) || !Path.IsPathFullyQualified(InstanceRoot.Trim())) {
            throw new ArgumentException("Enter an absolute instance folder.");
        }
        ValidatePortable();
        if (Action == InstallerAction.Adopt && !Path.IsPathFullyQualified(LegacyInstallRoot)) {
            throw new ArgumentException("Choose the existing installation folder.");
        }
        if (Action is InstallerAction.Restore or InstallerAction.Backup && !Path.IsPathFullyQualified(CheckpointPath)) {
            throw new ArgumentException("Enter the full checkpoint folder path.");
        }
        if (Action == InstallerAction.Restore && !ConfirmRestore) {
            throw new ArgumentException("Confirm the replacement of changes made after this checkpoint.");
        }

        InstanceShellOptions? shell = null;
        if (Action is InstallerAction.Install or InstallerAction.Adopt) {
            var listener = Action == InstallerAction.Install ? new ProductApiListener(ApiAddress, ApiPort) : null;
            listener?.Validate(WebPort, DatabaseMode == PostgresMode.External ? null : DatabasePort);
            shell = new(DesktopShortcut, StartMenuShortcut, listener);
        }
        ProductOnboarding? onboarding = null;
        if (HasOnboarding) {
            ProductProvider? provider = null;
            if (ProviderKind is { } kind) {
                if (!Models.Contains(Model, StringComparer.Ordinal) || !Uri.TryCreate(Endpoint, UriKind.Absolute, out var endpoint)) {
                    throw new ArgumentException("Load the available models and select one.");
                }
                provider = new(kind, ProviderName.Trim(), endpoint, Model);
            }
            if (ApplyWorkspaceSettings) {
                if (string.IsNullOrWhiteSpace(WorkspaceName) || CurrencyCode.Trim().Length != 3 ||
                        string.IsNullOrWhiteSpace(CurrencyCultureName) || string.IsNullOrWhiteSpace(PromptOutputFormat)) {
                    throw new ArgumentException("Enter the workspace name, currency, culture and output format.");
                }
                CultureInfo.GetCultureInfo(CurrencyCultureName.Trim());
            }
            ProductApiSetup? api = null;
            if (ConfigureApiAccess) {
                if (string.IsNullOrWhiteSpace(ApiAdminName) || string.IsNullOrWhiteSpace(ApiAdminPassword)) {
                    throw new ArgumentException("Enter the API administrator's name and password.");
                }
                api = new(ApiAdminName.Trim(), EnableHttpAdministration);
            }
            onboarding = new(WorkspaceName.Trim(), CurrencyCode.Trim().ToUpperInvariant(), CurrencyCultureName.Trim(),
                PromptOutputFormat.Trim(), TeamKeys.Order(StringComparer.Ordinal).ToArray(), provider, api, ApplyWorkspaceSettings);
            onboarding.ValidateStarterSelection();
        }

        return new InstallerRequest {
            Action = preview ? InstallerAction.Plan : Action,
            PlannedAction = preview ? Action : null,
            OperationId = operationId,
            PlanToken = planToken,
            PortablePath = RequestPortablePath,
            ArchivePassword = RequestArchivePassword,
            ConfirmInstanceName = RequestConfirmation,
            InstanceRoot = InstanceRoot.Trim(),
            DisplayName = DisplayName.Trim(),
            DataRoot = Optional(DataRoot),
            WebPort = WebPort,
            Shell = shell,
            DatabaseMode = DatabaseMode,
            DatabasePort = DatabasePort,
            NativePostgresArchive = Action == InstallerAction.Install && DatabaseMode == PostgresMode.Native ? Optional(NativePostgresArchive) : null,
            ExternalConnectionString = Action == InstallerAction.Install && DatabaseMode == PostgresMode.External ? ExternalConnectionString : null,
            AllowExternalSchemaChanges = Action == InstallerAction.Install && DatabaseMode == PostgresMode.External && AllowExternalSchemaChanges,
            LocalIpfs = Action == InstallerAction.Install && !ImportPortable && InstallLocalIpfs ? new(IpfsApiPort, IpfsControlPort) : null,
            IpfsEndpoint = HasOnboarding && (Action != InstallerAction.Install || !InstallLocalIpfs) ? Optional(IpfsEndpoint) : null,
            LegacyInstallRoot = Action == InstallerAction.Adopt ? Optional(LegacyInstallRoot) : null,
            CheckpointPath = Action is InstallerAction.Backup or InstallerAction.Restore ? Optional(CheckpointPath) : null,
            ConfirmRestore = Action == InstallerAction.Restore && ConfirmRestore,
            Onboarding = onboarding,
            ProviderApiKey = HasOnboarding && ProviderKind == ProductProviderKind.OpenAi ? ApiKey : null,
            ApiAdminPassword = HasOnboarding && ConfigureApiAccess ? ApiAdminPassword : null
        };
    }

    private static string? Optional(string value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
