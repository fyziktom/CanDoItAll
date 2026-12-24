using CanDoItAll.Modules.Prompts;
using CanDoItAll.SharedKernel;
using Microsoft.Extensions.DependencyInjection;

namespace CanDoItAll.Tests.Support;

public sealed class TestPromptPolicy : IAsyncDisposable {
    private readonly PromptPolicyRenewalService renewal;

    private TestPromptPolicy(IServiceProvider services) =>
        renewal = ActivatorUtilities.CreateInstance<PromptPolicyRenewalService>(services);

    public static async Task<TestPromptPolicy?> StartAsync(IServiceProvider services) {
        await using (var scope = services.CreateAsyncScope()) {
            if (scope.ServiceProvider.GetService<IPromptFirewall>() is not PromptFirewall) {
                return null;
            }
        }

        var policy = new TestPromptPolicy(services);
        try {
            await policy.renewal.StartAsync(CancellationToken.None);
            return policy;
        } catch (Exception failure) {
            await TestFixtureCleanup.DisposeAfterFailureAsync(failure, policy);
            throw;
        }
    }

    public async ValueTask DisposeAsync() {
        using (renewal) {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            await renewal.StopAsync(timeout.Token);
        }
    }
}
