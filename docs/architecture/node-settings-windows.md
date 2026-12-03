# Node settings in workflow and process editors

## Starting point

The Steps tab of a process mounted two independent editors. Opening an object on the canvas displayed a small inspection window. The editable step form lived below the canvas, maintained its own selection and defaulted to the first step. Editing a router or an artifact required finding its producing step again. The workflow canvas used a permanent inspector with Definition, Node setup, Routes, Preview and Sharing. Double-clicking also opened a modal with a second implementation of Node setup. Human input, agent and subworkflow references were available only in the inspector. Raw executor configuration and outgoing decision routes were available only in the modal.

| Authoring surface | Source of truth and implications |
| --- | --- |
| Workflow node | The ten `WorkflowNodeKind` values are Start, End, LlmCall, Triage, StrictLogic, Executor, Artifact, HumanInput, AgentStep and Subworkflow. `WorkflowCanvasSurface` edits a document draft. Saving commits the graph. Start and End have protected kinds and deletion. An LLM call carries a prompt snapshot and provider/model settings. An executor has a descriptor, typed settings and an execution policy. Human input has a request kind. Agent and subworkflow references have their own identities. Shapes, instructions and outgoing edges must follow the selected kind and graph direction. |
| Workflow definition | Name, description, backend, validation, preview, sharing and the graph-wide edge list have definition scope. History and Analytics belong to the workspace. A node window must be usable without any of these occupying a permanent column. |
| Process node | The canvas projects Step, BranchRouter, Role, Artifact and SubprocessBoundary. Step, router and boundary identify an owning step. An artifact needs both producer and artifact key. A role has its own key. A visual clone can represent the same underlying record. Step kinds are Start, Work, Decision, Review, Approval, Delivery, Subprocess and End. Stored configuration can also determine applicability, especially for older definitions. |
| Process step form | `ProcessDefinitionStepEditorPanel` and `ProcessStepEditorState` represented a single mutable draft. The command sends the whole step and a version token. A save from one window must preserve edits in another. The previous form covered identity, timing, governance flags, operation scope, five contract summaries and partial routes and artifacts. |
| Process field gaps | The step projection supports decision role, responsibility bindings and the StartProjectNodeProcess operation. Routes carry a description, a typed step or artifact destination and a loop policy. The projection derives the destination summary. Artifacts carry a template, required/trust/sensitivity policy, reuse/validation, workflow output and child-output binding, in addition to title, kind and retention. Subprocess mappings bind a child definition, snapshot and outputs. The old form showed only part of these contracts. Executable references and identity keys retained by the native adapter must survive edits to adjacent fields. |

## User stories and acceptance

| ID | As an author I want to… | Acceptance |
| --- | --- | --- |
| S1 | Start with a usable graph and discover settings from its canvas. | Steps / Editor opens onto the canvas. Double-click or an explicit node action opens a named settings window. Ordinary selection, pan and zoom remain available. |
| S2 | Read A while editing B. | Two different nodes remain visible in two independently movable, scrollable and resizable windows. Each retains its own active section. Reopening A activates its existing window. Closing or minimizing B leaves A usable. |
| S3 | Copy one value without importing a complete node. | Standard text selection, copy and paste transfer a field between windows. The destination draft changes only at the edited field. Titles, identifiers, references, secret values and policies are never copied implicitly. |
| S4 | Understand what an adjustment affects. | Window titles identify the object. Tabs describe only settings available for its kind. Definition-wide controls have an explicit entry point. Window actions and form labels remain reachable using a keyboard. |
| W1 | Set up the selected workflow node without visiting a second editor. | Start/End protections hold. HumanInput, AgentStep, Subworkflow, prompt binding and provider/model, executor schema/custom fields, raw JSON, policy, shapes and applicable instructions remain reachable in their respective kinds. Invalid raw values stay attached to their node and stop an invalid save. |
| W2 | Configure this node's branches while keeping an overview of the graph. | Node routing actions resolve their source by stable ID. The graph-wide route editor, definition metadata, validation, preview, sharing, History and Analytics remain reachable. |
| W3 | Switch between workspace tabs or delete a node without leaking changes. | Two definitions may have identical local node IDs. Each edits its own graph draft. Removing a node or replacing a document retires its settings. Switching focus never retargets another window or an outstanding picker. |
| P1 | Open the exact process object I am looking at. | Steps open on their details, routers on the owner's routes, artifacts on their producer's expectation, subprocess boundaries on their child mapping. Roles lead to the named role. Multiple visual references to one owner do not create competing silent copies. |
| P2 | Describe the work and people responsible for it. | The step editor exposes timing, controls, typed operations, contracts, decision role and responsibility bindings. A user can preserve, change and remove an optional assignment. |
| P3 | Specify a route that the runtime can follow. | A step destination can be selected by identity. Artifact waits and backward routes expose their relevant targets and loop controls. A wrong or incomplete destination is surfaced before a successful save. |
| P4 | Set the terms on which an artifact can be produced or reused. | Required status, trust, sensitivity, retention, validation, future usage and output bindings can be inspected and edited. Editing a title retains its mapping. Optional artifacts remain reachable. |
| P5 | Configure a child process on the relevant step. | Child definition, snapshot and output mapping are available on a subprocess or an existing mapped step. Mapping and save commands retain the owning step. |
| P6 | Save one step while another is open. | The intended step is committed through the existing versioned command. A newer version, deletion or a conflicting edit never silently overwrites a local draft. The user can correct invalid input or discard it explicitly. |
| S5 | Keep a clear desktop workspace. | Check an unobstructed canvas and two open windows at desktop sizes. Window headers and actions stay reachable, long fields scroll within the window, and the document does not gain horizontal overflow. |

The process template inventory also contains runtime execution classes, driver/tool plans, capability and evidence contracts, dependency and material-input graphs, payload schemas and child forwarding policy. These are executable contracts with their own validation and native owners. The step command currently projects only the editable subset above. Preserve unprojected data during every form save. The canvas continues to own structural edits. This change does not introduce a raw executable-template editor.

## Architecture and implementation sequence

1. Put window presentation in the feature-neutral editing UI, reusing OverlayLib window chrome and its existing browser runtime. Keep identity, stacking, placement, sizing, minimizing and focus consistent across the two canvases. Use workspace-local window state. Place windows on opposite sides initially and give the body a single scroll area. Project titles and typed content from the host.
2. In workflow authoring, consolidate the two node forms and bind every event to its document occurrence and stable node ID. Derive sections from kind. Keep raw fields and reference pickers bound to that identity. Expose graph settings and preview separately. Edit the existing workflow draft and use its existing save boundary.
3. In the process workspace, resolve canvas objects to typed authoring targets. Reuse one step draft for visual references to the same owner and maintain separate drafts for different steps. Keep the role command separate. Initialize the section from the opened object, scope form IDs to the window, and use projection versions and receipts for writes. Supply the missing options through the native editable contracts. Verify the add-and-edit path as well as existing definitions.
4. Update callers and tests from the former pinned panel and blocking modal to the visible, named windows. Keep template previews read-only. Review scoped styles, generated assets and the rendering register together with the code.

## Test plan

| Layer | User stories and evidence |
| --- | --- |
| Component and state tests | Exercise stable window keys and focus/reopen, kind and section applicability, deletion, scoped callbacks, invalid raw values, independent draft edits and command targeting. Cover both the reusable renderer and feature owners. |
| Native authoring tests | Read back saved process role, outcome, artifact and child bindings through the existing authoring owner. Check conflict handling and preservation of executable fields beyond the projection. Exercise graph draft edit/save round trips. |
| Desktop browser | Open at least two different nodes on each actual editing surface. Change tabs independently, select and copy text, move/resize a window, focus/reopen it, close it and use the canvas again. Inspect whole-viewport screenshots with the windows open. Cover both domains and the definition-level actions. |
| Closure | Build the application and affected tests in standard configurations. Run portable-source and rendering checks, then bring up the Release host on 5032 with its original workspace and active database profile. |

## Desktop verification

Chromium exercised the product workspace at 1440 × 900 and 1920 × 1080 in both light and dark themes. The workflow comparison used Start and End. The process comparison used two distinct steps in the .NET architecture design and review definition. Both canvases opened with zero settings windows. Opening two objects placed their 440 × 500 windows on opposite sides of the graph, with no document-level horizontal overflow. At 1440 px the workflow name field occupied 364 px of the 397 px form. The process title occupied 380 px. Switching the destination to Payload or Contracts and closing it preserved the source window and its field.

Visual review caught a half-width workflow form and a clipped toolbar action at 1440 px. Stretching the form and using the existing labelled Toolbox icon gave the fields and toolbar actions their intended space. The narrower viewport was checked again after the toolbar change.

The retained receipt workflow added an executor to the desktop comparison. Its Executor, Payload, Routes and JSON tabs need more space than Start or End. The node window wraps those tabs so the full labels remain visible at the default size and after resizing. The process window uses the same arrangement for long section lists.

On the native process canvas, the role and its reference both opened Staffing and Template and bindings. An artifact opened directly on Artifacts, a subprocess boundary on Subprocess, and the review-disposition router in Branching code review exposed only Routes. The two-domain browser regression used actual keyboard clipboard shortcuts and mouse gestures to edit the destination, drag its header, resize its lower corner and close it. The reference retained its value and active section throughout.
