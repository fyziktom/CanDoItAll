using System.Data.Common;
using CanDoItAll.Modules.Collaboration;
using CanDoItAll.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace CanDoItAll.Tests.Integration.Runtime;

public sealed class CollaborationSnapshotTests {
    [Fact]
    public async Task Ten_thousand_messages_are_read_in_bounded_pages_without_losing_unseen_appends() {
        await using var application = await TestApplication.CreateAsync();
        await using var scope = application.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var writer = services.GetRequiredService<CollaborationService>();
        var thread = await writer.CreateThreadAsync(CollaborationService.CreateManualThreadRequest(new() {
            Subject = "Long history", MessageBody = "Opening"
        }));
        Assert.True(thread.IsSuccess);
        var id = thread.Value;
        await using var db = await services.GetRequiredService<IDbContextFactory<CollaborationDbContext>>().CreateDbContextAsync();
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO "Collaboration_Messages"
                ("Id", "ThreadId", "Sequence", "Kind", "AuthorKind", "AuthorKey", "AuthorName", "Body", "RaisesEscalation", "CreatedAtUtc")
            SELECT gen_random_uuid(), {id}, n, 'Standard', 'User', 'reviewer', 'Reviewer', 'Review ' || n, false, now()
            FROM generate_series(2, 10000) n;
            UPDATE "Collaboration_Threads" SET "LastSequence" = 10000 WHERE "Id" = {id};
            """);
        var queries = new TranscriptQueries();
        var options = new DbContextOptionsBuilder<CollaborationDbContext>(services.GetRequiredService<DbContextOptions<CollaborationDbContext>>())
            .AddInterceptors(queries).Options;
        var reader = ActivatorUtilities.CreateInstance<CollaborationService>(services, new ReaderFactory(options));
        var workspace = await reader.GetWorkspaceAsync(id);
        Assert.Equal(10_000, Assert.Single(workspace.Threads).MessageCount);
        var latest = Assert.IsType<CollaborationThreadDetailModel>(workspace.SelectedThread);
        Assert.Equal(10_000, latest.LastSequence);
        Assert.True(latest.HasOlder);
        Assert.False(latest.HasNewer);
        AssertSequences(latest.Messages, 9951, 50);
        Assert.Single(queries.Commands);

        var previous = Assert.IsType<CollaborationMessagePage>(await reader.ReadMessagesAsync(id,
            CollaborationMessageWindow.Before(latest.Messages[0].Sequence)));
        AssertSequences(previous.Messages, 9901, 50);
        Assert.True(previous.HasOlder);
        Assert.True(previous.HasNewer);
        var append = CollaborationService.CreateLocalReplyRequest(id, new() { MessageBody = "Arrived during paging" }) with {
            SubmissionId = Guid.NewGuid(), MarkAsUnread = true
        };
        Assert.True((await writer.AppendMessageAsync(append)).IsSuccess);
        Assert.True((await writer.AppendMessageAsync(append)).IsSuccess);
        var older = Assert.IsType<CollaborationMessagePage>(await reader.ReadMessagesAsync(id,
            CollaborationMessageWindow.Before(previous.Messages[0].Sequence)));
        AssertSequences(older.Messages, 9851, 50);
        Assert.Equal(10_001, older.LastSequence);
        var unseen = Assert.IsType<CollaborationMessagePage>(await reader.ReadMessagesAsync(id,
            CollaborationMessageWindow.After(latest.LastSequence)));
        Assert.Equal(append.SubmissionId, Assert.Single(unseen.Messages).MessageId);
        Assert.False(unseen.HasNewer);
        Assert.Equal(151, older.Messages.Concat(previous.Messages).Concat(latest.Messages).Concat(unseen.Messages)
            .Select(message => message.MessageId).Distinct().Count());

        var link = new CollaborationListWindow { MessageId = previous.Messages[20].MessageId };
        var anchored = Assert.IsType<CollaborationThreadDetailModel>((await reader.GetWorkspaceAsync(id, window: link)).SelectedThread);
        AssertSequences(anchored.Messages, 9896, 50);
        Assert.Equal(link.MessageId, anchored.Messages[25].MessageId);
        Assert.True(anchored.HasNewer);
        Assert.True(anchored.HasOlder);
        Assert.Equal(10_001, anchored.LastSequence);
        foreach (var stale in new[] { latest, anchored }) {
            var result = await writer.MarkThreadAsReadAsync(CollaborationReadObservation.From(stale));
            Assert.Equal(CollaborationWriteConflict.ReadObservationChanged, Assert.Single(result.Errors).Code);
        }
        Assert.Equal(2, (await reader.GetShellStateAsync()).UnreadCount);
        var refreshed = Assert.IsType<CollaborationThreadDetailModel>((await reader.GetWorkspaceAsync(id)).SelectedThread);
        AssertSequences(refreshed.Messages, 9952, 50);
        Assert.True((await writer.MarkThreadAsReadAsync(CollaborationReadObservation.From(refreshed))).IsSuccess);
        Assert.Equal(0, (await reader.GetShellStateAsync()).UnreadCount);

        var start = Assert.IsType<CollaborationMessagePage>(await reader.ReadMessagesAsync(id, CollaborationMessageWindow.Around(id)));
        AssertSequences(start.Messages, 1, 50);
        Assert.False(start.HasOlder);
        Assert.True(start.HasNewer);
        var other = await writer.CreateThreadAsync(CollaborationService.CreateManualThreadRequest(new() {
            Subject = "Different thread", MessageBody = "Unrelated"
        }));
        Assert.True(other.IsSuccess);
        Assert.Null(await reader.ReadMessagesAsync(other.Value, CollaborationMessageWindow.Around(id)));
        var missing = Assert.IsType<CollaborationThreadDetailModel>((await reader.GetWorkspaceAsync(other.Value, window: link)).SelectedThread);
        Assert.Empty(missing.Messages);
        Assert.True(missing.HasNewer);
        Assert.False(missing.HasOlder);
        Assert.Equal(0, CollaborationReadObservation.From(missing).LastSequence);
        Assert.All(queries.Commands, command => {
            Assert.Contains("LIMIT", command, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("OFFSET", command, StringComparison.OrdinalIgnoreCase);
        });
    }

    private static void AssertSequences(IReadOnlyList<CollaborationMessageSummary> messages, int first, int count) =>
        Assert.Equal(Enumerable.Range(first, count).Select(value => (long)value), messages.Select(message => message.Sequence));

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

    private sealed class TranscriptQueries : DbCommandInterceptor {
        public List<string> Commands { get; } = [];

        public override ValueTask<DbDataReader> ReaderExecutedAsync(DbCommand command, CommandExecutedEventData eventData,
            DbDataReader result, CancellationToken cancellationToken = default) {
            if (command.CommandText.Contains("\"Collaboration_Messages\"", StringComparison.Ordinal) &&
                command.CommandText.Contains("\"Body\"", StringComparison.Ordinal)) {
                Commands.Add(command.CommandText);
            }
            return ValueTask.FromResult(result);
        }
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
