namespace CanDoItAll.AgentFramework.Providers;

public static class ConcreteProviderDriverRegistration
{
    public static AgentProviderDriverRegistryBuilder AddOpenAiProviderDriver(
        this AgentProviderDriverRegistryBuilder builder,
        HttpClient httpClient,
        IProviderDriverCredentialResolver credentialResolver,
        IProviderHttpClientSelector? httpClientSelector = null,
        IProviderInferenceRelayTransport? inferenceRelayTransport = null,
        HttpClient? decisionClient = null)
    {
        ArgumentNullException.ThrowIfNull(builder);

        return builder.AddDriver(new OpenAiProviderDriver(
            httpClient,
            credentialResolver,
            httpClientSelector,
            inferenceRelayTransport,
            decisionClient));
    }

    public static AgentProviderDriverRegistryBuilder AddAzureOpenAiProviderDriver(
        this AgentProviderDriverRegistryBuilder builder,
        HttpClient httpClient,
        IProviderDriverCredentialResolver credentialResolver)
    {
        ArgumentNullException.ThrowIfNull(builder);

        return builder.AddDriver(new AzureOpenAiProviderDriver(httpClient, credentialResolver));
    }

    public static AgentProviderDriverRegistryBuilder AddOllamaProviderDriver(
        this AgentProviderDriverRegistryBuilder builder,
        HttpClient httpClient,
        IProviderInferenceRelayTransport? inferenceRelayTransport = null,
        HttpClient? decisionClient = null,
        HttpClient? localDecisionClient = null)
    {
        ArgumentNullException.ThrowIfNull(builder);

        return builder.AddDriver(new OllamaProviderDriver(
            httpClient,
            inferenceRelayTransport,
            decisionClient,
            localDecisionClient));
    }

    public static AgentProviderDriverRegistryBuilder AddComfyUiProviderDriver(
        this AgentProviderDriverRegistryBuilder builder,
        HttpClient httpClient)
    {
        ArgumentNullException.ThrowIfNull(builder);

        return builder.AddDriver(new ComfyUiProviderDriver(httpClient));
    }
}
