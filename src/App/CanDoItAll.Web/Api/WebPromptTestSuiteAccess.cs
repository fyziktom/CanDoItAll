using System.Security.Cryptography;
using System.Text.Json;
using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Modules.Prompts;
using CanDoItAll.Modules.Workspace.ApiAccess;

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
            return new(Convert.ToHexStringLower(SHA256.HashData(identity)));
        } catch (WebCurrentPrincipalDeniedException) {
            throw new UnauthorizedAccessException("Test suites require current Gallery access.");
        }
    }
}
