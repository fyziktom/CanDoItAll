# Windows instance manager

The MAUI Blazor Hybrid executable hosts the [Razor wizard](../CanDoItAll.Installer.Ui/README.md), reads the packaged starter catalog and sends reviewed operations to the independent console over inherited process streams. Closing the window leaves a running maintenance worker in charge of its journal. The ready application opens in the user's browser.

Build the [installer solution](../CanDoItAll.Installer.slnx) with the Windows MAUI workload. A machine without WebView2 can display native recovery instructions and run the console directly. The [packaging guide](../../../tools/installer/README.md) explains how to verify both renderers in the installed executable.
