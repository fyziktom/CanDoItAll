using Microsoft.EntityFrameworkCore;

namespace CanDoItAll.Infrastructure.Persistence;

public static class PostgreSqlMigrationBaseline {
    public const string CurrentMigrationId = "20261201150509_InitialPostgreSqlBaseline";

    public static Task ValidateHistoryAsync(AppDbContext context, CancellationToken cancellationToken)
        => InspectHistoryAsync(context, cancellationToken);

    internal static async Task<(bool IsCurrent, string[] Applied)> InspectHistoryAsync(AppDbContext context, CancellationToken cancellationToken) {
        var migrations = context.Database.GetMigrations().ToArray();
        if (migrations.FirstOrDefault() != CurrentMigrationId) {
            throw new InvalidOperationException($"The PostgreSQL migrations assembly must start with '{CurrentMigrationId}'.");
        }

        var applied = (await context.Database.GetAppliedMigrationsAsync(cancellationToken)).ToArray();
        if (applied.Length == 0) {
            var populated = await context.Database.SqlQueryRaw<bool>(
                """
                SELECT EXISTS (
                    SELECT 1 FROM pg_catalog.pg_class c
                    WHERE c.relnamespace = current_schema()::regnamespace
                      AND c.relkind IN ('r', 'p', 'v', 'm', 'S', 'f')
                      AND c.relname <> '__EFMigrationsHistory'
                ) AS "Value"
                """).SingleAsync(cancellationToken);
            if (!populated) {
                return (false, applied);
            }

            applied = (await context.Database.GetAppliedMigrationsAsync(cancellationToken)).ToArray();
        }

        if (applied.Length == 0 || !applied.SequenceEqual(migrations.Take(applied.Length), StringComparer.Ordinal)) {
            throw new InvalidOperationException(
                $"This PostgreSQL database requires a verified migration history starting at '{CurrentMigrationId}'. " +
                "Follow docs/operations/postgresql-beta-baseline.md before starting the application.");
        }
        return (applied.Length == migrations.Length, applied);
    }
}
