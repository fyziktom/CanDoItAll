# Instance management wizard

This Razor class library renders instance selection, storage, onboarding, plan review and recovery actions. The draft carries the choices that the operator reviewed. Changing a provider invalidates the previous model selection. The worker's reported journal phase determines which recovery actions the view offers.

An `IInstallerClient` implementation supplies catalog reads and maintenance commands. The [Windows desktop host](../CanDoItAll.Installer.Desktop/README.md) connects it to the recovery console. The [Razor tests](../../../tests/Installer/CanDoItAll.Installer.Ui.Tests/README.md) exercise the same component without a MAUI workload.
