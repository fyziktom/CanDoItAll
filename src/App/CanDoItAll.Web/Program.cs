using CanDoItAll.Installer.Contracts;
using CanDoItAll.AppComponents;
using CanDoItAll.Components.BaseLib;
using CanDoItAll.Components.Charts;
using CanDoItAll.Components.Mermaid.Infrastructure;
using CanDoItAll.Conversations.Shell;
using CanDoItAll.Composition;
using CanDoItAll.Infrastructure.Configuration;
using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Infrastructure.DependencyInjection;
using CanDoItAll.Infrastructure.Persistence;
using CanDoItAll.Infrastructure.Readiness;
using CanDoItAll.Infrastructure.Storage;
using CanDoItAll.FileTools.Integration;
using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Modules.AgentFramework;
using IProviderRuntimeAdministrationService = CanDoItAll.Modules.AgentFramework.ProviderManagement.IProviderRuntimeAdministrationService;
using CanDoItAll.Modules.Collaboration;
using CanDoItAll.Modules.CrmHr;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.Projects.Pages.Components;
using CanDoItAll.Modules.Prompts;
using CanDoItAll.Modules.Resources;
using CanDoItAll.Modules.Security;
using CanDoItAll.Modules.TestLab;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.Modules.Workbench.Pages;
using CanDoItAll.Modules.Workspace;
using CanDoItAll.SharedKernel;
using CanDoItAll.Web.Components;
using CanDoItAll.Web.Composition;
using CanDoItAll.Web.Infrastructure;
using CanDoItAll.Web.Dashboard;
using CanDoItAll.Web;
using CanDoItAll.Modules.Workspace.ApiAccess;
using CanDoItAll.Web.Api;
using CanDoItAll.Web.Collaboration;
using Microsoft.AspNetCore.Hosting.StaticWebAssets;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Options;
using System.Diagnostics;

if (args.FirstOrDefault() == ProductProtocol.Command) {
    Environment.ExitCode = args.Length == 1 ? await ProductMaintenanceCommand.RunAsync() : 2;
    return;
}

var installedConfiguration = new ConfigurationBuilder().AddEnvironmentVariables().Build();
var installedBinding = InstalledHostAdmission.ReadBinding(installedConfiguration);
if (installedBinding is not null && args.Length != 0) {
    throw new InvalidOperationException("Use the installed instance manager for maintenance.");
}
using var installedAdmission = InstalledHostAdmission.Enter(installedBinding);

if (args.FirstOrDefault() == ProjectDeletionRecoveryCommand.CommandName) {
    Environment.ExitCode = await ProjectDeletionRecoveryCommand.RunSelectedAsync(args);
    return;
}

if (DatasetActivationCommand.Parse(args) is { } activationCommand) {
    await activationCommand.RunAsync();
    return;
}

var builder = WebApplication.CreateBuilder(args);
if (installedAdmission is not null) {
    InstalledHostAdmission.ConfigureExplicitContent(builder.Configuration);
    var profile = await InstalledDatabaseProfile.InspectAsync(builder.Configuration, builder.Environment, CancellationToken.None);
    if (!Guid.TryParse(builder.Configuration[$"{InstalledHostAdmission.Config}:ProfileId"], out var expectedProfile) ||
        expectedProfile != profile.Profile.Profile.Id ||
        builder.Configuration[$"{InstalledHostAdmission.Config}:ProfileFingerprint"] != profile.Fingerprint) {
        throw new InvalidOperationException("The installed database profile identity changed.");
    }
    if (!CanDoItAll.AgentFramework.Persistence.WorkspaceStarterContent.UsesExplicitImports(profile.Profile.Profile.Storage.WorkspaceRoot)) {
        throw new InvalidDataException("The installed workspace starter content policy is missing.");
    }
    var inventory = await InstalledProductInspection.ReadAsync(builder.Configuration, builder.Environment, profile, true, CancellationToken.None, includeInventory: false);
    if (!Guid.TryParse(builder.Configuration[$"{InstalledHostAdmission.Config}:DatasetNamespace"], out var expectedDataset) ||
        expectedDataset != inventory.DatasetNamespace) {
        throw new InvalidOperationException("The installed dataset activation changed.");
    }
}
builder.WebHost.UseStaticWebAssets();
DatabasePasswordFileConfiguration.Apply(builder.Configuration, builder.Environment.ContentRootPath);
ApiAuthorizationSigningKeyFileConfiguration.Apply(
    builder.Configuration,
    builder.Environment.ContentRootPath);
var detailedErrorsEnabled = builder.Configuration.GetValue<bool?>("DetailedErrors") ?? builder.Environment.IsDevelopment();
var databaseOptions = builder.Configuration.GetSection("Database").Get<DatabaseOptions>() ?? new DatabaseOptions();
var webHostOptions = builder.Configuration.GetSection(WebHostRuntimeOptions.SectionName).Get<WebHostRuntimeOptions>() ?? new WebHostRuntimeOptions();

if (!databaseOptions.EnableEntityFrameworkConsoleLogging)
{
    builder.Logging.AddFilter("Microsoft.EntityFrameworkCore.Database.Command", LogLevel.Warning);
    builder.Logging.AddFilter("Microsoft.EntityFrameworkCore.Infrastructure", LogLevel.Warning);
}

builder.Services.AddCanDoItAllInteractiveServer(detailedErrorsEnabled);

builder.Services.AddCanDoItAllBaseLib();
builder.Services.AddConversationShell();
builder.Services.AddCanDoItAllCharts();
builder.Services.AddCanDoItAllInfrastructure(builder.Configuration, builder.Environment, CanDoItAll.Web.Composition.ModuleAssemblies.All);
builder.Services.AddCanDoItAllRuntimeDatabaseSwitching();
builder.Services.AddCanDoItAllRuntimeModules(
    builder.Configuration,
    builder.Environment,
    builder.Environment.ContentRootPath);
builder.Services.AddAgentFrameworkUi();
builder.Services.AddCanDoItAllDashboard();
builder.Services.AddCanDoItAllFileToolsStoragePlacementRevision();
builder.Services.AddCanDoItAllApi(builder.Configuration);
var hosting = builder.Configuration.GetSection(WorkspaceHostingOptions.SectionName).Get<WorkspaceHostingOptions>() ?? new();
if (!hosting.IsValid()) {
    throw new InvalidOperationException("Invalid workspace hosting configuration.");
}
builder.Services.AddScoped<CanDoItAll.Web.Dashboard.ChatUsageOverview>();
var sharedHosting = hosting.Mode == WorkspaceHostingMode.Shared;
var transferSettings = builder.Configuration.GetSection(SharedTransferOptions.SectionName).Get<SharedTransferOptions>() ?? new();
builder.Services.AddScoped<IConversationAgentDirectory, ConversationAgentDirectory>();
builder.Services.AddScoped<IConversationRounds, ConversationRounds>();
builder.Services.AddOptions<ConversationDefaults>().BindConfiguration(ConversationDefaults.SectionName)
    .Validate(options => options.IsValid(), "Conversation defaults require 1–5 task messages, 1–50 summary or tag messages and non-empty IDs.")
    .Validate(options => options.TagSearch is { IsValid: true }, ConversationSearchPolicies.InvalidLimits)
    .ValidateOnStart();
builder.Services.AddSingleton<ConversationSearchPolicies>();
builder.Services.AddSingleton<IConversationSearchPolicy>(services => services.GetRequiredService<ConversationSearchPolicies>());
builder.Services.AddScoped<ConversationSearchAdministration>();
builder.Services.AddSingleton(new CanDoItAll.Modules.Workspace.Pages.WorkspaceDefaultsPanel(render => {
    render.OpenComponent<CanDoItAll.Web.Components.Collaboration.ConversationSearchSettings>(0);
    render.CloseComponent();
}));
if (sharedHosting || transferSettings.Enabled || transferSettings.LocalClamAvPort.HasValue) {
    builder.Services.AddOptions<SharedTransferOptions>()
        .BindConfiguration(SharedTransferOptions.SectionName)
        .Configure<IConfiguration>((options, configuration) => options.BindDedicatedAccounts(configuration))
        .Validate(options => options.LocalClamAvPort is null or (>= 1 and <= 65535), "Invalid local transfer scanner port.")
        .Validate(options => options.HasValidDestination(), "The transfer destination must be an HTTPS origin without credentials, query or fragment.")
        .ValidateOnStart();
}
if (sharedHosting) {
    builder.Services.AddConversationFileInspection();
    builder.Services.AddSharedWebAuthentication(builder.Configuration, hosting);
    builder.Services.AddSingleton<IShellNavigationContributor, SharedWorkspaceNavigation>();
    builder.Services.AddScoped<Microsoft.AspNetCore.Components.Authorization.AuthenticationStateProvider, SharedAuthenticationStateProvider>();
    builder.Services.AddScoped<IInteractiveAccessPrincipalProvider, SharedInteractivePrincipal>();
    builder.Services.AddScoped<Microsoft.AspNetCore.Components.Server.Circuits.CircuitHandler, SharedCircuitAccess>();
    builder.Services.AddScoped<CanDoItAll.Editing.IEditingUiAccess, WebEditingUiAccess>();
    builder.Services.AddScoped<CanDoItAll.Modules.Prompts.IPromptGalleryUiAccess, WebPromptGalleryUiAccess>();
    builder.Services.AddScoped<IAccountUiPreferences, SharedAccountUiPreferences>();
    builder.Services.AddScoped<SharedProjectWebSession>();
    builder.Services.AddScoped<SharedConversationAccounts>();
    builder.Services.AddScoped<IConversationAccounts>(services => services.GetRequiredService<SharedConversationAccounts>());
    builder.Services.AddScoped<SharedAdviceLinks>(services => {
        var accounts = services.GetRequiredService<SharedConversationAccounts>();
        var scopes = services.GetRequiredService<IServiceScopeFactory>();
        return new(accounts, accounts.ReadOperatorsAsync, async (runId, token) => {
            await using var scope = scopes.CreateAsyncScope();
            var projections = scope.ServiceProvider.GetRequiredService<CanDoItAll.Processes.Application.ProcessRuntimeProjectionQueryService>();
            return await projections.ReadReworkIncidentsAsync(runId, token);
        });
    });
    builder.Services.AddScoped<SharedConversationAdvice>();
    builder.Services.AddScoped<ConversationAdviceReader>();
    builder.Services.AddConversationLinks();
    builder.Services.AddScoped<CanDoItAll.Modules.SchedulerPlanner.ISchedulerMandatePolicy, SharedSchedulerMandates>();
    builder.Services.AddScoped<CanDoItAll.Processes.Application.ResolveProcessOperatorSession>(services => {
        var session = services.GetRequiredService<SharedProjectWebSession>();
        return async token => {
            var current = await session.RequireBrowserSessionAsync(token);
            return (new(hosting.InstanceId, hosting.ProfileId, current.Account.UserId, current.Credential.Id), current.Credential.ExpiresAtUtc);
        };
    });
    builder.Services.AddAccountCollaborationWorkspace(services => {
        var session = services.GetRequiredService<SharedProjectWebSession>();
        return async token => {
            var account = await session.RequireAccountAsync(token);
            if (!AccountResourceAccess.CanUseOrganizationThreads(account)) {
                throw new UnauthorizedAccessException("Organization-wide collaboration access is required.");
            }
            return new(account.UserId, account.IsAdministrator, account.DisplayName);
        };
    });
    builder.Services.AddConversationApi();
    builder.Services.AddScoped<IAccountWorkforceProvisioning, SharedAccountWorkforce>();
    builder.Services.AddSingleton<IFederatedAccountPolicy, FederatedAccountPolicy>();
    builder.Services.AddScoped<SharedProjectStructure>();
    builder.Services.AddScoped<SharedProjectEdits>();
    builder.Services.AddScoped<SharedStructureScope>(services => services.GetRequiredService<SharedProjectPortfolio>().RequireProjectAsync);
    builder.Services.AddScoped<SharedStructureReader>();
    builder.Services.AddScoped<SharedProjectUploads>();
    builder.Services.AddScoped<SharedPasswordRecovery>();
    builder.Services.AddKeyedSingleton<ApiLoginThrottle>(SharedWebAuthentication.RecoveryPath);
    builder.Services.AddScoped<SharedAutomationReader>();
    builder.Services.AddScoped<SharedAutomationActivity>();
    builder.Services.AddScoped<SharedRunCosts>();
    builder.Services.AddScoped<CanDoItAll.Processes.Persistence.ProcessAccountActivityReader>();
    builder.Services.AddScoped<SharedWorkflowExecution>();
    builder.Services.AddScoped<SharedProcessExecution>();
    builder.Services.AddSingleton<CanDoItAll.Processes.Application.IProcessAccountExecutionPolicy, SharedProcessAccountPolicy>();
    builder.Services.AddSingleton<CanDoItAll.AgentFramework.Workflows.Abstractions.IWorkflowAccountExecutionPolicy, SharedWorkflowAccountPolicy>();
    builder.Services.AddScoped<SharedAccountGrants>();
    builder.Services.AddScoped<SharedResourceAuthorization>();
    builder.Services.AddScoped<AccountAgentUsageStore>();
    builder.Services.AddScoped<IProjectManagerAccountUsage, SharedManagerAccountUsage>();
    builder.Services.AddScoped<TransferredProjectHistory>();
    builder.Services.AddScoped<CanDoItAll.AgentFramework.Usage.IProviderUsageProjectionSource>(services =>
        services.GetRequiredService<AccountAgentUsageStore>());
    builder.Services.AddScoped<SharedAgentAutomation>();
    builder.Services.AddScoped<SharedChatActions>();
    builder.Services.AddScoped<SharedProjectAssistant>();
    builder.Services.AddScoped<IPrivateConversationVoicePolicy, PrivateConversationVoicePolicy>();
    builder.Services.AddScoped<SharedAgentHistory>();
    builder.Services.AddScoped<SharedAgentConversations>();
    builder.Services.AddScoped<CanDoItAll.AgentFramework.Llm.SimpleChats.Components.ILlmChatUiConversationScope, SharedConversationScope>();
    builder.Services.AddScoped<ISharedProjectSession>(services => services.GetRequiredService<SharedProjectWebSession>());
    builder.Services.AddScoped<SharedProjectPortfolio>();
    builder.Services.AddScoped<SharedProjectRoster>();
    builder.Services.AddScoped<ISharedProjectAttachments, SharedProjectAttachments>();
    builder.Services.AddScoped<ScanSharedAttachment>(services => {
        var scanner = services.GetRequiredService<ISharedTransferScanner>();
        return (bytes, token) => SharedProjectUploads.ScanAsync(scanner, bytes, token);
    });
    builder.Services.AddScoped<SharedProjectFileAccess>();
    if (transferSettings.Enabled) {
        builder.Services.AddScoped<ISharedTransferSession>(services => services.GetRequiredService<SharedProjectWebSession>());
        builder.Services.AddScoped<SharedTransferInbox>();
        builder.Services.AddScoped<ITransferProviderHistory, TransferProviderHistory>();
        builder.Services.AddScoped<ReviewedProjectResources>();
        builder.Services.AddScoped<ReviewedProjectDrafts>();
        builder.Services.AddScoped<SharedTransferTickets>();
        builder.Services.AddScoped<ISharedTransferTargetCatalog, SharedTransferTargetCatalog>();
        builder.Services.AddScoped<ReviewedWorkflowDrafts>();
        builder.Services.AddScoped<ReviewedTemplateDrafts>();
        builder.Services.AddSingleton<SharedTransferUploadCapacity>();
        builder.Services.AddHostedService<TransferQuarantineMaintenance>();
    }
} else {
    builder.Services.AddCanDoItAllLocalOperatorUiAuthentication();
    builder.Services.AddPrivateConversations();
    builder.Services.AddPersonalConversationServices();
    builder.Services.AddScoped<IAccountUiPreferences>(services => services.GetRequiredService<UserUiPreferencesService>());
    if (transferSettings.Enabled) {
        builder.Services.AddScoped<ISharedProjectAttachments, SharedProjectAttachments>();
        builder.Services.AddSingleton<IShellNavigationContributor, PersonalTransferNavigation>();
        builder.Services.AddScoped<PersonalProjectSubmission>();
        builder.Services.AddScoped<PersonalWorkflowSubmission>();
        builder.Services.AddScoped<PersonalTemplateSubmission>();
    }
}
builder.Services.AddCanDoItAllLlmChatsUi();
builder.Services.AddCanDoItAllMermaid();
builder.Services.AddHttpClient<DevelopmentManagerClient>();
builder.Services.AddScoped<IWorkbenchStateStore, BrowserWorkspaceStateStore>();
builder.Services.AddScoped<BrowserProjectPendingSubmissionStore>();
builder.Services.AddScoped<IProjectPendingSubmissionStore>(services => services.GetRequiredService<BrowserProjectPendingSubmissionStore>());
builder.Services.AddScoped<IProjectPendingReferenceStore>(services => services.GetRequiredService<BrowserProjectPendingSubmissionStore>());
builder.Services.AddSingleton(new ProjectPendingStoreLimits(64, 16 * 1024 * 1024, 16, ProjectDefinitionLimits.VersionOneMaximum));
builder.Services.AddScoped<IProjectLifecyclePendingStore, BrowserProjectLifecyclePendingStore>();
builder.Services.AddScoped<CanDoItAll.AgentFramework.UI.Catalog.IAgentDecisionPolicyPendingStore, BrowserAgentDecisionPolicyPendingStore>();
builder.Services.AddSingleton(new ProjectLifecyclePendingStoreLimits(64, 2 * 1024 * 1024, 16));
builder.Services.AddScoped<TuningCoordinator>();
builder.Services.AddScoped<UserUiPreferencesState>();
builder.Services.AddScoped<IUserUiPreferencesState>(services => services.GetRequiredService<UserUiPreferencesState>());
builder.Services.AddScoped<AppToolbarState>();
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = webHostOptions.TrustedProxies.Length == 0 ? ForwardedHeaders.None :
        ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
    foreach (var proxy in webHostOptions.TrustedProxies) {
        options.KnownProxies.Add(System.Net.IPAddress.Parse(proxy));
    }
});
if (webHostOptions.AllowedOrigins.Length > 0) {
    if (webHostOptions.AllowedOrigins.Any(origin => !Uri.TryCreate(origin, UriKind.Absolute, out var uri) ||
        uri.Scheme is not ("http" or "https") || uri.GetLeftPart(UriPartial.Authority) != origin || origin.Contains('*'))) {
        throw new InvalidOperationException("WebHost:AllowedOrigins must contain exact HTTP(S) origins.");
    }
    builder.Services.AddCors(options => options.AddDefaultPolicy(policy => policy
        .WithOrigins(webHostOptions.AllowedOrigins).WithMethods("GET", "POST", "PUT", "PATCH", "DELETE", "OPTIONS")
        .WithHeaders("Authorization", "Content-Type", "If-Match", "Idempotency-Key", "Last-Event-ID")));
}

var app = builder.Build();
if (installedAdmission is not null) {
    InstalledApiListener.Attach(app, builder.Configuration);
    installedAdmission.Observe(app.Lifetime);
}

app.Use(async (context, next) =>
{
    context.Items[DevelopmentEndpointAccess.OriginalRemoteIpItemKey] =
        context.Connection.RemoteIpAddress;
    await next();
});

app.UseForwardedHeaders();

if (!app.Environment.IsDevelopment())
{
    if (sharedHosting) {
        app.UseExceptionHandler(branch => branch.Run(context => Results.Problem().ExecuteAsync(context)));
    } else {
        app.UseWhen(InstalledApiListener.IsOperatorRequest, branch =>
            branch.UseExceptionHandler("/Error", createScopeForErrors: true));
    }
    app.UseHsts();
}

if (!sharedHosting) {
    app.UseWhen(InstalledApiListener.IsOperatorRequest, branch =>
        branch.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true));
}
app.UseMiddleware<ApiTransportMiddleware>();
if (webHostOptions.HttpsRedirectionEnabled) {
    app.UseHttpsRedirection();
}
app.UseRouting();
if (installedAdmission is not null) {
    app.Use(InstalledApiListener.ServeMappedEndpoint);
}
if (webHostOptions.AllowedOrigins.Length > 0) {
    app.UseCors();
}
var apiOptions = app.Services.GetRequiredService<IOptions<ApiAccessOptions>>().Value;
if (sharedHosting) {
    app.Use(SharedWebEndpoints.AdmitAsync);
}
if (apiOptions.Authorization.Enabled || sharedHosting)
{
    app.UseAuthentication();
    app.UseAuthorization();
}

if (!sharedHosting) {
    app.UseMiddleware<AccessContextReferenceMiddleware>();
} else if (hosting.EnableSharedProviderApi) {
    app.UseWhen(SharedWebEndpoints.IsProviderRequest, branch => branch.UseMiddleware<AccessContextReferenceMiddleware>());
}
app.UseAntiforgery();
if (sharedHosting) {
    app.MapStaticAssets().WithMetadata(new SharedWebEndpoints.PublishedAsset());
    app.MapSharedWeb(hosting.EnableSharedProviderApi);
} else {
    app.MapStaticAssets().ShortCircuit();
    if (transferSettings.Enabled) {
        app.MapPersonalSubmissions();
    }
    app.MapCanDoItAllManagedFiles();
    app.MapCanDoItAllApiDocumentation();
    if (app.Environment.IsDevelopment()) {
        app.MapDevelopmentDiagnosticsEndpoints();
    }
    app.MapProjectStructureAgentApi();
    app.MapCanDoItAllApi();
    app.MapRuntimeEndpoints();
    app.MapRazorComponents<App>()
        .AddAdditionalAssemblies(CanDoItAll.Web.Composition.ModuleAssemblies.All)
        .AddInteractiveServerRenderMode();
}
app.MapHealthChecks("/health");

await using (var scope = app.Services.CreateAsyncScope())
{
    var readiness = scope.ServiceProvider.GetRequiredService<IRuntimeReadinessService>();
    readiness.MarkStarting(app.Environment.EnvironmentName, app.Urls.Count > 0 ? app.Urls : ["https://localhost"]);

    if (installedAdmission is null) {
        var bootstrapper = scope.ServiceProvider.GetRequiredService<IAppDatabaseBootstrapper>();
        await bootstrapper.EnsureCurrentProfileReadyAsync();
        if (sharedHosting) {
            var active = scope.ServiceProvider.GetRequiredService<IDatabaseProfileRuntimeAccessor>().ResolveCurrentProfile();
            await InstalledProductOnboarding.InitializeEmptyUsageIndexAsync(active, app.Lifetime.ApplicationStopping);
        }
    } else {
        var profile = scope.ServiceProvider.GetRequiredService<IDatabaseProfileRuntimeAccessor>().ResolveCurrentProfile();
        await scope.ServiceProvider.GetRequiredService<DatasetActivationCoordinator>().VerifyExistingAsync(profile, CancellationToken.None);
        foreach (var initializer in scope.ServiceProvider.GetServices<IProviderRuntimeProfileSnapshotInitializer>()) {
            await initializer.InitializeAsync(CancellationToken.None);
        }
    }
    await ApiAuthorityReadiness.PrepareAsync(scope.ServiceProvider);

    readiness.MarkReady(app.Environment.EnvironmentName, urls: app.Urls.Count > 0 ? app.Urls : ["https://localhost"]);
}

app.Run();

/// <summary>
/// Request of the development-only operation <c>POST /_dev/database/profiles/postgresql</c>: connection settings of a
/// local PostgreSQL database for a new database profile, and whether to activate it. Every member may be null or
/// omitted except <c>databaseName</c> and <c>username</c>; text values are trimmed.
/// </summary>
/// <param name="DisplayName">
/// Display name of the new profile. Null or blank means <c>PostgreSQL {databaseName}</c>.
/// </param>
/// <param name="Host">PostgreSQL server host name or address. Null or blank means <c>127.0.0.1</c>.</param>
/// <param name="Port">PostgreSQL server TCP port. Null, zero or negative means 5432.</param>
/// <param name="DatabaseName">
/// Name of the application database; it is created when it does not exist and reused when it does. Required: null
/// or blank is rejected with HTTP 400.
/// </param>
/// <param name="Username">PostgreSQL user name. Required: null or blank is rejected with HTTP 400.</param>
/// <param name="Password">
/// PostgreSQL password, stored with the profile. Null means an empty password. Use only local development
/// credentials.
/// </param>
/// <param name="AdminDatabaseName">
/// Maintenance database used to create the application database. Null or blank means <c>postgres</c>.
/// </param>
/// <param name="TrustServerCertificate">
/// True accepts the server's TLS certificate without validation. Null means false.
/// </param>
/// <param name="WorkspaceRoot">
/// Workspace directory of the profile on this host; a relative path is resolved against the host's content root.
/// Null or blank means the host's default workspace root.
/// </param>
/// <param name="Activate">
/// False saves the profile without switching to it. Null or true switches the host to the new profile.
/// </param>
internal sealed record PostgreSqlDevDatabaseProfileRequest(
    string? DisplayName,
    string? Host,
    int? Port,
    string? DatabaseName,
    string? Username,
    string? Password,
    string? AdminDatabaseName,
    bool? TrustServerCertificate,
    string? WorkspaceRoot,
    bool? Activate);

public partial class Program;
