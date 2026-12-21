# OpenAI text batches

The application opts into the [OpenAI Batch API](https://developers.openai.com/api/docs/guides/batch) through
`IRemoteChatBatchPort`. It has a separate lifecycle from the synchronous provider job balancer. A batch contains
one model, one transport and up to 128 text inputs. It can use either `/v1/responses` or
`/v1/chat/completions`. It cannot run the native Decisions endpoint, tools, images, or a shared-provider relay.
A synchronous call never changes to a batch automatically.

## Admission and cost

The host must bind the operation to a specific owner, target and explicit external transfer consent.
Persist that decision and the immutable input identities before uploading. The caller supplies a live
authorization check. The adapter runs it for every request after waiting for the runtime lane.
The profile must directly target the official OpenAI HTTPS endpoint, permit chat, include the selected
model and reference a resolvable credential. No URL comes from a result file.

The initial allowlist is intentionally narrow. The model pages document both transports and context sizes.
The prices below come from the [OpenAI pricing tables](https://developers.openai.com/api/docs/pricing.md)
reviewed on 2026-12-21. Figures are USD per million text tokens in input, cached input and output order.
The pinned table in `RemoteBatchPolicy` also accepts the exact snapshots listed in the model pages.

| Model | Context window | Standard | Batch |
| --- | ---: | --- | --- |
| [GPT-5.4 mini](https://developers.openai.com/api/docs/models/gpt-5.4-mini) | 400,000 | 0.75 / 0.075 / 4.50 | 0.375 / 0.0375 / 2.25 |
| [GPT-5.4 nano](https://developers.openai.com/api/docs/models/gpt-5.4-nano) | 400,000 | 0.20 / 0.02 / 1.25 | 0.10 / 0.01 / 0.625 |
| [GPT-4.1 mini](https://developers.openai.com/api/docs/models/gpt-4.1-mini) | 1,047,576 | 0.40 / 0.10 / 1.60 | 0.20 / unavailable / 0.80 |
| [GPT-4o mini](https://developers.openai.com/api/docs/models/gpt-4o-mini) | 128,000 | 0.15 / 0.075 / 0.60 | 0.075 / unavailable / 0.30 |

Reserve the entire input window at the uncached price plus the requested output limit for every item.
A byte count alone cannot prove the billable overhead of the provider's framing. Output limits of 16 to
4,096 tokens are sent as [max_completion_tokens](https://developers.openai.com/api/reference/resources/chat/subresources/completions/methods/create)
or [max_output_tokens](https://developers.openai.com/api/docs/guides/batch). Bounded synchronous calls use
`LlmModelSettings.MaxOutputTokens` and a single dispatch. Streaming is unavailable in that mode.

Use provider-reported usage to calculate the estimated cost, including reported usage of truncated or
refused responses. A null amount means that required usage or an applicable tariff was missing. Preserve
the reservation for unconfirmed costs. Rates are estimates at the published tariff. An account-specific
contract, changes to provider pricing or taxes can affect the invoice.

## Ownership and recovery

1. `UploadAsync` writes an in-memory JSONL file with opaque item GUIDs as unique `custom_id` values.
   The local limits are 65,536 input characters, 4,096 instruction characters and 16 MiB of encoded JSONL.
   The [Files API](https://developers.openai.com/api/reference/resources/files/methods/create) receives
   the file with purpose `batch` and an explicit 48-hour expiration.
2. Persist the upload receipt privately. Its binding covers the file, credential, profile, operation, model,
   transport and output cap. Credential rotation invalidates the old receipt. Keep receipt fields out of
   browser-visible handles and logs.
3. Commit the submission intent before `SubmitAsync`. The
   [create operation](https://developers.openai.com/api/reference/resources/batches/methods/create)
   uses the 24-hour processing window. If the response is lost or unparseable, preserve an uncertain
   state and reconcile in the provider account. Repeating the request can create a second paid job.
   Only use `DiscardAsync` when the upload is known to be unsubmitted.
4. Persist the returned job and use [polling](https://developers.openai.com/api/reference/resources/batches/methods/retrieve).
   A [cancellation](https://developers.openai.com/api/reference/resources/batches/methods/cancel) can remain
   pending. Completed requests can still incur charges.
5. Once terminal, `ResultsAsync` verifies the remote job and loads both
   [result files](https://developers.openai.com/api/reference/resources/files/methods/content), capped at
   16 MiB per file and 256 KiB per row. The adapter rejects duplicate and foreign IDs. It returns a result
   for every expected item, including missing rows. Never infer success from file order or counts.
6. Commit results, request IDs and charges before `CleanupAsync`. It rechecks terminal file ownership
   and [deletes](https://developers.openai.com/api/reference/resources/files/methods/delete) output and
   errors before input. A missing file on deletion is already clean. Failed cleanup can be requested again.
   Inputs and generated files each expire 48 hours after their own creation even if the host goes offline.

For an offline transport check, run the unit class `RemoteChatBatchTests`. Its HTTP handler runs the provider
pool and both wire protocols without a live API call or a real credential.
