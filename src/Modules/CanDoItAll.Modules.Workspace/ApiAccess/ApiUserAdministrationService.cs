using System.Text.Json.Serialization;
using System.ComponentModel;
using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.Workspace.ApiAccess.Contracts;
using Microsoft.EntityFrameworkCore;
using CanDoItAll.SharedKernel;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CanDoItAll.Modules.Workspace.ApiAccess;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
[Description("New ordinary account with explicit business grants; cannot create an administrator.")]
public sealed record ApiUserCreateRequest(
    [property: Description("Unique ASCII username, 1–64 characters; compared case-insensitively and cannot equal the configured administrator name.")] string UserName,
    [property: Description("Human-readable account name, 1–128 characters with no control characters.")] string DisplayName,
    [property: Description("Initial password, 12–256 characters without trimming; stored only as a salted hash.")] string Password,
    [property: Description("Whether this account may authenticate immediately.")] bool Enabled,
    [property: Description("Explicit ordinary-user capabilities from the catalog; an empty list grants no business access.")] IReadOnlyList<string> Scopes) {
    [Description("Classifies a newly linked person as an external contractor when true or an internal employee when false.")]
    public bool ExternalWorkforce { get; init; } = true;
    [Description("Optional existing CRM person to link by immutable identity. The person must match the requested workforce classification.")]
    public Guid? ExistingWorkforcePartyId { get; init; }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
[Description("Replacement ordinary-account profile; every successful update invalidates its existing sessions.")]
public sealed record ApiUserUpdateRequest(
    [property: Description("Unique account username under the same normalization rules as creation.")] string UserName,
    [property: Description("Human-readable account name, 1–128 characters with no control characters.")] string DisplayName,
    [property: Description("Whether new logins are allowed; re-enabling never revives old sessions.")] bool Enabled,
    [property: Description("Complete replacement set of explicit ordinary-user business capabilities.")] IReadOnlyList<string> Scopes,
    [property: Description("Version returned by the last account read; a stale value returns 409 without writing.")] long ExpectedVersion) {
    [Description("For an unlinked existing account, true provisions a contractor and false provisions an employee. Omit to retain the current link.")]
    public bool? ProvisionExternalWorkforce { get; init; }
    [Description("Optional existing CRM person to link by immutable identity. The person must match the requested workforce classification.")]
    public Guid? ExistingWorkforcePartyId { get; init; }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
[Description("Version-checked password replacement that invalidates every existing session of this account.")]
public sealed record ApiUserPasswordResetRequest(
    [property: Description("New password, 12–256 characters without trimming; never returned by account reads.")] string Password,
    [property: Description("Version returned by the last account read; a stale value returns 409 without writing.")] long ExpectedVersion);

[Description("Safe ordinary-account profile; excludes password hashes and private credential-revision material.")]
public sealed record ApiUserDetails(
    [property: Description("Immutable account GUID; recreating a deleted username creates a different identity.")] Guid Id,
    [property: Description("Stored account username; comparisons use invariant ASCII case normalization.")] string UserName,
    [property: Description("Human-readable account name.")] string DisplayName,
    [property: Description("Whether this account may authenticate.")] bool Enabled,
    [property: Description("Explicit business capabilities currently assigned to this account.")] IReadOnlyList<string> Scopes,
    [property: Description("Current account version required by update, reset and delete operations.")] long Version,
    [property: Description("Account creation instant in UTC.")] DateTimeOffset CreatedAtUtc,
    [property: Description("Most recent account mutation instant in UTC.")] DateTimeOffset UpdatedAtUtc) {
    [Description("Immutable identity of the linked CRM person, when provisioned.")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Guid? WorkforcePartyId { get; init; }
    [Description("Whether linking this account to its CRM workforce record is still pending.")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool WorkforcePending { get; init; }
    [Description("Whether the configured identity provider manages authentication and recovery for this account.")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool FederationManaged { get; init; }
    internal bool DiagnosticWarning { get; init; }
    [Description("UTC instant of the outstanding local account recovery request, if present.")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTimeOffset? RecoveryRequestedAtUtc { get; init; }
}

[Description("Bounded account search page without credential material.")]
public sealed record ApiUserPage(
    [property: Description("Accounts in this page, ordered by normalized username.")] IReadOnlyList<ApiUserDetails> Items,
    [property: Description("Total accounts matching the search before paging.")] int TotalCount);

public interface IAccountWorkforceProvisioning {
    Task VerifyPersonAsync(Guid party, bool external, CancellationToken token);
    Task EnsureAsync(ApiUserRecord account, CancellationToken token);
}

public interface IFederatedAccountPolicy {
    bool UsesIdentityProvider(Guid accountId);
}

public sealed class ApiUserAdministrationService(
    IApiUserStore store,
    ApiPasswordService passwords,
    IApiTokenAdministrationAccess access,
    IOptions<ApiAccessOptions> options,
    IClock clock,
    ILogger<ApiUserAdministrationService> logger,
    IDbContextFactory<ProjectsDbContext>? projectContexts = null, IAccountWorkforceProvisioning? workforce = null, IFederatedAccountPolicy? federation = null,
    ICanonicalRuntimeDatabase? database = null) {

    public ValueTask<bool> CanManageAsync(CancellationToken cancellationToken = default) => access.CanManageAsync(cancellationToken);

    public Task<ApiUserPage> SearchAsync(string? search = null, int offset = 0, int pageSize = 25, CancellationToken cancellationToken = default) =>
        SearchAsync(new(search ?? string.Empty, offset), pageSize, cancellationToken);

    internal async Task<ApiUserPage> SearchAsync(ApiPageQuery query, int pageSize, CancellationToken cancellationToken) {
        await EnsureAccessAsync(cancellationToken);
        if (query.Offset < 0 || pageSize is < 1 or > 100 || query.Search.Length > 128 || query.Project.Length > 200) {
            throw new ArgumentException("Invalid account search or page bounds.");
        }
        var requiresEditor = workforce is not null && query.Filter == ApiAccountFilter.ProjectEditors;
        (HashSet<Guid> Accounts, bool Exists)? members = query.Project.Length != 0 || requiresEditor ? await ReadMembersAsync(query.Project, requiresEditor, cancellationToken) : null;
        var users = (await store.ReadAsync(cancellationToken)).Where(user => (members is null || members.Value.Accounts.Contains(user.Id) || members.Value.Exists && HasAllProjects(user)) &&
            MatchesFilter(user, query.Filter) && (query.Search.Length == 0 || user.UserName.Contains(query.Search, StringComparison.OrdinalIgnoreCase) ||
            user.DisplayName.Contains(query.Search, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(user => user.NormalizedUserName, StringComparer.Ordinal).ToArray();
        return new(users.Skip(query.Offset).Take(pageSize).Select(ToDetails).ToArray(), users.Length);
    }

    private async Task<(HashSet<Guid> Accounts, bool Exists)> ReadMembersAsync(string project, bool requireEditor, CancellationToken token) {
        ArgumentNullException.ThrowIfNull(projectContexts);
        await using var db = await projectContexts.CreateDbContextAsync(token);
        var projects = db.Set<Project>().AsNoTracking();
        if (project.Length > 0) {
            projects = Guid.TryParse(project, out var id) ? projects.Where(row => row.Id == id) : projects.Where(row => row.Name == project);
        }
        var accounts = await (from target in projects
                      join member in db.Set<ProjectMembership>() on new { target.Id, target.LifetimeId } equals new { Id = member.ProjectId, member.LifetimeId }
                      where !requireEditor || member.Role >= ProjectMemberRole.Editor
                      select member.AccountId).ToHashSetAsync(token);
        return (accounts, accounts.Count > 0 || await projects.AnyAsync(token));
    }

    private static bool HasAllProjects(ApiUserRecord user) => user.CanSignIn && user.AllowedScopes.Contains(ApiAccessScopeNames.OperateAcrossProjects) &&
        user.AllowedScopes.Contains(ApiAccessScopeNames.ReadProjects) && user.AllowedScopes.Contains(ApiAccessScopeNames.WriteProjects);
    private bool MatchesFilter(ApiUserRecord user, ApiAccountFilter filter) {
        bool HasBoth(string read, string write) => user.CanSignIn && user.AllowedScopes.Contains(read) && user.AllowedScopes.Contains(write);
        bool Edits(AccountResourceKind kind, string read, string write, string execute) => HasBoth(read, write) &&
            (workforce is null || (kind != AccountResourceKind.Agent && HasAllProjects(user) && user.AllowedScopes.Contains(ApiAccessScopeNames.OperateSharedWorkspace) && user.AllowedScopes.Contains(execute)) ||
            user.ResourceGrants.Any(grant => grant.ProfileId == database?.Profile.Profile.Id && grant.Kind == kind && grant.Rights.HasFlag(AccountResourceRights.Edit)));
        return filter switch {
            ApiAccountFilter.All => true,
            ApiAccountFilter.WorkflowEditors => Edits(AccountResourceKind.Workflow, ApiAccessScopeNames.ReadWorkflows, ApiAccessScopeNames.WriteWorkflows, ApiAccessScopeNames.ExecuteWorkflows),
            ApiAccountFilter.ProcessEditors => Edits(AccountResourceKind.Process, ApiAccessScopeNames.ReadProcesses, ApiAccessScopeNames.WriteProcesses, ApiAccessScopeNames.ExecuteProcesses),
            ApiAccountFilter.ProjectEditors => HasBoth(ApiAccessScopeNames.ReadProjects, ApiAccessScopeNames.WriteProjects) ||
                HasBoth(ApiAccessScopeNames.ReadProjects, ApiAccessScopeNames.WriteProjectStructure),
            ApiAccountFilter.AgentEditors => Edits(AccountResourceKind.Agent, ApiAccessScopeNames.ReadAgents, ApiAccessScopeNames.WriteAgents, ApiAccessScopeNames.ExecuteAgents),
            ApiAccountFilter.PasswordRequests => user.Enabled && user.PasswordResetRequestedAtUtc.HasValue,
            _ => throw new ArgumentOutOfRangeException(nameof(filter))
        };
    }

    public async Task<ApiUserDetails> GetAsync(Guid id, CancellationToken cancellationToken = default) {
        await EnsureAccessAsync(cancellationToken);
        return ToDetails(await FindAsync(id, cancellationToken));
    }

    public async Task<ApiUserDetails> CreateAsync(ApiUserCreateRequest request, CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(request);
        request = request with { Scopes = request.Scopes?.ToArray()! };
        await EnsureAccessAsync(cancellationToken);
        var userName = ValidateUserName(request.UserName);
        var displayName = ApiIdentityRules.DisplayName(request.DisplayName);
        var scopes = ApiScopeCatalog.ValidateGrants(request.Scopes, forUser: true);
        var hash = passwords.Hash(request.Password);
        var now = clock.GetUtcNow();
        var user = new ApiUserRecord(Guid.NewGuid(), userName, userName.ToUpperInvariant(), displayName,
            request.Enabled, hash, scopes, 1, 1, now, now);
        if (workforce is not null) {
            if (request.ExistingWorkforcePartyId is { } party) {
                await workforce.VerifyPersonAsync(party, request.ExternalWorkforce, cancellationToken);
            }
            user = user with { WorkforcePartyId = request.ExistingWorkforcePartyId ?? user.Id,
                ExternalWorkforce = request.ExternalWorkforce, WorkforcePending = true };
        }
        cancellationToken.ThrowIfCancellationRequested();
        await SaveAsync(user, null);
        user = await CompleteWorkforceAsync(user, cancellationToken);
        return Complete(user, () => logger.LogInformation("Created API account {AccountId} with {ScopeCount} capabilities.", user.Id, scopes.Count));
    }

    public async Task<ApiUserDetails> UpdateAsync(Guid id, ApiUserUpdateRequest request, CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(request);
        request = request with { Scopes = request.Scopes?.ToArray()! };
        await EnsureAccessAsync(cancellationToken);
        var userName = ValidateUserName(request.UserName);
        var current = await FindAsync(id, cancellationToken);
        var user = current with {
            UserName = userName,
            NormalizedUserName = userName.ToUpperInvariant(),
            DisplayName = ApiIdentityRules.DisplayName(request.DisplayName),
            Enabled = request.Enabled,
            AllowedScopes = ApiScopeCatalog.ValidateGrants(request.Scopes, forUser: true),
            Version = checked(current.Version + 1),
            AuthenticationRevision = checked(current.AuthenticationRevision + 1),
            UpdatedAtUtc = clock.GetUtcNow()
        };
        if (request.ProvisionExternalWorkforce is { } external) {
            if (current.WorkforcePartyId.HasValue || workforce is null) {
                throw new InvalidOperationException("This account cannot be provisioned again.");
            }
            if (request.ExistingWorkforcePartyId is { } existing) {
                await workforce.VerifyPersonAsync(existing, external, cancellationToken);
            }
            user = user with { WorkforcePartyId = request.ExistingWorkforcePartyId ?? current.Id, WorkforcePending = true, ExternalWorkforce = external };
        }
        cancellationToken.ThrowIfCancellationRequested();
        await SaveAsync(user, request.ExpectedVersion);
        user = await CompleteWorkforceAsync(user, cancellationToken);
        return Complete(user, () => logger.LogInformation("Updated API account {AccountId}; existing sessions invalidated.", id));
    }

    private async Task<ApiUserRecord> CompleteWorkforceAsync(ApiUserRecord user, CancellationToken token) {
        if (!user.WorkforcePending || workforce is null) {
            return user;
        }
        try {
            await workforce.EnsureAsync(user, token);
            var completed = user with { WorkforcePending = false, Version = checked(user.Version + 1) };
            await SaveAsync(completed, user.Version);
            return completed;
        } catch (Exception error) when (error is not OperationCanceledException) {
            logger.LogWarning("Workforce provisioning is pending for account {AccountId}. Failure {Failure}.", user.Id, error.GetType().Name);
            return user;
        }
    }

    public async Task<ApiUserDetails> ResetPasswordAsync(Guid id, ApiUserPasswordResetRequest request, CancellationToken cancellationToken = default) {
        await EnsureAccessAsync(cancellationToken);
        ArgumentNullException.ThrowIfNull(request);
        var current = await FindAsync(id, cancellationToken);
        if (federation?.UsesIdentityProvider(id) == true) {
            throw new InvalidOperationException("The identity provider manages this account's password.");
        }
        var user = current with {
            PasswordHash = passwords.Hash(request.Password),
            PasswordResetRequestedAtUtc = null,
            Version = checked(current.Version + 1),
            AuthenticationRevision = checked(current.AuthenticationRevision + 1),
            UpdatedAtUtc = clock.GetUtcNow()
        };
        cancellationToken.ThrowIfCancellationRequested();
        await SaveAsync(user, request.ExpectedVersion);
        return Complete(user, () => logger.LogInformation("Reset API account {AccountId} password; existing sessions invalidated.", id));
    }

    public async Task DeleteAsync(Guid id, long expectedVersion, CancellationToken cancellationToken = default) {
        await DeleteWithOutcomeAsync(id, expectedVersion, cancellationToken);
    }

    internal async Task<bool> DeleteWithOutcomeAsync(Guid id, long expectedVersion, CancellationToken cancellationToken = default) {
        await EnsureAccessAsync(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        await WriteAsync(id, () => store.DeleteAsync(id, expectedVersion, CancellationToken.None));
        return DiagnosticFailed(() => logger.LogInformation("Deleted API account {AccountId}; existing sessions invalidated.", id));
    }

    private Task SaveAsync(ApiUserRecord user, long? expectedVersion) =>
        WriteAsync(user.Id, () => store.SaveAsync(user, expectedVersion, CancellationToken.None));

    private static async Task WriteAsync(Guid id, Func<Task> write) {
        try {
            await write();
        } catch (Exception exception) when (exception is not (ApiUserConflictException or KeyNotFoundException or ArgumentException)) {
            throw new ApiDurableAcknowledgementException(id, exception.GetType().Name);
        }
    }

    private ApiUserDetails Complete(ApiUserRecord user, Action diagnostic) =>
        ToDetails(user) with { DiagnosticWarning = DiagnosticFailed(diagnostic) };

    private static bool DiagnosticFailed(Action diagnostic) {
        try {
            diagnostic();
            return false;
        } catch (Exception) {
            return true;
        }
    }

    private string ValidateUserName(string? value) {
        var userName = ApiIdentityRules.UserName(value);
        if (userName.ToUpperInvariant() == ApiIdentityRules.NormalizeUserName(options.Value.BootstrapAdmin.UserName)) {
            throw new ApiUserConflictException("This username belongs to the configuration-owned administrator.");
        }
        return userName;
    }

    private async Task<ApiUserRecord> FindAsync(Guid id, CancellationToken cancellationToken) =>
        (await store.ReadAsync(cancellationToken)).FirstOrDefault(user => user.Id == id)
        ?? throw new KeyNotFoundException("The account no longer exists.");

    private async Task EnsureAccessAsync(CancellationToken cancellationToken) {
        if (!await access.CanManageAsync(cancellationToken)) {
            throw new UnauthorizedAccessException("API access administration requires an authorized administrator.");
        }
    }

    private ApiUserDetails ToDetails(ApiUserRecord user) => new(user.Id, user.UserName, user.DisplayName,
        user.Enabled, user.AllowedScopes, user.Version, user.CreatedAtUtc, user.UpdatedAtUtc) {
        FederationManaged = federation?.UsesIdentityProvider(user.Id) == true, RecoveryRequestedAtUtc = user.PasswordResetRequestedAtUtc, WorkforcePartyId = user.WorkforcePartyId, WorkforcePending = user.WorkforcePending
    };
}
