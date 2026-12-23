using CanDoItAll.AgentFramework.Llm.Abstractions;
using CanDoItAll.AgentFramework.Llm.ProviderRuntime;
using CanDoItAll.AgentFramework.Maf;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.ProviderHistory;
using CanDoItAll.AgentFramework.Providers;
using Microsoft.Extensions.Logging.Abstractions;

namespace CanDoItAll.Tests.Unit;

public sealed class ProviderStreamingDispatchTests {
    private const string PrivateInput = "private-streaming-prompt";

    [Theory]
    [InlineData(LlmStreamingDeliveryMode.Incremental)]
    [InlineData(LlmStreamingDeliveryMode.CompletedFallback)]
    public async Task Confirmed_empty_retry_revalidates_each_attempt_before_the_driver_runs(LlmStreamingDeliveryMode mode) {
        var callsAtCheck = new List<int>();
        var checksAtDispatch = new List<int>();
        var driver = new ProviderHistoryTestDriver { EmptyFirstResponse = true };
        driver.OnInvoke = () => checksAtDispatch.Add(callsAtCheck.Count);
        var request = Request(mode) with {
            RevalidateAsync = token => {
                token.ThrowIfCancellationRequested();
                callsAtCheck.Add(driver.Calls);
                return ValueTask.CompletedTask;
            }
        };

        var updates = await CollectAsync(request, driver, new());

        Assert.Equal([0, 1], callsAtCheck);
        Assert.Equal([1, 2], checksAtDispatch);
        Assert.True(Assert.Single(updates.OfType<LlmStreamingFailed>()).RetryScheduled);
        Assert.Equal(2, Assert.Single(updates.OfType<LlmStreamingTextDelta>()).AttemptOrdinal);
        var completed = Assert.IsType<LlmStreamingCompleted>(updates[^1]);
        Assert.Equal(mode, completed.DeliveryMode);
        Assert.Equal(new LlmUsage(10, 5), completed.AttemptUsage);
        Assert.Equal(new LlmUsage(20, 10), completed.Usage);
    }

    [Theory]
    [InlineData(LlmStreamingDeliveryMode.Incremental, 1)]
    [InlineData(LlmStreamingDeliveryMode.Incremental, 2)]
    [InlineData(LlmStreamingDeliveryMode.CompletedFallback, 1)]
    [InlineData(LlmStreamingDeliveryMode.CompletedFallback, 2)]
    public async Task Revocation_prevents_the_first_or_retried_dispatch(LlmStreamingDeliveryMode mode, int denyAt) {
        var checks = 0;
        var driver = new ProviderHistoryTestDriver { EmptyFirstResponse = true };
        var history = new RecordingProviderHistory();
        var request = Request(mode) with {
            RevalidateAsync = _ => ++checks == denyAt
                ? ValueTask.FromException(new UnauthorizedAccessException(PrivateInput))
                : ValueTask.CompletedTask
        };

        var updates = await CollectAsync(request, driver, history);

        Assert.Equal(denyAt, checks);
        Assert.Equal(denyAt - 1, driver.Calls);
        Assert.Equal(driver.Calls, history.Completions.Count(item => item.Completion.Outcome == HistoryOutcome.Succeeded));
        var denied = history.Completions.Last().Completion;
        Assert.Equal(HistoryOutcome.Failed, denied.Outcome);
        Assert.Equal(HistoryUsageState.Unavailable, denied.Usage.State);
        Assert.Equal(HistoryPriceState.MissingUsage, denied.Price.State);
        Assert.Null(denied.Price.Amount);
        Assert.Empty(updates.OfType<LlmStreamingTextDelta>());
        var terminal = Assert.IsType<LlmStreamingFailed>(updates[^1]);
        Assert.False(terminal.RetryScheduled);
        Assert.Equal(denyAt == 1 ? LlmUsage.Zero : new LlmUsage(10, 5), terminal.Usage);
        Assert.DoesNotContain(PrivateInput, string.Join('|', updates), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(LlmStreamingDeliveryMode.Incremental)]
    [InlineData(LlmStreamingDeliveryMode.CompletedFallback)]
    public async Task Single_attempt_preserves_empty_result_usage_without_dispatching_again(LlmStreamingDeliveryMode mode) {
        var driver = new ProviderHistoryTestDriver { EmptyFirstResponse = true };
        var history = new RecordingProviderHistory();

        var updates = await CollectAsync(Request(mode) with { SingleAttempt = true }, driver, history);

        Assert.Equal(1, driver.Calls);
        Assert.Single(history.Completions);
        Assert.Collection(updates,
            first => Assert.Equal(mode, Assert.IsType<LlmStreamingAttemptStarted>(first).DeliveryMode),
            last => {
                var failure = Assert.IsType<LlmStreamingFailed>(last);
                Assert.Equal(LlmInvocationFailureKind.EmptyResponse, failure.FailureKind);
                Assert.Equal(new LlmUsage(10, 5), failure.Usage);
                Assert.False(failure.RetryScheduled);
            });
    }

    [Theory]
    [InlineData(LlmStreamingDeliveryMode.Incremental, false)]
    [InlineData(LlmStreamingDeliveryMode.Incremental, true)]
    [InlineData(LlmStreamingDeliveryMode.CompletedFallback, false)]
    [InlineData(LlmStreamingDeliveryMode.CompletedFallback, true)]
    public async Task Lost_response_before_first_delta_does_not_authorize_a_retry(LlmStreamingDeliveryMode mode, bool singleAttempt) {
        var driver = new ProviderHistoryTestDriver { OnInvoke = () => throw new IOException(PrivateInput) };
        var history = new RecordingProviderHistory();

        var updates = await CollectAsync(Request(mode) with { SingleAttempt = singleAttempt }, driver, history);

        Assert.Equal(1, driver.Calls);
        Assert.Equal(HistoryOutcome.Failed, Assert.Single(history.Completions).Completion.Outcome);
        Assert.False(Assert.IsType<LlmStreamingFailed>(updates[^1]).RetryScheduled);
        Assert.DoesNotContain(PrivateInput, string.Join('|', updates), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(LlmStreamingDeliveryMode.Incremental)]
    [InlineData(LlmStreamingDeliveryMode.CompletedFallback)]
    public async Task Lost_history_confirmation_after_empty_completion_never_repeats_inference(LlmStreamingDeliveryMode mode) {
        var driver = new ProviderHistoryTestDriver { EmptyFirstResponse = true };
        var history = new RecordingProviderHistory { FailCompletion = true };

        var updates = await CollectAsync(Request(mode), driver, history);

        Assert.Equal(1, driver.Calls);
        var recorded = Assert.Single(history.Completions);
        Assert.Equal(HistoryOutcome.Succeeded, recorded.Completion.Outcome);
        Assert.Equal(10, recorded.Completion.Usage.InputTokens);
        Assert.Equal(5, recorded.Completion.Usage.OutputTokens);
        Assert.False(Assert.IsType<LlmStreamingFailed>(updates[^1]).RetryScheduled);
    }

    [Theory]
    [InlineData(LlmStreamingDeliveryMode.Incremental, true)]
    [InlineData(LlmStreamingDeliveryMode.Incremental, false)]
    [InlineData(LlmStreamingDeliveryMode.CompletedFallback, true)]
    [InlineData(LlmStreamingDeliveryMode.CompletedFallback, false)]
    public async Task Metadata_only_changes_history_capture_without_changing_delivered_content(LlmStreamingDeliveryMode mode, bool metadataOnly) {
        var request = Request(mode) with { MetadataOnly = metadataOnly };
        var history = new RecordingProviderHistory { Mode = HistoryCaptureMode.Detailed };

        var updates = await CollectAsync(request, new ProviderHistoryTestDriver(), history);

        var text = Assert.Single(updates.OfType<LlmStreamingTextDelta>()).Delta;
        Assert.Equal(mode == LlmStreamingDeliveryMode.Incremental ? "first" : "answer", text);
        Assert.Equal(mode, Assert.IsType<LlmStreamingCompleted>(updates[^1]).DeliveryMode);
        Assert.Equal(metadataOnly ? null : request.History.CurrentTurn, Assert.Single(history.Inputs));
        var recorded = Assert.Single(history.Completions);
        Assert.Equal(metadataOnly ? null : text, recorded.Response);
        Assert.Equal(HistoryOutcome.Succeeded, recorded.Completion.Outcome);
        Assert.Equal(10, recorded.Completion.Usage.InputTokens);
        Assert.Equal(5, recorded.Completion.Usage.OutputTokens);
        Assert.Single(request.History.Attempts.EvidenceSnapshot());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Metadata_only_stream_driver_omits_turn_and_partial_text_on_failure_or_early_disposal(bool interrupt) {
        var history = new RecordingProviderHistory { Mode = HistoryCaptureMode.Detailed };
        var driver = Factory(new ProviderHistoryTestDriver { FailAfterStreamUsage = true }, history)
            .Resolve<IProviderStreamingChatCompletionDriver>(ProviderKind.OpenAi);
        var provider = ProviderHistoryTestDriver.Provider();
        var request = new ProviderChatCompletionRequest(provider, provider.DefaultModel, "", [], PrivateInput) { MetadataOnly = true };
        await using (var stream = driver.StreamChatAsync(request).GetAsyncEnumerator()) {
            Assert.True(await stream.MoveNextAsync());
            Assert.Equal("first", Assert.IsType<ProviderChatTextDelta>(stream.Current).Text);
            if (!interrupt) {
                await Assert.ThrowsAsync<IOException>(() => stream.MoveNextAsync().AsTask());
            }
        }

        Assert.Null(Assert.Single(history.Inputs));
        var recorded = Assert.Single(history.Completions);
        Assert.Null(recorded.Response);
        Assert.Equal(interrupt ? HistoryOutcome.Cancelled : HistoryOutcome.Failed, recorded.Completion.Outcome);
        if (!interrupt) {
            Assert.Equal(10, recorded.Completion.Usage.InputTokens);
            Assert.Equal(5, recorded.Completion.Usage.OutputTokens);
        }
    }

    [Theory]
    [InlineData(ProviderKind.Ollama, ProviderTransportKind.ChatCompletions, false)]
    [InlineData(ProviderKind.Ollama, ProviderTransportKind.ChatCompletions, true)]
    [InlineData(ProviderKind.OpenAi, ProviderTransportKind.ChatCompletions, false)]
    [InlineData(ProviderKind.OpenAi, ProviderTransportKind.ChatCompletions, true)]
    [InlineData(ProviderKind.OpenAi, ProviderTransportKind.Responses, false)]
    [InlineData(ProviderKind.OpenAi, ProviderTransportKind.Responses, true)]
    [InlineData(ProviderKind.AzureOpenAi, ProviderTransportKind.ChatCompletions, false)]
    [InlineData(ProviderKind.AzureOpenAi, ProviderTransportKind.ChatCompletions, true)]
    [InlineData(ProviderKind.AzureOpenAi, ProviderTransportKind.Responses, false)]
    [InlineData(ProviderKind.AzureOpenAi, ProviderTransportKind.Responses, true)]
    public async Task Revocation_after_history_start_stops_the_prepared_http_request(
        ProviderKind kind, ProviderTransportKind transport, bool streaming) {
        var provider = ProviderHistoryTestDriver.Provider() with {
            Kind = kind,
            Transport = transport,
            BaseUrl = "https://example.invalid",
            ModelPrices = [new("history-model", 1m, 1m, 2m)]
        };
        var history = new RecordingProviderHistory();
        var boundary = new RecordingTransport();
        using var client = new HttpClient(boundary);
        IAgentProviderDriver driver = kind switch {
            ProviderKind.OpenAi => new OpenAiProviderDriver(client, boundary),
            ProviderKind.AzureOpenAi => new AzureOpenAiProviderDriver(client, boundary),
            ProviderKind.Ollama => new OllamaProviderDriver(client),
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
        var checks = 0;
        var request = new LlmInvocationRequest(provider, provider.DefaultModel, [new(LlmMessageRole.User, PrivateInput)]) {
            MetadataOnly = true,
            RevalidateAsync = _ => {
                checks++;
                return history.Starts.IsEmpty ? ValueTask.CompletedTask :
                    ValueTask.FromException(new UnauthorizedAccessException(PrivateInput));
            }
        };
        if (streaming) {
            var updates = await CollectAsync(request, driver, history);
            Assert.False(Assert.IsType<LlmStreamingFailed>(updates[^1]).RetryScheduled);
        } else {
            var descriptors = new ProviderProfileRuntimeDescriptorStore();
            await using var pool = new ProviderRuntimePool(descriptors, new ProviderRuntimeHandleFactory(Factory(driver, history)));
            var adapter = new ProviderBackedLlmInvocationAdapter(descriptors, pool);
            var failure = await Assert.ThrowsAsync<LlmInvocationException>(() => adapter.InvokeAsync(request));
            Assert.Null(failure.InnerException);
        }

        Assert.Equal(1, checks);
        Assert.Equal(kind == ProviderKind.Ollama ? 0 : 1, boundary.CredentialsRead);
        Assert.Equal(0, boundary.Sends);
        Assert.Null(Assert.Single(history.Inputs));
        var recorded = Assert.Single(history.Completions);
        Assert.Equal(HistoryOutcome.Failed, recorded.Completion.Outcome);
        Assert.Equal(HistoryPriceState.MissingUsage, recorded.Completion.Price.State);
        Assert.Null(recorded.Completion.Price.Amount);
        Assert.Null(recorded.Response);
    }

    private sealed class RecordingTransport : HttpMessageHandler, IProviderDriverCredentialResolver {
        public int CredentialsRead { get; private set; }
        public int Sends { get; private set; }

        public ProviderDriverCredential Resolve(ProviderProfile provider) {
            CredentialsRead++;
            return ProviderDriverCredential.Resolved("test-key");
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) {
            Sends++;
            throw new IOException("Unexpected dispatch");
        }
    }

    private static LlmInvocationRequest Request(LlmStreamingDeliveryMode mode) {
        var provider = ProviderHistoryTestDriver.Provider() with {
            SupportsStreaming = mode == LlmStreamingDeliveryMode.Incremental,
            ModelPrices = [new("history-model", 1m, 1m, 2m)]
        };
        return new(provider, provider.DefaultModel, [new(LlmMessageRole.User, PrivateInput)]) {
            History = HistoryInvocationContext.Create(currentTurn: new(PrivateInput, 1))
        };
    }

    private static HistoryProviderDriverFactory Factory(IAgentProviderDriver driver, RecordingProviderHistory history) =>
        new(new AgentProviderDriverRegistryBuilder().AddDriver(driver).Build(), history, TimeProvider.System);

    private static async Task<List<LlmStreamingUpdate>> CollectAsync(LlmInvocationRequest request,
        IAgentProviderDriver driver, RecordingProviderHistory history) {
        var descriptors = new ProviderProfileRuntimeDescriptorStore();
        await using var pool = new ProviderRuntimePool(descriptors, new ProviderRuntimeHandleFactory(Factory(driver, history)));
        var adapter = new ProviderBackedLlmStreamingInvocationAdapter(descriptors, pool,
            TimeProvider.System, NullLogger<ProviderBackedLlmStreamingInvocationAdapter>.Instance);
        return await adapter.StreamAsync(request).ToListAsync();
    }
}
