using Bunit;
using CanDoItAll.Components.BaseLib;
using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Modules.AgentFramework;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.Projects.Pages.Components;
using CanDoItAll.SharedKernel;
using CanDoItAll.Web.Api;
using CanDoItAll.Web.Infrastructure;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;
using CanDoItAll.Tests.Support;

namespace CanDoItAll.Tests.Components;

internal sealed class ComponentTestHarness : IAsyncDisposable
{
    private readonly bool _ownsTestEnvironment;
    private readonly TestPromptPolicy? policy;

    private ComponentTestHarness(
        CanDoItAllTestEnvironment testEnvironment,
        bool ownsTestEnvironment,
        TestDatabaseProfile activeProfile,
        BunitContext context,
        TestPromptPolicy? policy)
    {
        TestEnvironment = testEnvironment;
        _ownsTestEnvironment = ownsTestEnvironment;
        ActiveProfile = activeProfile;
        RootPath = testEnvironment.RootPath;
        Context = context;
        this.policy = policy;
    }

    public string RootPath { get; }

    public CanDoItAllTestEnvironment TestEnvironment { get; }

    public TestDatabaseProfile ActiveProfile { get; }

    public BunitContext Context { get; }

    public static EditContext FindEditContext(IRenderedComponent<IComponent> cut, object model) =>
        Assert.Single(cut.FindComponents<EditForm>().Select(form => form.Instance.EditContext).OfType<EditContext>(),
            context => ReferenceEquals(context.Model, model));

    public static async Task<ComponentTestHarness> CreateAsync(
        Action<IServiceCollection>? configureServices = null,
        TestHarnessOptions? options = null) {
        if (options?.ActiveProfile is not null && options.TestEnvironment is null) {
            throw new InvalidOperationException("TestEnvironment must be supplied when ActiveProfile is provided.");
        }

        var ownsTestEnvironment = options?.TestEnvironment is null;
        var testEnvironment = options?.TestEnvironment ?? CanDoItAllTestEnvironment.Create("candoitall-component-tests");
        BunitContext? context = null;
        TestPromptPolicy? policy = null;
        try {
            var activeProfile = options?.ActiveProfile ?? testEnvironment.CreatePostgreSqlProfile("primary");
            context = new BunitContext();
            context.JSInterop.Mode = JSRuntimeMode.Loose;
            context.JSInterop.SetupModule("./_content/CanDoItAll.Projects.UI/project-editor.js")
                .Setup<CanDoItAll.Modules.Projects.Pages.Components.ProjectFormValidity>("inspect", _ => true)
                .SetResult(new(true, null, null));
            context.JSInterop.SetupModule("./_content/CanDoItAll.Components.BaseLib/Components/Forms/NativeFormInspector.razor.js")
                .Setup<CanDoItAll.Components.BaseLib.NativeFormValidity>("inspect", _ => true)
                .SetResult(new(true));
            context.JSInterop.Setup<UserUiPreferences>("CanDoItAll.appTheme.getPreferences", _ => true)
                .SetResult(UserUiPreferences.Default);
            context.AddAuthorization();
            context.AddBunitPersistentComponentState();
            var configuration = TestApplicationBootstrap.BuildConfiguration(activeProfile, options?.ConfigurationOverrides);

            TestApplicationBootstrap.ConfigureDefaultServices(
                context.Services,
                configuration,
                testEnvironment.CreateHostEnvironment("CanDoItAll.Tests.Components"));
            context.Services.AddAgentFrameworkUi();
            context.Services.AddSingleton<CanDoItAll.Editing.IEditingUiAccess>(new EditingUiTestAccess());
            context.Services.AddScoped<TuningCoordinator>();
            context.Services.AddScoped<AppToolbarState>();
            context.Services.AddHttpContextAccessor();
            context.Services.AddSingleton<IUserUiPreferencesStore, FileUserUiPreferencesStore>();
            context.Services.AddScoped<UserUiPreferencesService>();
            context.Services.AddScoped<IAccountUiPreferences>(services => services.GetRequiredService<UserUiPreferencesService>());
            context.Services.AddScoped<UserUiPreferencesState>();
            context.Services.AddScoped<IUserUiPreferencesState>(services => services.GetRequiredService<UserUiPreferencesState>());
            context.Services.AddHttpClient<DevelopmentManagerClient>();
            context.Services.AddSingleton<IProjectPendingSubmissionStore, ProjectPendingSubmissionTestStore>();
            context.Services.AddSingleton(services => (IProjectPendingReferenceStore)services.GetRequiredService<IProjectPendingSubmissionStore>());
            context.Services.AddSingleton(new ProjectPendingStoreLimits(64, 16 * 1024 * 1024, 16, ProjectDefinitionLimits.VersionOneMaximum));
            context.Services.AddSingleton<IProjectLifecyclePendingStore, ProjectLifecyclePendingTestStore>();
            context.Services.AddSingleton(new ProjectLifecyclePendingStoreLimits(64, 2 * 1024 * 1024, 16));
            context.Services.AddSingleton<IProjectLifecycleRecoveryCodec, ProjectLifecycleRecoveryCodec>();
            context.Services.AddScoped<ProjectLifecycleHierarchyReader>();
            context.Services.AddScoped<CanDoItAll.Modules.Projects.Pages.ProjectNativeLifecycleOperations>();
            configureServices?.Invoke(context.Services);

            if (string.IsNullOrWhiteSpace(configuration["Database:Provider"]) &&
                string.IsNullOrWhiteSpace(configuration["Database:ConnectionString"])) {
                await using var setupScope = context.Services.CreateAsyncScope();
                var profileService = setupScope.ServiceProvider.GetRequiredService<IDatabaseProfileService>();
                var saveResult = await profileService.SaveAsync(TestDatabaseProfileEditorFactory.CreatePostgreSqlEditor(
                    activeProfile,
                    "PostgreSQL bootstrap"));
                if (saveResult.IsFailure) {
                    throw new InvalidOperationException(string.Join(" ", saveResult.Errors.Select(error => error.Message)));
                }
            }

            await TestApplicationBootstrap.InitializeSchemaAsync(
                context.Services,
                options?.SchemaModules ?? TestSchemaBootstrapModules.Default);
            policy = await TestPromptPolicy.StartAsync(context.Services);

            context.SetRendererInfo(new RendererInfo("Server", isInteractive: true));
            return new ComponentTestHarness(testEnvironment, ownsTestEnvironment, activeProfile, context, policy);
        } catch (Exception failure) {
            await TestFixtureCleanup.DisposeAfterFailureAsync(
                failure,
                policy,
                context,
                ownsTestEnvironment ? testEnvironment : null);
            throw;
        }
    }

    public ValueTask DisposeAsync() {
        return TestFixtureCleanup.DisposeAsync(policy, Context, _ownsTestEnvironment ? TestEnvironment : null);
    }
}
