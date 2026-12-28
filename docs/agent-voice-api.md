# Agent voice HTTP API

Voice calls transcribe or synthesize speech without starting an agent execution.
With API authorization enabled, agent and workspace calls require
`api.agents.execute`. Read/write agent scopes alone do not permit voice calls.
When a workspace call uses an explicitly configured inference service, it also
requires `api.providers.invoke`. Agent-scoped calls retain their agent permission
checks. Direct provider calls require `api.providers.invoke`. Keep bearer tokens and
provider credentials on the calling server.

## Choosing a route

The installer prepares a public OpenAI profile from the account's model list.
On the first workspace setup it selects the available recording, live transcription
and Realtime speech services if there are no saved workspace voice settings. The microphone
starts in after-stop mode. Live transmission requires selecting live mode.
No recording or synthesis starts during setup. Providers with custom endpoints,
existing profiles and saved workspace routes keep their own configuration.

In **Providers**, review operations, models and speakers. In **Agent settings →
Voice**, choose the microphone, recording uploads and speech separately. Each
choice can inherit workspace settings, select a specific service or turn that
function off. A local agent and a cloud agent can use independent services even
when workspace voice is off. Choosing a service default follows later model
changes on that service. Selecting an exact model pins the agent to it.

In **Agents → Voice defaults**, choose workspace services for recordings, the
optional live microphone and spoken replies. These choices apply to agents that
inherit the corresponding setting. For a provider with multiple speech modes,
choose HTTP or Realtime on that provider. Choosing Realtime for speech output
does not turn on the live microphone. Selecting live microphone mode enables
live transcription and requires a compatible provider. Uploads continue to use
the recording service.

Selecting a public OpenAI profile with Realtime speech available proposes that
service. The editor leaves saved HTTP settings intact for review. A model
scheduled for retirement is never preselected when switching speech services.
A provider that explicitly offers only retiring HTTP models requires a manual
selection or a change to its enabled services.

**Test recording** captures four seconds before
upload. **Test live microphone** streams four seconds to OpenAI. **Test speech
without saving** reads the draft sample. Review the recipient and potential
charges before confirming a test. Only **Save voice settings** and **Save and play
sample** write settings. The latter saves before requesting audio.

| Route | Selection | Effect |
| --- | --- | --- |
| File transcription | OpenAI HTTP or Voice HTTP | Uploaded recordings use this route independently of the browser microphone. |
| Live microphone | OpenAI Realtime with `gpt-live-transcribe` | The browser requests consent before streaming mono PCM at 24 kHz. Only the final transcript enters the draft. |
| Speech synthesis | OpenAI HTTP, Voice HTTP or OpenAI Realtime | The HTTP API returns one complete audio file. Voice HTTP and Realtime use WAV. |

### Talking to an agent in chat

Choose **Record** and wait for **Speak now**. The microphone records one turn.
For Realtime, confirm the destination first. The level meter shows microphone
input and the timer counts captured audio. If the provider supplies interim words,
they appear as a preview. Pausing speech does not finish the turn.

Choose **Stop** to finish. By default the final transcript stays in the composer
for editing. Choose **Send** when it is ready. To send on Stop, enable **Send
transcripts automatically when recording stops** in **Agents → Voice defaults**.
In an agent or Simple Chat, **Voice → After recording** can inherit the workspace
choice, require review or send automatically.

Automatic sending requires an empty, unchanged composer and a route that allows
it. Existing text, attachments, edits during recording and mandatory privacy
review keep the final text in the draft. Interim words never send a message.
**Cancel recording** discards the turn. Audio already streamed to a provider can
still incur charges.

The microphone is off during transcription and playback. Use **Record** to reply.
Reading replies aloud and capturing microphone input are separate controls.
If live capture is interrupted, check the input device or connection and start
a new recording. An incomplete stream never becomes a chat message.

### Simple Chats and floating windows

Open **Agents → Simple Chats → Definitions**, edit a definition and select
**Voice → Enable voice input**. Voice starts off for new and existing Simple
Chats. When available, the OpenAI default profile's Realtime service appears
first. Choosing a service does not enable recording. Save the definition to
apply the microphone, spoken language and delivery choice to both new and
existing conversations. Reload an already open conversation after changing its
settings. The conversation keeps its pinned chat model.

The microphone selector beside **Record** changes the transcription service
for the current window. **Realtime** shows interim words while you speak.
**After stop** transcribes a completed recording. The chat model and microphone
service may use different providers. Account users need conversation access,
execution rights and permission to invoke providers.

Regular and floating chats share the same delivery rules. Hiding or minimizing
a Simple Chat, cancelling or switching conversations stops a pending recording.
Hiding a floating chat keeps its draft in the current session. You can navigate
to another page and reopen the window from **Chats → Active** to finish editing.

The definition editor API stores these preferences in `voice`. Omitting it or
sending null on update preserves the saved value. Send `{"isEnabled":false}`
to disable input. Enabling requires a microphone route with an enabled provider
and model. The nullable `autoSendRecording` property inherits the workspace
setting when omitted or null. For agents the override is in
`voiceAccess.routing.autoSendRecording`.

### Voice providers

Voice HTTP uses a dedicated local profile with a configured API root. The profile
can support one direction or both. It declares exact model names and the supported
voices. An unauthenticated endpoint is limited to loopback. A Bearer endpoint
requires HTTPS and a stored secret. A profile with an empty voice list chooses its
own voice. In the connection editor, choose **Load voices** on a saved profile.
Speaches exposes `GET audio/models` under its configured API root. Piper exposes
`GET voices` under the server root. Pick a model, enable the speakers to offer,
then save. A failed listing keeps the saved selections. Servers without a listing
can still be configured manually. Whisper.cpp only handles transcription.

With `api.providers.manage`, read the saved editor revision and POST
`{"expectedConcurrencyToken":"<revision GUID>"}` to
`/api/agents/providers/{providerId}/model-discoveries`. The read-only result
includes `speechModels`, for example
`[{"id":"speaches-ai/piper-cs_CZ-jirka-medium","voices":["jirka"]}]`.
A speech-only inventory is partial. It must never replace the transcription
catalog. A stale revision returns 409. Discovery grants no access to a speaker.

OpenAI profiles use the driver's documented [HTTP voice set](https://developers.openai.com/api/docs/guides/text-to-speech/#voice-options)
and [Realtime voice set](https://developers.openai.com/api/docs/guides/realtime-conversations/#voice-options).
The sets differ by model. New speech services include every supported voice by
default. Open **Providers → Models & decisions → Services** to customize a
speaker list or choose **Use all driver voices** to follow the driver catalog.
**Decisions**, **Runtime** and **Advanced** separate decision model bindings,
runtime controls and raw configuration where applicable.
An empty explicit selection grants no speakers. For shared profiles, the importing
instance offers only assigned speakers. Clients should read `voices` on each
model from `GET /api/inference/options?operation=6` (HTTP speech) or operation
`12` (Realtime speech). Agent editors can instead request
`/api/agents/{agentId}/inference-options` with the same operation.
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
for review. When transcription is private and the selected chat profile is external
or unknown, the transcript stays in the composer. Check the chat destination before sending.

## Per-agent settings

The following editor example selects a Voice HTTP microphone for Czech, blocks
uploads and uses a separate Realtime speaker. Replace the IDs with authorized profiles.

```json
{
  "voiceAccess": {
    "canUseVoiceMode": true,
    "routing": {
      "schemaVersion": 1,
      "microphone": {
        "isEnabled": true,
        "providerProfileId": "b0000000-0000-4000-8000-000000000001",
        "driverKind": 1,
        "language": "cs"
      },
      "files": { "isEnabled": false },
      "speech": {
        "isEnabled": true,
        "providerProfileId": "b0000000-0000-4000-8000-000000000002",
        "driverKind": 2,
        "model": "gpt-realtime-2.1-mini",
        "voiceId": "marin"
      }
    }
  }
}
```

Omitting `routing` preserves the previous routes during an update. An empty object
resets all three to workspace defaults. Within a replacement object, an omitted
operation inherits its workspace setting. An empty `model` selects the service
default. The numeric drivers are 0 for OpenAI HTTP, 1 for Voice HTTP and 2 for
OpenAI Realtime. Files require an HTTP driver. Disabling the master switch blocks
every operation and retains the selections.

## Live transcription

1. POST to `/api/agents/{agentId}/voice/realtime/sessions` for an agent with a live
   microphone, or `/api/inference/{providerId}/realtime/sessions?model=gpt-live-transcribe`
   for an explicitly enabled direct service.
2. Read `sessionId` and `expiresAtUtc`. Within 30 seconds, POST to the same sessions
   path with `/{sessionId}/audio` appended, without query parameters. Use the same
   caller and issuing host. A session is single-use.
3. Send raw little-endian signed 16-bit PCM in mono at 24 kHz as
   `application/octet-stream`. Supply 100 ms to 120 seconds of audio. Each 100 ms
   frame must arrive within ten seconds. A successful response contains `text`
   and `model`. Interrupted transfers can incur charges for frames already sent.

### Live previews for external clients

By default the audio POST returns a single JSON response. To receive previews,
send `Accept: application/x-ndjson` on the audio POST. Read one UTF-8 JSON object
per line. Use a duplex HTTP/2 connection and read the response concurrently with
the upload to see text before **Stop**. Proxies must allow streaming in both
directions. Clients limited to buffered requests can keep the default JSON mode.

```jsonl
{"type":"partial","text":"Dnes"}
{"type":"partial","text":"Dnes je středa"}
{"type":"final","text":"Dnes je středa.","model":"gpt-live-transcribe"}
```

Each partial replaces the previous preview. A successful stream can have no
partials and must end with one final event. Only that event supplies the text
for an editable draft. Shared responses use the published opaque model ID.
Before streaming begins, handle normal HTTP failures. After streaming starts,
an error such as `{"type":"error","status":403}`, a disconnect or a missing
final event invalidates the preview. Leave the original draft intact and ask
before starting another session.

## Direct provider audio

Use `/api/inference/{providerId}` as the prefix. The requested operation and model
must be enabled on that provider. These requests use the provider directly.

| POST path | Request | Response |
| --- | --- | --- |
| `/audio/transcriptions` | Multipart with one `file`, exact `model`, optional `language` and optional `response_format=json` | JSON with `text` and `model` |
| `/audio/speech` | JSON with `model`, `input`, `voice` and optional `response_format` set to `wav` | WAV audio |
| `/audio/realtime-speech` | Same JSON for a Realtime speech model and supported speaker | WAV audio |

Omit `voice` only for a Voice HTTP service that delegates speaker selection to its server.

## Transcription

`POST /api/agents/{agentId}/voice/transcriptions` uses the agent's upload settings.
`POST /api/agents/voice/transcriptions` uses workspace settings. Both accept `multipart/form-data` with either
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
An explicit `voiceId` can override an inherited preference. An agent with a
specific service requires its configured speaker.
The active profile and model must support the effective voice. Omit the field if
the service controls voice selection and clear any agent override. OpenAI HTTP IDs
depend on the selected model and the provider's enabled speakers. In particular,
`tts-1` and `tts-1-hd` support a smaller set than newer HTTP models.

The existing speech preprocessor may omit technical identifiers and include an
omission notice. The selected route chooses the speech model and output format. The
response contains raw audio with its playback content type, not a JSON/base64
wrapper. PCM output is wrapped as WAV by the existing voice driver. Disclose to
listeners that the voice is AI-generated.

## Configuration, failures and cancellation

Configure each operation under **Agents → Voice defaults** or through the existing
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
binaries do not enforce this replacement contract.

Shared connections support explicitly published HTTP and Realtime operations.
Use the opaque model ID returned by the importing instance. The publisher
holds the OpenAI credentials. A live microphone streams mono PCM through the
importing instance to the publisher, which connects to OpenAI and returns
optional previews followed by the final transcript. Each stream needs a single-use session tied to the machine
credential, published model and revision. Changing the assignment or revoking
access stops the stream. Start a new session for a new recording. Never resend
an interrupted recording automatically, as a provider may have billed the
frames it received. Shared Realtime synthesis returns a WAV file.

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
