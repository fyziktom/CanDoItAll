# Instance wizard component tests

These bUnit tests render the [Razor wizard](../../../src/Installer/CanDoItAll.Installer.Ui/README.md) with a controlled installer client. They inspect the submitted plan and worker token, provider and model changes, recovery choices around write admission, and explicit restore acknowledgement.

The [installer test runner](../../../tools/installer/Test-WindowsInstallerProjects.ps1) verifies discovery for this selection. The [Windows setup verifier](../../../tools/installer/Test-WindowsCandidate.ps1) separately exercises the real MAUI host and recovery executable.
