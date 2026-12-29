# Windows setup launcher

The distributed setup EXE runs this WPF launcher before the [desktop manager](../CanDoItAll.Installer.Desktop/README.md) is available. It targets .NET Framework 4.7.2 and embeds NuGet.Versioning and the original Velopack setup. Velopack installs the manager for the current Windows account. Updating individual CanDoItAll instances requires a separate review in the manager.

The launcher checks the existing manager's identity and compares its version with the incoming release. An interactive replacement requires confirmation. A newer installed version or an unrecognized, nonempty destination blocks replacement. Silent setup also checks the destination and propagates the installer exit code.

When the package metadata is valid and one of the manager or updater executables is
missing or empty, setup offers repair with the same downgrade check. Unknown folders,
links, portable distributions and mixed `.dead` contents are refused. Velopack owns
replacement and rollback. The launcher retries only a confirmed pre-replacement
rename failure from the current attempt. If the Velopack pin changes, verify its log
format and run the locked replacement and repair cases in the Windows candidate test.

Use the [Windows packaging and validation scripts](../../../tools/installer/README.md) to build and exercise the complete EXE. A standalone project build can compile the launcher without the Velopack payload and cannot install the manager.
