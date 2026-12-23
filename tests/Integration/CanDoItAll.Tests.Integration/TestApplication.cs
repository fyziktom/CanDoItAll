using Microsoft.Extensions.DependencyInjection;
using CanDoItAll.Tests.Support;

namespace CanDoItAll.Tests.Integration;

internal sealed class TestApplication : IAsyncDisposable
{
    private readonly bool _ownsTestEnvironment;
    private readonly TestPromptPolicy? policy;

    private TestApplication(
        CanDoItAllTestEnvironment testEnvironment,
        bool ownsTestEnvironment,
        TestDatabaseProfile activeProfile,
        ServiceProvider services,
        TestPromptPolicy? policy)
    {
        TestEnvironment = testEnvironment;
        _ownsTestEnvironment = ownsTestEnvironment;
        ActiveProfile = activeProfile;
        RootPath = testEnvironment.RootPath;
        Services = services;
        this.policy = policy;
    }

    public string RootPath { get; }

    public CanDoItAllTestEnvironment TestEnvironment { get; }

    public TestDatabaseProfile ActiveProfile { get; }

    public ServiceProvider Services { get; }

    public static async Task<TestApplication> CreateAsync(TestHarnessOptions? options = null) {
        if (options?.ActiveProfile is not null && options.TestEnvironment is null) {
            throw new InvalidOperationException("TestEnvironment must be supplied when ActiveProfile is provided.");
        }

        var ownsTestEnvironment = options?.TestEnvironment is null;
        var testEnvironment = options?.TestEnvironment ?? CanDoItAllTestEnvironment.Create("candoitall-tests");
        ServiceProvider? provider = null;
        TestPromptPolicy? policy = null;
        try {
            var activeProfile = options?.ActiveProfile ?? testEnvironment.CreatePostgreSqlProfile("primary");
            provider = await TestApplicationBootstrap.BuildServiceProviderAsync(
                activeProfile,
                "CanDoItAll.Tests",
                options?.SchemaModules ?? TestSchemaBootstrapModules.Full,
                options?.ConfigurationOverrides,
                options?.ConfigureServices);

            policy = await TestPromptPolicy.StartAsync(provider);
            return new TestApplication(testEnvironment, ownsTestEnvironment, activeProfile, provider, policy);
        } catch (Exception failure) {
            await TestFixtureCleanup.DisposeAfterFailureAsync(
                failure,
                policy,
                provider,
                ownsTestEnvironment ? testEnvironment : null);
            throw;
        }
    }

    public ValueTask DisposeAsync() {
        return TestFixtureCleanup.DisposeAsync(policy, Services, _ownsTestEnvironment ? TestEnvironment : null);
    }
}
