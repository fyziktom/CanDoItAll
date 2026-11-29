# Provider model discovery

The wizard and the product use the same model discovery logic when choosing a default. For an OpenAI-compatible endpoint it intersects the advertised model IDs with the application's supported Responses transport. For Ollama it checks the listed models against each model's reported capabilities.

The caller supplies the provider endpoint and credential for the current request. Discovery sends catalog requests, rejects unsupported endpoint settings and propagates failures. Credential storage and saving the selected default belong to the product onboarding services. See the [product protocol](../CanDoItAll.Installer.Contracts/README.md).
