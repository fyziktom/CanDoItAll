using System.Text;
using CanDoItAll.Infrastructure.Storage;
using System.Text.Json;
using System.Text.Json.Serialization;
using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Llm.Abstractions;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Workflows.Abstractions;
using CanDoItAll.FileTools.Integration;
using CanDoItAll.Modules.Workspace.ApiAccess;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.Processes.Projections;
using CanDoItAll.SharedKernel;
using CanDoItAll.SharedProviders.Abstractions;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Conversations;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Definitions;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Operations;
using CanDoItAll.Web.Infrastructure;
using CanDoItAll.Web.Api.Streaming;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Tokens;

namespace CanDoItAll.Web.Api;

public static class ApiServiceCollectionExtensions
{
    public static IServiceCollection AddCanDoItAllApi(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var configuredOptions = configuration
            .GetSection(ApiAccessOptions.SectionName)
            .Get<ApiAccessOptions>() ?? new ApiAccessOptions();
        var validationErrors = ApiAccessOptions.Validate(configuredOptions);
        if (validationErrors.Count > 0)
        {
            throw new InvalidOperationException(string.Join(" ", validationErrors));
        }

        services.AddOptions<ApiAccessOptions>()
            .BindConfiguration(ApiAccessOptions.SectionName)
            .Validate(options => ApiAccessOptions.Validate(options).Count == 0, "API configuration is invalid.")
            .ValidateOnStart();
        services.TryAddSingleton<IApiTokenService, ApiTokenService>();
        services.TryAddSingleton<ApiPasswordService>();
        services.TryAddSingleton<ApiSessionService>();
        services.TryAddSingleton<CanDoItAll.Infrastructure.ControlPlane.IUserUiPreferencesStore,
            CanDoItAll.Infrastructure.ControlPlane.FileUserUiPreferencesStore>();
        services.TryAddScoped<UserUiPreferencesService>();
        services.TryAddSingleton<ApiLoginThrottle>();
        services.TryAddSingleton<VoiceRealtimeSessions>();
        services.TryAddScoped<ApiUserAdministrationService>();
        services.Replace(ServiceDescriptor.Scoped<IApiTokenAdministrationAccess, WebApiTokenAdministrationAccess>());
        services.TryAddScoped<ApiTokenAdministrationService>();
        services.TryAddScoped<MemoryProviderApiService>();
        services.TryAddScoped<WebCurrentPrincipalResolver>();
        services.TryAddScoped<CanDoItAll.AgentFramework.Llm.SimpleChats.Ports.ILlmChatExecutionAuthority, WebLlmChatExecutionAuthority>();
        services.TryAddSingleton<PromptFirewallApiGate>();
        services.Replace(ServiceDescriptor.Scoped<CanDoItAll.Modules.Prompts.IPromptFirewallApiWindow, WebPromptPolicyAccess>());
        services.Replace(ServiceDescriptor.Scoped<CanDoItAll.Modules.Prompts.IPromptTestSuiteAccess, WebPromptTestSuiteAccess>());
        services.TryAddScoped<CanDoItAll.Modules.Prompts.IPromptAuditIdentity, WebPromptAuditIdentity>();
        services.TryAddScoped<CanDoItAll.Modules.Prompts.IPromptExperimentInvoker, WebPromptExperimentInvoker>();
        services.Replace(ServiceDescriptor.Scoped<CanDoItAll.Modules.Prompts.IPromptPolicyAccess, WebPromptPolicyAccess>());
        services.TryAddScoped<CanDoItAll.Modules.Prompts.IPromptDecisionProbe, WebPromptDecisionProbe>();
        services.AddScoped<IAgentChatOwnerProvider, WebAgentChatOwnerProvider>();
        services.TryAddScoped<ProjectDefinitionHttpAccess>();
        services.TryAddScoped<ProcessPlanningReviewHttpAccess>();
        services.TryAddScoped<ProcessCancellationHttpAccess>();
        services.TryAddScoped<ProviderModelMaintenanceHttpAccess>();
        services.TryAddScoped<CanDoItAll.Modules.Processes.IProcessCancellationClient, WebProcessCancellationClient>();
        services.TryAddScoped<IStoragePlacementRecoveryAccess, WebStoragePlacementRecoveryAccess>();
        services.TryAddScoped<StoragePlacementRecoveryService>();
        services.TryAddScoped<IStoragePlacementRecovery>(provider => provider.GetRequiredService<StoragePlacementRecoveryService>());
        services.AddScoped<ProjectWorkflowAssetContinuationService>();
        services.TryAddScoped<IStoragePlacementOwnerContinuation, StoragePlacementOwnerContinuationService>();
        services.TryAddSingleton(
            typeof(ProfileBoundedReplayEventStream<>),
            typeof(ProfileBoundedReplayEventStream<>));
        services.ConfigureAgentApiJson();
        services.ConfigureLlmChatApiJson();
        services.ConfigureHttpJsonOptions(options => options.SerializerOptions.Converters.Add(new ProjectOperationEpochHttpJsonConverter()));
        services.AddOpenApi(options =>
        {
            options.CreateSchemaReferenceId = WorkspaceSettingsOpenApiContract.CreateSchemaReferenceId;
            options.AddOperationTransformer(ApiAccessOpenApiContract.TransformOperationAsync);
            options.AddOperationTransformer(ApiEndpointDocumentation.TransformAsync);
            options.AddSchemaTransformer(ApiAccessOpenApiContract.TransformSchemaAsync);
            options.AddSchemaTransformer(new OpenApiNullableTypeDescriptions());
            options.AddSchemaTransformer(OpenApiAttributeDescriptions.TransformAsync);
            options.AddSchemaTransformer(SharedProviderOpenApiSchemas.TransformSchemaAsync);
            options.AddSchemaTransformer(ProjectOperationEpochHttpContract.TransformSchemaAsync);
            options.AddSchemaTransformer(AgentHistoricalReceiptOpenApiContract.TransformSchemaAsync);
            options.AddSchemaTransformer(AgentDecisionPolicyOpenApiContract.TransformSchemaAsync);
            options.AddSchemaTransformer(ProjectDefinitionOperationOpenApiSchemas.TransformSchemaAsync);
            options.AddSchemaTransformer(WorkspaceSettingsOpenApiContract.TransformSchemaAsync);
            options.AddSchemaTransformer(ProcessLaunchDecisionOpenApiContract.TransformSchemaAsync);
            options.AddSchemaTransformer(OpenApiExternalSchemaDescriptions.TransformAsync);
            options.AddSchemaTransformer(OpenApiContractDescriptions.TransformSchemaAsync);
            options.AddOperationTransformer(
                ProjectStructureHttpJsonContract.TransformOpenApiOperationAsync);
            options.AddOperationTransformer(
                WorkflowExternalResponseOpenApiContract.TransformOperationAsync);
            options.AddOperationTransformer(
                SharedProviderCatalogOpenApiContract.TransformOperationAsync);
            options.AddOperationTransformer(
                SharedProviderInferenceOpenApiContract.TransformOperationAsync);
            options.AddOperationTransformer(OpenApiFormParameterDescriptions.TransformOperationAsync);
            options.AddOperationTransformer(ProjectOperationEpochHttpContract.TransformOperationAsync);
            options.AddOperationTransformer(ProjectDefinitionOpenApiOperations.TransformAsync);
            options.AddOperationTransformer(WorkspaceSettingsOpenApiContract.TransformOperationAsync);
            options.AddOperationTransformer(OpenApiDuplicateParameters.TransformOperationAsync);
            options.AddDocumentTransformer(OpenApiDiscriminatorDescriptions.TransformDocumentAsync);
            options.AddDocumentTransformer(OpenApiAttributeDescriptions.TransformDocumentAsync);
            options.AddDocumentTransformer(OpenApiContractDescriptions.TransformDocumentAsync);
            options.AddDocumentTransformer(OpenApiDescriptionText.TransformDocumentAsync);
        });
        services.AddAuthorization(options =>
        {
            foreach (var scope in ApiScopeCatalog.All.Where(scope => scope.UserSelectable)) {
                options.AddPolicy(scope.Name, policy => {
                    policy.RequireAuthenticatedUser();
                    policy.RequireAssertion(context => ConversationApi.IsScope(scope.Name)
                        ? context.Resource is HttpContext http && ConversationApi.Allowed(http, scope.Name)
                        : ApiAuthorizationPolicies.HasApiOrSpecificScope(context.User, scope.Name));
                });
            }
            options.AddPolicy(ApiAuthorizationPolicies.UserSession, policy => {
                policy.RequireAuthenticatedUser();
                policy.RequireAssertion(context => context.Resource is HttpContext http &&
                    http.Features.Get<ValidatedApiCredential>()?.Session is not null);
            });
            options.AddPolicy(ApiAccessScopeNames.ManagePromptFirewall, policy => {
                policy.RequireAuthenticatedUser();
                policy.RequireAssertion(context => context.Resource is HttpContext http &&
                    http.RequestServices.GetRequiredService<PromptFirewallApiGate>().Admit(http));
            });
            options.AddPolicy(ApiAuthorizationPolicies.ManageAccess, policy => {
                policy.RequireAuthenticatedUser();
                policy.RequireAssertion(context => configuredOptions.AccessManagement.Enabled && context.Resource is HttpContext http &&
                    http.Features.Get<ValidatedApiCredential>() is { Kind: CanDoItAll.Infrastructure.ControlPlane.ApiCredentialKind.AdministratorSession, Session.IsAdministrator: true });
            });
            options.AddPolicy(ApiAuthorizationPolicies.GeneralApi, policy => {
                policy.RequireAuthenticatedUser();
                policy.RequireAssertion(context => ApiAuthorizationPolicies.HasScope(context.User, ApiAccessScopeNames.Api));
            });
            options.AddPolicy(ApiAuthorizationPolicies.ReadStoragePlacementRecovery, policy => {
                policy.RequireAuthenticatedUser();
                policy.RequireAssertion(context => ApiAuthorizationPolicies.HasScope(context.User, ApiAccessScopeNames.ReadStoragePlacementRecovery));
            });
            options.AddPolicy(ApiAuthorizationPolicies.ReconcileStoragePlacement, policy => {
                policy.RequireAuthenticatedUser();
                policy.RequireAssertion(context => ApiAuthorizationPolicies.HasScope(context.User, ApiAccessScopeNames.ReconcileStoragePlacement));
            });
            options.AddPolicy(ApiAuthorizationPolicies.VerifyStorageExternalTermination, policy => {
                policy.RequireAuthenticatedUser();
                policy.RequireAssertion(context => ApiAuthorizationPolicies.HasScope(context.User, ApiAccessScopeNames.VerifyStorageExternalTermination));
            });
            options.AddPolicy(ApiAuthorizationPolicies.IssueTokens, policy =>
            {
                policy.RequireAuthenticatedUser();
                policy.RequireAssertion(context =>
                    ApiAuthorizationPolicies.HasScope(
                        context.User,
                        ApiAccessScopeNames.IssueTokens));
            });
            options.AddPolicy(ApiAuthorizationPolicies.ReadMemoryProviders, policy =>
            {
                policy.RequireAuthenticatedUser();
                policy.RequireAssertion(context =>
                    ApiAuthorizationPolicies.HasApiOrSpecificScope(
                        context.User,
                        ApiAccessScopeNames.ReadMemoryProviders));
            });
            options.AddPolicy(ApiAuthorizationPolicies.WriteMemoryProviders, policy =>
            {
                policy.RequireAuthenticatedUser();
                policy.RequireAssertion(context =>
                    ApiAuthorizationPolicies.HasApiOrSpecificScope(
                        context.User,
                        ApiAccessScopeNames.WriteMemoryProviders));
            });
            options.AddPolicy(ApiAuthorizationPolicies.QueryMemoryProviders, policy =>
            {
                policy.RequireAuthenticatedUser();
                policy.RequireAssertion(context =>
                    ApiAuthorizationPolicies.HasApiOrSpecificScope(
                        context.User,
                        ApiAccessScopeNames.QueryMemoryProviders));
            });
            options.AddPolicy(ApiAuthorizationPolicies.ReadSharedProviderCatalog, policy =>
            {
                policy.RequireAuthenticatedUser();
                policy.RequireAssertion(context =>
                    ApiAuthorizationPolicies.HasApiOrSpecificScope(
                        context.User,
                        ApiAccessScopeNames.ReadSharedProviderCatalog));
            });
            AddExactScopePolicy(options, ApiAuthorizationPolicies.ReadSharedProviderServices, ApiAccessScopeNames.ReadSharedProviderCatalog);
            AddExactScopePolicy(options, ApiAuthorizationPolicies.InvokeSharedProviderServices, ApiAccessScopeNames.InvokeSharedProviderServices);
            AddExactScopePolicy(options, ApiAuthorizationPolicies.ReadSharedAgentTemplates, ApiAccessScopeNames.ReadSharedAgentTemplates);
            AddExactScopePolicy(options, ApiAuthorizationPolicies.ReadSharedSimpleChats, ApiAccessScopeNames.ReadSharedSimpleChats);
            AddExactScopePolicy(options, ApiAuthorizationPolicies.ReadSharedWorkflows, ApiAccessScopeNames.ReadSharedWorkflows);
            options.AddPolicy(ApiAuthorizationPolicies.InvokeSharedProviders, policy =>
            {
                policy.RequireAuthenticatedUser();
                policy.RequireAssertion(context =>
                    ApiAuthorizationPolicies.HasApiOrSpecificScope(
                        context.User,
                        ApiAccessScopeNames.InvokeSharedProviders));
            });
            options.AddPolicy(ApiAuthorizationPolicies.WriteProjectStructure, policy =>
            {
                policy.RequireAuthenticatedUser();
                policy.RequireAssertion(context =>
                    ApiAuthorizationPolicies.HasApiOrSpecificScope(
                        context.User,
                        ApiAccessScopeNames.WriteProjectStructure));
            });
            AddExactScopePolicy(
                options,
                ApiAuthorizationPolicies.ReadLlmChats,
                ApiAccessScopeNames.ReadLlmChats);
            AddExactScopePolicy(
                options,
                ApiAuthorizationPolicies.ManageLlmChats,
                ApiAccessScopeNames.ManageLlmChats);
            AddExactScopePolicy(
                options,
                ApiAuthorizationPolicies.ExecuteLlmChats,
                ApiAccessScopeNames.ExecuteLlmChats);
            AddExactScopePolicy(
                options,
                ApiAuthorizationPolicies.RespondWorkflows,
                ApiAccessScopeNames.RespondWorkflows);
            AddExactScopePolicy(options, ApiAuthorizationPolicies.ReadProviderHistory, ApiAccessScopeNames.ReadProviderHistory);
            AddExactScopePolicy(options, ApiAuthorizationPolicies.ReadProviderHistoryContent, ApiAccessScopeNames.ReadProviderHistoryContent);
            AddExactScopePolicy(options, ApiAuthorizationPolicies.ManageProviderHistory, ApiAccessScopeNames.ManageProviderHistory);
        });
        services.AddHttpContextAccessor();
        services.AddScoped<WebHistoryPrincipalResolver>();
        services.Replace(ServiceDescriptor.Scoped<CanDoItAll.AgentFramework.ProviderHistory.IProviderHistoryAccess, WebProviderHistoryAccess>());
        services.TryAddScoped<AccessContextReferenceState>();
        services.TryAddScoped<IAccessContextReferenceAccessor>(serviceProvider =>
            serviceProvider.GetRequiredService<AccessContextReferenceState>());
        services.TryAddScoped<WorkflowExternalResponseApiActorResolver>();
        services.Replace(ServiceDescriptor.Singleton<IWorkflowEventSink, WorkflowApiEventSink>());
        services.TryAddScoped<ProcessRuntimeProjectionProjector>();
        services.Replace(ServiceDescriptor.Scoped<IProcessRuntimeProjector>(serviceProvider =>
            new ApiNotifyingProcessRuntimeProjector(
                serviceProvider.GetRequiredService<ProcessRuntimeProjectionProjector>(),
                serviceProvider.GetRequiredService<ProfileBoundedReplayEventStream<ProcessApiRunEvent>>(),
                serviceProvider.GetRequiredService<ILogger<ApiNotifyingProcessRuntimeProjector>>(),
                serviceProvider.GetRequiredService<ProjectStructureProcessChanges>().PublishAsync)));
        services.TryAddScoped<IAgentRecruitingTargetResolver, WorkspaceAgentRecruitingTargetResolver>();
        services.TryAddScoped<
            IInteractiveAccessPrincipalProvider,
            AnonymousInteractiveAccessPrincipalProvider>();
        services.Replace(ServiceDescriptor.Scoped<IFileAccessContextProvider, HttpFileAccessContextProvider>());
        services.Replace(ServiceDescriptor.Singleton<IFileAccessPolicy, WebFileAccessPolicy>());

        if (!configuredOptions.Authorization.Enabled)
        {
            return services;
        }

        var signingKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(configuredOptions.Authorization.SigningKey));
        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(options =>
            {
                options.RequireHttpsMetadata = false;
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidIssuer = configuredOptions.Authorization.Issuer,
                    ValidateAudience = true,
                    ValidAudience = configuredOptions.Authorization.Audience,
                    ValidateIssuerSigningKey = true,
                    ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
                    RequireSignedTokens = true,
                    RequireExpirationTime = true,
                    IssuerSigningKey = signingKey,
                    ValidateLifetime = true,
                    ClockSkew = TimeSpan.FromSeconds(30)
                };
                options.Events = new JwtBearerEvents
                {
                    OnTokenValidated = ApiManagedTokenValidation.ValidateAsync,
                    OnChallenge = context =>
                    {
                        context.HandleResponse();
                        context.Response.Headers.WWWAuthenticate = "Bearer";
                        return SharedProviderApiResponseWriter.WriteAuthorizationErrorAsync(
                            context.HttpContext,
                            StatusCodes.Status401Unauthorized);
                    },
                    OnForbidden = context => SharedProviderApiResponseWriter.WriteAuthorizationErrorAsync(
                        context.HttpContext,
                        StatusCodes.Status403Forbidden)
                };
            });

        return services;
    }

    private static void AddExactScopePolicy(
        AuthorizationOptions options,
        string policyName,
        string scopeName)
    {
        options.AddPolicy(policyName, policy =>
        {
            policy.RequireAuthenticatedUser();
            policy.RequireAssertion(context =>
                ApiAuthorizationPolicies.HasScope(context.User, scopeName));
        });
    }

    internal static IServiceCollection ConfigureAgentApiJson(
        this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.ConfigureHttpJsonOptions(options =>
            options.SerializerOptions.Converters.Add(
                new JsonStringEnumConverter<AgentProviderFailureCategory>(
                    JsonNamingPolicy.CamelCase,
                    allowIntegerValues: false)));
        return services;
    }

    internal static IServiceCollection ConfigureLlmChatApiJson(
        this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.ConfigureHttpJsonOptions(options =>
        {
            options.SerializerOptions.Converters.Add(
                new JsonStringEnumConverter<LlmChatDefinitionStatus>(JsonNamingPolicy.CamelCase, allowIntegerValues: false));
            options.SerializerOptions.Converters.Add(
                new JsonStringEnumConverter<LlmChatConversationStatus>(JsonNamingPolicy.CamelCase, allowIntegerValues: false));
            options.SerializerOptions.Converters.Add(
                new JsonStringEnumConverter<LlmChatConversationOrigin>(JsonNamingPolicy.CamelCase, allowIntegerValues: false));
            options.SerializerOptions.Converters.Add(
                new JsonStringEnumConverter<LlmMessageRole>(JsonNamingPolicy.CamelCase, allowIntegerValues: false));
            options.SerializerOptions.Converters.Add(
                new JsonStringEnumConverter<LlmChatOperationStatus>(JsonNamingPolicy.CamelCase, allowIntegerValues: false));
        });
        return services;
    }

}
