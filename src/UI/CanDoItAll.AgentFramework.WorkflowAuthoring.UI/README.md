# Workflow authoring rendering

The production canvas opens with the graph visible. Double-click a node or choose
Node settings to open its movable, resizable window. Opening another node leaves
the first window and its selected section in place. Workflow settings opens the
definition metadata, graph-wide routes, validation, preview and sharing. The same
canvas and node forms render in the independent WorkflowAuthoring.UiSandbox.

`WorkflowCanvasSurface` owns the editable document, canvas viewport, selected node
occurrence, nested dialog origins and draft revisions. The native module supplies
typed document, Prompt binding and preview operations. An accepted save updates its
identity before notifying the host; later edits remain in the document. A baseline
of the complete native definition preserves fields that the editor does not change.
Invalid raw JSON, GUIDs, numbers and route indices remain visible.

For an existing definition, the native host supplies a controlled current-read operation
and a metadata head hint. Check for updates opens a typed original/draft/current review.
Applying choices updates the local draft and its original version; Save remains a separate
action. Graphs are chosen as complete documents, preserving opaque settings. Choosing the
local graph also retains unfinished raw input. A changed draft, a newer head hint or a
failed reread invalidates the comparison. Unknown save outcomes remain non-retryable.

## Add or edit a model call

Use **Toolbox → Workflow nodes → LLM call**, the canvas quick-create menu, or
**Add with wizard**. All three open `WorkflowCallWizard`. Choose a standard model,
a decision model, or the image executor. An existing node opens directly on
the model step via **Edit call and prompts** or **Edit decision**.

* Standard calls have separate system and optional user instructions. The
  runtime appends two line breaks and the selected input to user instructions.
  Without a user prefix it keeps the standard workflow wrapper. An empty input
  path sends the whole payload. Use `$` for a JSON string or `$.order.title`
  for a nested property. Missing, repeated, blank or non-string values fail
  before the provider receives a request.
* Decision calls send one selected string and a yes/no question. Select an
  enabled provider, model and operation, then choose two confidence thresholds.
  A new decision wires three routes for `yes`, `no` and `uncertain` on
  `$.outcome`. Each receives JSON with the outcome and probability. Editing a
  decision keeps its routes. Dedicated decision models stay out of chat choices.
* Review shows what the provider receives. Confirming a fresh or changed call
  creates a separate reusable component and pinned Gallery prompt. Saving the
  workflow commits the node and routes. An unchanged prepared call is reused.
  Shared sessions require prompt write access to create a new call. Decision
  bindings remain in the native editor.

## Verify the path

`WorkflowCanvasAcceptanceTests` covers both creation modes, input validation,
review, reopening and reuse. `WorkflowShellSmokeTests` drives a browser through
a blank canvas, saves a standard call and checks the outgoing request against
an isolated provider. `WorkflowApiIntegrationTests.Workflow_decision_persists_a_dedicated_call_and_routes_the_selected_input`
exercises real persistence with a deterministic provider port.

For a live decision test use the isolated integration host. Set
`CANDOITALL_LIVE_OLLAMA_DECISION_MODEL` for `Workflow_decision_Ollama_live`, or
`CANDOITALL_LIVE_OPENAI_DECISION_MODEL` and `OPENAI_API_KEY` for
`Workflow_decision_OpenAI_live`. Each test sends a synthetic refund question
and checks the branch reached by the saved graph. The remote call can incur a
charge. Leave the model variables unset in ordinary test runs.

## Host boundaries

`WorkflowRouteFields`, `WorkflowExecutionPolicyEditor`, the provider/model selector
and image settings surface share the actual forms. The native settings slot keeps
renderer key, owner, trust and schema checks. No provider, database or runtime
service is resolved by this library. Opaque source model route IDs remain exact.

`WorkflowPreviewInputDialog` serves both native entry paths. Template catalogue and
read-only template canvas, run detail and event detail are also actual reusable
dialogs. Native owners retain reads, redaction, authority capture and admission.
Unknown effect acknowledgements never enable an automatic retry.

The existing `Workflows.UI` five-tab shell remains separate and lightweight. This
library consumes its catalog/result presentation; it does not introduce a reverse
reference. Comparison reuses the existing lightweight Editing.UI library and its pure
Editing dependency. The prior WF1 sibling-source closure was 17 projects; the shell remains
the same four projects. See [WF1 evidence](../../../docs/architecture/workflow-authoring-ui-wf1.md)
for qualified validation and remaining work.
