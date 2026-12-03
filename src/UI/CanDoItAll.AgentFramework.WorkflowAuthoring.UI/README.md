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
