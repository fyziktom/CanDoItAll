# Windows instance manager distribution

The Windows x64 setup installs and opens the instance manager for the current user. Choose a discovered installation or a new folder, review the plan and apply it. The wizard offers independent desktop and Start menu shortcuts for the browser application. To manage the instance again, launch the installed manager executable from the setup installation's `current` folder or open the manager from the portable distribution. For adoption, repair, diagnostic export and recovery, see the [operator guide](../../docs/operations/windows-instance-manager.md).

The portable archive contains the complete distribution. Extract it before running the manager or the independent `recovery\CanDoItAll.Installer.Cli.exe`. Run `status "<instance folder>"` to inspect an instance with its web host and PostgreSQL offline. An installed product release also retains recovery binaries outside the replaceable manager installation.

The full Windows CI exports a synthetic retained workspace on the packaging runner. A second Windows runner downloads the distribution and the encrypted test ZIP, imports it into its own PostgreSQL cluster, signs in to the recovered API accounts, verifies database and file contents, then permanently removes its test instance. The test ZIP and its workspace contain synthetic data. See [the transfer verification](Test-WindowsPortableTransfer.ps1).

## Build a candidate

On branch builds the installer checks use a CI version. The wizard test launches the actual desktop executable twice with a redirected diagnostic pipe. The first launch uses the normal WebView2 lookup. The second uses `--verify-missing-runtime-view` to query WebView2 for a missing fixed runtime under a unique path. This tests the native recovery screen even on hosts that ignore the browser folder environment override. The probe cannot select an arbitrary external executable. Normal launches keep the default WebView2 lookup.

Use a Windows x64 development machine with the repository SDK, Windows MAUI workload and the Components, FileTools and IPFS revisions pinned by CI. These are build dependencies. The customer receives self-contained binaries. Desktop rendering needs Microsoft's WebView2 Evergreen runtime. The per-user setup checks this prerequisite.

```powershell
dotnet workload install maui-windows
dotnet build ./src/Installer/CanDoItAll.Installer.slnx --configuration Release /m:1
./tools/installer/Publish-WindowsCandidate.ps1 -Release 0.6.3-beta.1
```

The build script creates private, temporary Git checkouts of the application commit and the three dependency commits identified by its CI workflow. The sibling Git repositories must contain those objects. Set `CanDoItAllComponentsRepositoryRoot`, `CanDoItAllFileToolsRepositoryRoot` and `CanDoItAllIpfsRepositoryRoot` to Git repository roots when they are outside the standard sibling locations. Commit intended build inputs before packaging. Only committed sources enter the self-contained MAUI, Web and recovery publications. The build uses the pinned local Velopack tool manifest. It inventories the distributable Web payload and embeds the catalog in the matching recovery binary. Velopack removes debugging symbols and the runtime crash-dump helper during packaging, so they are excluded before computing the catalog.

Artifacts are written under `artifacts/installer/windows-x64/<release>/distribution`. The beta distribution includes a setup EXE, portable ZIP and SHA-256 checksums. The SemVer is used by the application, recovery worker, shell and release manifest. The manifest records the full source commit separately. The verifier also compares the templates in the actual archive with the committed Git inventory.

```powershell
$release = '0.6.3-beta.1'
./tools/installer/Test-WindowsCandidate.ps1 -CandidateRoot "artifacts/installer/windows-x64/$release" -ExpectedRelease $release
```

Add `-InstallSetup` on a clean Windows user account to install the actual package, retry a locked replacement, repair an incomplete manager, verify the independent CLI, render both startup views and uninstall the shell. The installed executable's `--verify-startup-view` switch emits fixed read-only diagnostics on an inherited output pipe. The normal view queries its own WebView2 controller for the rendered wizard heading and controls. The missing-runtime view checks the loaded WinUI text and recovery location. On a local interactive desktop, add `-RequireNativeAutomation` to independently read both native labels through Windows UI Automation. `Test-WindowsInstallerProjects.ps1` runs filtered installer tests and the isolated native PostgreSQL checkpoint test. Create a fresh signed version tag on the verified commit in `main`, then push the tag. Check SemVer ordering before publishing companion packages. For example, `v0.6.3-beta.1` sorts above the stable Components package `0.6.0`. CI checks its precedence against earlier tags on `main` and the highest published CanDoItAll NuGet package, including prereleases (the independently versioned `CanDoItAll.IPFS` family is excluded), builds and tests the Windows distribution on two runners, and publishes the release with the same tag after all required checks succeed. The tag reuses the full platform suite from a successful `main` push at the exact source SHA, or runs the suite itself. SemVer prereleases are marked as prereleases on GitHub. The synthetic transfer archive stays in CI. See [GitHub Releases](https://github.com/fyziktom/CanDoItAll/releases).

## Project and servicing boundaries

- `CanDoItAll.Installer.Setup` is a packaging-only WPF launcher targeting .NET Framework 4.7.2. It embeds the original Velopack setup and runs before the self-contained desktop host is available. It compares the installed manager's `current/sq.version` with the package version, confirms replacement and rejects downgrades. The installer extracts Velopack to a temporary executable and removes it after setup. `Test-WindowsCandidate.ps1 -InstallSetup` checks the downgrade guard and the verified discovery version. Add `-RequireNativeAutomation` on an interactive desktop to check the version labels and cancellation.
- `CanDoItAll.Installer.Ui` owns the Razor workflow and in-memory draft. It depends on typed installation requests, the canonical model catalog and a client interface for OS operations. Team choices come from the selected distribution's agent catalog.
- `CanDoItAll.Installer.Desktop` hosts trusted bundled Razor assets in WebView2. It launches the CLI with inherited standard streams, keeps credentials off the command line, remembers only the last instance folder and opens the verified loopback URL in the system browser. Closing the window releases its view of the operation. The separate worker owns progress and the operation journal.
- `CanDoItAll.Installer.slnx` inside `src/Installer` is the Windows desktop entry point. The main solution continues to restore independently of MAUI.
- Velopack owns the per-user shell. The default automatic update application is disabled. The lifecycle manager owns product releases, migration, checkpoints and the point at which the application resumes writes. Complete or recover pending maintenance before replacing the manager shell.

The build produces an **unsigned beta**. Its Velopack version follows the release tag. A signed stable distribution requires the distributor's Authenticode credentials and verification of the signed bootstrapper, binaries and release artifacts. No feed is published by these scripts. The Velopack tool and runtime versions match. Their retained MIT notice comes from the [upstream source revision](https://github.com/velopack/velopack/blob/92d6a1c91716729d449034df5c50307dcce39493/LICENSE). Microsoft package notices and the application's license and third-party notices accompany the binaries.
