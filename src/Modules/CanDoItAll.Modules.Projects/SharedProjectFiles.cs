using System.Data;
using System.Security.Cryptography;
using CanDoItAll.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CanDoItAll.Modules.Projects;

public enum ProjectFileDecision { PinnedContent, Excluded }

public sealed class ProjectMemberFileGrant {
    public ProjectFileDecision Decision { get; set; }
    public Guid ProjectId { get; init; }
    public Guid LifetimeId { get; init; }
    public Guid AccountId { get; init; }
    public Guid NodeId { get; init; }
    public required string ContentHash { get; set; }
    public required string BindingHash { get; set; }
}

internal sealed class ProjectMemberFileGrantConfiguration : IEntityTypeConfiguration<ProjectMemberFileGrant> {
    public void Configure(EntityTypeBuilder<ProjectMemberFileGrant> builder) {
        builder.ToTable("Projects_MemberFileGrants");
        builder.HasKey(row => new { row.ProjectId, row.LifetimeId, row.AccountId, row.NodeId });
        builder.Property(row => row.Decision).HasDefaultValue(ProjectFileDecision.PinnedContent);
        builder.Property(row => row.ContentHash).HasMaxLength(64);
        builder.Property(row => row.BindingHash).HasMaxLength(64);
        builder.HasOne<ProjectMembership>().WithMany().HasForeignKey(row => new { row.ProjectId, row.LifetimeId, row.AccountId })
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed record SharedAttachment(Guid NodeId, string Name, string BindingHash) {
    [System.Text.Json.Serialization.JsonIgnore] public Guid? StorageId { get; init; }
    [System.Text.Json.Serialization.JsonIgnore] public bool ProjectOwned { get; init; }
}
public sealed record SharedAttachmentPage(IReadOnlyList<SharedAttachment> Items, int? NextOffset) {
    public const int Size = 50;
}
public sealed record SharedFileDecision(ProjectFileDecision Kind, string ContentHash, string BindingHash) {
    public static bool CanList(SharedAttachment file, ProjectMemberFileGrant? decision) =>
        decision is null ? file.ProjectOwned : decision.Decision == ProjectFileDecision.PinnedContent && decision.BindingHash == file.BindingHash;

    internal static SharedFileDecision? From(ProjectMemberFileGrant? grant) => grant is null ? null : new(grant.Decision, grant.ContentHash, grant.BindingHash);
}
public sealed record SharedFileAssignment(SharedAttachment File, SharedFileDecision? Decision) {
    public bool Allowed => Decision is null ? File.ProjectOwned : Decision.Kind == ProjectFileDecision.PinnedContent && Decision.BindingHash == File.BindingHash;
}
public sealed record SharedFileAssignments(IReadOnlyList<SharedFileAssignment> Items, int? NextOffset);

public delegate Task ScanSharedAttachment(byte[] content, CancellationToken token);

public sealed record SharedAttachmentContent(SharedAttachment File, byte[] Content) {
    [System.Text.Json.Serialization.JsonIgnore] public bool SupportsTextChange { get; init; }
    [System.Text.Json.Serialization.JsonIgnore] public Func<string, byte[], CancellationToken, Task>? SaveText { get; internal init; }
    public static bool IsText(string name) => Path.GetExtension(name).ToLowerInvariant() is ".txt" or ".md" or ".csv" or ".json" or ".log";
    [System.Text.Json.Serialization.JsonIgnore] public Guid StorageId { get; init; }
    public string ContentHash => Convert.ToHexString(SHA256.HashData(Content));
}

public interface ISharedProjectAttachments {
    Task<SharedAttachmentPage> ListAsync(Guid projectId, IReadOnlyList<Guid>? visible, int offset, CancellationToken token);
    Task<SharedAttachmentPage> ListForMemberAsync(Guid projectId, IReadOnlyDictionary<Guid, ProjectMemberFileGrant> decisions, int offset, int size, CancellationToken token);
    Task<IReadOnlyDictionary<Guid, string>> ReadNodeNamesAsync(Guid projectId, IReadOnlyList<Guid> nodeIds,
        IReadOnlyDictionary<Guid, ProjectMemberFileGrant>? decisions, CancellationToken token);
    Task<SharedAttachmentContent> ReadAsync(Guid projectId, Guid nodeId, CancellationToken token);
    Task ReplaceTextAsync(Guid project, SharedAttachment expected, string expectedHash, byte[] bytes,
        Func<CancellationToken, ValueTask> authorizeCommit, CancellationToken token);
}

public sealed class SharedProjectFileAccess(IDbContextFactory<ProjectsDbContext> contexts, ISharedProjectSession session,
    ISharedProjectAttachments attachments, ScanSharedAttachment scan) {
    public async Task<SharedAttachmentPage> ListAsync(Guid project, Guid lifetime, int offset, CancellationToken token, int size = SharedAttachmentPage.Size) {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfLessThan(size, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(size, SharedAttachmentPage.Size);
        var actor = await session.RequireCurrentAsync(token);
        await using var db = await contexts.CreateDbContextAsync(token);
        await using var transaction = await LockAsync(db, project, token);
        if (!await CanReadFilesAsync(db, actor, project, lifetime, token)) { return new([], null); }
        if (actor is not SharedProjectActor.Member member) {
            return await attachments.ListAsync(project, null, offset, token);
        }
        var grants = await ForMember(db, project, lifetime, member.AccountId).AsNoTracking().ToDictionaryAsync(row => row.NodeId, token);
        return await attachments.ListForMemberAsync(project, grants, offset, size, token);
    }

    public async Task<IReadOnlyDictionary<Guid, string>> ReadNodeNamesAsync(Guid project, Guid lifetime, IReadOnlyList<Guid> nodes, CancellationToken token) {
        var actor = await session.RequireCurrentAsync(token);
        await using var db = await contexts.CreateDbContextAsync(token);
        await using var transaction = await LockAsync(db, project, token);
        if (!await CanReadFilesAsync(db, actor, project, lifetime, token)) { return new Dictionary<Guid, string>(); }
        return await ReadVisibleNamesAsync(db, actor, project, lifetime, nodes, token);
    }

    public async ValueTask RequireVisibleForMutationAsync(Guid project, Guid lifetime, IReadOnlyList<Guid> nodes, CancellationToken token) {
        var actor = await session.RequireCurrentAsync(token);
        await using var db = await contexts.CreateDbContextAsync(token);
        // A committing writer already holds the project lock on its own connection.
        if (!await CanReadFilesAsync(db, actor, project, lifetime, token) ||
            (await ReadVisibleNamesAsync(db, actor, project, lifetime, nodes, token)).Count != nodes.Count) {
            throw new UnauthorizedAccessException("Access to a project attachment changed.");
        }
    }

    private async Task<IReadOnlyDictionary<Guid, string>> ReadVisibleNamesAsync(ProjectsDbContext db,
        SharedProjectActor actor, Guid project, Guid lifetime, IReadOnlyList<Guid> nodes, CancellationToken token) {
        var decisions = actor is SharedProjectActor.Member member ? await ForMember(db, project, lifetime, member.AccountId)
            .Where(row => nodes.Contains(row.NodeId)).AsNoTracking().ToDictionaryAsync(row => row.NodeId, token) : null;
        return await attachments.ReadNodeNamesAsync(project, nodes, decisions, token);
    }

    public async Task<SharedFileAssignments> AssignmentsAsync(Guid project, Guid lifetime, Guid account, int offset, CancellationToken token) {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        var actor = await session.RequireCurrentAsync(token);
        await using var db = await contexts.CreateDbContextAsync(token);
        await using var transaction = await LockAsync(db, project, token);
        await RequireFileManagerAsync(db, actor, project, lifetime, account, token);
        var page = actor is SharedProjectActor.Member manager
            ? await attachments.ListForMemberAsync(project, await ForMember(db, project, lifetime, manager.AccountId).AsNoTracking()
                .ToDictionaryAsync(row => row.NodeId, token), offset, SharedAttachmentPage.Size, token)
            : await attachments.ListAsync(project, null, offset, token);
        var ids = page.Items.Select(file => file.NodeId).ToArray();
        var decisions = await ForMember(db, project, lifetime, account).Where(row => ids.Contains(row.NodeId)).AsNoTracking().ToDictionaryAsync(row => row.NodeId, token);
        return new(page.Items.Select(file => new SharedFileAssignment(file, SharedFileDecision.From(decisions.GetValueOrDefault(file.NodeId)))).ToArray(), page.NextOffset);
    }

    public async Task SetAsync(Guid project, Guid lifetime, Guid account, Guid node, bool allow, CancellationToken token, SharedFileAssignment? observed = null) {
        var actor = await session.RequireCurrentAsync(token);
        await using (var check = await contexts.CreateDbContextAsync(token)) {
            await RequireFileManagerAsync(check, actor, project, lifetime, account, token);
        }
        // Resolve bytes before taking the project gate. The grant is bound to exactly these bytes.
        var approved = allow || actor is SharedProjectActor.Member ? await DownloadAsync(project, lifetime, node, token) : null;
        await using var db = await contexts.CreateDbContextAsync(token);
        await using var transaction = await LockAsync(db, project, token);
        await RequireFileManagerAsync(db, actor, project, lifetime, account, token);
        var grants = db.Set<ProjectMemberFileGrant>();
        var existing = await ForMember(db, project, lifetime, account).SingleOrDefaultAsync(row => row.NodeId == node, token);
        var bound = (await attachments.ListAsync(project, [node], 0, token)).Items.SingleOrDefault() ?? throw new UnauthorizedAccessException();
        if (approved is not null && approved.File.BindingHash != bound.BindingHash) { throw new UnauthorizedAccessException(); }
        if (observed is not null && (observed.File.NodeId != node || observed.File.BindingHash != bound.BindingHash ||
                observed.Decision != SharedFileDecision.From(existing))) {
            throw new SharedProjectAccessConflictException("File access changed. Reopen the project assignment.");
        }
        if (actor is SharedProjectActor.Member manager) {
            var own = await ForMember(db, project, lifetime, manager.AccountId).AsNoTracking().SingleOrDefaultAsync(row => row.NodeId == node, token);
            if (own is null ? !bound.ProjectOwned : own.Decision != ProjectFileDecision.PinnedContent || own.BindingHash != bound.BindingHash || own.ContentHash != approved!.ContentHash) {
                throw new UnauthorizedAccessException();
            }
        }
        if (!allow && !bound.ProjectOwned) {
            if (existing is not null) { grants.Remove(existing); }
        } else {
            if (existing is null) {
                existing = new() { ProjectId = project, LifetimeId = lifetime, AccountId = account, NodeId = node, ContentHash = string.Empty, BindingHash = string.Empty };
                grants.Add(existing);
            }
            existing.Decision = allow ? ProjectFileDecision.PinnedContent : ProjectFileDecision.Excluded;
            existing.ContentHash = allow ? approved!.ContentHash : string.Empty;
            existing.BindingHash = bound.BindingHash;
        }
        await db.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
    }

    public Task<SharedAttachmentContent> DownloadAsync(Guid project, Guid lifetime, Guid node, CancellationToken token) =>
        ReadAsync(project, lifetime, node, ProjectWorkspaceFeatures.Files, token);

    public Task<SharedAttachmentContent> ReadForModelAsync(Guid project, Guid lifetime, Guid node, CancellationToken token) =>
        ReadAsync(project, lifetime, node, ProjectWorkspaceAccess.ModelFileAccess, token);

    private async Task<SharedAttachmentContent> ReadAsync(Guid project, Guid lifetime, Guid node, ProjectWorkspaceFeatures required, CancellationToken token) {
        var actor = await session.RequireCurrentAsync(token);
        await using var db = await contexts.CreateDbContextAsync(token);
        async Task<ProjectMemberFileGrant?> AuthorizeAsync() {
            if (!await CanReadFilesAsync(db, actor, project, lifetime, token, required)) {
                throw new UnauthorizedAccessException();
            }
            if (actor is not SharedProjectActor.Member member) { return null; }
            var decision = await ForMember(db, project, lifetime, member.AccountId).AsNoTracking().SingleOrDefaultAsync(row => row.NodeId == node, token);
            if (decision is { Decision: ProjectFileDecision.PinnedContent }) { return decision; }
            if (decision is not null || (await attachments.ListAsync(project, [node], 0, token)).Items.SingleOrDefault()?.ProjectOwned != true) {
                throw new UnauthorizedAccessException();
            }
            return null;
        }
        var expected = await AuthorizeAsync();
        var content = await attachments.ReadAsync(project, node, token);
        await using var transaction = await LockAsync(db, project, token);
        var current = await AuthorizeAsync();
        var attached = await attachments.ListAsync(project, [node], 0, token);
        if (current?.ContentHash != expected?.ContentHash || current?.BindingHash != expected?.BindingHash ||
                attached.Items.SingleOrDefault()?.BindingHash != content.File.BindingHash ||
                current is not null && (current.ContentHash != content.ContentHash || current.BindingHash != content.File.BindingHash)) {
            throw new UnauthorizedAccessException();
        }
        if (required == ProjectWorkspaceFeatures.Files && current is null && content.SupportsTextChange &&
            await CanReadFilesAsync(db, actor, project, lifetime, token, ProjectWorkspaceAccess.ChangeFileContent)) {
            var attachment = content.File;
            return content with { SaveText = (hash, bytes, ct) => SaveTextAsync(actor, project, lifetime, attachment, hash, bytes, ct) };
        }
        return content;
    }

    private async Task SaveTextAsync(SharedProjectActor actor, Guid project, Guid lifetime, SharedAttachment file,
        string expectedHash, byte[] content, CancellationToken token) {
        await using var db = await contexts.CreateDbContextAsync(token);
        async ValueTask AuthorizeAsync(CancellationToken ct) {
            if (!await CanReadFilesAsync(db, actor, project, lifetime, ct, ProjectWorkspaceAccess.ChangeFileContent) ||
                actor is SharedProjectActor.Member member && await ForMember(db, project, lifetime, member.AccountId)
                    .AnyAsync(grant => grant.NodeId == file.NodeId, ct)) {
                throw new UnauthorizedAccessException();
            }
        }
        await AuthorizeAsync(token);
        var bytes = content.ToArray();
        await scan(bytes, token);
        await using var transaction = await LockAsync(db, project, token);
        await AuthorizeAsync(token);
        await attachments.ReplaceTextAsync(project, file, expectedHash, bytes, AuthorizeAsync, token);
    }

    public async Task<SharedAttachment?> FindAsync(Guid project, Guid lifetime, Guid node, CancellationToken token) {
        var actor = await session.RequireCurrentAsync(token);
        await using var db = await contexts.CreateDbContextAsync(token);
        await using var transaction = await LockAsync(db, project, token);
        if (!await CanReadFilesAsync(db, actor, project, lifetime, token)) { return null; }
        var result = await attachments.ListAsync(project, [node], 0, token);
        var file = result.Items.SingleOrDefault();
        if (file is null || actor is not SharedProjectActor.Member member) { return file; }
        var decision = await ForMember(db, project, lifetime, member.AccountId).AsNoTracking().SingleOrDefaultAsync(row => row.NodeId == node, token);
        if (!SharedFileDecision.CanList(file, decision)) { return null; }
        return file;
    }

    private async Task RequireFileManagerAsync(ProjectsDbContext db, SharedProjectActor actor, Guid project, Guid lifetime, Guid account, CancellationToken token) {
        if (!await CanReadFilesAsync(db, actor, project, lifetime, token)) { throw new UnauthorizedAccessException(); }
        var members = db.Set<ProjectMembership>().AsNoTracking().Where(row => row.ProjectId == project && row.LifetimeId == lifetime);
        var target = await members.SingleOrDefaultAsync(row => row.AccountId == account, token)
            ?? throw new InvalidOperationException("Select a current project member.");
        if (actor is SharedProjectActor.Member manager && (!manager.CanDelegate || manager.AccountId == account || target.Role == ProjectMemberRole.Manager ||
                !await members.AnyAsync(row => row.AccountId == manager.AccountId && row.Role == ProjectMemberRole.Manager, token))) {
            throw new UnauthorizedAccessException();
        }
    }

    private async Task<bool> CanReadFilesAsync(ProjectsDbContext db, SharedProjectActor actor, Guid project, Guid lifetime,
        CancellationToken token, ProjectWorkspaceFeatures required = ProjectWorkspaceFeatures.Files) {
        if (actor is SharedProjectActor.Member { CanReadProjects: false } || actor != await session.RequireCurrentAsync(token) ||
                !await db.Set<Project>().AsNoTracking().AnyAsync(row => row.Id == project && row.LifetimeId == lifetime, token)) {
            throw new UnauthorizedAccessException();
        }
        if (actor is not SharedProjectActor.Member member) { return true; }
        var membership = await db.Set<ProjectMembership>().AsNoTracking().SingleOrDefaultAsync(row =>
            row.ProjectId == project && row.LifetimeId == lifetime && row.AccountId == member.AccountId, token);
        if (membership is null && !(member.AllProjects && member.CanEditMetadata)) { throw new UnauthorizedAccessException(); }
        var ceiling = ProjectWorkspaceAccess.AccountCeiling(member.CanEditStructure, member.CanEditMetadata);
        return ProjectWorkspaceAccess.Effective(membership?.Role ?? ProjectMemberRole.Editor, membership?.Features, ceiling).HasFlag(required);
    }

    private static IQueryable<ProjectMemberFileGrant> ForMember(ProjectsDbContext db, Guid project, Guid lifetime, Guid account) =>
        db.Set<ProjectMemberFileGrant>().Where(row => row.ProjectId == project && row.LifetimeId == lifetime && row.AccountId == account);

    private static async Task<Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction> LockAsync(ProjectsDbContext db, Guid project, CancellationToken token) {
        var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, token);
        try {
            await SerializableMutationScope.AcquireRelationalScopeLocksAsync(db, [ProjectMutationScopeKeys.ForProject(project)], token);
            return transaction;
        } catch {
            await transaction.DisposeAsync();
            throw;
        }
    }
}
