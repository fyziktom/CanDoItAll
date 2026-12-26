using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Persistence;
using CanDoItAll.AgentFramework.Voice;
using CanDoItAll.Infrastructure;
using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Infrastructure.Storage;
using CanDoItAll.Installer.Contracts;
using CanDoItAll.Modules.AgentFramework.ProviderManagement;
using CanDoItAll.Modules.Security;
using CanDoItAll.Modules.Workspace;
using RuntimeProviderKind = CanDoItAll.AgentFramework.Models.ProviderKind;
using RuntimeEditor = CanDoItAll.AgentFramework.Models.ProviderProfileEditorModel;

namespace CanDoItAll.Web.Infrastructure;

internal static class InstalledProductOnboarding {
    private sealed record Intent(string Digest, Guid Dataset, WorkspaceSettingsExpectation Expected, bool Completed,
        bool InitializeVoice = false);

    internal static async Task ApplyAsync(IServiceProvider services, ResolvedDatabaseProfile profile,
        ProductMaintenanceRequest request, CancellationToken token) {
        var setup = request.Onboarding ?? throw new InvalidDataException("Missing onboarding settings.");
        setup.ValidateStarterSelection();
        var files = services.GetRequiredService<DurableFileWriter>();
        WorkspaceStarterContent.EnableExplicitImports(profile.Profile.Storage.WorkspaceRoot, files);
        var workspace = services.GetRequiredService<WorkspaceService>();
        var snapshot = await workspace.ReadSettingsSnapshotAsync(token);
        string root = services.GetRequiredService<IControlPlanePathResolver>().ResolveRootPathForRead();
        string directory = Path.Combine(root, "installer-onboarding");
        string path = Path.Combine(directory, request.OperationId.ToString("N") + ".json");
        string digest = Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
            new { setup, request.IpfsEndpoint, request.InstanceId, profileId = profile.Profile.Id }, ProductProtocol.Json)));
        var intent = new Intent(digest, snapshot.Expectation.Namespace.Value, snapshot.Expectation, false,
            snapshot.Values.DefaultProviderProfileId is null && setup.Provider?.Kind == ProductProviderKind.OpenAi &&
            ProviderLifecycleRules.IsPublicEndpoint(setup.Provider.Endpoint.AbsoluteUri));
        try {
            var original = InstalledHostAdmission.Read<Intent>(path);
            if (original.Digest != digest || original.Dataset != intent.Dataset) {
                throw new InvalidOperationException("The captured onboarding choices or dataset changed.");
            }
            if (original.Completed) {
                return;
            }
            intent = original;
        } catch (IOException ex) when (ex is FileNotFoundException or DirectoryNotFoundException) {
            files.EnsureDirectory(root, directory, true);
            files.WriteText(root, path, JsonSerializer.Serialize(intent, ProductProtocol.Json),
                DurableFileWriteOptions.CreateNew with { RequirePrivateUnixMode = true });
        }
        Guid? providerId = setup.Provider is null ? null : await ConfigureProviderAsync(services, request, setup.Provider, token);
        var originalValues = snapshot.Values;
        var values = new WorkspaceSettingsValues(
            setup.UpdateWorkspaceSettings ? setup.WorkspaceName : originalValues.WorkspaceName,
            providerId ?? originalValues.DefaultProviderProfileId,
            setup.UpdateWorkspaceSettings ? setup.PromptOutputFormat : originalValues.DefaultPromptOutputFormat,
            setup.UpdateWorkspaceSettings ? setup.CurrencyCode : originalValues.CurrencyCode,
            setup.UpdateWorkspaceSettings ? setup.CurrencyCultureName : originalValues.CurrencyCultureName, originalValues.Notes);
        if (originalValues != values || snapshot.Expectation.Head is null && setup.UpdateWorkspaceSettings) {
            if (snapshot.Expectation != intent.Expected) {
                throw new InvalidOperationException("Workspace settings changed after the captured onboarding operation.");
            }
            var saved = await workspace.SaveSettingsAsync(new ReplaceWorkspaceSettingsCommand(intent.Expected, values), token);
            if (saved is not WorkspaceSettingsSaveOutcome.Accepted) {
                throw new InvalidOperationException("The workspace owner did not confirm the captured update.");
            }
        }
        if (intent.InitializeVoice && providerId is { } id) {
            var editor = await services.GetRequiredService<IProviderRuntimeAdministrationService>().GetProviderEditorAsync(id, token);
            if (OpenAiStarterServices.CreateVoiceDefaults(id, editor.ConfigurationJson) is { } defaults) {
                var voice = services.GetRequiredService<IAgentVoiceService>();
                if ((await voice.GetSettingsAsync(token)).UpdatedAtUtc is null) {
                    await voice.SaveSettingsAsync(defaults, token);
                }
            }
        }
        if (setup.ApiAccess is { } access) {
            InstalledApiAccess.Enable(services, access, request.ApiAdminPassword, request.InstanceId);
        }
        if (request.IpfsEndpoint is { } endpoint) {
            await ConfigureIpfsAsync(workspace, request.InstanceId, endpoint, token);
        }
        await InitializeEmptyUsageIndexAsync(profile, token);
        if (setup.TeamKeys.Length != 0) {
            if (services.GetRequiredService<ISandboxWorkspaceStore>() is not FileSandboxWorkspaceStore store) {
                throw new InvalidOperationException("The selected workspace does not support the installed starter content policy.");
            }
            await WorkspaceStarterContent.ImportAsync(store, setup.TeamKeys, providerId, setup.Provider?.Model ?? string.Empty, token);
        }
        files.WriteText(root, path, JsonSerializer.Serialize(intent with { Completed = true }, ProductProtocol.Json),
            DurableFileWriteOptions.Private);
    }

    internal static Task InitializeEmptyUsageIndexAsync(ResolvedDatabaseProfile profile, CancellationToken token) =>
        new FileProviderUsageIndexMaintenance(profile.Profile.Storage.WorkspaceRoot,
            WorkspaceScopeDescriptor.Organization(profile.Profile.Id.ToString("N"))).InitializeEmptyAsync(token);

    private static async Task<Guid> ConfigureProviderAsync(IServiceProvider services, ProductMaintenanceRequest request,
        ProductProvider provider, CancellationToken token) {
        var owner = services.GetRequiredService<IProviderRuntimeAdministrationService>();
        Guid id = ScopedId(request.OperationId, "provider");
        Guid secretId = ScopedId(request.OperationId, "credential");
        bool cloud = provider.Kind == ProductProviderKind.OpenAi;
        string credential = cloud ? ProviderMetadata.CreateSecretReference(secretId) : string.Empty;
        var kind = cloud ? RuntimeProviderKind.OpenAi : RuntimeProviderKind.Ollama;
        var secrets = cloud ? services.GetRequiredService<SecretService>() : null;
        var existing = secrets is null ? null : await secrets.GetAsync(secretId, token);
        if (existing is not null && (existing.Kind != SecretKind.ApiKey || existing.Name != provider.Name + " credential" ||
            existing.SecretValue != request.ProviderApiKey)) {
            throw new InvalidOperationException("The original provider credential changed.");
        }
        if ((await owner.ListProvidersAsync(token)).Any(item => item.Id == id)) {
            var original = await owner.GetProviderEditorAsync(id, token);
            if (!original.IsEnabled || cloud && existing is null || original.Kind != kind ||
                original.ApiKeyEnvironmentVariable != credential || original.DefaultModel != provider.Model ||
                original.Name != provider.Name || original.BaseUrl.TrimEnd('/') != provider.Endpoint.AbsoluteUri.TrimEnd('/')) {
                throw new InvalidOperationException("The original provider was edited after setup.");
            }
            return id;
        }
        var models = await ProductModelCatalog.RequireAvailableAsync(provider, request.ProviderApiKey, token);
        if (secrets is not null && existing is null) {
            var saved = await secrets.SaveAsync(new SecretEditorModel {
                Id = secretId, Kind = SecretKind.ApiKey, Name = provider.Name + " credential",
                SecretValue = request.ProviderApiKey ?? throw new InvalidDataException("Missing provider credential.")
            }, token);
            if (saved.IsFailure) {
                throw new InvalidOperationException("The secret owner did not accept the credential.");
            }
        }
        var editor = new RuntimeEditor {
            Id = id, ExpectedConcurrencyToken = Guid.Empty, Name = provider.Name, Kind = kind,
            BaseUrl = provider.Endpoint.AbsoluteUri.TrimEnd('/'), ApiKeyEnvironmentVariable = credential, DefaultModel = provider.Model,
            SuggestedModels = [provider.Model], Transport = cloud ? ProviderTransportKind.Responses : ProviderTransportKind.ChatCompletions,
            SupportsTools = cloud && ProviderLifecycleRules.IsPublicEndpoint(provider.Endpoint.AbsoluteUri),
            SupportsStreaming = true,
            ConfigurationJson = cloud
                ? OpenAiStarterServices.Configure("{}", provider.Endpoint.AbsoluteUri.TrimEnd('/'), provider.Model, models)
                : "{}"
        };
        var accepted = await owner.SaveProviderEditorAsync(editor, token);
        return accepted.Id ?? throw new InvalidOperationException("The provider owner did not confirm the new identity.");
    }

    private static async Task ConfigureIpfsAsync(WorkspaceService workspace, Guid instanceId, string address, CancellationToken token) {
        var endpoint = new Uri(address, UriKind.Absolute);
        if (endpoint.Scheme is not ("http" or "https") || endpoint.UserInfo.Length > 0 ||
            endpoint.Query.Length > 0 || endpoint.Fragment.Length > 0) {
            throw new InvalidDataException("Invalid IPFS endpoint.");
        }
        var id = IpfsStorageId(instanceId);
        var selected = (await workspace.ListStorageCatalogAsync(token)).SingleOrDefault(item => item.Id == id);
        if (selected is not null) {
            if (selected.ProviderKind != StorageProviderKind.Ipfs || selected.EndpointOrRoot != endpoint.AbsoluteUri.TrimEnd('/')) {
                throw new InvalidOperationException("The managed IPFS storage has been edited.");
            }
            return;
        }
        var draft = workspace.CreateStorageDraft(StorageProviderKind.Ipfs);
        draft.Id = id;
        draft.Name = "CanDoItAll.IPFS";
        draft.EndpointOrRoot = endpoint.AbsoluteUri.TrimEnd('/');
        draft.Port = endpoint.Port;
        draft.IsReadOnly = true;
        draft.PinOnUpload = false;
        draft.UseSsl = endpoint.Scheme == Uri.UriSchemeHttps;
        if ((await workspace.SaveStorageAsync(draft, token)).IsFailure) {
            throw new InvalidOperationException("The storage catalog did not accept the IPFS endpoint.");
        }
    }

    internal static Guid IpfsStorageId(Guid instanceId) => ScopedId(instanceId, "ipfs-storage");

    private static Guid ScopedId(Guid operationId, string purpose) =>
        new(SHA256.HashData(Encoding.UTF8.GetBytes($"CanDoItAll:onboarding:{operationId:D}:{purpose}")).AsSpan(0, 16));
}
