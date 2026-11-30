using System.Text.Json;
using CanDoItAll.AgentFramework.Persistence;
using CanDoItAll.Composition;
using CanDoItAll.FileTools.Integration;
using CanDoItAll.Infrastructure;
using CanDoItAll.Infrastructure.Configuration;
using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Infrastructure.DependencyInjection;
using CanDoItAll.Installer.Contracts;
using CanDoItAll.SharedKernel;
using Microsoft.Extensions.Options;
using Npgsql;

namespace CanDoItAll.Web.Infrastructure;

internal static class ProductMaintenanceCommand {
    private const int RequestSize = 64 * 1024;
    private sealed class MissingDatasetFilesException : InvalidOperationException;
    private sealed record Enrollment(Guid OperationId, Guid InstanceId, string ServerId, long DatabaseId,
        string Host, int Port, string Database, string User, string Workspace, bool Attach, Guid? CompletedDataset = null);

    internal static async Task<int> RunAsync(CancellationToken token = default) {
        ProductMaintenanceResult result;
        string stage = "request";
        try {
            using var stdin = Console.OpenStandardInput();
            var bytes = new byte[RequestSize + 1];
            int length = await stdin.ReadAtLeastAsync(bytes, bytes.Length, throwOnEndOfStream: false, token);
            if (length is 0 or > RequestSize) {
                throw new InvalidDataException("Invalid request size.");
            }
            ProductMaintenanceRequest request;
            try {
                request = JsonSerializer.Deserialize<ProductMaintenanceRequest>(bytes.AsSpan(0, length), ProductProtocol.Json)
                    ?? throw new InvalidDataException("Missing maintenance request.");
            } finally {
                System.Security.Cryptography.CryptographicOperations.ZeroMemory(bytes);
            }
            if (request.Version != ProductProtocol.Version || request.InstanceId == Guid.Empty || request.OperationId == Guid.Empty) {
                throw new InvalidDataException("Invalid request identity or version.");
            }
            var builder = WebApplication.CreateBuilder(Array.Empty<string>());
            builder.Logging.ClearProviders();
            var configuration = builder.Configuration;
            var binding = InstalledHostAdmission.ReadBinding(configuration) ??
                throw new InvalidOperationException("An installed instance is required.");
            if (request.InstanceId != binding.InstanceId) {
                throw new InvalidOperationException("The installation identity changed.");
            }
            stage = "admission";
            using var bridgeLock = InstalledHostAdmission.Lock(binding.AdmissionFile + ".bridge");
            var gate = InstalledHostAdmission.Read<ProductAdmission>(binding.AdmissionFile);
            if (gate.InstanceId != binding.InstanceId || gate.Release != binding.Release ||
                request.Action is not (ProductMaintenanceAction.Inspect or ProductMaintenanceAction.Validate) && gate.WritesEnabled) {
                throw new InvalidOperationException("The release is not admitted for this operation.");
            }
            stage = "profile";
            if (request.Action is ProductMaintenanceAction.InspectTransfer or ProductMaintenanceAction.ExportTransfer or ProductMaintenanceAction.ImportTransfer) {
                stage = "portable";
                result = await new InstalledProductTransfer(builder, request).RunAsync(token);
            } else if (request.Action == ProductMaintenanceAction.Initialize) {
                stage = "initialize";
                result = await InitializeAsync(builder, request, token);
            } else {
                var inspected = await InstalledDatabaseProfile.InspectAsync(configuration, builder.Environment, token);
                if (request.ExpectedProfileId is { } expected && expected != inspected.Profile.Profile.Id ||
                    request.ExpectedProfileFingerprint is { } fingerprint && fingerprint != inspected.Fingerprint) {
                    throw new InvalidOperationException("The captured database profile changed.");
                }
                stage = "inventory";
                if (request.Action == ProductMaintenanceAction.Reactivate) {
                    if (request.ExpectedDatasetNamespace is null || request.ExpectedProfileId is null || request.ExpectedProfileFingerprint is null) {
                        throw new InvalidOperationException("Reactivation requires reviewed profile and dataset identities.");
                    }
                    stage = "reactivate";
                    await using var maintenance = BuildServices(builder);
                    await using var scope = maintenance.Services.CreateAsyncScope();
                    var coordinator = scope.ServiceProvider.GetRequiredService<DatasetActivationCoordinator>();
                    var observation = await scope.ServiceProvider.GetRequiredService<DatasetActivationService>()
                        .ObserveExistingRecordAsync(inspected.Profile.Profile.Id, token);
                    var plan = observation.Record.Plan;
                    var previous = new DatasetNamespaceId(request.ExpectedDatasetNamespace.Value);
                    if (plan.Kind == DatasetActivationKind.Reactivate && plan.Binding.MaintenanceId == request.OperationId &&
                        plan.ExpectedPreviousSqlBinding?.Namespace == previous) {
                        await coordinator.ResumeAsync(inspected.Profile, token);
                    } else {
                        if (observation.Record.State != DatasetActivationFileState.Active || plan.Binding.Namespace != previous) {
                            throw new InvalidOperationException("The restored file activation does not match the expected namespace.");
                        }
                        await coordinator.VerifyExistingAsync(inspected.Profile, token);
                        await coordinator.ReactivateAsync(inspected.Profile, previous, request.OperationId, token);
                    }
                    WorkspaceStarterContent.EnableExplicitImports(inspected.Profile.Profile.Storage.WorkspaceRoot,
                        scope.ServiceProvider.GetRequiredService<DurableFileWriter>());
                } else {
                    var inventory = await InstalledProductInspection.ReadAsync(configuration, builder.Environment, inspected,
                        requireCurrent: request.Action != ProductMaintenanceAction.Migrate && request.Action != ProductMaintenanceAction.Inspect, token);
                    if (request.ExpectedDatasetNamespace is { } expectedNamespace && inventory.DatasetNamespace != expectedNamespace) {
                        throw new InvalidOperationException("The reviewed dataset namespace changed.");
                    }
                    if (request.Action == ProductMaintenanceAction.Validate &&
                        !WorkspaceStarterContent.UsesExplicitImports(inspected.Profile.Profile.Storage.WorkspaceRoot)) {
                        throw new InvalidDataException("The installed starter content policy is missing.");
                    }
                    if (request.Action is ProductMaintenanceAction.Inspect or ProductMaintenanceAction.Validate) {
                        result = inventory;
                        return Write(result);
                    }
                    if (request.ExpectedProfileId is null || request.ExpectedProfileFingerprint is null || request.ExpectedDatasetNamespace is null) {
                        throw new InvalidDataException("The operation requires reviewed profile and dataset identities.");
                    }
                    await using var maintenance = BuildServices(builder);
                    await using var scope = maintenance.Services.CreateAsyncScope();
                    var services = scope.ServiceProvider;
                    var profile = services.GetRequiredService<IDatabaseProfileRuntimeAccessor>().ResolveCurrentProfile();
                    if (profile.Profile.Id != inspected.Profile.Profile.Id) {
                        throw new InvalidOperationException("The product selected a different database profile.");
                    }
                    if (request.Action == ProductMaintenanceAction.Migrate) {
                        stage = "migration";
                        if (request.AllowSchemaChanges) {
                            await PrepareAsync(services, profile, token);
                        } else {
                            await InstalledProductInspection.ReadAsync(configuration, builder.Environment, inspected, true, token, includeInventory: false);
                            WorkspaceStarterContent.EnableExplicitImports(profile.Profile.Storage.WorkspaceRoot, services.GetRequiredService<DurableFileWriter>());
                        }
                        await InstalledProductOnboarding.InitializeEmptyUsageIndexAsync(profile, token);
                    } else if (request.Action == ProductMaintenanceAction.ApplyOnboarding) {
                        stage = "onboarding";
                        await InstalledProductOnboarding.ApplyAsync(services, profile, request, token);
                    } else {
                        throw new InvalidDataException("Unknown maintenance operation.");
                    }
                }
                result = await InstalledProductInspection.ReadAsync(configuration, builder.Environment, inspected, true, token);
            }
        } catch (MissingDatasetFilesException) {
            result = new(false, "existing-dataset-needs-original-files");
        } catch (ProductTransferException transfer) {
            result = new(false, transfer.Code);
        } catch (Exception exception) when (exception is not (OutOfMemoryException or StackOverflowException)) {
            var cause = exception is AggregateException aggregate ? aggregate.Flatten().InnerExceptions[0] : exception.GetBaseException();
            var frames = new System.Diagnostics.StackTrace(cause).GetFrames();
            var member = frames.Select(frame => frame.GetMethod()?.DeclaringType)
                .FirstOrDefault(type => type?.Namespace?.StartsWith("CanDoItAll", StringComparison.Ordinal) == true);
            var service = cause.Message.StartsWith("Unable to resolve service for type '", StringComparison.Ordinal)
                ? cause.Message.Split('\'').ElementAtOrDefault(1) : null;
            if (service is not null && (service.Length > 200 || service.Any(ch => !char.IsAsciiLetterOrDigit(ch) && ch != '.'))) {
                service = null;
            }
            while (member?.DeclaringType is { } parentType) {
                member = parentType;
            }
            var boundary = service?.Split('.').Last() ?? member?.Name;
            result = new(false, $"{stage}-{cause.GetType().Name}-{boundary}");
        }
        return Write(result);
    }

    private static int Write(ProductMaintenanceResult result) {
        Console.Out.WriteLine(JsonSerializer.Serialize(result, ProductProtocol.Json));
        return result.Succeeded ? 0 : 2;
    }

    private static WebApplication BuildServices(WebApplicationBuilder builder) {
        builder.Host.UseDefaultServiceProvider(options => {
            options.ValidateOnBuild = false;
            options.ValidateScopes = true;
        });
        InstalledHostAdmission.ConfigureExplicitContent(builder.Configuration);
        builder.Services.AddRazorComponents().AddInteractiveServerComponents();
        builder.Services.AddCanDoItAllInfrastructure(builder.Configuration, builder.Environment, CanDoItAll.Composition.ModuleAssemblies.All);
        builder.Services.AddCanDoItAllRuntimeDatabaseSwitching();
        builder.Services.AddCanDoItAllRuntimeModules(builder.Configuration, builder.Environment, builder.Environment.ContentRootPath);
        builder.Services.AddCanDoItAllFileToolsStoragePlacementRevision();
        return builder.Build();
    }

    private static async Task PrepareAsync(IServiceProvider services, ResolvedDatabaseProfile profile, CancellationToken token) {
        WorkspaceStarterContent.EnableExplicitImports(profile.Profile.Storage.WorkspaceRoot, services.GetRequiredService<DurableFileWriter>());
        await services.GetRequiredService<AppDatabaseBootstrapper>().PrepareExistingProfileAsync(profile, token);
    }

    private static async Task<ProductMaintenanceResult> InitializeAsync(WebApplicationBuilder builder, ProductMaintenanceRequest request,
        CancellationToken token) {
        var configuration = builder.Configuration;
        string connectionString = configuration["Database:ConnectionString"] ??
            throw new InvalidDataException("Initialization needs an explicit connection.");
        string workspace = configuration["Storage:WorkspaceRoot"] ??
            throw new InvalidDataException("Initialization needs an explicit workspace.");
        var pg = new NpgsqlConnectionStringBuilder(connectionString);
        if (string.IsNullOrWhiteSpace(pg.Host) || string.IsNullOrWhiteSpace(pg.Database) || string.IsNullOrWhiteSpace(pg.Username) ||
            !Path.IsPathFullyQualified(workspace)) {
            throw new InvalidDataException("Incomplete database or workspace target.");
        }
        var options = configuration.GetSection("ControlPlane").Get<ControlPlaneOptions>() ?? new();
        var files = new DurableFileWriter(new PhysicalFileSystemPathPolicyFactory());
        var paths = new ControlPlanePathResolver(Options.Create(options), builder.Environment, files);
        var (active, profiles) = await ExistingDatabaseProfileReader.ReadSelectionAsync(paths, files, token);
        bool hasProfile = profiles.Length == 1 && active == request.InstanceId;
        if (profiles.Length != 0 && !hasProfile) {
            throw new InvalidDataException("Existing profile data requires adoption.");
        }
        await using var pgConnection = new NpgsqlConnection(connectionString);
        await pgConnection.OpenAsync(token);
        await using var tables = new NpgsqlCommand("""
            SELECT EXISTS (SELECT 1 FROM pg_catalog.pg_class c JOIN pg_catalog.pg_namespace n ON n.oid=c.relnamespace
                WHERE n.nspname NOT IN ('pg_catalog','information_schema') AND n.nspname NOT LIKE 'pg_toast%'
                  AND n.nspname NOT LIKE 'pg_temp_%' AND c.relkind IN ('r','p','v','m','f','S')),
                to_regclass('"Infrastructure_DatasetLifecycle"') IS NOT NULL, system_identifier::text,
                (SELECT oid::bigint FROM pg_database WHERE datname = current_database()) FROM pg_control_system()
            """, pgConnection);
        bool hasRelations;
        bool hasLifecycle;
        string serverId;
        long databaseId;
        await using (var reader = await tables.ExecuteReaderAsync(token)) {
            await reader.ReadAsync(token);
            hasRelations = reader.GetBoolean(0);
            hasLifecycle = reader.GetBoolean(1);
            serverId = reader.GetString(2);
            databaseId = reader.GetInt64(3);
        }
        string root = paths.ResolveRootPathForRead();
        string enrollmentPath = Path.Combine(root, "installer-enrollment.json");
        var enrollment = new Enrollment(request.OperationId, request.InstanceId, serverId, databaseId, pg.Host, pg.Port,
            pg.Database, pg.Username, Path.GetFullPath(workspace), Attach: hasRelations);
        bool resumed;
        try {
            var original = InstalledHostAdmission.Read<Enrollment>(enrollmentPath);
            if (original with { Attach = enrollment.Attach, CompletedDataset = null } != enrollment) {
                throw new InvalidOperationException("The enrolled database or installation operation changed.");
            }
            enrollment = original;
            resumed = true;
        } catch (IOException ex) when (ex is FileNotFoundException or DirectoryNotFoundException) {
            resumed = false;
        }
        if (enrollment.Attach && !hasProfile) {
            throw new MissingDatasetFilesException();
        }
        if (hasProfile && !resumed && !hasRelations || !enrollment.Attach && !request.AllowSchemaChanges ||
            enrollment.Attach && !hasLifecycle || enrollment.CompletedDataset.HasValue && !hasLifecycle) {
            throw new InvalidOperationException("The selected database cannot be initialized or attached.");
        }
        configuration["Database:ConnectionString"] = null;
        configuration["Database:Provider"] = null;
        if (enrollment.Attach) {
            var existing = await InstalledDatabaseProfile.InspectAsync(configuration, builder.Environment, token);
            RequireTarget(existing);
            await InstalledProductInspection.ReadAsync(configuration, builder.Environment, existing, true, token);
        }
        if (!resumed) {
            files.EnsureDirectory(root, root, true);
            files.WriteText(root, enrollmentPath, JsonSerializer.Serialize(enrollment, ProductProtocol.Json),
                DurableFileWriteOptions.CreateNew with { RequirePrivateUnixMode = true });
        }
        await using var app = BuildServices(builder);
        await using var scope = app.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        if (!hasProfile) {
            var saved = await services.GetRequiredService<IDatabaseProfileService>().SaveAsync(new DatabaseProfileEditorModel {
                Id = request.InstanceId, DisplayName = "Installed CanDoItAll", WorkspaceRoot = workspace,
                PostgresHost = pg.Host, PostgresPort = pg.Port, PostgresDatabaseName = pg.Database,
                PostgresUsername = pg.Username, PostgresPassword = pg.Password ?? "", PostgresSslMode = pg.SslMode
            }, token);
            if (saved.IsFailure) {
                throw new InvalidOperationException("The database profile owner rejected the new profile.");
            }
        }
        var selection = await InstalledDatabaseProfile.InspectAsync(configuration, builder.Environment, token);
        RequireTarget(selection);
        if (enrollment.CompletedDataset is { } completed) {
            var previous = await InstalledProductInspection.ReadAsync(configuration, builder.Environment, selection, true, token);
            return previous.DatasetNamespace == completed ? previous :
                throw new InvalidOperationException("The previous enrollment no longer identifies this dataset.");
        }
        WorkspaceStarterContent.EnableExplicitImports(workspace, files);
        var coordinator = services.GetRequiredService<DatasetActivationCoordinator>();
        if (resumed && hasLifecycle && !enrollment.Attach) {
            DatasetActivationFileObservation? observation;
            try {
                observation = await services.GetRequiredService<DatasetActivationService>().ObserveExistingRecordAsync(request.InstanceId, token);
            } catch (IOException ex) when (ex is FileNotFoundException or DirectoryNotFoundException) {
                observation = null;
            }
            if (observation?.Record.State == DatasetActivationFileState.Prepared) {
                if (observation.Record.Plan.Kind != DatasetActivationKind.Bootstrap) {
                    throw new InvalidOperationException("The pending dataset activation is owned by a different operation.");
                }
                await coordinator.ResumeAsync(selection.Profile, token);
            }
        }
        if (enrollment.Attach) {
            await coordinator.VerifyExistingAsync(selection.Profile, token);
        } else {
            await PrepareAsync(services, selection.Profile, token);
        }
        var result = await InstalledProductInspection.ReadAsync(configuration, builder.Environment, selection, true, token);
        files.WriteText(root, enrollmentPath, JsonSerializer.Serialize(enrollment with { CompletedDataset = result.DatasetNamespace }, ProductProtocol.Json),
            DurableFileWriteOptions.Private);
        return result;

        void RequireTarget(InstalledDatabaseProfile selection) {
            var persisted = new NpgsqlConnectionStringBuilder(selection.Profile.ConnectionString);
            if (selection.Profile.Profile.Id != request.InstanceId || persisted.Host != pg.Host || persisted.Port != pg.Port ||
                persisted.Database != pg.Database || persisted.Username != pg.Username || persisted.SslMode != pg.SslMode ||
                !string.Equals(Path.GetFullPath(workspace), Path.GetFullPath(selection.Profile.Profile.Storage.WorkspaceRoot), StringComparison.Ordinal)) {
                throw new InvalidOperationException("The saved profile does not bind the reviewed database and workspace.");
            }
        }
    }
}
