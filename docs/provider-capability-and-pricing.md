# Provider Capability And Pricing

Provider behavior is configuration, runtime policy, and cost-estimation input. Do not infer support or price from a provider name alone.

## Sources Of Truth

- [`ProviderModels.cs`](../src/MAF/Common/CanDoItAll.AgentFramework.Models/Providers/ProviderModels.cs)
- [`ProviderPricingModels.cs`](../src/MAF/Common/CanDoItAll.AgentFramework.Models/Providers/ProviderPricingModels.cs)
- [`AgentProviderModelParameterPolicy.cs`](../src/MAF/Common/CanDoItAll.AgentFramework.Models/Providers/AgentProviderModelParameterPolicy.cs)
- [`ProviderRuntimeContracts.cs`](../src/MAF/Common/CanDoItAll.AgentFramework.Providers/Runtime/ProviderRuntimeContracts.cs)
- [`MafProviderRuntimeGateway.cs`](../src/MAF/Common/CanDoItAll.AgentFramework.Maf/Runtime/Providers/MafProviderRuntimeGateway.cs)

## Current Drivers

| Driver | Main use |
| --- | --- |
| OpenAI | Responses, Chat Completions, Decisions, image, and supported OpenAI operations. |
| Azure OpenAI | Azure-hosted OpenAI chat operations. |
| Ollama | Local or remote Ollama chat, native decisions and model maintenance. |
| ComfyUI | Workflow-backed image generation. |

Driver registration does not prove endpoint availability, credential validity, model installation, or health. Use the Agents API provider health/test operations before assigning a profile to production work.

## Decision models

In **Provider profiles → Runtime → Decision models**, select a suggested model or the default model.
Choose native decisions or schema-constrained chat and enable the capability. Save the profile.
Each operation needs its own approval. Old profiles start with no approvals. Detection during an Ollama
health check is a hint. It never enables the model. Health checks on ordinary chat models can still run a chat probe.

* For a native model that cannot chat, choose **Use for decisions only**. This removes it from simple chat selection
  and rejects chat dispatch through the provider runtime. Choose **Allow ordinary chat** before adding a structured chat binding.
* Enable image input separately after verifying the selected model accepts the intended format.
* Run **Test saved model with a neutral question** for an explicit, potentially billable, text-only check.
  Save the profile again to record the successful check time. The timestamp is operator-editable metadata.
  It does not certify the model or authorize access.
* Only approve local-only use on an operator-controlled loopback Ollama server that cannot forward requests.
  The local path bypasses HTTP proxies and redirects. It checks the selected model with `/api/show` immediately before
  submitting input and rejects remote model metadata. A loopback URL alone cannot prove the server's behavior.
  [Version two shared decisions](shared-providers.md#text-decisions) require a reviewed text-only assignment and external consent.

The `decisionModels` array in provider configuration binds each exact model and protocol to the saved endpoint.
Changing the endpoint deactivates old bindings. Removing a binding prevents future dispatch, including after
a queue wait. A change to the model name or an unsupported operation requires a new selection.
The authenticated `POST /api/decisions` route requires `api.llm-chats.execute`. Imported profiles and profiles with
explicit inference services also require `api.providers.invoke`. The route only permits external
processing after explicit caller consent. Each request may incur a charge.

[Ollama decisions](https://docs.ollama.com/capabilities/decision) and
[OpenAI Decisions](https://developers.openai.com/api/docs/guides/decisions) accept multiple questions
about one input. Predicate results are probabilities. Choices use exact option identifiers. Scores correspond
to zero-based levels. The schema-constrained chat operation has no native probability distribution.
Malformed or incomplete answers fail the invocation. No provider switch or automatic retry occurs.
Provider history stores metadata and token usage without the question, input or output text.
An unknown price is represented by a missing amount.

Each process admits at most 64 simultaneous decision requests, including up to 16 per endpoint.
Loopback and Ollama endpoints run a single request at a time. Other endpoints admit four concurrent calls,
of which at most two can be offline jobs. The five-minute deadline includes queue time.
Different inputs remain separate provider calls. These limits do not imply a provider batch discount,
an asynchronous batch submission or a reservation of GPU memory.

## Feature Matrix

`ProviderFeatureMatrix` records:

| Group | Fields |
| --- | --- |
| Identity | `kind`, `transport`, `purpose` |
| Core execution | `supportsStreaming`, `supportsTools`, `supportsStructuredOutput`, `preferFrameworkManagedChatHistory`, `supportsServiceManagedHistory`, `supportsBackgroundResponses` |
| Approvals | `supportsToolApprovalWrappers`, `supportsToolApprovalRequests`, `supportsApprovalRequiredAIFunction` |
| Native and hosted tools | `supportsNativeCodeInterpreter`, `supportsNativeFileSearch`, `supportsNativeWebSearch`, `supportsHostedMcpServer`, `supportsHostedTools`, `supportsHostedMcp`, `supportsLocalMcpBridge`, `supportsLocalMcp` |
| Model features | `supportsVision`, `supportsCompaction`, `supportsFunctionTools`, `supportsRunAsyncTypedOutput`, `supportsResponseFormatJsonSchema`, `supportsImageGeneration` |
| Guidance | `gitHubCopilotRecommendation` |

Use this matrix together with provider health and the selected model. A capability supported by one transport or purpose is not automatically supported by another profile of the same provider kind.

`ProviderProfile` also carries:

- `isPrivateProvider`
- per-model prices
- tags
- suggested models
- health state and last-check time
- base URL, credential reference, default model, transport, purpose, and provider-specific configuration

## Model Parameter Policy

OpenAI-like providers are OpenAI and Azure OpenAI.

- GPT-5, GPT-6 Astra, o1, o3, and o4 model families omit temperature unless explicitly overridden by policy.
- Reasoning effort generally applies to those model families over Responses or
  Chat Completions transport. Request-shape compatibility can narrow it: OpenAI
  Chat Completions requests for `gpt-5.6-terra` that include function tools use
  explicit `none`. Select a Responses provider profile to retain configured
  reasoning with those tools.
- Agent configuration takes precedence over provider configuration.
- Accepted values are `none`, `low`, `medium`, `high`, `xhigh` (including the documented aliases), and `max`.
- `max` is supported by GPT-5.6 and GPT-6 Astra. Astra supports `low`, `medium`, `high`, `xhigh`, and `max`; `none` and `minimal` are rejected.
- Invalid JSON or unsupported values fail explicitly.

`maxOutputTokens` is read from agent configuration first, then provider configuration. The allowed maximum is 128,000 for known OpenAI-like reasoning models and 8,192 otherwise.

Ollama additionally accepts `numPredict` or `num_predict` and `think`. Its defaults are 2,048 output tokens and thinking disabled. These settings remain subject to the selected Ollama model and server.

## Pricing Metadata

Each `ProviderModelTokenPrice` can include:

- input, cached-input, and output USD per million tokens
- image-input and cached image-input USD per million tokens when the model has distinct image rates
- cache-write USD per million tokens
- a long-context threshold
- long-context input, cached-input, cache-write, and output rates

Normalization keeps one row per model and ensures the default model has a row. Discovered provider models are merged with configured and known default rows; model discovery without explicit pricing does not invent a vendor price.

The values in `ProviderPricingDefaults` are planning defaults used by runtime cost estimation. They are not a live vendor price feed or invoice. Verify and update pricing metadata before relying on cost reports for financial decisions. Missing or unknown usage/pricing must remain visible instead of being reported as a confident zero cost.

Private/local provider defaults are estimates for comparative planning. They can represent infrastructure cost assumptions, not a claim that local inference is free.

## Managed Bootstrap Profiles

[`AppDatabaseBootstrapper`](../src/App/CanDoItAll.Composition/RuntimeHostServiceCollectionExtensions.cs) normalizes managed OpenAI chat profiles and seeds missing managed profiles for:

| Profile | Default |
| --- | --- |
| OpenAI default | Responses with `gpt-6-luna`, vision, native decisions, image generation and editing, recording and live transcription, Realtime speech |
| OpenAI chat completions | Chat Completions with `gpt-6-luna` |
| OpenAI image generation | `gpt-image-2.6-sunburst` |
| Local ComfyUI Flux | `flux1-dev.safetensors`, `http://127.0.0.1:8188` |
| Local Ollama | `llama3.1`, `http://127.0.0.1:11434` |

OpenAI uses `OPENAI_API_KEY` or the runtime secret store. Managed local profiles may be seeded even when their external service or model is not installed; health checks make that state explicit.

The installed product builds its public OpenAI profile from the selected chat
model and the account's current model list. Loading the catalog in a blank
OpenAI Responses editor also prepares a draft when the recommended chat model
is listed. Review **Services** and **Decisions** before saving. The profile only
includes supported service models reported by that account and excludes retiring
media models. All voices supported by the selected speech model are available.
A listing does not guarantee permissions, quota or billing readiness. No paid
probe runs during setup. Operators control private-data trust and sharing separately.
Existing profiles, including profiles with deliberately disabled services, are
never expanded automatically.

Managed OpenAI chat suggestions include GPT-5.6 and newer families. Older models retain
compatibility and pricing support for saved configurations and historical records, but
are not suggested defaults. Managed seed repair preserves customized agent assignments.
When a workflow component changes its model, its own implicitly bound, unedited Gallery
prompt can publish updated model compatibility through the Gallery owner. Explicit
Gallery selections still require declared compatibility; old prompt versions stay intact.

## Shared provider and history evidence

A shared provider advertises only its published model/capability subset, including
thinking support and allowed efforts. Synchronization preserves publication identity,
routing IDs and upstream availability. Imported defaults and overrides must stay within
that subset; a missing or invalid upstream target fails explicitly.

Each invocation freezes its tariff and provenance. Later profile/catalog changes do not
rewrite [historical request evidence](provider-request-history.md). Missing usage is
unavailable or partial, not zero; missing price is unpriced, while an explicit zero tariff
is free. Cached and reasoning token categories are recorded only when observed.
History represents application-visible attempts, not every physical SDK retry.

See [shared providers](shared-providers.md) for publication, synchronization, network
policy, stateless Responses and failure handling.

## Security And Operations

- Store credentials in environment variables or the runtime secret store, never tracked JSON.
- Logs and API errors must redact credential values and bound provider detail.
- Test the exact profile/model/transport used by the agent.
- Recheck capability and pricing metadata after changing a provider model.
- Treat quota/billing, rate-limit, and general provider errors as distinct remediation paths.

See [Secure configuration](secure-configuration.md) and the [process operator runbook](process-agent-operator-runbook.md).

## Validation

Provider behavior changes should include focused lifecycle, policy, pricing, and driver tests:

```powershell
dotnet build src\MAF\Common\CanDoItAll.AgentFramework.Providers\CanDoItAll.AgentFramework.Providers.csproj --configuration Release
dotnet build src\MAF\Common\CanDoItAll.AgentFramework.Models\CanDoItAll.AgentFramework.Models.csproj --configuration Release
dotnet test tests\Solutions\CanDoItAll.Tests.Unit.slnx --configuration Release --list-tests --filter "FullyQualifiedName~ProviderRuntimeLifecycleTests|FullyQualifiedName~AgentProviderModelParameterPolicyTests|FullyQualifiedName~ProviderPricingTests"
dotnet test tests\Solutions\CanDoItAll.Tests.Unit.slnx --configuration Release --no-build --no-restore --filter "FullyQualifiedName~ProviderRuntimeLifecycleTests|FullyQualifiedName~AgentProviderModelParameterPolicyTests|FullyQualifiedName~ProviderPricingTests"
```

State the expected discovery count before the first command and reject zero or drifted
discovery. Run the [broad stable gate](testing.md#broad-stable-gate) only for CI,
release/merge closure, a frozen checkpoint, or a named invalidation trigger.

## OpenAI catalog, December 2026

GPT-6 Luna is the default for new chat providers and the shared workspace browser tests. The installer and managed model pickers include [GPT-6.3 Astra](https://developers.openai.com/api/docs/models/gpt-6.3-astra), GPT-6.2 Sol, GPT-6.2 Astra and GPT-6.1 Terra. When an account offers both Astra versions, setup recommends 6.3 ahead of 6.2. GPT-6.3 Astra supports Responses and Chat Completions with fixed reasoning efforts from `low` through `max`.

The model picker and API pricing refresh omit GPT-5.4 and earlier chat families from the managed catalog. Custom OpenAI-compatible providers can list the model IDs served by their own endpoint. Startup refreshes the managed catalog. Deployments with `AgentFramework:Providers:SeedDefaults=false` supply their own provider bindings for every agent. Review explicit GPT-4.1 and GPT-4.1 mini bindings before [OpenAI retires them on January 14, 2027](https://developers.openai.com/api/docs/deprecations). Test the replacement with the same tools and transport. [GPT-6 Luna](https://developers.openai.com/api/docs/models/gpt-6-luna) requires `reasoning_effort=none` for function calls on Chat Completions. Completed executions retain their recorded price snapshots.

Standard USD prices per million tokens are listed below. For requests with more than 272,000 input tokens, input and cache rates double and output rates increase by 50% across the whole request. The cache-write column applies to the default 30-minute retention. [OpenAI API pricing](https://developers.openai.com/api/docs/pricing)

| Chat model | Input | Cached input | Cache write | Output |
| --- | ---: | ---: | ---: | ---: |
| GPT-6 Luna | 0.10 | 0.01 | 0.125 | 0.50 |
| GPT-6.2 Sol | 2 | 0.10 | 2.50 | 10 |
| GPT-6.3 Astra | 8 | 0.40 | 10 | 40 |
| GPT-6.2 Astra | 8 | 0.40 | 10 | 40 |
| GPT-6.1 Terra | 1 | 0.05 | 1.25 | 5 |
| GPT-5.6 Sol | 5 | 0.50 | 6.25 | 30 |

The image provider defaults to GPT Image 2.6 Sunburst and also offers Flare. Both cost USD 5 per million text input tokens (1.25 cached), 8 per million image input tokens (2 cached) and 30 per million image output tokens. Both support image generation and editing with quality levels through `max`. [OpenAI image generation](https://developers.openai.com/api/docs/guides/image-generation)

Voice settings use `gpt-transcribe` for recorded speech at USD 0.0045 per audio minute. The speech endpoint uses `gpt-4o-mini-tts` at USD 0.60 per million text input tokens and USD 12 per million audio output tokens. The voice panel shows the published rates for the selected model. [Speech to text](https://developers.openai.com/api/docs/guides/speech-to-text) · [Text to speech](https://developers.openai.com/api/docs/guides/text-to-speech) · [OpenAI API pricing](https://developers.openai.com/api/docs/pricing)
