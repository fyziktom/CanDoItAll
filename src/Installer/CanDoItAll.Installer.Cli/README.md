# Instance recovery console

This executable runs installation and maintenance for the current Windows user. The desktop wizard and a terminal can start the same worker. Each operation has a durable identity and a journal on disk, so a new process can inspect an interrupted operation while the web host, database or desktop UI is offline.

The console verifies release files and resource ownership before switching or starting a host. It coordinates database and file checkpoints through the Windows adapter and calls the product maintenance command for profile, dataset and workspace operations. After the journal admits application writes, recovery moves forward. See the [operator guide and command examples](../../../docs/operations/windows-instance-manager.md) and the [product protocol](../CanDoItAll.Installer.Contracts/README.md).
