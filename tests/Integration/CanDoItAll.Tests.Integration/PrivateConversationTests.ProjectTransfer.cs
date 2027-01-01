using CanDoItAll.Infrastructure.Persistence;
using CanDoItAll.Modules.Collaboration;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace CanDoItAll.Tests.Integration.Runtime;

public sealed partial class PrivateConversationTests {
    [Fact]
    public async Task Project_transfer_checks_private_references_and_receipts_without_blocking_export_of_completed_work() {
        await using var database = await HistoryPersistenceTestDatabase.CreateAsync();
        await using var owner = database.Factory.CreateDbContext();
        var runner = new ProjectTransferTargetInspectionRunner();
        var operations = DatabaseTransferTestSupport.ForProfile(database.Profile, owner, runner, await database.ActivateDatasetAsync());
        var guard = new ProjectTransferTargetStateGuard(ProjectTransferOwnerInspectionTests.CreateParticipants(runner), operations);
        await using var services = new ServiceCollection().AddDbContextFactory<PrivateConversationDbContext>(
            options => AppDbContextOptionsConfigurator.Configure(options, database.Profile)).BuildServiceProvider();
        var factory = services.GetRequiredService<IDbContextFactory<PrivateConversationDbContext>>();
        var accounts = new Accounts(anna, [anna, ben]);
        var links = new Links();
        var chat = new PrivateConversationService(factory, accounts, links, TimeProvider.System);
        var id = await chat.StartAsync(new(Guid.NewGuid(), ConversationKind.Direct, "", [ben.UserId]));
        var message = await chat.SendAsync(new(id, Guid.NewGuid(), "Private discussion"));
        var source = ConversationReviewSource.Capture((await chat.OpenAsync(id))!, message, message);
        var review = new ConversationReviewOperations(factory, accounts, TimeProvider.System);
        var summary = new ConversationReviewCommand(Guid.NewGuid(), source, ConversationReviewKind.Summary,
            Guid.NewGuid(), null, "Draft");
        await review.RunOnceAsync(summary, (_, _) => Task.FromResult(Guid.NewGuid()), default);
        await CheckAsync(false);

        var project = Guid.NewGuid();
        var lifetime = Guid.NewGuid();
        links.Allowed = new(ConversationTargetKind.Project, project, LifetimeId: lifetime);
        await chat.SendAsync(new(id, Guid.NewGuid(), "Review here", links.Allowed));
        const string reference = "private conversation project references";
        await CheckAsync(false, reference);

        var destination = new Destination();
        var tasks = new ConversationTaskOperations(factory, accounts, chat, NullLogger<ConversationTaskOperations>.Instance);
        var task = new ConversationTaskRequest(Guid.NewGuid(), id, source.MembershipId, project, lifetime,
            "Confirm delivery", DateTimeOffset.UtcNow, TimeSpan.FromHours(1));
        Assert.False((await tasks.CreateAsync(task, destination)).Linked);
        await CheckAsync(true, reference, "unfinished private conversation task creation");
        links.Allowed = new(ConversationTargetKind.Task, destination.TaskId, project, lifetime);
        Assert.True((await tasks.CreateAsync(task, destination)).Linked);
        var publish = new ConversationReviewCommand(Guid.NewGuid(), source, ConversationReviewKind.PublishBlock,
            project, lifetime, "Approved summary");
        await review.RunOnceAsync(publish, (_, _) => Task.FromResult(Guid.NewGuid()), default);
        const string receipt = "private conversation task receipts";
        await CheckAsync(false, reference, receipt, "private conversation project publication receipts");
        await Assert.ThrowsAsync<IOException>(() => review.RunOnceAsync(publish with { Id = Guid.NewGuid() },
            (_, _) => throw new IOException("Lost confirmation"), default));
        await CheckAsync(true, reference, receipt, "unfinished private conversation project publication");

        async Task CheckAsync(bool blocked, params string[] expected) {
            var preflight = await operations.RunIndependentAsync(database.Profile, guard.FindPreflightResiduesAsync);
            Assert.Equal(expected, preflight.Select(row => row.Description));
            Assert.All(preflight, row => Assert.Equal(ProjectTransferTargetStateArea.Collaboration, row.Area));
            await guard.RunLockedImportAsync(database.Profile, async (session, token) => {
                Assert.Equal(preflight, await guard.FindLockedResiduesAsync(session, token));
                if (blocked) {
                    await Assert.ThrowsAsync<InvalidDataException>(() => guard.RequireSupportedSourceAsync(session, token));
                } else {
                    await guard.RequireSupportedSourceAsync(session, token);
                }
                return true;
            });
        }
    }
}
