using System.Data.Common;
using CanDoItAll.Modules.Collaboration;
using CanDoItAll.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace CanDoItAll.Tests.Integration.Runtime;

public sealed class CollaborationSnapshotTests {
    [Fact]
    public async Task Append_during_a_workspace_read_is_visible_only_on_the_next_refresh() {
        await using var application = await TestApplication.CreateAsync();
        await using var scope = application.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var writer = services.GetRequiredService<CollaborationService>();
        var thread = await writer.CreateThreadAsync(CollaborationService.CreateManualThreadRequest(new() {
            Subject = "Read consistency", MessageBody = "Opening"
        }));
        Assert.True(thread.IsSuccess);
        var options = new DbContextOptionsBuilder<CollaborationDbContext>(services.GetRequiredService<DbContextOptions<CollaborationDbContext>>())
            .AddInterceptors(new AfterFirstQuery(async token => {
                var append = await writer.AppendMessageAsync(new(thread.Value, "reviewer", "Reviewer",
                    CollaborationMessageAuthorKind.User, "Update", CollaborationMessageKind.Escalation), token);
                Assert.True(append.IsSuccess);
            })).Options;
        var reader = ActivatorUtilities.CreateInstance<CollaborationService>(services, new ReaderFactory(options));

        var page = await reader.GetWorkspaceAsync(thread.Value);
        Assert.Equal("Opening", Assert.Single(page.InboxItems).PreviewText);
        Assert.Empty(page.Escalations);
        Assert.Equal(1, page.ShellState.UnreadCount);
        Assert.Equal(1, Assert.Single(page.Threads).MessageCount);
        Assert.Single(page.SelectedThread!.Participants);
        Assert.Single(page.SelectedThread.Messages);

        var refreshed = await reader.GetWorkspaceAsync(thread.Value);
        Assert.Equal("Update", Assert.Single(refreshed.Escalations).PreviewText);
        Assert.Equal(2, refreshed.ShellState.UnreadCount);
        Assert.Equal(2, Assert.Single(refreshed.Threads).MessageCount);
        Assert.Equal(2, refreshed.SelectedThread!.Participants.Count);
        Assert.Equal(2, refreshed.SelectedThread.Messages.Count);
    }

    private sealed class ReaderFactory(DbContextOptions<CollaborationDbContext> options) : IDbContextFactory<CollaborationDbContext> {
        public CollaborationDbContext CreateDbContext() => new(options);
    }

    private sealed class AfterFirstQuery(Func<CancellationToken, Task> append) : DbCommandInterceptor {
        private bool appended;

        public override async ValueTask<DbDataReader> ReaderExecutedAsync(DbCommand command, CommandExecutedEventData eventData,
            DbDataReader result, CancellationToken cancellationToken = default) {
            if (!appended) {
                appended = true;
                await append(cancellationToken);
            }
            return result;
        }
    }
}
