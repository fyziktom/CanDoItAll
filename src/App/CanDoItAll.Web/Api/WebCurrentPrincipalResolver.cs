using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Modules.Workspace.ApiAccess;
using CanDoItAll.Web.Infrastructure;
using CanDoItAll.Web.Collaboration;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;

namespace CanDoItAll.Web.Api;

internal sealed class WebCurrentPrincipalResolver(
    IInteractiveAccessPrincipalProvider interactive,
    IHttpContextAccessor http,
    IAuthorizationService authorization,
    IApiTokenRegistry tokens,
    ApiSessionService sessions,
    IOptions<ApiAccessOptions> options,
    TimeProvider clock,
    SharedWebSessionResolver? sharedSessions = null) {
    private const string AuthorizationRevisionClaim = "auth_rev";

    internal Task<ApiAuthenticationObservation> CaptureDefinitionWriteAuthorityAsync(CancellationToken cancellationToken) {
        cancellationToken.ThrowIfCancellationRequested();
        var context = http.HttpContext;
        var observation = context?.Features.Get<ApiAuthenticationObservation>();
        if (!options.Value.Enabled || !options.Value.Authorization.Enabled || observation is null ||
                observation.Issuer != options.Value.Authorization.Issuer ||
                observation.ExpiresAt <= clock.GetUtcNow().ToUnixTimeSeconds() || !observation.HasProjectsAccess ||
                !observation.MatchesPrincipal(context!.User) ||
                observation.Session is { } session && !sessions.IsAuthoritySnapshotCurrent(session, observation.Credential!)) {
            throw Denied();
        }
        return Task.FromResult(observation);
    }

    internal async Task<WebCurrentPrincipal> ResolveAsync(CancellationToken cancellationToken) {
        var principal = interactive.IsAvailable ? await interactive.GetCurrentAsync(cancellationToken) : http.HttpContext?.User;
        if (principal?.Identity?.IsAuthenticated != true && interactive.IsAvailable) {
            principal = await interactive.TryGetTrustedLocalOperatorAsync(cancellationToken);
        }
        if (principal?.Identity?.AuthenticationType == SharedWebAuthentication.Cookie && interactive.IsAvailable && sharedSessions is not null) {
            var verified = await sharedSessions.ResolveAsync(principal, cancellationToken) ?? throw Denied();
            var credential = verified.Credential;
            var current = SharedWebAuthentication.CreatePrincipal(principal, credential, verified.Account);
            return new(current, credential.Subject, options.Value.Authorization.Issuer, credential.Id.ToString("N"),
                credential.AuthenticationRevision ?? 0, false, credential);
        }
        return await ResolveCoreAsync(principal, interactive.IsAvailable, cancellationToken);
    }

    internal Task<WebCurrentPrincipal> ResolveHttpAsync(CancellationToken cancellationToken)
        => ResolveCoreAsync(http.HttpContext?.User, false, cancellationToken);

    private async Task<WebCurrentPrincipal> ResolveCoreAsync(ClaimsPrincipal? principal, bool allowInteractive, CancellationToken cancellationToken) {
        if (principal?.Identity?.IsAuthenticated != true) {
            throw Denied();
        }
        var local = allowInteractive &&
            principal.Identity.AuthenticationType == LocalOperatorAuthenticationStateProvider.AuthenticationType &&
            principal.FindFirstValue(JwtRegisteredClaimNames.Sub) == LocalOperatorAuthenticationStateProvider.ActorId;
        var subject = principal.FindFirstValue(JwtRegisteredClaimNames.Sub) ?? principal.FindFirstValue(ClaimTypes.NameIdentifier);
        var issuer = principal.FindFirstValue(JwtRegisteredClaimNames.Iss);
        var session = principal.FindFirstValue(JwtRegisteredClaimNames.Jti);
        var expiry = principal.FindFirstValue(JwtRegisteredClaimNames.Exp);
        ApiTokenRecord? credential = null;
        if (!local) {
            if (!options.Value.Authorization.Enabled || issuer != options.Value.Authorization.Issuer ||
                !long.TryParse(expiry, NumberStyles.None, CultureInfo.InvariantCulture, out var expires) ||
                expires <= clock.GetUtcNow().ToUnixTimeSeconds()) {
                throw Denied();
            }
            var version = principal.FindFirstValue(ApiManagedTokenClaims.Version);
            if (version is not null) {
                if (version is not (ApiManagedTokenClaims.CurrentVersion or ApiManagedTokenClaims.SessionVersion) || !Guid.TryParseExact(session, "N", out var id)) {
                    throw Denied();
                }
                credential = await tokens.FindAsync(id, cancellationToken);
                if (credential is null || credential.GetStatus(clock.GetUtcNow()) != ApiTokenStatus.Active || credential.Subject != subject) {
                    throw Denied();
                }
                if (version == ApiManagedTokenClaims.SessionVersion &&
                    (http.HttpContext?.Features.Get<ValidatedApiCredential>() is not { } verified || verified.Id != id ||
                     await sessions.ResolveIdentityAsync(credential, cancellationToken) is null)) {
                    throw Denied();
                }
            }
        }
        if (string.IsNullOrWhiteSpace(subject) || subject.Length > 512 || issuer?.Length > 512) {
            throw Denied();
        }
        var revision = credential?.AuthenticationRevision ??
            (long.TryParse(principal.FindFirstValue(AuthorizationRevisionClaim), out var value) ? value : 0);
        var stamp = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new {
            subject, issuer, session, expiry, revision,
            Scopes = ApiAuthorizationPolicies.ScopeValues(principal).Order(StringComparer.Ordinal).ToArray(),
            CredentialScopes = credential?.Scopes.Order(StringComparer.Ordinal).ToArray(),
            credential?.ExpiresAtUtc,
            credential?.RevokedAtUtc
        }))));
        return new(principal, subject, issuer, stamp, revision, local, credential);
    }

    internal async Task RequireScopeAsync(WebCurrentPrincipal principal, string policy, string scope, CancellationToken cancellationToken) {
        if (!await HasScopeAsync(principal, policy, scope, cancellationToken)) {
            throw Denied();
        }
    }

    internal async Task<bool> HasScopeAsync(WebCurrentPrincipal principal, string policy, string scope, CancellationToken cancellationToken) {
        cancellationToken.ThrowIfCancellationRequested();
        if (principal.Principal.Identity?.AuthenticationType == SharedWebAuthentication.Cookie && sharedSessions is not null) {
            return ApiAuthorizationPolicies.HasScope(principal.Principal, scope);
        }
        return (await authorization.AuthorizeAsync(principal.Principal, policy)).Succeeded &&
            (principal.Credential is null || principal.Credential.Scopes.Contains(scope, StringComparer.Ordinal));
    }

    private static WebCurrentPrincipalDeniedException Denied() => new();
}

internal sealed record WebCurrentPrincipal(ClaimsPrincipal Principal, string Subject, string? Issuer,
    string Stamp, long Revision, bool IsLocalOperator, ApiTokenRecord? Credential);

internal sealed class WebCurrentPrincipalDeniedException : InvalidOperationException {
}
