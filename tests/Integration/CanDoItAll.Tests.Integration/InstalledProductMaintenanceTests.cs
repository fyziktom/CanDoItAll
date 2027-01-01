using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Npgsql;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Persistence;
using CanDoItAll.AgentFramework.Usage;
using CanDoItAll.Infrastructure;
using CanDoItAll.Installer.Contracts;
using CanDoItAll.Tests.Support;

namespace CanDoItAll.Tests.Integration;

[Trait("Category", "HostPlatform")]
public sealed class InstalledProductMaintenanceTests {
    [Fact]
    public async Task Explicit_empty_and_selected_teams_survive_catalog_reopen_without_seeded_history_or_edit_loss() {
        await using var environment = CanDoItAllTestEnvironment.Create("installed-team-policy");
        var root = environment.CreateInMemoryProfile("managed").WorkspaceRootPath;
        WorkspaceStarterContent.EnableExplicitImports(root, new DurableFileWriter(new PhysicalFileSystemPathPolicyFactory()));
        var workspace = new FileSandboxWorkspaceStore(root);
        var empty = await workspace.LoadAsync();
        Assert.Empty(empty.Agents);
        Assert.Empty(empty.AgentTeams);
        Assert.Empty(empty.ChatSessions);
        Assert.Empty(empty.Memory);
        Assert.Empty(empty.ExecutionLog);
        Assert.Empty(empty.Metrics);
        await Assert.ThrowsAsync<ArgumentException>(() => WorkspaceStarterContent.ImportAsync(workspace, ["dotnet-delivery"], null, string.Empty));
        var firstProvider = Guid.NewGuid();
        var nextProvider = Guid.NewGuid();
        var cloud = new ProviderProfile(firstProvider, "Cloud", ProviderKind.OpenAi, "https://example.invalid/v1", "", "gpt-4o-mini",
            ProviderTransportKind.Responses, true, true, false, true, false, "{}", "", "Unknown", null, ["gpt-4o-mini"]);
        await workspace.UpdateCatalogAsync(catalog => catalog with {
            Providers = [cloud, cloud with { Id = nextProvider, Name = "Local", Kind = ProviderKind.Ollama, BaseUrl = "http://127.0.0.1:11434",
                DefaultModel = "llama3.2:3b", Transport = ProviderTransportKind.ChatCompletions, SuggestedModels = ["llama3.2:3b"] }]
        });
        await WorkspaceStarterContent.ImportAsync(workspace, ["dotnet-delivery"], firstProvider, "gpt-4o-mini");
        var selected = await workspace.LoadCatalogAsync();
        var team = Assert.Single(selected.AgentTeams);
        var receipt = Assert.Single(selected.StarterTeamImports!);
        Assert.Equal("dotnet-delivery", receipt.TeamKey);
        Assert.NotEmpty(team.AgentIds);
        Assert.All(selected.Agents, agent => {
            Assert.Contains(agent.Id, team.AgentIds);
            Assert.True(agent.IsTemplate);
            Assert.Equal(AgentLifecycleStatus.Draft, agent.Status);
            Assert.False(agent.Permissions.CanUseTools);
            Assert.Equal(firstProvider, agent.ProviderProfileId);
            Assert.Equal("gpt-4o-mini", agent.Model);
        });
        Guid original = team.AgentIds[0];
        Guid edited = team.AgentIds[1];
        Guid removed = team.AgentIds[2];
        await workspace.UpdateCatalogAsync(catalog => catalog with {
            AgentTeams = [team with { Name = "My team", AgentIds = [original, edited] }],
            StarterTeamImports = [receipt with { ProviderId = null, Model = "" }],
            Agents = catalog.Agents.Select(agent => agent.Id == edited ? agent with { Model = "my-model" } :
                agent with { ProviderProfileId = null, Model = "", Instructions = "My instructions" }).ToArray()
        });
        var reopened = new FileSandboxWorkspaceStore(root);
        await WorkspaceStarterContent.ImportAsync(reopened, ["dotnet-delivery"], nextProvider, "llama3.2:3b");
        await WorkspaceStarterContent.ImportAsync(reopened, ["dotnet-delivery"], firstProvider, "gpt-4o-mini");
        var retained = await reopened.LoadAsync();
        var rebound = retained.Agents.Single(agent => agent.Id == original);
        Assert.Equal("My instructions", rebound.Instructions);
        Assert.Equal(nextProvider, rebound.ProviderProfileId);
        Assert.Equal("llama3.2:3b", rebound.Model);
        Assert.Equal("my-model", retained.Agents.Single(agent => agent.Id == edited).Model);
        Assert.Null(retained.Agents.Single(agent => agent.Id == removed).ProviderProfileId);
        Assert.Equal("My team", Assert.Single(retained.AgentTeams).Name);
        Assert.Equal([original, edited], retained.AgentTeams[0].AgentIds);
        Assert.Empty(retained.ExecutionRuns);
        Assert.Single(retained.StarterTeamImports!);
        var anotherScope = await new FileSandboxWorkspaceStore(root, WorkspaceScopeDescriptor.Organization(Guid.NewGuid().ToString("N"))).LoadAsync();
        Assert.Empty(anotherScope.Agents);
        Assert.Empty(anotherScope.ChatSessions);
    }

    [Fact]
    [Trait("Category", "LiveProcess")]
    public async Task Bridge_prepares_only_a_reviewed_database_and_reactivates_the_exact_previous_namespace() {
        await using var environment = CanDoItAllTestEnvironment.Create("installed-product-bridge");
        var profile = environment.CreatePostgreSqlProfile("bridge");
        var instance = Guid.NewGuid();
        var gate = Path.Combine(environment.RootPath, "admission.json");
        await File.WriteAllTextAsync(gate, JsonSerializer.Serialize(new ProductAdmission(instance, "test", false), ProductProtocol.Json));
        ProductMaintenanceRequest New(ProductMaintenanceAction action) => new(ProductProtocol.Version, action, instance, Guid.NewGuid());
        var initialize = New(ProductMaintenanceAction.Initialize);
        Assert.False((await RunAsync(initialize with { AllowSchemaChanges = false }, includeConnection: true)).Succeeded);
        Assert.False(File.Exists(Path.Combine(environment.ControlPlaneRootPath, "database-profiles", "catalog.json")));
        var initialized = await RunAsync(initialize, includeConnection: true);
        Assert.True(initialized.Succeeded, initialized.Code);
        Assert.Equal(instance, initialized.ProfileId);
        Assert.Equal(1, initialized.ProfileCount);
        Assert.NotNull(initialized.DatasetNamespace);
        var unmatched = await RunAsync(initialize with { OperationId = Guid.NewGuid(), AllowSchemaChanges = false }, true, unrelatedWorkspace: true);
        Assert.False(unmatched.Succeeded);
        Assert.Equal("existing-dataset-needs-original-files", unmatched.Code);
        Assert.False(Directory.Exists(Path.Combine(environment.RootPath, "new-control-plane")));
        Assert.False(Directory.Exists(Path.Combine(environment.RootPath, "new-workspace")));
        var replay = await RunAsync(initialize, includeConnection: true);
        Assert.True(replay.Succeeded, replay.Code);
        Assert.Equal(initialized.DatasetNamespace, replay.DatasetNamespace);
        var inspect = await RunAsync(New(ProductMaintenanceAction.Inspect));
        Assert.True(inspect.Succeeded, inspect.Code);
        Assert.Equal(initialized.ProfileFingerprint, inspect.ProfileFingerprint);
        var setup = new ProductOnboarding("Test workspace", "EUR", "de-DE", "Markdown", []);
        var apply = New(ProductMaintenanceAction.ApplyOnboarding) with {
            Onboarding = setup, ExpectedProfileId = instance, ExpectedProfileFingerprint = inspect.ProfileFingerprint,
            ExpectedDatasetNamespace = inspect.DatasetNamespace
        };
        Assert.False((await RunAsync(apply with { Onboarding = setup with { TeamKeys = ["business-and-research"] } })).Succeeded);
        var applied = await RunAsync(apply);
        Assert.True(applied.Succeeded, applied.Code);
        Assert.True((await RunAsync(apply)).Succeeded);
        Assert.False((await RunAsync(apply with { Onboarding = setup with { WorkspaceName = "Changed replay" } })).Succeeded);
        var store = new FileSandboxWorkspaceStore(profile.WorkspaceRootPath, WorkspaceScopeDescriptor.Organization(instance.ToString("N")));
        Assert.Empty((await store.LoadCatalogAsync()).Agents);
        var now = DateTimeOffset.UtcNow;
        var usage = await store.LoadProviderUsageWindowAsync(new(now.AddDays(-7), now));
        Assert.Equal(ProviderUsageSourceState.Complete, usage.State);
        Assert.Empty(usage.Evidence.ProviderUsageObservations);
        string apiPassword = Convert.ToHexString(RandomNumberGenerator.GetBytes(20));
        string providerKey = Convert.ToHexString(RandomNumberGenerator.GetBytes(20));
        await using var catalogHost = await StartCatalogAsync(providerKey);
        var endpoint = new Uri(catalogHost.Urls.Single());
        Assert.Equal([OpenAiModelIds.Gpt62Sol, OpenAiModelIds.Gpt63Astra],
            await ProductModelCatalog.DiscoverAsync(ProductProviderKind.OpenAi, endpoint, providerKey));
        var listed = await ProductModelCatalog.RequireAvailableAsync(
            new(ProductProviderKind.OpenAi, "Catalog", endpoint, OpenAiModelIds.Gpt63Astra), providerKey, CancellationToken.None);
        Assert.Contains("gpt-image-2", listed);
        await Assert.ThrowsAsync<InvalidOperationException>(() => ProductModelCatalog.RequireAvailableAsync(
            new(ProductProviderKind.OpenAi, "Unavailable", endpoint, OpenAiModelIds.Gpt6Luna), providerKey, CancellationToken.None));
        Assert.Equal(["llama3.2:3b"], await ProductModelCatalog.DiscoverAsync(ProductProviderKind.Ollama, endpoint, null));
        var local = new ProductProvider(ProductProviderKind.Ollama, "Local Ollama", endpoint, "llama3.2:3b");
        var providerOnly = await RunAsync(apply with {
            OperationId = Guid.NewGuid(), Onboarding = setup with {
                Provider = local with { Name = "Standalone Ollama" }, UpdateWorkspaceSettings = false
            }
        });
        Assert.True(providerOnly.Succeeded, providerOnly.Code);
        Assert.Empty((await store.LoadCatalogAsync()).Agents);
        var provider = new ProductProvider(ProductProviderKind.OpenAi, "Test account", endpoint, "gpt-4o-mini");
        var configured = apply with {
            OperationId = Guid.NewGuid(), Onboarding = setup with {
                Provider = provider, TeamKeys = ["business-and-research"], ApiAccess = new("fixture-admin", true), UpdateWorkspaceSettings = false,
                CurrencyCode = "USD", CurrencyCultureName = "en-US", WorkspaceName = "Ignored wizard defaults"
            },
            ProviderApiKey = providerKey, ApiAdminPassword = apiPassword, IpfsEndpoint = endpoint.AbsoluteUri
        };
        var authorized = await RunAsync(configured);
        Assert.True(authorized.Succeeded, authorized.Code);
        var selected = await store.LoadCatalogAsync();
        var first = Assert.Single(selected.StarterTeamImports!);
        Assert.Equal("business-and-research", first.TeamKey);
        Assert.NotNull(first.ProviderId);
        Assert.All(selected.Agents, agent => {
            Assert.Equal(first.ProviderId, agent.ProviderProfileId);
            Assert.Equal(provider.Model, agent.Model);
        });
        Assert.True(authorized.ApiAccountsConfigured);
        Assert.True(authorized.HasRemoteStorage);
        if (OperatingSystem.IsWindows()) {
            Assert.False(authorized.RequiresExternalBackup);
            string payload = Assert.Single(authorized.ReferencedSecretFiles!);
            Assert.StartsWith(profile.SecretVaultRootPath, payload, StringComparison.OrdinalIgnoreCase);
            Assert.True(File.Exists(payload));
        }
        var apiFile = Path.Combine(environment.ControlPlaneRootPath, "installer-api.json");
        string protectedEnvelope = await File.ReadAllTextAsync(apiFile);
        Assert.DoesNotContain(apiPassword, protectedEnvelope, StringComparison.Ordinal);
        Assert.DoesNotContain("fixture-admin", protectedEnvelope, StringComparison.Ordinal);
        var repeated = await RunAsync(configured with { ProviderApiKey = null, ApiAdminPassword = null });
        Assert.True(repeated.Succeeded, repeated.Code);
        Assert.Equal(protectedEnvelope, await File.ReadAllTextAsync(apiFile));
        await using (var connection = new NpgsqlConnection(profile.ConnectionString)) {
            await connection.OpenAsync();
            await using var evidence = new NpgsqlCommand("""
                SELECT p."DefaultModel", w."CurrencyCode", w."DefaultPromptOutputFormat", s."EncryptedPayload",
                    c."IsReadOnly", c."EndpointOrRoot"
                FROM "Workspace_Settings" w JOIN "Workspace_ProviderProfiles" p ON w."DefaultProviderProfileId"=p."Id"
                JOIN "Security_SecretRecords" s ON s."Id"=p."ApiKeySecretId"
                CROSS JOIN "Storage_Catalog" c WHERE w."IsCurrent" AND c."Name"='CanDoItAll.IPFS'
                """, connection);
            await using var reader = await evidence.ExecuteReaderAsync();
            Assert.True(await reader.ReadAsync());
            Assert.Equal(provider.Model, reader.GetString(0));
            Assert.Equal("EUR", reader.GetString(1));
            Assert.Equal("Markdown", reader.GetString(2));
            Assert.DoesNotContain(providerKey, reader.GetString(3), StringComparison.Ordinal);
            Assert.True(reader.GetBoolean(4));
            Assert.Equal(endpoint.AbsoluteUri.TrimEnd('/'), reader.GetString(5));
            Assert.False(await reader.ReadAsync());
        }
        var ollama = apply with {
            OperationId = Guid.NewGuid(), Onboarding = setup with {
                Provider = local, TeamKeys = ["dotnet-delivery"], UpdateWorkspaceSettings = false
            }
        };
        var embedded = await RunAsync(ollama with {
            OperationId = Guid.NewGuid(), Onboarding = ollama.Onboarding! with { Provider = local with { Model = "nomic-embed-text:latest" } }
        });
        Assert.False(embedded.Succeeded);
        Assert.Single((await store.LoadCatalogAsync()).AgentTeams);
        var withLocal = await RunAsync(ollama);
        Assert.True(withLocal.Succeeded, withLocal.Code);
        var both = await store.LoadCatalogAsync();
        var second = Assert.Single(both.StarterTeamImports!, item => item.TeamKey == "dotnet-delivery");
        Assert.NotNull(second.ProviderId);
        Assert.NotEqual(first.ProviderId, second.ProviderId);
        Assert.Equal(local.Model, second.Model);
        Assert.Equal(2, both.AgentTeams.Count);
        Assert.Contains(both.Agents, agent => agent.ProviderProfileId == second.ProviderId && agent.Model == local.Model);
        Assert.Equal(first, Assert.Single(both.StarterTeamImports!, item => item.TeamKey == first.TeamKey));
        await VerifyManagedLoginAsync();
        var rotation = New(ProductMaintenanceAction.Reactivate) with {
            ExpectedProfileId = instance, ExpectedProfileFingerprint = inspect.ProfileFingerprint, ExpectedDatasetNamespace = inspect.DatasetNamespace
        };
        Assert.False((await RunAsync(rotation with { ExpectedDatasetNamespace = Guid.NewGuid() })).Succeeded);
        var rotated = await RunAsync(rotation);
        Assert.True(rotated.Succeeded, rotated.Code);
        Assert.NotEqual(inspect.DatasetNamespace, rotated.DatasetNamespace);
        Assert.Equal(rotated.DatasetNamespace, (await RunAsync(rotation)).DatasetNamespace);
        Assert.False((await RunAsync(apply)).Succeeded);

        ProcessStartInfo Command(bool includeConnection) {
            var assembly = IntegrationTestPaths.ResolveProjectOutputAssembly(Path.Combine("App", "CanDoItAll.Web"), "CanDoItAll.Web.dll");
            var childInfo = new ProcessStartInfo("dotnet") {
                WorkingDirectory = environment.RootPath, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true
            };
            childInfo.ArgumentList.Add(assembly);
            foreach (var pair in profile.CreateEnvironmentVariables()) {
                childInfo.Environment[pair.Key] = pair.Value;
            }
            if (OperatingSystem.IsWindows()) {
                childInfo.Environment["SecretVault__Provider"] = "Dpapi";
                childInfo.Environment["DataProtection__KeyProtection__Provider"] = "Dpapi";
            }
            childInfo.Environment["ASPNETCORE_ENVIRONMENT"] = "Development";
            childInfo.Environment["DOTNET_ENVIRONMENT"] = "Development";
            childInfo.Environment["Database__Provider"] = includeConnection ? "PostgreSql" : "";
            childInfo.Environment["Database__ConnectionString"] = includeConnection ? profile.ConnectionString : "";
            childInfo.Environment["ControlPlane__StateRootPath"] = Path.Combine(environment.RootPath, "state");
            childInfo.Environment["CanDoItAllInstaller__AdmissionFile"] = gate;
            childInfo.Environment["CanDoItAllInstaller__InstanceId"] = instance.ToString("D");
            childInfo.Environment["CanDoItAllInstaller__Release"] = "test";
            return childInfo;
        }

        async Task VerifyManagedLoginAsync() {
            using var reserved = new TcpListener(IPAddress.Loopback, 0);
            reserved.Start();
            var address = new Uri($"http://127.0.0.1:{((IPEndPoint)reserved.LocalEndpoint).Port}");
            reserved.Stop();
            await File.WriteAllTextAsync(gate, JsonSerializer.Serialize(new ProductAdmission(instance, "test", true), ProductProtocol.Json));
            using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(2));
            var info = Command(false);
            info.Environment["ASPNETCORE_URLS"] = address.AbsoluteUri;
            info.Environment["CanDoItAllInstaller__ProfileId"] = instance.ToString("D");
            info.Environment["CanDoItAllInstaller__ProfileFingerprint"] = inspect.ProfileFingerprint;
            info.Environment["CanDoItAllInstaller__DatasetNamespace"] = inspect.DatasetNamespace!.Value.ToString("D");
            info.Environment["CanDoItAllInstaller__RequireApiAccess"] = "true";
            using var child = Process.Start(info)!;
            Task output = child.StandardOutput.BaseStream.CopyToAsync(Stream.Null);
            Task error = child.StandardError.BaseStream.CopyToAsync(Stream.Null);
            try {
                while (!File.Exists(gate + ".ready") && !child.HasExited) {
                    await Task.Delay(100, deadline.Token);
                }
                Assert.False(child.HasExited, "The managed host exited before admission was ready.");
                Assert.Equal(child.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), await File.ReadAllTextAsync(gate + ".ready"));
                using var client = new HttpClient { BaseAddress = address };
                using var forbidden = await client.GetAsync("/api/access/me", deadline.Token);
                Assert.Equal(HttpStatusCode.Unauthorized, forbidden.StatusCode);
                using var login = await client.PostAsJsonAsync("/api/access/login", new { userName = "fixture-admin", password = apiPassword }, deadline.Token);
                Assert.True(login.IsSuccessStatusCode, $"API login returned HTTP {(int)login.StatusCode}.");
                using var session = JsonDocument.Parse(await login.Content.ReadAsStringAsync(deadline.Token));
                Assert.True(session.RootElement.GetProperty("isAdministrator").GetBoolean());
                Assert.NotEmpty(session.RootElement.GetProperty("token").GetString()!);
                await File.WriteAllTextAsync(gate + ".stop", "test", deadline.Token);
                await child.WaitForExitAsync(deadline.Token);
                Assert.Equal(0, child.ExitCode);
            } finally {
                if (!child.HasExited) {
                    child.Kill(entireProcessTree: true);
                    await child.WaitForExitAsync();
                }
                await Task.WhenAll(output, error);
                File.Delete(gate + ".stop");
                await File.WriteAllTextAsync(gate, JsonSerializer.Serialize(new ProductAdmission(instance, "test", false), ProductProtocol.Json));
            }
        }

        async Task<ProductMaintenanceResult> RunAsync(ProductMaintenanceRequest request, bool includeConnection = false, bool unrelatedWorkspace = false) {
            var childInfo = Command(includeConnection);
            if (unrelatedWorkspace) {
                childInfo.Environment["ControlPlane__RootPath"] = Path.Combine(environment.RootPath, "new-control-plane");
                childInfo.Environment["Storage__WorkspaceRoot"] = Path.Combine(environment.RootPath, "new-workspace");
            }
            childInfo.ArgumentList.Add(ProductProtocol.Command);
            using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(3));
            using var child = Process.Start(childInfo) ?? throw new InvalidOperationException("Maintenance process did not start.");
            try {
                Task<string> output = child.StandardOutput.ReadToEndAsync(deadline.Token);
                Task<string> error = child.StandardError.ReadToEndAsync(deadline.Token);
                await child.StandardInput.WriteLineAsync(JsonSerializer.Serialize(request, ProductProtocol.Json));
                child.StandardInput.Close();
                await child.WaitForExitAsync(deadline.Token);
                var document = (await output).Trim().Split('\n')[^1];
                await error;
                var result = JsonSerializer.Deserialize<ProductMaintenanceResult>(document, ProductProtocol.Json)!;
                Assert.Equal(result.Succeeded ? 0 : 2, child.ExitCode);
                return result;
            } finally {
                if (!child.HasExited) {
                    child.Kill(entireProcessTree: true);
                    await child.WaitForExitAsync();
                }
            }
        }
    }

    private static async Task<WebApplication> StartCatalogAsync(string credential) {
        var server = WebApplication.CreateSlimBuilder();
        server.Logging.ClearProviders();
        server.WebHost.UseUrls("http://127.0.0.1:0");
        var app = server.Build();
        app.MapGet("/v1/models", (HttpContext request) => request.Request.Headers.Authorization == $"Bearer {credential}" ?
            Results.Json(new { data = new[] {
                new { id = OpenAiModelIds.GptImage2 }, new { id = "gpt-4o-mini" }, new { id = "gpt-4.1-mini" },
                new { id = OpenAiModelIds.Gpt62Sol }, new { id = OpenAiModelIds.Gpt63Astra }, new { id = "unknown" }
            } }) :
            Results.Unauthorized());
        app.MapGet("/api/tags", () => Results.Json(new { models = new[] { new { name = "llama3.2:3b" }, new { name = "nomic-embed-text:latest" } } }));
        app.MapPost("/api/show", (JsonElement request) => Results.Json(new {
            capabilities = new[] { request.GetProperty("model").GetString() == "llama3.2:3b" ? "completion" : "embedding" }
        }));
        await app.StartAsync();
        return app;
    }
}
