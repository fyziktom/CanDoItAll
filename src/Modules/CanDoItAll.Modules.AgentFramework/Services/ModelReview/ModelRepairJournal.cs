using System.Security.Cryptography;
using System.Text.Json;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Providers.UI;
using CanDoItAll.Editing;
using CanDoItAll.Infrastructure;
using CanDoItAll.Infrastructure.FileSystem;
using CanDoItAll.Modules.AgentFramework.ProviderManagement;
using Microsoft.AspNetCore.DataProtection;

namespace CanDoItAll.Modules.AgentFramework;

internal sealed record ModelRepairAttempt(Guid Operation, DateTimeOffset StartedAtUtc, Guid Agent, Guid Provider,
    Guid ProviderRevision, DateTimeOffset PreviousRevision, string Previous, string Requested, string Rules,
    ProviderInventoryModel? PreviousListing, ProviderInventoryModel RequestedListing, Guid? Reverses);

internal sealed record ModelRepairRecord(ModelRepairAttempt Attempt, string IntentHash,
    ModelRepairState? State = null, DateTimeOffset? AcceptedRevision = null, DateTimeOffset? FinishedAtUtc = null) {
    private bool Restorable => State is ModelRepairState.Saved or ModelRepairState.SavedWithWarning &&
        AcceptedRevision.HasValue && !string.IsNullOrWhiteSpace(Attempt.Previous) && Attempt.PreviousListing is not null;

    public bool CanRestore(ModelRepairSource current, ModelUse use, string rules) =>
        Restorable && AcceptedRevision == current.Reference.AgentRevision &&
        use.Key == new ModelUseKey(ModelUseKind.AgentChat, Attempt.Agent) && current.Reference.Key == use.Key &&
        current.Reference.ProviderId == Attempt.Provider && current.Revision == Attempt.ProviderRevision && Attempt.Rules == rules &&
        current.Reference.Stored == Attempt.Requested && current.Inventory.Status == ProviderInventoryStatus.Complete &&
        current.Inventory.Models.Contains(Attempt.PreviousListing!) && current.Inventory.Models.Contains(Attempt.RequestedListing) &&
        use.Choices.Any(option => option.Id == Attempt.Previous);

    public bool MatchesRestore(ModelRepairAttempt restore) =>
        Restorable && Attempt.Operation == restore.Reverses && AcceptedRevision == restore.PreviousRevision &&
        Attempt.Agent == restore.Agent && Attempt.ProviderRevision == restore.ProviderRevision && Attempt.Provider == restore.Provider &&
        Attempt.Previous == restore.Requested && Attempt.Requested == restore.Previous &&
        Attempt.PreviousListing == restore.RequestedListing && Attempt.RequestedListing == restore.PreviousListing &&
        Attempt.Rules == restore.Rules;
}

internal sealed class ModelRepairJournal {
    private const int MaximumBytes = 1024 * 1024;
    private const int RetainedResults = 100;
    private static readonly PhysicalFileSystemPathPolicyFactory ReadPolicies = new(PhysicalFileSystemCaseSensitivity.Sensitive);
    private readonly string root;
    private readonly string file;
    private readonly DurableFileWriter writer;
    private readonly IPhysicalFileSystemPathPolicy policy;
    private readonly IDataProtector protector;

    public ModelRepairJournal(string root, Guid database, long generation, string fingerprint, EditingUiGrant grant,
        DurableFileWriter writer, IDataProtectionProvider protection) {
        if (database == Guid.Empty || string.IsNullOrWhiteSpace(fingerprint) || string.IsNullOrWhiteSpace(grant.Actor) ||
            grant.Topic != new EditingTopic(new(EditingScopeKind.Dataset, database, generation), EditingOwner.ProviderModelReview)) {
            throw new UnauthorizedAccessException();
        }
        var organization = WorkspaceScopeDescriptor.Organization(database.ToString("N")).Key;
        var partition = Hash(new { database, fingerprint, organization, grant.Actor });
        this.root = root;
        this.writer = writer;
        policy = ReadPolicies.Create(root);
        file = Path.Combine(root, "agent-model-reviews", partition + ".bin");
        protector = protection.CreateProtector("CanDoItAll.AgentModelReview.v1", partition);
    }

    public async Task<ModelRepairRecord[]> ReadAsync(CancellationToken token) {
        token.ThrowIfCancellationRequested();
        policy.EnsureSafePath(file, allowMissingLeaf: true);
        await using var stream = OpenExisting();
        if (stream is null) {
            return [];
        }
        if (stream.Length is <= 0 or > MaximumBytes) {
            throw new InvalidDataException("Unexpected model review history size.");
        }
        var bytes = new byte[(int)stream.Length];
        await stream.ReadExactlyAsync(bytes, token);
        policy.EnsureSafePath(file);
        return JsonSerializer.Deserialize<ModelRepairRecord[]>(protector.Unprotect(bytes))
            ?? throw new InvalidDataException("Invalid model review history.");
    }

    private FileStream? OpenExisting() {
        try {
            return new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete,
                bufferSize: 4096, useAsync: true);
        } catch (Exception failure) when (failure is FileNotFoundException or DirectoryNotFoundException) {
            return null;
        }
    }

    public Task BeginAsync(ModelRepairAttempt attempt, Func<CancellationToken, ValueTask> authorize, CancellationToken token) =>
        UpdateAsync(records => {
            if (records.Any(record => record.Attempt.Operation == attempt.Operation) ||
                attempt.Reverses.HasValue && !records.Any(record => record.MatchesRestore(attempt))) {
                throw new InvalidOperationException("The original model review operation is unavailable.");
            }
            return [new(attempt, Hash(attempt)), .. records];
        }, authorize, token);

    public Task CompleteAsync(ModelRepairAttempt attempt, ModelRepairState state, DateTimeOffset? accepted,
        DateTimeOffset finished, Func<CancellationToken, ValueTask> authorize, CancellationToken token) =>
        UpdateAsync(records => {
            var index = Array.FindIndex(records, item => item.Attempt == attempt && item.State is null && item.IntentHash == Hash(attempt));
            if (index < 0 || (state is ModelRepairState.Saved or ModelRepairState.SavedWithWarning) != accepted.HasValue ||
                accepted == attempt.PreviousRevision || state == ModelRepairState.Skipped) {
                throw new InvalidOperationException("The model review operation cannot be finalized.");
            }
            records[index] = records[index] with { State = state, AcceptedRevision = accepted, FinishedAtUtc = finished };
            var completed = 0;
            return records.Where(item => item.State is null or ModelRepairState.Unconfirmed || ++completed <= RetainedResults).ToArray();
        }, authorize, token);

    private async Task UpdateAsync(Func<ModelRepairRecord[], ModelRepairRecord[]> update,
        Func<CancellationToken, ValueTask> authorize, CancellationToken token) {
        await authorize(token);
        writer.EnsureDirectory(root, Path.GetDirectoryName(file)!, requirePrivateUnixMode: true);
        await using var coordination = await writer.AcquireCoordinationAsync(root, file + ".mutation.lock",
            TimeSpan.FromSeconds(15), requirePrivateUnixMode: true, token);
        var updated = update(await ReadAsync(token));
        var bytes = protector.Protect(JsonSerializer.SerializeToUtf8Bytes(updated));
        if (bytes.Length > MaximumBytes) {
            throw new InvalidDataException("Model review history requires manual inspection.");
        }
        await authorize(token);
        await writer.WriteBytesAsync(root, file, bytes, DurableFileWriteOptions.Private, token);
    }

    private static string Hash<T>(T value) => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));
}
