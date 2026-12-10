using System.Diagnostics;
using System.Net;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Xunit.Sdk;

namespace CanDoItAll.Tests.Playwright;

internal sealed class KeycloakOidcFixture(string root) : IAsyncDisposable {
    private const string Image = "quay.io/keycloak/keycloak@sha256:653852bfdea2be6e958b9e90a976eff1c6de34edd55f2f679bdc48ef16bc528e";
    private readonly string container = $"candoitall-users-logins-keycloak-{Guid.NewGuid():N}";
    private const string MailboxImage = "node@sha256:ebfe2f90462722a7a4de65e91990e97fe0d401c70e0e762c5b53302f905ec1c1";
    private string? mailboxId;
    private string? containerId;
    private const string Realm = "collaboration";
    internal const string ClientId = "projects";
    internal const string UserName = "federated";
    internal string Subject { get; } = Guid.NewGuid().ToString("D");
    internal string ClientSecret { get; } = ApiAccessProductionHost.Secret();
    internal string Password { get; } = ApiAccessProductionHost.Secret();
    internal string RootCertificatePath => Path.Combine(root, "keycloak-root.pem");
    internal string Authority { get; private set; } = string.Empty;

    internal static void RequireEnabled() {
        if (Environment.GetEnvironmentVariable("CANDOITALL_TESTS_KEYCLOAK") != "1") {
            throw SkipException.ForSkip("Set CANDOITALL_TESTS_KEYCLOAK=1 with the qualification image present to run the real provider.");
        }
    }

    internal async Task StartAsync(string redirectUri) {
        var directory = Directory.CreateDirectory(Path.Combine(root, "keycloak-import")).FullName;
        var lease = Path.Combine(root, "keycloak-ownership.json");
        await File.WriteAllTextAsync(lease, JsonSerializer.Serialize(new { container, image = Image, directory, mailbox = container + "-mail", mailboxImage = MailboxImage }));
        using var certificate = OidcFixtureCertificate.Create(RootCertificatePath);
        var keyPassword = ApiAccessProductionHost.Secret();
        await File.WriteAllBytesAsync(Path.Combine(directory, "fixture.p12"), certificate.Export(X509ContentType.Pkcs12, keyPassword));
        var realm = new {
            realm = Realm, enabled = true, sslRequired = "all", resetPasswordAllowed = true,
            smtpServer = new { host = "127.0.0.1", port = "2525", from = "security@example.invalid", auth = "false", starttls = "false" },
            clients = new[] { new { clientId = ClientId, enabled = true, publicClient = false, secret = ClientSecret,
                standardFlowEnabled = true, directAccessGrantsEnabled = false, redirectUris = new[] { redirectUri },
                attributes = new Dictionary<string, string> { ["pkce.code.challenge.method"] = "S256" } } },
            users = new[] { new { id = Subject, username = UserName, enabled = true, emailVerified = true,
                email = "member@example.invalid", firstName = "Test", lastName = "Member",
                credentials = new[] { new { type = "password", value = Password, temporary = false } } } }
        };
        await File.WriteAllTextAsync(Path.Combine(directory, $"{Realm}-realm.json"), JsonSerializer.Serialize(realm));
        var started = await DockerAsync(["run", "--detach", "--rm", "--pull=never", "--name", container, "--label", "candoitall.bundle=users-logins",
            "--publish", "127.0.0.1::8443", "--mount", $"type=bind,src={directory},dst=/opt/keycloak/data/import,readonly",
            "--env", "KC_HTTPS_KEY_STORE_PASSWORD", "--env", "KC_HTTPS_KEY_STORE_FILE=/opt/keycloak/data/import/fixture.p12",
            Image, "start-dev", "--http-enabled=false", "--import-realm"], keyPassword);
        containerId = started.Trim();
        var script = Path.Combine(directory, "mailbox.cjs");
        await using (var source = typeof(KeycloakOidcFixture).Assembly.GetManifestResourceStream("CanDoItAll.Tests.Playwright.Fixtures.oidc-mailbox.cjs")
                ?? throw new InvalidOperationException("The synthetic mailbox fixture is missing.")) {
            await using var file = File.Create(script);
            await source.CopyToAsync(file);
        }
        mailboxId = (await DockerAsync(["run", "--detach", "--rm", "--pull=never", "--name", container + "-mail", "--label",
            "candoitall.bundle=users-logins", "--network", "container:" + containerId, "--mount", $"type=bind,src={script},dst=/mailbox.cjs,readonly",
            MailboxImage, "node", "/mailbox.cjs"])).Trim();
        var binding = await DockerAsync(["port", containerId, "8443/tcp"]);
        var endpoint = new Uri("https://" + binding.Trim());
        if (endpoint.Host != IPAddress.Loopback.ToString()) {
            throw new InvalidOperationException("The test issuer must bind to IPv4 loopback.");
        }
        Authority = endpoint.GetLeftPart(UriPartial.Authority) + "/realms/" + Realm;
        using var client = new HttpClient(new HttpClientHandler {
            ServerCertificateCustomValidationCallback = (_, presented, _, _) => presented?.Thumbprint == certificate.Thumbprint
        }) { Timeout = TimeSpan.FromSeconds(3) };
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        while (!timeout.IsCancellationRequested) {
            try {
                using var response = await client.GetAsync(Authority + "/.well-known/openid-configuration", timeout.Token);
                if (response.IsSuccessStatusCode) {
                    return;
                }
            } catch (HttpRequestException) {
            } catch (TaskCanceledException) when (!timeout.IsCancellationRequested) {
            }
            await Task.Delay(350, timeout.Token);
        }
        throw new TimeoutException("The owned Keycloak realm did not publish its discovery document.");
    }

    internal async Task<Uri> ReadResetLinkAsync() {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        while (!timeout.IsCancellationRequested) {
            var mail = await DockerAsync(["exec", mailboxId!, "node", "-e",
                "const f=require('fs');if(f.existsSync('/tmp/recovery-message'))process.stdout.write(f.readFileSync('/tmp/recovery-message'))"]);
            var decoded = mail.Replace("=\n", string.Empty, StringComparison.Ordinal).Replace("=3D", "=", StringComparison.OrdinalIgnoreCase);
            var match = System.Text.RegularExpressions.Regex.Match(decoded, @"https://[^\s<>""']+/login-actions/action-token\?[^\s<>""']+");
            if (match.Success && Uri.TryCreate(WebUtility.HtmlDecode(match.Value), UriKind.Absolute, out var url) &&
                    url.GetLeftPart(UriPartial.Authority) == new Uri(Authority).GetLeftPart(UriPartial.Authority)) {
                return url;
            }
            await Task.Delay(250, timeout.Token);
        }
        throw new TimeoutException("The realm did not deliver a reset link for the test mailbox.");
    }

    private static async Task<string> DockerAsync(string[] arguments, string? password = null) {
        var start = new ProcessStartInfo("docker") { UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in arguments) {
            start.ArgumentList.Add(argument);
        }
        if (password is not null) {
            start.Environment["KC_HTTPS_KEY_STORE_PASSWORD"] = password;
        }
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Docker CLI could not start.");
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        await Task.WhenAll(output, errors, process.WaitForExitAsync());
        if (process.ExitCode != 0) {
            throw new InvalidOperationException($"Docker {arguments[0]} exited with status {process.ExitCode}. {await errors}");
        }
        return await output;
    }

    public async ValueTask DisposeAsync() {
        try {
            if (mailboxId is not null) {
                await DockerAsync(["rm", "--force", mailboxId]);
            }
        } finally {
            if (containerId is not null) {
                await DockerAsync(["rm", "--force", containerId]);
            }
        }
    }
}
