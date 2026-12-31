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
        await Assert.ThrowsAsync<ConversationRejectedException>(() => service.ReviewAsync(id, membership, forged));
        await Assert.ThrowsAsync<ConversationRejectedException>(() => service.ReviewAsync(id, membership, "[]"u8.ToArray()));
        await Assert.ThrowsAsync<ConversationRejectedException>(() =>
            service.ReviewAsync(id, membership, new byte[ConversationArchiveService.MaximumBytes + 1]));
        await owner.SendAsync(new(id, Guid.NewGuid(), "Newer message"));
        var review = await service.ReviewAsync(id, membership, bytes);
        Assert.Equal(1, review.Count);
        await Assert.ThrowsAsync<ConversationRejectedException>(() => service.ReadAsync(membership, 0));
        await Assert.ThrowsAsync<ConversationRejectedException>(() => service.ConfirmAsync(Guid.NewGuid()));
        var imported = await service.ConfirmAsync(review.ReviewId);
        var historical = Assert.Single(imported.Messages);
        Assert.Equal("Anna", historical.Author);
        Assert.Equal("Review", Assert.Single(historical.Tags));
        Assert.Equal(message, historical.MessageId);
        var repeated = await service.ReviewAsync(id, membership, bytes);
        Assert.Equal(1, (await service.ConfirmAsync(repeated.ReviewId)).Count);
        Assert.Equal(2, (await reader.OpenAsync(id))!.Messages.Count);
        Assert.Equal(2, await reader.UnreadAsync());
        var ownerKey = Assert.Single(await owner.ListAsync()).MembershipKey;
        await owner.ChangeMembershipAsync(ownerKey, ConversationMembershipChange.Remove, b.Actor.UserId, membership);
        await Assert.ThrowsAsync<ConversationRejectedException>(() => service.ReadAsync(membership, 0));
        await Assert.ThrowsAsync<ConversationRejectedException>(() => service.ReviewAsync(id, membership, bytes));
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
        var review = await service.ReviewAsync(id, membership, bytes);
        Assert.Equal(51, review.Count);
        await service.ConfirmAsync(review.ReviewId);
        Assert.Equal(11, (await service.ReadAsync(membership, 40)).Messages.Count);
        var ownerKey = Assert.Single(await owner.ListAsync()).MembershipKey;
        b.BeforeSecondBatch = () => owner.ChangeMembershipAsync(ownerKey, ConversationMembershipChange.Remove, b.Actor.UserId, membership);
        await Assert.ThrowsAsync<ConversationRejectedException>(() => service.ExportAsync(id, membership));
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
