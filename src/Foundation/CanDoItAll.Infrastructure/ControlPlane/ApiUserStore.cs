namespace CanDoItAll.Infrastructure.ControlPlane;

public enum AccountResourceKind { Workflow, Process, Agent }
[Flags]
public enum AccountResourceRights { None = 0, Read = 1, Edit = 2, Execute = 4, Delegate = 8 }
public sealed record AccountResourceGrant(Guid ProfileId, AccountResourceKind Kind, Guid ResourceId, AccountResourceRights Rights) {
    public const int MaximumPerAccount = 4096;
    public const AccountResourceRights AgentWorkspaceMask = AccountResourceRights.Read | AccountResourceRights.Edit | AccountResourceRights.Execute;
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public AccountResourceRights WorkspaceRights { get; init; }
    public bool IsValid => ProfileId != Guid.Empty && ResourceId != Guid.Empty && Enum.IsDefined(Kind) &&
        Rights.HasFlag(AccountResourceRights.Read) && (Rights & ~(AgentWorkspaceMask | AccountResourceRights.Delegate)) == 0 &&
        (WorkspaceRights == 0 || Kind == AccountResourceKind.Agent && (WorkspaceRights & ~(Rights & AgentWorkspaceMask)) == 0);
}

public sealed record ApiUserRecord(
    Guid Id,
    string UserName,
    string NormalizedUserName,
    string DisplayName,
    bool Enabled,
    string PasswordHash,
    IReadOnlyList<string> AllowedScopes,
    long AuthenticationRevision,
    long Version,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc) {
    public IReadOnlyList<AccountResourceGrant> ResourceGrants { get; init; } = [];
    public Guid? WorkforcePartyId { get; init; }
    public bool ExternalWorkforce { get; init; }
    public bool WorkforcePending { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public bool CanSignIn => Enabled && !WorkforcePending;
    public DateTimeOffset? PasswordResetRequestedAtUtc { get; init; }
}

public sealed class ApiUserConflictException(string message) : InvalidOperationException(message);

public enum ApiAuthorityReadFailure {
    NotReady,
    MissingPath,
    UnsafePath,
    InvalidFormat,
    SizeLimit,
    IoFailure
}

public sealed class ApiAuthorityReadException(ApiAuthorityReadFailure failure)
    : IOException($"The API authority store could not be observed ({failure}).") {
    public ApiAuthorityReadFailure Failure { get; } = failure;
}

public sealed record ApiUserAuthorityGeneration {
    public ApiUserAuthorityGeneration(Guid value) {
        if (value == Guid.Empty) {
            throw new ArgumentException("An authority generation is required.", nameof(value));
        }
        Value = value;
    }

    public Guid Value { get; }
}

public sealed record ApiUserStoreSnapshot {
    public ApiUserStoreSnapshot(ApiUserAuthorityGeneration generation, IReadOnlyList<ApiUserRecord> users) {
        ArgumentNullException.ThrowIfNull(generation);
        ArgumentNullException.ThrowIfNull(users);
        Generation = generation;
        Users = Array.AsReadOnly(users.Select(Freeze).ToArray());
    }

    public ApiUserAuthorityGeneration Generation { get; }
    public IReadOnlyList<ApiUserRecord> Users { get; }

    internal static ApiUserRecord Freeze(ApiUserRecord user) {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(user.AllowedScopes);
        return user with { AllowedScopes = Array.AsReadOnly(user.AllowedScopes.ToArray()), ResourceGrants = Array.AsReadOnly(user.ResourceGrants.ToArray()) };
    }
}

public abstract record ApiUserAuthorityObservation {
    private ApiUserAuthorityObservation() { }

    public sealed record Current : ApiUserAuthorityObservation;
    public sealed record Changed : ApiUserAuthorityObservation;
    public sealed record Unavailable(ApiAuthorityReadFailure Failure) : ApiUserAuthorityObservation;
}

public interface IAccountGrantStore {
    Task SaveGrantsAsync(ApiUserRecord account, long expectedVersion, ApiUserAuthorityGeneration generation, CancellationToken token);
}

public interface IApiUserStore {
    Task<IReadOnlyList<ApiUserRecord>> ReadAsync(CancellationToken cancellationToken = default);
    Task EnsureAuthorityFormatAsync(CancellationToken cancellationToken = default);
    Task<ApiUserStoreSnapshot> ReadSnapshotAsync(CancellationToken cancellationToken = default);
    ValueTask<ApiUserAuthorityObservation> ObserveAuthorityAsync(ApiUserAuthorityGeneration expected, CancellationToken cancellationToken = default);
    Task SaveAsync(ApiUserRecord user, long? expectedVersion, CancellationToken cancellationToken = default);
    Task DeleteAsync(Guid id, long expectedVersion, CancellationToken cancellationToken = default);
}
