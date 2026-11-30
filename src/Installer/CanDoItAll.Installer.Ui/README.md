# Instance management wizard

This Razor class library renders instance selection, storage, onboarding, plan review and recovery actions. The draft carries the choices that the operator reviewed. Changing a provider invalidates the previous model selection. The worker's reported journal phase determines which recovery actions the view offers.

An `IInstallerClient` implementation supplies discovery, catalog reads, maintenance commands and a user-selected diagnostic export. The [Windows desktop host](../CanDoItAll.Installer.Desktop/README.md) connects it to the recovery console. Progress follows confirmed journal stages and reconnects to the same operation ID after reopening the wizard. The [Razor tests](../../../tests/Installer/CanDoItAll.Installer.Ui.Tests/README.md) exercise the same component without a MAUI workload.

The bundled horizontal logo, indigo and cyan design tokens, and the Windows icon in `../Brand` come from AICanDoItAll Corporate Design v4. They are local assets so the wizard can open offline. The theme uses the corporate font stack with Segoe UI available on Windows.
