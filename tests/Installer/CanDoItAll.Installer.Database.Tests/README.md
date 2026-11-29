# Windows PostgreSQL lifecycle tests

These tests exercise the Windows database adapter's handling of existing resources, unsafe external connection options and absent adoption manifests. Separate live cases capture and restore managed native and Docker databases and stage a native PostgreSQL 16 database onto PostgreSQL 18.6. They use explicitly owned test resources.

The [installer test runner](../../../tools/installer/Test-WindowsInstallerProjects.ps1) checks discovery, runs the safety cases and selects the native checkpoint case on Windows. For the supported inputs and operator cutover boundary, see [Windows PostgreSQL lifecycle](../../../src/Installer/CanDoItAll.Installer.Windows/README.md).
