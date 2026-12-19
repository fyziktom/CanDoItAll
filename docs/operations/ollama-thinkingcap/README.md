# ThinkingCap for direct and shared Ollama calls

This profile was measured on 18 December 2026 with Ollama 0.40.24, a GeForce RTX 4090 Laptop GPU (16,376 MiB) and 64 GB of system memory. Treat the numbers as measurements of that machine. The installed tag `bottlecapai/thinkingcap-qwen4:35b-a3b-q4_K_M` had digest prefix `bebf75a894d9`. Despite the tag, `ollama show` reported architecture `qwen4exp`, 56.4B parameters, Q4_K_M and a 1,048,576-token context. Recheck those values if the tag moves.

## Create a private working profile

Use the supplied [Modelfile](Modelfile) in this directory. It inherits the model template and tool support. The commands assume the source is already installed.

```powershell
ollama show bottlecapai/thinkingcap-qwen4:35b-a3b-q4_K_M
ollama create candoitall-thinkingcap:team -f ./Modelfile
ollama show --modelfile candoitall-thinkingcap:team
ollama run candoitall-thinkingcap:team "Answer with OK."
ollama ps
```

**Use a 65,536-token window for agents that edit project structures.** Budget at most 61,440 tokens for system messages, conversation, schemas, tool results and documents combined when reserving 4,096 for reasoning and output. Allow more space for multi-step work. The limit applies to each round trip. A request can grow after every tool call.

With read-only access the test agent needed roughly 8,600–12,000 tokens on a small plan. Full project access produced a 31,590-token prompt. In the 32K trial, a later round needed 32,697 input tokens. Generation stopped after just 70 tokens. The chat reported failure even though Gantt already contained the new dependency. Reload the plan and check saved changes before retrying a failed turn.

For read-only chat and short workflow prompts, [Modelfile.light](Modelfile.light) uses 32,768 tokens. Reserve 4,096 and budget at most 28,672 for input. To keep both profiles, use `ollama create candoitall-thinkingcap:light -f ./Modelfile.light`. The smaller profile is a useful choice if memory is tight. Reducing the window does not make the entire model fit in 16 GB of VRAM.

This is hybrid inference. For the 64K working profile (digest prefix `5b005566ef28`), the runner reported 12,755 MiB in VRAM and 11,054 MiB on the host, with about 15,009 MiB total GPU usage. At 32K, `ollama ps` reported 46% CPU and 54% GPU. The runner reported 13,022 MiB in VRAM. Total GPU use was roughly 14.5–15 GiB. The machine used Flash Attention, a q4_0 KV cache, one parallel slot and 14 threads. The Modelfile enables memory mapping. The initial load under memory pressure failed allocating pinned host memory. Allow room in system RAM, warm the model before interactive use and avoid concurrent large builds. A 32K alias cold load alone took 39–56 seconds. This alias accepted 32,689 input tokens and returned all codes. An oversized request with 33,000 filler words returned HTTP 400.

## Timing and correctness

A speed sample used roughly 607 input tokens and generated 96 tokens. Values below are single warm observations. Long reads used randomized one-token words with fresh codes near the beginning, middle and end. Long-read timing includes the short response. All listed long reads returned the three codes in order. A dash means only a short run was verified at that setting.

| Window | Short input tokens/s | Output tokens/s | Verified long input | Long read, seconds |
|---:|---:|---:|---:|---:|
| 4,096 | 184 | 35.9 | — | — |
| 8,192 | 156 | 36.1 | 7,930 | 18.3 |
| 16,384 | 281 | 36.5 | 16,280 | 31.4 |
| 32,768 | 288 | 33.7 | 32,681 | 58.4 |
| 65,536 | 230 | 35.7 | 65,379 | 117.2 |
| 131,072 | — | — | 130,960 | 302.6 |
| 262,144 | 250 | 42.1 | 261,880 | 551.5 |
| 524,288 | 176 | 20.3 | 524,180 | 1,147.3 |
| 1,048,576 | 79 | 8.2 | — | — |

The longest verified input was 524,180 tokens. At that length prefill averaged 458 tokens/s and generation fell to 7.6 tokens/s. The runner accepted a short request with a 1,048,576-token window. Under concurrent load available host memory dropped to about 1.2 GiB, so that setting remains unverified for a full prompt.

**64K without a caller override.** The cold profile took 34.2 seconds to load. With 607–609 input tokens and 96 generated tokens the three warm calls produced 33.4, 40.6 and 32.1 tokens/s (median 33.4). Prefill ranged from 273 to 310 tokens/s. A separate 61,400-token input returned the three codes in 107.8 seconds with 11 output tokens. These are measurements of a short benchmark and a retrieval probe. A full tool-using run involves several requests.

On a cold start via the shared publisher, the first request took 140 seconds with 30,761 input tokens. One round reached 35,758 input tokens. The agent created a one-hour task, added a dependency and verified the project in 5 minutes 12 seconds. A follow-up read in the same chat took 2 minutes 25 seconds. Reloading Gantt confirmed four tasks and three dependencies. The smaller profile previously hit a truncated response on direct Ollama. Two earlier relay attempts returned HTTP 400 with no upstream details, so their cause remains unconfirmed.

### Distinguishing input errors from outages

The publisher returns HTTP 400 for an upstream 400 or 422. A recognized context overflow has code `context_length_exceeded`. Shorten the history, narrow the available tools or choose a larger profile. Other rejected inputs use `shared_provider_upstream_invalid_request`. Check the input and the selected model's settings. The publisher does not return the upstream body. The standard OpenAI client does not automatically retry these invalid requests. A rate limit or an outage still follows the separate retry policy.

A single timing is sensitive to load and generated text. Three warm calls through the 32K alias with no client override produced 39.8, 32.8 and 31.1 tokens/s (median 32.8). With concurrent work a warm call dropped to 16.5 tokens/s. The 32K alias also returned all three codes for a 28,671-token input in 65.2 seconds. Some combined extraction-and-writing speed samples missed a code. Always verify important numbers and tool results. A loaded window alone says nothing about whether the model can read the entire window accurately.

## Repeat the long-read check

Run the following from an operator session on the Ollama host. It sends synthetic content to the loopback API and requires no project data. For other windows add `num_ctx` in the options and change the filler count. Increase one step at a time and monitor available RAM and GPU use. Keep temperature, reasoning mode and concurrency fixed. Record the actual prompt and response counts, wall time, load and both evaluation rates. Use a different seed and markers for each run to avoid cached prefixes.

```powershell
$random = [Random]::new(83)
$words = 'blue green red road book home moon tree pool water train cloud lamp'.Split(' ')
$fill = { (1..16300 | ForEach-Object { $words[$random.Next($words.Length)] }) -join ' ' }
$codes = 1..3 | ForEach-Object { [guid]::NewGuid().ToString('N').Substring(0, 6) }
$content = "Return only the three codes in order. BEGIN=$($codes[0]) $(& $fill) MIDDLE=$($codes[1]) $(& $fill) END=$($codes[2])"
$request = @{
    model = 'candoitall-thinkingcap:team'
    stream = $false
    think = $false
    messages = @(@{ role = 'user'; content = $content })
    options = @{ temperature = 0; num_predict = 32; seed = 13 }
}
$clock = [Diagnostics.Stopwatch]::StartNew()
$reply = Invoke-RestMethod -Method Post -Uri 'http://127.0.0.1:11434/api/chat' -ContentType 'application/json' -Body ($request | ConvertTo-Json -Depth 5) -TimeoutSec 1800
$clock.Stop()
[pscustomobject]@{
    Input = $reply.prompt_eval_count
    Output = $reply.eval_count
    InputPerSecond = 1e9 * $reply.prompt_eval_count / $reply.prompt_eval_duration
    OutputPerSecond = 1e9 * $reply.eval_count / $reply.eval_duration
    LoadSeconds = $reply.load_duration / 1e9
    WallSeconds = $clock.Elapsed.TotalSeconds
    InOrder = $reply.message.content -cmatch ($codes -join '(?s:.*?)')
}
ollama ps
```

## Exercise CanDoItAll

### Timeouts for a cold model

A 45-second deadline interrupted a cold load and also a large Gantt request with the model already loaded. For this lab we set `timeoutSeconds` to `240` in the Runtime configuration JSON on the direct profile and on the publisher's upstream profile. Keep the other fields. Save and read the value back.

On the consumer, imports are source-managed. Set `AgentFramework__Providers__ImportedInferenceTimeoutSeconds=240` in the Personal host environment and restart that host. This optional setting applies to inference on all imported providers of that host, including existing imports. Leave it unset to use each saved timeout. Values outside 5–600 seconds are invalid. It does not extend the publisher deadline, the catalog timeout or the streaming idle limit. Longer timeouts can tie up capacity during outages. Remove the override and restart to restore per-profile behavior.

### Browser verification

1. Under Agents → Providers create a chat profile with Ollama's address as seen by the application. In Docker Desktop this lab reached the host via `host.docker.internal:11434`. Restrict access to the Ollama listener to trusted clients. Refresh the catalog, select the alias, save and test health after warm-up. For unbilled use select the explicit free price and save.
2. Select that provider on a read-only agent limited to a synthetic project. Ask for its task names and dependencies in floating chat. Confirm the project identity, tool activity, final answer and persisted history.
3. On the team server publish the model to authorized consumers. Follow [personal and shared setup](../personal-and-shared.md) to connect a personal profile over trusted HTTPS. Import and synchronize the model. Repeat step 2 with a second agent using the imported profile. The server must record the actual upstream model and personal project ID.
4. Create a starter workflow twice, once per provider. Select the intended provider before the prompt snapshot is created. Check the LLM node, validate and run each preview with a different marker. For example, ask how many units remain after dispatching 7 out of 24. Verify 17 and the correct marker in each completed run. Check that the standalone workflow is excluded from project-specific transfers.
5. In a disposable project give a temporary agent task and structure write access only to that project. Keep unrelated workspace tools off. Check both its approval setting and the user's rights. Create a task, set its duration and request an explicit Finish-to-Start link. Check that the new task depends on its predecessor. Row order alone cannot establish that link. Verify both counts and dates after reload. Disable the test agent and remove its extra rights when finished.

See the [Ollama context guide](https://docs.ollama.com/context-length), [Modelfile reference](https://docs.ollama.com/modelfile) and [chat API](https://docs.ollama.com/api/chat).
