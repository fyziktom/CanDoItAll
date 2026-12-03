# Resolve Blazor delivery contract

Read project structure and run prompt. Resolve Blazor mode (SSR, WASM, or WASM PWA), product root, requested external output root, managed process artifact root, process run id, acceptance criteria, routes/screens, backend/API expectations, exclusions, and required evidence writeback targets. Keep product files and evidence separate: write contract/handoff proof under the managed process artifact root shown in the run context (`artifacts/process-runs/<run-id>` or a child path), not under `output/` unless `output/` is the approved product root and this step is authorized to mutate product files. Keep the app description generic and do not add sample-specific assumptions.

Read the exact `ProjectNodeId` and record its id and kind for final writeback. Use the launch-selected WorkItem or delivery ProjectBlock as the direct parent of the result Note. If the selected node is missing or has an unsupported kind, return Blocked with the current read evidence.

## Evidence

Record commands, files, URLs, screenshots, console messages, errors, assumptions, and project-structure writeback references as applicable.


