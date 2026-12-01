using System.Diagnostics;
using System.Text.Json;
using CanDoItAll.Infrastructure.Persistence;
using CanDoItAll.Processes.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Xunit.Abstractions;
using static CanDoItAll.Tests.Integration.Processes.ProcessRecoverySelectionIndexFixture;

namespace CanDoItAll.Tests.Integration.Processes;

public sealed class ProcessRecoverySelectionIndexMigrationTests(ITestOutputHelper output) {
    [Fact]
    public async Task Actual_recovery_queries_use_bounded_composite_plans_with_retained_size_and_write_cost() {
        await using var lease = CreateLease();
        await using var context = new AppDbContext(lease.CreateAppDbContextOptions());
        await context.Database.MigrateAsync();
        var timer = Stopwatch.StartNew();
        for (var start = 1; start <= 50_000; start += 1000) {
            await SeedAsync(context, start, 1000);
        }
        var seedMs = timer.Elapsed.TotalMilliseconds;
        var measurements = await MeasureAsync();
        output.WriteLine(JsonSerializer.Serialize(new { history = 50_000, hotRoot = 20_000, sparseRoot = 1000, seedMs, measurements,
            limitations = "Single isolated server, warm metadata, seven insertion batches; not sustained 1/8/32 capacity or a production migration SLA." }));

        async Task<object> MeasureAsync() {
            await context.Database.ExecuteSqlRawAsync("ANALYZE process_runtime_states; ANALYZE process_decision_heads");
            var measurements = new List<object>();
            foreach (var root in new[] { HotRoot, SparseRoot }) {
                var cursor = await context.Database.SqlQuery<Guid>($"""
                    SELECT "RunId" AS "Value" FROM process_runtime_states WHERE "RootRunId" = {root} ORDER BY "RunId" DESC OFFSET 8 LIMIT 1
                    """).SingleAsync();
                var probe = new QueryProbe();
                var options = new DbContextOptionsBuilder<ProcessPersistenceDbContext>().UseNpgsql(lease.ConnectionString).AddInterceptors(probe).Options;
                var factory = new ProcessCancellationRecoveryFixture.Factory(options);
                var runtime = await new EfProcessCancellationRuntimeReader(factory).NextAsync(new(root), new(cursor), default);
                var decision = await new EfProcessCancellationDecisionReader(factory).NextAsync(new(root), new(cursor), default);
                Assert.NotNull(runtime);
                Assert.Equal(runtime.Value.Value, decision!.DecisionId.Value);
                Assert.Equal(2, probe.Commands.Count);
                foreach (var query in probe.Commands) {
                    Assert.Equal(5, query.Timeout);
                    await context.Database.OpenConnectionAsync();
                    await using var command = context.Database.GetDbConnection().CreateCommand();
                    command.CommandText = "EXPLAIN (ANALYZE, BUFFERS, FORMAT JSON) " + query.Sql;
                    command.Parameters.AddRange(query.Parameters);
                    var plan = (string)(await command.ExecuteScalarAsync())!;
                    using var parsed = JsonDocument.Parse(plan);
                    var top = parsed.RootElement[0].GetProperty("Plan");
                    Assert.Contains(query.Sql.Contains("process_runtime_states", StringComparison.Ordinal) ? RuntimeIndex : DecisionIndex,
                        plan, StringComparison.Ordinal);
                    Assert.DoesNotContain("\"Node Type\": \"Sort\"", plan, StringComparison.Ordinal);
                    Assert.InRange(top.GetProperty("Shared Hit Blocks").GetInt32() + top.GetProperty("Shared Read Blocks").GetInt32(), 1, 32);
                    measurements.Add(new { root, query.Sql, query.Timeout, plan });
                }
            }
            var writeMs = new List<double>();
            for (var batch = 0; batch < 7; batch++) {
                var start = 50_001 + batch * 256;
                var watch = Stopwatch.StartNew();
                await SeedAsync(context, start, 256);
                writeMs.Add(watch.Elapsed.TotalMilliseconds);
            }
            var sizes = await context.Database.SqlQuery<long>($"""
                SELECT pg_relation_size(format('%I', {RuntimeIndex})::regclass) AS "Value"
                UNION ALL SELECT pg_relation_size(format('%I', {DecisionIndex})::regclass) AS "Value"
                """).ToArrayAsync();
            return new { measurements, writeMs, medianBatchMs = writeMs.Order().ElementAt(3), indexBytes = sizes };
        }
    }
}
