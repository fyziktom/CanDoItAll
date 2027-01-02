using System.Text.Json;
using System.Text.Json.Serialization;
using CanDoItAll.Infrastructure;
using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Infrastructure.FileSystem;
using CanDoItAll.Modules.Collaboration;
using Microsoft.Extensions.Options;

namespace CanDoItAll.Web.Collaboration;

internal sealed record ConversationSearchSettingsSnapshot(ConversationSearchPolicy Configured, ConversationSearchPolicy? Override) {
    public ConversationSearchPolicy Effective { get; } = (Override ?? Configured) with { };
}

internal sealed class ConversationSearchPolicies : IConversationSearchPolicy {
    internal static readonly string InvalidLimits =
        $"TagSearch requires {ConversationSearchPolicy.MinimumLifetimeSeconds}–{ConversationSearchPolicy.MaximumLifetimeSeconds} seconds " +
        $"and {ConversationSearchPolicy.MinimumPages}–{ConversationSearchPolicy.MaximumPages} pages.";
    internal const string FileName = "conversation-search.json";
    private const int SchemaVersion = 1;
    private const int MaximumBytes = 4096;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) {
        RespectRequiredConstructorParameters = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };
    private sealed record Limits(int LifetimeSeconds, int MaxPages);
    private sealed record Document(int Version, Limits? Override);
    private readonly DurableFileWriter writer;
    private readonly IPhysicalFileSystemPathPolicyFactory paths;
    private readonly string root;
    private readonly string file;
    private volatile ConversationSearchSettingsSnapshot snapshot;

    public ConversationSearchPolicies(IOptions<ConversationDefaults> options, IControlPlanePathResolver control,
        DurableFileWriter writer, IPhysicalFileSystemPathPolicyFactory paths) {
        this.writer = writer;
        this.paths = paths;
        root = control.ResolveRootPath();
        file = Path.Combine(root, FileName);
        snapshot = new(options.Value.TagSearch, ReadOverride());
    }

    public ConversationSearchPolicy Current => snapshot.Effective;
    internal ConversationSearchSettingsSnapshot Snapshot => snapshot;

    internal async Task<ConversationSearchSettingsSnapshot?> SaveAsync(ConversationSearchSettingsSnapshot expected,
        ConversationSearchPolicy? policy, Func<CancellationToken, ValueTask> authorize, CancellationToken token) {
        if (policy is { IsValid: false }) {
            throw new ArgumentOutOfRangeException(nameof(policy), InvalidLimits);
        }
        var options = DurableFileWriteOptions.Private;
        await using var lease = await writer.AcquireCoordinationAsync(root, file + ".mutation.lock", options.LockTimeout,
            requirePrivateUnixMode: true, token);
        var persisted = ReadOverride();
        if (persisted != snapshot.Override) {
            snapshot = new(snapshot.Configured, persisted);
        }
        if (!ReferenceEquals(snapshot, expected)) {
            return null;
        }
        var document = new Document(SchemaVersion, policy is null ? null : new(policy.LifetimeSeconds, policy.MaxPages));
        await writer.WriteBytesAsync(root, file, JsonSerializer.SerializeToUtf8Bytes(document, Json), options, token, authorize);
        snapshot = new(expected.Configured, policy);
        return snapshot;
    }

    private ConversationSearchPolicy? ReadOverride() {
        paths.Create(root).EnsureSafePath(file, allowMissingLeaf: true);
        try {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (stream.Length is <= 0 or > MaximumBytes) {
                throw new InvalidDataException("Invalid conversation search settings size.");
            }
            var bytes = new byte[(int)stream.Length];
            stream.ReadExactly(bytes);
            if (JsonSerializer.Deserialize<Document>(bytes, Json) is not { Version: SchemaVersion } document) {
                throw new InvalidDataException("Unsupported conversation search settings version.");
            }
            if (document.Override is not { } limits) {
                return null;
            }
            var policy = new ConversationSearchPolicy { LifetimeSeconds = limits.LifetimeSeconds, MaxPages = limits.MaxPages };
            return policy.IsValid ? policy : throw new InvalidDataException(InvalidLimits);
        } catch (FileNotFoundException) {
            return null;
        } catch (JsonException ex) {
            throw new InvalidDataException("Invalid conversation search settings document.", ex);
        }
    }
}

internal sealed class ConversationSearchAdministration(ConversationSearchPolicies store, IConversationAccounts accounts,
    SharedProjectWebSession? shared = null) {
    public async Task<ConversationSearchSettingsSnapshot> ReadAsync(CancellationToken token) {
        await AuthorizeAsync(token);
        return store.Snapshot;
    }

    public async Task<ConversationSearchSettingsSnapshot?> SaveAsync(ConversationSearchSettingsSnapshot expected,
        ConversationSearchPolicy? policy, CancellationToken token) {
        await AuthorizeAsync(token);
        return await store.SaveAsync(expected, policy, AuthorizeAsync, token);
    }

    private async ValueTask AuthorizeAsync(CancellationToken token) {
        if (shared is not null) {
            var (credential, account) = await shared.RequireBrowserSessionAsync(token);
            if (account.IsAdministrator && credential.Kind == ApiCredentialKind.AdministratorSession) {
                return;
            }
        } else if (accounts.IsPersonal) {
            await accounts.RequireCurrentAsync(token);
            return;
        }
        throw new UnauthorizedAccessException();
    }
}
