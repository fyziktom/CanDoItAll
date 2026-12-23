using System.Net;
using System.Net.Http.Json;
using CanDoItAll.AgentFramework.Llm.Abstractions;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Application;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Common;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Persistence;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Persistence.Entities;
using CanDoItAll.SharedKernel;
using CanDoItAll.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using static CanDoItAll.Tests.Integration.LlmChats.LlmChatsApiPostgreSqlIntegrationTests;

namespace CanDoItAll.Tests.Integration.LlmChats;

[Trait("Category", "HostPlatform")]
public sealed class LlmChatReleasePostgreSqlTests {
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Incomplete_stream_retains_its_terminal_failure_when_cleanup_expires_or_fails(bool expire) {
        var clock = new ProjectTaskPlanScenarioClock();
        clock.Freeze();
        var log = new PipelineLog();
        var provider = new OutputProvider("length");
        var audit = new InterruptedAudit(clock, expire);
        await using var host = await ApiTestHost.CreateAsync(jwtEnabled: false, configureServices: services => {
            ConfigureProviderBoundary(services, CreateProvider(), provider);
            services.RemoveAll<IPromptFirewall>();
            services.AddSingleton<IPromptFirewall>(audit);
            services.AddScoped(sp => ActivatorUtilities.CreateInstance<LlmChatStreamingPipeline>(sp, clock, log));
        });

        var operationId = await StartAsync(host.Client);
        var completed = await WaitForOperationTerminalAsync(host.Client, $"/api/llm-chat-operations/{operationId:D}");

        Assert.Equal("failed", completed.GetProperty("status").GetString());
        Assert.Equal(LlmChatErrorCodes.OutputWithheld, completed.GetProperty("failure").GetProperty("code").GetString());
        Assert.True(audit.ReceivedIncomplete);
        Assert.Equal(expire, audit.Expired);
        var failure = Assert.Single(log.Entries);
        Assert.Contains(expire ? nameof(OperationCanceledException) : nameof(InvalidOperationException), failure);
        Assert.DoesNotContain(OutputProvider.Second, failure);
        await AssertRecordedAsync(host, operationId, string.Empty);
        Assert.Equal(1, provider.Calls);
    }

    private static async Task<Guid> StartAsync(HttpClient client) {
        var definition = await CreateActiveDefinitionAsync(client);
        var conversation = await CreateConversationAsync(client, definition.GetProperty("id").GetGuid(), "Output release");
        var operationId = Guid.NewGuid();
        using var posted = await client.PostAsJsonAsync($"/api/llm-conversations/{conversation.GetProperty("id").GetGuid():D}/turns",
            new {
                operationId,
                expectedTranscriptRevision = conversation.GetProperty("transcriptRevision").GetInt64(),
                message = "Return a short note."
            });
        Assert.Equal(HttpStatusCode.Accepted, posted.StatusCode);
        return operationId;
    }

    private static async Task AssertRecordedAsync(ApiTestHost host, Guid operationId, string expected) {
        var factory = host.App.Services.GetRequiredService<IDbContextFactory<SimpleChatsDbContext>>();
        await using var db = await factory.CreateDbContextAsync();
        var text = await db.Set<LlmChatOperationEventRow>().Where(row => row.OperationId == operationId)
            .OrderBy(row => row.Sequence).Select(row => row.Text).ToListAsync();
        Assert.Equal(expected, string.Concat(text));
        Assert.False(await db.Set<LlmChatMessageRow>().AnyAsync(row => row.TurnId == operationId && row.Role == LlmMessageRole.Assistant));
        var usage = Assert.Single(await db.Set<LlmChatInvocationRecordRow>().Where(row => row.OperationId == operationId).ToListAsync());
        Assert.Equal(11, usage.InputTokens);
        Assert.Equal(6, usage.OutputTokens);
    }

    private sealed class InterruptedAudit(ProjectTaskPlanScenarioClock clock, bool expire) : IPromptFirewall {
        private const int Revision = 7;
        public bool ReceivedIncomplete { get; private set; }
        public bool Expired { get; private set; }

        public ValueTask<PromptInspection> InspectAsync(PromptInput input, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public ValueTask<PromptAuthorization> AuthorizeAsync(PromptChannel channel,
            Func<CancellationToken, ValueTask<PromptInput>> createInput, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new PromptAuthorization(PromptInspection.Bypassed) {
                Revision = Revision, OutputMode = PromptOutputMode.Enforce
            });

        public ValueTask<PromptOutputMode> OutputModeAsync(PromptChannel channel, int revision, CancellationToken token = default) =>
            ValueTask.FromResult(PromptOutputMode.Enforce);

        public ValueTask RequireCurrentAsync(int revision, CancellationToken cancellationToken = default) =>
            revision == Revision ? ValueTask.CompletedTask : throw new UnauthorizedAccessException();

        public ValueTask<PromptAuthorization> AuthorizeOutputAsync(PromptInput output, PromptOutputKind kind, int revision,
            CancellationToken token = default) {
            ReceivedIncomplete = output.Incomplete && output.Text.Length == 0;
            if (expire) {
                clock.Advance(TimeSpan.FromSeconds(4));
                Expired = token.IsCancellationRequested;
                token.ThrowIfCancellationRequested();
            }
            throw new InvalidOperationException(OutputProvider.Second);
        }
    }

    private sealed class PipelineLog : ILogger<LlmChatStreamingPipeline> {
        public List<string> Entries { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => Entries.Add(formatter(state, exception) + exception);
    }

    private sealed class OutputProvider(string finishReason) : ILlmInvocationPort, ILlmStreamingInvocationPort {
        public const string First = "Public note.";
        public const string Second = " Private continuation.";
        public int Calls { get; private set; }

        public Task<LlmInvocationResult> InvokeAsync(LlmInvocationRequest request, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Streaming expected.");

        public async IAsyncEnumerable<LlmStreamingUpdate> StreamAsync(LlmInvocationRequest request,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default) {
            const LlmStreamingDeliveryMode delivery = LlmStreamingDeliveryMode.Incremental;
            yield return new LlmStreamingAttemptStarted(1, request.Provider.Id, request.Provider.Kind, request.Model,
                delivery, DateTimeOffset.UtcNow);
            await request.RevalidateAsync!(cancellationToken);
            Calls++;
            yield return new LlmStreamingTextDelta(1, First, 1);
            yield return new LlmStreamingTextDelta(1, Second, 2);
            yield return new LlmStreamingCompleted(1, request.Model, finishReason, new(11, 6), delivery, DateTimeOffset.UtcNow);
        }
    }
}
