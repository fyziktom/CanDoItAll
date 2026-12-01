# Windows installer UI, packaging, and future platform boundaries

Research date: 2026-11-29. This document specifies an implementation choice; it does not claim that a CanDoItAll installer has already been built or tested on any platform.

## 1. Decision and scope

Implement the first desktop installer for **Windows only**, using a **.NET MAUI Blazor Hybrid shell**, a small reusable Razor wizard, a platform-neutral lifecycle core, and a separate maintenance/recovery executable. Keep the main CanDoItAll application in the system browser. The installer shell owns installation and maintenance UX; it does not become a second host for the complete product UI.

This choice reflects the user's preference for MAUI, existing C#/Blazor experience, and revised platform priorities. A native Linux GUI is not a requirement. Consequently, Avalonia's Linux desktop support is not a sufficient reason to introduce another UI stack now.

Use **Velopack for the Windows shell's distribution and binary updates**, with an unpackaged Windows application. The custom wizard appears after the small binary installer has prepared the shell. Application/dependency provisioning and recovery are operations of our own lifecycle manager. PostgreSQL and IPFS work must never be hidden in Velopack installer callbacks.

Platform scope:

| Area | Implement and validate now | Preserve for later |
| --- | --- | --- |
| Windows desktop | Native MAUI Blazor Hybrid wizard, recovery CLI, per-user installation, Windows release packaging | Additional Windows architectures only after dedicated payload and runtime validation |
| macOS | Platform-neutral contracts, platform capability reporting, no false success stubs | A separately implemented and validated Mac Catalyst shell, signed native helpers, macOS lifecycle adapter |
| Linux | Keep existing repository/server build behavior working; portable core and CLI code remain buildable | Advanced CLI/install-script workflow; no MAUI Linux desktop implementation in this task |
| Existing server/headless installation | Preserve established behavior and deployment contract | Share appropriate core contracts when useful; do not silently convert server deployments to desktop ownership |

The Windows acceptance baseline should name the actual tested Windows version and architecture. Use Windows x64 as the initial release target unless the implementation checkout already has an explicit different requirement. A successful .NET build is not evidence for other architectures or OS versions.

MAUI is a UI framework, not a database installer. Its Windows implementation uses WinUI; BlazorWebView renders Razor components through WebView2 while the component code executes in .NET. Shared Razor components can live in an ordinary RCL with host-specific functionality behind interfaces. [S1, S2]

## 2. Keep the production design small

Suggested boundaries below are responsibilities, not an instruction to create a large project hierarchy. Use repository naming conventions and combine trivial contract files with the core where appropriate.

| Responsibility | Suggested unit | Required dependencies and boundaries |
| --- | --- | --- |
| Planning, state transitions, manifest validation, journal interpretation | `CanDoItAll.Installer.Core` | Ordinary `net10.0` library; no MAUI, WinUI, WebView2, product startup, product DI container, or product database dependency |
| CLI and long-running operation worker | `CanDoItAll.Installer.Cli` | Ordinary self-contained .NET executable using core and platform adapters; usable without the graphical shell or WebView2 |
| Wizard components and presentation state | `CanDoItAll.Installer.Ui` | Small Razor class library; uses installer service abstractions and presentation DTOs; no direct process spawning, registry access, migrations, or secret persistence |
| Windows application window and platform UX | `CanDoItAll.Installer.Desktop` | MAUI Blazor Hybrid Windows head; loads the RCL and connects to the operation worker; owns native folder pickers and opening the main application URL |
| Optional UI test harness | Under the existing test structure | A small independent web host for the RCL with controlled installer adapters; not the product web host |

Do not reference the complete product Blazor project merely to reuse its theme. Reuse existing safe CSS, branding assets, and genuinely independent components. Avoid importing components that resolve product authentication, project/workspace storage, agent providers, database services, or a large product DI graph. A small setup UI is preferable to pulling those dependencies into the recovery environment.

The shell may reference the core's types for presentation, but it must not own a long-running destructive operation in the UI process. A closed or crashed window cannot be the sole owner of an in-progress migration.

### Operation worker and UI interaction

Use one operation worker per installation mutation, protected by the installation lock. The worker owns the durable journal and executes the plan. The UI requests an operation, shows structured progress, and can reconnect to the same operation after restarting. A recovery CLI invocation must inspect and reconcile the same journal.

Use a small versioned local protocol, not a general remote administration service. On Windows, a named pipe restricted to the current user is an appropriate default. Validate installation identity, operation identity, caller access, and supported protocol version. Do not put database passwords or key material on the command line. Do not add a permanently running privileged service merely to connect the wizard to a worker.

Distinguish UI closure from cancellation. Closing the wizard can detach from a worker. Cancellation is an explicit request honored only at safe operation boundaries. During a non-interruptible database operation, the UI explains that completion or controlled recovery must finish first.

The recovery CLI must include useful diagnostics and safe status inspection even when PostgreSQL, IPFS, the product web process, or the native UI cannot start. Its executable and matching manifest must be available through a stable documented path and from the distribution/recovery payload. Required recovery artifacts are not exclusively stored in a cache that an updater or OS cleanup can discard.

## 3. Wizard UX contract

Build one reusable wizard with modes selected from detected installation state: new installation, adopt an existing installation, modify components, update, repair, and restore. Show the applicable choices; do not present every possible configuration to a new user.

Recommended flow for a new installation:

1. Explain what will be installed locally and show the default data location.
2. Offer a recommended configuration with native, application-owned PostgreSQL and the explicitly supported IPFS choice. Put component-level Native/Docker/External choices in advanced settings. Disabled is allowed only where the component is actually optional.
3. Run read-only discovery and validation. Show existing installations, ownership conflicts, required free space, unavailable prerequisites, and the effect of the selected data path.
4. Show a concrete review: component modes and versions, data and backup locations, download size when known, ownership, and whether administrator access is required for any selected action.
5. Run the accepted plan and show meaningful progress and recoverable errors.
6. Confirm completion, show the local application URL, and offer to open the product in the system browser.

For maintenance, first display the detected installation and its data, current operation status, and available safe actions. Repair must preserve user data by default. Restore must identify the selected checkpoint and its consequences for changes made after that checkpoint. Do not label a binary downgrade as a database rollback.

The wizard must work before the product database exists and while the product is stopped. The RCL is loaded from bundled assets into BlazorWebView; it is not a browser frame pointing at the main CanDoItAll website. Do not start Kestrel solely to render the Hybrid wizard.

Keep UI components independent of ASP.NET Core server render modes. If a test web host uses an interactive server render mode, select it in that host instead of placing `@rendermode InteractiveServer` throughout shared wizard components. Keep platform features behind abstractions such as folder selection, opening a URL, and presenting a native prerequisite failure. Keep installation assets local rather than requiring an external CDN for the wizard to render.

Open documentation and other external links in the system browser. The privileged installation surface should not navigate to arbitrary remote pages inside its BlazorWebView. The main product URL must be derived from the verified local installation configuration, not arbitrary text supplied by a downloaded manifest.

## 4. Windows publishing and MAUI startup

### Use an unpackaged application for this distribution channel

Microsoft documents both MSIX-packaged and unpackaged MAUI Windows deployment. Select unpackaged output for Velopack. Do not run MSIX/App Installer and Velopack as competing owners of one shell installation. A future Store/MSIX channel would be a separate packaging and update contract. [S3]

The Windows publish profile must explicitly establish:

| Property or input | Intended value/behavior |
| --- | --- |
| Target framework | The repository-compatible Windows .NET 10 TFM; normally `net10.0-windows10.0.19041.0` |
| Runtime identifier | `win-x64` for the initial x64 release; use a portable RID, not `win10-x64` |
| `WindowsPackageType` | `None` |
| `.NET SelfContained` | `true` |
| `WindowsAppSDKSelfContained` | `true` |
| `PublishSingleFile` | `false` for the MAUI/WinUI shell |
| Publication unit | The shell `.csproj`, not the entire product solution |
| Output | The entire published directory, including native libraries, Razor static assets, and required runtime files |

Windows App SDK self-containment and .NET self-containment are separate settings. Both must be satisfied. Microsoft's Windows App SDK documentation also explicitly notes that WinUI native dependencies must remain separate files; do not turn the shell into a single-file deployment experiment. SCD does not mean there can be no additional prerequisites such as WebView2. [S3, S4]

An illustrative publish invocation, to adapt to the actual project and repository SDK, is:

```powershell
dotnet publish .\src\Installer\CanDoItAll.Installer.Desktop\CanDoItAll.Installer.Desktop.csproj -c Release -f net10.0-windows10.0.19041.0 -r win-x64 --self-contained true -p:WindowsPackageType=None -p:WindowsAppSDKSelfContained=true -p:PublishSingleFile=false
```

Use the documented `RuntimeIdentifierOverride` workaround only where the selected MAUI/Windows App SDK toolchain requires it; verify the resulting output. Do not combine contradictory RID settings. Avoid unrelated trimming/AOT changes while introducing the installer. NativeAOT and single-file publication are not prerequisites for an installer and are outside this implementation's performance needs.

### Velopack must run before WinUI initializes

The upstream Velopack repository contains an official `CSharpMaui` sample. Its Windows integration disables generated XAML `Main` using `DISABLE_XAML_GENERATED_MAIN`, supplies its own STA entry point, and handles Velopack startup before COM/WinUI/MAUI initialization. The ordinary UI path then establishes WinUI's expected synchronization context. Inspect and adapt that pattern for the pinned dependencies. Do not insert updater startup only into `MauiProgram.CreateMauiApp()` or the wizard's constructor. [S5]

Keep exactly one effective Windows entry point. Preserve the initialization that WinUI expects; a bare custom `Main` that only constructs the MAUI application is not a replacement for the complete Windows bootstrap.

The upstream sample is **not** a complete production template for CanDoItAll. Its `build.bat` publishes the .NET application framework-dependent and installs a shared runtime as a prerequisite. Our chosen profile is self-contained, so adapt that part rather than copying it. The sample uses ordinary MAUI controls, not our complete Blazor Hybrid wizard. Its existence establishes an integration pattern, not a guarantee that our workload, dependency graph, or packaged Razor assets have been validated. [S5, S6]

Velopack fast callbacks are Windows-only and time-limited. Keep them free of UI, database access, IPFS migration, backup work, and product startup. Disable automatic application of a downloaded shell update at startup with `SetAutoApplyOnStartup(false)` so the lifecycle policy cannot be bypassed. Apply a shell update only when no maintenance operation owns its binaries and the worker/recovery protocol remains compatible. [S7]

Do not depend on Velopack forcibly terminating processes to achieve a safe stop. Before applying a shell package, close shell-owned WebView2 processes and other processes that lock its publication directory. PostgreSQL/IPFS/product data and journals must be outside the shell's replaceable directory and uninstall-owned root. Product and dependency upgrades continue through the lifecycle plan, regardless of how the shell itself is distributed.

## 5. WebView2 bootstrap and recovery

A Blazor Hybrid Windows application needs the WebView2 Runtime. An installed Edge browser is not the runtime deployment contract. Microsoft recommends detecting and installing the runtime before creating a WebView. Prefer the **Evergreen WebView2 Runtime** for this product: its security servicing is independent of our release cadence. [S1, S8]

Velopack supports `--framework webview2` on Windows. For a fully self-contained shell, request WebView2 but do not also request a shared .NET runtime merely because the upstream MAUI sample does. If another native prerequisite is needed by the actual published payload, detect and declare it specifically rather than installing a broad collection of developer runtimes. [S9]

The custom wizard cannot be the only UI for installing the runtime needed to render that same wizard. The binary bootstrapper must handle missing WebView2 first. After a failed prerequisite install, report the failure through the bootstrapper/native error path and preserve access to the recovery CLI. Do not fall through to a blank Hybrid window or report that the product installation failed after silently assuming its UI prerequisite was present.

Explicitly select a writable per-user WebView2 user-data/cache folder outside immutable package and product data directories, before creating the WebView. Give this cache a clear owner and cleanup policy. Keep it separate from persistent installation state, credentials, PostgreSQL, and backup checkpoints. Test launch and update with that location. Microsoft's MAUI guidance documents the problem of WebView2 attempting to write under an unwritable install location. [S1]

Default distribution may download Evergreen when absent. Do not describe that as offline-capable. If an offline bundle is introduced, it must include a separately verified Microsoft redistributable and document how runtime servicing works. Fixed Version WebView2 is a distinct supported option, but it creates an ongoing responsibility to ship security updates and increases payload size. It is not the default merely to avoid prerequisite detection. [S8, S10]

## 6. Keep Linux/product CI independent of MAUI workloads

The standard MAUI template often adds Android, iOS, Mac Catalyst, and Windows targets. Do not accept that default for a Windows-only implementation. Keep the shell target list restricted to the implemented Windows target; do not restore Apple or Android workloads during the Windows build. The upstream Velopack sample's OS-conditioned TFM pattern is useful, but a project with no TFM on Linux is not automatically safe to include in a repository-wide restore. [S5, S11]

Prefer a dedicated installer/desktop solution or build entry point that includes the Windows shell. Keep ordinary product/server solution restoration and compilation free of the MAUI head. The portable core, CLI, and RCL can participate in existing cross-platform builds where that is useful. No portable project may gain a reverse project reference to the MAUI shell.

If repository conventions require the desktop project to appear in a master solution, provide and use an explicit product/server solution filter or a true MSBuild exclusion that prevents evaluation/restoration of the MAUI project on unsupported hosts. Merely disabling its Build checkbox can still leave restore evaluating the project. Preserve the previous product CI entry points or deliberately update all affected scripts; do not make the user discover that their normal Linux `dotnet restore` now requires MAUI.

Windows build automation must:

- Select the repository's supported .NET SDK and a compatible, reproducible MAUI workload set. Record the resolved SDK, workload, Windows App SDK, and Velopack versions in build evidence.
- Install `maui-windows` on the Windows build machine when missing. Do not make customers install MAUI or a .NET SDK.
- Scope restore/build/publish to the installer Windows target and the required projects.
- Use the same pinned Velopack CLI and library version.
- Publish and package the real Hybrid payload, including RCL/static assets, before treating a Debug run as representative.

Workload version selection depends on the selected SDK feature band; Microsoft supports pinning workload sets. Reuse the existing repository SDK unless a documented incompatibility requires a narrow installer-specific choice. Do not upgrade the entire product to another .NET major version simply to introduce a wizard. [S12]

**Servicing note:** .NET MAUI has its own support lifecycle, distinct from the .NET runtime's LTS period. As checked on 2026-11-29, Microsoft lists MAUI 10 support through **2027-05-11** and MAUI 11 as the current successor. A .NET 10 implementation is a reasonable integration baseline for this repository, but schedule/record shell-toolchain servicing before the MAUI 10 deadline. Do not describe the MAUI 10 shell as supported for the full .NET 10 LTS lifetime. This is a maintenance requirement, not an instruction to widen the current task into a product framework upgrade. [S13]

## 7. Focused validation and honest evidence

Use targeted tests for actual risks. Do not repeatedly run the entire product suite and do not stop after each internal work item to request a new bundle or approval.

### Portable checks

Exercise core planning, ownership decisions, journal recovery, supported/unsupported platform reporting, and the UI's service contract without MAUI or a product database. Verify the normal product/Linux build entry point still restores/builds the intended projects without desktop workloads. A web-hosted RCL harness can validate form state, conditional steps, review summaries, progress rendering, retry/reconnect behavior, and translated text.

### Real Windows shell checks

Test the actual MAUI shell with the actual WebView2 Runtime. Playwright can attach to WebView2 through CDP; use a test-only remote-debugging option and an isolated writable user-data directory. Do not expose a debugging port in the normal production configuration. [S14]

A headless browser running the RCL does **not** verify WinUI startup, installed static assets, WebView2 initialization, file pickers, default-browser launching, elevation prompts, package replacement, shortcuts, or the Windows uninstall entry. Record these as separate verification categories. CDP tests cover the embedded web content; use a short native/manual smoke for OS dialogs and shell integration rather than pretending a DOM test covers them.

Minimum representative Windows scenarios:

- Install and launch a Release payload on a machine without developer tooling or shared .NET runtime.
- Detect already-present WebView2, and exercise the missing-runtime prerequisite path on a disposable clean environment where removal will not affect unrelated software.
- Render the wizard before any product database exists; render repair/recovery when the product database is unavailable.
- Close/reopen the shell during an operation and reconnect without launching a second operation.
- Run a shell binary update with no active maintenance operation; verify shortcuts, startup hooks, persisted installation metadata, and recovery availability.
- Start the graphical or CLI recovery path after a deliberately interrupted operation using a disposable test installation.
- Verify that the main product still opens in the external browser and that the installer never requires product startup to diagnose its failure.

Use a small fixture for DB/file/IPFS lifecycle checks and the dedicated data-safety scenarios from the main implementation specification. Do not perform destructive recovery tests against the user's development installation.

When a runner is unavailable, finish the portable work and scripts, report the exact Windows checks that remain unexecuted, and provide precise commands/artifacts for them. A Linux environment cannot substantiate a claim that the MAUI Windows shell or the eventual Mac Catalyst shell was tested. A signed release requires actual signing configuration; an unsigned test package must be labeled as such.

## 8. macOS later: a real port, not a TFM toggle

Mac Catalyst is the intended future MAUI head, but no macOS support is delivered by this Windows task. Keep the platform capability table explicit. Unsupported provisioning/startup/restore operations must return a clear unsupported result rather than silently using Windows behavior.

Future work must establish the following on an actual Mac:

- A compatible .NET MAUI/Xcode toolchain, Developer ID distribution, appropriate entitlements, hardened runtime, and notarization.
- Native process creation and ownership, a correctly signed supervisor/worker, graceful termination, safe PID reuse handling, per-user startup integration if requested, and recovery after shell exit.
- Writable data/configuration locations, key storage and export/recovery semantics, case sensitivity, executable permissions, and native PostgreSQL/IPFS payloads for the chosen architectures.
- WKWebView rendering and real shell behavior; Windows WebView2 tests do not cover Mac Catalyst.

The official Velopack MAUI sample has a Mac Catalyst entry point and documents passing the existing MAUI `.app` bundle to `vpk`. It also explicitly documents removing App Sandbox for its update model. Velopack does not support updating an App Sandbox installation; a self-updating direct-download Mac distribution is a different contract from the Mac App Store. Do not disable signing or bypass Gatekeeper as a solution. [S5, S15, S16]

`System.Diagnostics.Process.Start` is documented as supported on Mac Catalyst, so it would be incorrect to reject MAUI on the basis that all child processes are categorically impossible. That API-level support does not prove that our signed/sandboxed distribution can launch the required helpers, access the chosen directories, or run background services. Validate those platform rules and helper entitlements as part of the macOS port. Do not treat Windows service APIs, UAC behavior, Job Objects, registry startup entries, or named-pipe ACL behavior as portable. [S17]

The future MAUI shell would use the `maccatalyst-*` RIDs. A separate ordinary .NET maintenance helper typically uses an `osx-*` RID. Keep these artifacts and their signing/runtime requirements distinct rather than renaming one platform binary.

## 9. Browser-host alternative and fallback policy

A self-contained, database-independent Blazor setup host in the system browser remains technically valid. It avoids MAUI/WinUI/WebView2 deployment and can reuse the same wizard RCL and operation protocol. It introduces a local HTTP administration surface, browser lifecycle behavior, and another server host to secure and maintain.

For the revised Windows-first scope, **MAUI Blazor Hybrid is the selected normal UI**. Do not build two complete production front ends solely for optionality. Keep the RCL and core clean enough that a browser host is a bounded fallback if a concrete blocker appears. A minimal web test harness is not automatically a supported production recovery UI.

If a genuine MAUI packaging or runtime blocker cannot be resolved within the chosen supported toolchain, document the reproduction and the affected capability, then use the independent browser-host alternative while preserving the core/worker architecture. Do not silently present that fallback as a tested MAUI installer. If the browser alternative is shipped, bind only to loopback, authenticate each installation session, validate host/origin and anti-forgery protections, avoid credential-bearing URLs, and do not expose generic process execution.

The always-available fallback required in this task is the independent recovery CLI. It is useful both for an unavailable graphical runtime and for later advanced Linux support.

## 10. Primary sources and reproducibility notes

Sources were checked on 2026-11-29. Documentation examples can lag the selected product version; the implementation must verify the resolved toolchain rather than copying an old target framework or RID. The current upstream Velopack `develop` commit observed for its sample was `e53a674c704a532ec8ca7f7cf3bfbd71cc60ab38`; this is evidence for the examined sample, not a recommendation to consume unreleased Velopack source.

- **S1 — Microsoft, MAUI BlazorWebView:** [source](https://learn.microsoft.com/en-us/dotnet/maui/user-interface/controls/blazorwebview) . Explains local Razor execution, WebView2, WKWebView, and writable WebView2 data paths.
- **S2 — Microsoft, reuse Razor components:** [source](https://learn.microsoft.com/en-us/aspnet/core/blazor/hybrid/reuse-razor-components?view=aspnetcore-10.0) . Shared RCLs and host-specific abstractions.
- **S3 — Microsoft, unpackaged MAUI Windows publishing:** [source](https://learn.microsoft.com/en-us/dotnet/maui/windows/deployment/publish-unpackaged-cli?view=net-maui-10.0) . Windows TFM/RID, unpackaged publishing, project-scoped publication.
- **S4 — Microsoft, Windows App SDK self-contained deployment:** [source](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/self-contained-deploy/deploy-self-contained-apps) . Separate .NET and Windows App SDK self-containment; native WinUI files.
- **S5 — Velopack's own MAUI sample:** [source](https://github.com/velopack/velopack/tree/e53a674c704a532ec8ca7f7cf3bfbd71cc60ab38/samples/CSharpMaui) . In particular README.md, CSharpMaui.csproj, Platforms/Windows/Program.cs, Platforms/MacCatalyst/Program.cs, and build scripts.
- **S6 — Velopack C# integration:** [source](https://docs.velopack.io/getting-started/csharp) . Early application entry point and publication/packaging separation.
- **S7 — Velopack integration contract:** [source](https://docs.velopack.io/integrating/overview) . Startup hooks, time limits, automatic update application, and update API behavior.
- **S8 — Microsoft, WebView2 distribution:** [source](https://learn.microsoft.com/en-us/microsoft-edge/webview2/concepts/distribution) . Runtime detection and Evergreen/Fixed Version deployment.
- **S9 — Velopack prerequisite bootstrap:** [source](https://docs.velopack.io/packaging/bootstrapping) . Windows `webview2` prerequisite and self-contained .NET guidance.
- **S10 — Microsoft, Blazor Hybrid security/runtime servicing:** [source](https://learn.microsoft.com/en-us/aspnet/core/blazor/hybrid/security/security-considerations?view=aspnetcore-10.0) . WebView runtime servicing across platforms.
- **S11 — Microsoft, Windows-only MAUI build example:** [source](https://learn.microsoft.com/en-us/windows/apps/dev-tools/winapp-cli/guides/maui) . `maui-windows` workload and pruning the stock template's target list.
- **S12 — Microsoft, workload installation and version selection:** [source](https://learn.microsoft.com/en-us/dotnet/core/tools/dotnet-workload-install) . Workload sets, SDK feature-band selection, and pinning.
- **S13 — Microsoft, MAUI support policy:** [source](https://dotnet.microsoft.com/en-us/platform/support/policy/maui) . MAUI lifecycle is distinct from .NET LTS.
- **S14 — Microsoft/Playwright, actual WebView2 automation:** [source](https://learn.microsoft.com/en-us/microsoft-edge/webview2/how-to/playwright) and [source](https://playwright.dev/dotnet/docs/webview2) . CDP connection and isolated WebView2 test data directories.
- **S15 — Microsoft, Mac Catalyst distribution:** [source](https://learn.microsoft.com/en-us/dotnet/maui/mac-catalyst/deployment/?view=net-maui-10.0) and [source](https://learn.microsoft.com/en-us/dotnet/maui/mac-catalyst/deployment/publish-outside-app-store?view=net-maui-10.0) . Actual Mac build, signing, and notarization requirements.
- **S16 — Velopack macOS packaging:** [source](https://docs.velopack.io/packaging/operating-systems/macos) . `.app`/`.pkg` distribution and App Sandbox limitation.
- **S17 — Microsoft, Process.Start platform support:** [source](https://learn.microsoft.com/en-us/dotnet/api/system.diagnostics.process.start) . Mac Catalyst API support does not replace distribution-specific validation.

