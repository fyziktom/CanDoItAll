using System.Security.Cryptography;
using System.Text.Json;
using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Modules.AgentFramework;
using CanDoItAll.Modules.Prompts;
using CanDoItAll.Modules.Workspace.ApiAccess;
using CanDoItAll.Web.Infrastructure;
using Microsoft.Extensions.Options;

namespace CanDoItAll.Web.Api;

internal sealed class WebPromptTestSuiteAccess(WebCurrentPrincipalResolver principals) : IPromptTestSuiteAccess {
    public async ValueTask<PromptTestSuiteOwner> RequireAsync(bool write, CancellationToken cancellationToken) {
        try {
            var principal = await principals.ResolveAsync(cancellationToken);
            if (!principal.IsLocalOperator) {
                await principals.RequireScopeAsync(principal, ApiAccessScopeNames.ReadPrompts,
                    ApiAccessScopeNames.ReadPrompts, cancellationToken);
                if (write) {
                    await principals.RequireScopeAsync(principal, ApiAccessScopeNames.WritePrompts,
                        ApiAccessScopeNames.WritePrompts, cancellationToken);
                }
            }
            var owner = principal.Credential switch {
                null or { Kind: ApiCredentialKind.AdministratorSession } => principal.Subject,
                { Kind: ApiCredentialKind.Machine } machine => machine.Id.ToString("N"),
                { Kind: ApiCredentialKind.UserSession, UserId: { } id } => id.ToString("N"),
                _ => throw new UnauthorizedAccessException("Test suites require a stable account identity.")
            };
            var identity = JsonSerializer.SerializeToUtf8Bytes(new {
                Domain = "prompt-test-suite-owner/v1",
                principal.IsLocalOperator,
                principal.Issuer,
                Kind = principal.Credential?.Kind,
                Owner = owner
            });
            return new(Convert.ToHexStringLower(SHA256.HashData(identity)), WebPromptAuditIdentity.Actor(principal));
        } catch (WebCurrentPrincipalDeniedException) {
            throw new UnauthorizedAccessException("Test suites require current Gallery access.");
        }
    }
}

internal sealed class WebPromptAuditIdentity(WebCurrentPrincipalResolver principals, IHttpContextAccessor http,
    IInteractiveAccessPrincipalProvider interactive, IOptions<ApiAccessOptions> options,
    AgentChatAdmissionContext? admission = null) : IPromptAuditIdentity {
    public async ValueTask<PromptAuditActor> ResolveAsync(CancellationToken cancellationToken) {
        if (admission?.Current is WebAgentChatAdmission chat) {
            return chat.Actor;
        }
        if (!interactive.IsAvailable && http.HttpContext is null) {
            return new(PromptActorKind.InternalService);
        }
        if (!interactive.IsAvailable && !options.Value.Authorization.Enabled &&
            http.HttpContext?.User.Identity?.IsAuthenticated != true) {
            return new(PromptActorKind.OpenApi);
        }
        try {
            return Actor(await principals.ResolveAsync(cancellationToken));
        } catch (WebCurrentPrincipalDeniedException) {
            throw new UnauthorizedAccessException("A current identity is required to record this prompt change.");
        }
    }

    internal static PromptAuditActor Actor(WebCurrentPrincipal principal) => principal.Credential switch {
        { Kind: ApiCredentialKind.UserSession, UserId: { } id } user => new(PromptActorKind.User, id.ToString("D"), user.DisplayName),
        { Kind: ApiCredentialKind.Machine } machine => new(PromptActorKind.Machine, machine.Id.ToString("D"), machine.DisplayName),
        { Kind: ApiCredentialKind.AdministratorSession } admin => new(PromptActorKind.Administrator, admin.Id.ToString("D"), admin.DisplayName),
        null when principal.IsLocalOperator => new(PromptActorKind.LocalOperator),
        null => new(PromptActorKind.Legacy, Convert.ToHexStringLower(SHA256.HashData(
            JsonSerializer.SerializeToUtf8Bytes(new { principal.Issuer, principal.Subject })))),
        _ => throw new UnauthorizedAccessException("The prompt change has no verifiable actor.")
    };
}
