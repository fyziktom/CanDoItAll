using System.Text;
using CanDoItAll.Modules.Collaboration;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CanDoItAll.Tests.Integration.Runtime;

public sealed class PrivateConversationArchiveTests {
    [Fact]
    public async Task Export_is_repeatable_and_reviewed_import_cannot_forge_authorship_or_modify_the_live_chat() {
        await using var app = await TestApplication.CreateAsync();
        var contexts = app.Services.GetRequiredService<IDbContextFactory<PrivateConversationDbContext>>();
        var a = new Account("Anna");
        var b = new Account("Ben");
        a.Other = b.Actor;
        var owner = new PrivateConversationService(contexts, a, a, TimeProvider.System);
        var reader = new PrivateConversationService(contexts, b, b, TimeProvider.System);
        var id = await owner.StartAsync(new(Guid.NewGuid(), ConversationKind.Group, "Team review", [b.Actor.UserId]));
        await owner.SendAsync(new(id, Guid.NewGuid(), "Before admission"));
        await reader.ChangeMembershipAsync(Assert.Single(await reader.ListAsync()).MembershipKey, ConversationMembershipChange.Accept);
        var membership = (await reader.OpenAsync(id))!.Summary.MembershipId;
        var reference = new ConversationReference(ConversationTargetKind.Project, Guid.NewGuid(), LifetimeId: Guid.NewGuid());
        var message = await owner.SendAsync(new(id, Guid.NewGuid(), "Visible answer", reference));
        await reader.TagAsync(id, message, "Review");
        var service = new ConversationArchiveService(contexts, b);

        var bytes = await service.ExportAsync(id, membership);
        Assert.Equal(bytes, await service.ExportAsync(id, membership));
        var json = Encoding.UTF8.GetString(bytes);
        Assert.DoesNotContain("Before admission", json, StringComparison.Ordinal);
        Assert.DoesNotContain(reference.Id.ToString("D"), json, StringComparison.Ordinal);
        Assert.DoesNotContain(a.Actor.UserId.ToString("D"), json, StringComparison.Ordinal);
        Assert.DoesNotContain("Hidden target", json, StringComparison.Ordinal);
        await Assert.ThrowsAsync<ConversationRejectedException>(() =>
            new ConversationArchiveService(contexts, a).ExportAsync(id, membership));
        var forged = Encoding.UTF8.GetBytes(json.Replace("Anna", "Eve", StringComparison.Ordinal));
        await Assert.ThrowsAsync<ConversationRejectedException>(() => service.ReviewAsync(forged));
        await Assert.ThrowsAsync<ConversationRejectedException>(() => service.ReviewAsync("[]"u8.ToArray()));
        await Assert.ThrowsAsync<ConversationRejectedException>(() =>
            service.ReviewAsync(new byte[ConversationArchiveService.MaximumBytes + 1]));
        await owner.SendAsync(new(id, Guid.NewGuid(), "Newer message"));
        var review = await service.ReviewAsync(bytes);
        Assert.Equal(1, Assert.Single(review.Items).Count);
        Assert.Empty(await service.ListAsync());
        await Assert.ThrowsAsync<ConversationRejectedException>(() => service.ConfirmAsync(Guid.NewGuid()));
        var key = Assert.Single(await service.ConfirmAsync(review.ReviewId));
        var reopened = new ConversationArchiveService(contexts, b);
        var imported = await reopened.ReadAsync(key);
        var historical = Assert.Single(imported.Messages);
        Assert.Equal("Anna", historical.Author);
        Assert.Equal("Review", Assert.Single(historical.Tags));
        Assert.Equal(message, historical.MessageId);
        var repeated = await reopened.ReviewAsync(bytes);
        Assert.Equal(ConversationArchiveAction.Unchanged, Assert.Single(repeated.Items).Action);
        Assert.Equal(key, Assert.Single(await reopened.ConfirmAsync(repeated.ReviewId)));
        Assert.Equal(key, Assert.Single(await reopened.ListAsync()).Key);
        var other = new ConversationArchiveService(contexts, a);
        Assert.Empty(await other.ListAsync());
        await Assert.ThrowsAsync<ConversationRejectedException>(() => other.ReadAsync(key));
        await Assert.ThrowsAsync<ConversationRejectedException>(() => other.ReviewAsync(bytes));
        await Assert.ThrowsAsync<ConversationRejectedException>(() => other.ChangeAsync(key, ConversationArchiveAction.Remove));
        var update = await reopened.ReviewAsync(await reopened.ExportAsync(id, membership));
        Assert.Equal(ConversationArchiveAction.Update, Assert.Single(update.Items).Action);
        var updated = Assert.Single(await reopened.ConfirmAsync(update.ReviewId));
        Assert.Equal(key.Id, updated.Id);
        Assert.NotEqual(key.Revision, updated.Revision);
        Assert.Equal(2, (await reopened.ReadAsync(updated)).Count);
        await Assert.ThrowsAsync<ConversationRejectedException>(() => reopened.ReviewAsync(bytes));
        await Assert.ThrowsAsync<ConversationRejectedException>(() => reopened.ChangeAsync(key, ConversationArchiveAction.Remove));
        Assert.Equal(2, (await reader.OpenAsync(id))!.Messages.Count);
        Assert.Equal(2, await reader.UnreadAsync());
        var ownerKey = Assert.Single(await owner.ListAsync()).MembershipKey;
        await owner.ChangeMembershipAsync(ownerKey, ConversationMembershipChange.Remove, b.Actor.UserId, membership);
        await Assert.ThrowsAsync<ConversationRejectedException>(() => service.ReadAsync(updated));
        await Assert.ThrowsAsync<ConversationRejectedException>(() => service.ReviewAsync(bytes));
        var revoked = Assert.Single(await service.ListAsync());
        Assert.Null(revoked.Title);
        Assert.Null(revoked.Count);
        await service.ChangeAsync(revoked.Key, ConversationArchiveAction.Remove);
        var removed = Assert.Single(await service.ListAsync());
        await Assert.ThrowsAsync<ConversationRejectedException>(() => service.ChangeAsync(removed.Key, ConversationArchiveAction.Restore));
        await Assert.ThrowsAsync<ConversationRejectedException>(() => other.ChangeAsync(removed.Key, ConversationArchiveAction.Purge));
        await service.ChangeAsync(removed.Key, ConversationArchiveAction.Purge);
        Assert.Empty(await reopened.ListAsync());
        Assert.Contains(await service.ActivityAsync(), row => row.Action == ConversationArchiveAction.Purge);
        Assert.Empty(await other.ActivityAsync());
        Assert.Equal(3, (await owner.OpenAsync(id))!.Messages.Count);
    }

    [Fact]
    public async Task Membership_is_rechecked_between_export_batches_and_snapshot_excludes_concurrent_posts() {
        await using var app = await TestApplication.CreateAsync();
        var contexts = app.Services.GetRequiredService<IDbContextFactory<PrivateConversationDbContext>>();
        var a = new Account("Anna");
        var b = new Account("Ben");
        a.Other = b.Actor;
        var owner = new PrivateConversationService(contexts, a, a, TimeProvider.System);
        var reader = new PrivateConversationService(contexts, b, b, TimeProvider.System);
        var id = await owner.StartAsync(new(Guid.NewGuid(), ConversationKind.Group, "Batches", [b.Actor.UserId]));
        await reader.ChangeMembershipAsync(Assert.Single(await reader.ListAsync()).MembershipKey, ConversationMembershipChange.Accept);
        var membership = (await reader.OpenAsync(id))!.Summary.MembershipId;
        for (var index = 0; index < 51; index++) {
            await owner.SendAsync(new(id, Guid.NewGuid(), $"Post {index}"));
        }
        var service = new ConversationArchiveService(contexts, b);
        b.BeforeSecondBatch = () => owner.SendAsync(new(id, Guid.NewGuid(), "Arrived later"));
        var bytes = await service.ExportAsync(id, membership);
        var review = await service.ReviewAsync(bytes);
        Assert.Equal(51, Assert.Single(review.Items).Count);
        var copy = Assert.Single(await service.ConfirmAsync(review.ReviewId));
        Assert.Equal(11, (await service.ReadAsync(copy, 40)).Messages.Count);
        var ownerKey = Assert.Single(await owner.ListAsync()).MembershipKey;
        b.BeforeSecondBatch = () => owner.ChangeMembershipAsync(ownerKey, ConversationMembershipChange.Remove, b.Actor.UserId, membership);
        await Assert.ThrowsAsync<ConversationRejectedException>(() => service.ExportAsync(id, membership));
    }

    [Fact]
    public async Task Multi_chat_import_is_atomic_repeatable_and_lifecycle_events_do_not_change_either_chat() {
        await using var app = await TestApplication.CreateAsync();
        var contexts = app.Services.GetRequiredService<IDbContextFactory<PrivateConversationDbContext>>();
        var a = new Account("Anna");
        var b = new Account("Ben");
        a.Other = b.Actor;
        var writer = new PrivateConversationService(contexts, a, a, TimeProvider.System);
        var direct = await writer.StartAsync(new(Guid.NewGuid(), ConversationKind.Direct, "", [b.Actor.UserId]));
        var group = await writer.StartAsync(new(Guid.NewGuid(), ConversationKind.Group, "Team", [b.Actor.UserId]));
        await writer.SendAsync(new(direct, Guid.NewGuid(), "First"));
        await writer.SendAsync(new(group, Guid.NewGuid(), "Second"));
        var selection = (await writer.ListAsync()).Select(row => row.MembershipKey).ToArray();
        var service = new ConversationArchiveService(contexts, a);
        var bytes = await service.ExportBatchAsync(selection);
        Assert.Equal(bytes, await service.ExportBatchAsync(selection));
        await Assert.ThrowsAsync<ConversationRejectedException>(() => service.ExportBatchAsync([selection[0], selection[0]]));
        await Assert.ThrowsAsync<ConversationRejectedException>(() => service.ExportBatchAsync([]));
        var json = Encoding.UTF8.GetString(bytes);
        var altered = Encoding.UTF8.GetBytes(json.Replace("Second", "Fake", StringComparison.Ordinal));
        await Assert.ThrowsAsync<ConversationRejectedException>(() => service.ReviewAsync(altered));
        var version = Encoding.UTF8.GetBytes(json.Replace("\"version\":2", "\"version\":7", StringComparison.Ordinal));
        await Assert.ThrowsAsync<ConversationRejectedException>(() => service.ReviewAsync(version));
        var review = await service.ReviewAsync(bytes);
        Assert.Equal(2, review.Items.Count);
        Assert.Empty(await service.ListAsync());
        var keys = await service.ConfirmAsync(review.ReviewId);
        Assert.Equal(2, keys.Count);
        Assert.Equal(2, (await service.ActivityAsync()).Count(row => row.OperationId == review.ReviewId));
        var retry = await service.ReviewAsync(bytes);
        Assert.All(retry.Items, row => Assert.Equal(ConversationArchiveAction.Unchanged, row.Action));
        Assert.Equal(keys, await service.ConfirmAsync(retry.ReviewId));
        Assert.Equal(2, (await service.ListAsync()).Count);
        var key = keys[0];
        await Assert.ThrowsAsync<ConversationRejectedException>(() => service.ChangeAsync(key, ConversationArchiveAction.Purge));
        await service.ChangeAsync(key, ConversationArchiveAction.Remove);
        var removed = Assert.Single(await service.ListAsync(), row => row.Removed);
        await Assert.ThrowsAsync<ConversationRejectedException>(() => service.ReadAsync(removed.Key));
        await Assert.ThrowsAsync<ConversationRejectedException>(() => service.ReviewAsync(bytes));
        await service.ChangeAsync(removed.Key, ConversationArchiveAction.Restore);
        var restored = Assert.Single(await service.ListAsync(), row => row.Key.Id == key.Id);
        Assert.False(restored.Removed);
        Assert.Single((await service.ReadAsync(restored.Key)).Messages);
        Assert.Single((await writer.OpenAsync(group))!.Messages);
        Assert.Single((await writer.OpenAsync(direct))!.Messages);
    }

    [Fact]
    public async Task A_stale_batch_review_never_restores_deleted_copies_or_commits_an_unrelated_partial_update() {
        await using var app = await TestApplication.CreateAsync();
        var contexts = app.Services.GetRequiredService<IDbContextFactory<PrivateConversationDbContext>>();
        var a = new Account("Anna");
        var b = new Account("Ben");
        a.Other = b.Actor;
        var writer = new PrivateConversationService(contexts, a, a, TimeProvider.System);
        var direct = await writer.StartAsync(new(Guid.NewGuid(), ConversationKind.Direct, "", [b.Actor.UserId]));
        var group = await writer.StartAsync(new(Guid.NewGuid(), ConversationKind.Group, "Team", [b.Actor.UserId]));
        var groupKey = (await writer.OpenAsync(group))!.Summary.MembershipKey;
        var directKey = (await writer.OpenAsync(direct))!.Summary.MembershipKey;
        var service = new ConversationArchiveService(contexts, a);
        var initial = await service.ReviewAsync(await service.ExportAsync(group, groupKey.MembershipId));
        var copy = Assert.Single(await service.ConfirmAsync(initial.ReviewId));
        await writer.SendAsync(new(direct, Guid.NewGuid(), "Awaiting import"));
        var batch = await service.ReviewAsync(await service.ExportBatchAsync([directKey, groupKey]));
        var concurrent = new ConversationArchiveService(contexts, a);
        await concurrent.ChangeAsync(copy, ConversationArchiveAction.Remove);
        await Assert.ThrowsAsync<ConversationRejectedException>(() => service.ConfirmAsync(batch.ReviewId));
        Assert.True(Assert.Single(await service.ListAsync()).Removed);
        Assert.DoesNotContain(await service.ActivityAsync(), row => row.OperationId == batch.ReviewId);
    }

    private sealed class Account(string name) : IConversationAccounts, IConversationLinks {
        public ConversationPerson Actor { get; } = new(Guid.NewGuid(), name);
        public ConversationPerson? Other { get; set; }
        private int reads;
        public Func<Task>? BeforeSecondBatch {
            get;
            set {
                field = value;
                reads = 0;
            }
        }

        public async Task<ConversationPerson> RequireCurrentAsync(CancellationToken token = default) {
            if (++reads == 3 && BeforeSecondBatch is not null) {
                await BeforeSecondBatch();
            }
            return Actor;
        }

        public Task<ConversationPerson?> FindAsync(Guid userId, CancellationToken token = default) => Task.FromResult(Other);

        public Task<IReadOnlyList<ConversationPerson>> SearchAsync(string query, CancellationToken token = default) =>
            Task.FromResult<IReadOnlyList<ConversationPerson>>([]);

        public Task<ConversationLink?> ResolveAsync(ConversationReference reference, CancellationToken token = default) =>
            Task.FromResult<ConversationLink?>(new(reference, "Hidden target", "/project"));

        Task<IReadOnlyList<ConversationLink>> IConversationLinks.SearchAsync(string query, CancellationToken token) =>
            Task.FromResult<IReadOnlyList<ConversationLink>>([]);
    }
}
