# Process staffing, readiness and escalation

## Investigation

Process launch compiles a versioned definition into executable steps. The runtime integration resolves an executor for each step, builds durable assignments and a readiness report, and the launch owner prepares or commits the run. The process manager later handles dispatch failures, requested intervention, decisions and governed approvals. A blocked launch, a pending approval and a manager escalation are different outcomes. Diagnose each against its original run, step, attempt and available evidence.

Before this change the project staffing screen calculated candidate qualifications a second time. Its directory could label missing metadata as ready. Its HR button invoked deterministic preview again, and its assignment reason could attribute an algorithmic selection to HR. A past run already had durable assignments. A workflow could also delegate work or itself act as a process executor. Both paths need independent end-to-end proof.

A read-only review of the development instance found 81 runs, with 40 completed, 26 cancelled, 12 failed and three blocked. There were 35 step receipts requesting manager assistance. Two blocked Blazor writebacks received a launch-selected project block while their instructions called for a work item. The third blocked run had an unreconciled earlier mutation. Automatically replaying that mutation would risk a duplicate write. These observations describe this instance at the time of the review.

The 35 receipts belonged to 24 distinct runs across three definitions. Four of these runs eventually completed, 17 were cancelled and three remained blocked. Ten receipts carried the generic agent-blocked diagnostic. The more specific codes included four missing defect proofs, three unverified managed artifact references, three unreconciled earlier executions, three browser-to-host correlation failures and two permission requests. A missing proof warrants investigation. Its code alone cannot establish that the escalation was unnecessary.

## Architecture and implementation plan

1. Use the launch resolver as the authority for provider, role, skill, tool and host readiness. Report eligibility per step beside the candidate. Evaluate declared workspace requirements against effective access for the actual launch target before dispatch. Recheck at execution under the normal capability policy. An unverified resource must never become a grant.
2. Offer a previous run of the same definition and project scope as the source of a team. Reuse step, role and agent identities only. Load current provider, policy, tools, paths and skills. Reject missing or incompatible history explicitly. Keep the selected run in the launch identity so a retry cannot substitute another team.
3. Keep deterministic matching as the default. An explicit HR review gives the managed HR agent the server-computed eligible candidates and their relevant qualification evidence. Require structured, attributable recommendations. Check candidate membership and readiness again before using a recommendation. The operator remains responsible for starting the run. A failed reviewer must surface a recoverable error.
4. Inspect real escalation categories and reproduce failures with small synthetic inputs. Correct the owner that misclassified the work or lost the evidence. Preserve explicit approval, safe refusal, resource boundaries and finite recovery budgets. Keep business objectives, output names and acceptance criteria in the definition or launch input. Keep host- and stack-specific checks in the appropriate driver.
5. Validate fresh matching, explicit history, operator overrides, HR success and rejection, and the first dispatch. Exercise generic business work as well as distinct Blazor deliverables. Use isolated PostgreSQL and synthetic provider inputs. Observe the persisted terminal result and actual artifacts separately from any model's statement of success.

## Acceptance and validation

### Launch channels

In Project Structure, **Start process** opens the team review for the selected node. The operator can review assignments, costs and target, select a previous team or ask HR before confirming the launch. Reopening a saved preparation checks its caller, project lifetime and source node.

A scheduler plan can target a process definition and save its project scope, team source and staffing mode. The scheduler resolves readiness for the occurrence under the saved operator authority. A historical team is checked against the current definition, project lifetime and agent permissions. Acceptance checks the occurrence and takes a lock on the current schedule in the same database transaction as the process run. Disabling the schedule or changing the process target during HR assessment prevents the old preparation from starting. Each occurrence has its own launch intent. Recovery of the same occurrence retains the original intent and process run.

In the scheduler editor, pick a process, choose **Process project**, then set **Staffing for each occurrence** and **Previous team**. The HR option requests one assessment per occurrence when eligible candidates are available. Saving or editing the schedule does not contact the provider.

HTTP clients can use the same team options in the launch check and launch request and can page through eligible previous teams. [Request examples and retry responses](../process-team-launch-api.md)

For unattended launches an explicit HR request reserves its intent before invoking the reviewer. The durable receipt binds the caller, request, definition and version to the result. A concurrent caller can observe that work is pending. A confirmed failure requires an explicit new intent for a second paid review. An unconfirmed outcome remains pending so a host restart cannot issue a duplicate provider call. An abstention or a revoked qualification blocks the proposed launch. Acceptance of an eligible team checks the selected agents again.

The Process workspace offers **Review launch team** beside the normal launch action. The project structure offers the same choices in its assignment dialog. The initial selection comes from the launch resolver. A previous run supplies a team by step and role. The operator can ask HR to review either selection. An HR recommendation records its execution ID. Reviewing, loading history or opening the dialog cannot start the process.

In **Processes**, open the definition, select **Review launch team** and use **Team source** to choose a run. In Project Structure, select **Start process** on the node and pick a recent run in **Team source**. Review the resulting assignments and any blocked steps. Ask HR when a second assessment is useful. For example, two agents can have the same role while only one has the required skill and access to the output folder. The project dialog also supports replacing the executor of a specific step manually.

| Owner | Inputs and decisions |
| --- | --- |
| Process launch resolver | Compares active agent identities against each step, checks the configured provider, available skills, runtime tools, host capabilities and target access, then ranks eligible candidates. Identity provides a stable tie-break. |
| Folder readiness | Resolves the launch's delegated aliases, observes the host account's directory access and applies agent tool permissions. A new output directory needs a writable ancestor inside the same grant. The probe does not write a test file. |
| Team history | Queries durable agent assignments from this definition and project lifetime. Pagination happens after applying the scope and eligibility constraints. The identity projection reads step, role and agent. Current policy, paths, permissions and execution evidence come from the new launch. |
| Managed HR agent | Receives a bounded shortlist for each agent step through one structured provider call. Tool invocation is disabled. Its answer must cover each requested step once and may explicitly decline to select anyone. The server checks all selections against eligible identities. |
| Launch admission | Stores the chosen bindings and source run. Alternative candidates remain in the transient preview. Acceptance of a previously prepared selection checks the original identities again. An already accepted intent continues its original run. |

The shortlist and the request to calculate it are in-memory properties of the review. The durable payload and its fingerprint retain their historical representation when a launch has no previous team. Selecting a previous run adds its identity to the launch intent. A historical preparation fixture checks the exact serialized bytes and fingerprint after reading and saving it again.

Mandatory operations, target scope and role requirements belong in definition contracts. The generic process kernel does not need to know whether a role approves a purchase, reconciles inventory or builds a web app. Blazor-specific writeback and runtime receipts belong to their respective templates and drivers.

| Scenario | Expected observation |
| --- | --- |
| Algorithm selects a team | A ready role match is preferred; blocked candidates have specific reasons. Matching alone starts no paid HR run. |
| Reuse and recheck | A user can choose a previous team. Its identifiers survive preview and admission. A removed agent or newly inaccessible target is surfaced before work starts. A different project or definition cannot supply assignments. |
| HR review | An operator can request an attributable managed-agent assessment. Unknown candidates, missing roles, invalid model output and a provider failure cannot silently select an agent. |
| Recovery | Genuine policy, approval and exhausted retry decisions remain visible. A recoverable routing or execution problem can finish without manufacturing a successful result. |
| Enterprise work | A synthetic business workflow and process have independent terminal evidence and a usable output. A Blazor template follows the supplied objective, including tasks unrelated to games. |
| Verification | Distinguish deterministic regressions, real provider calls, durable PostgreSQL behavior and desktop interactions. Record which were actually exercised. |

## Live enterprise acceptance

Two synthetic purchase requests exercised the production OpenAI Responses adapter with isolated PostgreSQL storage. The standalone saved workflow classified a 2,400-dollar purchase as standard. The process ran its pinned child workflow and sent an 18,000-dollar purchase for review. A new read scope checked the stored outcomes, assignment and child identities, token counts and provider pricing. Both outcomes repeated on a second pass. The recorded cost across the four requests was USD 0.0008140. Review of the larger purchase is an expected branch of the purchase policy.

A separate two-step process delivered a small interactive page and verified it using native browser tools. Both steps completed on their first attempt. The evidence includes 31 tool receipts, a real click and a 1920 × 1080 screenshot of the incremented value. The 16 distinct Responses usage observations account for 214,153 input and 3,468 output tokens, with a calculated cost of USD 0.00661972.

Two integration scenarios loaded standard Blazor templates from isolated projects, then read the stored plans from a fresh scope. A stock reconciliation worksheet specified WASM, local data and CSV. A field-service calendar specified SSR, PostgreSQL and conflict detection. The tests verified the source object, objective, output root and artifact handoff in the contract, implementation, QA and writeback steps. These scenarios exercise planning for distinct applications.

The full standard Blazor delivery process also ran against a non-game work item. It resolved the requirements, implemented and published a delivery counter, exercised Increment and Reset through the browser, stopped the preview host and completed the project writeback. The independent integration assertions verified the persisted project structure and its usable runtime target. The four executed process steps completed with four accepted results and no blocked recovery actions. The published archive contains 263 verified assets. The 108 distinct recorded provider responses used 5,686,383 input tokens and 26,764 output tokens, at a calculated cost of USD 1.40015650 for this run.

The managed HR agent reviewed two candidates for publishing release notes through a real provider call. It chose the candidate with write access over the higher-scoring candidate without that access. Its stored run recorded the configured `gpt-6-luna` model, 2,018 input tokens, 108 output tokens, USD 0.00025580 and zero tool receipts. The operator's agent editor was used to configure the managed agent. An earlier test edited its managed source directly and used the original model; the cost for that first call was not retained.

Desktop verification at 1920 × 1080 covered the Process workspace and a project-launched process. A real pointer test found the structure inspector covering the canvas menu's **Start process** action. A second interaction found an empty team history had loaded in memory while the old button stayed on screen. The render key now includes the history and HR review state. The verified path opens the menu, selects a team source, prepares the launch, starts the reviewed run and recovers the original project link after reload. Candidate cards identify an algorithmic recommendation without attributing it to HR.

A PostgreSQL integration test gave two qualified delivery managers different assignments in past and current runs. The launch service honored the historical choice for both steps, retained a manual replacement for just one step and blocked reuse after the original agent lost tool rights. An independent repetition passed with the OpenAI API key absent. A component test also restored an older selected team before its page of history had arrived and verified that paging preserved exactly one selected option.

The Windows validation included 4,712 process and workflow unit cases and 354 component cases across the native host and the workflow, process and execution renderers. A further 156 integration and desktop browser cases covered persistence, recovery, team reuse and live execution. These 5,222 cases passed with zero skipped cases in the selected runs. The reviewed portability baseline and the rendering register were checked separately.
