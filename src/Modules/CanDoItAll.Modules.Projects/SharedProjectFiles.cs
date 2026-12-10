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
    [System.Text.Json.Serialization.JsonIgnore] public bool ProjectOwned { get; init; }
}
public sealed record SharedAttachmentPage(IReadOnlyList<SharedAttachment> Items, int? NextOffset) {
    public const int Size = 50;
}
public sealed record SharedAttachmentContent(SharedAttachment File, byte[] Content) {
    public string ContentHash => Convert.ToHexString(SHA256.HashData(Content));
}

public interface ISharedProjectAttachments {
    Task<SharedAttachmentPage> ListAsync(Guid projectId, IReadOnlyList<Guid>? visible, int offset, CancellationToken token);
    Task<SharedAttachmentPage> ListForMemberAsync(Guid projectId, IReadOnlyDictionary<Guid, ProjectMemberFileGrant> decisions, int offset, int size, CancellationToken token);
    Task<SharedAttachmentContent> ReadAsync(Guid projectId, Guid nodeId, CancellationToken token);
}

public sealed class SharedProjectFileAccess(IDbContextFactory<ProjectsDbContext> contexts, ISharedProjectSession session,
    ISharedProjectAttachments attachments) {
    public async Task<SharedAttachmentPage> ListAsync(Guid project, Guid lifetime, int offset, CancellationToken token, int size = SharedAttachmentPage.Size) {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfLessThan(size, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(size, SharedAttachmentPage.Size);
        var actor = await session.RequireCurrentAsync(token);
        await using var db = await contexts.CreateDbContextAsync(token);
        await using var transaction = await LockAsync(db, project, token);
        await RequireAsync(db, actor, project, lifetime, token);
        if (actor is not SharedProjectActor.Member member) {
            return await attachments.ListAsync(project, null, offset, token);
        }
        var grants = await ForMember(db, project, lifetime, member.AccountId).AsNoTracking().ToDictionaryAsync(row => row.NodeId, token);
        return await attachments.ListForMemberAsync(project, grants, offset, size, token);
    }

    public async Task SetAsync(Guid project, Guid lifetime, Guid account, Guid node, bool allow, CancellationToken token) {
        if (await session.RequireCurrentAsync(token) is not SharedProjectActor.Administrator admin) {
            throw new UnauthorizedAccessException();
        }
        // Resolve bytes before taking the project gate. The grant is bound to exactly these bytes.
        var approved = allow ? await attachments.ReadAsync(project, node, token) : null;
        await using var db = await contexts.CreateDbContextAsync(token);
        await using var transaction = await LockAsync(db, project, token);
        await RequireAsync(db, admin, project, lifetime, token);
        if (!await db.Set<ProjectMembership>().AnyAsync(row => row.ProjectId == project && row.LifetimeId == lifetime && row.AccountId == account, token)) {
            throw new InvalidOperationException("Select a current project member.");
        }
        var grants = db.Set<ProjectMemberFileGrant>();
        var existing = await ForMember(db, project, lifetime, account).SingleOrDefaultAsync(row => row.NodeId == node, token);
        var bound = (await attachments.ListAsync(project, [node], 0, token)).Items.SingleOrDefault() ?? throw new UnauthorizedAccessException();
        if (approved is not null && approved.File.BindingHash != bound.BindingHash) { throw new UnauthorizedAccessException(); }
        if (approved is null && !bound.ProjectOwned) {
            if (existing is not null) { grants.Remove(existing); }
        } else {
            if (existing is null) {
                existing = new() { ProjectId = project, LifetimeId = lifetime, AccountId = account, NodeId = node, ContentHash = string.Empty, BindingHash = string.Empty };
                grants.Add(existing);
            }
            existing.Decision = approved is null ? ProjectFileDecision.Excluded : ProjectFileDecision.PinnedContent;
            existing.ContentHash = approved?.ContentHash ?? string.Empty;
            existing.BindingHash = bound.BindingHash;
        }
        await db.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
    }

    public async Task<SharedAttachmentContent> DownloadAsync(Guid project, Guid lifetime, Guid node, CancellationToken token) {
        var actor = await session.RequireCurrentAsync(token);
        await using var db = await contexts.CreateDbContextAsync(token);
        async Task<ProjectMemberFileGrant?> AuthorizeAsync() {
            await RequireAsync(db, actor, project, lifetime, token);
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
        return content;
    }

    public async Task<SharedAttachment?> FindAsync(Guid project, Guid lifetime, Guid node, CancellationToken token) {
        var actor = await session.RequireCurrentAsync(token);
        await using var db = await contexts.CreateDbContextAsync(token);
        await using var transaction = await LockAsync(db, project, token);
        await RequireAsync(db, actor, project, lifetime, token);
        var result = await attachments.ListAsync(project, [node], 0, token);
        var file = result.Items.SingleOrDefault();
        if (file is null || actor is not SharedProjectActor.Member member) { return file; }
        var decision = await ForMember(db, project, lifetime, member.AccountId).AsNoTracking().SingleOrDefaultAsync(row => row.NodeId == node, token);
        if (decision is null ? !file.ProjectOwned : decision.Decision != ProjectFileDecision.PinnedContent || decision.BindingHash != file.BindingHash) { return null; }
        return file;
    }

    private async Task RequireAsync(ProjectsDbContext db, SharedProjectActor actor, Guid project, Guid lifetime, CancellationToken token) {
        if (actor is SharedProjectActor.Member { CanReadProjects: false } || actor != await session.RequireCurrentAsync(token) || !await db.Set<Project>().AsNoTracking()
                .AnyAsync(row => row.Id == project && row.LifetimeId == lifetime, token) ||
                actor is SharedProjectActor.Member member && !(member.AllProjects && member.CanEditMetadata) && !await db.Set<ProjectMembership>().AsNoTracking()
                .AnyAsync(row => row.ProjectId == project && row.LifetimeId == lifetime && row.AccountId == member.AccountId, token)) {
            throw new UnauthorizedAccessException();
        }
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
