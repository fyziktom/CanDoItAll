# Windows PostgreSQL lifecycle

The Windows recovery process uses this library to provision or adopt a PostgreSQL backend, resolve the product connection under the current Windows account, and take or restore a same-account checkpoint. The library has no GUI, web host or product service dependency. A different platform can implement the same process, credential and database lifecycle boundaries.

## Managed servers

Fresh setup takes an explicit native or Docker selection. Both use the existing Windows database setup script. The recovery executable checks its shipped copy against the embedded script before invocation. Native setup verifies the pinned PostgreSQL 18.6 archive and preserves its complete distribution and notices. Docker requires a local named-pipe Linux engine and pins the daemon, immutable image, container and volume. New installations use a per-instance resource name and a Windows SID ownership label.

The native PostgreSQL root must be on a local drive. PostgreSQL's Windows tools require an ASCII path or an available ASCII short-name alias on volumes with 8.3 names enabled. Application and workspace paths are tracked separately.

Adoption uses the existing manifest and the original current-user DPAPI credentials. A physical cluster identity and the live database OID accompany the endpoint and application role. An unavailable server, inaccessible Docker daemon or missing data stops the operation. Repair can refresh managed native PostgreSQL 18 binaries to the pinned version. Docker repair can restart the recorded container on its pinned image. A different Docker image or backend requires a separately supported data transfer.

## Checkpoints

An ordinary CanDoItAll checkpoint combines the database with the product-owned files selected by the recovery coordinator. Database backup first verifies that the managed server has one application database, no competing clients, no prepared transactions and no replication consumers. The driver records the original connection limit in a current-user protected ticket, excludes application-role connections, captures the filesystem callback, creates a custom-format dump, and reads the complete dump through PostgreSQL's restore utility. A successful restore replaces the public schema and large objects in one SQL transaction. The file cutover runs before the database gate reopens. A crashed CLI cannot commit a partially streamed SQL restore.

These operations cover the standard product schema and its `pg_trgm` 1.6 extension in `public`. Recovery preserves the extension owner. Additional user schemas, other extensions, subscriptions or unsupported database-wide configuration require an operator-managed procedure. The checkpoint encrypts the database using a random key and authenticates its ciphertext and source identity using DPAPI. Recovery requires the same Windows account and its DPAPI keys.

## External PostgreSQL

Supply a single PG18 primary and an existing non-privileged application login. Remote hosts require SSL Mode=VerifyFull with a trusted server certificate. The server owner can grant execute on pg_catalog.pg_control_system() to the specified login so the installer can verify the PostgreSQL cluster identity. A successful connection does not authorize schema changes. The installer stores credentials protected for the Windows account and never administers the external server. Its owner controls database backups, exclusion and restore.

## Portable product data

Export a retained installer-owned Windows instance while its web host is stopped. A validated export starts its registered database temporarily and closes application connections while copying files and PostgreSQL data. The outer transfer archive protects the copied data with the operator's passphrase. Product Data Protection keys and referenced vault secrets have a separate authenticated wrapping key derived for that archive.

Import creates a fresh managed PostgreSQL 18 target and applies the installed product migrations first. It requires matching schema definitions and imports streamed table data into that schema. Foreign keys remain checked. A transaction preserves rows, sequences and large objects, and verifies the source data digest and dataset namespace before committing. Recovery recognizes the same operation, target cluster and completed source namespace. An external database, an additional database or user, custom server integrations, unsupported large-object ownership or a differing schema requires its operator's migration process.

The web maintenance bridge preserves the logical database profile, activation record and dataset history. It binds the destination connection and owned storage paths to the recipient instance, rewraps the supported Windows DPAPI keyring and locally stored secrets, and binds installed API account settings to the new instance ID. External storage, host-specific access grants and shared or unclassified authoritative roots require separate handling. Retain the source until the imported product has passed verification.

Purge verifies the registered physical resource and exclusive inventory before removing an owned Docker container and its volume. Every retry uses the registered engine, immutable container identity, volume labels and creation stamp. Another mount or changed resource blocks removal. The CLI removes verified native files under the dedicated instance root after the adapter checks the stopped cluster.

## Stage a native PostgreSQL 16 database on PostgreSQL 18.6

The migrate-postgres recovery command accepts a single versioned JSON object on stdin. It covers script-created native clusters with the standard database and role names, one application database and the standard product schema. Choose a separate target root and free port. An empty target can use a preloaded, hash-verified EDB archive in its runtime/database/downloads directory.

1. Identify the old cluster and preserve a coherent backup of the application, files, profiles, database and vault. Stop the old web host and other writers. Record the current connection limit, then use the source administrator to set the reviewed database's connection limit to zero. Confirm that no other clients or superuser writers remain. This command preserves that operator-owned gate.
2. Send the request to the recovery CLI. On interruption, use the same paths, port and operation ID. The durable journal, encrypted source checkpoint and validated PostgreSQL target remain under the target root.
3. The command compares the copied rows, table columns and constraints, sequences and large objects with the reviewed source. It leaves the staged target stopped. The result includes both cluster identities and a content hash.
4. Complete the product profile, storage, vault, application release and dataset activation cutover before admitting writes to the chosen deployment. Retain the source and matched backup. If the source was reopened for use, its older staging result no longer establishes a safe cutover point.

Example request for an already quiesced source

~~~json
{
  "version": 1,
  "operationId": "d3f9c5ab-ca9a-42c6-b774-726b55c741a6",
  "sourceInstallRoot": "D:\\CanDoItAll\\Legacy",
  "targetInstallRoot": "D:\\CanDoItAll\\Postgres18",
  "targetPort": 55433,
  "writersStopped": true
}
~~~
