# Illustrative contracts and design examples

These examples communicate intent and responsibility boundaries. They are not product schemas, release manifests, installation commands or approved test fixtures. Every JSON document has illustrativeOnly=true and uses non-production example identities.

The real implementation must reject these files as production input. Do not “complete” them by inventing release URLs, hashes, credentials or published artifacts. Choose and validate actual C# contracts and versioning in the repository.

| File | Purpose |
| --- | --- |
| desired-installation.example.json | Separate explicit user intent from observed resources; no secret values |
| release-envelope.example.json | Show compatibility/trust fields that real signed release metadata must supply |
| operation-journal.example.json | Show captured identity, durable stage and a pending owner outcome |
| checkpoint-coverage.example.json | Show scoped recovery coverage and truthful protection/verification claims |

## Suggested application boundary

The following pseudocode illustrates semantics only. Naming, serialization and concrete interfaces are implementation choices.

~~~csharp
// Illustrative contract; this is not compiled source or a production API.
public sealed record InstallationPlan(
    Guid OperationId,
    Guid InstallationId,
    string ExpectedInventoryFingerprint,
    IReadOnlyList<PlannedChange> Changes,
    RecoveryRequirement Recovery);

public enum OperationOutcome
{
    Completed,
    Refused,
    Resumable,
    RecoveryRequired,
    Unconfirmed
}

public interface IInstallationOperations
{
    Task<Inventory> InspectExistingAsync(InstallationLocator locator, CancellationToken cancellationToken);
    Task<InstallationPlan> PlanAsync(Inventory inventory, SetupIntent intent, CancellationToken cancellationToken);
    Task<OperationHandle> ApplyAsync(InstallationPlan plan, CancellationToken cancellationToken);
    Task<OperationStatus> GetStatusAsync(Guid operationId, CancellationToken cancellationToken);
    Task<OperationHandle> ResumeAsync(Guid operationId, CancellationToken cancellationToken);
}
~~~

Do not implement one giant service if a smaller coordinator and real ownership boundaries are clearer. Do not pass a password-bearing universal options object across every layer. A cancellation token means a request to stop at a safe point; it does not undo a committed migration.

## Important semantic distinctions

| Concept | Meaning |
| --- | --- |
| Intent | What the user selected |
| Inventory | What exists now and how it was verified |
| Plan | Proposed actions against captured identities and preconditions |
| Journal | Durable record of intent, attempts, observed outcomes and recovery requirements |
| Selection | Current coherent release/data/profile binding used by the launcher |
| Checkpoint | Explicitly scoped recoverable data state with protection and verification evidence |
| UI draft | Reopenable form state; no proof that any owner mutation committed |

When a provider/settings owner returns Unconfirmed, the installer journal retains the owner mutation reference and verifies it through that owner. It does not generate a new unrelated request until the prior effect is resolved.

An unsupported schema is a preserved diagnostic state. Do not catch a deserialization failure and replace the journal, selected profile or node store with defaults.

## Example interpretation

The operation example deliberately stops before WritesEnabled with an unconfirmed provider action. A valid implementation would first reconcile that owner action; it would not blindly rerun it or start the normal application.

The checkpoint example is deliberately SameAccount and has no portable-restore proof. It must not be shown as a completed cross-machine recovery product. A real checkpoint's actual roots, hashes, identities and validation records must be captured, not copied from this document.
