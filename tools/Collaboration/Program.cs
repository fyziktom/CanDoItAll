using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Voice;
using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Modules.Workspace.ApiAccess;
using CanDoItAll.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace CanDoItAll.Tools.Collaboration;

internal static class Program {
    private const int MissingHost = 3;
    private const string Address = "https://127.0.0.1:5242";
    private static readonly string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "CanDoItAll", "ManualTesting", "conversations");
    private static readonly string ProcessFile = Path.Combine(Root, "host.json");
    private static readonly string LoginFile = Path.Combine(Root, "accounts.json");
    private static readonly string SeedFile = Path.Combine(Root, "seeded.json");
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private sealed record Host(int Id, long StartedUtc);
    private sealed record Logins(string Admin, string Alice, string Boris, string Observer);
    private sealed record Seed(Guid Project, Guid Summary, Guid CloudAgent, Guid LocalAgent);

    private static async Task<int> Main(string[] args) {
        var phase = "validating the dedicated profile";
        if (!OperatingSystem.IsWindows() || args is not ["start" or "stop" or "check", var web] ||
            !Path.IsPathFullyQualified(web) || Path.GetFileName(web) != "CanDoItAll.Web.exe") {
            Console.Error.WriteLine("Use Start-SharedConversations.ps1 on Windows.");
            return 2;
        }
        try {
            var instance = Guid.Parse(File.ReadAllText(Path.Combine(Root, "owner.id")));
            using var existing = ExistingHost(web);
            if (args[0] == "check" && existing is null) {
                return MissingHost;
            }
            if (args[0] == "stop") {
                if (existing is not null) {
                    await StopAsync(existing);
                }
                return 0;
            }
            var initial = !File.Exists(SeedFile);
            if (initial && string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(SharedConversationScenario.KeyVariable))) {
                Console.Error.WriteLine("Set OPENAI_API_KEY when provisioning a new workspace.");
                return 1;
            }
            var pg = new NpgsqlConnectionStringBuilder {
                Host = IPAddress.Loopback.ToString(), Port = 55442, Database = "conversations", Username = "conversation_host",
                Password = File.ReadAllText(Path.Combine(Root, "postgres-password")), Timeout = 8, CommandTimeout = 90,
                IncludeErrorDetail = false
            };
            var profile = new TestDatabaseProfile("shared-conversations", Root, Root, TestDatabaseProviderKind.PostgreSql,
                pg.ConnectionString, Path.Combine(Root, "workspace"), Path.Combine(Root, "manager"));
            var profileId = DatabaseProfileControlPlaneService.GetConfiguredPostgreSqlProfileId(pg);
            var certificatePath = Path.Combine(Root, "local.pfx");
            phase = "reading private sign-in details and local certificate";
            if (!initial && (!File.Exists(certificatePath) || !File.Exists(LoginFile) || !File.Exists(Path.Combine(Root, "signing-key")))) {
                throw new InvalidDataException();
            }
            if (!File.Exists(LoginFile)) {
                Write(LoginFile, new Logins(Secret(), Secret(), Secret(), Secret()));
            }
            var accounts = Read<Logins>(LoginFile);
            var markdown = Path.Combine(Root, "accounts.md");
            if (!File.Exists(markdown)) {
                using var file = new FileStream(markdown, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                using var writer = new StreamWriter(file);
                writer.WriteLine($"""
                    # Shared Conversations

                    [Open Conversations]({Address}/conversations)

                    Use separate browser profiles for Alice and Boris. Keep this file private.

                    | Account | Password |
                    | --- | --- |
                    | `alice` | `{accounts.Alice}` |
                    | `boris` | `{accounts.Boris}` |
                    | `observer` | `{accounts.Observer}` |
                    | `admin` | `{accounts.Admin}` |
                    """);
            }
            using var certificate = LocalCertificate(certificatePath);
            var settings = Configuration(instance, profileId, certificatePath, accounts.Admin);
            var scanner = Path.Combine(Root, "scanner-port");
            if (File.Exists(scanner)) {
                settings["WebHost:Collaboration:Transfers:LocalClamAvPort"] = File.ReadAllText(scanner).Trim();
            }
            var pin = certificate.GetCertHashString(HashAlgorithmName.SHA256);
            using var http = new HttpClient(new HttpClientHandler {
                AllowAutoRedirect = false, UseProxy = false,
                ServerCertificateCustomValidationCallback = (_, presented, _, _) => presented?.GetCertHashString(HashAlgorithmName.SHA256) == pin
            }) { BaseAddress = new(Address), Timeout = TimeSpan.FromSeconds(35) };

            phase = "starting the loopback HTTPS host";
            using var started = existing is null ? Start(web, profile, settings) : null;
            var host = existing ?? started!;
            try {
                await WaitForHostAsync(http, host);
                var voiceMarker = Path.Combine(Root, "voice-initialized.json");
                if (initial || started is not null && !File.Exists(voiceMarker)) {
                    phase = "opening the isolated profile";
                    await using var owner = await TestApplicationBootstrap.BuildServiceProviderAsync(profile,
                        "CanDoItAll.SharedConversationHost", TestSchemaBootstrapModules.Full, settings);
                    await using var scope = owner.CreateAsyncScope();
                    if (initial) {
                        phase = "creating ordinary shared accounts";
                        var editors = await CreateAccountsAsync(http, accounts);
                        phase = "preparing the project, agents and Simple Chat";
                        var data = await SharedConversationScenario.CreateAsync(scope.ServiceProvider, editors, enableVoice: true);
                        phase = "granting access to both assigned agents";
                        var users = scope.ServiceProvider.GetRequiredService<IApiUserStore>();
                        await users.EnsureAuthorityFormatAsync();
                        foreach (var editor in editors) {
                            await AssignAsync(users, profileId, editor, data);
                        }
                        Write(SeedFile, new Seed(data.Project.Id, data.SummaryDefinition, data.CloudAgent, data.LocalAgent));
                    }
                    phase = "checking the shared workspace voice defaults";
                    await ConfigureVoiceAsync(scope.ServiceProvider, Read<Seed>(SeedFile));
                    Write(voiceMarker, instance);
                }
                Console.WriteLine($"Shared conversations ready at {Address}/conversations");
                Console.WriteLine($"Private local logins: {markdown}");
                Console.WriteLine($"Dedicated process: {host.Id}. PostgreSQL and workspace are retained after stop.");
                return 0;
            } catch {
                if (started is not null) {
                    await StopAsync(started);
                }
                throw;
            }
        } catch (Exception error) {
            var cause = error.GetBaseException();
            var code = cause switch {
                HttpRequestException http => http.StatusCode?.ToString(),
                PostgresException pg => pg.SqlState,
                _ => null
            };
            Console.Error.WriteLine($"Shared host failed while {phase} ({cause.GetType().Name} {code}). Existing data has been retained.");
            return 1;
        }
    }

    private static async Task ConfigureVoiceAsync(IServiceProvider services, Seed seed) {
        var voice = services.GetRequiredService<IAgentVoiceService>();
        var settings = await voice.GetSettingsAsync();
        var microphone = settings.SpeechToText;
        var speech = settings.TextToSpeech;
        var addInput = settings.MicrophoneMode == AgentVoiceMicrophoneMode.AfterStop && !microphone.IsEnabled &&
            microphone.ProviderProfileId is null && microphone.DriverKind == AgentVoiceDriverKind.OpenAi;
        var addOutput = !speech.IsEnabled && speech.ProviderProfileId is null && speech.DriverKind == AgentVoiceDriverKind.OpenAi;
        if (!addInput && !addOutput) {
            return;
        }
        var catalog = services.GetRequiredService<IAgentFrameworkWorkspaceService>();
        var agent = (await catalog.ListAgentsAsync(includeTemplates: false)).SingleOrDefault(item => item.Id == seed.CloudAgent);
        if (agent?.ProviderProfileId is not { } providerId || !(await catalog.ListProvidersAsync()).Any(profile =>
                profile.Id == providerId && profile.Kind == ProviderKind.OpenAi && profile.IsEnabled &&
                profile.BaseUrl == "https://api.openai.com/v1" && profile.Name == SharedConversationScenario.CloudProviderName)) {
            Console.WriteLine("No matching demo voice provider. Configure voice in workspace settings.");
            return;
        }
        if (addInput) {
            microphone.ProviderProfileId = providerId;
            microphone.IsEnabled = true;
        }
        if (addOutput) {
            speech.ProviderProfileId = providerId;
            speech.IsEnabled = true;
        }
        await voice.SaveSettingsAsync(settings);
        Console.WriteLine("Missing workspace voice routes now use the demo OpenAI provider. Voice requests may incur charges.");
    }

    private static Dictionary<string, string?> Configuration(Guid instance, Guid profile, string certificate, string password) {
        var signing = Path.Combine(Root, "signing-key");
        if (!File.Exists(signing)) {
            File.WriteAllText(signing, Secret());
        }
        return new() {
            [$"{WorkspaceHostingOptions.SectionName}:Mode"] = nameof(WorkspaceHostingMode.Shared),
            [$"{WorkspaceHostingOptions.SectionName}:InstanceId"] = instance.ToString("D"),
            [$"{WorkspaceHostingOptions.SectionName}:ProfileId"] = profile.ToString("D"),
            ["Api:Enabled"] = "true",
            ["Api:Authorization:Enabled"] = "true",
            ["Api:Authorization:SigningKey"] = File.ReadAllText(signing),
            ["Api:UserAuthentication:Enabled"] = "true",
            ["Api:UserAuthentication:AllowLoopbackHttp"] = "false",
            ["Api:AccessManagement:Enabled"] = "true",
            ["Api:BootstrapAdmin:PasswordHash"] = new ApiPasswordService().Hash(password),
            ["Api:Authorization:DefaultTokenLifetimeMinutes"] = "480",
            ["Api:Authorization:MaxTokenLifetimeMinutes"] = "1440",
            ["WebHost:AllowedOrigins:0"] = Address,
            ["Logging:Console:LogLevel:Default"] = "Warning",
            ["SecretVault:Provider"] = "Auto",
            ["SecretVault:AllowInsecureDevelopmentProviders"] = "false",
            ["DataProtection:KeyProtection:Provider"] = "Certificate",
            ["DataProtection:KeyProtection:CertificatePath"] = certificate,
            ["Kestrel:Certificates:Default:Path"] = certificate,
            ["DevelopmentManager:TuningModeEnabled"] = "false",
            ["Workbench:RuntimePresentation:EnableWindowsTerminal"] = "false",
            ["ControlPlane:StateRootPath"] = Path.Combine(Root, "state"),
            ["ControlPlane:LogsRootPath"] = Path.Combine(Root, "logs"),
            ["ControlPlane:RuntimeTemporaryRootPath"] = Path.Combine(Root, "runtime")
        };
    }

    private static Process Start(string web, TestDatabaseProfile profile, Dictionary<string, string?> settings) {
        var webRoot = new FileInfo(web).Directory!.Parent!.Parent!.Parent!.FullName;
        var info = new ProcessStartInfo(web) { WorkingDirectory = webRoot, UseShellExecute = false, CreateNoWindow = true };
        info.Environment.Remove(SharedConversationScenario.KeyVariable);
        foreach (var key in info.Environment.Keys.Where(key =>
                     key.StartsWith("Kestrel__", StringComparison.OrdinalIgnoreCase) ||
                     key.StartsWith("ASPNETCORE_", StringComparison.OrdinalIgnoreCase) ||
                     key.StartsWith("Database__", StringComparison.OrdinalIgnoreCase) ||
                     key.StartsWith("ControlPlane__", StringComparison.OrdinalIgnoreCase) ||
                     key.StartsWith("WebHost__", StringComparison.OrdinalIgnoreCase) ||
                     key.StartsWith("Api__", StringComparison.OrdinalIgnoreCase)).ToArray()) {
            info.Environment.Remove(key);
        }
        info.Environment["DOTNET_ENVIRONMENT"] = "Production";
        info.Environment["ASPNETCORE_ENVIRONMENT"] = "Production";
        info.Environment["ASPNETCORE_URLS"] = Address;
        foreach (var setting in profile.CreateEnvironmentVariables(settings)) {
            info.Environment[setting.Key] = setting.Value;
        }
        var process = Process.Start(info) ?? throw new InvalidOperationException();
        try {
            Write(ProcessFile, new Host(process.Id, process.StartTime.ToUniversalTime().Ticks));
            return process;
        } catch {
            if (!process.HasExited) {
                process.Kill();
            }
            process.Dispose();
            throw;
        }
    }

    private static Process? ExistingHost(string web) {
        if (!File.Exists(ProcessFile)) {
            return null;
        }
        var record = Read<Host>(ProcessFile);
        Process process;
        try {
            process = Process.GetProcessById(record.Id);
        } catch (ArgumentException) {
            File.Delete(ProcessFile);
            return null;
        }
        if (process.StartTime.ToUniversalTime().Ticks != record.StartedUtc) {
            process.Dispose();
            File.Delete(ProcessFile);
            return null;
        }
        if (!string.Equals(process.MainModule?.FileName, web, StringComparison.OrdinalIgnoreCase)) {
            process.Dispose();
            throw new InvalidDataException();
        }
        return process;
    }

    private static async Task StopAsync(Process process) {
        if (!process.HasExited) {
            process.Kill();
            await process.WaitForExitAsync();
        }
        File.Delete(ProcessFile);
    }

    private static async Task WaitForHostAsync(HttpClient client, Process host) {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(4));
        while (!host.HasExited) {
            try {
                using var response = await client.GetAsync("/health", timeout.Token);
                if (response.IsSuccessStatusCode && !host.HasExited) {
                    return;
                }
            } catch (HttpRequestException error) when (error.InnerException is System.Net.Sockets.SocketException) {
                // Kestrel starts listening only after the profile migration has completed.
            }
            await Task.Delay(500, timeout.Token);
        }
        throw new InvalidOperationException();
    }

    private static async Task<List<Guid>> CreateAccountsAsync(HttpClient client, Logins accounts) {
        using var login = await client.PostAsJsonAsync("/api/access/login", new ApiLoginRequest("admin", accounts.Admin));
        login.EnsureSuccessStatusCode();
        var bearer = await login.Content.ReadFromJsonAsync<ApiLoginResult>() ?? throw new InvalidDataException();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bearer.Token);
        using var response = await client.GetAsync("/api/access/users");
        response.EnsureSuccessStatusCode();
        var existing = await response.Content.ReadFromJsonAsync<ApiUserPage>() ?? throw new InvalidDataException();
        var editors = new List<Guid>();
        foreach (var account in new[] {
            new ApiUserCreateRequest("alice", "Alice Novak", accounts.Alice, true, SharedConversationScenario.EditorScopes),
            new ApiUserCreateRequest("boris", "Boris Kral", accounts.Boris, true, SharedConversationScenario.EditorScopes),
            new ApiUserCreateRequest("observer", "Eva Observer", accounts.Observer, true, [])
        }) {
            var user = existing.Items.SingleOrDefault(row => row.UserName == account.UserName);
            if (user is null) {
                using var created = await client.PostAsJsonAsync("/api/access/users", account);
                created.EnsureSuccessStatusCode();
                user = await created.Content.ReadFromJsonAsync<ApiUserDetails>() ?? throw new InvalidDataException();
            } else {
                using var check = await client.PostAsJsonAsync("/api/access/login", new ApiLoginRequest(account.UserName, account.Password));
                check.EnsureSuccessStatusCode();
                if ((await check.Content.ReadFromJsonAsync<ApiLoginResult>())?.UserId != user.Id ||
                    !account.Scopes.ToHashSet(StringComparer.Ordinal).SetEquals(user.Scopes)) {
                    throw new InvalidDataException();
                }
            }
            if (account.Scopes.Count > 0) {
                editors.Add(user.Id);
            }
        }
        client.DefaultRequestHeaders.Authorization = null;
        return editors;
    }

    private static async Task AssignAsync(IApiUserStore users, Guid profile, Guid account, SharedConversationScenario data) {
        var snapshot = await users.ReadSnapshotAsync();
        var person = snapshot.Users.Single(row => row.Id == account && row.CanSignIn);
        var grants = person.ResourceGrants.ToList();
        var available = AccountResourceAccess.ModuleRights(person.AllowedScopes, AccountResourceKind.Agent);
        foreach (var agent in new[] { data.CloudAgent, data.LocalAgent }) {
            var request = new AccountResourceGrant(profile, AccountResourceKind.Agent, agent, AccountResourceRights.Read | AccountResourceRights.Execute);
            if (grants.Contains(request)) {
                continue;
            }
            var grant = AccountResourceAccess.ChangeGrant(request, null, ResourceGrantOperation.Add, available, null, enableWorkspace: false);
            if (grant != request) {
                throw new UnauthorizedAccessException();
            }
            grants.Add(grant);
        }
        if (grants.Count != person.ResourceGrants.Count) {
            var next = person with {
                ResourceGrants = grants, UpdatedAtUtc = DateTimeOffset.UtcNow, Version = checked(person.Version + 1),
                AuthenticationRevision = checked(person.AuthenticationRevision + 1)
            };
            await ((IAccountGrantStore)users).SaveGrantsAsync(next, person.Version, snapshot.Generation, CancellationToken.None);
        }
    }

    private static X509Certificate2 LocalCertificate(string path) {
        if (!File.Exists(path)) {
            using var key = RSA.Create(3072);
            var request = new CertificateRequest("CN=localhost", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            var names = new SubjectAlternativeNameBuilder();
            names.AddDnsName("localhost");
            names.AddIpAddress(IPAddress.Loopback);
            request.CertificateExtensions.Add(names.Build());
            using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddYears(2));
            File.WriteAllBytes(path, certificate.Export(X509ContentType.Pfx));
        }
        return X509CertificateLoader.LoadPkcs12FromFile(path, null);
    }

    private static string Secret() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

    private static T Read<T>(string path) where T : class =>
        JsonSerializer.Deserialize<T>(File.ReadAllText(path), Json) ?? throw new InvalidDataException();

    private static void Write<T>(string path, T data) {
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        JsonSerializer.Serialize(stream, data, Json);
    }
}
