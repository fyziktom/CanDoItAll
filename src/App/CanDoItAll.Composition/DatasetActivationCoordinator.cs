using System.Data;
using System.Collections.Immutable;
using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Infrastructure;
using CanDoItAll.Infrastructure.Persistence;
using CanDoItAll.Modules.Projects;
using CanDoItAll.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CanDoItAll.Composition;

public sealed class DatasetActivationCoordinator(DatasetActivationService files,
    IEnumerable<FiniteOperationPoolRegistration> registrations, IOptions<WorkspaceHostingOptions>? hosting = null) {
    private readonly ImmutableArray<FiniteOperationPoolRegistration> pools = CaptureRegistrations(registrations);

    public Task<DatasetActivationBinding> EnsureReadyAsync(ResolvedDatabaseProfile profile,
        CancellationToken cancellationToken = default) => EnsureReadyAsync(profile, null, cancellationToken);

    public async Task<DatasetActivationBinding> EnsureReadyAsync(ResolvedDatabaseProfile profile,
        AppDbContext? migrationTarget, CancellationToken cancellationToken) {
        RequirePostgreSql(profile);
        using var lease = files.Acquire(profile.Profile.Id, cancellationToken);
        var local = await lease.ReadAsync(cancellationToken);
        void CheckSelection(DatasetLifecycleSnapshot? current) {
            if (local is null && current is null) {
                return;
            }
            if (local is not { State: DatasetActivationFileState.Active } || current is not { State: DatasetLifecycleState.Active } ||
                    local.Plan.Binding != current.Binding) {
                throw new InvalidOperationException("Dataset readiness requires matching active file and SQL bindings. Use explicit offline attach or activation recovery.");
            }
        }
        if (migrationTarget is not null) {
            await HostingFor(profile).MigrateAsync(migrationTarget, CheckSelection, cancellationToken);
        }
        var stores = await OpenStoresAsync(profile, cancellationToken);
        var sql = await stores.Lifecycle.ReadAsync(cancellationToken);
        CheckSelection(sql);
        if (sql is null) {
            var binding = NewBinding(Guid.NewGuid());
            var plan = new DatasetActivationPlan(Guid.NewGuid(), DatasetActivationKind.Bootstrap, binding, null);
            await lease.WritePreparedAsync(plan, cancellationToken);
            await ApplyAsync(stores, lease, plan, cancellationToken);
            return binding;
        }
        await RequireReadyAsync(stores, sql.Binding, cancellationToken);
        return sql.Binding;
    }

    public async Task<DatasetActivationBinding> VerifyExistingAsync(ResolvedDatabaseProfile profile, CancellationToken cancellationToken) {
        RequirePostgreSql(profile);
        var local = await files.ObserveActiveBindingAsync(profile.Profile.Id, cancellationToken);
        var stores = await OpenStoresAsync(profile, cancellationToken, requireRegistration: true);
        var sql = await stores.Lifecycle.ReadAsync(cancellationToken);
        if (sql is not { State: DatasetLifecycleState.Active } || sql.Binding != local.Record.Plan.Binding) {
            throw new InvalidOperationException("The file and database activation identities differ.");
        }
        await RequireReadyAsync(stores, sql.Binding, cancellationToken);
        return sql.Binding;
    }

    public Task<DatasetActivationBinding> AttachAsync(ResolvedDatabaseProfile profile,
        CancellationToken cancellationToken = default) => AttachAsync(profile, null, cancellationToken);

    public async Task<DatasetActivationBinding> AttachAsync(ResolvedDatabaseProfile profile,
        AppDbContext? migrationTarget, CancellationToken cancellationToken) {
        RequirePostgreSql(profile);
        using var lease = files.Acquire(profile.Profile.Id, cancellationToken);
        var local = await lease.ReadAsync(cancellationToken);
        DatasetActivationBinding CheckSelection(DatasetLifecycleSnapshot? current) {
            if (current is not { State: DatasetLifecycleState.Active }) {
                throw new InvalidOperationException("Attachment requires an existing active SQL dataset.");
            }
            if (local is not null && (local.State != DatasetActivationFileState.Active || local.Plan.Binding != current.Binding)) {
                throw new InvalidOperationException("This profile already has an activation record. Resume its exact plan or resolve the mismatch before attachment.");
            }
            return current.Binding;
        }
        var (stores, binding) = await OpenActiveAsync(profile, migrationTarget, CheckSelection, cancellationToken);
        if (local is not null) {
            await RequireReadyAsync(stores, binding, cancellationToken);
            return binding;
        }
        var plan = new DatasetActivationPlan(Guid.NewGuid(), DatasetActivationKind.Attach, binding, binding);
        await lease.WritePreparedAsync(plan, cancellationToken);
        await ApplyAsync(stores, lease, plan, cancellationToken);
        return plan.Binding;
    }

    public Task<DatasetActivationBinding> ReactivateAsync(ResolvedDatabaseProfile profile,
        DatasetNamespaceId expectedNamespace, Guid maintenanceId, CancellationToken cancellationToken = default)
        => ReactivateAsync(profile, expectedNamespace, maintenanceId, null, cancellationToken);

    public async Task<DatasetActivationBinding> ReactivateAsync(ResolvedDatabaseProfile profile,
        DatasetNamespaceId expectedNamespace, Guid maintenanceId, AppDbContext? migrationTarget, CancellationToken cancellationToken) {
        RequirePostgreSql(profile);
        ArgumentNullException.ThrowIfNull(expectedNamespace);
        if (maintenanceId == Guid.Empty) {
            throw new ArgumentException("Reactivation requires an explicit nonempty maintenance identity.", nameof(maintenanceId));
        }
        using var lease = files.Acquire(profile.Profile.Id, cancellationToken);
        var local = await lease.ReadAsync(cancellationToken);
        if (local is { State: DatasetActivationFileState.Prepared }) {
            throw new InvalidOperationException("An activation is already prepared. Resume that exact plan before starting another.");
        }
        var (stores, previous) = await OpenActiveAsync(profile, migrationTarget, sql =>
            sql is { State: DatasetLifecycleState.Active } && sql.Binding.Namespace == expectedNamespace
                ? sql.Binding
                : throw new InvalidOperationException("The restored SQL dataset does not match the explicitly expected previous namespace."), cancellationToken);
        await RequireRotationAllowedAsync(stores, previous, cancellationToken);
        var plan = new DatasetActivationPlan(Guid.NewGuid(), DatasetActivationKind.Reactivate, NewBinding(maintenanceId), previous);
        await lease.WritePreparedAsync(plan, cancellationToken);
        await ApplyAsync(stores, lease, plan, cancellationToken);
        return plan.Binding;
    }

    public Task<DatasetActivationBinding> AttachAfterSupersededBootstrapAsync(ResolvedDatabaseProfile profile,
        Guid expectedPlanId, DatasetNamespaceId expectedSqlNamespace, CancellationToken cancellationToken = default)
        => AttachAfterSupersededBootstrapAsync(profile, expectedPlanId, expectedSqlNamespace, null, cancellationToken);

    public async Task<DatasetActivationBinding> AttachAfterSupersededBootstrapAsync(ResolvedDatabaseProfile profile,
        Guid expectedPlanId, DatasetNamespaceId expectedSqlNamespace, AppDbContext? migrationTarget, CancellationToken cancellationToken) {
        RequirePostgreSql(profile);
        ArgumentNullException.ThrowIfNull(expectedSqlNamespace);
        if (expectedPlanId == Guid.Empty) {
            throw new ArgumentException("Superseded bootstrap recovery requires the exact saved plan identity.", nameof(expectedPlanId));
        }
        using var lease = files.Acquire(profile.Profile.Id, cancellationToken);
        var local = await lease.ReadAsync(cancellationToken);
        if (local is not { State: DatasetActivationFileState.Prepared } || local.Plan.PlanId != expectedPlanId ||
                local.Plan.Kind != DatasetActivationKind.Bootstrap || local.Plan.ExpectedPreviousSqlBinding is not null) {
            throw new InvalidOperationException("Explicit superseded-bootstrap attachment requires the exact Prepared bootstrap plan.");
        }
        var (stores, binding) = await OpenActiveAsync(profile, migrationTarget, sql =>
            sql is { State: DatasetLifecycleState.Active } && sql.Binding.Namespace == expectedSqlNamespace &&
                    sql.Binding.Namespace != local.Plan.Binding.Namespace
                ? sql.Binding
                : throw new InvalidOperationException("The active SQL dataset must match the expected namespace and differ from the superseded bootstrap."), cancellationToken);
        var attachment = new DatasetActivationPlan(Guid.NewGuid(), DatasetActivationKind.Attach, binding, binding);
        await lease.ReplaceSupersededBootstrapAsync(expectedPlanId, attachment, cancellationToken);
        await ApplyAsync(stores, lease, attachment, cancellationToken);
        return attachment.Binding;
    }

    public Task<DatasetActivationBinding> ResumeAsync(ResolvedDatabaseProfile profile,
        CancellationToken cancellationToken = default) => ResumeAsync(profile, null, cancellationToken);

    public async Task<DatasetActivationBinding> ResumeAsync(ResolvedDatabaseProfile profile,
        AppDbContext? migrationTarget, CancellationToken cancellationToken) {
        RequirePostgreSql(profile);
        using var lease = files.Acquire(profile.Profile.Id, cancellationToken);
        var local = await lease.ReadAsync(cancellationToken)
            ?? throw new InvalidOperationException("There is no saved activation plan to resume.");
        if (local.State == DatasetActivationFileState.Active) {
            var (active, binding) = await OpenActiveAsync(profile, migrationTarget, sql =>
                sql is { State: DatasetLifecycleState.Active } && sql.Binding == local.Plan.Binding
                    ? sql.Binding
                    : throw new InvalidOperationException("The completed activation no longer matches SQL. Resume cannot mint a replacement identity."), cancellationToken);
            await RequireReadyAsync(active, binding, cancellationToken);
            return binding;
        }
        if (migrationTarget is not null) {
            await HostingFor(profile).MigrateAsync(migrationTarget, sql => DatasetLifecycleStore.RequireMatchingPlan(local.Plan, sql), cancellationToken);
        }
        var stores = await OpenStoresAsync(profile, cancellationToken);
        await ApplyAsync(stores, lease, local.Plan, cancellationToken);
        return local.Plan.Binding;
    }

    private async Task ApplyAsync(ActivationStores stores, DatasetActivationLease lease,
        DatasetActivationPlan plan, CancellationToken cancellationToken) {
        await using (var owner = new DatasetLifecycleDbContext(stores.LifecycleOptions)) {
            await using var transaction = await owner.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
            using (stores.Transactions.Enter(owner)) {
                if (stores.PendingRegistration is { } registration) {
                    await registration.RegisterEnlistedAsync(owner, cancellationToken);
                }
                if (plan.Kind == DatasetActivationKind.Reactivate) {
                    var current = await DatasetLifecycleStore.ReadForActivationAsync(owner, cancellationToken);
                    if (current is not { State: DatasetLifecycleState.Active } ||
                            current.Binding != plan.Binding && current.Binding != plan.ExpectedPreviousSqlBinding) {
                        throw new InvalidOperationException("The SQL dataset activation no longer matches the prepared plan.");
                    }
                    if (current.Binding != plan.Binding) {
                        await stores.Deletions.RequireRotationAllowedEnlistedAsync(current.Binding, cancellationToken);
                    }
                }
                var staged = await stores.Lifecycle.StageActivationAsync(plan, cancellationToken);
                if (staged == DatasetActivationStageResult.Staged) {
                    if (plan.Kind == DatasetActivationKind.Reactivate) {
                        await stores.Epochs.RequireInstalledPoolSetEnlistedAsync(plan.Binding,
                            plan.ExpectedPreviousSqlBinding!.Namespace, pools, cancellationToken);
                    }
                    await stores.Epochs.RequireUnissuedNamespaceEnlistedAsync(plan.Binding, pools,
                        plan.Kind == DatasetActivationKind.Reactivate ? plan.ExpectedPreviousSqlBinding!.Namespace : null, cancellationToken);
                    foreach (var pool in pools) {
                        if (plan.Kind == DatasetActivationKind.Reactivate) {
                            await stores.Epochs.CloseForReactivationEnlistedAsync(plan.ExpectedPreviousSqlBinding!, plan.Binding, pool, cancellationToken);
                        }
                        await stores.Epochs.InitializeNewNamespaceEnlistedAsync(plan.Binding, pool, cancellationToken);
                    }
                }
                await stores.Epochs.RequireInstalledPoolSetEnlistedAsync(plan.Binding, plan.Binding.Namespace, pools, cancellationToken);
            }
            await transaction.CommitAsync(cancellationToken);
        }
        await lease.MarkActiveAsync(plan, cancellationToken);
        await RequireReadyAsync(stores with { PendingRegistration = null }, plan.Binding, cancellationToken);
    }

    public WorkspaceHostingAdmission HostingFor(ResolvedDatabaseProfile profile)
        => new(profile, hosting?.Value ?? new WorkspaceHostingOptions());

    private async Task<(ActivationStores Stores, DatasetActivationBinding Binding)> OpenActiveAsync(
        ResolvedDatabaseProfile profile, AppDbContext? migrationTarget,
        Func<DatasetLifecycleSnapshot?, DatasetActivationBinding> validate, CancellationToken token) {
        if (migrationTarget is not null) {
            await HostingFor(profile).MigrateAsync(migrationTarget, sql => validate(sql), token);
        }
        var stores = await OpenStoresAsync(profile, token);
        return (stores, validate(await stores.Lifecycle.ReadAsync(token)));
    }

    private async Task<ActivationStores> OpenStoresAsync(ResolvedDatabaseProfile profile, CancellationToken token,
        bool requireRegistration = false) {
        var admission = HostingFor(profile);
        var lifecycleOptions = new DbContextOptionsBuilder<DatasetLifecycleDbContext>();
        AppDbContextOptionsConfigurator.Configure(lifecycleOptions, profile);
        var metadataOptions = new DbContextOptionsBuilder<FiniteOperationDbContext>();
        AppDbContextOptionsConfigurator.Configure(metadataOptions, profile);
        await using var owner = new DatasetLifecycleDbContext(lifecycleOptions.Options);
        var registered = await admission.IsRegisteredAsync(owner, token);
        if (!registered && requireRegistration) {
            throw new InvalidOperationException("The workspace has no hosting registration. Complete setup or migration before verification.");
        }
        var transactions = CoordinatedDatabaseTransaction.ForProfile(profile);
        return new(lifecycleOptions.Options, transactions, new(lifecycleOptions.Options, transactions),
            new(metadataOptions.Options, transactions), ProjectDeletionDatasetGuardComposition.Create(profile, transactions), registered ? null : admission);
    }

    private async Task RequireReadyAsync(ActivationStores stores, DatasetActivationBinding binding, CancellationToken cancellationToken) {
        await using var owner = new DatasetLifecycleDbContext(stores.LifecycleOptions);
        await using var transaction = await owner.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        using (stores.Transactions.Enter(owner)) {
            if (stores.PendingRegistration is { } registration) {
                await registration.RegisterEnlistedAsync(owner, cancellationToken);
            }
            await RequireReadyEnlistedAsync(stores, binding, cancellationToken);
        }
        await transaction.CommitAsync(cancellationToken);
    }

    private async Task RequireReadyEnlistedAsync(ActivationStores stores, DatasetActivationBinding binding,
        CancellationToken cancellationToken) {
        await stores.Epochs.RequireInstalledPoolSetEnlistedAsync(binding, binding.Namespace, pools, cancellationToken);
        await stores.Deletions.RequireReadyEnlistedAsync(binding, cancellationToken);
    }

    private static async Task RequireRotationAllowedAsync(ActivationStores stores, DatasetActivationBinding binding,
        CancellationToken cancellationToken) {
        await using var owner = new DatasetLifecycleDbContext(stores.LifecycleOptions);
        await using var transaction = await owner.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        using (stores.Transactions.Enter(owner)) {
            await stores.Deletions.RequireRotationAllowedEnlistedAsync(binding, cancellationToken);
        }
        await transaction.CommitAsync(cancellationToken);
    }

    private static ImmutableArray<FiniteOperationPoolRegistration> CaptureRegistrations(IEnumerable<FiniteOperationPoolRegistration> registrations) {
        var captured = registrations.ToImmutableArray();
        if (captured.IsEmpty || captured.Any(pool => pool is null) || captured.Select(pool => pool.Pool).Distinct().Count() != captured.Length) {
            throw new InvalidOperationException("Dataset readiness requires the exact installed finite operation pools.");
        }
        return captured;
    }

    private static DatasetActivationBinding NewBinding(Guid maintenanceId)
        => new(new(Guid.NewGuid()), maintenanceId, DatasetLifecycleRecord.CurrentSchemaVersion, DatasetGuardProtocol.SharedRows);

    private static void RequirePostgreSql(ResolvedDatabaseProfile profile) {
        if (profile.Profile.ProviderKind != DatabaseProviderKind.PostgreSql) {
            throw new NotSupportedException("Dataset activation requires PostgreSQL.");
        }
    }

    private sealed record ActivationStores(DbContextOptions<DatasetLifecycleDbContext> LifecycleOptions,
        CoordinatedDatabaseTransaction Transactions, DatasetLifecycleStore Lifecycle, FiniteOperationEpochStore Epochs,
        ProjectDeletionDatasetGuard Deletions, WorkspaceHostingAdmission? PendingRegistration);
}
