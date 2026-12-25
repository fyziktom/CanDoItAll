using System.Security.Claims;
using CanDoItAll.Modules.Workspace.ApiAccess;

namespace CanDoItAll.Web.Api;

internal static class ApiAuthorizationPolicies
{
    public const string GeneralApi = "Api.General";
    public const string ManageAccess = "Api.Access.Manage";
    public const string UserSession = "Api.Access.Session";

    public const string IssueTokens = "Api.IssueTokens";

    public const string ReadMemoryProviders = "Api.MemoryProviders.Read";

    public const string WriteMemoryProviders = "Api.MemoryProviders.Write";

    public const string QueryMemoryProviders = "Api.MemoryProviders.Query";

    public const string WriteProjectStructure = "Api.ProjectStructure.Write";

    public const string ReadLlmChats = "Api.LlmChats.Read";

    public const string ManageLlmChats = "Api.LlmChats.Manage";

    public const string ExecuteLlmChats = "Api.LlmChats.Execute";

    public const string RespondWorkflows = "Api.Workflows.Respond";

    public const string ReadSharedProviderCatalog = "Api.SharedProviders.Catalog.Read";
    public const string ReadSharedAgentTemplates = "Api.SharedAgentTemplates.Read";
    public const string ReadSharedSimpleChats = "Api.SharedSimpleChats.Read";
    public const string ReadSharedWorkflows = "Api.SharedWorkflows.Read";

    public const string InvokeSharedProviders = "Api.SharedProviders.Invoke";
    public const string ReadSharedProviderServices = "Api.SharedProviders.V2.Catalog.Read";
    public const string InvokeSharedProviderServices = "Api.SharedProviders.V2.Invoke";

    public const string ReadProviderHistory = "Api.ProviderHistory.Read";
    public const string ReadProviderHistoryContent = "Api.ProviderHistory.Content.Read";
    public const string ManageProviderHistory = "Api.ProviderHistory.Manage";

    public const string ReadStoragePlacementRecovery = "Api.StoragePlacementRecovery.Read";
    public const string ReconcileStoragePlacement = "Api.StoragePlacementRecovery.Reconcile";
    public const string VerifyStorageExternalTermination = "Api.StoragePlacementRecovery.VerifyExternalTermination";

    public static IEnumerable<string> ScopeValues(ClaimsPrincipal principal) =>
        principal.Claims.Where(claim => IsScopeClaimType(claim.Type)).Select(claim => claim.Value);

    public static bool HasScope(ClaimsPrincipal principal, string requiredScope)
    {
        ArgumentNullException.ThrowIfNull(principal);
        return HasScope(principal, requiredScope, alternateScope: null);
    }

    public static bool HasApiOrSpecificScope(
        ClaimsPrincipal principal,
        string specificScope)
    {
        ArgumentNullException.ThrowIfNull(principal);
        return HasScope(principal, ApiAccessScopeNames.Api, specificScope);
    }

    private static bool HasScope(
        ClaimsPrincipal principal,
        string requiredScope,
        string? alternateScope)
    {
        foreach (var claim in principal.Claims)
        {
            if (!IsScopeClaimType(claim.Type))
            {
                continue;
            }

            foreach (var range in claim.Value.AsSpan().Split(' '))
            {
                var scope = claim.Value.AsSpan(range).Trim();
                if (scope.Equals(requiredScope.AsSpan(), StringComparison.Ordinal) ||
                    alternateScope is not null &&
                    scope.Equals(alternateScope.AsSpan(), StringComparison.Ordinal))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool IsScopeClaimType(string claimType) =>
        claimType is
            "scope" or
            "scopes" or
            "scp" or
            "http://schemas.microsoft.com/identity/claims/scope";
}
