using CanDoItAll.AppComponents.Navigation;
using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Infrastructure.Configuration;
using CanDoItAll.Infrastructure.Persistence;
using CanDoItAll.FileTools.Integration;
using CanDoItAll.AgentFramework.Core;
using CanDoItAll.Agents.SimpleChats;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Persistence;
using CanDoItAll.AgentFramework.ProviderHistory.Persistence;
using CanDoItAll.AgentFramework.Providers;
using CanDoItAll.Composition.Memory;
using CanDoItAll.Modules.AgentFramework;
using CanDoItAll.Modules.AgentFramework.ProviderManagement;
using CanDoItAll.Modules.Collaboration;
using CanDoItAll.Modules.CrmHr;
using CanDoItAll.AgentFramework.Llm.SimpleChats;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Application;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Persistence;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Runtime;
using CanDoItAll.Modules.Plugins;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.Processes;
using CanDoItAll.Modules.Prompts;
using CanDoItAll.Modules.Prompts.Components;
using CanDoItAll.Modules.Resources;
using CanDoItAll.Modules.SchedulerPlanner;
using CanDoItAll.Modules.Security;
using CanDoItAll.Modules.TestLab;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.Modules.Workspace;
using CanDoItAll.Modules.Workspace.ApiAccess;
using CanDoItAll.Modules.Workspace.Pages;
using CanDoItAll.Processes.Drivers.Abstractions;
using CanDoItAll.Processes.Application;
using CanDoItAll.Processes.Runtime;
using CanDoItAll.AgentFramework.Workflows.Abstractions;
using CanDoItAll.SharedProviders.Http;
using CanDoItAll.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CanDoItAll.Composition;

public static class RuntimeHostServiceCollectionExtensions
{
    public static void AddWorkspaceHostingOptions(this IServiceCollection services, IConfiguration configuration) {
        services.AddOptions<WorkspaceHostingOptions>().Bind(configuration.GetSection(WorkspaceHostingOptions.SectionName))
            .Validate(options => options.IsValid(), "Shared hosting requires explicit instance and profile identities.").ValidateOnStart();
    }

    public static IServiceCollection AddCanDoItAllRuntimeModules(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment,
        string? contentRootPath = null)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);

        services.Configure<ProviderInitializationOptions>(configuration.GetSection(ProviderInitializationOptions.SectionName));

        services.AddAppNavigation();
        services.AddSecurityModule(configuration);
        services.AddSingleton<IProviderRuntimeProfileSnapshotInitializer, ProviderDispatchProfileInitializer>();
        services.AddAgentFrameworkProviderManagement();
        services.AddWorkspaceModule();
        services.AddScoped<IWorkspaceProviderCatalog, ProviderManagementWorkspaceProviderCatalog>();
        services.AddScoped<IDatabaseTransferHandler, WorkspaceDefaultProviderDatabaseTransferHandler>();
        services.AddSharedProviderHttpDescriptors();
        services.AddSharedProviderRuntimeAccessContextPropagation();
        services.TryAddSingleton<
            IProviderHttpClientSelector,
            SharedProviderRuntimeHttpClientSelector>();
        services.AddProjectsModule();
        services.AddFiniteOperationPools();
        services.AddHostedService<FiniteOperationMaintenance>();
        services.Configure<ProjectDefinitionOperationOptions>(configuration.GetSection(ProjectDefinitionOperationOptions.SectionName));
        services.AddWorkspaceHostingOptions(configuration);
        services.AddCanDoItAllMemory(configuration);
        services.AddWorkbenchModule(configuration);
        services.AddResourcesModule();
        services.AddPromptsModule();
        services.AddSingleton(new PromptFirewallPanel(builder => {
            builder.OpenComponent<PromptPolicyHost>(0);
            builder.CloseComponent();
        }));
        services.AddPluginsModule(configuration, contentRootPath);
        services.AddCanDoItAllGmailPlugin();
        services.AddCanDoItAllOffice365Plugin();
        services.AddProcessesModule(configuration);
        services.TryAddScoped<IAgentCatalogReadLeaseStore, CanonicalAgentCatalogLeaseSource>();
        services.TryAddScoped<IProcessProjectAdmissionPolicy, ProjectProcessAdmissionPolicy>();
        services.TryAddScoped<ProjectProcessLaunchTargetQuery>();
        services.TryAddScoped<ProjectProcessLaunchDeliveryService>();
        services.TryAddScoped<ProjectProcessLaunchAuthorityService>();
        services.TryAddScoped<IProcessLaunchAuthorityPolicy>(provider => provider.GetRequiredService<ProjectProcessLaunchAuthorityService>());
        services.TryAddScoped<IProcessLaunchOperatorAuthoritySource>(provider => provider.GetRequiredService<ProjectProcessLaunchAuthorityService>());
        services.TryAddScoped<IProcessSourceAuthorityObservationPolicy>(provider => provider.GetRequiredService<ProjectProcessLaunchAuthorityService>());
        services.TryAddScoped<ProjectProcessExecutionMutationService>();
        services.TryAddScoped<ProjectAgentNativeMutationService>();
        services.TryAddScoped<ProjectAgentSourceMutationAuthority>();
        services.TryAddScoped<IProjectCreationCompensationGuard, ProjectCreationCompensationGuard>();
        services.TryAddSingleton<ProjectProcessAssetProposalCodec>();
        services.TryAddScoped<ProjectProcessAssetToolAdmission>();
        services.AddScoped<IAgentToolReceiptReconciliationProvider>(provider => provider.GetRequiredService<ProjectProcessAssetToolAdmission>());
        services.TryAddScoped<IProcessToolLaunchAdmissionPolicy, ProjectProcessToolLaunchAdmissionPolicy>();
        services.TryAddSingleton<WorkflowProcessToolProposalCodec>();
        services.TryAddScoped<WorkflowProcessToolAdmission>();
        services.AddScoped<IAgentToolReceiptReconciliationProvider>(provider => provider.GetRequiredService<WorkflowProcessToolAdmission>());
        services.TryAddSingleton<ProjectStructureProcessProposalCodec>();
        services.TryAddScoped<ProjectStructureProcessToolAdmission>();
        services.AddScoped<IAgentToolReceiptReconciliationProvider>(provider => provider.GetRequiredService<ProjectStructureProcessToolAdmission>());
        services.TryAddScoped<ProjectDefinitionToolAdmission>();
        services.TryAddScoped<ProjectDefinitionToolReceiptRecovery>();
        services.AddScoped<IAgentToolReceiptReconciliationProvider, ProjectDefinitionToolReceiptRecovery>();
        services.TryAddScoped<ProjectLifecycleToolAdmission>();
        services.TryAddScoped<ProjectCreatedTargetProvenance>();
        services.TryAddScoped<ProjectLifecycleToolReceiptRecovery>();
        services.AddScoped<IAgentToolReceiptReconciliationProvider, ProjectLifecycleToolReceiptRecovery>();
        services.TryAddScoped<Func<AgentHistoricalCatalogBasis, AgentHistoricalReceiptReadParticipants>>(provider => {
            var original = provider.GetRequiredService<IProcessOriginalReceiptAuthorityReader>();
            var database = provider.GetRequiredService<ICanonicalRuntimeDatabase>();
            var generations = provider.GetRequiredService<IAgentExecutionProfileGenerationSource>();
            var admissions = provider.GetRequiredService<ProjectWriteAdmissionService>();
            var options = provider.GetRequiredService<IOptionsMonitor<ApiAccessOptions>>();
            var clock = provider.GetRequiredService<TimeProvider>();
            var receipts = provider.GetRequiredService<ProjectDefinitionReceiptReader>();
            var lifecycleReceipts = provider.GetRequiredService<ProjectLifecycleReceiptReader>();
            var planningReceipts = provider.GetRequiredService<ProjectTaskPlanReceiptReader>();
            var selectedProcessContracts = provider.GetServices<ProcessDecisionExecutionRegistration>().ToArray();
            var lifecycleCodec = provider.GetRequiredService<IProjectLifecycleRecoveryCodec>();
            var createdTargets = provider.GetRequiredService<ProjectCreatedTargetProvenance>();
            return basis => {
                var processRead = new ProjectProcessHistoricalReadAuthority(original, database, generations, basis, admissions, options, clock);
                var definitions = new ProjectDefinitionHistoricalReceiptRecovery(basis, processRead, admissions, receipts, createdTargets);
                return new AgentHistoricalReceiptReadParticipants(
                    [new ProcessHistoricalReceiptSourcePolicy(original, database, generations, processRead, selectedProcessContracts)],
                    [definitions, new ProjectLifecycleHistoricalReceiptRecovery(definitions, createdTargets, lifecycleReceipts, lifecycleCodec),
                        new ProjectTaskPlanHistoricalReceiptRecovery(definitions, planningReceipts, processRead)]);
            };
        });
        services.TryAddScoped<Func<IAgentHistoricalReceiptReviewService>>(provider => () => provider.GetRequiredService<IAgentHistoricalReceiptReviewService>());
        services.TryAddScoped<IWorkflowScheduledSourceAuthorityPolicy, ProjectScheduledWorkflowSourceAuthorityPolicy>();
        services.AddTestLabModule();
        services.AddAgentFrameworkModule(configuration);
        services
            .AddOptions<LlmChatExecutionLeaseOptions>()
            .Bind(configuration.GetSection(LlmChatExecutionLeaseOptions.SectionName))
            .Validate(static options => IsValid(options.Validate), "LLM Chat dispatcher configuration is invalid.")
            .ValidateOnStart();
        services
            .AddOptions<LlmChatStreamingOptions>()
            .Bind(configuration.GetSection(LlmChatStreamingOptions.SectionName))
            .Validate(static options => IsValid(options.Validate), "LLM Chat streaming configuration is invalid.")
            .ValidateOnStart();
        services
            .AddOptions<LlmChatTransferOptions>()
            .Bind(configuration.GetSection(LlmChatTransferOptions.SectionName))
            .Validate(static options => IsValid(options.Validate), "LLM Chat transfer configuration is invalid.")
            .ValidateOnStart();
        services.AddSingleton(provider =>
            provider.GetRequiredService<IOptions<LlmChatExecutionLeaseOptions>>().Value);
        services.AddSingleton(provider =>
            provider.GetRequiredService<IOptions<LlmChatStreamingOptions>>().Value);
        services.AddSingleton(provider =>
            provider.GetRequiredService<IOptions<LlmChatTransferOptions>>().Value);
        services.TryAddSingleton<IAgentToolAdmissionVerifier, AgentToolAdmissionVerifier>();
        services.AddHrSimpleChatDefinitionTools();
        services.AddSimpleChatsApplication();
        services.AddSimpleChatsRuntime();
        services.AddLlmChatsPersistence();
        services.AddProviderHistoryPersistence();
        services.AddHostedService<LlmChatOperationDispatcherHostedService>();
        services.AddSchedulerPlannerModule(configuration);
        services.TryAddScoped<IScheduledModelReviewSource, ScheduledModelReviewSource>();
        services.AddCollaborationModule();
        services.AddCrmHrModule();
        services.AddSchedulerPlannerWorkflowInputOptionProviders();
        services.AddCanDoItAllFileToolsIntegration();
        services.AddRuntimeHostPlatformComposition(configuration, environment);
        return services;
    }

    private static bool IsValid(Action validate)
    {
        try
        {
            validate();
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    public static IServiceCollection AddRuntimeHostPlatformComposition(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);

        var profileOptions =
            configuration.GetSection(RuntimeHostProfileOptions.SectionName).Get<RuntimeHostProfileOptions>() ??
            new RuntimeHostProfileOptions();
        var secretVaultOptions =
            configuration.GetSection(SecretVaultOptions.SectionName).Get<SecretVaultOptions>() ??
            new SecretVaultOptions();
        ResolvedRuntimeHostProfile profile = RuntimeHostProfileResolver.Resolve(
            profileOptions,
            secretVaultOptions.UsageProfile,
            RuntimeHostFacts.DetectCurrent(environment.IsDevelopment()));

        services
            .AddOptions<RuntimeHostProfileOptions>()
            .Bind(configuration.GetSection(RuntimeHostProfileOptions.SectionName))
            .Validate(options => Enum.IsDefined(options.Profile), "Runtime host profile is invalid.")
            .ValidateOnStart();
        services.AddSingleton<ResolvedRuntimeHostProfile>(profile);
        services.PostConfigure<FileToolsDesktopLaunchOptions>(options =>
            options.HostProfileAllowsDesktop = profile.IsInteractive);
        services.AddSingleton<IRuntimeDeploymentSupportProvider, EmbeddedRuntimeDeploymentSupportProvider>();
        services.AddSingleton<IHostCapabilitySnapshotProvider, HostCapabilitySnapshotService>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<
            IProcessHostCapabilitySource,
            ApplicationProcessHostCapabilitySource>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<
            IProcessHostProfileSource,
            ApplicationProcessHostProfileSource>());
        services.AddHostedService<HostCapabilityStartupValidator>();
        services.AddHealthChecks()
            .AddCheck<HostCapabilityHealthCheck>("host-capabilities");
        return services;
    }

    public static IServiceCollection AddCanDoItAllRuntimeDatabaseSwitching(this IServiceCollection services)
    {
        services.AddSingleton<AppDatabaseBootstrapper>();
        services.AddSingleton<IAppDatabaseBootstrapper>(provider => provider.GetRequiredService<AppDatabaseBootstrapper>());
        services.AddSingleton<DatasetActivationCoordinator>();
        services.AddSingleton<IDatabaseSwitchCoordinator, DatabaseSwitchCoordinator>();
        return services;
    }
}

internal sealed class ProviderDispatchProfileInitializer(SharedProviderDispatchReservations reservations)
    : IProviderRuntimeProfileSnapshotInitializer {
    public Task InitializeAsync(CancellationToken cancellationToken = default) =>
        reservations.VerifyProfileAsync(cancellationToken);
}

public sealed class AppDatabaseBootstrapper(
    FiniteOperationReceiptMaintenance receiptMaintenance,
    IDatabaseProfileRuntimeAccessor profileAccessor,
    IDatabaseDriverRegistry driverRegistry,
    IProfileAppDbContextFactory dbContextFactory,
    EnvironmentSecretBootstrapService secretBootstrap,
    ProviderDefaultsBootstrapService providerBootstrap,
    WorkspaceDefaultsBootstrapService workspaceBootstrap,
    DatasetActivationCoordinator datasetActivation,
    IEnumerable<IProviderRuntimeProfileSnapshotInitializer>
        providerRuntimeProfileSnapshotInitializers,
    ILogger<AppDatabaseBootstrapper> logger,
    IOptions<ProviderInitializationOptions> providerInitialization) : IAppDatabaseBootstrapper
{
    private static readonly Guid ManagedDeliveryUnitPartyId = Guid.Parse("10BE49B1-EF4D-4A58-B9EA-B3F7D40F31A1");
    private static readonly Guid ManagedProductOwnerPartyId = Guid.Parse("A6BBAD2B-9D18-40EA-95B5-6D73C20C3078");
    private static readonly Guid ManagedDeliveryManagerPartyId = Guid.Parse("4B4718D5-4F86-4A6A-9BE7-3ACCA7E0F2AB");
    private static readonly Guid ManagedDeliveryUnitRoleId = Guid.Parse("1A8A7BB6-10B5-4D18-A91F-00F25E045DBF");
    private static readonly Guid ManagedProductOwnerRoleId = Guid.Parse("DBF3B8E6-77D2-49D5-924A-74CA8FFFBFD3");
    private static readonly Guid ManagedDeliveryManagerRoleId = Guid.Parse("2D9DF6AC-8B49-43EA-960E-8B912A758296");
    private static readonly Guid ManagedProductOwnerProfileId = Guid.Parse("61C29FAE-C560-4C2D-993E-BE842FD635FB");
    private static readonly Guid ManagedDeliveryManagerProfileId = Guid.Parse("E0EBEC09-C37B-4F42-9FA4-1B2DDAC20572");
    public async Task EnsureCurrentProfileReadyAsync(
        CancellationToken cancellationToken = default)
    {
        await EnsureProfileReadyAsync(
            profileAccessor.ResolveCurrentProfile(),
            cancellationToken);
        foreach (var initializer in
                 providerRuntimeProfileSnapshotInitializers)
        {
            await initializer.InitializeAsync(cancellationToken);
        }
    }

    public async Task EnsureProfileReadyAsync(ResolvedDatabaseProfile profile, CancellationToken cancellationToken = default)
    {
        if (profile.Profile.ProviderKind == DatabaseProviderKind.PostgreSql) {
            _ = datasetActivation.HostingFor(profile);
        }
        await driverRegistry.Resolve(profile.Profile.ProviderKind).EnsureDatabaseAsync(profile, cancellationToken);
        await PrepareExistingProfileAsync(profile, cancellationToken);
    }

    public async Task PrepareExistingProfileAsync(ResolvedDatabaseProfile profile, CancellationToken cancellationToken) {
        ArgumentNullException.ThrowIfNull(receiptMaintenance);
        logger.LogInformation(
            "Ensuring runtime database profile {ProfileId} ({DisplayName}) is ready. Provider={ProviderKind}, Source={SourceKind}.",
            profile.Profile.Id,
            profile.Profile.DisplayName,
            profile.Profile.ProviderKind,
            profile.Profile.SourceKind);

        await using var dbContext = await dbContextFactory.CreateDbContextForProfileAsync(profile, cancellationToken);
        if (!dbContext.Database.IsRelational())
        {
            logger.LogInformation(
                "Ensuring non-relational database profile {ProfileId} is created.",
                profile.Profile.Id);
            await dbContext.Database.EnsureCreatedAsync(cancellationToken);
            logger.LogInformation(
                "Ensuring agent provider bootstrap for non-relational profile {ProfileId}.",
                profile.Profile.Id);
            await EnsureAgentProviderBootstrapAsync(
                profile,
                cancellationToken);
            logger.LogInformation(
                "Non-relational database profile {ProfileId} is ready.",
                profile.Profile.Id);
            return;
        }

        await dbContext.Database.OpenConnectionAsync(cancellationToken);
        logger.LogInformation(
            "Applying EF migrations for profile {ProfileId}.",
            profile.Profile.Id);
        await datasetActivation.EnsureReadyAsync(profile, dbContext, cancellationToken);
        logger.LogInformation(
            "Ensuring CRM/HR schema for profile {ProfileId}.",
            profile.Profile.Id);
        var crmOptions = new DbContextOptionsBuilder<CrmHrDbContext>();
        AppDbContextOptionsConfigurator.Configure(crmOptions, profile);
        await using (var crm = new CrmHrDbContext(crmOptions.Options)) {
            await CrmHrSchemaInitializer.EnsureAsync(crm, cancellationToken);
        }
        logger.LogInformation(
            "Ensuring agent provider bootstrap for profile {ProfileId}.",
            profile.Profile.Id);
        await EnsureAgentProviderBootstrapAsync(profile, cancellationToken);
        logger.LogInformation(
            "Runtime database profile {ProfileId} is ready.",
            profile.Profile.Id);
    }

    private async Task EnsureAgentProviderBootstrapAsync(
        ResolvedDatabaseProfile profile,
        CancellationToken cancellationToken) {
        if (!providerInitialization.Value.SeedDefaults) {
            logger.LogInformation("Default provider seeding is disabled for profile {ProfileId}; explicit provider configuration is required.", profile.Profile.Id);
            return;
        }

        var timestamp = DateTimeOffset.UtcNow;
        var secretId = await secretBootstrap.EnsureOpenAiEnvironmentSecretAsync(profile, cancellationToken);
        var providers = await providerBootstrap.PrepareAsync(profile, secretId, cancellationToken);
        Exception? primary = null;
        try {
            using var participation = providers.EnterTransaction();
            var workspaceChanged = await workspaceBootstrap.EnsureAsync(profile, providers.Transactions,
                providers.NewWorkspaceDefaultProviderId, providers.MatchedProviderId,
                providers.ProviderExistsAsync, timestamp, cancellationToken);
            if (await providers.CommitAsync(workspaceChanged, cancellationToken)) {
                logger.LogInformation("Seeded OpenAI provider bootstrap for profile {ProfileId}.", profile.Profile.Id);
            }
        } catch (Exception exception) {
            primary = exception;
            if (providers.IsCommitted) {
                throw new ProviderDefaultsBootstrapCleanupException(committed: true, exception);
            }
            throw;
        } finally {
            try {
                await providers.DisposeAsync();
            } catch (Exception cleanup) when (primary is not null) {
                throw new ProviderDefaultsBootstrapCleanupException(providers.IsCommitted, new AggregateException(primary, cleanup));
            }
        }
    }

}

public sealed class DatabaseSwitchCoordinator(
    IDatabaseProfileRuntimeAccessor profileAccessor,
    IDatabaseProfileService profileService,
    IAppDatabaseBootstrapper bootstrapper,
    ILogger<DatabaseSwitchCoordinator> logger) : IDatabaseSwitchCoordinator
{
    public async Task<Result<DatabaseSwitchResult>> SwitchAsync(Guid targetProfileId, CancellationToken cancellationToken = default)
    {
        var currentProfile = profileAccessor.ResolveCurrentProfile();
        if (currentProfile.Profile.Runtime.LockedByRuntimeOverride)
        {
            return Result<DatabaseSwitchResult>.Failure(
                Error.Failure("Runtime override is active. Database switching is disabled."));
        }

        if (currentProfile.Profile.Id == targetProfileId)
        {
            return Result<DatabaseSwitchResult>.Success(new DatabaseSwitchResult(
                currentProfile.Profile.Id,
                currentProfile.Profile.Id,
                0,
                Environment.ProcessId)
            {
                RuntimeProfileId = currentProfile.Profile.Id,
                PendingRestartProfileId = null,
                RequiresRestart = false,
                RuntimeChangedInProcess = false,
                Message = "The selected database profile is already the canonical runtime profile for this process."
            });
        }

        ResolvedDatabaseProfile targetProfile;
        try
        {
            targetProfile = profileAccessor.ResolveProfile(targetProfileId);
        }
        catch (Exception ex)
        {
            return Result<DatabaseSwitchResult>.Failure(Error.Failure(ex.Message));
        }

        try
        {
            await bootstrapper.EnsureProfileReadyAsync(targetProfile, cancellationToken);

            var activationResult = await profileService.ActivateAsync(targetProfileId, cancellationToken);
            if (activationResult.IsFailure)
            {
                return Result<DatabaseSwitchResult>.Failure(activationResult.Errors);
            }

            logger.LogInformation(
                "Persisted database profile activation from runtime profile {RuntimeProfileId} to pending restart profile {PendingRestartProfileId}. RestartRequired={RestartRequired}.",
                currentProfile.Profile.Id,
                targetProfile.Profile.Id,
                true);

            return Result<DatabaseSwitchResult>.Success(new DatabaseSwitchResult(
                currentProfile.Profile.Id,
                targetProfile.Profile.Id,
                0,
                Environment.ProcessId)
            {
                RuntimeProfileId = currentProfile.Profile.Id,
                PendingRestartProfileId = targetProfile.Profile.Id,
                RequiresRestart = true,
                RuntimeChangedInProcess = false,
                Message = "Database profile activation was saved. Restart the process to make it the canonical runtime database."
            });
        }
        catch (Exception ex)
        {
            logger.LogError(
                ex,
                "Database activation from {PreviousProfileId} to {TargetProfileId} failed.",
                currentProfile.Profile.Id,
                targetProfileId);

            return Result<DatabaseSwitchResult>.Failure(
                Error.Failure($"Database activation failed: {ex.Message}"));
        }
    }
}
