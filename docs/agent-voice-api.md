# Agent voice HTTP API

The two voice routes reuse `IAgentVoiceService` and the workspace voice settings.
They perform transcription or speech synthesis without starting an agent execution.
When API authorization is enabled, both require `api.agents.execute` (or the
existing compatible `api` umbrella). Read/write agent scopes alone do not permit
voice calls. Keep bearer tokens and provider credentials in the calling server.

## Choosing a route

In **Agents → Voice**, configure file transcription, the optional live microphone
and speech synthesis separately. **Test recording** captures four seconds before
upload. **Test live microphone** streams four seconds to OpenAI. **Test speech
without saving** reads the draft sample. Review the recipient and potential
charges before confirming a test. Only **Save voice settings** and **Save and play
sample** write settings. The latter saves before requesting audio.

| Route | Selection | Effect |
| --- | --- | --- |
| File transcription | OpenAI HTTP or Voice HTTP | The browser uploads after Stop. The HTTP API always uses this route, including when the browser is in live mode. |
| Live microphone | OpenAI Realtime with `gpt-live-transcribe` | The browser requests consent before streaming mono PCM at 24 kHz. Only the final transcript enters the draft. |
| Speech synthesis | OpenAI HTTP, Voice HTTP or OpenAI Realtime | The HTTP API returns one complete audio file. Voice HTTP and Realtime use WAV. |

Voice HTTP uses a dedicated local profile with a configured API root. The profile
can support one direction or both. It declares exact model names and the supported
voices. An unauthenticated endpoint is limited to loopback. A Bearer endpoint
requires HTTPS and a stored secret. A profile with an empty voice list chooses its
own voice. OpenAI Realtime speech uses `gpt-realtime-2.1-mini` with `marin`.
Use a qualified file-based speech service when exact wording is required.
No interrupted recording is retried through a different provider.

### Local HTTP protocols

Choose a protocol in **Agents → Providers → Voice HTTP**. The server must expose
the selected contract. A model name does not identify the protocol. Each profile
owns a single API root, authentication policy and protocol. Choose different
profiles for recording and playback when two services handle them.

| Protocol | Recording | Synthesis | Configuration |
| --- | --- | --- | --- |
| `OpenAiAudio` | POST `audio/transcriptions` | POST `audio/speech` | Include the API prefix in the root. [Speaches STT](https://speaches.ai/usage/speech-to-text/) and [Speaches TTS](https://speaches.ai/usage/text-to-speech/) use this protocol. The server selects the requested model. |
| `WhisperCpp` | POST `inference` | Unavailable | Use the [server](https://github.com/ggml-org/whisper.cpp/tree/master/examples/server) root. The configured ID describes the already loaded model. No model path is sent and no model is loaded remotely. Use WAV or ensure the server accepts the browser's recording format. |
| `Piper` | Unavailable | POST `synthesize` | Use the [Piper HTTP server](https://github.com/OHF-Voice/piper1-gpl/blob/main/docs/API_HTTP.md) root. The speech model is the voice name. The optional voice IDs select named speakers for that voice. A Piper model hosted by Speaches still uses the OpenAI-compatible protocol. |

The profile stores a named `protocol` in `voiceHttp`. Profiles created before
this field existed retain `OpenAiAudio`. An invalid protocol or mismatched
capability prevents dispatch. The client never probes other routes. Native
protocol contracts are covered by request and response tests. The local end-to-end
reference uses Speaches. In a standalone test with whisper.cpp b5907 on Windows,
16 kHz and 24 kHz WAV worked directly. WebM/Opus required the server's
`--convert` option and FFmpeg. Test a browser recording before rolling out
a new service. The server's transcription can change a word or even a negation.
Review consequential instructions before acting on them.

The standalone Piper adapter passed a local synthesis test with piper-tts
1.9.2 and `cs_CZ-jirka-medium` at 22,050 Hz. Version 1.3.0 returned HTTP 404
for the synthesis route. Upgrade a legacy server before selecting this adapter.
No automatic retry is sent to the server root.

To add an HTTP protocol, declare its stable ID and capabilities in
[the protocol descriptors](../src/MAF/Common/CanDoItAll.AgentFramework.Models/Providers/VoiceHttpConfiguration.cs),
implement the recording or speech adapter, and register it in
[VoiceHttpAdapters](../src/MAF/Common/CanDoItAll.AgentFramework.Providers/Drivers/VoiceHttpAdapters.cs).
Test the exact route, body, unsupported operations, error handling and profile
round trip. Adapters receive only the values needed to encode an operation.
The [HTTP driver](../src/MAF/Common/CanDoItAll.AgentFramework.Providers/Drivers/VoiceHttpProviderDriver.cs)
owns destination restrictions, authentication, authorization checks, response
limits and WAV validation. Protocols that require a different transport, a
streaming session or their own SDK belong behind the existing provider driver
interfaces with their own lifetime and approval checks. The registry reads
`SupportsRealtimeTranscription` and `SupportsRealtimeSynthesis` independently
from the speech driver contracts. Both default to false. Opt in only for an
implemented operation and validate its route against the selected profile.

The browser may submit a final transcript to the selected agent when the composer
started empty and remained unchanged. Existing text and attachments stay available
for review. An internal transcription endpoint does not restrict where the selected
agent processes the resulting message.

## Transcription

`POST /api/agents/voice/transcriptions` accepts `multipart/form-data` with either
one `file` part or 1–12 repeated `chunks` parts in transcription order. Each chunk
must be an independently decodable audio file; arbitrary fragments from one
encoded stream are not separate files. Mixing these fields, duplicate `file`
parts, extra fields and empty files are rejected before provider dispatch.

The combined audio limit is 25 MiB (26,214,400 bytes), with 64 KiB additional
request space for multipart headers. Extension and media type must match:

| Extension | Accepted media types |
| --- | --- |
| `.mp3`, `.mpga` | `audio/mpeg`, `audio/mp3` |
| `.mpeg` | `audio/mpeg`, `video/mpeg` |
| `.mp4` | `audio/mp4`, `video/mp4` |
| `.m4a` | `audio/mp4`, `audio/x-m4a` |
| `.wav` | `audio/wav`, `audio/x-wav`, `audio/wave` |
| `.webm` | `audio/webm`, `video/webm` |

Media-type parameters such as WebM's codec parameter are accepted. Client filenames
are replaced with generated names before provider dispatch. Format declarations
are validated here; the provider still validates whether the bytes decode.

A successful response is JSON with `text` and `model`. Ordered chunks are sent
sequentially and their trimmed transcripts joined by line breaks. Failure of a
later chunk returns an error rather than a partial transcript. Earlier chunks may
already have incurred provider charges. Let the user review and edit a transcript
before using it as an instruction; proper names may be transcribed inaccurately.

## Speech

`POST /api/agents/voice/speech` accepts a JSON body such as:

```json
{"text":"Your project report is ready.","voiceId":"marin"}
```

`text` must be nonblank and at most 4,096 UTF-16 characters. The entire JSON request
is limited to 64 KiB. Optional `agentId` selects an existing non-template agent and
applies its voice permission and preferred voice. It does not execute that agent
or read its conversations. Without it the request uses workspace-level speech.
An explicit `voiceId` overrides the agent preference, then the workspace default.
The active profile and model must support the effective voice. Omit the field if
the service controls voice selection and clear any agent override. OpenAI HTTP IDs
include `alloy`, `ash`, `ballad`, `coral`, `echo`, `fable`, `nova`, `onyx`,
`sage`, `shimmer`, `verse`, `marin` and `cedar`.

The existing speech preprocessor may omit technical identifiers and include an
omission notice. The workspace chooses the speech model and output format. The
response contains raw audio with its playback content type, not a JSON/base64
wrapper. PCM output is wrapped as WAV by the existing voice driver. Disclose to
listeners that the voice is AI-generated.

## Configuration, failures and cancellation

Configure each operation under **Agents → Voice** or through the existing
workflow-settings API. Read the original `updatedAtUtc` revision before editing.
Reading voice settings requires `api.agents.read` in addition to workflow access.
Replacing them requires both `api.agents.read` and `api.agents.write`. Omit
`voiceSettings` or send null to preserve the stored routes. To disable a route,
set its `isEnabled` flag to false in a complete voice document.

Legacy voice documents without a schema version use OpenAI HTTP. Version 2 adds
`microphoneMode` (0 after Stop, 1 live) and `liveSpeechToText` alongside
`speechToText` and `textToSpeech`. Each route owns its provider profile and model.
Driver 0 is OpenAI HTTP, 1 is Voice HTTP and 2 is OpenAI Realtime. A version 2
replacement must specify `isEnabled`, `driverKind` and `providerProfileId` on every
route, including disabled ones. Use null for an unassigned profile. Preserve
the complete settings of each route. A version 1 replacement of saved version 2
settings is rejected.
`POST /api/workflows/settings` returns a new revision after saving. An omitted/null
revision is create-only. An existing, stale or concurrently created document returns
HTTP 409 with `workflows.settings-conflict`. Keep the original from the form's read and
do not fetch a fresh revision merely to resubmit older values. The native Voice form
retains its draft on conflict and offers a comparison with the current settings.

The revision uses the existing settings timestamp column; no data backfill is required.
Upgrade and restart every native writer of the same dataset together, because older
binaries do not enforce this replacement contract. Use an enabled native OpenAI
Chat profile or a dedicated Voice HTTP profile with the requested capability.
Imported shared providers and image-only profiles cannot provide these operations.

| Status / safe code | Meaning |
| --- | --- |
| 400 `agents.voice-input-invalid` | Invalid text, fields, audio size or declared format. |
| 401 / 403 | Missing/invalid authorization or missing execute authority. |
| 403 `agents.voice-access-denied` | The selected agent disallows voice. |
| 404 `agents.voice-agent-not-found` | The supplied agent is absent or a template. |
| 409 `agents.voice-disabled` | The requested workspace voice operation is disabled. |
| 409 `agents.voice-capability-unavailable` | The provider or driver does not support native voice. |
| 429 `agents.voice-capacity` | The audio input budget is busy. |
| 503 `agents.voice-provider-unavailable` | The configured provider is missing, disabled, failed or returned empty output. |

Framework rejection of request size, binding or content type can return 400, 413
or 415; callers must handle the HTTP status even when no voice-specific envelope
is available. Provider errors are mapped to safe messages. Logs contain operation,
safe code, optional agent ID, trace ID and exception type, without input text,
audio, tokens or provider diagnostics.

Cancellation propagates to the voice service and provider, and stops remaining
chunks. It cannot reverse work already accepted by a provider. There are no
automatic retries or alternate providers/models; offer an explicit retry after
the user or operator addresses the error.

Successful responses use `Cache-Control: no-store`. The routes read bounded
multipart audio in memory. They do not archive recordings or generated audio.
Detailed provider history may retain protected transcript and speech text,
including test calls, within the configured retention period and quota.
Provider retention follows the configured provider's policies.

## Validation

`AgentVoiceTests` owns voice-service tests, and `AgentVoiceApiIntegrationTests`
owns HTTP scope, input, error, cancellation, body-limit and OpenAPI tests. The HTTP
fixture runs the real host and voice service with synthetic provider drivers; it
does not require external credentials. Before a release, also test a short
synthetic phrase against the configured provider in the built container and
record its source commit and OpenAPI hash.
