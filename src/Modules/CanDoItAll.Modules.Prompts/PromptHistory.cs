using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;

namespace CanDoItAll.Modules.Prompts;

public sealed record PromptAuditActor(PromptActorKind Kind, string? Id = null, string? Name = null) {
    internal static readonly PromptAuditActor Service = new(PromptActorKind.InternalService);
}

public interface IPromptAuditIdentity {
    ValueTask<PromptAuditActor> ResolveAsync(CancellationToken cancellationToken);
}

internal static class PromptAudit {
    internal static void Stage(PromptsDbContext db, PromptArtifact prompt, PromptChangeKind kind, PromptAuditActor actor) {
        var entry = db.Entry(prompt);
        var original = entry.State == EntityState.Added ? null : entry.Property(p => p.CurrentDraftText).OriginalValue;
        db.Add(Record(actor, prompt.Id, kind, prompt.UpdatedAtUtc, prompt.CurrentVersionNumber,
            original, prompt.CurrentDraftText));
    }

    internal static void StageSuite(PromptsDbContext db, PromptTestSuiteRecord suite, PromptAuditActor actor) {
        var entry = db.Entry(suite);
        var created = entry.State == EntityState.Added;
        var original = created ? null : entry.Property(s => s.DraftJson).OriginalValue;
        var kind = created ? PromptChangeKind.SuiteCreated
            : suite.HasUnpublishedChanges ? PromptChangeKind.SuiteSaved : PromptChangeKind.SuitePublished;
        db.Add(Record(actor, suite.SuiteId, kind, suite.UpdatedAtUtc, suite.LatestVersion, original,
            suite.DraftJson, suite.OwnerKey, suite.Revision));
    }

    private static PromptChangeRecord Record(PromptAuditActor actor, Guid id, PromptChangeKind kind,
        DateTimeOffset atUtc, int version, string? before, string after, string? owner = null, int? revision = null) {
        var digest = Digest(after);
        return new() {
            TargetId = id,
            SuiteOwner = owner,
            Kind = kind,
            AtUtc = atUtc,
            Version = version,
            Revision = revision,
            ActorKind = actor.Kind,
            ActorId = actor.Id,
            ActorName = actor.Name,
            PreviousDigest = before is null ? null : before == after ? digest : Digest(before),
            Digest = digest
        };
    }

    private static string Digest(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
}

internal sealed class PromptHistory(IDbContextFactory<PromptsDbContext> factory, IPromptTestSuiteAccess access) : IPromptHistory {
    private const int PageSize = PromptChangePage.PageSize;

    public Task<PromptChangePage> GalleryAsync(Guid? promptId, int offset, CancellationToken cancellationToken)
        => ReadAsync(promptId, false, offset, cancellationToken);

    public Task<PromptChangePage> SuiteAsync(Guid suiteId, int offset, CancellationToken cancellationToken)
        => ReadAsync(suiteId, true, offset, cancellationToken);

    private async Task<PromptChangePage> ReadAsync(Guid? id, bool suite, int offset, CancellationToken cancellationToken) {
        if (offset < 0 || id == Guid.Empty) {
            throw new ArgumentOutOfRangeException(nameof(offset), "Use a nonempty identifier and a nonnegative offset.");
        }
        var owner = await access.RequireAsync(!suite, cancellationToken);
        if (string.IsNullOrWhiteSpace(owner.Key)) {
            throw new UnauthorizedAccessException("History requires a verified identity.");
        }
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        var key = suite ? owner.Key : null;
        var query = db.Set<PromptChangeRecord>().AsNoTracking().Where(row => row.SuiteOwner == key);
        if (id.HasValue) {
            query = query.Where(row => row.TargetId == id.Value);
        }
        var page = await query.OrderByDescending(row => row.AtUtc).ThenByDescending(row => row.Id)
            .Skip(offset).Take(PageSize + 1)
            .Select(row => new PromptChange(row.Id, row.AtUtc, row.TargetId,
                suite ? null : db.Set<PromptArtifact>().Where(p => p.Id == row.TargetId).Select(p => p.Title).FirstOrDefault(),
                row.Kind, row.Version, row.Revision, row.ActorKind, row.ActorId, row.ActorName, row.PreviousDigest, row.Digest))
            .ToListAsync(cancellationToken);
        if (owner != await access.RequireAsync(!suite, cancellationToken)) {
            throw new UnauthorizedAccessException("History access changed.");
        }
        return new(page.Take(PageSize).ToArray(), page.Count > PageSize);
    }
}
