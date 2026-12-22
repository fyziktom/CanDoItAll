# Shared providers

For a two-host setup, ticket review and matching past project spend, see [personal and shared workspaces](operations/personal-and-shared.md).

A publisher exposes selected models from a local provider profile. A consumer registers that publisher as a source, synchronizes its catalog, and imports a publication. The import remains linked to its source and publication identity; it is not an independent copy of the publisher's credentials.

Local provider health checks retain the complete discovered model list. The publication
eligibility boundary separately enforces its 128-model limit, including the default
model. A larger local catalog can be saved and used locally, but cannot be published
as one catalog exceeding that limit. Health persistence does not truncate discovery or
relax the publication protocol.

## Shared workspace hosting

On a host running in Shared mode, set `WebHost__Collaboration__EnableSharedProviderApi=true` and restart to serve the five routes below. Keep API authorization enabled. Use HTTPS and bearer credentials with the explicit scopes in the table. Browser sign-in and a generic API token alone do not suffice. Disabling this option on restart closes the routes while preserving publications and recorded usage. The option has no effect on Personal mode. To reconcile local usage during a reviewed transfer, use the destination workspace as the publisher.

## Configure and operate

1. Configure and test the publisher's local provider and secret through provider administration. Only eligible connector/capability combinations can be published.
2. Publish the desired provider/model selection. Use the catalog's opaque routing model IDs when invoking it; do not substitute the publisher's private upstream model name.
3. Issue an appropriately scoped managed API token on the publisher. Store that token as a source secret on the consumer.
4. Choose or add a connection in the provider sources dialog. The same list is available under **Settings → Remote instances**. Synchronize that source's catalog and import the desired publication. Select the resulting shared provider in the normal provider/model picker.
5. Refresh after publication, model, capability, or pricing changes. An unavailable source or publication leaves the import visible and operationally disabled.
6. In **Discover and import**, an existing selection missing from the current catalog is marked **Unavailable** with its public ID. Keep it checked to preserve the selection. To retire the local import, clear its checkbox and choose **Apply selection**. Check the resulting selection even when the publisher lists no available providers. Other imports retain their own settings.

Local and shared providers can coexist. Shared model selection remains constrained to the imported publication, including models intentionally omitted from suggestions. Deletion checks protect source/import/secret references; resolve reported references before deleting an entity.

When importing an agent, Simple Chat or workflow, the consumer can select the matching
model from a provider already imported from the same connection and publisher. The
import dialog also offers compatible local substitutes and lets users confirm choices
for a batch. See [importing shared definitions](architecture/remote-instance-connections.md#operator-steps).

## HTTP surface

| Method | Path | Required scope |
| --- | --- | --- |
| GET | `/api/shared-providers/v1/catalog` | `api.shared-providers.catalog.read` |
| GET | `/api/shared-providers/openai/v1/models` | `api.shared-providers.catalog.read` |
| POST | `/api/shared-providers/openai/v1/chat/completions` | `api.shared-providers.invoke` |
| POST | `/api/shared-providers/openai/v1/responses` | `api.shared-providers.invoke` |
| POST | `/api/shared-providers/openai/v1/images/generations` | `api.shared-providers.invoke` |

Use `/api/shared-providers/openai/v1` as an OpenAI-compatible client endpoint. The catalog and model listing do not grant invocation authority. Source/import/publication administration and request-history services do not add remote administration or history HTTP routes.

The native catalog includes versioned publication identities, revisions, availability, supported operations, model thinking capabilities and public pricing. ETags permit conditional retrieval. Internal profile IDs, upstream credentials, private endpoint addresses and raw diagnostics are not public catalog fields.

The OpenAI compatibility surface is a bounded subset. Chat accepts supported messages, function tools, structured output, sampling/token controls, `reasoning_effort`, and `stream_options.include_usage`. Responses is stateless: use `store:false` and `background:false`; supported input items, function tools and reasoning controls are validated against the publication. Stored-response continuation and arbitrary provider-specific fields are not supported. Image generation returns bounded base64 data, not remote image URLs. Consult the target host's [OpenAPI document](api-control-plane.md), since advertised capabilities and per-provider limits can be narrower.

## Prompt firewall on a shared inference endpoint

On the **publisher**, open **Settings → Prompt firewall** and publish an enabled
rule for `ProviderRelay`. Use `Observe` to measure results or `Enforce` to stop
requests. The firewall is disabled by default. The publisher checks all three
inference routes above, including streaming requests, after validating authorization,
the request and the publication, before dispatching to the upstream model. The
consumer's settings and caller-supplied context headers cannot disable that check.

On the **consumer**, `ProviderTest` independently covers the local provider test
and its event stream. A local rejection stops the request before the publisher
receives it. A request allowed locally is still subject to `ProviderRelay`.
Check `GET /api/prompt-firewall/observations` as an administrator on each instance
to see which channel inspected the request and which verdict it recorded.

The publisher inspects message text, instructions, tool definitions, arguments,
outputs and image generation prompts. Vision attachments count as uninspected
media. With attachment coverage required, an enforcing rule stops such a
request. With coverage disabled, only the accompanying text is evaluated.

The relay returns an OpenAI error with code `shared_provider_prompt_rejected`
before streaming starts. HTTP 400 means the prompt could not be cleared, 429
means inspection capacity was exhausted and 503 means inspection was unavailable.
The local `POST /api/agents/providers/{id}/test-chat` translates a recognized
policy rejection to HTTP 422 and preserves 429 and 503 using local messages.
For an already started local event stream, check for the terminal
`provider.chat.failed` event even when HTTP status is 200.

## Network and credential policy

HTTPS public destinations are the default. Plain HTTP loopback (`localhost`, `127.0.0.1`, `[::1]`) is allowed for local development without granting general private-network access. Non-loopback HTTP and private-network access require explicit source approval and remain subject to destination restrictions. Discovery and imported runtime selection share the same URI policy. Destination/DNS checks and redirect restrictions remain enforced by the selected transport; approving one source is not a global network bypass.

Managed source tokens are resolved through their typed secret binding. A missing or invalid binding fails explicitly. Keep the token out of URLs, prompts, logs, screenshots and exported configuration. Use [secure configuration](secure-configuration.md) for production secret storage.

## Correlation, usage and failures

`CanDoItAll-Access-Context-Ref` and `CanDoItAll-Access-Context-Type` are optional opaque audit headers. The type requires a reference. They do not authorize requests and are not forwarded upstream. `CanDoItAll-Request-Id` identifies the publisher's invocation. Managed credential identity is server-derived; a client-supplied identity header cannot impersonate another token.

Usage remains unavailable or partial when the provider omits evidence. A configured zero tariff means free; a missing tariff means unpriced. Execution freezes price provenance; later catalog edits do not rewrite historical prices.

Invalid requests return sanitized errors. Native catalog errors and OpenAI inference errors use their respective envelopes. Upstream rate limits remain 429 with a safe optional Retry-After; timeouts remain 504 before headers. Oversized or unreadable diagnostic bodies do not change those categories. A buffered Responses envelope must be completed and contain no non-null error.

After streaming headers have started, an upstream failure cannot change HTTP 200. The connection is aborted instead of ending successfully; consumers must observe transport failure and must not treat partial text as a completed answer. No synthetic success marker or raw upstream error is emitted. Caller cancellation disposes the stream and preserves already-observed terminal evidence.

Generic AI-provider database transfer is blocked when either database contains publication/import references, or when it would replace a secret used by a target shared source. It is not a complete sharing-state migration. Do not delete references or bypass the guard to force a transfer; use a reviewed backup/restore plan that preserves database and vault identities together.

See [request history](provider-request-history.md), [pricing](provider-capability-and-pricing.md), and [backup and restore](operations/backup-and-restore.md).

## Image pricing extension

The catalog remains schema `1.1`. Updated clients request `CanDoItAll-Catalog-Features: image-pricing` to receive the optional `imageInputPerMillionTokensUsd` and `cachedImageInputPerMillionTokensUsd` price fields. For image-generation models the existing input and cached-input fields describe text tokens, and output describes image tokens. The server acknowledges the feature in its response header. Both new fields survive publication, import, editing, and synchronization.

Requests without that feature header retain the original price shape, so older strict clients continue working. The response varies by the feature header, and each representation has its own revision and ETag. An updated client also accepts an older publisher's ordinary catalog. Synchronize the source after updating to import the added metadata; user accounts, publication identities and conversations are preserved.

Manual acceptance must use real upstream endpoints. Fixture responses prove protocol behavior only. Compare source and client model names, options, and prices, then verify client Simple Chats and agents against upstream request evidence, Ollama loaded-model evidence, and an actual generated image. Leave the manual pair connected to real providers after acceptance.

GPT Image 2.5 responses can include an upstream `generation_id` on each image. The relay accepts a bounded opaque identifier and omits it from the public projection, while preserving image data and supported usage metadata. Image URLs and unexpected private fields remain rejected.
