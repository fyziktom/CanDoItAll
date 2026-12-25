# Architecture

The architecture documentation is intentionally small:

- [Overview](overview.md) defines boundaries and dependency direction.
- [Decision models and prompt firewall](decision-models-prompt-firewall/README.md) is a
  proposal in Czech covering evaluation datasets, provider integration, policy, UX and testing.
- [Unified inference providers](inference-providers/README.md) is a proposal in Czech
  for service selection, provider trust, HTTP APIs, cross-instance sharing, migration and testing.
- [Current components closure](components-decoupling-closure.md) and its
  [source register](components-decoupling-register.json) map rendering, retained native
  owners, dynamic activation, validation and the next backend refactoring handoff.
- [Storage, paths, and host portability](storage-and-path-portability.md) defines provider
  dispatch, logical locators, host-bound filesystem roots, and cross-host rebind.
- [Runtime execution and shell portability](runtime-execution-portability.md) distinguishes
  typed runtime plans, POSIX `sh`, file-skill Bash, terminals, and host capabilities.
- [Internal communication](internal-communication.md) explains in-process, persistence,
  HTTP, event-stream, provider, and plugin communication.
- [Modules](modules.md) maps product modules to their responsibilities and entry points.
- [LLM Chats boundary and integration ownership](llm-chats-boundary-and-handoffs.md) defines asynchronous
  execution, SSE ownership, delivered UI adapters, forbidden coupling, and remaining context/deployment handoffs.
- [Conversation components boundary](conversation-components-boundary.md) defines the backend-neutral
  presentation owner shared by agent, ordinary-chat, and floating conversation surfaces.
- [Process outcome authority with MAF 1.15](process-maf-1.15-outcome-authority.md)
  records the finalizer, managed-artifact, and branch-aware preflight boundary.
- [Provider model-parameter negotiation](provider-model-parameter-negotiation.md)
  defines request-feature-aware compatibility before provider dispatch.
- [Bounded Agents Overview usage](agents-overview-usage-window.md) defines rolling
  usage intervals, storage indexing, API permissions, rollout and validation evidence.
- [Project Structure transfer outcome boundary](project-structure-transfer-outcome-boundary.md)
  separates shared transfer recovery from agent transport failures.
- [Agent tool failure recovery boundary](agent-tool-failure-recovery-boundary.md)
  defines safe, retryable tool failures without exposing arbitrary exceptions.
- [Prompt Gallery UI boundary](prompt-gallery-ui-boundary.md) records the rendering/effect
  split of the Prompt Gallery, its behavior matrix, contracts decision and validation.
- [HTTP API documentation](api-documentation.md) explains how XML documentation becomes the
  OpenAPI document and Swagger UI text, the conventions that pipeline requires, and its gates.
- [Navigation state](navigation-state.md) defines what a routed page keeps in its URL, the
  codec and binding contract, Push and Replace history, route-driven dialogs and the Workbench rule.

Detailed operational contracts live beside their subject in the parent documentation
directory. Project READMEs describe the local project boundary and validation command.

[TestLab UI boundary](testlab-ui-boundary.md) records the full workspace extraction,
form and submission lifetimes, production owner proof and standalone development loop.

[Plugins UI boundary](plugins-ui-boundary.md) records the six-section workspace,
connection lifetimes, staged owner receipts, real upload/OAuth/restart proof and
[standalone sandbox](../../src/Sandboxes/CanDoItAll.Plugins.UiSandbox/README.md).
