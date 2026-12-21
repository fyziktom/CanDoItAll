using System.Text.Json;
using CanDoItAll.Infrastructure.Persistence;
using CanDoItAll.SharedKernel;
using Microsoft.EntityFrameworkCore;
using static CanDoItAll.Modules.Prompts.PromptTestSuiteLimits;

namespace CanDoItAll.Modules.Prompts;

public readonly record struct PromptTestSuiteOwner(string Key, PromptAuditActor? Actor = null);

public interface IPromptTestSuiteAccess {
    ValueTask<PromptTestSuiteOwner> RequireAsync(bool write, CancellationToken cancellationToken);
}

internal sealed class UnavailablePromptTestSuiteAccess : IPromptTestSuiteAccess {
    public ValueTask<PromptTestSuiteOwner> RequireAsync(bool write, CancellationToken cancellationToken)
        => throw new UnauthorizedAccessException("Test suites require a verified Gallery owner.");
}

public sealed class PromptTestSuiteService(
    IDbContextFactory<PromptsDbContext> factory,
    IPromptTestSuiteAccess access,
    PromptGalleryChanges changes,
    IClock clock) : IPromptTestSuiteService {

    public async Task<PromptTestSuitePage> ListAsync(int offset, int limit, CancellationToken cancellationToken = default) {
        if (offset < 0 || limit is < 1 or > MaximumPageSize) {
            throw Invalid($"Use a nonnegative offset and a page size from 1 to {MaximumPageSize}.");
        }
        var owner = await RequireOwnerAsync(false, cancellationToken);
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        var query = db.Set<PromptTestSuiteRecord>().AsNoTracking().Where(row => row.OwnerKey == owner.Key);
        var count = await query.CountAsync(cancellationToken);
        var items = await query.OrderByDescending(row => row.UpdatedAtUtc).ThenBy(row => row.SuiteId)
            .Skip(offset).Take(limit)
            .Select(row => new PromptTestSuiteSummary(row.SuiteId, row.Title, row.Revision, row.LatestVersion,
                row.HasUnpublishedChanges, row.CaseCount, row.UpdatedAtUtc))
            .ToListAsync(cancellationToken);
        await RevalidateAsync(owner, false, cancellationToken);
        return new(items, count);
    }

    public async Task<PromptTestSuiteSnapshot> GetAsync(Guid suiteId, int? version = null,
        CancellationToken cancellationToken = default) {
        if (suiteId == Guid.Empty || version is <= 0) {
            throw Invalid("Select a suite and a positive version, or omit the version for the draft.");
        }
        var owner = await RequireOwnerAsync(false, cancellationToken);
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        var query = db.Set<PromptTestSuiteRecord>().AsNoTracking()
            .Where(row => row.OwnerKey == owner.Key && row.SuiteId == suiteId);
        var result = await query.Select(row => new {
            Summary = new PromptTestSuiteSummary(row.SuiteId, row.Title, row.Revision, row.LatestVersion,
                row.HasUnpublishedChanges, row.CaseCount, row.UpdatedAtUtc),
            Json = version == null ? row.DraftJson : db.Set<PromptTestSuiteVersionRecord>()
                .Where(item => item.OwnerKey == row.OwnerKey && item.SuiteId == row.SuiteId && item.Version == version)
                .Select(item => item.ContentJson).SingleOrDefault()
        }).SingleOrDefaultAsync(cancellationToken);
        if (result?.Json is null) {
            throw Missing();
        }
        await RevalidateAsync(owner, false, cancellationToken);
        return new(result.Summary, ReadContent(result.Json), version);
    }

    public async Task<PromptTestSuiteSnapshot> SaveAsync(SavePromptTestSuite request,
        CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(request);
        if (request.SuiteId == Guid.Empty || request.ExpectedRevision < 0) {
            throw Invalid("Supply a nonempty suite ID and a nonnegative expected revision.");
        }
        var content = PrepareContent(request.Content);
        var owner = await RequireOwnerAsync(true, cancellationToken);
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        var row = await db.Set<PromptTestSuiteRecord>().FindAsync([owner.Key, request.SuiteId], cancellationToken);
        if (row is null) {
            if (request.ExpectedRevision != 0) {
                throw Missing();
            }
            row = new() { OwnerKey = owner.Key, SuiteId = request.SuiteId };
            db.Add(row);
        }
        if (row.Revision != request.ExpectedRevision) {
            throw Conflict();
        }
        await RequireSourcesAsync(db, content, cancellationToken);
        row.Title = content.Title;
        row.CaseCount = content.Cases.Count;
        row.DraftJson = JsonSerializer.Serialize(content);
        row.HasUnpublishedChanges = true;
        await CommitAsync(db, owner, row, cancellationToken);
        return new(Summary(row), content, null);
    }

    public async Task<PromptTestSuiteSnapshot> PublishAsync(PublishPromptTestSuite request,
        CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(request);
        if (request.SuiteId == Guid.Empty || request.ExpectedRevision < 1) {
            throw Invalid("Select a saved draft and supply its positive revision.");
        }
        var owner = await RequireOwnerAsync(true, cancellationToken);
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        var row = await db.Set<PromptTestSuiteRecord>().FindAsync([owner.Key, request.SuiteId], cancellationToken)
            ?? throw Missing();
        if (row.Revision != request.ExpectedRevision || !row.HasUnpublishedChanges) {
            throw Conflict();
        }
        var content = ReadContent(row.DraftJson);
        await RequireSourcesAsync(db, content, cancellationToken);
        row.LatestVersion++;
        row.HasUnpublishedChanges = false;
        db.Add(new PromptTestSuiteVersionRecord {
            OwnerKey = owner.Key,
            SuiteId = row.SuiteId,
            Version = row.LatestVersion,
            ContentJson = row.DraftJson,
            PublishedAtUtc = clock.GetUtcNow()
        });
        await CommitAsync(db, owner, row, cancellationToken);
        return new(Summary(row), content, row.LatestVersion);
    }

    private async Task CommitAsync(PromptsDbContext db, PromptTestSuiteOwner owner,
        PromptTestSuiteRecord row, CancellationToken cancellationToken) {
        row.Revision = checked(row.Revision + 1);
        row.UpdatedAtUtc = clock.GetUtcNow();
        await RevalidateAsync(owner, true, cancellationToken);
        await changes.DemandCommitAsync(cancellationToken);
        PromptAudit.StageSuite(db, row, owner.Actor ?? PromptAuditActor.Service);
        try {
            await db.SaveChangesAsync(cancellationToken);
        } catch (DbUpdateConcurrencyException) {
            throw Conflict();
        } catch (DbUpdateException error) when (DbUpdateExceptionClassifier.IsUniqueConstraintViolation(error)) {
            throw Conflict();
        }
    }

    private async ValueTask<PromptTestSuiteOwner> RequireOwnerAsync(bool write, CancellationToken cancellationToken) {
        var owner = await access.RequireAsync(write, cancellationToken);
        if (string.IsNullOrWhiteSpace(owner.Key)) {
            throw new UnauthorizedAccessException("Test suites require a verified Gallery owner.");
        }
        return owner;
    }

    private async Task RevalidateAsync(PromptTestSuiteOwner owner, bool write, CancellationToken cancellationToken) {
        if (owner != await RequireOwnerAsync(write, cancellationToken)) {
            throw new UnauthorizedAccessException("The Gallery owner has changed.");
        }
    }

    private static async Task RequireSourcesAsync(PromptsDbContext db, PromptTestSuiteContent content,
        CancellationToken cancellationToken) {
        var pinned = content.Cases.Where(item => item.PromptVersionId.HasValue).ToArray();
        if (pinned.Length == 0) {
            return;
        }
        var ids = pinned.Select(item => item.PromptVersionId!.Value).Distinct().ToArray();
        var sources = await (
            from version in db.Set<PromptVersion>()
            join prompt in db.Set<PromptArtifact>() on version.PromptArtifactId equals prompt.Id
            where ids.Contains(version.Id) && !prompt.IsArchived && version.KindSnapshot == PromptGalleryItemKind.FullPrompt
            select new { version.Id, version.Content }
        ).ToDictionaryAsync(version => version.Id, version => version.Content, cancellationToken);
        if (pinned.Any(item => !sources.TryGetValue(item.PromptVersionId!.Value, out var text) || text != item.Input)) {
            throw Invalid("Each linked input must match an available full prompt version exactly.");
        }
    }

    internal static PromptTestSuiteContent PrepareContent(PromptTestSuiteContent content) {
        if (string.IsNullOrWhiteSpace(content?.Title) || content.Title.Length > MaximumTitleLength || content.Title.Contains('\0')) {
            throw Invalid($"Supply a title of up to {MaximumTitleLength} characters.");
        }
        if (content.Cases is null || content.Cases.Count is < 1 or > MaximumCases) {
            throw Invalid($"Supply between 1 and {MaximumCases} test cases.");
        }
        var cases = new PromptTestCase[content.Cases.Count];
        var ids = new HashSet<Guid>();
        var size = content.Title.Length;
        for (var i = 0; i < cases.Length; i++) {
            var item = content.Cases[i];
            if (item is null || item.CaseId == Guid.Empty || !ids.Add(item.CaseId)) {
                throw Invalid($"Case {i + 1} requires a unique nonempty ID.");
            }
            if (item.PromptVersionId == Guid.Empty || string.IsNullOrWhiteSpace(item.Input) || item.Input.Length > MaximumInputLength) {
                throw Invalid($"Check the prompt version and input of up to {MaximumInputLength} characters in case {i + 1}.");
            }
            if (PromptAnswerGrading.Validate(item.Answers, item.Match) is { } error) {
                throw Invalid($"Case {i + 1}. {error}");
            }
            size += item.Input.Length + item.Answers.Sum(answer => answer.Text.Length);
            if (size > MaximumContentLength) {
                throw Invalid($"Combined suite text exceeds {MaximumContentLength} characters.");
            }
            cases[i] = item with { Answers = item.Answers.ToArray() };
        }
        return new(content.Title.Trim(), cases);
    }

    private static PromptTestSuiteContent ReadContent(string json)
        => JsonSerializer.Deserialize<PromptTestSuiteContent>(json)
            ?? throw new InvalidDataException("The stored test suite is missing its content.");

    private static PromptTestSuiteSummary Summary(PromptTestSuiteRecord row)
        => new(row.SuiteId, row.Title, row.Revision, row.LatestVersion, row.HasUnpublishedChanges, row.CaseCount, row.UpdatedAtUtc);

    private static PromptTestSuiteException Invalid(string message) => new(PromptTestSuiteFailure.Invalid, message);

    private static PromptTestSuiteException Missing()
        => new(PromptTestSuiteFailure.NotFound, "The test suite or version is unavailable.");

    private static PromptTestSuiteException Conflict()
        => new(PromptTestSuiteFailure.Conflict, "The draft changed or has already been published. Reload the current suite.");
}
