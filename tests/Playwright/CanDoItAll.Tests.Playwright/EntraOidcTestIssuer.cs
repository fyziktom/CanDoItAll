using System.Collections.Concurrent;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;

namespace CanDoItAll.Tests.Playwright;

internal sealed class EntraOidcTestIssuer : IAsyncDisposable {
    internal const string ClientId = "collaboration-browser";
    internal const string MappedSubject = "member-in-this-application";
    private sealed record Grant(string Subject, string Nonce, string Challenge);
    private readonly ConcurrentDictionary<string, Grant> grants = new();
    private readonly RSA signingKey = RSA.Create(2048);
    private readonly X509Certificate2 serverCertificate;
    private readonly WebApplication app;
    private readonly string redirectUri;
    private const string Tenant = "10f8a7c9-a610-4753-be0e-bb3e40c00437";
    internal string ClientSecret { get; } = ApiAccessProductionHost.Secret();
    internal string RootCertificatePath { get; }
    internal string Authority => app.Urls.Single() + "/" + Tenant + "/v2.0";
    internal string Subject { get; set; } = MappedSubject;
    internal int RedeemedCodes => Volatile.Read(ref redeemedCodes);
    private int redeemedCodes;

    internal EntraOidcTestIssuer(string directory, string callback) {
        redirectUri = callback;
        RootCertificatePath = Path.Combine(directory, "oidc-test-ca.pem");
        serverCertificate = OidcFixtureCertificate.Create(RootCertificatePath);
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(server => server.Listen(IPAddress.Loopback, 0, endpoint => endpoint.UseHttps(serverCertificate)));
        app = builder.Build();
        var endpoints = app.MapGroup("/" + Tenant + "/v2.0");
        endpoints.MapGet("/.well-known/openid-configuration", () => Results.Json(new {
            issuer = Authority, authorization_endpoint = Authority + "/authorize", token_endpoint = Authority + "/token",
            jwks_uri = Authority + "/keys", response_types_supported = new[] { "code" }, subject_types_supported = new[] { "pairwise" },
            id_token_signing_alg_values_supported = new[] { "RS256" }, code_challenge_methods_supported = new[] { "S256" }
        }));
        endpoints.MapGet("/keys", () => {
            var key = signingKey.ExportParameters(false);
            return Results.Json(new { keys = new[] { new { kty = "RSA", use = "sig", alg = "RS256", kid = "test-issuer",
                n = Base64UrlEncoder.Encode(key.Modulus!), e = Base64UrlEncoder.Encode(key.Exponent!) } } });
        });
        endpoints.MapGet("/authorize", Authorize);
        endpoints.MapPost("/token", RedeemAsync);
    }

    internal Task StartAsync() => app.StartAsync();

    private IResult Authorize(HttpRequest request) {
        var query = request.Query;
        if (query["client_id"] != ClientId || query["redirect_uri"] != redirectUri || query["response_type"] != "code" ||
                query["code_challenge_method"] != "S256" || string.IsNullOrEmpty(query["code_challenge"]) || string.IsNullOrEmpty(query["nonce"])) {
            return Results.BadRequest();
        }
        var code = Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(32));
        grants[code] = new(Subject, query["nonce"].ToString(), query["code_challenge"].ToString());
        var encode = HtmlEncoder.Default;
        return Results.Content($"<form method='post' action='{encode.Encode(redirectUri)}'><input name='code' value='{code}'><input name='state' value='{encode.Encode(query["state"].ToString())}'></form><script>document.forms[0].submit()</script>", "text/html");
    }

    private async Task<IResult> RedeemAsync(HttpRequest request) {
        var form = await request.ReadFormAsync(request.HttpContext.RequestAborted);
        if (form["grant_type"] != "authorization_code" || form["client_id"] != ClientId || form["client_secret"] != ClientSecret ||
                form["redirect_uri"] != redirectUri || !grants.TryRemove(form["code"].ToString(), out var grant) ||
                Base64UrlEncoder.Encode(SHA256.HashData(Encoding.ASCII.GetBytes(form["code_verifier"].ToString()))) != grant.Challenge) {
            return Results.BadRequest();
        }
        var now = DateTime.UtcNow;
        var token = new JwtSecurityToken(Authority, ClientId,
            [new("sub", grant.Subject), new("nonce", grant.Nonce), new("tid", Tenant), new("preferred_username", "same@example.invalid"),
             new("iat", EpochTime.GetIntDate(now).ToString(System.Globalization.CultureInfo.InvariantCulture), ClaimValueTypes.Integer64)],
            now.AddSeconds(-1), now.AddMinutes(5),
            new SigningCredentials(new RsaSecurityKey(signingKey) { KeyId = "test-issuer" }, SecurityAlgorithms.RsaSha256));
        Interlocked.Increment(ref redeemedCodes);
        return Results.Json(new { token_type = "Bearer", access_token = ApiAccessProductionHost.Secret(), expires_in = 300,
            id_token = new JwtSecurityTokenHandler().WriteToken(token) });
    }

    public async ValueTask DisposeAsync() {
        await app.DisposeAsync();
        serverCertificate.Dispose();
        signingKey.Dispose();
    }
}
