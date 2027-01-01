using System.Data.Common;
using System.Diagnostics;
using System.Text.Json;
using CanDoItAll.Modules.Collaboration;
using CanDoItAll.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit.Abstractions;

namespace CanDoItAll.Tests.Integration.Runtime;

public sealed class CollaborationLoadTests(ITestOutputHelper output) {
    private const int PageSize = 50;
    private const string SharedMessages = "Collaboration_Messages";
    private const string PrivateMessages = "Collaboration_PrivateMessages";

    [Fact]
    public async Task Organization_history_uses_one_indexed_page_and_a_constant_payload_at_ten_and_one_hundred_thousand_messages() {
        await using var app = await TestApplication.CreateAsync();
        await using var scope = app.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var writer = services.GetRequiredService<CollaborationService>();
        var created = await writer.CreateThreadAsync(CollaborationService.CreateManualThreadRequest(new() {
            Subject = "Measured history", MessageBody = "Opening"
        }));
        Assert.True(created.IsSuccess);
        var id = created.Value;
        var probe = new Probe();
        var options = new DbContextOptionsBuilder<CollaborationDbContext>(services.GetRequiredService<DbContextOptions<CollaborationDbContext>>())
            .AddInterceptors(probe).Options;
        var reader = ActivatorUtilities.CreateInstance<CollaborationService>(services, new OrganizationFactory(options));
        await using var db = await services.GetRequiredService<IDbContextFactory<CollaborationDbContext>>().CreateDbContextAsync();
        await db.Database.OpenConnectionAsync();
        Measurement? baseline = null;
        var first = 2;
        foreach (var size in new[] { 10_000, 100_000 }) {
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO "Collaboration_Messages"
                    ("Id", "ThreadId", "Sequence", "Kind", "AuthorKind", "AuthorKey", "AuthorName", "Body", "RaisesEscalation", "CreatedAtUtc")
                SELECT gen_random_uuid(), {id}, n, 'Standard', 'User', 'reviewer', 'Reviewer', repeat('x', 96), false, now()
                FROM generate_series({first}, {size}) n;
                UPDATE "Collaboration_Threads" SET "LastSequence" = {size} WHERE "Id" = {id};
                ANALYZE "Collaboration_Messages";
                """);
            first = size + 1;
            probe.Reset();
            var workspace = await reader.GetWorkspaceAsync(id);
            var detail = Assert.IsType<CollaborationThreadDetailModel>(workspace.SelectedThread);
            Assert.True(detail.HasOlder);
            Assert.False(detail.HasNewer);
            Assert.Equal(size, detail.LastSequence);
            Assert.Equal(Range(size - PageSize + 1), detail.Messages.Select(item => item.Sequence));
            var opening = Measure(probe, size, "organization.open", workspace);
            AssertBounded(baseline, opening);
            baseline ??= opening;
            await VerifyPageAsync(db, probe, SharedMessages, size, "organization.open");
            var header = Assert.Single(probe.Queries, query => query.Sql.Contains("\"Subject\"", StringComparison.Ordinal) &&
                query.Sql.Contains("\"LastSequence\"", StringComparison.Ordinal) && query.Sql.Contains("ORDER BY", StringComparison.Ordinal));
            await ExplainAsync(db, header, size, "organization.list", 1);

            probe.Reset();
            var before = Assert.IsType<CollaborationMessagePage>(await reader.ReadMessagesAsync(id, CollaborationMessageWindow.Before(size / 2)));
            Assert.Equal(Range(size / 2 - PageSize), before.Messages.Select(item => item.Sequence));
            await VerifyPageAsync(db, probe, SharedMessages, size, "organization.before");
            probe.Reset();
            var after = Assert.IsType<CollaborationMessagePage>(await reader.ReadMessagesAsync(id, CollaborationMessageWindow.After(size / 2)));
            Assert.Equal(Range(size / 2 + 1), after.Messages.Select(item => item.Sequence));
            await VerifyPageAsync(db, probe, SharedMessages, size, "organization.after");
            probe.Reset();
            await reader.GetShellStateAsync();
            await ExplainAsync(db, Assert.Single(probe.Queries), size, "organization.unread", 1);
        }
    }

    [Fact]
    public async Task Private_history_bounds_cursor_and_anchor_reads_independently_of_unread_counts_and_equal_timestamps() {
        await using var app = await TestApplication.CreateAsync();
        await using var scope = app.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var factory = services.GetRequiredService<IDbContextFactory<PrivateConversationDbContext>>();
        var sender = new ConversationPerson(Guid.NewGuid(), "Sender");
        var recipient = new ConversationPerson(Guid.NewGuid(), "Recipient");
        var send = new Participant(sender, recipient);
        var receive = new Participant(recipient, sender);
        var writer = new PrivateConversationService(factory, send, send, TimeProvider.System);
        var id = await writer.StartAsync(new(Guid.NewGuid(), ConversationKind.Direct, "", [recipient.UserId]));
        var membership = Assert.Single(await writer.ListAsync()).MembershipId;
        var probe = new Probe();
        var options = new DbContextOptionsBuilder<PrivateConversationDbContext>(
            services.GetRequiredService<DbContextOptions<PrivateConversationDbContext>>()).AddInterceptors(probe).Options;
        var reader = new PrivateConversationService(new PrivateFactory(options), receive, receive, TimeProvider.System);
        await using var db = await factory.CreateDbContextAsync();
        await db.Database.OpenConnectionAsync();
        Measurement? baseline = null;
        var first = 1;
        foreach (var size in new[] { 10_000, 100_000 }) {
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO "Collaboration_PrivateMessages"
                    ("Id", "ConversationId", "Sequence", "AuthorId", "MembershipId", "AuthorName", "SubmissionId", "Body", "CreatedAtUtc")
                SELECT gen_random_uuid(), {id}, n, {sender.UserId}, {membership}, 'Sender', gen_random_uuid(), repeat('x', 96), now()
                FROM generate_series({first}, {size}) n;
                UPDATE "Collaboration_Conversations" SET "LastSequence" = {size} WHERE "Id" = {id};
                ANALYZE "Collaboration_PrivateMessages";
                """);
            first = size + 1;
            probe.Reset();
            var latest = Assert.IsType<ConversationDetail>(await reader.OpenAsync(id));
            Assert.Equal(size, latest.Summary.UnreadCount);
            Assert.True(latest.HasOlder);
            Assert.False(latest.HasNewer);
            Assert.Equal(Range(size - PageSize + 1), latest.Messages.Select(row => row.Sequence));
            var opening = Measure(probe, size, "private.open", latest);
            AssertBounded(baseline, opening);
            baseline ??= opening;
            await VerifyPageAsync(db, probe, PrivateMessages, size, "private.open");

            probe.Reset();
            var list = await reader.ListAsync();
            Assert.Equal(size, Assert.Single(list).UnreadCount);
            Measure(probe, size, "private.list", list);
            await ExplainAsync(db, Assert.Single(probe.Queries), size, "private.list", 1);
            probe.Reset();
            var unread = await reader.UnreadAsync();
            Assert.Equal(size, unread);
            Measure(probe, size, "private.unread", unread);
            await ExplainAsync(db, Assert.Single(probe.Queries), size, "private.unread", 1);

            var tied = new List<ConversationEntry>();
            var cursor = size / 2;
            for (var page = 0; page < 4; page++) {
                probe.Reset();
                var older = Assert.IsType<ConversationDetail>(await reader.OpenAsync(id, CollaborationMessageWindow.Before(cursor)));
                tied.InsertRange(0, older.Messages);
                cursor = checked((int)older.Messages[0].Sequence);
                if (page == 0) {
                    await VerifyPageAsync(db, probe, PrivateMessages, size, "private.before");
                }
            }
            Assert.Single(tied.Select(row => row.CreatedAtUtc).Distinct());
            Assert.Equal(200, tied.Select(row => row.MessageId).Distinct().Count());
            Assert.Equal(Enumerable.Range(size / 2 - 200, 200).Select(n => (long)n), tied.Select(row => row.Sequence));
            probe.Reset();
            var around = Assert.IsType<ConversationDetail>(await reader.OpenAsync(id, CollaborationMessageWindow.Around(tied[100].MessageId)));
            Assert.Equal(tied.Skip(75).Take(PageSize).Select(row => row.MessageId), around.Messages.Select(row => row.MessageId));
            await VerifyPageAsync(db, probe, PrivateMessages, size, "private.around");
            probe.Reset();
            var newer = Assert.IsType<ConversationDetail>(await reader.OpenAsync(id, CollaborationMessageWindow.After(tied[74].Sequence)));
            Assert.Equal(around.Messages.Select(row => row.MessageId), newer.Messages.Select(row => row.MessageId));
            await VerifyPageAsync(db, probe, PrivateMessages, size, "private.after");
            if (size == 100_000) {
                await writer.SendAsync(new(id, Guid.NewGuid(), "Arrived after observation"));
                await reader.SendAsync(new(id, Guid.NewGuid(), "Own reply"));
                Assert.Equal(size + 1, await reader.UnreadAsync());
                await reader.MarkReadAsync(latest.Summary.MembershipKey, latest.Messages[^1].MessageId);
                await reader.MarkReadAsync(latest.Summary.MembershipKey, tied[0].MessageId);
                Assert.Equal(1, await reader.UnreadAsync());
            }
        }
    }

    private static IEnumerable<long> Range(int first) => Enumerable.Range(first, PageSize).Select(n => (long)n);

    private Measurement Measure<T>(Probe probe, int size, string operation, T result) {
        var elapsed = Stopwatch.GetElapsedTime(probe.Start);
        var value = new Measurement(probe.Queries.Count, JsonSerializer.SerializeToUtf8Bytes(result).Length);
        output.WriteLine(JsonSerializer.Serialize(new { operation, size, value.Queries, value.PayloadBytes, elapsed.TotalMilliseconds }));
        return value;
    }

    private static void AssertBounded(Measurement? previous, Measurement current) {
        Assert.InRange(current.Queries, 1, 10);
        if (previous is not null) {
            Assert.Equal(previous.Queries, current.Queries);
            Assert.InRange(current.PayloadBytes, previous.PayloadBytes * 9 / 10, previous.PayloadBytes * 11 / 10);
        }
    }

    private async Task VerifyPageAsync(DbContext db, Probe probe, string relation, int size, string operation) {
        var query = Assert.Single(probe.Queries, item => item.Sql.Contains(relation, StringComparison.Ordinal) &&
            item.Sql.Contains("\"Body\"", StringComparison.Ordinal));
        Assert.Contains("LIMIT", query.Sql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("OFFSET", query.Sql, StringComparison.OrdinalIgnoreCase);
        var plan = await ExplainAsync(db, query, size, operation, PageSize);
        var scan = Assert.Single(Nodes(plan), node => node.TryGetProperty("Relation Name", out var name) && name.GetString() == relation);
        Assert.Equal("Index Scan", scan.GetProperty("Node Type").GetString());
        var condition = scan.GetProperty("Index Cond").GetString()!;
        Assert.Contains(relation == PrivateMessages ? "ConversationId" : "ThreadId", condition);
        if (!operation.EndsWith(".open", StringComparison.Ordinal)) {
            Assert.Contains("Sequence", condition);
        }
        Assert.Equal(PageSize, scan.GetProperty("Actual Rows").GetDouble());
        Assert.Equal(1d, scan.GetProperty("Actual Loops").GetDouble());
        if (scan.TryGetProperty("Rows Removed by Filter", out var discarded)) {
            Assert.Equal(0d, discarded.GetDouble());
        }
    }

    private async Task<JsonElement> ExplainAsync(DbContext db, Query query, int size, string operation, int expectedRows) {
        await using var command = db.Database.GetDbConnection().CreateCommand();
        command.CommandText = "EXPLAIN (ANALYZE, BUFFERS, FORMAT JSON) " + query.Sql;
        command.Parameters.AddRange(query.Parameters);
        var json = Assert.IsType<string>(await command.ExecuteScalarAsync());
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement[0];
        var plan = root.GetProperty("Plan");
        Assert.Equal(expectedRows, plan.GetProperty("Actual Rows").GetDouble());
        var nodes = Nodes(plan).Select(node => new {
            Node = node.GetProperty("Node Type").GetString(),
            Index = node.TryGetProperty("Index Name", out var index) ? index.GetString() : null,
            Rows = node.GetProperty("Actual Rows").GetDouble(),
            Loops = node.GetProperty("Actual Loops").GetDouble(),
            Hits = node.GetProperty("Shared Hit Blocks").GetInt32(),
            Reads = node.GetProperty("Shared Read Blocks").GetInt32()
        });
        output.WriteLine(JsonSerializer.Serialize(new { operation, size, query.Sql, nodes, Milliseconds = root.GetProperty("Execution Time").GetDouble() }));
        return plan.Clone();
    }

    private static IEnumerable<JsonElement> Nodes(JsonElement node) {
        yield return node;
        if (node.TryGetProperty("Plans", out var plans)) {
            foreach (var child in plans.EnumerateArray().SelectMany(Nodes)) {
                yield return child;
            }
        }
    }

    private sealed record Measurement(int Queries, int PayloadBytes);
    private sealed record Query(string Sql, NpgsqlParameter[] Parameters);

    private sealed class Probe : DbCommandInterceptor {
        public List<Query> Queries { get; } = [];
        public long Start { get; private set; }

        public void Reset() {
            Queries.Clear();
            Start = Stopwatch.GetTimestamp();
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default) {
            Queries.Add(new(command.CommandText, command.Parameters.Cast<NpgsqlParameter>()
                .Select(parameter => (NpgsqlParameter)((ICloneable)parameter).Clone()).ToArray()));
            return ValueTask.FromResult(result);
        }
    }

    private sealed class OrganizationFactory(DbContextOptions<CollaborationDbContext> options) : IDbContextFactory<CollaborationDbContext> {
        public CollaborationDbContext CreateDbContext() => new(options);
    }

    private sealed class PrivateFactory(DbContextOptions<PrivateConversationDbContext> options) : IDbContextFactory<PrivateConversationDbContext> {
        public PrivateConversationDbContext CreateDbContext() => new(options);
    }

    private sealed class Participant(ConversationPerson actor, ConversationPerson peer) : IConversationAccounts, IConversationLinks {
        public Task<ConversationPerson> RequireCurrentAsync(CancellationToken token = default) => Task.FromResult(actor);
        public Task<ConversationPerson?> FindAsync(Guid userId, CancellationToken token = default) =>
            Task.FromResult<ConversationPerson?>(userId == peer.UserId ? peer : null);
        public Task<IReadOnlyList<ConversationPerson>> SearchAsync(string query, CancellationToken token = default) =>
            throw new NotSupportedException();
        public Task<ConversationLink?> ResolveAsync(ConversationReference reference, CancellationToken token = default) =>
            throw new NotSupportedException();
        Task<IReadOnlyList<ConversationLink>> IConversationLinks.SearchAsync(string query, CancellationToken token) =>
            throw new NotSupportedException();
    }
}
