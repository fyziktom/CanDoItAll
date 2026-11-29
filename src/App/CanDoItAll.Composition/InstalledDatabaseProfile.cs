using System.Security.Cryptography;
using System.Text.Json;
using CanDoItAll.Infrastructure;
using CanDoItAll.Infrastructure.Configuration;
using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Infrastructure.FileSystem;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Npgsql;

namespace CanDoItAll.Composition;

public sealed record InstalledDatabaseProfile(ResolvedDatabaseProfile Profile, string Fingerprint, int ProfileCount) {
    public static async Task<InstalledDatabaseProfile> InspectAsync(IConfiguration configuration, IHostEnvironment host,
        CancellationToken cancellationToken) {
        var options = configuration.GetSection("ControlPlane").Get<ControlPlaneOptions>() ?? new();
        var files = new DurableFileWriter(new PhysicalFileSystemPathPolicyFactory());
        var paths = new ControlPlanePathResolver(Options.Create(options), host, files);
        var (active, profiles) = await ExistingDatabaseProfileReader.ReadSelectionAsync(paths, files, cancellationToken);
        if (configuration["Database:ConnectionString"] is { Length: > 0 } connection) {
            var pg = new NpgsqlConnectionStringBuilder(connection);
            if (string.IsNullOrWhiteSpace(pg.Host) || string.IsNullOrWhiteSpace(pg.Database) || string.IsNullOrWhiteSpace(pg.Username) ||
                configuration["Database:Provider"] is { Length: > 0 } provider && !provider.Equals("PostgreSql", StringComparison.OrdinalIgnoreCase)) {
                throw new InvalidDataException("A fully specified PostgreSQL connection is required.");
            }
            string workspace = configuration["Storage:WorkspaceRoot"] ??
                throw new InvalidDataException("An explicit installed workspace root is required.");
            if (!Path.IsPathFullyQualified(workspace)) {
                throw new InvalidDataException("An absolute installed workspace root is required.");
            }
            Guid id = DatabaseProfileControlPlaneService.GetConfiguredPostgreSqlProfileId(pg);
            var row = new DatabaseProfileRecord {
                Id = id, DisplayName = "Configured PostgreSQL override",
                Storage = new() { WorkspaceRoot = Path.GetFullPath(workspace) },
                PostgreSql = new() { Host = pg.Host, Port = pg.Port, DatabaseName = pg.Database, Username = pg.Username, SslMode = pg.SslMode }
            };
            var fingerprint = Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new {
                id, root = Path.GetFullPath(workspace), pg.Host, pg.Port, pg.Database, pg.Username, pg.SslMode
            })));
            return new(new(row, DatabaseProfileResolutionSource.ExplicitOverride, connection), fingerprint,
                profiles.Contains(id) ? profiles.Length : profiles.Length + 1);
        }
        if (!active.HasValue || !string.IsNullOrEmpty(configuration["Database:Provider"])) {
            throw new InvalidDataException("The installed instance requires an explicitly selected existing PostgreSQL profile.");
        }
        await using var session = await ExistingDatabaseProfileSession.OpenAsync(configuration, host, active.Value, cancellationToken);
        return new(session.Profile, session.Snapshot.IdentitySha256, profiles.Length);
    }
}
