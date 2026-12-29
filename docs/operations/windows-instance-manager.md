# Windows local instance manager

Each Windows x64 beta in [GitHub Releases](https://github.com/fyziktom/CanDoItAll/releases) contains a per-user setup executable and a portable ZIP. The beta executables are unsigned. For pre-beta data, complete the [database adoption procedure](postgresql-beta-baseline.md) before starting the new version. Compare the download's SHA-256 with the value provided through your trusted distribution channel. Extract the entire portable ZIP into a folder writable only by your Windows account when using the recovery console. Both distributions include the .NET runtime, web application, templates and static assets. The desktop wizard uses WebView2. The recovery console works independently of it.

## Install and open

If Instance Manager is already installed, setup shows its installed version beside the version in the download. Finish any pending maintenance before choosing **Update manager**. Updating the manager leaves the application instances and their data in place. Matching versions offer **Reinstall manager**. Setup refuses an older manager. **Cancel** closes the prompt without changing the installation.

If Windows blocks the folder rename, follow the [manager recovery checklist](0.6.3-beta.1.md#upgrade-an-existing-instance).
An older native PostgreSQL launch can keep the manager folder open after the window closes.
Use **Stop CanDoItAll** for affected instances, finish any file checks, close the manager
and retry setup. For a recognized incomplete installation, **Repair manager** reinstalls
the manager files. The setup log is at `%TEMP%\CanDoItAll-Setup.log`.

1. Run `CanDoItAll.InstanceManager-win-Setup.exe` as the Windows user who will own the instance. The manager checks `%LOCALAPPDATA%/CanDoItAll/Instances`, the original script default `%LOCALAPPDATA%/CanDoItAll/WebApp`, the last selected folder and current-user registrations for custom locations. Select **Manage** beside an existing instance to start, repair or uninstall it. Retired instances can be repaired. Select **Adopt** beside a script installation or **New instance** to start fresh. **Find instances** repeats the scan, and **Browse** accepts another location.
2. Choose a dedicated instance folder, a name and a free web port. The default data folder is `data` inside the instance. A separate empty local directory can also be used. Choose a desktop shortcut, a Start menu shortcut, both or neither. These branded shortcuts launch the selected instance in the browser. The instance and private directories are bound to the current Windows SID.
3. Choose dedicated native PostgreSQL, Docker on the local Linux engine, or an existing external PostgreSQL 18 database. Native setup acquires the pinned x64 package and checks its length, SHA-256 and version. Docker setup requires access to the selected engine. An existing managed installation keeps its backend on repair. For an external database, supply its non-superuser application connection. Remote connections require verified TLS. Initializing an empty database requires explicit permission. An initialized dataset also requires its original profile, workspace, secrets and matching file activation records. Use the original deployment or its registered recovery console when those records exist. Pairing populated SQL with an empty data folder is refused.
4. Set the workspace name, prompt output format, currency and culture. For starter teams, configure OpenAI or Ollama, load its model catalog and select an available chat model. To start with an empty workspace, leave both the provider and starter teams unselected. **Configure workspace and AI** can add them later. Imports preserve existing user edits and history.
5. For IPFS, choose a local node to install the bundled CanDoItAll.IPFS Engine and NodeControl. Choose separate loopback API and control ports. The manager starts both services with the instance and retains the node identity and pinned data during repair. You can also connect an existing IPFS API endpoint. The product registers the selected endpoint as read-only storage. Back up IPFS content separately for a move between PCs.
6. Under **HTTP API access**, select localhost (the default) or all IPv4 interfaces and a dedicated API port. The browser UI stays on its original loopback port. The API port serves the product API and its enabled documentation. Open API access on `0.0.0.0` allows any caller who can reach the port to call operations that require no credentials. Windows firewall policy remains under the machine owner's control. API accounts retain their normal authorization and transport requirements. Remote credentialed clients need a trusted HTTPS deployment.
7. Review and apply the plan. The progress bar shows confirmed stages. **Recorded steps** lists their times and **Getting started** explains providers, agents, Simple Chats and project structure. Closing the window leaves the worker running. Reopen the manager and choose the same instance to follow its journal. When ready, select **Open CanDoItAll** to launch the application in your browser or **Back to instances** to manage another instance. Saving a log is optional.
8. To share a problem from another PC, choose **Save installation log…** on the operation screen, a refused plan or an interrupted instance. Windows lets you choose the destination. The JSON includes the operation ID, installer and OS versions, recorded stage times and diagnostic codes. It omits command output, paths, request contents, connection strings, credentials and environment variables. Keep the operation ID when requesting support. If a worker was interrupted, review **Resume** in the manager or run the recovery command below.

Windows access controls protect installer state, secrets and maintenance operations. Local users can still connect to a loopback HTTP listener. API accounts, tokens and JWT settings apply to the HTTP API. The Blazor operator interface keeps its existing trust model. Manage accounts and credentials using Settings → API access. See [API access](../api-user-access.md).

For templates imported by an earlier installer without a provider, open **Configure workspace and AI**, connect OpenAI or Ollama, select a listed chat model and reselect the original starter team. The product binds its unconfigured templates and preserves existing model choices, instructions, team membership and history.

## Existing installations

**Adopt** takes the original script install root and a separate new management root. The old manifest, dedicated database, actual profile, dataset binding, storage paths and referenced credentials must be readable. Stop the original Web host with its launcher first. The manager coordinates with the original install mutex and preserves its executable under a name ending in the instance ID. Adoption keeps the original data paths. An unavailable database, an unknown profile, shared authoritative data outside the supported scope or a changed resource identity requires reconciliation.

The header shows the version in the installer. While the manager searches, the progress indicator moves without estimating the remaining time. Each row shows the installed release when known. **Manage** selects the instance and opens its details below the list. **New instance** switches the panel to a new folder.

When a newer release is available for a managed instance, choose **Update** beside its version. The manager checks the instance again and shows the installed and target versions, instance name and folder. Review these details before confirming **Update from this package**. **Back** leaves the instance unchanged. A matching release can reinstall or repair the same verified files. The installer rejects downgrades and a different payload claiming the same version.

**Repair** verifies application files, repairs the identified dependency and retains data. **Uninstall** in the instance wizard stops the registered hosts and removes its own instance shortcuts from the selected locations. It keeps the database, workspace, keys, recovery tools and checkpoints. Run **Repair** to reactivate the retained instance. Removing the desktop shell through Windows Settings is a separate operation.

## Move to another Windows PC

1. On the source PC, select the instance, choose **Uninstall** and keep its data. Select **Manage** on the retained instance and export a portable workspace ZIP to a new file outside the instance and data folders. Choose a passphrase of 12 to 256 characters. Keep the passphrase separately from the ZIP.
2. Copy the ZIP to the destination. Open the same installer release and choose a new instance folder. Select the portable ZIP as the data source, enter its passphrase and choose the new computer's local folders, web/API ports, shortcuts and dedicated PostgreSQL backend. The installer authenticates the archive, transfers the database and files, checks the recovered profile and API account policy, and opens the verified instance. Use the existing application accounts for the API.
3. Verify your workspace, history, secrets and integrations on the destination. Endpoints such as a local Ollama service still need to be reachable from the new machine. The source stays retired and can be repaired independently.

The transfer targets a single managed profile with a compatible PostgreSQL 18 product schema. Archive contents are encrypted and authenticated. The target receives its own physical database, Windows protection and local paths. External databases and independently managed storage require their owners' transfer procedures. The setup distribution ZIP contains software. The ZIP produced by the instance manager contains data.

To permanently remove a retained, installer-created instance, open the separate instance manager, choose permanent removal, type the exact display name and review the listed operation. This deletes the private instance folder, its owned data directory and previous restore generations, internal checkpoints and the dedicated native database or labelled Docker resources. A separate external PostgreSQL database and independently saved ZIPs or checkpoints stay with their owners. If deletion is interrupted, reopen the manager and choose **Resume**. Adopted script installations retain their original ownership.

## Backup, restore and update

Choose **Backup** and a new destination on a local volume. The worker stops the application, excludes other managed database clients, and captures the database, file inventory and encryption material across that boundary. It verifies the protected bytes before publishing the checkpoint. Keep the checkpoint and its matching recovery release on an independent disk. Capture of external IPFS content, FTP locations and independently owned databases requires the relevant owner's backup. Updates and restore refuse unsupported shared profile layouts.

A checkpoint uses Windows DPAPI and requires the original Windows user and machine, a matching registered database identity and the matching immutable release. The authenticated metadata records the source paths, profile and release. Shared vault files and dependency credentials are preserved and checked against their owners. The installer supports local operational recovery. Cross-machine recovery with rewrapped keys requires a separate export procedure.

**Update** applies the release in the new package. The current data is checkpointed before migrating it. The selection and write admission are separate durable steps. **Resume** uses the original operation ID and protected request. Before admission, **Recover previous release** can use the recorded pre-update checkpoint when available. After admission, the recovery path moves forward. Returning to an earlier cutoff requires **Restore**, explicit confirmation and a fresh checkpoint of the current data. A restore reactivates the dataset through the product's namespace and operation-fencing services. An external action that already took place has its own recovery procedure.

A data-directory failure and a lost Windows profile require administrator recovery. Do not initialize another database, replace the key ring or remove a Docker volume to clear a pending operation.

For external PostgreSQL, an application update validates the candidate against the current schema without running migrations. The database administrator owns schema upgrades, exclusion, backup and restore. For native PostgreSQL 16, the recovery console supports staging a verified 18.6 copy on a separate cluster. Stop source writers before copying. Selecting the staged database for a product deployment requires a separate coordinated cutover. The driver guide lists the supported source layout, command input and evidence required before admitting writes. See [PostgreSQL operations](../../src/Installer/CanDoItAll.Installer.Windows/README.md).

### Managed IPFS storage

Fresh setup can install a private copy of the pinned IPFS Engine and NodeControl binaries alongside the application. The manager starts and stops both processes with the selected instance. Open NodeControl at the loopback address shown by the manager. Repair replaces the release files and reopens the existing repository and its Windows-user-protected key under `<instance>/ipfs-data`.

Workspace checkpoints and portable ZIPs do not back up IPFS pins or node keys. Portable workspace export requires filesystem-only storage. Plan a separate IPFS backup before moving to another PC or permanently removing the instance. The opt-in installation test pins a file, reinstalls the same release, checks the peer identity and reads the pinned bytes. [Managed IPFS verification](../../tools/installer/Test-WindowsManagedIpfs.ps1)

## Recovery console

The distribution contains `recovery/CanDoItAll.Installer.Cli.exe`. A second copy is retained at `<instance>/releases/<slot>/recovery/CanDoItAll.Installer.Cli.exe`. Open PowerShell in that recovery directory.

```powershell
$instance = Join-Path $env:LOCALAPPDATA 'CanDoItAll/MyInstance'
.\CanDoItAll.Installer.Cli.exe status $instance
.\CanDoItAll.Installer.Cli.exe resume $instance
.\CanDoItAll.Installer.Cli.exe launch $instance
.\CanDoItAll.Installer.Cli.exe stop $instance
```

Use `plan` and `execute` with a version 1 JSON request on standard input for the other wizard operations. Use a new operation UUID for each intent and the same UUID when resuming it. Keep API keys and database credentials in a protected interactive client. The command line and shell history are unsuitable for secrets.

| Operation | JSON request fields |
| --- | --- |
| Export a retained instance | `action: "exportPortable"`, a new absolute `portablePath` ending in `.zip` and `archivePassword`. |
| Import into a new instance | `action: "install"`, the new instance and database settings, the existing `portablePath` and `archivePassword`. The archived workspace supplies onboarding and API account settings. |
| Permanently remove a retained instance | `action: "purge"`, the exact `confirmInstanceName`, and the `planToken` from planning the same request. Use the recovery executable from the separate distribution. |

```powershell
$request = @{
    version = 1
    operationId = [guid]::NewGuid()
    action = 'backup'
    instanceRoot = $instance
    checkpointPath = 'E:\CanDoItAll backups\before-update'
}
$plan = $request | ConvertTo-Json | .\CanDoItAll.Installer.Cli.exe plan | ConvertFrom-Json
$request.planToken = $plan.planToken
$request | ConvertTo-Json | .\CanDoItAll.Installer.Cli.exe execute
```

Exit codes are 0 for completed or ready, 2 for refused, 3 for an active worker, and 4 when recovery is required. Status inspection works with the database stopped. Protected operation intent is removed after completion.

## Architecture and build

The primary solution keeps its portable product and installer contracts. Build the MAUI Windows host through [the installer solution](../../src/Installer/CanDoItAll.Installer.slnx). The Razor library owns form rendering, the desktop host owns the native window and prerequisite checks, the CLI owns process supervision, admission, verified release selection and the durable operation journal. The Windows adapter owns PostgreSQL, DPAPI and OS resource checks. The versioned standard-input bridge calls the web product's existing workspace, provider, credential, storage and dataset owners without starting its normal hosted workers. Portable contracts and rendering can be reused by another host. A macOS adapter would need platform key protection, process ownership and distribution. Linux can supply a future CLI backend.

The internal distribution embeds its release catalog in the recovery assembly and verifies regular files and immutable payload hashes before selection. Public distribution additionally requires the release publisher's code-signing certificate and a trusted release channel. Packaging and verification commands are in [the Windows packaging guide](../../tools/installer/README.md).
