using System.Text;
using CanDoItAll.AgentFramework.Maf;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.ProviderHistory;
using CanDoItAll.AgentFramework.Providers;

namespace CanDoItAll.Tests.Unit.AgentFramework.Providers;

public sealed partial class ProviderSharedDispatchTests {
    public enum Receipt { Final, MissingOutput, MissingCache, MissingMarker, Interim, HistoryWriteFailed }

    [Theory]
    [InlineData(false, ProviderTransportKind.ChatCompletions, Receipt.Final)]
    [InlineData(true, ProviderTransportKind.ChatCompletions, Receipt.Final)]
    [InlineData(false, ProviderTransportKind.Responses, Receipt.Final)]
    [InlineData(true, ProviderTransportKind.Responses, Receipt.Final)]
    [InlineData(false, ProviderTransportKind.ChatCompletions, Receipt.MissingOutput)]
    [InlineData(true, ProviderTransportKind.ChatCompletions, Receipt.MissingOutput)]
    [InlineData(false, ProviderTransportKind.ChatCompletions, Receipt.MissingCache)]
    [InlineData(true, ProviderTransportKind.ChatCompletions, Receipt.MissingMarker)]
    [InlineData(true, ProviderTransportKind.ChatCompletions, Receipt.Interim)]
    [InlineData(true, ProviderTransportKind.ChatCompletions, Receipt.HistoryWriteFailed)]
    public async Task Withheld_output_settles_once_only_for_a_confirmed_final_receipt(bool streaming,
        ProviderTransportKind protocol, Receipt receipt) {
        var provider = profile with { Transport = protocol, ModelPrices = [new(Model, 2, 1, 4)] };
        var history = new RecordingProviderHistory { FailCompletion = receipt == Receipt.HistoryWriteFailed };
        using var transport = new WithheldTransport(streaming, protocol, receipt);
        using var client = new HttpClient(transport, disposeHandler: false);
        var registry = new HistoryProviderDriverFactory(
            new AgentProviderDriverRegistry([new OpenAiProviderDriver(client, transport)]), history, TimeProvider.System);
        var gate = new ProviderDispatchLaneGate(registry, store);
        await using var runtime = new ProviderRuntimeHandle(ProviderRuntimeDescriptor.FromProfile(provider), registry, gate);
        var request = Request(provider);
        var payload = request.Payload with { RequireCompleteResponse = true, MetadataOnly = true };
        var operation = runtime.DispatchAsync(request with { Payload = payload }, async (context, token) => {
            if (streaming) {
                var driver = registry.Resolve<IProviderStreamingChatCompletionDriver>(provider.Kind);
                await foreach (var update in driver.StreamChatAsync(context.Payload, token)) {
                    Assert.Fail("The incomplete response must not be delivered.");
                }
            } else {
                await registry.Resolve<IProviderChatCompletionDriver>(provider.Kind).CompleteChatAsync(context.Payload, token);
            }
            return true;
        });
        if (history.FailCompletion) {
            await Assert.ThrowsAsync<ProviderHistoryException>(() => operation);
        } else if (streaming) {
            await Assert.ThrowsAsync<InvalidOperationException>(() => operation);
        } else {
            await Assert.ThrowsAsync<ProviderDecisionResponseException>(() => operation);
        }
        var settled = await store.Completion.Task.WaitAsync(Guard);
        var transfer = Assert.Single(store.Accepted);
        var attempt = Assert.Single(transfer.Attempts);
        var evidence = Assert.Single(history.Completions);
        Assert.True(settled.Sent);
        Assert.Equal(transfer.TransferId, settled.Id);
        Assert.Equal(attempt.Id, evidence.Start.AttemptId);
        Assert.Equal(1, transport.Calls);
        Assert.Equal(1, store.Released);
        Assert.Equal(HistoryOutcome.Failed, evidence.Completion.Outcome);
        Assert.Null(evidence.Response);
        Assert.Null(Assert.Single(history.Inputs));
        Assert.Equal(10, evidence.Completion.Usage.InputTokens);
        if (receipt is Receipt.Final or Receipt.HistoryWriteFailed) {
            var charge = Assert.IsType<ProviderTransferCharge>(settled.Charge);
            Assert.Equal("USD", charge.Currency);
            Assert.Equal(.000038m, charge.Total);
            Assert.Equal(new KeyValuePair<ProviderAttemptId, decimal>(attempt.Id, .000038m), Assert.Single(charge.Items));
            Assert.Equal(HistoryPriceState.CalculatedAtExecution, evidence.Completion.Price.State);
            Assert.Equal(charge.Total, evidence.Completion.Price.Amount);
            Assert.Equal(HistoryUsageState.Complete, evidence.Completion.Usage.State);
        } else {
            Assert.Null(settled.Charge);
            Assert.Null(evidence.Completion.Price.Amount);
            if (receipt == Receipt.MissingCache) {
                Assert.Equal(HistoryPriceState.PartialEstimate, evidence.Completion.Price.State);
            } else {
                Assert.Equal(HistoryUsageState.Partial, evidence.Completion.Usage.State);
            }
        }
    }

    private sealed class WithheldTransport(bool streaming, ProviderTransportKind protocol, Receipt receipt)
        : HttpMessageHandler, IProviderDriverCredentialResolver {
        public int Calls { get; private set; }

        public ProviderDriverCredential Resolve(ProviderProfile provider) => ProviderDriverCredential.Resolved("test-only");

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) {
            Calls++;
            var body = protocol == ProviderTransportKind.Responses ? ResponsesBody() : ChatBody();
            return Task.FromResult(new HttpResponseMessage {
                Content = new StringContent(body, Encoding.UTF8, streaming ? "text/event-stream" : "application/json")
            });
        }

        private string ResponsesBody() {
            const string response = """
                {"status":"incomplete","usage":{"input_tokens":10,"output_tokens":5,"input_tokens_details":{"cached_tokens":2}}}
                """;
            return streaming ? "data: {\"type\":\"response.incomplete\",\"response\":" + response + "}\n\n" : response;
        }

        private string ChatBody() {
            var usage = receipt switch {
                Receipt.MissingOutput => """{"prompt_tokens":10}""",
                Receipt.MissingCache => """{"prompt_tokens":10,"completion_tokens":5}""",
                _ => """{"prompt_tokens":10,"completion_tokens":5,"prompt_tokens_details":{"cached_tokens":2}}"""
            };
            if (!streaming) {
                return $$$"""
                    {"choices":[{"finish_reason":"length","message":{"content":"withheld"}}],"usage":{{{usage}}}}
                    """;
            }
            const string terminal = "data: {\"choices\":[{\"index\":0,\"delta\":{},\"finish_reason\":\"length\"}]}\n\n";
            var observation = "data: {\"choices\":[],\"usage\":" + usage + "}\n\n";
            var marker = receipt == Receipt.MissingMarker ? "" : "data: [DONE]\n\n";
            return (receipt == Receipt.Interim ? observation + terminal : terminal + observation) + marker;
        }
    }
}
