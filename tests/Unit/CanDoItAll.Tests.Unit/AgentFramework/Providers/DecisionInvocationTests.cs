using System.Net;
using System.Text;
using System.Text.Json;
using CanDoItAll.AgentFramework.Llm.Abstractions;
using CanDoItAll.AgentFramework.Llm.ProviderRuntime;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.ProviderHistory;
using CanDoItAll.AgentFramework.Providers;
using Microsoft.Extensions.Logging;

namespace CanDoItAll.Tests.Unit.AgentFramework.Providers;

public sealed class DecisionInvocationTests {
    private const string Model = "catalog-model";
    private const string Endpoint = "http://127.0.0.1:11434";
    private const string LocalCapability = """{"capabilities":["decision"]}""";
    private const string NativeAnswer = """
        {"answers":{"green":{"type":"noul","noul":0.99}},"usage":{"input_tokens":372,"output_tokens":0}}
        """;
    private static readonly DecisionOption[] Colors = [new("blue", "Blue"), new("green", "Green")];
    private static readonly DecisionQuestion[] Questions = [
        new("green", "Is it green?"), new("color", "Which color?", DecisionQuestionKind.Choice, Colors),
        new("level", "How green?", DecisionQuestionKind.Score, [new("none", "Not green"), new("all", "Entirely green")])
    ];

    [Fact]
    public void Decision_only_models_are_rejected_on_chat_dispatch_and_cannot_be_configured_for_structured_chat() {
        var binding = new DecisionModelBinding(Model, DecisionProtocol.Ollama, Endpoint, DecisionOnly: true);
        var profile = ProfileFor(ProviderKind.Ollama, DecisionModelPolicy.Write("{}", [binding]));
        Assert.False(DecisionModelPolicy.SupportsChat(profile, Model));
        Assert.True(DecisionModelPolicy.SupportsChat(profile, "another-model"));
        Assert.Throws<ProviderModelSelectionException>(() => new ProviderDispatchQuery(profile,
            AgentProviderCapabilityKind.ChatCompletion, AgentProviderOperationKind.CompleteChat, Model));
        Assert.Throws<JsonException>(() => DecisionModelPolicy.Write(profile.ConfigurationJson,
            [binding, new(Model, DecisionProtocol.StructuredChat, Endpoint)]));
    }

    [Fact]
    public async Task Ollama_verifies_local_model_then_sends_one_request_with_named_questions_and_prices_the_usage() {
        await using var test = new Fixture(DecisionProtocol.Ollama, local: true);
        test.Reply = path => path == "/api/show" ? LocalCapability : """
            {"answers":{"color":{"type":"choice","choice":"green","probabilities":{"green":0.98,"blue":0.02}},
            "green":{"type":"noul","noul":0.999033},"level":{"type":"score","score":0.998249,"probabilities":{"0":0.001751,"1":0.998249}}},
            "usage":{"input_tokens":372,"output_tokens":0}}
            """;
        var rechecks = 0;
        var result = await test.InvokeAsync(test.Request with {
            Questions = Questions, RequireLocal = true, RevalidateAsync = _ => {
                rechecks++;
                return ValueTask.CompletedTask;
            }
        });
        Assert.Equal(2, rechecks);
        Assert.Equal(["/api/show", "/v1/systemone"], test.Calls.Select(call => call.Path));
        using var body = JsonDocument.Parse(test.Calls[1].Body);
        Assert.Equal(test.Request.Input, body.RootElement.GetProperty("state").GetString());
        Assert.Equal("noul", body.RootElement.GetProperty("questions").GetProperty("green").GetProperty("type").GetString());
        Assert.Equal("Green", body.RootElement.GetProperty("questions").GetProperty("color").GetProperty("criteria").GetProperty("green").GetString());
        Assert.Equal(0.999033, result.Answers[0].Probability);
        Assert.Equal("green", result.Answers[1].Choice);
        Assert.Equal([0.02, 0.98], result.Answers[1].Distribution);
        Assert.Equal(0.998249, result.Answers[2].Score);
        Assert.Equal(new LlmUsage(372, 0), result.Usage);
        Assert.Equal(0.000372m, result.Cost);
        Assert.Equal("USD", result.Currency);
    }

    [Fact]
    public async Task OpenAI_native_decisions_preserve_correlation_input_and_level_order() {
        await using var test = new Fixture(DecisionProtocol.OpenAI);
        test.Reply = _ => """
            {"answers":[{"name":"level","type":"score","score":0.9,"probabilities":[
            {"label":"all","value":1,"probability":0.9},{"label":"none","value":0,"probability":0.1}]},
            {"name":"green","type":"predicate","probability":0.99},
            {"name":"color","type":"choice","choice":"green","probabilities":[
            {"value":"green","probability":0.98},{"value":"blue","probability":0.02}]}],
            "usage":{"input_tokens":100,"input_tokens_details":{"cached_tokens":40},"output_tokens":2}}
            """;
        var result = await test.InvokeAsync(test.Request with { Questions = Questions });
        var call = Assert.Single(test.Calls);
        Assert.Equal("/v1/decisions", call.Path);
        using var body = JsonDocument.Parse(call.Body);
        Assert.Equal(test.Request.Input, body.RootElement.GetProperty("input").GetString());
        Assert.Equal("green", body.RootElement.GetProperty("questions")[0].GetProperty("name").GetString());
        Assert.Equal("all", body.RootElement.GetProperty("questions")[2].GetProperty("levels")[1].GetProperty("label").GetString());
        Assert.Equal(test.Request.OperationId, result.OperationId);
        Assert.Equal("green", result.Answers[1].Choice);
        Assert.Equal([0.1, 0.9], result.Answers[2].Distribution);
        Assert.Equal(new LlmUsage(100, 2, 40), result.Usage);
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests, DecisionFailureKind.ProviderFailure, 429)]
    [InlineData(HttpStatusCode.BadGateway, DecisionFailureKind.ProviderFailure, 502)]
    [InlineData(HttpStatusCode.OK, DecisionFailureKind.InvalidResponse, null)]
    [InlineData(null, DecisionFailureKind.TimedOut, null)]
    public async Task OpenAI_failures_log_only_correlated_diagnostics_without_replay(HttpStatusCode? status,
        DecisionFailureKind kind, int? loggedStatus) {
        await using var test = new Fixture(DecisionProtocol.OpenAI) {
            Status = status ?? HttpStatusCode.OK,
            Reply = _ => status is null ? throw new TimeoutException("sensitive") : "sensitive"
        };
        var error = await Assert.ThrowsAsync<DecisionInvocationException>(() => test.InvokeAsync());
        Assert.Equal(kind, error.Kind);
        Assert.Equal(status.HasValue ? DecisionDelivery.ResponseReceived : DecisionDelivery.DeliveryUnknown, error.Delivery);
        Assert.Null(error.InnerException);
        Assert.Equal("/v1/decisions", Assert.Single(test.Calls).Path);
        var log = Assert.Single(test.Warnings);
        Assert.Equal(test.Request.OperationId, log["OperationId"]);
        Assert.Equal(test.Profile.Id, log["ProviderId"]);
        Assert.Equal(kind, log["Kind"]);
        Assert.Equal("Dispatch", log["Phase"]?.ToString());
        Assert.Equal(loggedStatus, log["StatusCode"]);
        var diagnostic = JsonSerializer.Serialize(log);
        Assert.DoesNotContain("sensitive", diagnostic, StringComparison.Ordinal);
        Assert.DoesNotContain(test.Request.Input, diagnostic, StringComparison.Ordinal);
        Assert.DoesNotContain(test.Request.Questions[0].Text, diagnostic, StringComparison.Ordinal);
        Assert.DoesNotContain("test-only", diagnostic, StringComparison.Ordinal);
        Assert.DoesNotContain(Endpoint, diagnostic, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Withdrawn_authority_prevents_even_the_local_capability_query() {
        await using var test = new Fixture(DecisionProtocol.Ollama, local: true);
        var dispatched = false;
        var request = test.Request with {
            AuthorizeProbeAsync = _ => throw new UnauthorizedAccessException(),
            RevalidateAsync = _ => {
                dispatched = true;
                return ValueTask.CompletedTask;
            }
        };
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => test.InvokeAsync(request));
        Assert.Empty(test.Calls);
        Assert.False(dispatched);
    }

    [Fact]
    public async Task Revalidation_failure_is_identified_before_provider_send_and_propagates_unchanged() {
        await using var test = new Fixture(DecisionProtocol.OpenAI);
        var denied = new UnauthorizedAccessException("sensitive");
        var request = test.Request with { RevalidateAsync = _ => throw denied };
        Assert.Same(denied, await Assert.ThrowsAsync<UnauthorizedAccessException>(() => test.InvokeAsync(request)));
        Assert.Empty(test.Calls);
        var log = Assert.Single(test.Warnings);
        Assert.Equal("Revalidation", log["Phase"]?.ToString());
        Assert.Null(log["StatusCode"]);
        Assert.DoesNotContain("sensitive", JsonSerializer.Serialize(log), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{"type":"noul","noul":1.001}""", DecisionFailureKind.InvalidResponse)]
    [InlineData("""{"type":"noul","noul":0,"noul":1}""", DecisionFailureKind.InvalidResponse)]
    [InlineData("""{"type":"noul","noul":"1"}""", DecisionFailureKind.InvalidResponse)]
    [InlineData("""{"type":"refusal","reason":"sensitive"}""", DecisionFailureKind.Refused)]
    [InlineData("""{"type":"choice","choice":"green"}""", DecisionFailureKind.InvalidResponse)]
    public async Task Invalid_native_answers_never_trigger_a_second_call_or_expose_content(string response, DecisionFailureKind kind) {
        await using var test = new Fixture(DecisionProtocol.Ollama);
        test.Reply = _ => NativeAnswer.Replace("""{"type":"noul","noul":0.99}""", response, StringComparison.Ordinal);
        var error = await Assert.ThrowsAsync<DecisionInvocationException>(() => test.InvokeAsync());
        Assert.Equal(kind, error.Kind);
        Assert.Single(test.Calls);
        Assert.Null(error.InnerException);
        Assert.DoesNotContain("sensitive", error.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{"capabilities":["decision"],"remote_model":"other"}""")]
    [InlineData("""{"capabilities":["decision"],"remote_host":"cloud"}""")]
    [InlineData("""{"capabilities":["completion"]}""")]
    public async Task Local_attestation_rejects_remote_or_unsupported_models_before_any_content_is_sent(string show) {
        await using var test = new Fixture(DecisionProtocol.Ollama, local: true);
        test.Reply = _ => show;
        var failure = await Assert.ThrowsAsync<DecisionInvocationException>(() => test.InvokeAsync(test.Request with { RequireLocal = true }));
        Assert.Equal(DecisionDelivery.NotSent, failure.Delivery);
        var call = Assert.Single(test.Calls);
        Assert.Equal("/api/show", call.Path);
        Assert.DoesNotContain("notebook", call.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Unapproved_protocol_invalid_questions_and_unsupported_images_fail_before_dispatch() {
        await using var test = new Fixture(DecisionProtocol.Ollama);
        var request = test.Request;
        await Reject(request with { Target = request.Target with { Protocol = DecisionProtocol.StructuredChat } }, DecisionFailureKind.Unsupported);
        await Reject(request with { RequireLocal = true }, DecisionFailureKind.Unsupported);
        await Reject(request with { Questions = [Questions[0], Questions[0]] }, DecisionFailureKind.InvalidRequest);
        await Reject(request with { Questions = [new("id", "Which?", DecisionQuestionKind.Choice)] }, DecisionFailureKind.InvalidRequest);
        await Reject(request with { Attachments = [new("file", "image/png", new byte[] { 1 })] }, DecisionFailureKind.InvalidRequest);
        await Reject(request with { Attachments = [new("file", "image/jpeg", new byte[] { 255, 216, 255, 0 })] }, DecisionFailureKind.Unsupported);
        Assert.Empty(test.Calls);

        async Task Reject(DecisionRequest value, DecisionFailureKind kind) =>
            Assert.Equal(kind, (await Assert.ThrowsAsync<DecisionInvocationException>(() => test.InvokeAsync(value))).Kind);
    }

    [Fact]
    public async Task Predicate_instructions_define_both_endpoints_and_omit_unrelated_answer_formats() {
        await using var test = new Fixture(DecisionProtocol.StructuredChat);
        test.Reply = _ => Chat("""{"green":0}""");
        await test.InvokeAsync();
        using var document = JsonDocument.Parse(Assert.Single(test.Calls).Body);
        var instructions = document.RootElement.GetProperty("messages")[0].GetProperty("content").GetString()!;
        Assert.Contains("1 for clearly true", instructions, StringComparison.Ordinal);
        Assert.Contains("0 for clearly false", instructions, StringComparison.Ordinal);
        Assert.DoesNotContain("Choice", instructions, StringComparison.Ordinal);
        Assert.DoesNotContain("Score", instructions, StringComparison.Ordinal);
        Assert.DoesNotContain(":null", instructions, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Structured_chat_uses_a_strict_schema_separate_user_content_and_one_validated_answer_per_question() {
        await using var test = new Fixture(DecisionProtocol.StructuredChat);
        test.Reply = _ => Chat("""{"color":"green","green":1,"level":0.8}""");
        var result = await test.InvokeAsync(test.Request with { Questions = Questions });
        var call = Assert.Single(test.Calls);
        Assert.Equal("/api/chat", call.Path);
        using var document = JsonDocument.Parse(call.Body);
        var root = document.RootElement;
        Assert.False(root.GetProperty("format").GetProperty("additionalProperties").GetBoolean());
        Assert.Equal(3, root.GetProperty("format").GetProperty("required").GetArrayLength());
        Assert.DoesNotContain("notebook", root.GetProperty("messages")[0].GetProperty("content").GetString()!, StringComparison.Ordinal);
        Assert.Equal(test.Request.Input, root.GetProperty("messages")[1].GetProperty("content").GetString());
        Assert.Equal(1d, result.Answers[0].Probability);
        Assert.Equal("green", result.Answers[1].Choice);
        Assert.Equal(0.8, result.Answers[2].Score);
    }

    [Theory]
    [InlineData("""{"green":0,"green":1}""", "stop")]
    [InlineData("""{"green":0,"extra":1}""", "stop")]
    [InlineData("""{"green":0}""", "length")]
    [InlineData("""{"green":true}""", "stop")]
    [InlineData("", "stop")]
    public async Task Structured_chat_rejects_partial_ambiguous_and_empty_responses_without_retry(string value, string reason) {
        await using var test = new Fixture(DecisionProtocol.StructuredChat);
        test.Reply = _ => Chat(value, reason);
        var failure = await Assert.ThrowsAsync<DecisionInvocationException>(() => test.InvokeAsync());
        Assert.Equal(DecisionFailureKind.InvalidResponse, failure.Kind);
        Assert.Single(test.Calls);
    }

    [Fact]
    public async Task Queue_is_bounded_cancellation_releases_capacity_and_revocation_is_checked_before_dispatch() {
        await using var test = new Fixture(DecisionProtocol.Ollama);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = test.InvokeAsync(test.Request with {
            RevalidateAsync = async token => {
                entered.SetResult();
                await release.Task.WaitAsync(token);
            }
        });
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        using var cancel = new CancellationTokenSource();
        var queued = Enumerable.Range(1, 15).Select(_ => test.InvokeAsync(test.Request with {
            OperationId = Guid.NewGuid(), Workload = HistoryWorkload.Batch
        }, cancel.Token)).ToArray();
        var busy = await Assert.ThrowsAsync<DecisionInvocationException>(() =>
            test.InvokeAsync(test.Request with { OperationId = Guid.NewGuid() }));
        Assert.Equal(DecisionFailureKind.Busy, busy.Kind);
        Assert.Equal(DecisionDelivery.NotSent, busy.Delivery);
        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Task.WhenAll(queued));
        test.Profile = test.Profile with { IsEnabled = false };
        release.SetResult();
        var revoked = await Assert.ThrowsAsync<DecisionInvocationException>(() => first);
        Assert.Equal(DecisionFailureKind.Unsupported, revoked.Kind);
        Assert.Equal(DecisionDelivery.NotSent, revoked.Delivery);
        Assert.Empty(test.Calls);
        test.Profile = test.Profile with { IsEnabled = true };
        await test.InvokeAsync();
        Assert.Single(test.Calls);
    }

    [Fact]
    public async Task Discovered_decision_capabilities_are_suggestions_and_do_not_probe_chat_or_enable_inference() {
        await using var test = new Fixture(DecisionProtocol.Ollama);
        test.Profile = test.Profile with { ConfigurationJson = "{}" };
        test.Reply = path => path == "/api/tags" ? """{"models":[{"name":"catalog-model"}]}""" : LocalCapability;
        var health = await new OllamaProviderDriver(test.Client).TestHealthAsync(test.Profile);
        Assert.True(health.Success);
        Assert.Equal(Model, Assert.Single(health.DecisionModels));
        Assert.Empty(DecisionModelPolicy.Targets(test.Profile));
        Assert.Equal(["/api/tags", "/api/show"], test.Calls.Select(call => call.Path));
    }

    [Fact]
    public void Bindings_preserve_other_settings_and_are_scoped_to_the_approved_endpoint_and_exact_model() {
        var binding = new DecisionModelBinding(Model, DecisionProtocol.Ollama, Endpoint, LocalOnly: true);
        var json = DecisionModelPolicy.Write("""{"other":{"revision":9}}""", [binding]);
        var provider = ProfileFor(ProviderKind.Ollama, json);
        Assert.True(DecisionModelPolicy.IsLocal(provider, Assert.Single(DecisionModelPolicy.Targets(provider))));
        Assert.Empty(DecisionModelPolicy.Targets(provider with { DefaultModel = Model.ToUpperInvariant(), SuggestedModels = [] }));
        Assert.Empty(DecisionModelPolicy.Targets(provider with { BaseUrl = "https://remote.invalid" }));
        Assert.Empty(DecisionModelPolicy.Targets(provider with { NetworkAccessPolicy = ProviderNetworkAccessPolicy.PublicOnly }));
        Assert.Throws<JsonException>(() => DecisionModelPolicy.Write(json, [binding, binding]));
        Assert.Throws<JsonException>(() => DecisionModelPolicy.Write(json, [binding with { Model = "m:cloud" }]));
        Assert.Equal("""{"other":{"revision":9}}""", DecisionModelPolicy.Write(json, []));
    }

    [Fact]
    public async Task LocalDecisionsAccountForEachTransferSeparatelyFromTheCapabilityProbe() {
        await using var test = new Fixture(DecisionProtocol.Ollama, local: true);
        test.Reply = path => path == "/api/show" ? LocalCapability : NativeAnswer;
        var inputs = new[] { "A", "C", "B" };
        var requests = inputs.Select(input => test.Request with {
            OperationId = Guid.NewGuid(), Input = input, RequireLocal = true
        }).ToArray();

        var results = await Task.WhenAll(requests.Select(request => test.InvokeAsync(request)));
        Assert.Equal(requests.Select(item => item.OperationId), results.Select(item => item.OperationId));
        Assert.Equal(3 * 0.000372m, results.Sum(item => item.Cost));
        Assert.Equal(3, test.Calls.Count(call => call.Path == "/api/show"));
        var observed = test.Calls.Where(call => call.Path == "/v1/systemone").Select(call => {
            using var json = JsonDocument.Parse(call.Body);
            return json.RootElement.GetProperty("state").GetString();
        });
        Assert.Equal(inputs.Order(), observed.Order());
        Assert.Equal(6, test.Calls.Count);
    }

    private static string Chat(string content, string doneReason = "stop") => JsonSerializer.Serialize(new {
        done = true, done_reason = doneReason, message = new { role = "assistant", content },
        prompt_eval_count = 12, eval_count = 4
    });

    private static ProviderProfile ProfileFor(ProviderKind kind, string json) => new(Guid.NewGuid(), "Test", kind, Endpoint,
        "credential", Model, ProviderTransportKind.ChatCompletions, true, false, false, false, false, json, "", "", null, [Model]) {
            ModelPrices = [new(Model, 1m, 0.25m, 3m)]
        };

    private sealed class Fixture : HttpMessageHandler, IProviderRuntimeProfileSource, IProviderDriverCredentialResolver,
        ILogger<ProviderBackedDecisionInvocationAdapter>, IAsyncDisposable {
        private readonly ProviderRuntimePool pool;
        private readonly ProviderBackedDecisionInvocationAdapter adapter;

        public Fixture(DecisionProtocol protocol, bool local = false) {
            Client = new HttpClient(this, disposeHandler: false);
            Profile = ProfileFor(protocol == DecisionProtocol.OpenAI ? ProviderKind.OpenAi : ProviderKind.Ollama,
                DecisionModelPolicy.Write("{}", [new(Model, protocol, Endpoint, LocalOnly: local)]));
            Request = new(Guid.NewGuid(), new(Profile.Id, Model, protocol), "A green notebook.", [Questions[0]]);
            var registry = new AgentProviderDriverRegistryBuilder().AddOllamaProviderDriver(Client, localDecisionClient: Client)
                .AddOpenAiProviderDriver(Client, this).Build();
            var store = new ProviderProfileRuntimeDescriptorStore();
            pool = new(store, new ProviderRuntimeHandleFactory(registry));
            adapter = new(this, store, pool, new ProviderBackedLlmInvocationAdapter(store, pool), this);
        }

        public HttpClient Client { get; }
        public ProviderProfile Profile { get; set; }
        public DecisionRequest Request { get; }
        public Func<string, string> Reply { get; set; } = _ => NativeAnswer;
        public HttpStatusCode Status { get; init; } = HttpStatusCode.OK;
        public List<Dictionary<string, object?>> Warnings { get; } = [];
        public List<(string Path, string Body)> Calls { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => logLevel == LogLevel.Warning;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) {
            Assert.Null(exception);
            var fields = Assert.IsAssignableFrom<IEnumerable<KeyValuePair<string, object?>>>(state);
            Warnings.Add(fields.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal));
        }

        public Task<DecisionResult> InvokeAsync(DecisionRequest? request = null, CancellationToken token = default) =>
            adapter.InvokeAsync(request ?? Request, token);

        public ProviderDriverCredential Resolve(ProviderProfile provider) => ProviderDriverCredential.Resolved("test-only");
        public Task<ProviderProfile?> GetProviderAsync(Guid providerId, CancellationToken cancellationToken = default) =>
            Task.FromResult<ProviderProfile?>(providerId == Profile.Id ? Profile : null);
        public Task<IReadOnlyList<ProviderProfile>> ListProvidersAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ProviderProfile>>([Profile]);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) {
            var path = request.RequestUri!.AbsolutePath;
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            Calls.Add((path, body));
            return new(Status) { Content = new StringContent(Reply(path), Encoding.UTF8, "application/json") };
        }

        public async ValueTask DisposeAsync() {
            await pool.DisposeAsync();
            Client.Dispose();
            Dispose();
        }
    }
}
