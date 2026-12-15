using CanDoItAll.Infrastructure.FileSystem;
using CanDoItAll.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CanDoItAll.Infrastructure.ControlPlane;

public sealed class WorkspaceHostingAdmission {
    private const string RegistrationLock = "infrastructure:workspace-hosting";
    private const string HostingMigrationId = "20261209021206_SharedProjectCollaboration";
    private readonly WorkspaceHostingRegistration expected;
    private readonly IPhysicalFileSystemPathPolicy? storage;

    public WorkspaceHostingAdmission(ResolvedDatabaseProfile profile, WorkspaceHostingOptions options) {
        if (!options.IsValid() || options.Mode == WorkspaceHostingMode.Shared && options.ProfileId != profile.Profile.Id) {
            throw new InvalidOperationException("The configured workspace identity does not match the active database profile.");
        }
        if (options.Mode == WorkspaceHostingMode.Shared) {
            storage = new PhysicalFileSystemPathPolicyFactory().Create(profile.Profile.Storage.WorkspaceRoot);
        }
        expected = new() {
            Mode = options.Mode,
            InstanceId = storage is null ? null : options.InstanceId,
            ProfileId = storage is null ? null : options.ProfileId,
            WorkspaceRoot = storage?.RootPath
        };
    }

    public async Task RequireCompatibleHistoryAsync(AppDbContext database, CancellationToken token) {
        var history = await PostgreSqlMigrationBaseline.InspectHistoryAsync(database, token);
        await CheckHostingAsync(database, history.Applied, token);
    }

    public async Task MigrateAsync(AppDbContext database, Action<DatasetLifecycleSnapshot?> validateSelection, CancellationToken token) {
        var history = await PostgreSqlMigrationBaseline.InspectHistoryAsync(database, token);
        if (history.IsCurrent) {
            return;
        }

        var key = await database.Database.SqlQuery<long>($"SELECT hashtextextended({RegistrationLock}, 0) AS \"Value\"").SingleAsync(token);
        await PostgreSqlSessionGate.RunAsync(database, [key], async _ => {
            var locked = await PostgreSqlMigrationBaseline.InspectHistoryAsync(database, token);
            await CheckHostingAsync(database, locked.Applied, token);
            if (!locked.IsCurrent) {
                validateSelection(locked.Applied.Length == 0 ? null : await DatasetLifecycleStore.ReadAsync(database, token));
                await database.Database.MigrateAsync(token);
            }
            return true;
        }, token);
    }

    private async Task CheckHostingAsync(AppDbContext database, string[] applied, CancellationToken token) {
        if (applied.Contains(HostingMigrationId, StringComparer.Ordinal)) {
            await IsRegisteredAsync(database, token);
        } else if (applied.Length > 0) {
            await RejectPersonalConversionAsync(database, token);
        }
    }

    public async Task<bool> IsRegisteredAsync(DbContext database, CancellationToken token) {
        var current = await database.Set<WorkspaceHostingRegistration>().AsNoTracking().SingleOrDefaultAsync(token);
        if (current is null) {
            await RejectPersonalConversionAsync(database, token);
            return false;
        }
        if (current.Mode != expected.Mode || current.InstanceId != expected.InstanceId || current.ProfileId != expected.ProfileId ||
            storage is not null && !storage.PathComparer.Equals(current.WorkspaceRoot, expected.WorkspaceRoot)) {
            throw new InvalidOperationException("The registered workspace mode, profile or storage root does not match this host.");
        }
        return true;
    }

    public async Task RegisterEnlistedAsync(DatasetLifecycleDbContext database, CancellationToken token) {
        await SerializableMutationScope.AcquireRelationalScopeLocksAsync(database, [RegistrationLock], token);
        if (!await IsRegisteredAsync(database, token)) {
            database.Add(expected);
            await database.SaveChangesAsync(token);
        }
    }

    private async Task RejectPersonalConversionAsync(DbContext database, CancellationToken token) {
        if (expected.Mode == WorkspaceHostingMode.Shared && await database.Set<DatasetLifecycleRecord>().AnyAsync(token)) {
            throw new InvalidOperationException("An existing personal dataset cannot be activated as a new shared workspace.");
        }
    }
}
