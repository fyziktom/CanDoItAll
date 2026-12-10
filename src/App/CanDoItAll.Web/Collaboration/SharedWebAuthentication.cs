using System.Security.Claims;
using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Modules.Workspace.ApiAccess;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace CanDoItAll.Web.Collaboration;

internal sealed class SharedOpenIdOptions {
    public string Authority { get; init; } = string.Empty;
    public string ClientId { get; init; } = string.Empty;
    public string ClientSecret { get; init; } = string.Empty;
    public string? TrustedRootCertificatePath { get; init; }
    public Dictionary<string, Guid> Accounts { get; init; } = new(StringComparer.Ordinal);
}

internal static class SharedWebAuthentication {
    internal const string Cookie = "CanDoItAll.SharedWeb";
    private const string RequestScheme = "CanDoItAll.WorkspaceRequest";
    internal const string Federation = "CanDoItAll.SharedOpenId";
    internal const string SessionClaim = "candoitall.web.session";
    internal const string IssuerClaim = "candoitall.web.issuer";
    internal const string SubjectClaim = "candoitall.web.subject";
    internal const string AdminRole = "WorkspaceAdministrator";
    internal const string LoginPath = "/team/sign-in";
    internal const string RecoveryPath = "/team/password-recovery";
    internal const string ExternalRecoveryPath = "/team/federation/recovery";
    internal const string LogoutFormId = "shared-session-sign-out";
    internal const string LogoutPath = "/team/sign-out";
    internal const string ExternalLoginPath = "/team/federation";

    internal static void AddSharedWebAuthentication(this IServiceCollection services, IConfiguration configuration, WorkspaceHostingOptions hosting) {
        var api = configuration.GetSection(ApiAccessOptions.SectionName).Get<ApiAccessOptions>() ?? new();
        if (!ApiPasswordService.IsSupportedHash(api.BootstrapAdmin.PasswordHash, requireCurrentWorkFactor: true) ||
                api.UserAuthentication.TokenLifetimeMinutes is < 1 or > 1440) {
            throw new InvalidOperationException("Shared hosting requires a configured recovery administrator and a session lifetime of 1 to 1440 minutes.");
        }
        var authentication = services.AddAuthentication(options => options.DefaultScheme = RequestScheme)
            .AddPolicyScheme(RequestScheme, null, options => {
                options.ForwardDefaultSelector = context => api.Authorization.Enabled && context.Request.Path.StartsWithSegments("/api")
                    ? JwtBearerDefaults.AuthenticationScheme : Cookie;
            }).AddCookie(Cookie, options => {
            options.Cookie.Name = $"__Host-CanDoItAll-{hosting.InstanceId:N}";
            options.Cookie.HttpOnly = true;
            options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            options.Cookie.SameSite = SameSiteMode.Lax;
            options.LoginPath = LoginPath;
            options.SlidingExpiration = false;
            options.Events.OnValidatePrincipal = async context => {
                var resolver = context.HttpContext.RequestServices.GetRequiredService<SharedWebSessionResolver>();
                var identity = await resolver.ResolveAsync(context.Principal, context.HttpContext.RequestAborted);
                if (identity is null) {
                    context.RejectPrincipal();
                    return;
                }
                context.HttpContext.Features.Set(identity.Value.Account);
                context.ReplacePrincipal(CreatePrincipal(context.Principal!, identity.Value.Credential, identity.Value.Account));
            };
        });
        var external = configuration.GetSection(WorkspaceHostingOptions.SectionName + ":OpenIdConnect").Get<SharedOpenIdOptions>();
        services.AddSingleton(external ?? new SharedOpenIdOptions());
        services.AddOptions<CookieAuthenticationOptions>(Cookie).Configure<IDataProtectionProvider>((options, keys) =>
            options.TicketDataFormat = new TicketDataFormat(keys.CreateProtector(Cookie, hosting.InstanceId.ToString("D"), hosting.ProfileId.ToString("D"))));
        services.AddScoped<SharedWebSessionResolver>();
        if (external is null) {
            return;
        }
        if (!Uri.TryCreate(external.Authority, UriKind.Absolute, out var issuer) || issuer.Scheme != Uri.UriSchemeHttps ||
                !string.IsNullOrEmpty(issuer.Query) || !string.IsNullOrEmpty(issuer.Fragment) || !string.IsNullOrEmpty(issuer.UserInfo) ||
                string.IsNullOrWhiteSpace(external.ClientId) || string.IsNullOrWhiteSpace(external.ClientSecret) ||
                external.Accounts.Any(entry => string.IsNullOrWhiteSpace(entry.Key) || entry.Value == Guid.Empty)) {
            throw new InvalidOperationException("The shared OpenID Connect issuer, client or account mapping is invalid.");
        }
        authentication.AddOpenIdConnect(Federation, options => {
            options.SignInScheme = Cookie;
            options.Authority = external.Authority;
            options.ClientId = external.ClientId;
            options.ClientSecret = external.ClientSecret;
            options.RequireHttpsMetadata = true;
            if (external.TrustedRootCertificatePath is { Length: > 0 } path) {
                var root = X509Certificate2.CreateFromPem(File.ReadAllText(path));
                options.BackchannelHttpHandler = new SocketsHttpHandler {
                    SslOptions = new SslClientAuthenticationOptions {
                        CertificateChainPolicy = new X509ChainPolicy {
                            TrustMode = X509ChainTrustMode.CustomRootTrust,
                            CustomTrustStore = { root }
                        }
                    }
                };
            }
            options.ResponseType = OpenIdConnectResponseType.Code;
            options.UsePkce = true;
            options.MapInboundClaims = false;
            options.SaveTokens = false;
            options.CallbackPath = "/team/oidc-callback";
            options.Events.OnTokenValidated = async context => {
                var subject = context.Principal?.FindFirstValue("sub");
                if (context.SecurityToken.Issuer != external.Authority || subject is null ||
                        !external.Accounts.TryGetValue(subject, out var account)) {
                    context.Fail("This external identity has no account on this instance.");
                    return;
                }
                var sessions = context.HttpContext.RequestServices.GetRequiredService<ApiSessionService>();
                var record = await sessions.OpenFederatedSessionAsync(account, context.HttpContext.RequestAborted);
                if (record is null) {
                    context.Fail("The mapped account is unavailable.");
                    return;
                }
                var ticket = SessionTicket(record.Id);
                var claims = (ClaimsIdentity)ticket.Identity!;
                claims.AddClaim(new(IssuerClaim, external.Authority));
                claims.AddClaim(new(SubjectClaim, subject));
                context.Principal = ticket;
                context.Properties!.ExpiresUtc = record.ExpiresAtUtc;
            };
            options.Events.OnRemoteFailure = context => {
                context.HandleResponse();
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return Task.CompletedTask;
            };
        });
        services.AddOptions<OpenIdConnectOptions>(Federation).Configure<IDataProtectionProvider>((options, keys) =>
            options.StateDataFormat = new PropertiesDataFormat(keys.CreateProtector(Federation, hosting.InstanceId.ToString("D"), hosting.ProfileId.ToString("D"))));
    }

    internal static ClaimsPrincipal SessionTicket(Guid id) => new(new ClaimsIdentity([new Claim(SessionClaim, id.ToString("D"))], Cookie));

    internal static ClaimsPrincipal CreatePrincipal(ClaimsPrincipal ticket, ApiTokenRecord credential, ApiSessionIdentity account) {
        var claims = new ClaimsIdentity(ticket.Claims.Where(claim => claim.Type is SessionClaim or IssuerClaim or SubjectClaim), Cookie);
        claims.AddClaim(new(ClaimTypes.Name, account.DisplayName));
        claims.AddClaim(new(JwtRegisteredClaimNames.Sub, credential.Subject));
        claims.AddClaim(new(JwtRegisteredClaimNames.Jti, credential.Id.ToString("N")));
        claims.AddClaim(new(JwtRegisteredClaimNames.Exp, credential.ExpiresAtUtc.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture)));
        claims.AddClaim(new("auth_rev", (credential.AuthenticationRevision ?? 0).ToString(CultureInfo.InvariantCulture)));
        var scopes = account.IsAdministrator ? ApiScopeCatalog.All.Where(scope => scope.UserSelectable).Select(scope => scope.Name) : account.Scopes;
        claims.AddClaim(new("scope", string.Join(' ', scopes)));
        if (account.UserId is { } id) {
            claims.AddClaim(new(ClaimTypes.NameIdentifier, id.ToString("D")));
        }
        if (account.IsAdministrator) {
            claims.AddClaim(new(ClaimTypes.Role, AdminRole));
        }
        return new(claims);
    }
}
