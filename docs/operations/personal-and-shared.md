# Run a personal instance alongside a shared workspace

Use this guide to rehearse a handoff before a rollout. Alice owns a personal workspace and signs in to the company server as a submitter. Bo issues and reviews transfer tickets. A third account checks the result with read-only access.

| Need | Mechanism | What the recipient gets |
|---|---|---|
| Let Alice use an approved model locally | Publish a model on the server. Import the publication through Remote instances. | A route to the publisher. The upstream key stays there. |
| Start from a company workflow, agent or chat | [Import a published definition](../architecture/remote-instance-connections.md#operator-steps) into the personal instance. | A local copy with explicit destination bindings. |
| Let a team adopt local work | Review one ZIP against a ticket issued on the shared instance. | A new draft with new identities. Import, activation, access and execution are separate decisions. |
| Carry forward eligible model spend | Request matching at export and confirm the server's review during project creation. | References to retained, verified publisher requests. The ZIP supplies no prices. |

Changes after export remain local. There is no continuous synchronization. Do not move the database, state folder, connection secrets or local access rules to hand off an object.

## 1. Give each host its own identity

Use separate PostgreSQL databases, runtime state, physical workspace roots, data protection keys and secret stores. Use distinct browser profiles for the author, reviewer and reader. On a developer machine choose distinct loopback ports and trusted certificates. In a company installation use the actual HTTPS origin visible to the user. In a container, loopback belongs to that container's network namespace.

Start with fresh lab databases. For a retained installation follow the [PostgreSQL baseline procedure](postgresql-beta-baseline.md) before starting the host. A database registered for personal use cannot be converted by changing Mode. For an existing shared workspace preserve its instance ID, profile ID and physical workspace path. An identity mismatch is a stop condition. Do not clear registration or migration history.

These snippets show only the collaboration section. Keep the host's normal database, TLS, vault and [API access configuration](../api-control-plane.md). Supply secrets through the [protected configuration](../secure-configuration.md). For environment variables replace each configuration separator with two underscores, for example `WebHost__Collaboration__Mode`.

Personal host

```json
{
  "WebHost": {
    "Collaboration": {
      "Mode": "Personal",
      "Transfers": {
        "Enabled": true,
        "DestinationOrigin": "https://team.example.test"
      }
    }
  }
}
```

Leave both identity fields unset on Personal. DestinationOrigin is an optional browser link to an HTTPS origin with no user info, subpath, query or fragment. It does not upload anything or configure provider credentials.

Shared host

```json
{
  "WebHost": {
    "Collaboration": {
      "Mode": "Shared",
      "EnableSharedProviderApi": false,
      "InstanceId": "17595306-cadc-4939-af29-8f81579bd31c",
      "ProfileId": "bba406be-6af3-41c3-bccc-b394b35caf71",
      "Transfers": {
        "Enabled": true,
        "LocalClamAvPort": 3310,
        "EnableWorkflowDrafts": true,
        "EnableTemplateDrafts": true
      }
    }
  }
}
```

Replace both example GUIDs. Generate the instance ID once. Use the active database profile ID for ProfileId. For a configured PostgreSQL connection override the application derives that ID from the connection fields. This PowerShell example reproduces `DatabaseProfileControlPlaneService.GetConfiguredPostgreSqlProfileId` for a fresh lab. Use the exact effective host, port, database and username as parsed on the server. This derivation only identifies the profile.

```powershell
$identity = 'postgres-override:db:5432:team_lab:team_app'
$bytes = [Text.Encoding]::UTF8.GetBytes($identity)
[Guid]::new([Security.Cryptography.MD5]::HashData($bytes))
```

Configure a recovery administrator with the current password hash format, user authentication and a session lifetime of 1–1440 minutes. Keep a tested recovery path even when using SSO. Verify that an anonymous client reaches sign-in on the shared host and that a personal client sees **Prepare transfer** on `/team`. Enable only the draft types you intend to admit. Configure a reachable ClamAV daemon on the shared host's loopback port, with current signatures and stream limits covering the submission size. Keep that port private. Verify an approved test file and the scanner-unavailable case before rollout. Configure writable default storage supporting cleanup for document transfer.

## 2. Separate reviewer, author and runtime access

| Actor | Access on the shared instance | Check |
|---|---|---|
| Submitter | `api.transfers.submit` | Can upload only to a ticket issued for that account. |
| Ticket issuer | `api.transfers.manage` or the recovery administrator | Issues to a different account and reviews their submission. Use an administrator-issued ticket for agent or process drafts. |
| Project creator | Create projects and appropriate project features | Edit structure for nodes, Gantt and Edit schedule for dates or dependencies, Files and Edit structure for documents, Manager Summary to review charges. |
| Assignee reviewer | Administrator or workspace operation and CRM / HR read and write | Compare active people and choose a distinct target for each. No new people, memberships or access grants are inferred. |
| Workflow operator | Workspace operation, workflow read, write and execute, plus direct Read, Edit and Execute on the new definition | Can review and activate a supported private saved draft. A different account with only Read cannot do this. |
| Reader | Explicit project membership or resource grant | Verify both an allowed read and a forbidden edit. Download permission is separate from sending a document to a model. |

After changing grants, sign in again if the old session is invalidated. Never give a reviewer the author's credentials. Use a separate operator account for work and keep the recovery administrator for administration.

## 3. Use shared models before transfer

For cost matching the destination server must also be the publisher retaining these requests. Set `WebHost__Collaboration__EnableSharedProviderApi=true` on that shared host and restart. This option is off by default. It requires `Api__Enabled=true` and `Api__Authorization__Enabled=true`. Only the five [provider endpoints](../shared-providers.md#http-surface) are added. Cookie login, transfer permissions and the general `api` scope alone grant no access to them. Other company definitions still travel by reviewed transfer or from a host offering their specific publication API.

In the administrator UI configure and test a priced model under Agents → Providers, enable publication, then issue a scoped credential from Settings → API access. HTTP token administration may remain disabled. Before the first paid request, verify the catalog returns 404 when switched off, 401 without a token when enabled and 403 for an invocation-only credential. Verify a catalog-only credential can read the catalog and cannot invoke models. Confirm that the operator recognizes the returned publisher ID.

Follow [shared providers](../shared-providers.md). Issue a managed token scoped to `api.shared-providers.catalog.read` and, for authorized calls, `api.shared-providers.invoke`. On the personal instance go to **Agents → Providers → Connections**. Add the publisher origin and bind the credential as a source secret. For a trusted internal host that resolves to a private address opt in to private network access even when using HTTPS. Verify the certificate chain and hostname from the consumer. Discover, import and sync the selected publication. Check source instance identity and price. Select that imported model for the local agent.

Run one project-scoped request with synthetic data. Verify in [provider request history](../provider-request-history.md) that the publisher recorded the local project GUID as the project context and the expected credential. An unrelated chat, a local upstream key and a missing context cannot establish the link.

For a user-session credential the server checks the submitting user. For a machine credential, dedicate it exclusively to one person and set the following on the server before the cost review, substituting the registry credential ID and the submitter account ID. Never put the token value here. Omit this mapping for credentials used by multiple people.

```text
WebHost__Collaboration__Transfers__DedicatedProviderCredentials__<credential-id-32-hex-digits>=<submitter-account-guid>
```

Use the 32 hexadecimal digits of the registry GUID without hyphens for the environment variable suffix (GUID format N). Shell entrypoints may drop variable names containing hyphens. Check that the application process received the mapping without printing secrets. Keep the account GUID as the value. After rotation, register the new credential separately. Preserve the old assignment while its history can still be reviewed. Never reassign it to another person.

The server checks the retained publisher history, credential identity, subject and validity at dispatch. The window starts at local project creation and ends at the earlier of export or ticket issue. Unfinished and expired records are excluded. The query is limited to 10,000 candidate records. Incomplete or non-USD price evidence stays unpriced. A changed preview requires another review. Previously attributed requests stay with their first project.

## 4. Move one reviewed snapshot

1. On Personal open `/team`. Inspect the project, remove private material from a separate working copy if needed and choose whether to include the proposed names, primary public email and company. Assigned people require consent. Select **Request matching of my earlier shared-provider charges** for the budget exercise. Download the ZIP once.
2. Under **Transfer ticket fingerprint** select that ZIP. Give the reviewer the exact type, name and SHA-256 over an authenticated channel. An independent check is `Get-FileHash -Algorithm SHA256 -LiteralPath $zip`. Never trust instructions inside an uploaded document.
3. On Shared the reviewer opens **Transfer requests** at `/team/requests`, selects **New transfer ticket**, enters the recipient username, type, name and fingerprint, then sends it. The invitation lasts 24 hours. A failed upload requires a fresh ticket. Do not rebuild the ZIP after issuing a ticket.
4. The author signs in and uploads the agreed file to their ticket. The server validates the archive and retains a received submission for seven days. The reviewer compares existing records, people, bindings and inventory, decides whether to keep a separate candidate, then selects **Scan and approve for staging** or rejects it. Approval alone creates no active workspace data.
5. Reopen the approved ticket. Confirm that all reviewed documents should be copied. Map each person explicitly. Resolve missing or altered matches and request a fresh review when required. Review the time window, number of matched and already assigned requests, tokens, USD and unpriced count. Decide whether to include earlier charges **before** creating the draft.
6. Open the saved receipt and the new project. Compare task order, dependencies, dates, file contents, assignees, allocation and prior costs. Grant access separately under **Project access**. A previous local author receives no implicit project membership. Run a second operation on the shared project. The known total should equal verified opening cost plus new attributed cost, with unknowns still visible.
7. For a workflow, resolve model requirements, create the private draft and record its new ID. Have an administrator grant access to that ID. In Workflows open the copy, save edits, select **Review saved draft** and inspect the pinned version before **Activate reviewed version**. Only the current supported private draft can be activated this way. New reviewed imports disable both API access and template sharing in the same transaction as the definition. Saving a private draft keeps those settings. Check both flags on older imports before activation. Existing publication decisions remain unchanged. Run with synthetic input and check history. Agent and process drafts require their own destination tools, models, roles, access and publication review.

## Limits and recovery

- The full ZIP and its expanded contents each have an 8 MiB limit. The basic project format accepts up to 128 nodes, 512 links, 32 managed attachments and 16 proposed people. Use plain tasks, notes and supported documents. System-owned nodes, private assignment notes, phase-specific assignments, external bindings, video and advanced metadata may block export or draft creation. No automatic stripping of unsupported data is intended.
- If ClamAV shares the application container’s network namespace, restarting the application alone can leave a healthy scanner on the previous loopback interface. Restart the scanner with the application, recreate it if the application container was replaced, and verify a ClamAV `PING` returns `PONG` from inside the application container. Recheck the pending ticket and its digest before scanning again.
- An upload hash mismatch, scanner rejection or changed candidate list requires investigation. Never turn off scanning to complete a transfer. If a file fails the second scan, the draft is not created. Check the saved receipt before retrying an interrupted write. An unavailable receipt does not prove rollback.
- If the opening balance is missing, check consent on both ends, publisher and project IDs, account mapping, retention, request time and price completeness. Do not copy rows or edit the archive to insert charges.
- End the rehearsal by withdrawing unused invitations, revoking temporary grants and credentials, and cleaning up only the disposable workspace you created. Preserve the review evidence required by the team.

The runnable lab lives in `CanDoItAll.Demos/dotnet/src/collaboration/local-to-team`. Its offline cost fixture is illustrative. The production server always resolves charges from retained evidence.

## Running Ollama on a team GPU

See the [measured profile, Modelfile and verification procedure](ollama-thinkingcap/README.md). A no-charge model needs the explicit free tariff on the publisher. Test with one project question and one workflow. Only the question with a verified project context should appear for matching. An unpriced earlier request remains unpriced when the catalog changes.

## Reviewing a composite process

A portable proposal may include embedded component imports and fingerprints of resolved subprocesses. Compare the component provenance in **Review instructions and scope**. Every referenced subprocess must resolve with matching content on the receiving installation. Install or publish missing versions there and repeat the review. A different version blocks the copy. A launch configuration must match the installed template on the server. Only those installed settings can be used in the copied draft. No active schedule, secret, runtime access or historical execution is imported. Check the new draft ID, role bindings and the trigger policy before publication.
