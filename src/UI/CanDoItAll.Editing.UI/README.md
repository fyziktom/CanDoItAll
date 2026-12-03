# Editing renderers

Typed comparison controls for the pure Editing model. Hosts own authorization, observation,
draft capture, freshness, reads and writes. This library uses Editing, BaseLib and OverlayLib.
Text is rendered as text; no prompt content becomes markup or an external identifier.

`DefinitionSharingFields` renders the two independent **Sharing** options for agents,
Simple Chats and workflows. It receives their values and emits change callbacks. Each
editor owns its draft and save operation.

`NodeSettingsWindows<TKey>` renders workspace-local settings windows inside a canvas stage
with OverlayLib assets. The canvas owns a `NodeSettingsWindowSet<TKey>`, the node titles and
each window's form. Opening a key again restores the existing form and focuses its heading.
Closing a window focuses its frontmost sibling or returns focus to the canvas.
The host retires removed keys with `Retain` and replaces or clears the set on a document change.
