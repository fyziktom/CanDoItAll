using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Modules.Security;
using CanDoItAll.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using ProviderMetadata = CanDoItAll.Modules.AgentFramework.ProviderManagement.ProviderMetadata;

namespace CanDoItAll.Tests.Integration;

internal sealed class LiveDecisionFactAttribute : FactAttribute {
    public LiveDecisionFactAttribute(string variable) {
        if (Environment.GetEnvironmentVariable(DecisionTestProvider.LiveGate) != "1" || string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(variable))) {
            Skip = $"Set {DecisionTestProvider.LiveGate}=1 and {variable} to run this live test against the chosen provider.";
        }
    }
}

internal static class DecisionTestProvider {
    public const string LiveGate = "CANDOITALL_RUN_LIVE_PROVIDER_TESTS";
    public const string OllamaModel = "CANDOITALL_LIVE_OLLAMA_DECISION_MODEL";
    public const string OpenAiModel = "CANDOITALL_LIVE_OPENAI_DECISION_MODEL";

    public static async Task<DecisionTarget> CreateAsync(ApiTestHost host, string model, DecisionProtocol protocol) {
        const string remoteUrl = "https://api.openai.com/v1";
        const string localUrl = "http://127.0.0.1:11434";
        var local = protocol == DecisionProtocol.Ollama;
        var endpoint = local ? localUrl : remoteUrl;
        await using var scope = host.App.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var reference = string.Empty;
        if (!local) {
            var key = Environment.GetEnvironmentVariable("OPENAI_API_KEY");
            Assert.False(string.IsNullOrWhiteSpace(key));
            var secret = await services.GetRequiredService<SecretService>().SaveAsync(new SecretEditorModel {
                Name = "Decision validation", Kind = SecretKind.ApiKey, SecretValue = key!, Scope = "workspace"
            });
            Assert.True(secret.IsSuccess);
            reference = ProviderMetadata.CreateSecretReference(secret.Value);
        }
        var id = await services.GetRequiredService<IProviderProfileRegistry>().SaveProviderAsync(new() {
            Name = "Decision validation", Kind = local ? ProviderKind.Ollama : ProviderKind.OpenAi,
            Transport = local ? ProviderTransportKind.ChatCompletions : ProviderTransportKind.Responses,
            ApiKeyEnvironmentVariable = reference, BaseUrl = endpoint, DefaultModel = model, SuggestedModels = [model],
            ModelPrices = local ? [] : ProviderPricingDefaults.CreateDefaultEditorModels(ProviderKind.OpenAi, model)
                .Where(price => string.Equals(price.Model, model, StringComparison.OrdinalIgnoreCase)).ToList(),
            SupportsStreaming = false, SupportsTools = false, IsEnabled = true,
            ConfigurationJson = DecisionModelPolicy.Write("{}", [new(model, protocol, endpoint, LocalOnly: local, DecisionOnly: protocol != DecisionProtocol.StructuredChat)])
        });
        return new(id, model, protocol);
    }
}
