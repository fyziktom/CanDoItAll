# Testing

`CanDoItAll.slnx` is the product build graph. It deliberately contains no test or
test-support projects. Local and bundle verification starts with the affected production
project and the narrowest owning test topic; it does not start with every test assembly.
Browser, live-process, long-running, Docker-host, runtime-portability, and quarantined
tests are separate lanes and must not be described as passing unless their exact commands
pass.

## Prerequisites

The primary solution covers provider-neutral Memory and its isolated provider drivers.
Native Cognitive Memory implementation tests run only in the standalone repository and
are not a prerequisite for this solution. The default build graph requires sibling
`CanDoItAll.Components` and `CanDoItAll.FileTools` repositories as documented in the root
README. DotNetWatch integration tests additionally require the sibling `CanDoItAll.Mcp`
repository.

When running the Linux stable gate in Docker, start the SDK container with `--init`.
Process-host tests deliberately orphan descendants; the container needs an init process
to reap them. A `sleep` entry point alone leaves zombies in the owned process group and
correctly causes process-cleanup assertions to fail.

## PostgreSQL test server

Database-backed tests require an explicitly isolated PostgreSQL 18 server through
`CANDOITALL_TESTS_POSTGRES_CONNECTION`. The availability helper fails on a missing
configuration, unavailable server or wrong major version. It never starts the development
Compose stack or probes the ordinary development database. Keep the test endpoint separate
from installed resources, the application on port 5032 and retained manual-provider data.
Leases create uniquely named databases and retain the existing bounded cleanup contract.
CI records `server_version_num` before its database lanes.

Linux CI uses the official Ubuntu archive and security sources over HTTPS before
installing PostgreSQL dependencies. Regional archive URLs are normalized to
`https://archive.ubuntu.com/ubuntu/`; security updates use
`https://security.ubuntu.com/ubuntu/`. The distribution suites and Ubuntu signing keys
are retained, with certificate and package-signature verification enabled. A fixed
third-party mirror is not required: its unavailability previously blocked dependency
setup across Linux runners. Index retrieval fails on any error, so a partial update
cannot silently reuse stale indexes. The application runtime image uses the same
sources; see [container operations](operations/containers.md).

For local runs reuse a suitable explicitly isolated PostgreSQL 18 test server, or provision
one temporary fixture for the development session if none exists. Reuse it across related
lanes through the existing database leases. Set the connection variable privately for the
test process. The role needs database-creation privileges and permission to terminate
connections during lease cleanup. On an isolated PostgreSQL 18 fixture, grant
`pg_signal_backend` and `pg_signal_autovacuum_worker` to a non-superuser test role so
`DROP DATABASE ... WITH (FORCE)` can also stop background workers. Record
`show server_version_num` and the sanitized endpoint in the test report.
Do not print the password-bearing connection string. An ignored `.env` can still override
a new Compose image default; follow the [migration runbook](../tools/dev/Migrate-PostgreSql16To18.md)
before changing any retained cluster.

## Development Build And Fixture Reuse

Local development and bundle execution use the standard `Debug` and `Release`
configurations. Refresh the same affected project's `bin/<configuration>` and
`obj/<configuration>` after source changes. Do not create bundle-, stage-, attempt- or
timestamp-named configurations, build-output trees, or copies of the full output graph.
Small run directories for reviewed logs/results are separate from compiled outputs.
Reuse existing fixed asset-mode, target-framework and runtime suffixes required by the
project; these bounded layouts do not justify adding a directory for each run.

Serialize builds and test launches that write the same outputs. Stop only an owned host
when its locks require a rebuild, then restart it from the refreshed standard output.
Source/package and Fast/Parity properties remain independent of configuration: run those
modes sequentially and rebuild when the selected properties change. A deleted or stale
assembly cannot justify `--no-build`; build-backed discovery must refresh it first.

For UI iteration, reuse the relevant application/sandbox dotnetwatch session when hot
reload is useful. Follow the managed DotNetWatch lifecycle when available. Watch/browser
iteration complements the final affected build and validation; it does not replace them.

Reuse an explicitly isolated PostgreSQL 18 test endpoint and bounded database leases.
The ordinary development application/database on 5032 is never a test fixture. Do not
start a Docker stack merely because a new bundle or stage begins. Provision a dedicated
fixture only when no suitable isolated fixture exists or the exact test requires its own
container, OS, topology or destructive lifecycle. Reuse an owned temporary fixture across
related lanes and remove it after its last use, including failure/cancellation/recovery.
Recorded historical custom configurations and dedicated stacks do not prescribe new ones.

## Bundle Resource Cleanup

Cleanup is part of bundle execution, including failed runs and crash recovery. Before
provisioning a fixture, inventory existing resources and record the exact resources owned
by this bundle and run. Preserve the ordinary application on port 5032, its database,
manual-provider data, unrelated useful containers, and installed MCP tools. A resource's
age or location under `.artifacts` is not evidence that it is disposable.

- Give temporary containers unique names and ownership labels identifying the bundle and
  run. Record container IDs, mounts, volume and network names, process IDs and start times,
  sanitized endpoints, and resolved temporary paths. Record which resources are shared,
  retained for another lane, or permanent installations.
- Put cleanup in `finally` or the fixture's disposal path. Release each resource after its
  last required use, including cancellation or failure. On resume, reconcile the saved
  ownership record with actual resources before creating replacements. Use automatic
  container removal where compatible with the required evidence capture.
- Stop owned test hosts and database processes before deleting their data. Inspect each
  container's current identity, labels, mounts and ports before stopping and removing it.
  Remove only its proven temporary volumes and networks, after checking that no retained
  container uses them. Never use global Docker prune, delete by age alone, or restart the
  shared Docker engine without authorization for the resulting interruption.
- Keep a small reviewed proof set: source identities, test discovery and results, relevant
  failure diagnostics, and necessary browser evidence. Preserve the evidence required to
  reconcile an unfinished gate. Delete owned database clusters, redundant archives,
  staging directories, duplicate build outputs and other bulk temporary data when no
  remaining proof depends on them. Verify each resolved deletion target stays inside its
  explicitly owned root and has no active consumer. Never delete the whole `.artifacts`
  tree; `mcp-installs` and active MCP shadow builds are installed tooling.
- Before declaring completion, verify owned containers and processes are gone, temporary
  ports are released, and disposable directories, volumes and networks were removed.
  Record cleanup outcomes and any deliberately retained proof. If Docker or another owner
  is unavailable, name the exact blocked resources and the required recovery action.
  Do not report successful cleanup or accumulate replacement fixtures without a bounded
  recovery and cleanup plan.

## Test Entry Points

| Entry point | Scope |
| --- | --- |
| `tests/Solutions/CanDoItAll.Tests.Unit.slnx` | Unit tests |
| `tests/Solutions/CanDoItAll.Tests.Components.slnx` | Component and component-host tests |
| `tests/Solutions/CanDoItAll.Tests.Integration.slnx` | HTTP, persistence, and cross-boundary integration tests |
| `tests/Solutions/CanDoItAll.Tests.Memory.slnx` | Provider-neutral Memory and AgentFramework Memory tests |
| `tests/Solutions/CanDoItAll.Tests.Playwright.slnx` | Browser automation only |
| `tests/Solutions/CanDoItAll.Tests.Stable.slnx` | Unit, Components, Integration, and both Memory projects |

The stable aggregate excludes the Playwright project. Its command filter also excludes
special traits because those tests remain in their owning assemblies for focused and
environment-specific execution. Test-support projects are transitive dependencies of
their owning test projects and are not standalone gates.

PostgreSQL fixture administration uses a separate 120-second command timeout for database
creation and cleanup. Disposal has one two-minute cancellation budget across connection
opening and the drop operation. Ordinary test connections retain their 15-second SQL
timeout. `DROP DATABASE` can wait for a server checkpoint: measured local cleanup exceeded
the former 60-second maintenance deadline while a checkpoint took 70.276 seconds, after
all test assertions had passed. A forced drop reporting SQLSTATE `55006` is logged and
retried once within the same budget to allow delayed session termination to finish.
Persistent or unrelated errors still fail explicitly. Keep this administrative budget
separate from application query, HTTP and measured workload deadlines.

The shared test bootstrap disables HTTP handler-expiry timers for its short-lived hosts.
A timer in `DefaultHttpClientFactory` can retain a disposed fixture's root service
provider when a singleton storage driver still references its typed client. Repeating
fixtures then retains their entire service graphs. The lifetime regression test resolves
the real storage drivers and requires the disposed provider to be collectible. This
fixture setting keeps HTTP handlers and request timeouts in place and leaves production
HTTP-client configuration unchanged.

## Local And Bundle Loop

For each implementation slice:

1. Build every changed production project directly.
2. Select the owning suite entry point from the table above.
3. Use an exact `FullyQualifiedName=<namespace>.<class>.<method>` filter when one behavior
   owns the change. Use a bounded `FullyQualifiedName~<topic>` filter or explicit `|`
   expression only when the change intentionally spans that topic.
4. State the expected discovery count before execution. Run `--list-tests` for every new
   or changed filter. Zero tests or a count different from the expectation invalidates
   the proof; data-driven case counts must be included in the expectation.
5. Execute the filtered tests. `--no-build --no-restore` is valid only after the owning
   test assembly has been refreshed for the current source state.

Example for a one-case provider-policy change:

```powershell
$affectedProject = "./src/MAF/Common/CanDoItAll.AgentFramework.Providers/CanDoItAll.AgentFramework.Providers.csproj"
$testSolution = "./tests/Solutions/CanDoItAll.Tests.Unit.slnx"
$testFilter = "FullyQualifiedName=CanDoItAll.Tests.Unit.AgentFramework.OpenAiRequestCompatibilityPolicyTests.Luna_chat_completions_function_tools_require_explicit_none"
$expectedDiscovery = 1

dotnet build $affectedProject --configuration Release /m:1
dotnet test $testSolution --configuration Release --list-tests --filter $testFilter /m:1
# Verify that discovery reports $expectedDiscovery test case before executing it.
dotnet test $testSolution --configuration Release --no-build --no-restore --filter $testFilter /m:1
```

Do not run an unfiltered test project or the stable aggregate merely because a bundle
phase completed. The bundle proof must record the production projects built, the exact
filter, expected and actual discovery counts, and the filtered result.

Provider-batch request timeouts include time spent in the queue. An expired request can
finish without invoking the batch executor, so timeout tests assert the caller's outcome
without first requiring an executor-start signal. Cover queue windows shorter and longer
than the request deadline. Apply the test's bounded wait to the assertion task itself;
otherwise a timeout from the test harness could satisfy the expected request exception.

Component tests that dispose rendered components while reusing a `BunitContext` must use
`DisposeRenderedComponentsAsync()` from `BunitContextLifecycleExtensions`. The helper
dispatches disposal and schedules asynchronous disposal callbacks on the renderer's
synchronization context. Regression tests cover a busy dispatcher and simultaneous
asynchronous disposal while keeping the context reusable.

When a component can render in the background, find the DOM element and dispatch its
event together inside `cut.InvokeAsync`. A render between `Find` and `Click` can replace
the event handler and make bUnit report `UnknownEventHandlerIdException`. Re-querying the
element outside the dispatcher does not close that race.

Wait for the resulting DOM as well as controller state when an owner refreshes a child
editor. A new concurrency token can be observable before the conflict controls render;
assert the conflict notice and its ready state inside `WaitForAssertion` before acting.

Credential-disclosure tests use a distinct synthetic password sentinel when the saved
profile is inspected but not connected. CI may give its database role the same username
and password; searching for that password in an otherwise safe username or descriptor
would be a false positive. Keep the sentinel-absence and native credential-retention
assertions, and use the fixture connection separately for physical-database checks.

Runtime launch approval tests verify the operator's frozen command, launch mode and
working directory. Agent projections retain separate path and command redaction tests.

Workflow canvas preview tests must wait until the supplied definition name appears in
`workflow-canvas-name` before starting the preview. The toolbar renders while
`OnInitializedAsync` is still loading secrets; button existence alone does not prove
that `OnParametersSetAsync` has replaced the initial empty draft. Use the shared
`RunWorkflowCanvasPreviewAsync` test helper to wait for that state and await the click.

In bUnit 2.7.2, synchronous `Click()` discards the event-dispatch task. Use
`await ClickAsync()` before asserting callback effects, including the absence of a
second intent; a busy dispatcher can otherwise leave the click queued during the
assertion. For an event that awaits a scripted query, capture the `ClickAsync()` task,
assert the pending state, complete the query, then await the click before the next
action. Use `WaitForAssertion` for the resulting rendered state. See bUnit's
[event-handler completion guidance](https://bunit.dev/docs/interaction/trigger-event-handlers.html).

For editors loaded asynchronously after a selection, wait for the editor form or tabs
before using them. A catalog tree and the selected record's heading can render while
the editor is still loading. Await the selection's `ClickAsync()` task, then verify
editor readiness; a heading-only assertion does not establish that readiness. The
provider profile seam tests exercise both initial loading and a delayed selection.

In browser tests, an already-selected row's `aria-pressed=true` is not an acknowledgement
of another click. Skip redundant selection or wait for the actual resulting transition;
otherwise its delayed handler can replace an input immediately after Playwright fills it.
When releasing a controlled response while the user types, acknowledge the edit in the
native owner before releasing it. The chat submission browser host observes that state
on the renderer without changing it.

### Processes UI slice

Build Processes.UI, the native Processes module and Web directly, followed by the
[independent sandbox](../src/Sandboxes/CanDoItAll.Processes.UiSandbox/README.md) in both
`ProcessesAssetMode=Parity` and `ProcessesAssetMode=Fast`. Reuse standard Debug/Release
outputs and rebuild each asset mode sequentially before its browser cases. Set
`CANDOITALL_TEST_CONFIGURATION` to the same value for browser child hosts.
Production and native tests use an explicitly isolated PostgreSQL 18
endpoint; the sandbox itself does not require a database.

| Owning project | Focused selection | Proof |
| --- | --- | --- |
| `tests/Components/CanDoItAll.Processes.UI.Tests` | `FullyQualifiedName~CanDoItAll.Tests.Components.ProcessesUI` | Complete light renderers, raw drafts, independent canvas identities, real Markdown files, public and transitive dependency guards |
| `tests/Components/CanDoItAll.Tests.Components` | `FullyQualifiedName~ProcessWorkspaceShellTests\|FullyQualifiedName~ProcessRunFilesDialogTests\|FullyQualifiedName~ProcessRunCancellationActionTests\|FullyQualifiedName~ChatWorkspacePanelTests\|FullyQualifiedName~AgentExecutionActivityStatusTests\|FullyQualifiedName~ProjectStructurePageProcessLaunchScopeTests` | Native composition, controlled completion ordering, launch and cancellation, chat/voice/context and Workbench opening lifetime |
| `tests/Unit/CanDoItAll.Tests.Unit` | `FullyQualifiedName~ProcessDefinitionCatalogProjectionTests\|FullyQualifiedName~ProcessProjectionPipelineTests\|FullyQualifiedName~ProcessLaunchAtomicCommitTests\|FullyQualifiedName~ProcessLaunchAgentOperationTests\|FullyQualifiedName~ProcessLaunchProducerRequestTests\|FullyQualifiedName~ProcessRuntimeOperatorApplicationServiceTests\|FullyQualifiedName~ProcessRunFileScopeProviderTests\|FullyQualifiedName~ProcessRunFilesCoordinatorTests\|FullyQualifiedName~ProjectStructureProcessLaunchSourceSnapshotMapperTests\|FullyQualifiedName~ProjectStructureProcessLaunchContextBuilderTests` | Actual affected owner and direct Workbench consumer regression floor |
| `tests/Integration/CanDoItAll.Tests.Integration` | `FullyQualifiedName~Maf122ProcessExecutionIntegrationTests\|FullyQualifiedName~Maf122WorkflowProcessIntegrationTests\|FullyQualifiedName~ProcessLaunchProducerApiTests` | Real workflow/process execution, result/artifact, caller-intent and retained API receipt boundaries |
| `tests/Playwright/CanDoItAll.Tests.Playwright` | `FullyQualifiedName~ProcessesSandboxBrowserTests\|FullyQualifiedName~ProcessNativeBrowserTests\|FullyQualifiedName~ProcessShellSmokeTests` | Source/published Fast and Parity, all eight tabs, actual canvas/diagram/chart/file/chat assets, native launch/chat/files/cancellation and original route/canvas controls |
| `tests/Playwright/CanDoItAll.Tests.Playwright` | `FullyQualifiedName~ProcessWorkbenchBrowserTests\|FullyQualifiedName~ProcessVoiceBrowserTests` | Reviewed native workflow launch with delivered project link, plus actual voice ownership under permitted, denied and delayed browser media |

Count expanded theories and partial test files before discovery. The browser host publishes
from current mode-specific outputs; rebuild the selected mode before its sandbox cases.
It launches owned processes on ephemeral loopback ports and removes their owned fixtures.
Native upstream inference uses an explicit-free loopback fixture, not an external provider.
The lightweight test project belongs to Components and Stable and all explicit CI component
selections, never to the product solution. See the [boundary record](architecture/processes-ui-boundary.md)
for renderer owner placement and historical proof limits. The PC3 section below supersedes
that record's request-local authoring storage limitation.

### Processes durable authoring (PC3)

Use the [native owner record](architecture/processes-authoring-pc3.md) and
[source-addressed validation](validation/processes-authoring-pc3.md) for the current
durability contract. The native client uses ordinary scopes for all five editor families;
a retained projection service or sandbox dictionary does not prove a saved definition.

PC3's historical configuration was `ProcAuthoringPC3`; new work reuses Debug/Release.
Build the changed native
Application, Persistence, module, UI, canonical migration and Web projects, then refresh
the owning test assemblies. Set `CANDOITALL_TEST_CONFIGURATION` consistently for browser
child hosts and reuse the explicitly isolated PostgreSQL 18 test endpoint described above.

| Project | Focused selection | Oracle |
| --- | --- | --- |
| Integration | `FullyQualifiedName~ProcessAuthoring` | Independent native scopes, all commands, complete semantic preservation, CAS/replay/commit faults, immutable publication, exact preparation/child meaning, lifecycle and populated migration |
| Integration | `FullyQualifiedName~ProjectTransferOwnerInspectionTests` | New head/publication/receipt residue cannot be silently lost during unsupported transfer |
| Integration | `FullyQualifiedName~ProjectStructureAgentIntegrationTests\|FullyQualifiedName~ProjectStructureTaskHttpBoundaryTests` | Existing direct native project launches and child recovery without a separate optional admission; typed links and HTTP compatibility |
| Integration | `FullyQualifiedName~ApiDocumentationCoverageTests` | Descriptions and enum values remain complete for every API family after public projection changes |
| Unit | `FullyQualifiedName~ProcessAuthoringSemanticCoverageTests` | Hidden-field review manifest, partial child-mapping refusal and legacy identity compatibility for every distributed definition |
| Components | `FullyQualifiedName~CanDoItAll.Tests.Components.Processes` | All host partials/editor states, pending and newer reads, opening retirement, raw drafts, receipts and reachable recovery |
| Components | `FullyQualifiedName~ProjectStructurePageAssetAndActivationTests\|FullyQualifiedName~ProjectStructurePageProcessLaunchScopeTests` | Native project-run assets, transient source identities and late UI dispatch retain the correct launch/file scope |
| Playwright | `FullyQualifiedName~ProcessAuthoringBrowserTests\|FullyQualifiedName~ProcessAuthoringMultiSessionBrowserTests\|FullyQualifiedName~ProcessAuthoringRestartBrowserTests` | Real native edits, independent browsers, postcommit recovery, actual canvas/imports and new OS-process PID with exact prepared execution |

Keep the Processes UI regression floor above and expand it from current callers. PC3's
native impact includes execution/catalog authority, prepared admissions, variable drivers,
Workbench launch context/mapping, project lifecycle and transfer/migration consumers.
The validation record distinguishes discovery from dynamic theory expansion and lists the
actual filters; its counts are evidence for that candidate, not permanent constants.
Native compatibility tests must retain commit-time refusal after deletion/recreation or
archive and prevent exact lookup from crossing projects or lifetimes. Test classes whose
owned fixtures write template files carry `Category=HostPlatform`; include
`HostPlatformTestClassificationTests` when adding or changing those fixtures.

Workbench opening tests hold the preparation read and verify that both Continue and direct
submission wait for the captured context. Keep the same-project reopen and project-navigation
cases, and drive manager chat through the actual input event and Send callback. Browser
readiness must observe the loaded manager selector before typing into its composer.

Rebuild Fast and Parity sequentially before each mode's source/published browser cases.
Run browser hosts after builds complete, since an owned Web process can lock the standard
output just like an ordinary application. Restart tests stop only their owned PID and keep
the same isolated database/profile while starting a new PID. Timing decorators can delay
or lose a native result; they must not supply stored projections or replace the owner.

The canonical `has-pending-model-changes` check, additive/idempotent migration SQL review,
transfer/model coverage, fresh portability enforcement and documentation checks close the
schema work. PC3's native persistence/composition/launch changes trigger the one frozen
Broad Stable gate below. Browser and actual process-restart proof remain separate.

### Scheduler UI slice

Build SchedulerPlanner.Contracts, SchedulerPlanner.UI, SchedulerPlanner.Presentation, the
SchedulerPlanner module, Web and the [sandbox](../src/Sandboxes/CanDoItAll.SchedulerPlanner.UiSandbox/README.md)
directly in standard Debug/Release configurations. Set
`CANDOITALL_TEST_CONFIGURATION` to the same configuration for browser child hosts.
Use task-owned PostgreSQL for owner/page/browser lanes. Never reuse the ordinary application.
Build-backed `--list-tests --filter` must confirm the expected count before execution.

| Owning project | Filter | Proof |
| --- | --- | --- |
| `tests/Components/CanDoItAll.SchedulerPlanner.UI.Tests` | `FullyQualifiedName~CanDoItAll.Tests.Components.SchedulerPlanner` | Light renderer, draft revisions, read fences, admission, scenarios and dependency guard |
| `tests/Components/CanDoItAll.Tests.Components` | `FullyQualifiedName~SchedulerPlannerPageTests` | Real production composition and contextual Agent integration |
| `tests/Unit/CanDoItAll.Tests.Unit` | `FullyQualifiedName~Scheduler` | Contract forwarding, installed Quartz boundaries, Agent acknowledgement and existing authorization consumers |
| `tests/Integration/CanDoItAll.Tests.Integration` | `FullyQualifiedName~Scheduler` | Actual persistence/transaction, post-commit faults, cascade/admission and existing fire/source authority consumers |
| `tests/Playwright/CanDoItAll.Tests.Playwright` | `FullyQualifiedName~SchedulerBrowserTests` | Real Web owner journey and sandbox native canvas, multiple surfaces, raw input, lifecycle and assets |

The lightweight project is included in Components/Stable solutions and all CI component
selections, never the product solution. See the [boundary evidence](architecture/scheduler-ui-boundary.md)
for the exact last executed counts and development-loop samples. Broad Stable remains
subject to the named invalidation rules below.

### Plugins UI slice

Build Plugins.Contracts, Plugins.UI, Plugins.Presentation, the Plugins module,
Web and the [sandbox](../src/Sandboxes/CanDoItAll.Plugins.UiSandbox/README.md) directly.
Reuse standard Debug/Release outputs, setting
`CANDOITALL_TEST_CONFIGURATION` to the same value for browser child hosts.

| Owning project | Focused selection | Proof |
| --- | --- | --- |
| `tests/Components/CanDoItAll.Plugins.UI.Tests` | `FullyQualifiedName~CanDoItAll.Tests.Components.Plugins` | Complete renderer, raw drafts, reads, effect admission, scenarios and dependency guards |
| `tests/Components/CanDoItAll.Tests.Components` | `FullyQualifiedName~PluginsPageTests\|FullyQualifiedName~PluginsPageDraftRegressionTests` | Existing real-owner page journeys and failing-first draft regressions |
| `tests/Integration/CanDoItAll.Tests.Integration` | `FullyQualifiedName~PluginsUiOwnerReceiptTests` | Actual package/connection/grant/OAuth/restart commit stages, limits, cleanup and HTTP contract compatibility |
| `tests/Integration/CanDoItAll.Tests.Integration` | `(FullyQualifiedName~PluginCatalogIntegrationTests&FullyQualifiedName!~Docker_qdrant_plugin_workflow_live_proof)\|FullyQualifiedName~PluginsOwnerPersistenceTests` | Existing production permission, OAuth, package, runtime activation and persistence behaviors |
| `tests/Playwright/CanDoItAll.Tests.Playwright` | `FullyQualifiedName~PluginsBrowserTests` | Real `/plugins` route, controlled EF read-back, bounded actual InputFile upload, owned restart and complete sandbox |

Derive counts from source and confirm discovery before each changed selection.
The existing simulation MemberData uses complex descriptors: discovery lists one
theory, while execution expands its six source rows. Record both counts explicitly.
The opt-in Docker live proof's early return is not live evidence; select it only
with its explicit host prerequisite. Use isolated PostgreSQL 18 and package paths
for owner/page/browser tests. The lightweight project is selected by Components,
Stable and current component CI shards. See the [receipt](architecture/plugins-ui-boundary.md).

### TestLab UI slice

Build the TestLab.Contracts, TestLab.UI and TestLab module projects directly, followed by
affected composition/consumer projects and Web. The standalone
[TestLab sandbox](../src/Sandboxes/CanDoItAll.TestLab.UiSandbox/README.md) uses the same
renderer and Parity assets without production DI or a database.

| Owning project | Focused filter | Proof |
| --- | --- | --- |
| `tests/Unit/CanDoItAll.TestLab.Tests/CanDoItAll.TestLab.Tests.csproj` | `FullyQualifiedName~TestLabSessionTests` | Production session, controlled reads/writes, origin and admission fencing, reconciliation |
| `tests/Components/CanDoItAll.TestLab.UI.Tests/CanDoItAll.TestLab.UI.Tests.csproj` | `FullyQualifiedName~CanDoItAll.Tests.Components.TestLab` | Real renderer, form input/validation, scenario storage and dependency closure |
| `tests/Components/CanDoItAll.Tests.Components/CanDoItAll.Tests.Components.csproj` | `FullyQualifiedName~TestLabNotificationTests\|FullyQualifiedName~TestLabReconciliationTests\|FullyQualifiedName~OwnerPostcommitPageTests` | Real page/session notification semantics with a controlled owner; real owner form, postcommit identity, refusal and controlled read-back |
| `tests/Integration/CanDoItAll.Tests.Integration/CanDoItAll.Tests.Integration.csproj` | `FullyQualifiedName~TestLabOwnerPersistenceTests\|FullyQualifiedName~ResourceTestLabAdmissionIntegrationTests\|FullyQualifiedName~OwnerPostcommitPersistenceTests` | PostgreSQL schema, restart, profiles, lifetimes and postcommit behavior |
| `tests/Playwright/CanDoItAll.Tests.Playwright/CanDoItAll.Tests.Playwright.csproj` | `FullyQualifiedName~TestLabBrowserTests` | Production aggregate and navigation, held read-back, real Activity failure, standalone assets |

Also discover the affected CRM/HR responsible-party, Workbench projection and Project
Structure tests from current references. Keep the bounded shell lifecycle regressions and
production Collaboration browser journey when changing the shared shell. Confirm actual
case counts with `--list-tests` before execution. The mixed owner classes intentionally
retain Resources rows; running a bounded whole class avoids silently missing theory data.

Use the explicit isolated PostgreSQL 18 endpoint and leave external browser base URLs
unset. Reuse standard Debug/Release outputs and serialize builds against an owned running
host; set `CANDOITALL_TEST_CONFIGURATION` to the chosen standard browser child configuration.
The test-only TestLabBrowserFixture uses the real Web entry point and standard-input
controls, with no fault routes or production switches. The light test project is included
in Components/Stable and the actual CI shards. See the
[boundary record](architecture/testlab-ui-boundary.md) for proof and measurement provenance.

The light lane also covers a real responsible-party selector change during committed
read-back, later explicit save versus read-only retry, global saved-party fallback and
stale reference completion. The sandbox browser journey checks those controls and fresh
operation completion. Keep the historical extraction receipt separate from corrective
test runs; unchanged persistence or shell cases are not new proof unless executed.

### Collaboration UI slice

Build the affected contracts, UI, module and Web projects directly, then the standalone
`src/Sandboxes/CanDoItAll.Collaboration.UiSandbox/CanDoItAll.Collaboration.UiSandbox.csproj`.
The sandbox is outside the product solution; its browser test project reference builds it
for browser proof. The lightweight suites are included in Unit/Components/Stable and the
component CI shards. They do not depend on a running production host.

| Project | Bounded filter | Purpose |
|---|---|---|
| `tests/Unit/CanDoItAll.Collaboration.Tests/CanDoItAll.Collaboration.Tests.csproj` | `FullyQualifiedName~CanDoItAll.Tests.Unit.Collaboration.` | Scripted read/write races, drafts, bounded transcript paging, selection and message links |
| `tests/Components/CanDoItAll.Collaboration.UI.Tests/CanDoItAll.Collaboration.UI.Tests.csproj` | `FullyQualifiedName~CanDoItAll.Tests.Components.Collaboration.` | Real renderer, scenarios, validation and dependency guards |
| `tests/Components/CanDoItAll.Tests.Components/CanDoItAll.Tests.Components.csproj` | `FullyQualifiedName~CollaborationHostTests\|FullyQualifiedName~MainLayoutCollaborationTests\|FullyQualifiedName~CollaborationReconciliationTests` | Real page, owner and shell over PostgreSQL; controlled real-form draft retention and accepted mark-read completion |
| `tests/Integration/CanDoItAll.Tests.Integration/CanDoItAll.Tests.Integration.csproj` | `FullyQualifiedName~CollaborationIntegrationTests\|FullyQualifiedName~CollaborationSnapshotTests` | Save boundary, submission collisions, observers, history upgrade, restart, bounded SQL and concurrent appends |
| `tests/Playwright/CanDoItAll.Tests.Playwright/CanDoItAll.Tests.Playwright.csproj` | `FullyQualifiedName~CollaborationBrowserTests\|FullyQualifiedName~CollaborationSandboxBrowserTests` | Production writes/read-back and independent sandbox journeys at 1600 × 1000 |
| `tests/Unit/CanDoItAll.Tests.Unit/CanDoItAll.Tests.Unit.csproj` | `FullyQualifiedName~CollaborationDbContextTests\|FullyQualifiedName~ProjectStructureUrlCodecTests\|FullyQualifiedName~ProcessReworkIncidentTests` | Database mapping, authorized object navigation, Gantt selection and rework eligibility |
| `tests/Components/CanDoItAll.Tests.Components/CanDoItAll.Tests.Components.csproj` | `FullyQualifiedName~PrivateConversation` | Agent disclosure, stale history, independent requests, voice capture and cancellation |
| `tests/Integration/CanDoItAll.Tests.Integration/CanDoItAll.Tests.Integration.csproj` | `FullyQualifiedName~PrivateConversation\|FullyQualifiedName~MigrationBootstrapIntegrationTests\|FullyQualifiedName~MigrationAuthorityIntegrationTests` | Membership epochs, tags, receipts, archive, process advice and migration authority |
| `tests/Playwright/CanDoItAll.Tests.Playwright/CanDoItAll.Tests.Playwright.csproj` | `FullyQualifiedName~SharedWorkspaceBrowserTests.Private_conversations` | Isolated shared accounts, project permissions, tasks, archive, local model endpoint and synthetic Chromium audio |

The Linux Chromium gate also runs the private inbox isolation and shared API
grant scenarios. The inbox scenario checks task labels separately for a project
editor, a reader without Gantt access, and the same reader after project access
is revoked and restored. The API scenario exercises membership changes, retries
and attachment metadata with isolated accounts. Both run without live model keys.

Run `FullyQualifiedName~SharedWorkspaceBrowserTests.Private_read_only_thread` for
recipient-bound links, revocation in an open tab, forwarded URLs, new messages,
group history and preserving a message anchor across failed and successful sign-in.
Run `FullyQualifiedName~PersonalConversationBrowserTests` and
`FullyQualifiedName~PersonalFloatingChatBrowserTests` for local navigation, lazy
history, saved display preferences and exact marker jumps. Verify the underlying
query with `FullyQualifiedName~FileSandboxWorkspaceChatProjectionStoreTests` and
the permission and file recovery cases with `FullyQualifiedName~PersonalConversationAccessTests`.

The [private conversation surface](architecture/collaboration-private-conversations.md)
uses ordinary shared accounts. Keep the private browser filter separate from live
provider qualification. Its local HTTP fixture records only synthetic requests, and
its Chromium process uses a synthetic microphone. The dedicated Collaboration unit
and renderer filters above already include the private session and picker cases.

Also discover and run `FullyQualifiedName~PrivateAgentLedgerTests|FullyQualifiedName~CollaborationLoadTests`
in the integration project. The latter uses PostgreSQL plans and serialized response
sizes for 10,000 and 100,000 messages. Use the detailed console logger for measurements.
Run `FullyQualifiedName~ConversationApiScopeTests` in the general unit project and
`FullyQualifiedName~SharedWorkspaceBrowserTests.Private_conversation_api_` in the
Playwright project to verify shared HTTPS, SSE, revocation, and disabled and personal hosts.

For personal workspace coverage run `FullyQualifiedName~PersonalConversationAccessTests`
in the integration project. In Playwright run `FullyQualifiedName~PersonalConversationBrowserTests`
and `FullyQualifiedName~PersonalFloatingChatBrowserTests` for the tool rail, participant cards,
draft preservation and resuming an existing floating session. Use
`FullyQualifiedName~SharedWorkspaceBrowserTests.Private_chat_files` to check a direct
document and image, independent draft, thumbnail, FileTools preview and download across accounts.
The journey continues into a group. A third account must accept before viewing files,
then download exact bytes after reload. Verify selective recovery of duplicate names,
an ordinary text message identical to a filename and exclusion of later direct messages.
The group membership journey tests both invitation scopes, removal with an open preview
and retirement of earlier read-only links.
The scanner fixture checks the expected bytes. To forward them to a real local ClamAV daemon,
set `CANDOITALL_TESTS_CLAMD_PORT` to its loopback port for this test process.

For shared **Ask AI**, run `FullyQualifiedName~PrivateAgentLedgerTests` to check that
each active member can read the quoted messages and selected uploads, including
after a rejoin without history. For the private **Agents** panel, run
`FullyQualifiedName~PrivateConversationAgentTests` in the host component project.
Check same-name versions, retained selections after paging, attachments without
message text and failure of one agent without posting another agent’s reply.

For paid text-provider qualification use the filters
`FullyQualifiedName~SharedWorkspaceBrowserTests.Live_private_chat_across` and
`FullyQualifiedName~SharedWorkspaceBrowserTests.Live_private_summary` separately.
Set `CANDOITALL_LIVE_PRIVATE_CONVERSATIONS=1` and supply `OPENAI_API_KEY` in the
process environment. Load `qwen3:4b` in the local Ollama service on loopback port 11434
before the run. Each test uses an isolated shared host and synthetic accounts. The
first calls the OpenAI and Ollama agents. The second calls OpenAI in a private Simple Chat.
Test price fixtures are illustrative. Check per-agent provider and token records
in `output/playwright/collaboration-review/private-live-agents.json` and the private
Simple Chat result in `private-live-summary.txt`. Check timestamps against the current
run before using these files as evidence. Never commit credentials or host logs.

With the same explicit provider opt-in, run these Playwright filters separately with synthetic data.

| Filter after `FullyQualifiedName~` | Verify |
| --- | --- |
| `SharedWorkspaceBrowserTests.Live_private_project_discussion` | Two accounts, two providers, a 57-message discussion, approved sections and the saved project block |
| `SharedWorkspaceBrowserTests.Live_conversation_workflow` | Two accounts, earlier XLSX and text evidence, a withheld attachment and a late message. An OpenAI workflow stores the full proposal outside the 512-character inline history. Verify the edited block, two separately confirmed Gantt tasks, asset placement, access checks and the project task API. Inspect `private-workflow.json` for the single billed run. |
| `SharedWorkspaceBrowserTests.Live_private_group_evidence_survives_paging_and_reaches_only_the_reviewed_agents` | Two signed-in browser contexts, selective transfer into a group, stale preview rejection, two OpenAI agents comparing PNG and XLSX, then Ollama reading the earlier workbook without recent messages |
| `PersonalAgentSummaryLiveBrowserTests` | Single-user selection and saved project content |
| `SharedWorkspaceBrowserTests.Live_private_task_draft` | Two senders and an invited third account, different values in a PNG and XLSX copied into the group, excluded message and unsent draft, Gantt assignment, one task and two verified child assets |
| `SharedWorkspaceBrowserTests.Live_private_voice` | Real OpenAI read-aloud with synthetic text, replay as Chromium microphone input, declined consent, interim captions and reviewed draft without posting |
| `SharedWorkspaceBrowserTests.Live_private_tag` | Chosen range, existing label, invalidated preview and explicit save of an edited proposal |

The group evidence test provisions synthetic accounts and signs them in on the isolated host.
Verify that both users see the replies after reload, the original direct chat remains
separate and the unchecked team file is absent from the request preview.
Check the current run’s `output/playwright/collaboration-review/private-group-evidence.json`
for the transfer count and one usage record per agent. The test checks the preview,
reported provider usage and reply content. It does not capture raw provider traffic.

Use `--list-tests` and compare source-derived counts before each new filter, then execute
the same filter on current assemblies. The existing `CollaborationDbContextTests` is the
five-case mapping/token compatibility baseline. PostgreSQL lanes use only the isolated
server described above. The browser fixture owns its random port and disposable database;
leave `CANDOITALL_PLAYWRIGHT_BASEURL` unset to prevent attaching to another application.

The production history journey seeds 10,000 messages in the fixture's database, opens
the last 50 and inserts a new message between two backward requests. Check the exact
151 rows, retained position, unsent draft, linked and missing messages and explicit
read-back. The sandbox separately exercises keyboard paging and a late image resize.
For a history schema change, also verify
`FullyQualifiedName~MigrationBootstrapIntegrationTests|FullyQualifiedName~MigrationAuthorityIntegrationTests`
in the integration project and run the complete migration model check.

When an owned developer app locks the output, stop it, rebuild the same Debug/Release
outputs and restart it. Set `CANDOITALL_TEST_CONFIGURATION` to match the chosen standard
configuration for the browser child host. Preserve the selected SDK/dependency mode.

See [the boundary record](architecture/collaboration-ui-boundary.md) and
[sandbox README](../src/Sandboxes/CanDoItAll.Collaboration.UiSandbox/README.md).

### Prompt Gallery UI slice

For changes under `src/UI/CanDoItAll.Prompts.UI`, `src/Modules/CanDoItAll.Modules.Prompts.Contracts`,
the Prompt Gallery hosts in `src/Modules/CanDoItAll.Modules.Prompts` or the
`src/Sandboxes/CanDoItAll.Prompts.UiSandbox` host, build the changed production projects and run
the owning slices with a stated discovery count:

```powershell
dotnet build ./src/Modules/CanDoItAll.Modules.Prompts/CanDoItAll.Modules.Prompts.csproj --configuration Release /m:1
dotnet build ./src/Sandboxes/CanDoItAll.Prompts.UiSandbox/CanDoItAll.Prompts.UiSandbox.csproj --configuration Release /m:1
dotnet test ./tests/Solutions/CanDoItAll.Tests.Unit.slnx --configuration Release --list-tests --filter "FullyQualifiedName~CanDoItAll.Tests.Unit.Prompts." /m:1
dotnet test ./tests/Solutions/CanDoItAll.Tests.Unit.slnx --configuration Release --no-build --no-restore --filter "FullyQualifiedName~CanDoItAll.Tests.Unit.Prompts." /m:1
dotnet test ./tests/Solutions/CanDoItAll.Tests.Components.slnx --configuration Release --list-tests --filter "FullyQualifiedName~CanDoItAll.Tests.Components.Prompts." /m:1
dotnet test ./tests/Solutions/CanDoItAll.Tests.Components.slnx --configuration Release --no-build --no-restore --filter "FullyQualifiedName~CanDoItAll.Tests.Components.Prompts." /m:1
```

The trailing dot keeps the unrelated `PromptsDbContextTests` out of the Unit filter. Browser
evidence for the production page is `FullyQualifiedName~PromptGalleryBrowserTests` in the
Playwright project; the sandbox is exercised through `PromptsSandboxTests` and manually via
[its README](../src/Sandboxes/CanDoItAll.Prompts.UiSandbox/README.md).

For changes under `src/UI/CanDoItAll.CrmHr.UI`, the CRM / HR Home host in
`src/Modules/CanDoItAll.Modules.CrmHr` (`CrmHrHomePage`, `CrmHrHomeReadSession`,
`CrmHrHomePresentationMapper`) or the `src/Sandboxes/CanDoItAll.CrmHr.UiSandbox` host, build the
changed production projects and run the Home topic with a stated discovery count:

```powershell
dotnet build ./src/Modules/CanDoItAll.Modules.CrmHr/CanDoItAll.Modules.CrmHr.csproj --configuration Release /m:1
dotnet build ./src/Sandboxes/CanDoItAll.CrmHr.UiSandbox/CanDoItAll.CrmHr.UiSandbox.csproj --configuration Release /m:1
dotnet test ./tests/Solutions/CanDoItAll.Tests.Unit.slnx --configuration Release --list-tests --filter "FullyQualifiedName~CanDoItAll.Tests.Unit.CrmHr.CrmHrHome" /m:1
dotnet test ./tests/Solutions/CanDoItAll.Tests.Unit.slnx --configuration Release --no-build --no-restore --filter "FullyQualifiedName~CanDoItAll.Tests.Unit.CrmHr.CrmHrHome" /m:1
dotnet test ./tests/Solutions/CanDoItAll.Tests.Components.slnx --configuration Release --list-tests --filter "FullyQualifiedName~CanDoItAll.Tests.Components.CrmHr.CrmHrHome" /m:1
dotnet test ./tests/Solutions/CanDoItAll.Tests.Components.slnx --configuration Release --no-build --no-restore --filter "FullyQualifiedName~CanDoItAll.Tests.Components.CrmHr.CrmHrHome" /m:1
```

The existing Home facts on the real component harness (`OpportunityBoardTests.Home_page_surfaces_open_pipeline_preview`,
`CrmHrPrivacyBoundaryTests.Home_and_workforce_routes_surface_sensitive_handling_and_history`) and
`CrmHrNavigationTests` stay the composition baseline. Browser evidence for the production route
is `FullyQualifiedName~CrmHrHomeBrowserTests` in the Playwright project; the sandbox is exercised
through `CrmHrHomeSandboxTests` and manually via
[its README](../src/Sandboxes/CanDoItAll.CrmHr.UiSandbox/README.md).

For the account summary and activity history surfaces (`Accounts/`, `Activity/` in the
rendering library, the `AccountSummaryPanel` and `InteractionTimeline` adapters, the two
presentation mappers, or the `/crm-hr/account-activity` sandbox specimen), run the topic with a
stated discovery count; the filters select the mapper, surface, adapter, sandbox and boundary
classes by their `CrmHrAccount` and `CrmHrActivity` prefixes:

```powershell
dotnet test ./tests/Solutions/CanDoItAll.Tests.Unit.slnx --configuration Release --no-build --no-restore --filter "FullyQualifiedName~CanDoItAll.Tests.Unit.CrmHr.CrmHrAccount|FullyQualifiedName~CanDoItAll.Tests.Unit.CrmHr.CrmHrActivity" /m:1
dotnet test ./tests/Solutions/CanDoItAll.Tests.Components.slnx --configuration Release --no-build --no-restore --filter "FullyQualifiedName~CanDoItAll.Tests.Components.CrmHr.CrmHrAccount|FullyQualifiedName~CanDoItAll.Tests.Components.CrmHr.CrmHrActivity" /m:1
```

The CRM, Directory and Workforce pages compose the adapters, so the whole CRM / HR Components
topic (`FullyQualifiedName~CanDoItAll.Tests.Components.CrmHr.`) is the composition baseline for
an adapter change. Browser evidence is `FullyQualifiedName~CrmHrAccountActivityBrowserTests`
(account summary and activity in the CRM workspace, the Directory timeline host, and the
conversion mutation clicked once on the interactive summary); `CrmHrSensitiveDataFlowTests`
exercises the Directory activity tab as well. The three timeline owners read through
`CrmHrActivityHistorySession` (`FullyQualifiedName~CanDoItAll.Tests.Unit.CrmHr.CrmHrActivityHistorySessionTests`).

For the CRM Financials surface (`Financials/` in the rendering library, `CrmFinancialsPanel`,
`CrmFinancialsReadSession`, `CrmFinancialsPresentationMapper`, or the `/crm-hr/financials`
sandbox specimen), run:

```powershell
dotnet test ./tests/Solutions/CanDoItAll.Tests.Unit.slnx --configuration Release --no-build --no-restore --filter "FullyQualifiedName~CanDoItAll.Tests.Unit.CrmHr.CrmFinancials|FullyQualifiedName~CanDoItAll.Tests.Unit.CrmHr.CrmHrFinancials" /m:1
dotnet test ./tests/Solutions/CanDoItAll.Tests.Components.slnx --configuration Release --no-build --no-restore --filter "FullyQualifiedName~CanDoItAll.Tests.Components.CrmHr.CrmFinancials|FullyQualifiedName~CanDoItAll.Tests.Components.CrmHr.CrmHrFinancials" /m:1
dotnet test ./tests/Solutions/CanDoItAll.Tests.Integration.slnx --configuration Release --no-build --no-restore --filter "FullyQualifiedName~CanDoItAll.Tests.Integration.CrmHr.CrmFinancialSnapshotQueryIntegrationTests" /m:1
```

The integration facts protect the query owner's recognition semantics, which the extraction
must not change. Browser evidence is `FullyQualifiedName~CrmHrFinancialsBrowserTests` (seeded
sparse multi-currency sales, plotted chart geometry and legend, monthly/yearly categories, a
constrained width and an account without sales).

For a change anywhere in the CRM / HR module, its rendering library, its contracts or its sandbox,
the maintained [completion record](architecture/crm-hr-ui-completion.md) maps each workspace to its
lanes. The whole-module lanes are the Unit and Components topics (the Components topic includes the
host invariant facts `CrmHrSameTargetRerenderTests`, `CrmHrPostDispatchEditTests`,
`CrmHrCommittedReadBackTests`, `CrmHrAssignmentsMutationTests`, `CrmHrOpportunityConversionHostTests`,
`CrmHrDirectoryRowActionTests`, `CrmHrEditorFieldCoverageTests`, the footer-save and sandbox facts,
and the boundary guards) and the browser journeys:

```powershell
dotnet test ./tests/Solutions/CanDoItAll.Tests.Unit.slnx --configuration Release --no-build --no-restore --filter "FullyQualifiedName~CrmHr|FullyQualifiedName~CrmAgent|FullyQualifiedName~HrAgent|FullyQualifiedName~CrmPlanning|FullyQualifiedName~ProjectAssignmentGanttProjectionAdapterTests|FullyQualifiedName~MafAgentRuntimeToolProviderCompositionTests" /m:1
dotnet test ./tests/Solutions/CanDoItAll.Tests.Components.slnx --configuration Release --no-build --no-restore --filter "FullyQualifiedName~CanDoItAll.Tests.Components.CrmHr.|FullyQualifiedName~OpportunityBoardTests|FullyQualifiedName~AssignmentEditorAdmissionTests" /m:1
dotnet test ./tests/Solutions/CanDoItAll.Tests.Playwright.slnx --configuration Release --no-build --no-restore --filter "(FullyQualifiedName~CrmHr|FullyQualifiedName~ProjectStructureTaskAssigneeJourneyTests)&Category!=Quarantined&Category!=LiveAgent" /m:1
```

The six CRM / HR evidence-capture browser scripts that predated these journeys are gone. They were
quarantined, wrote their screenshots to an absolute Windows path, asserted almost nothing, and no
longer ran against the current UI at all. The journeys above cover their flows; the secondary
editor fields they used to type into are covered by `CrmHrEditorFieldCoverageTests` and by their
owners' Unit and Integration tests. The
[completion record](architecture/crm-hr-ui-completion.md#retired-browser-scripts) lists what is
still not driven through a browser.

The opt-in live model smoke (`Category=LiveAgent`: `CrmHrLiveAgentToolUiSmokeTests` in the
Playwright project, `CrmHrLiveAgentToolSmokeIntegrationTests` in the Integration project) returns
without effect unless both `CANDOITALL_RUN_LIVE_AGENT_VALIDATION=true` and
`CANDOITALL_ENABLE_LIVE_OPENAI_SMOKE=true` are set for the test process; it uses the seeded provider
profile and its configured credential, synthetic records and a bound of ten model requests per
execution. `CANDOITALL_LIVE_AGENT_UI_REHEARSAL=true` runs the UI smoke up to its first message
without a model request.

**A runner result of passed is not live evidence in this lane.** The test runner in use does not
honour xUnit's dynamic skip for these projects, so a closed gate and a rehearsal are both reported
as passing tests. Read `output/live-agent-smoke/<timestamp>/evidence.json` instead: its `execution`
field is `not-run` when the gate was closed, `rehearsal` when the journey stopped before its first
Send, and `live` only when a model was actually reached, and `modelRequests.used` is the number of
requests the provider journal counted. A report that claims live proof cites that manifest, the
provider and model it names, and the persisted run and owner state it recorded.

## Live project artifact delivery

`Live_agent_compares_project_documents_and_publishes_the_deliverables` runs five
paid chat turns in a new personal test project with synthetic data. The image turn
also calls the configured OpenAI image model. Use the [isolated PostgreSQL test
server](#postgresql-test-server), set `OPENAI_API_KEY` privately, and set
`CANDOITALL_LIVE_PROOF_DIRECTORY` to an owned absolute directory outside the project
workspace. After building Integration in Release, run in a fresh PowerShell process.

```powershell
$env:CANDOITALL_RUN_LIVE_PROJECT_ARTIFACTS = "1"
dotnet test ./tests/Integration/CanDoItAll.Tests.Integration -c Release --no-build --no-restore --filter "Category=LiveAgent&FullyQualifiedName~Live_agent_compares_project_documents_and_publishes_the_deliverables" /m:1
```

With the opt-in variable unset, the runner skips the test. On a live pass, inspect
the new project ID directory. The workbook compares the PDF quote with the XLSX
budget and includes the order and location from TXT and Markdown. Verify 187 minus
134 equals 53 in the workbook, SVG and calculator. Inspect generated HTML before
opening it in an isolated offline browser, change both amounts, and check the
result. Open the PPTX read-only and verify both slides, including the chart and the
generated PNG. The test reloads project structure and compares stored bytes for the
workbook, HTML, PNG and presentation.

Review `comparison.json`, `visuals.json`, `cover.json`, `deck.json` and `delivery.json`
for tool receipts and persisted usage. Expect a separate image observation only in
`cover.json`. Calculated costs use configured tariffs. Missing costs are unknown,
so keep them separate from explicit zero prices and provider-reported amounts.
Keep only reviewed evidence and remove the remaining owned files after inspection.

## Event Stream Shutdown

A profile switch or client disconnect can cancel an underlying event read before the
linked token in the SSE writer observes cancellation. Check the original lifetime
signals when deciding whether to stop or handle cancellation, and drain the pending
read before releasing its scope. Finish an in-progress frame using the request token;
a profile switch must end the HTTP response cleanly without emitting subsequent events.
Do not suppress unrelated reader failures or accept a truncated HTTP body in tests.

`ApiStreamingTransportTests` forces delayed cancellation propagation, both cancelled
and successful reads during shutdown, and a real HTTP profile-switch race.
`ApiRunEventAdapterTests` checks clean profile-switch closure for global and run-specific
workflow/process streams. `LlmChatsApiPostgreSqlIntegrationTests` retains the PostgreSQL
profile-fencing and durable-usage assertions. The heartbeat/disconnect test waits for
an observed flush before disconnecting instead of assuming a heartbeat arrives in 150 ms.

## Timing And Scale Checks

Stable CI runs on shared runners. Wall-clock ceilings are coarse regression guards,
not product latency targets. Prefer observable completion, cancellation, row counts,
query plans and operation ordering over short sleeps or minimum elapsed-time assertions.
Keep functional deadlines (such as process termination before a child exits naturally)
separate from performance measurements.

Provider-history search retains its million-row dataset, indexed plans with a root
`Limit`, page sizes and response-size bounds. Its cold-query ceiling is 10 seconds and
its warm p95 ceiling is 5 seconds on every platform. Measurements and budgets are logged
before latency assertions. A macOS CI run on 2026-09-22 measured a warm p95 of 565.7 ms
against the former 500 ms limit even though all three measured PostgreSQL plans used
indexes and executed in 0.11–0.15 ms. These ceilings tolerate runner scheduling and
connection delays; they do not replace query-plan and bounded-work assertions.

The former one-row provider-history plan test was superseded by that scale test. The
serial capture prelude's 25 ms p95 assertions were also removed: earlier readiness runs
already recorded 28–29 ms failures unrelated to the candidate change. The runtime test
still verifies 24 concurrent captures, 20 searches and deletion of 5,000 expired rows in
batches of at most 1,000, with positive progress and a two-minute cancellation guard.
Use the opt-in `SharedProviderPremergePerformanceTests` for allocation and timing
measurements; retain its bounded-cleanup and revocation checks.

## Capability authoring CA1

The independent capability authoring host renders both the creation wizard and details
with the same production fields, setup presentation, bounded upload and assets. Generate
production CSS before building or publishing. Use only 1920×1080 at scale 1 for this slice.

```powershell
npm run tailwind:build
dotnet build src/Sandboxes/CanDoItAll.AgentFramework.CapabilityAuthoring.UiSandbox -c Release /m:1
dotnet test tests/Components/CanDoItAll.AgentFramework.CapabilityAuthoring.UI.Tests -c Release --list-tests /m:1
dotnet test tests/Components/CanDoItAll.AgentFramework.CapabilityAuthoring.UI.Tests -c Release --no-build --no-restore /m:1
dotnet watch --project src/Sandboxes/CanDoItAll.AgentFramework.CapabilityAuthoring.UiSandbox run --no-launch-profile --urls http://127.0.0.1:58741
dotnet publish src/Sandboxes/CanDoItAll.AgentFramework.CapabilityAuthoring.UiSandbox -c Release -o artifacts/capability-authoring-published /m:1
```

The fixture's setup responses are simulations. Native validation separately runs the
catalog submission and MCP portability tests, `AgentChildAdversarialTests`,
`CapabilityAuthoringRegressionTests`, `AgentEditorCapabilityCompositionTests`,
`AgentCapabilitiesHostTests`, `AgentDetailsDialogCapabilityTests`,
`CapabilitySetupFlowServiceTests`, `AgentCapabilitiesReadLifecycleTests`,
`AgentCapabilityMutationBoundaryTests`, `CapabilityVerificationRaceIntegrationTests`
and `CapabilityProofPublicationIntegrationTests`. Build production and discover the exact
owning assembly/filter before each changed selection. Native harnesses require the isolated
PostgreSQL setting below. A2 assignment still saves the entire dirty existing-agent draft;
new-agent assignment stages locally. Explicit setup is separate from published proof.

The lightweight capability tests belong to Components/Stable solutions and all three CI
component project lists. `TeamAuthoringTests` in AgentFramework.UI.Tests covers the actual
metadata/member/icon renderers; native `TeamMetadataOwnershipTests` covers coordinated writes.
Discover `FullyQualifiedName~AgentAuthoring` in the Playwright project for the independent
source/published sandbox and native definition, parent and team journeys. They use the
final production controls at 1920×1080, scale 1.

The shared consumer campaign separately selects `SharedProviderNativeDefaultsUiTests`,
`SharedProviderNativeConsumerTests`, `SharedProviderCustomMetadataTests` and
`SharedProviderFinalUiTests`. Its owned fixture name must use the existing
`shared-providers-e2e-pp2-` prefix and matching marker, metadata root and Compose project.
Provision a fresh unique root using the native runbook; never reset a retained fixture to
satisfy that guard. Native helpers wait for accepted searches and confirmed mutations.

The [CA1 architecture record](architecture/agent-authoring-ui-ca1.md) records the final
source pair, original/follow-up attempts and signed checkpoints. Shared catalog/Core changes
triggered one final broad Stable run. Its custom configurations are historical provenance.
New runs reuse Debug/Release outputs and serialize conflicting builds under the current
development policy; preserve the exact Stable project set.
Independent rendering tests do not replace that scope decision or portability enforcement.

## Native Windows file actions

`ProjectStructureNativeLocalActionsTests` requires interactive Windows and the isolated
PostgreSQL fixture. Compile the reviewed
[native file-open probe](../tests/Integration/CanDoItAll.Tests.Integration/Fixtures/NativeFileOpenProbe.cs.fixture)
as a standalone .NET 11 `WinExe` with implicit usings enabled, using the standard
`Release` output. Record ownership of its temporary project and outputs before creation.
Set `CANDOITALL_FILE_OPEN_PROBE` to the built executable and
`CANDOITALL_FILE_OPEN_PROBE_RECEIPT` to a new, absolute receipt path in the owned proof
directory, in the calling test process only. The test sets the probe's permitted input
root to its private application directory.

The probe reads the one governed file and records its path, byte count, SHA-256 and
process ID. The test verifies fresh download leases, exact-file native launch and denial
after storage capability loss. Discover and run the exact
`FullyQualifiedName~ProjectStructureNativeLocalActionsTests` filter. Inspect any existing
receipt before another launch; after the probe exits, retain the small receipts and clean
up its owned project and build outputs.

## PostgreSQL 18 migration and installer proof

For the beta baseline, run the native `MigrationBootstrapIntegrationTests` filter and the migrations project's pending-model check. Verify preservation against the complete predecessor schema and history using the [cutover runbook](operations/postgresql-beta-baseline.md). Historical tests of individual pre-beta migrations can be run at the predecessor commit linked there.

Set `CANDOITALL_TESTS_POSTGRES_CONNECTION` to a separately provisioned PostgreSQL 18
fixture with permission to create/drop test databases. The availability helper requires
this explicit setting and reports the observed server major; it never provisions Compose
or probes a default development database. Keep credentials out of tracked files and
command transcripts. `CANDOITALL_TESTS_POSTGRES_CREATE_STRATEGY=WAL_LOG` retains the
ordinary stable-gate policy.

The logical-restore CI gate uses the PostgreSQL 18 `pg_dump` and `pg_restore` clients
for the protocol and workspace archive tests. Place these executables on PATH and use
the same filter against the isolated fixture.

```powershell
$restoreFilter = 'FullyQualifiedName~PostgreSqlProtocolRestoreTests|(FullyQualifiedName~WorkspaceSettingsMigrationTests&Category=LiveProcess)'
dotnet test ./tests/Solutions/CanDoItAll.Tests.Integration.slnx --configuration Release --list-tests --filter $restoreFilter /m:1
dotnet test ./tests/Solutions/CanDoItAll.Tests.Integration.slnx --configuration Release --no-build --no-restore --filter $restoreFilter /m:1
```

The protocol case verifies legacy v1 and compressed v2 protocol envelopes, corrupt-payload
rejection, stable run identity and a 256-batch journal through a real JSONB dump/restore.
The workspace cases restore configured and unconfigured policy data, compare retained
payloads and revisions, and require explicit reactivation on the target. The
`MafLongJournalIntegrationTests` cover the production filesystem journal.

On Windows, run the installer checks in Windows PowerShell 5.1:

```powershell
powershell -NoProfile -File ./tools/install/tests/Test-CanDoItAllWebAppInstallScripts.ps1
powershell -NoProfile -File ./tools/install/tests/Test-PostgreSql18Safety.ps1 -RunDocker -NativeBinPath '<verified PostgreSQL 18.6 bin directory>'
```

The safety harness rejects legacy, unknown, partial and conflicting data before setup,
and exercises fresh setup, repair, persistence and database startup from the generated
launcher. It uses unique fixture resource names through test-only seams; a different
InstallRoot by itself would not isolate the production installer's fixed Docker names.
Without `-RunDocker` or `-NativeBinPath`, only non-provisioning native rejection cases run.

## Workspace Settings Core

For the Workspace Settings Core slice, use `FullyQualifiedName~WorkspaceUi` in
`tests/Components/CanDoItAll.Workspace.UI.Tests` for standalone renderer/controller proof,
`FullyQualifiedName~WorkspaceCoreOwnerOutcomeTests|FullyQualifiedName~WorkspaceSettingsHttpOutcomeTests`
in Integration for real owner outcomes and the unchanged six-field HTTP contract, and
`FullyQualifiedName~WorkspaceSettingsBrowserTests` in Playwright for the owned full Web
and standalone sandbox journeys. Run build-backed `--list-tests` before the same-filter
execution. PostgreSQL selections require the isolated PostgreSQL 18 fixture described
above; do not supply the ordinary application's Playwright base URL. Current counts,
dependent consumer filters, publish commands and development-loop observations are in
[the maintained proof record](architecture/workspace-settings-core-ui-boundary.md).

## Workspace API Access boundary proof

`tests/Components/CanDoItAll.Workspace.ApiAccess.UI.Tests` is included in Components,
Stable and all three actual component CI project lists. Select
`FullyQualifiedName~CanDoItAll.Tests.Components.WorkspaceApiUi` for backend-free controller,
renderer and dependency proof. Build-backed discovery must precede same-filter execution.

The main component project retains the production `ApiTokenAdministrationTests`,
`ApiUserAdministrationPanelTests`, `ApiIssuanceCaptureTests` and `WorkspaceApiStatusTests`.
Unit `ApiAdministrationOutcomeTests` and `ApiAdministrationDurabilityTests` use real
private control-plane owners. Integration `ApiAdministrationOutcomeHttpTests` extends
the existing API authorization/contract/session selections with real durable faults.
`ApiAccessSettingsBrowserTests` uses a disposable secured production host;
`ApiAccessSandboxBrowserTests` exercises the independent Development and published
Production sandbox. These are distinct proof layers, not interchangeable mocks.
See the [API boundary record](architecture/workspace-api-access-ui-boundary.md) for exact
filters, current counts, failed attempts, graph/watch samples and the broad-gate decision.

## Workspace Storage catalog boundary proof

`tests/Components/CanDoItAll.Workspace.StorageCatalog.UI.Tests` belongs to Components,
Stable and the three component CI project lists. Its
`FullyQualifiedName~CanDoItAll.Tests.Components.WorkspaceStorageCatalogUi` filter exercises
the actual wizard, captured submissions, read lifetimes, staged receipts, scenario owners
and forbidden dependency guards without a database. Use build-backed discovery before
identical filtered execution.

`StorageCatalogUiOwnerTests` in Integration uses private PostgreSQL, real catalog/routing
and credential owners, and fault injection at the actual persistence and driver boundaries.
`StorageCatalogHostTests` in Components uses production Settings and Recovery composition.
`StorageCatalogBrowserTests` in Playwright covers the private production route and the
source/published independent sandbox. Publish the sandbox into
`artifacts/workspace-storage-catalog-ui/published` using the same configuration as the
browser tests before the published case. Keep the ordinary application's base URL unset.
The sandbox itself requires no database, vault or production driver.

The [maintained Storage boundary record](architecture/workspace-storage-catalog-ui-boundary.md)
records AP-R1/AP-R2 failing-first proof, exact application consumer selections, counts,
owner semantics, graph/watch measurements and the broad Stable trigger. Recovery and
Data Sources retain their existing owners and validation lanes. The subsequent selection
slice is recorded below.

## Workspace Storage selection boundary proof

`tests/Components/CanDoItAll.Workspace.StorageSelection.UI.Tests` is included in Components,
Stable and all three component CI project lists. Discover and then execute
`FullyQualifiedName~CanDoItAll.Tests.Components.WorkspaceStorageSelectionUi` with the same
configuration. It preserves the original eight picker cases and adds controlled lifetime,
real dialog and evaluated boundary proof. `CatalogReselectionTests` in the catalog UI
project covers SCAT-R1; API read-lifetime and Core Files identity suites remain separate.

Main Components retains the actual Agent host and generic picker/table tests. Integration
`StorageSelectionAdapterIntegrationTests` checks the registered read adapter against real
private catalog/bootstrap/profile owners. Storage runtime, attachment, disclosure and
routing selections remain in Unit/Integration. `StorageSelectionBrowserTests` verifies
actual Agent child Apply, parent Cancel, explicit Save and persisted read-back. The
`StorageSelectionSandboxBrowserTests` theory separately builds/runs the source host and
publishes/runs its DLL in Production without database/vault configuration.

Keep `CANDOITALL_PLAYWRIGHT_BASEURL` unset and use the owned PostgreSQL 18 fixture for
production cases. The [selection boundary record](architecture/workspace-storage-selection-ui-boundary.md)
contains the exact filters, discovery/execution counts, application matrix, graph/watch
comparisons, reversible edit measurements and broad Stable assessment. Sandbox Apply
is evidence of staged selection only, never a substitute for Agent persistence/authority.

## Projects portfolio P1

`CanDoItAll.Projects.UI.Tests` is registered in Components, Stable and all three CI component
project lists. It exercises the actual five-step form, retained EditContext/raw input,
submission capture before asynchronous validation, acknowledgement reconciliation and the
renderer/sandbox dependency boundary. Discover its current cases before executing:

```powershell
dotnet test tests/Components/CanDoItAll.Projects.UI.Tests/CanDoItAll.Projects.UI.Tests.csproj --configuration Release --list-tests /m:1
dotnet test tests/Components/CanDoItAll.Projects.UI.Tests/CanDoItAll.Projects.UI.Tests.csproj --configuration Release --no-build --no-restore
```

The real PostgreSQL composition topic is
`FullyQualifiedName~CanDoItAll.Tests.Components.ProjectStructure.ProjectsPageTests|FullyQualifiedName~CanDoItAll.Tests.Components.ProjectStructure.ProjectsEditorMutationTests`.
It retains Files leases/filter scope, package constraints, exact lifetime refusal and partial
cleanup checks alongside held native save/seed/read/deletion regressions. Use an owned test
environment and standard Debug/Release configuration; fake seed acknowledgements are not persistence proof.

The production browser entry is `ProjectsPortfolioBrowserTests`, with the shared five-step
journey also used by deterministic File Agent and Workflow asset acceptance. New checks run
at 1920×1080, wait for interactive readiness, retain navigation acknowledgements and verify
native IDs/bytes. Scripted external model tests do not authorize paid inference. See the
[P1 record](architecture/projects-portfolio-ui-p1.md) for exact executed counts, the qualified
S0 disposition, package/source pair, development-loop observations and final integration gate.
Moved public contracts and the native acknowledgement/admitted seed seam trigger Stable;
Files P2 remains outside this extraction.

## Projects Files P2

The separate `CanDoItAll.Projects.Files.UI.Tests` leaf is registered in Components,
Stable and all three CI component selections. It checks both real renderers, supported
fixture content, independent session/content ownership and forbidden dependency edges.
Discover current cases using the same configuration and filter before execution:

```powershell
dotnet test tests/Components/CanDoItAll.Projects.Files.UI.Tests/CanDoItAll.Projects.Files.UI.Tests.csproj --configuration Release --list-tests /m:1
dotnet test tests/Components/CanDoItAll.Projects.Files.UI.Tests/CanDoItAll.Projects.Files.UI.Tests.csproj --configuration Release --no-build --no-restore
```

`ProjectFilesSurfaceSessionTests` and `ProjectFilesActionInteropTests` control delayed
owners and JS boundaries. Native `ProjectsFilesHostLifecycleTests` uses actual project
scopes/grants alongside the retained `ProjectsPageTests`, `ProjectsEditorMutationTests`
and FileTools authorization/lease suites. The P1 modal tests retain failed-import and
retirement controls. Use isolated PostgreSQL resources and current build-backed discovery.

`ProjectsFilesSandboxBrowserTests` validates source and standalone publish without
backend dependencies. `ProjectsPortfolioBrowserTests` verifies saved browser downloads.
The deterministic File Agent and Workflow/TestLab journeys reopen their actual produced
assets through Projects Files and compare downloaded bytes. These use 1920×1080; no paid
model calls are permitted. Never build into an output directory while its owned test
host is running. See [the P2 record](architecture/projects-files-ui-decoupling.md) for
actual counts, limitations, graph/watch evidence and the wider-gate decision.

## Agent Editor A2

The [Editor.UI light tests](../tests/Components/CanDoItAll.AgentFramework.Editor.UI.Tests/README.md)
exercise the editor sections, actual child renderers and neutral widgets through the
independent sandbox. They are included in the Components/Stable solutions and the three
component CI lists. Assembly guards
check transitive/public dependencies and reject forbidden or unresolved edges.

Build the AgentFramework module directly before discovering the owning `AgentEditor*`,
`AgentDetailsDialog*`, thinking-effort/model selector, catalog and conversation component
selections. `AgentEditorCoreRoundTripTests` saves through the actual rendered host and native
commands in separate core-only and access-section edits, preserving project lifetimes, host bindings, extension JSON,
Favorite tags and another agent. Native adapters and unit snapshot/policy tests remain necessary.

`AgentEditorSandboxBrowserTests` checks source and standalone publish at 1920×1080 without
product DI/database. The positive `FileJourneyHarnessBrowserTests` case checks that the
decision tool starts disabled in the fixture. It traverses the editor sections in the
real application, validates model, effort and instruction requests, and proves scoped
approved file writes, attachments, read-backs and downloads. Its denial
and retained-evidence controls remain part of the consumer selection. Only the external model
response is scripted; this lane authorizes zero paid model requests. See the
[A2 record](architecture/agent-editor-completion-a2.md) for current results and the Stable decision.

`AgentEditorVerificationTests` exercises the real native proof publisher, exact receipt/version
reconciliation, unsaved-before-Verify data, competing edits and read-only recovery. Template
read-back must include the saved definition. `AgentMemoryReadLifetimeTests` and
`AgentEditorAccessLifetimeTests` cover independent read and confirmation lifetimes;
`AgentEditorMemoryRuntimeTests` verifies saved bindings through actual Memory policy/dispatch.
Use build-backed discovery and the identical filter/configuration for execution. The complete
owning editor selection includes retained capability/confirmation controls and the relocated
RecordBrowsing widgets. Run actual StorageSelection, file/approval/download, Workflow/TestLab
and neighboring shell journeys at 1920×1080 on the final source pair, with no paid requests.

## Provider Profiles PP1

The [Providers.UI light tests](../tests/Components/CanDoItAll.AgentFramework.Providers.UI.Tests/README.md)
build the independent sandbox and actual catalog/Connection/Prices/Runtime/Thinking renderers.
They are included in Components/Stable solutions and all three component CI lists. They check
raw input and validation across tabs, price row identity, stale Thinking origins, separate
editors and transitive/public dependency boundaries, including cycle and unresolved controls.

Build the AgentFramework module directly, then discover the provider session, submission,
operation, verification, reads, shared reconciliation, pricing/thinking and native mutation
families. The module component selection also covers retained Sharing, source-dialog/delivery
and request-History hosts. Use the same exact discovered filter for execution and an owned
PostgreSQL 18 fixture for native tests. Reference refresh now preserves an acquired draft;
initial acquisition failure and missing targets retain explicit retry coverage.

`ProviderProfilesSandboxBrowserTests` validates source and standalone Production publish at
1920×1080. The positive `FileJourneyHarnessBrowserTests` case creates its provider through the
actual UI, reads all four sections back through native owners, then uses it in A2 and Simple
Chat. Exact file approvals, committed IDs, terminal statuses, read-back/download hashes and
unchanged siblings remain required. Workflow/TestLab accepted and incomplete-output cases
exercise actual runtime paths with only external model output scripted; no paid calls occur.
See [the PP1 record](architecture/provider-profiles-ui-pp1.md) for current results, provenance,
graph/watch measurements and the bounded Stable decision. Final portability enforcement
without `--write-baseline` remains mandatory.

## Request History PP3

The complete Request History UI is exercised independently in
`tests/Components/CanDoItAll.AgentFramework.UI.Tests`. The existing `ProviderHistorySearchStateTests`
and `ProviderHistorySeamTests` moved into that project; they are not also executed from Unit or the
broad component assembly. The bounded `FullyQualifiedName~ProviderHistory` filter covers search,
filters, stale rendered callbacks, sensitive-reference retirement and all sandbox scenarios.
`ProviderRequestHistoryPanelTests` remains in the broad component project for native host context
notifications. Discover current theory counts before each changed selection.

`ProviderHistorySandboxBrowserTests` runs source and independently published Parity hosts at
1920×1080, scale 1. Its shared host helper also serves `ProviderProfilesSandboxBrowserTests`, so
select both when changing that helper. Native three-instance History and canonical-owner journeys
remain separate from synthetic sandbox checks. See the [PP3 record](architecture/provider-history-ui-pp3.md)
for source/dependency provenance, retained attempts and closure status.

## Windows installer

To verify a branch before merging into `main`, run `gh workflow run ci.yml --ref development -f platform-scope=full -f verify-installer=true`.
Select the intended branch with `--ref`. This runs the full platform matrix, the unsigned Windows installer checks and the transfer to a second PC. Manual runs skip publication. The installer option defaults to off and does not change automatic runs. Wait for an existing run on the same branch to finish if you need its results, since a new run cancels it.

The CI workflow builds a private test version `0.0.1-ci.<run number>` on a push to `main` and on a push to `development` that changes the installer, its scripts, the SDK pin or the workflow. Both Windows runners must pass, including the installed WebView2 and native recovery views and the transfer to a second machine. A branch build leaves only Actions artifacts. Publication still requires a new version tag and repeats these checks on the actual release binaries.

Push a new `vMAJOR.MINOR.PATCH` tag (optionally with a SemVer prerelease suffix) to a commit already reachable from `main` to build the Windows x64 and Linux/amd64 distributions. It must sort above all previous version tags on `main` and must be at least the highest published CanDoItAll package version on NuGet.org (including prereleases), excluding the independently versioned `CanDoItAll.IPFS` package family. A tag reuses a successful full platform suite from a push of the same commit to `main`. When that evidence is unavailable it runs the full platform suite itself. Each tag independently checks portability, starts the Compose stack, builds the Windows installer and exercises both Windows runners. After the checks pass, CI publishes the setup EXE, portable ZIP, Windows SHA256SUMS.txt, and the tested Docker image archive and its separate .sha256 file to [GitHub Releases](https://github.com/fyziktom/CanDoItAll/releases). Each push to `development`, `main`, or a release tag also provides the tested image and checksum as a 14-day Actions artifact named `CanDoItAll-linux-amd64-<commit>`. Branch images use the tag `sha-<commit>`. The release job loads that archive, verifies its platform, version and Git revision, and publishes the same image to `ghcr.io/fyziktom/candoitall:<version>`. A rerun verifies the original published downloads and checks the registry image identity. See [running a released image](operations/containers.md#start-a-released-image).

Build the desktop solution with the Windows MAUI workload separately from the main solution. On Windows, `tools/installer/Test-WindowsInstallerProjects.ps1` verifies discovery before running the focused installer, wizard and PostgreSQL driver cases. `Test-WindowsCandidate.ps1 -CandidateRoot <release directory> -ExpectedRelease <semantic version> -InstallSetup` checks the distributed payload, actual per-user setup and its WebView2 recovery path. Run these scripts from `tools/installer`.

Use `Test-WindowsInstanceLifecycle.ps1 -PackageRoot <release directory>/package -Backend Native` or `-Backend Docker` for the real install, health, repair, interrupted update, restore and reinstall path. The native lane accepts a pinned archive via `-NativePostgresArchive`. Each lane registers a private temporary root, verifies its instance identity and cleans up its own resources after success. For a failed lane keep the reported owner record and journal until it has been diagnosed. See [Windows packaging](../tools/installer/README.md).

## Broad Stable Gate

The Workbench Structure renderer suite is included in Components, Stable and all
three component CI selections. `CanDoItAll.Workbench.Structure.UI.Tests` exercises
the real canvas and structural dialogs without native services. Native composer,
hierarchy and transfer lifetime cases remain in `CanDoItAll.Tests.Components`.
See [the WB3 record](architecture/workbench-structure-wb3.md) for frozen inputs,
mixed attempts, independent sandbox proof and the final Stable checkpoint status.

Run this gate only for CI, release or merge closure, a frozen checkpoint, an explicit
operator or reviewer request, or a named invalidation trigger in the work plan. Typical
invalidation triggers are cross-cutting composition/DI changes, root solution or
`Directory.Build.*` changes, and shared persistence, migration, or test-infrastructure
changes. A trigger must be named; "run everything to be safe" is not one.

Run from the repository root:

```powershell
dotnet restore ./CanDoItAll.slnx
dotnet build ./CanDoItAll.slnx --configuration Release --no-restore /m:1
dotnet restore ./tests/Solutions/CanDoItAll.Tests.Stable.slnx
dotnet build ./tests/Solutions/CanDoItAll.Tests.Stable.slnx --configuration Release --no-restore /m:1
dotnet test ./tests/Solutions/CanDoItAll.Tests.Stable.slnx --configuration Release --no-build --no-restore --filter "Category!=Playwright&Category!=LiveProcess&Category!=LongRunning&Category!=Quarantined&Category!=UnixRuntimePortability&RequiresHostDocker!=true" /m:1
```

`/m:1` avoids `bin` and `obj` contention when local MCP or watch processes are active. A developer with an isolated workspace may increase parallelism, but the result must still come from the same configuration and filter.

Those commands use sibling source projects. CI checks out the reviewed Components and
FileTools commits declared in the workflow. The dependency job verifies the Components
checkout once, and every platform and container job uses that exact commit. Publish the
required sibling feature-branch commits before running remote CI; do not rely on a local
checkout or a moving branch to supply an API absent from the recorded revision.
Docker receives the same repositories as named build contexts. Keep source roots and
commits identical for the whole gate; do not substitute an unpublished package graph for
any command. Update the pins together with reviewed sibling changes and retain their
independent branch/merge ownership.

The gate is long. Measure it when you run it and compare the number with the `timeout-minutes` of
the stable job in the CI workflow before assuming the two agree: this workstation has recorded runs
close to, and above, that budget, and a runner that is slower than the budget fails the job without
a test failing. Neither reducing the filter nor raising the timeout without a measurement is an
acceptable answer to that.

Since 2026-09-25 CI no longer runs this gate as one command per platform; see
[Platform Split](#platform-split). The measurements in the rest of this section describe the
former single-job gate and remain the baseline for the full scope.

The CI workflow gave each platform its own budget in the stable job's matrix. They came from the
first CI run of this gate on all three platforms (commit `d0f3c41a4`, 2026-09-19), whose logs time
every phase:

| Platform | Checkout, setup and build | Components | Integration | End of the test step |
|---|---|---|---|---|
| Linux (`ubuntu-24.04`) | 6.7 min | 16.0 min | 90.0 min | 114 min |
| macOS (`macos-15`) | 7.6 min | 12.1 min | 98.9 min | 120 min |
| Windows (`windows-latest`) | 16.6 min | 32.0 min | still running after 131.4 min | cancelled at 180 min |

Windows was cancelled by the former 180-minute budget without a failing test. Projecting its
Integration run from the Components-to-Integration ratio of Linux (5.6) and of this workstation
(4.1, already exceeded) puts it between 131 and 181 minutes, so the whole Windows job, with the
Memory and Unit assemblies and the portability gates that follow the test step, needs about 205 to
265 minutes; its budget is 300. That first measurement left Linux and macOS at 180. The
portability gates after the test step did not run in that measurement on any platform.

The later [run 35577411480](https://github.com/fyziktom/CanDoItAll/actions/runs/35577411480)
(2026-09-21, application `8744d2dd1`) completed Windows in 245.5 minutes: 27.1 minutes
for Components, 188.9 for Integration, then all remaining stable and portability gates.
This replaces the Windows projection and supports the existing 300-minute budget.
Linux passed Components and all 3,120 integration cases, then failed one tuning-request
unit test at its five-second polling deadline. That test now observes status events with
a bounded wait, reports failed terminal states, and avoids asserting a transient queued
snapshot after background execution has already been scheduled.

macOS did start and build. Its Components tests passed, but the integration assembly
reported database and HTTP timeouts and was still running when the 180-minute job budget
expired. The old job-level `FILE_COPY` setting forced checkpoints for every new database.
The broad stable gate now uses `WAL_LOG` on all platforms; the focused PostgreSQL migration
and restart step retains the matrix strategy, including `FILE_COPY` on macOS. This keeps
both strategies covered without adding that checkpoint cost to thousands of tests.
[PostgreSQL's CREATE DATABASE documentation](https://www.postgresql.org/docs/16/sql-createdatabase.html)
describes this tradeoff. The logs do not prove that checkpoint pressure caused every
macOS timeout; a new macOS run is required to confirm the resulting duration and failures.
That repair left the macOS budget and test exclusions unchanged.

The next [run 35603506190](https://github.com/fyziktom/CanDoItAll/actions/runs/35603506190)
again started and built macOS, then cancelled it at 180 minutes while Integration was
still running. After repairing fixture lifetimes, the 2026-09-22 local Linux Docker run
passed all 14,586 stable cases with zero failures or skips in 222.0 minutes: 27.8 minutes
for Components and 192.3 for Integration, on four CPUs with an 8 GiB limit. This excludes
restore/build and the separate portability gates. No memory-limit or OOM events occurred.
Linux and macOS now use the same bounded 300-minute job budget as Windows. Application
SQL and HTTP deadlines and test exclusions are unchanged. macOS still needs a remote
rerun to verify its failures and duration.

The supplied CI logs from 2026-09-23 (`logs_97185037017.zip`) subsequently show PostgreSQL
18 (`server_version_num=180006`) starting successfully on all three platforms. Each
platform passed all 3,131 integration cases and failed the same two workflow unit tests:
executor failure events omitted the sanitized cause, and a payload test incorrectly
expected an oversized result to remain entirely inline. The MAF 1.22 change restores the
policy-filtered failure detail and asserts truncation plus the stored artifact reference.
Both exact regressions passed at the [2026-09-25 CI-readiness checkpoint](architecture/maf-1.22-validation.md).
Those logs do not establish a PostgreSQL failure; the later dedicated migration/restart
and logical-restore steps were not reached after the unit failures. Keep those CI gates
and the existing platform budgets in place.

The filter intentionally excludes:

- browser automation
- process-spawning and live-host integration
- long-running suites
- actual-host runtime-portability cases
- tests requiring host Docker
- tests with an explicit `Quarantined` trait

Quarantine is not a passing result. Remove a quarantine only with focused replacement evidence and a passing owning gate.

## Platform Split

The 2026-09-27 Windows `main` log for application `a8084a9ba` passed stable Unit/Memory
and the preceding portability/database steps, then failed the peer-ping MCP integration
test during its five-second **initialize** handshake, before any ping assertion. The
same MCP source is present at development `82a5b5a01`; the log does not establish a
Components branch mismatch or a protocol failure. The exact test passed in five local
reproductions and all 45 runtime integration cases passed before the fixture repair.

Functional MCP fixture operations now use the same 30-second bounded budget already
used by its process-readiness/cancellation scenario. The deliberately hanging operation
keeps its explicit five-second deadline, and production descriptor timeouts, cleanup,
secret redaction and protocol assertions are unchanged. Child startup/initialize timing
is included in test output for future runner diagnosis. The repaired Release runtime
integration filter still discovers and passes 45 cases. This local evidence does not
claim a rerun of the remote Windows job.

CI does not run the broad stable gate as one command per platform. Linux runs every stable test;
Windows and macOS run the tests whose behavior depends on the host operating system.

| Job | Platforms | Runs |
|---|---|---|
| `stable` | Windows, Linux, macOS | Unit and Memory with the stable filter, then the actual-host portability, PostgreSQL, runtime-portability, headless-host, documentation and installer gates |
| `tests-linux` | Linux, 5 shards | every stable Components and Integration test |
| `tests-host` | Windows and macOS, 3 shards each in split scope and 4 each in full scope | Host-platform Components and Integration classes in split scope. Every stable Components and Integration test in full scope. |

The full scope runs for pushes to and pull requests into `main`, the weekly schedule, and a manual
run with `platform-scope: full`. Every other run uses the split scope. Both scopes use the stable
filter and its exclusions; the split scope only removes platform-neutral classes from the Windows
and macOS shards.

The Linux stable job also runs the floating agent chat in Chromium against PostgreSQL
and a scripted loopback model. It covers browser refresh, approval, rejection,
cancelling the pending run and stopping the chat. The decision cases verify the
saved run, provider request count and whether the proposed file was created.

The same Chromium job covers Project Structure on PostgreSQL. It drags a visual link
between two tasks, reloads the canvas, adds a scheduling dependency between the same
tasks and removes the visual link. It also creates nodes through the wizard and checks
that their selected priority, progress and markers were saved.

The same job runs three shared workspace browser scenarios. Two ordinary accounts resolve a conflicting edit and a project-role downgrade. A shared project submission checks attachment and CRM disclosure. The workflow scenario follows the configured HTTPS destination from a personal workspace, exercises a withdrawn and a spent ticket, and verifies that accepting the reviewed archive creates a separate draft. Each browser scenario has its own accounts and PostgreSQL leases.

A Components or Integration test class is host-platform when its own source reaches the operating
system: processes, real files and directories, temporary roots, links and file modes, data
protection or secret stores, environment variables and special folders, native path literals, or
operating-system checks. Mark it at class level with `[Trait("Category", "HostPlatform")]`. A
class-level `UnixPortabilityCore` or `UnixRuntimePortability` category also qualifies, because
those classes run in the per-platform portability gates. `HostPlatformTestClassificationTests`
fails for any class whose source matches those patterns without such a category. It cannot see
indirect dependence, where a fixture or production code reaches the host but the class does not;
tag such a class by hand when its assertions depend on platform behavior. Unit and Memory run
completely on every platform and need no classification.

`tools/Validation/Invoke-TestShard.ps1` lists the filtered tests, groups them by class and packs
whole classes into shards by their weight in `tools/Validation/TestShardWeights.json` (measured
seconds; a class without a weight counts its cases at the recorded mean case duration). Every
shard computes the same partition in ordinal order, and discovery fails when a listed test would
be claimed by no class selector or by two. Inside a shard, tests keep their assembly's execution
policy: shards add processes on separate runners, each with its own PostgreSQL server, never
concurrency within one test process. The workflow policy test requires each sharded step's
`-ShardCount` to match its matrix, so removing a matrix entry cannot silently drop classes.

Shard execution prints normal per-case progress and xUnit diagnostic messages, including
the active test after 60 seconds without progress. Host CI shards additionally opt into
`-HangTimeoutMinutes 30`; the default is zero, so Linux and local calls retain their
existing execution limits. This uses VSTest's per-case hang watchdog with dump type
`none`: a stall terminates the test host, fails the shard, and retains sequence and
available partial TRX evidence under the existing results directory for artifact upload.
It does not retry tests or change the 180/240-minute host job limits. The bound is over
three times the slowest completed host case observed in CI 132 and the successful CI 129
macOS shard (526 seconds); that margin avoids treating normal slow integration work as
the stalled Components execution seen in CI 132.

Inspect a shard locally with `-ListOnly`, or run it with the same filter and shard arguments as
CI. Refresh the weights from complete Linux runs of both assemblies when shard durations drift
apart:

```powershell
./tools/Validation/Update-TestShardWeights.ps1 -TrxPath <components.trx>,<integration.trx> -Source "<commit and host>"
```

The initial shard counts and budgets came from a 2026-09-25 Linux Docker run of application `95abfbae9`
(8 CPUs, PostgreSQL 18.6) that produced the original weights. It passed Unit (9,061 cases)
in 1.5 minutes, Components (2,331) in 18.1 minutes and Integration (3,170) in 106 minutes.
Host-platform classes accounted for 25% of the Components time and 38% of the Integration time;
the largest class, `ProcessCatalogAuthorityPersistenceTests`, took 13.3 minutes and bounds the
shortest possible shard. The earlier single-job gates took 84–104 minutes on Linux, 138–181 on
macOS and 219–273 on Windows. Scaling those gates by the measured shares projects about 17
minutes of tests per Linux shard and about 27 per Windows host-platform shard, each after roughly
7 (Linux) or 17 (Windows) minutes of setup and build; a Windows full-scope shard projects to about
75 minutes. The original budgets were `stable` 90–120, `tests-linux` 90 and `tests-host`
180 minutes. These projections informed the initial setup; the actual CI measurements
below supersede them for the current test inventory.

CI run 91 (`304dbc35a`, 2026-10-26) completed all five Linux shards with 10,495
Components and Integration results across 1,047 classes: 10,493 passed and two failed.
Its complete timings refresh the shared class weights, retaining the failed cases' costs.
The measured Linux costs projected onto three shards with the old weights were 92.3,
79.8 and 81.9 minutes; the refreshed weights balance those costs at approximately 84.7
minutes each. This is a scheduling projection, not a passing test result or a guarantee
of equal host-platform timings.

Windows full-scope shards 2 and 3 completed after approximately 168 and 178 minutes,
including setup, while shard 1 was cancelled at 180 minutes. macOS shard 1 also reached
that limit; its other shards completed. The full-scope host job budget is now 240 minutes
to allow completion and evidence collection. The split-scope host budget is 180 minutes.

On 2026-11-24 full CI run 184 reached the 240-minute limit in macOS shard 2.
It had reported 2,145 of its 2,367 integration cases, with tests still passing
in the last minute. Full-scope Windows and macOS jobs now divide the suite into
four shards per platform. Using the existing class weights, timings from the five
Linux shards project 62–64 minutes of test execution per full shard. Combining
the available macOS timings with the preceding complete macOS run projects
146–160 minutes per shard before setup, discovery and teardown.

## Runtime Portability Gate

The stable Unit/Memory filter excludes `UnixRuntimePortability`. CI runs those cases
separately through the reviewed [runtime catalog](../tools/Validation/RuntimePortabilityCatalog.json).
After changing a selected test or its theory data, review the resulting case and class
selection, update the catalog version and any changed counts, and run all three scopes.
Keep the exact-count checks; a passing test run can still reveal unintended scope drift.

Build the Unit, Integration and Playwright projects in standard `Release` first, then run:

```powershell
./tools/Validation/Test-RuntimePortability.ps1 -Configuration Release -ResultsDirectory ./.artifacts/runtime-portability -UseLocalCanDoItAllLibraries $true
```

The runner records the source, dependency and assembly identities before checking the
Unit, Integration and Browser results against the catalog. `-SkipBuild` requires its
matching build stamp. A catalog repair must reach the later scopes that the earlier
failure prevented CI from running. The subsequent headless-host gate publishes outside
the checkout for isolation while using the standard `Release` build outputs.

## Documentation

```powershell
./tools/Validation/Test-Documentation.ps1
```

Run this after changing maintained Markdown, repository metadata, public paths, or source-truth claims represented by the validator.

## Portability Static Gate

This gate is mandatory before closing a CI/test repair, any change under `.github`,
`src`, `Templates`, or `tools`, or any protected root build/configuration file. Include
supporting production edits, shared test fixtures, and changes brought in by a merge
when assessing the final change. Running only affected tests or leaving the full .NET
suite to CI does not waive this static gate.

The baseline fingerprints reviewed portability-sensitive source. A legitimate source
edit can therefore produce both an `ADDED` finding and a `STALE` allowance even when the
resulting code remains portable, including dependency version updates, constructor
signature changes, or additional shell steps.

Run the same tooling used by CI from the repository root:

```powershell
$portabilityScan = Join-Path ([System.IO.Path]::GetTempPath()) (
    "candoitall-portability-{0}.json" -f [guid]::NewGuid().ToString("N")
)

python ./tools/Validation/Portability/test_enforce_portability_baseline.py
python ./tools/Validation/Portability/test_scan_artifacts_for_secrets.py
python -m unittest discover -s ./tools/Validation/Rendering -p "test_*.py"
python ./tools/Validation/Rendering/check_rendering_register.py --repo .
python ./tools/Validation/Portability/scan_portability.py --repo-root . --output $portabilityScan --tracked-only
python ./tools/Validation/Portability/enforce_portability_baseline.py --scan $portabilityScan --baseline ./tools/Validation/Portability/portability-risk-baseline.json
```

The rendering register is a separate part of the CI job. Review changed rendering
inputs against [UI component seams](architecture/ui-component-seams.md), update only
their entries in [the rendering register](architecture/components-decoupling-register.json),
and rerun its check after the final source edit. A passing portability baseline does
not replace this review or the affected runtime tests.

The scan must cover the complete proposed source and must not be truncated. Check
`git status --short`: if new protected files are untracked, repeat the scan without
`--tracked-only` to include them before reviewing or refreshing the baseline. Do not use
a scan limited to changed files or an old CI artifact as the refresh input.

If enforcement reports a delta, inspect every finding. Repair new platform assumptions,
hard-coded machine paths, shell coupling, or other genuine portability defects, then
regenerate the scan after any source edit. When the remaining findings are intentional,
including reviewed fingerprint/count changes or removed findings, refresh the baseline
in the same change only after that review:

```powershell
python ./tools/Validation/Portability/enforce_portability_baseline.py --scan $portabilityScan --baseline ./tools/Validation/Portability/portability-risk-baseline.json --write-baseline
git diff -- ./tools/Validation/Portability/portability-risk-baseline.json
python ./tools/Validation/Portability/enforce_portability_baseline.py --scan $portabilityScan --baseline ./tools/Validation/Portability/portability-risk-baseline.json
```

Do not use `--write-baseline` to conceal an unexplained result, weaken scanner patterns,
or defer the update to a later change. `ADDED` and `STALE` findings both block closure
until the code and reviewed baseline agree and the final no-write enforcement passes.

## Documentation evidence validation

`./tools/Validation/Test-Documentation.ps1` rejects tracked runtime logs. It carries one
format rule for sealed evidence: a durable `.log` inside a tracked working bundle is accepted only
when the owning tracked `MANIFEST.sha256` contains exactly one matching path and its hash
matches the current file. Untracked manifests, modified logs and unsealed logs do not
qualify; `.pid` and `.pyc` files remain forbidden. The rule is about the format, not about
any particular directory: when no such path is tracked it simply never applies, and its own
tests build a disposable fixture instead of reading a real one. New task-specific evidence
limits still apply.

Run `./tools/Validation/Test-DocumentationEvidence.ps1` to check the acceptance and
rejection cases, then run the canonical documentation validator. Both commands only
validate; the evidence tests create and remove their own temporary fixture.

## Focused HTTP Integration

For CRM/HR API changes, build the affected production project and run the real HTTP-host
slice. Record and confirm its expected discovery count first:

```powershell
dotnet build .\src\Modules\CanDoItAll.Modules.CrmHr\CanDoItAll.Modules.CrmHr.csproj --configuration Release /m:1
dotnet test .\tests\Solutions\CanDoItAll.Tests.Integration.slnx --configuration Release --list-tests --filter "FullyQualifiedName~CrmHrApiIntegrationTests" /m:1
dotnet test .\tests\Solutions\CanDoItAll.Tests.Integration.slnx --configuration Release --no-build --no-restore --filter "FullyQualifiedName~CrmHrApiIntegrationTests" /m:1
```

This proof must create and read linked records through `/api/crm-hr`; direct service or database setup does not validate the HTTP boundary.

Use the same pattern for other API families: choose the narrowest real-host test slice.
Run the stable aggregate afterward only when one of its explicit triggers applies.

For LLM Chats, the focused real-host slice keeps Web, hosted dispatch, application behavior, provider
resolution, EF stores, SSE transport, and PostgreSQL real while replacing only the live external
provider boundary:

```powershell
dotnet test .\tests\Solutions\CanDoItAll.Tests.Integration.slnx --configuration Release --list-tests --filter "FullyQualifiedName~LlmChatsApiPostgreSqlIntegrationTests"
dotnet test .\tests\Solutions\CanDoItAll.Tests.Integration.slnx --configuration Release --no-build --no-restore --filter "FullyQualifiedName~LlmChatsApiPostgreSqlIntegrationTests"
```

Use the focused migration and `LlmChatsDatabaseTransferIntegrationTests` cases when changing schema or
transfer behavior. Use a `FullyQualifiedName~LlmChat` filter for the narrow owning Unit or Integration
project while iterating; do not run an unfiltered project merely to validate one LLM Chat change. The
stable aggregate is additional proof only when a broad-gate trigger applies.

The LLM Chat event-stream slice verifies `202 Accepted` before slow-provider completion, durable lease
dispatch, replay, `Last-Event-ID`/`after`, gap signaling, heartbeats, terminal closure, disconnect
independence, explicit cancellation, server-owned origin, exact authorization scopes, and redaction.
Do not replace it with an in-memory endpoint test when changing HTTP, SSE, migration, or multi-host
ownership behavior.

## Browser Gate

`AgentChatRefreshBrowserTests` runs explicitly in the Linux CI job after Chromium
installation. It holds a real agent operation at the deterministic provider fixture,
disposes the disconnected circuit, performs normal and cache-bypassing refreshes,
reopens the original chat and restores its Project Structure view. It asserts the
same run and session complete with one provider request. The CI step requires exactly
one discovered test and uploads its screenshots and execution evidence.

The associated unit topics are `AgentChatBackgroundExecutionTests`,
`AgentChatRecoveryServiceTests`, `AgentChatRecoveryProjectionTests`,
`AgentChatReturnLocationTests` and the frozen-observation cases in
`AgentTurnContextCaptureServiceTests`. `AgentChatOwnerProviderTests` exercises the Web
identity adapter. Component disposal inside a reused bUnit service provider does not
substitute for disposing the whole submitting circuit scope.

Build the Playwright project and install Chromium once per machine:

```powershell
dotnet build .\tests\Solutions\CanDoItAll.Tests.Playwright.slnx --configuration Release
powershell -NoProfile -ExecutionPolicy Bypass -File .\tests\Playwright\CanDoItAll.Tests.Playwright\bin\Release\net11.0\playwright.ps1 install chromium
```

Run the non-quarantined browser gate:

```powershell
dotnet test .\tests\Solutions\CanDoItAll.Tests.Playwright.slnx --configuration Release --no-build --no-restore --filter "Category!=Quarantined" /m:1
```

Playwright hosts infer the active build configuration from the test output path. Set `CANDOITALL_TEST_CONFIGURATION` only for a non-standard output layout.

## Live-Process Gates

`BlazorDeliveryLiveTests` gives the complete multi-agent delivery 90 minutes, including
implementation, independent browser QA, any bounded repair and result writeback. The
former 40-minute harness deadline canceled a PWA run during screenshot review after its
build and tests passed and QA collected gameplay, host cleanup and offline evidence.
This test-only budget does not change production step deadlines or completion requirements.

Run the application integration slice:

```powershell
dotnet test .\tests\Solutions\CanDoItAll.Tests.Integration.slnx --configuration Release --no-build --no-restore --filter "Category=LiveProcess" /m:1
```

Run the sibling DotNetWatch integration project from this repository root:

```powershell
dotnet test ..\CanDoItAll.Mcp\tests\CanDoItAll.Mcp.DotNetWatch.IntegrationTests\CanDoItAll.Mcp.DotNetWatch.IntegrationTests.csproj --configuration Release --filter "Category!=Quarantined" /m:1
```

The DotNetWatch assembly uses this repository for workspace settings and runtime state. Its live and long-running tests remain outside the routine gate.

## Unfiltered Suite

```powershell
dotnet test .\tests\Solutions\CanDoItAll.Tests.Stable.slnx --configuration Release --no-build --no-restore
dotnet test .\tests\Solutions\CanDoItAll.Tests.Playwright.slnx --configuration Release --no-build --no-restore
```

Do not report the full suite as green unless both exact no-filter commands pass after the
required browsers, hosts, databases, and sibling processes are available. Expected
quarantine failures and missing environment dependencies are still failures of this
gate and must be reported as such.

The external shared-provider browser cases need two separately owned fixture pairs.
For the synthetic pair, set `CANDOITALL_SHARED_UI_SHARED_URL`,
`CANDOITALL_SHARED_UI_CLIENT_URL`, `CANDOITALL_SHARED_UI_SHARED_SOURCE_URL`
(reachable from the client host), `CANDOITALL_SHARED_UI_UPSTREAM_URL` (reachable from
the publishing host), `CANDOITALL_SHARED_UI_UPSTREAM_TOKEN_FILE`,
`CANDOITALL_SHARED_UI_VISION_IMAGE` and `CANDOITALL_SHARED_UI_EVIDENCE_DIRECTORY`.
The upstream URL is explicit; the tests do not assume a particular Docker hostname.
Start both synthetic hosts with `AgentFramework:Providers:SeedDefaults=false` so the
empty-client case has no managed providers or runtime fallback. A normal application
startup is not an empty provider fixture.
Set `CANDOITALL_ALLOW_SHARED_PROVIDER_FIXTURE_WRITES=1` only for these disposable
synthetic fixtures. Bootstrap the provider-import scenario before the full run,
because its companion simple-chat case consumes the imported catalog.

Keep the real pair separate. Set `CANDOITALL_REAL_SHARED_URL`,
`CANDOITALL_REAL_CLIENT_URL`, `CANDOITALL_REAL_UI_EVIDENCE`,
`CANDOITALL_REAL_OLLAMA_URL`, `CANDOITALL_REAL_PUBLISHER_OLLAMA_URL`,
`CANDOITALL_REAL_OLLAMA_PROFILE`, `CANDOITALL_AVATAR_UI_EVIDENCE` and the private
`OPENAI_API_KEY`. Prepare its published
providers, imported source and acceptance agents, then run both real catalog setup
cases before the full suite: the execution cases read their model-inventory evidence.
These cases make real provider calls. Keep credentials out of retained evidence and
dispose the owned hosts and database leases after their last use.

## Memory UI boundary proof

`tests/Components/CanDoItAll.Memory.UI.Tests` is in Components, Stable and the actual component
CI shards. It builds the standalone sandbox and tests the shared controller, raw controls,
request and effect identity, extension lifetime and negative dependency closure. Its stable
filter is `FullyQualifiedName~CanDoItAll.Tests.Components.Memory` in that owning project.

The existing Memory page/editor/round-trip/validation/surface tests remain in the main
component project. `MemoryWorkspaceOwnerTests` exercises the real production facade and
PostgreSQL stores, including read-back failures, partial demo writes, pre-dispatch capture,
profile changes and unsupported claims. `MemoryBrowserTests` uses an owned production host
with explicitly enabled shipped Mock/HTTP drivers and a held loopback HTTP response, plus
the backend-free sandbox. These test settings do not change application defaults.

Use current source-derived discovery counts and the same filtered, newly built assemblies
for execution. Transport/protocol/Agent/API consumers are selected by actual impact.
[The Memory boundary record](architecture/memory-ui-boundary.md) contains the extraction's
current evidence, measurements, scope decisions and standalone asset proof.

## Resources UI boundary proof

`tests/Components/CanDoItAll.Resources.UI.Tests` is registered in Components, Stable and
all three actual CI component-shard project lists. It tests the shared presentation
controllers and complete Registry/Browse renderer with real BaseLib, FileBrowser and
read-only FileInteraction descendants. It needs no production database or file provider.

```powershell
dotnet test tests/Components/CanDoItAll.Resources.UI.Tests --configuration Release --list-tests --filter "FullyQualifiedName~CanDoItAll.Tests.Components.ResourcesUi" /m:1
dotnet test tests/Components/CanDoItAll.Resources.UI.Tests --configuration Release --no-build --no-restore --filter "FullyQualifiedName~CanDoItAll.Tests.Components.ResourcesUi" /m:1
```

Derive the expected count from current facts and expanded theory rows before discovery.
The main component project retains the existing Resources page, browse and postcommit
tests, with the real Workspace configuration fallback and FileTools action/picker consumers.
Do not drop shared TestLab rows from owner regression selections because Resources moved.

`ResourcePromotionOutcomeTests` uses actual PostgreSQL commits and task-owned files.
Only revision/log/cleanup and acknowledgement fault boundaries are substituted. A real
transaction-committed interceptor proves that a lost acknowledgement stays unknown;
exact identity review does not replay the write. Existing admission, owner persistence,
connector, Memory source and Workbench projection tests cover the unchanged owner rules.

`ResourcesBrowserTests` uses its owned production Web host for registry CRUD and real
file promotion/reopen/download, and an independent database-free sandbox for focus, raw
fields, held operations and retirement. Set the browser child-host configuration to the
configuration actually built; use the isolated PostgreSQL prerequisite above. Local
application launches and external FTP/IPFS transports are not exercised by these tests.

The [Resources boundary receipt](architecture/resources-ui-boundary.md) records exact
executed selections, source and published asset proof, source-mode graph/watch and
three-sample edit measurements. Portability, documentation/evidence and secret gates
remain mandatory; targeted test success does not replace them.

## Workspace completion proof

`tests/Components/CanDoItAll.Workspace.StorageRecovery.UI.Tests` belongs to Components,
Stable and all three CI component shards. It exercises the real renderer, independent
read lifetimes, command admission, retained acknowledgements and the backend-free
sandbox dependency closure. The existing `StoragePlacementRecoveryDialogTests` still
tests the production composition wrapper.

`StorageRecoveryBrowserTests` prepares genuine interrupted Workflow outputs in a private
PostgreSQL host, continues them through the production UI and independently compares
file hashes, original receipts and run state. It also checks a real read-only managed
credential. Its authenticated browser circuit uses the server-advertised LongPolling
transport so the test credential's HTTP header reaches the circuit; authorization
services are unchanged. `StorageRecoverySandboxBrowserTests` covers source and published
Production assets without a backend. Neither is live-model evidence.

Use build-backed discovery and the same filter for execution:

```powershell
dotnet test tests/Components/CanDoItAll.Workspace.StorageRecovery.UI.Tests --configuration Release --list-tests /m:1
dotnet test tests/Components/CanDoItAll.Workspace.StorageRecovery.UI.Tests --configuration Release --no-build --no-restore /m:1
dotnet test tests/Playwright/CanDoItAll.Tests.Playwright --configuration Release --filter "FullyQualifiedName~StorageRecoveryBrowserTests|FullyQualifiedName~StorageRecoverySandboxBrowserTests" /m:1
```

The PostgreSQL, browser and private-root prerequisites above apply to the production
journey. The [Workspace completion record](architecture/workspace-completion-ui-boundaries.md)
keeps stage proof distinct from the later frozen full-application campaign.

The corresponding Data Sources leaf suite covers stable drafts, one-use password input,
independent reads, scoped operation receipts and held transfers. `DataSourcesOwnerTests`
uses real private PostgreSQL/control-plane owners; `DataSourcesBrowserTests` exercises
profile save, physical schema creation, partial transfer and actual owned-host restart.
`DataSourcesSandboxBrowserTests` runs source and published Production with no backend.

Configuration's renderer stays in the existing Configuration.UI project. Main Components
contains `ConfigurationSchemaRendererTests`, `ConnectorConfigFieldEditorTests`,
`SettingsRendererTests` and the real `WorkflowImageGenerationSettingsRendererTests`.
`ConfigurationSandboxBrowserTests` covers its independent source/published host;
`ConfigurationWorkflowBrowserTests` saves and reads back actual generic and registered
settings without executing external effects. See the [Workspace closure map](architecture/workspace-closure-map.json).

Live UI proof additionally requires an existing absolute `CANDOITALL_LIVE_REQUEST_BUDGET_FILE`
containing a JSON reservation list, initially `[]`. Keep the same file across campaign
retries. A test-only loopback proxy reserves before each outbound Responses request,
refuses after ten in an execution or forty in the campaign, and forwards only to the
configured OpenAI Responses destination. It never records credentials or message bodies.
The private provider catalog is changed through its normal owner; application authority
and provider/runtime implementations stay unchanged. `LiveRequestBudgetTests` verifies
concurrent and persisted admission without sending model requests. Evidence separately
records outbound reservations, HTTP success and actual provider-history journal rows;
tool-admission batches are no longer represented as request counts.

## Agents completion proof

[AC1](architecture/agents-completion-ac1.md) records the shell, complete Usage family,
runtime/log, floating context/close and avatar presentation boundaries. The independent
`CanDoItAll.AgentFramework.UI.Tests` suite exercises the actual light components; native
`AgentsShellTests`, Usage lifetime tests, conversation/dialog tests and Voice/SimpleChats
tests remain in their owning assemblies. Scheduler projection/startup and Workflow preview
identity repairs additionally require native PostgreSQL integration tests. Discover each
focused selection from freshly built binaries and retain its TRX and exact source state.

The Simple Chat dialog family uses `ConversationDialogSurfaceTests` in the
light AgentFramework.UI.Tests project and `LlmChatConversationWorkspaceTests` in native
Components. After changing that leaf, also run the three
`LlmChatUiRegistrationAndArchitectureTests` in Unit against the final source; their
forbidden-service/reference scan must include newly added files. The native browser
Simple Chat case separately proves create/send/rename/archive/reload with accepted
conversation identities and definition revisions.

The final external-fixture browser selection includes `SharedProviderNativeDefaultsUiTests`,
`SharedProviderNativeConsumerTests`, `SharedProviderCustomMetadataTests` and
`SharedProviderFinalUiTests`. These require the owned three-instance runner's explicit
write gate and fixture/evidence directories. They script only the remote model response;
native definitions, chats, approvals, files, usage and History use real owners. Run these
sequentially because they share the deterministic upstream script. A failed setup is not
permission to replay it: inspect committed identities and effects before any correction.
Use unique attempt directories and preserve the first failure.

The consumer fixture retains an unconfirmed deterministic response plan when a browser
assertion or native continuation fails. It clears only its own confirmed completed plan
at disposal and refuses an unconfirmed replacement. Inspect the original native run and
script progress before another campaign changes the upstream. Clearing a response plan
while an approval continuation is still preparing changes that run's eventual input.
`SharedProviderConsumerFixtureTests` exercises this cleanup boundary against the actual
owned control endpoint without dispatching an Agent run.

The AC1 Scheduler case leaves its completed finite plan enabled through two restarts on
the same store, compares original run/detail records, and then fires a separate future
plan. The older WF1 Quartz browser case pauses its own plan for cleanup; it does not prove
the AC1 restart requirement. Settings reloads use the full shared navigation helper,
including the interactive-render barrier after the startup prompt has been dismissed.

New AC1 browser validation uses only 1920×1080 at scale 1. The source and independently
published `/completion`, `/adjuncts` and `/simple-chat-dialogs` specimens exercise real Charts, Dialog, CopyButton,
InputFile and avatar assets, independent views, footer/focus and error/retry states. Voice
media lifecycle proof uses owned audio bytes and actual browser Audio/object URLs, with
no paid synthesis. Controlled specimens do not substitute for native effect proof.

One final frozen Stable checkpoint is justified by the startup-owner correction and public
presentation boundary. Do not rerun the broad suite after each dialog. Keep original full
run failures and later focused qualifications separate, account for nonserializable theory
expansion, and compare measured elapsed time with current CI budgets. The portability
gate, source/delta secret-scan coverage and documentation validation remain mandatory.

AC1 freezes Stable at signed `f9dd2b02`. Its later bounded SimpleChat dialog delta
is qualified by seven fresh owning builds, the 20/5/3 native/leaf/boundary selections,
source/published specimens and the exact-source native image. No composition, root-build,
schema, persistence, project-reference or shared Stable-infrastructure change follows
that checkpoint. The separate external-browser fixture cleanup fix has its own
failing-first native control-endpoint regression. Preserve the original Stable failure
and per-assembly results; a scoped secret-scan pass does not turn the full run green.

Native Usage proof must inspect source coverage before interpreting totals. A fresh
file-backed Agent workspace can require explicit initialization through the existing
`tools/UsageIndex` maintenance executable; Overview/API reads do not backfill history.
Use the actual owned workspace root and organization scope. Preserve the original
partial snapshot, run the resumable command without rebuild/migration flags unless
independently required, and verify canonical execution/observation payloads are unchanged.
Then compare real Agent and SimpleChat aggregate totals with all three native dialogs,
retaining the accepted workload and UTC interval and the independent dialog lifetimes.

The shared-provider consumer fixture exposes `initialize-usage-index --role client-a`
through its role-bound orchestrator. The AC1 Runtime/Usage browser case runs this explicit
maintenance step after creating its canonical usage records and before opening Overview.
It uses the active profile's workspace root and organization scope, resumes incomplete
indexing, and requests neither migration nor rebuild. The native dialog assertions remain
required; an empty or partial view is not accepted as successful usage proof.

`WorkflowStructureDeliveryPersistenceTests.Automatic_asset_delivery_does_not_take_dispatch_from_an_active_workflow`
pauses native asset preparation after its transaction commits and before storage dispatch.
Automatic delivery must leave uncommitted outputs with a running workflow, while completed
and failed runs remain recoverable. An existing native receipt can still be acknowledged.
Run this regression with the native `SchedulerDeliveryBrowserTests` journey; a storage
receipt or a test-only replay does not prove that the scheduled workflow itself completed.

Browser fixtures that seed persisted providers must set their typed connector key as well
as their provider kind. Incomplete provider records poison subsequent runtime-snapshot
initialization in a reused fixture. Evidence tests must capture their own screenshots and
use valid file payloads; historical screenshots are not prerequisites for an independent run.
After choosing New, wait for the replacement editor before filling it. Storage upload
evidence must verify the saved catalog's host binding and health through
`IStorageConnectionTestService`, then refresh the catalog and reselect the saved target. The wizard tests its draft;
that unbound filesystem input correctly reports Unavailable and must not acquire a host
binding implicitly.

Native PDF preview evidence uses the full Chromium channel (`Channel = "chromium"`)
with headless operation. Install Chromium without `--only-shell`. Assert the PDF surface
is visible and the browser fallback is absent before capture; the outer file interaction's
loaded state alone does not prove that the browser rendered its PDF. The storage artifact
test waits for the fixture PDF's colored marker within the viewer's bounds in an uncropped
page screenshot. Cropped element captures can omit the native plugin's painted surface.
This checks painted content without depending on JavaScript access to plugin frames. See the
[Playwright headless migration guidance](https://github.com/microsoft/playwright/issues/33566).

The live chat activity stream can report completion before its host reloads the saved
workspace. Before opening the execution log after a completed turn, wait for the chat's
Send control to become enabled; the reload advances the selection generation and cancels
dialogs from the previous generation. Approval journeys likewise wait for the activity's
`Approval required` phase and then the host's approval controls, each within its bounded
deadline. A runtime event alone does not prove that the interactive workspace has settled.

## Workbench Content UI WB4

The independent renderer tests are in `tests/Components/CanDoItAll.Workbench.Content.UI.Tests`.
They are registered in Components/Stable and the three explicit CI component lists.
Build the owning test assembly, verify discovery with `--list-tests`, then execute the
selected cases with `--no-build --no-restore`. Native text owner coverage is in
`ProjectStructureTextAssetLifetimeTests`, `ProjectStructureTextAssetCreateDialogTests` and
`ProjectStructureTextAssetCreationCoordinatorTests` in the main Components test project.
The lifetime cases require the native PostgreSQL harness. The independent sandbox and
its Fast/Parity commands are documented in
[the sandbox README](../src/Sandboxes/CanDoItAll.Workbench.Content.UiSandbox/README.md).
See [WB4's boundary and evidence record](architecture/workbench-content-wb4.md) for current
proof and incomplete groups. Only 1920×1080/DPR1 is in the WB4 visual campaign.

### Workbench Execution completion (WB6)

The remaining Workflow and full Process staffing renderer family lives in
`src/UI/CanDoItAll.Workbench.Execution.UI`. The actual nested picker/details/switch dialogs
are in the same leaf. The native Workbench module retains authority, preparation, execution,
accepted identities and durable cleanup receipts. Managed-file disposition belongs to
Content.UI. See [the full census and boundary record](architecture/workbench-execution-ui.md).

Build the native Workbench module and affected light leaf/sandbox first. Refresh the owning
assemblies, then confirm discovery for `ProjectStructurePageWorkflowNodeTests`,
`ProjectStructurePageProcessLaunchScopeTests`, `ProjectStructurePageProcessLinkTests`,
`ProjectStructureProcessAssignmentDialogTests`, `ContentDeleteTests` and the independent
Execution suite. The two existing Insights deletion-lifetime cases cover the original native
prompt through the new Content renderer. PostgreSQL remains explicitly isolated.

The Execution test project is included in Components/Stable and all explicit component CI
selections. The independent host exposes `/workflow` and `/process`; the Content host adds
`/deletion`. Use 1920x1080/DPR1 for this completion checkpoint. Provider fixtures, genuine
model rehearsal, published asset checks, watch measurements and native recovery are separate
proof lanes. A full Stable checkpoint is explicitly required by the WB6 package after source
settles, without repeating the aggregate for each renderer phase.
