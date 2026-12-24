using System.Net;
using System.Net.Http.Json;
using CanDoItAll.AgentFramework.Llm.Abstractions;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Application;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Common;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Operations;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Persistence;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Persistence.Entities;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Ports;
using CanDoItAll.AgentFramework.ProviderHistory;
using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Modules.AgentFramework;
using CanDoItAll.Modules.Prompts;
using CanDoItAll.Modules.Workspace.ApiAccess;
using CanDoItAll.SharedKernel;
using CanDoItAll.Tests.Support;
using CanDoItAll.Web.Api;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using static CanDoItAll.Tests.Integration.LlmChats.LlmChatsApiPostgreSqlIntegrationTests;

namespace CanDoItAll.Tests.Integration.LlmChats;

[Trait("Category", "HostPlatform")]
public sealed partial class LlmChatReleasePostgreSqlTests {
    [Theory]
    [InlineData(PromptOutputMode.None, false, false)]
    [InlineData(PromptOutputMode.Observe, false, false)]
    [InlineData(PromptOutputMode.Enforce, false, false)]
    [InlineData(PromptOutputMode.Enforce, true, false)]
    [InlineData(PromptOutputMode.Observe, false, true)]
    [InlineData(PromptOutputMode.Enforce, false, true)]
    public async Task Revocation_before_commit_rolls_back_pending_delivery_and_only_retains_previously_released_text(
        PromptOutputMode mode, bool assistant, bool revokeCredential) {
        var provider = new OutputProvider("stop");
        var barrier = new ReleaseBarrier(mode == PromptOutputMode.Observe ? 2 : 1, assistant);
        await using var host = await ApiTestHost.CreateAsync(jwtEnabled: revokeCredential, configureServices: services => {
            ConfigureProviderBoundary(services, CreateProvider(), provider);
            services.AddScoped<WebLlmChatExecutionAuthority>();
            services.AddScoped<ILlmChatExecutionAuthority>(sp => new PausingAuthority(
                sp.GetRequiredService<WebLlmChatExecutionAuthority>(), sp.GetRequiredService<SimpleChatsDbContext>(), barrier));
        });
        await using var scope = host.App.Services.CreateAsyncScope();
        var policies = await PreparePolicyAsync(scope.ServiceProvider, mode);
        var revision = (await policies.CurrentAsync(default)).Revision;
        const string operatorName = "simple-chat-dispatch";
        if (revokeCredential) {
            Authenticate(host, operatorName);
        }
        var operationId = await StartAsync(host.Client);
        var previouslyReleased = assistant ? OutputProvider.First + OutputProvider.Second :
            mode == PromptOutputMode.Observe ? OutputProvider.First : string.Empty;
        LlmChatDefinitionId definition;
        try {
            definition = await barrier.Reached.Task.WaitAsync(TimeSpan.FromSeconds(10));
            var factory = host.App.Services.GetRequiredService<IDbContextFactory<SimpleChatsDbContext>>();
            await using var independent = await factory.CreateDbContextAsync();
            Assert.Equal(previouslyReleased, await ReadDeltasAsync(independent, operationId));
            if (revokeCredential) {
                var registry = host.App.Services.GetRequiredService<IApiTokenRegistry>();
                var caller = Assert.Single((await registry.SearchAsync(new(operatorName))).Items);
                await registry.RevokeAsync(caller.Id, DateTimeOffset.UtcNow);
                Authenticate(host, "another-simple-chat-dispatch");
            } else {
                var publications = scope.ServiceProvider.GetRequiredService<RemoteTemplatePublicationStore>();
                var current = await publications.GetSharingAsync(RemoteTemplateKind.SimpleChat, definition.Value, default);
                Assert.True(current.ApiAvailable);
                await publications.SetSharingAsync(RemoteTemplateKind.SimpleChat, definition.Value, current,
                    current with { ApiAvailable = false }, null, default);
            }
        } finally {
            barrier.Release.TrySetResult();
        }
        var completed = await WaitForOperationTerminalAsync(host.Client, $"/api/llm-chat-operations/{operationId:D}");
        Assert.Equal("failed", completed.GetProperty("status").GetString());
        Assert.Equal(LlmChatErrorCodes.AuthorizationChanged, completed.GetProperty("failure").GetProperty("code").GetString());
        Assert.Equal(revision, (await policies.CurrentAsync(default)).Revision);
        await AssertRecordedAsync(host, operationId, previouslyReleased, completedAttempt: mode == PromptOutputMode.Enforce);
        Assert.Equal(1, provider.Calls);
        if (revokeCredential) {
            var second = await StartAsync(host.Client, definition.Value);
            var allowed = await WaitForOperationTerminalAsync(host.Client, $"/api/llm-chat-operations/{second:D}");
            Assert.Equal("succeeded", allowed.GetProperty("status").GetString());
            Assert.Equal(2, provider.Calls);
        }
    }

    private static async Task<PromptPolicyAdministration> PreparePolicyAsync(IServiceProvider services, PromptOutputMode mode) {
        var policies = ActivatorUtilities.CreateInstance<PromptPolicyAdministration>(services, new Operator());
        if (mode != PromptOutputMode.None) {
            var protection = mode == PromptOutputMode.Observe ? PromptProtection.Observe : PromptProtection.Enforce;
            await policies.PublishAsync(new PromptPolicyDraft(0, true, "Test release authority", []) {
                OutputRules = [new("response", [PromptChannel.SimpleChat], protection)]
            }, default);
        }
        return policies;
    }

    private static void Authenticate(ApiTestHost host, string subject) {
        var token = host.App.Services.GetRequiredService<IApiTokenService>().IssueToken(new() {
            Subject = subject, DisplayName = "Simple Chat test operator",
            Scopes = [ApiAccessScopeNames.ReadLlmChats, ApiAccessScopeNames.ManageLlmChats, ApiAccessScopeNames.ExecuteLlmChats]
        });
        host.Client.DefaultRequestHeaders.Authorization = new(token.TokenType, token.Token);
    }

    private sealed class ReleaseBarrier(int chunks, bool assistant) {
        public TaskCompletionSource<LlmChatDefinitionId> Reached { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task PauseAsync(SimpleChatsDbContext db, LlmChatOperation operation, LlmChatDefinitionId definition,
            CancellationToken token) {
            if (operation.Status != LlmChatOperationStatus.Running || db.Database.CurrentTransaction is null || Reached.Task.IsCompleted) {
                return;
            }
            var id = operation.Id.Value;
            var count = await db.Set<LlmChatOperationEventRow>().CountAsync(row => row.OperationId == id && row.Text != "", token);
            var hasAssistant = await db.Set<LlmChatMessageRow>().AnyAsync(row => row.TurnId == id && row.Role == LlmMessageRole.Assistant, token);
            if (count == chunks && assistant == hasAssistant && Reached.TrySetResult(definition)) {
                await Release.Task.WaitAsync(TimeSpan.FromSeconds(15), token);
            }
        }
    }

    private sealed class PausingAuthority(WebLlmChatExecutionAuthority inner, SimpleChatsDbContext db, ReleaseBarrier barrier)
        : ILlmChatExecutionAuthority {
        public ValueTask<HistoryCaller> ResolveOwnerAsync(LlmChatConversationId conversation, Guid ownerAccountId, CancellationToken token)
            => inner.ResolveOwnerAsync(conversation, ownerAccountId, token);

        public ValueTask RequireReplayAsync(LlmChatOperation operation, LlmChatDefinitionId definition, CancellationToken token)
            => inner.RequireReplayAsync(operation, definition, token);

        public async ValueTask RequireAsync(LlmChatOperation operation, LlmChatDefinitionId definition, bool protectedTransfer,
            CancellationToken token) {
            await barrier.PauseAsync(db, operation, definition, token);
            await inner.RequireAsync(operation, definition, protectedTransfer, token);
        }
    }

    private sealed class Operator : IPromptPolicyAccess {
        public ValueTask<string> RequireAdministratorAsync(CancellationToken token) => ValueTask.FromResult("test-operator");
    }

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

    private static async Task<Guid> StartAsync(HttpClient client, Guid? existing = null) {
        var id = existing ?? (await CreateActiveDefinitionAsync(client)).GetProperty("id").GetGuid();
        var conversation = await CreateConversationAsync(client, id, "Output release");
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

    private static async Task<string> ReadDeltasAsync(SimpleChatsDbContext db, Guid operationId) =>
        string.Concat(await db.Set<LlmChatOperationEventRow>().Where(row => row.OperationId == operationId)
            .OrderBy(row => row.Sequence).Select(row => row.Text).ToListAsync());

    private static async Task AssertRecordedAsync(ApiTestHost host, Guid operationId, string expected, bool completedAttempt = true) {
        var factory = host.App.Services.GetRequiredService<IDbContextFactory<SimpleChatsDbContext>>();
        await using var db = await factory.CreateDbContextAsync();
        Assert.Equal(expected, await ReadDeltasAsync(db, operationId));
        Assert.False(await db.Set<LlmChatMessageRow>().AnyAsync(row => row.TurnId == operationId && row.Role == LlmMessageRole.Assistant));
        var usage = Assert.Single(await db.Set<LlmChatInvocationRecordRow>().Where(row => row.OperationId == operationId).ToListAsync());
        if (completedAttempt) {
            Assert.Equal(11, usage.InputTokens);
            Assert.Equal(6, usage.OutputTokens);
        } else {
            Assert.Equal(LlmChatInvocationUsageEvidenceStatus.MissingAfterProviderActivity, usage.UsageStatus);
        }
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
