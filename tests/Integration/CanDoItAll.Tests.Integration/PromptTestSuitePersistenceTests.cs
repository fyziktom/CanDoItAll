using CanDoItAll.Modules.Prompts;
using CanDoItAll.SharedKernel;
using CanDoItAll.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CanDoItAll.Tests.Integration;

public sealed class PromptTestSuitePersistenceTests {
    [Fact]
    public async Task Two_publishers_of_one_revision_leave_exactly_one_complete_release() {
        await using var app = await TestApplication.CreateAsync();
        await using var scope = app.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var changes = services.GetRequiredService<PromptGalleryChanges>();
        var factory = services.GetRequiredService<IDbContextFactory<PromptsDbContext>>();
        var service = new PromptTestSuiteService(factory, new TestAccess(), changes, new SystemClock());
        var draft = await service.SaveAsync(new(Guid.NewGuid(), 0, PromptTestSuiteExamples.Create()));
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var arrivals = 0;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var gate = changes.EnterUiWrite(async token => {
            if (Interlocked.Increment(ref arrivals) == 2) {
                ready.SetResult();
            }
            await ready.Task.WaitAsync(token);
        });
        var request = new PublishPromptTestSuite(draft.Summary.SuiteId, draft.Summary.Revision);
        async Task<PromptTestSuiteFailure?> PublishAsync() {
            try {
                await service.PublishAsync(request, timeout.Token);
                return null;
            } catch (PromptTestSuiteException ex) {
                return ex.Failure;
            }
        }

        var results = await Task.WhenAll(PublishAsync(), PublishAsync());
        Assert.Single(results, result => result is null);
        Assert.Single(results, result => result == PromptTestSuiteFailure.Conflict);
        await using var verify = await factory.CreateDbContextAsync();
        var row = await verify.Set<PromptTestSuiteRecord>().SingleAsync(item => item.SuiteId == request.SuiteId);
        var version = await verify.Set<PromptTestSuiteVersionRecord>().SingleAsync(item => item.SuiteId == request.SuiteId);
        Assert.Equal(2, row.Revision);
        Assert.Equal(1, row.LatestVersion);
        Assert.False(row.HasUnpublishedChanges);
        Assert.Equal(1, version.Version);
        Assert.Equal(row.DraftJson, version.ContentJson);
        var audit = await verify.Set<PromptChangeRecord>().Where(item => item.TargetId == request.SuiteId).ToArrayAsync();
        Assert.Equal(2, audit.Length);
        Assert.Single(audit, item => item.Kind == PromptChangeKind.SuitePublished);
    }

    [Fact]
    public async Task Revocation_at_commit_does_not_replace_a_private_draft_or_publish_it() {
        await using var app = await TestApplication.CreateAsync();
        await using var scope = app.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var changes = services.GetRequiredService<PromptGalleryChanges>();
        var service = new PromptTestSuiteService(services.GetRequiredService<IDbContextFactory<PromptsDbContext>>(),
            new TestAccess(), changes, new SystemClock());
        var initial = new SavePromptTestSuite(Guid.NewGuid(), 0, PromptTestSuiteExamples.Create());
        var saved = await service.SaveAsync(initial);
        var update = initial with { ExpectedRevision = saved.Summary.Revision, Content = initial.Content with { Title = "Changed" } };
        using (changes.EnterUiWrite(_ => throw new UnauthorizedAccessException())) {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.SaveAsync(update));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.PublishAsync(new(initial.SuiteId, saved.Summary.Revision)));
        }
        var current = await service.GetAsync(initial.SuiteId);
        Assert.Equal(saved.Content.Title, current.Content.Title);
        Assert.Equal(saved.Summary.Revision, current.Summary.Revision);
        Assert.Equal(0, current.Summary.LatestVersion);
        await using var verify = await services.GetRequiredService<IDbContextFactory<PromptsDbContext>>().CreateDbContextAsync();
        Assert.Equal(1, await verify.Set<PromptChangeRecord>().CountAsync(item => item.TargetId == initial.SuiteId));
    }

    [Fact]
    public async Task A_database_rejection_of_the_audit_entry_rolls_back_publication_and_revision() {
        await using var app = await TestApplication.CreateAsync();
        await using var scope = app.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var changes = services.GetRequiredService<PromptGalleryChanges>();
        var factory = services.GetRequiredService<IDbContextFactory<PromptsDbContext>>();
        var writer = new PromptTestSuiteService(factory, new TestAccess(), changes, new SystemClock());
        var saved = await writer.SaveAsync(new(Guid.NewGuid(), 0, PromptTestSuiteExamples.Create()));
        var id = saved.Summary.SuiteId;
        var invalidActor = new PromptAuditActor(PromptActorKind.User, new string('x', 65));
        var publisher = new PromptTestSuiteService(factory, new TestAccess(invalidActor), changes, new SystemClock());
        var error = await Assert.ThrowsAsync<DbUpdateException>(() => publisher.PublishAsync(new(id, saved.Summary.Revision)));
        Assert.Contains(error.Entries, entry => entry.Entity is PromptChangeRecord);
        await using var verify = await factory.CreateDbContextAsync();
        var current = await verify.Set<PromptTestSuiteRecord>().SingleAsync(item => item.SuiteId == id);
        Assert.Equal(saved.Summary.Revision, current.Revision);
        Assert.Equal(0, current.LatestVersion);
        Assert.False(await verify.Set<PromptTestSuiteVersionRecord>().AnyAsync(item => item.SuiteId == id));
        Assert.Equal(1, await verify.Set<PromptChangeRecord>().CountAsync(item => item.TargetId == id));
    }

    private sealed class TestAccess(PromptAuditActor? actor = null) : IPromptTestSuiteAccess {
        public ValueTask<PromptTestSuiteOwner> RequireAsync(bool write, CancellationToken cancellationToken)
            => ValueTask.FromResult(new PromptTestSuiteOwner("test-owner", actor));
    }
}
