# Node settings windows

`NodeSettingsWindows<TKey>` renders workspace-local settings windows inside a canvas stage
with OverlayLib assets. The canvas owns a `NodeSettingsWindowSet<TKey>`, the node titles and
each window's form. Opening a key again restores the existing form and focuses its heading.
Closing a window focuses its frontmost sibling or returns focus to the canvas.
The host retires removed keys with `Retain` and replaces or clears the set on a document change.
