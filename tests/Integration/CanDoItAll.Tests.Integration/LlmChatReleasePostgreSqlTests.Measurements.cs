using System.Data.Common;
using System.Diagnostics;
using System.Text.Json;
using CanDoItAll.AgentFramework.Llm.Abstractions;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Persistence;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Persistence.Entities;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Ports;
using CanDoItAll.Modules.AgentFramework;
using CanDoItAll.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Xunit.Abstractions;
using static CanDoItAll.Tests.Integration.LlmChats.LlmChatsApiPostgreSqlIntegrationTests;

namespace CanDoItAll.Tests.Integration.LlmChats;

public sealed partial class LlmChatReleasePostgreSqlTests(ITestOutputHelper output) {
    [Theory]
    [InlineData(PromptOutputMode.None, 2)]
    [InlineData(PromptOutputMode.Observe, 2)]
    [InlineData(PromptOutputMode.Enforce, 1)]
    public async Task Measure_protected_writes_while_holding_the_commit_fence(PromptOutputMode mode, int expectedDeltas) {
        var provider = new OutputProvider("stop");
        var probe = new ReleaseReadProbe();
        await using var host = await ApiTestHost.CreateAsync(jwtEnabled: true, configureServices: services => {
            ConfigureProviderBoundary(services, CreateProvider(), provider);
            services.ConfigureDbContext<SimpleChatsDbContext>(options => options.AddInterceptors(probe), ServiceLifetime.Singleton);
            services.ConfigureDbContext<WorkflowDbContext>(options => options.AddInterceptors(probe), ServiceLifetime.Singleton);
            services.AddScoped<DatabaseProfileLlmChatCommitFence>();
            services.AddScoped<ILlmChatCommitFence>(sp => new MeasuringCommitFence(
                sp.GetRequiredService<DatabaseProfileLlmChatCommitFence>(), sp.GetRequiredService<SimpleChatsDbContext>(), probe));
        });
        await using var scope = host.App.Services.CreateAsyncScope();
        await PreparePolicyAsync(scope.ServiceProvider, mode);
        Authenticate(host, "simple-chat-measurement");
        var operationId = await StartAsync(host.Client);
        var result = await WaitForOperationTerminalAsync(host.Client, $"/api/llm-chat-operations/{operationId:D}");
        Assert.Equal("succeeded", result.GetProperty("status").GetString());
        var writes = await probe.Completed.Task.WaitAsync(TimeSpan.FromSeconds(10));
        output.WriteLine("R04 " + JsonSerializer.Serialize(new { Mode = mode.ToString(), Writes = writes }));
        Assert.Equal(expectedDeltas, writes.Sum(item => item.Deltas));
        Assert.Single(writes, item => item.Assistant);
        Assert.All(writes, item => {
            Assert.True(item.ChatReads > 0);
            Assert.True(item.PublicationReads > 0);
        });
        Assert.Equal(1, provider.Calls);
        var db = scope.ServiceProvider.GetRequiredService<SimpleChatsDbContext>();
        Assert.Equal(OutputProvider.First + OutputProvider.Second, await ReadDeltasAsync(db, operationId));
    }

    private sealed class ReleaseWrite {
        public int Deltas { get; private set; }
        public bool Assistant { get; private set; }
        public int ChatReads { get; set; }
        public int PublicationReads { get; set; }
        public double FenceMilliseconds { get; set; }

        public void Track(object? sender, EntityTrackedEventArgs args) {
            if (args.FromQuery || args.Entry.State != EntityState.Added) {
                return;
            }
            if (args.Entry.Entity is LlmChatOperationEventRow { Text.Length: > 0 }) {
                Deltas++;
            }
            if (args.Entry.Entity is LlmChatMessageRow { Role: LlmMessageRole.Assistant }) {
                Assistant = true;
            }
        }
    }

    private sealed class ReleaseReadProbe : DbCommandInterceptor {
        public AsyncLocal<ReleaseWrite?> Current { get; } = new();
        public List<ReleaseWrite> Writes { get; } = [];
        public TaskCompletionSource<ReleaseWrite[]> Completed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default) {
            if (Current.Value is { } write && eventData.CommandSource is CommandSource.LinqQuery or CommandSource.FromSqlQuery) {
                if (eventData.Context is SimpleChatsDbContext) {
                    write.ChatReads++;
                } else if (eventData.Context is WorkflowDbContext) {
                    write.PublicationReads++;
                }
            }
            return ValueTask.FromResult(result);
        }
    }

    private sealed class MeasuringCommitFence(DatabaseProfileLlmChatCommitFence inner, SimpleChatsDbContext db,
        ReleaseReadProbe probe) : ILlmChatCommitFence {
        public Task<T> ExecuteAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken cancellationToken = default) =>
            inner.ExecuteAsync(async token => {
                var write = new ReleaseWrite();
                probe.Current.Value = write;
                db.ChangeTracker.Tracked += write.Track;
                try {
                    var start = Stopwatch.GetTimestamp();
                    var result = await operation(token);
                    write.FenceMilliseconds = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                    if (write.Deltas > 0 || write.Assistant) {
                        probe.Writes.Add(write);
                        if (write.Assistant) {
                            probe.Completed.TrySetResult([.. probe.Writes]);
                        }
                    }
                    return result;
                } finally {
                    db.ChangeTracker.Tracked -= write.Track;
                    probe.Current.Value = null;
                }
            }, cancellationToken);
    }
}
