using System.Net;
using System.Text;
using System.Text.Json;
using CanDoItAll.AgentFramework.Llm.Abstractions;
using CanDoItAll.AgentFramework.Llm.ProviderRuntime;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Providers;

namespace CanDoItAll.Tests.Unit.AgentFramework.Providers;

public sealed class RemoteChatBatchTests {
    private const string Model = OpenAiModelIds.Gpt54Mini;
    private const string Endpoint = "https://api.openai.com/v1";
    private const string Confidential = "private input 🔏\nsecond line";
    private static readonly Guid First = Guid.NewGuid();
    private static readonly Guid Second = Guid.NewGuid();
    private static readonly Guid Third = Guid.NewGuid();
    private static readonly RemoteBatchInput[] Inputs = [new(First, Confidential, "Classify"), new(Second, "example"), new(Third, "example 2")];

    [Theory]
    [InlineData(ProviderTransportKind.ChatCompletions)]
    [InlineData(ProviderTransportKind.Responses)]
    public async Task Upload_and_submit_are_separate_and_results_match_custom_ids_including_partial_expiry(ProviderTransportKind transport) {
        await using var test = new Fixture(transport);
        var ctx = test.Context;
        var upload = await test.Port.UploadAsync(ctx, Inputs, default);
        Assert.Equal("file-input", upload.InputFileId);
        Assert.Equal(64, upload.Binding.Length);
        Assert.Single(test.Calls);
        Assert.Equal(3, test.Rows.Count);
        var first = test.Rows[0];
        Assert.Equal(First.ToString("N"), first.GetProperty("custom_id").GetString());
        Assert.Equal(test.Route, first.GetProperty("url").GetString());
        var payload = first.GetProperty("body");
        Assert.False(payload.GetProperty("store").GetBoolean());
        Assert.Equal(Model, payload.GetProperty("model").GetString());
        Assert.Equal(ctx.MaxOutputTokens, payload.GetProperty(test.LimitKey).GetInt32());
        if (transport == ProviderTransportKind.Responses) {
            Assert.Equal(Confidential, payload.GetProperty("input").GetString());
            Assert.Equal("Classify", payload.GetProperty("instructions").GetString());
        } else {
            Assert.Equal("system", payload.GetProperty("messages")[0].GetProperty("role").GetString());
            Assert.Equal(Confidential, payload.GetProperty("messages")[1].GetProperty("content").GetString());
        }
        var submitted = await test.Port.SubmitAsync(ctx, upload, default);
        Assert.Equal(RemoteBatchState.Validating, submitted.State);
        Assert.Equal(test.Route, test.Submission.GetProperty("endpoint").GetString());
        Assert.Equal("24h", test.Submission.GetProperty("completion_window").GetString());
        Assert.Equal("file-input", test.Submission.GetProperty("input_file_id").GetString());
        Assert.DoesNotContain("private", test.Submission.GetRawText(), StringComparison.Ordinal);
        Assert.DoesNotContain(upload.Binding, test.Submission.GetRawText(), StringComparison.Ordinal);
        test.State = "expired";
        test.Output = test.Row(Second, "second") + "\n" + test.Row(First, "first") + "\n";
        test.Error = JsonSerializer.Serialize(new { custom_id = Third.ToString("N"), response = (object?)null, error = new { code = "batch_expired" } });
        var terminal = await test.Port.PollAsync(ctx, submitted.Job, default);
        Assert.True(terminal.IsTerminal);
        Assert.Equal(2, terminal.Completed);
        var items = await test.Port.ResultsAsync(ctx, terminal, [First, Second, Third], default);
        Assert.Equal([First, Second, Third], items.Select(item => item.Id));
        Assert.Equal("first", items[0].Text);
        Assert.Equal("second", items[1].Text);
        Assert.Equal("req_" + First.ToString("N"), items[0].RequestId);
        Assert.Equal(new LlmUsage(100, 10, 40), items[0].Usage);
        Assert.Equal(0.0000465m, items[0].CostUsd);
        Assert.Equal(RemoteBatchError.Expired, items[2].Error);
        Assert.Null(items[2].Text);
        Assert.DoesNotContain(test.Calls, call => call.StartsWith("DELETE", StringComparison.Ordinal));
        await test.Port.CleanupAsync(ctx, terminal, default);
        Assert.Equal(["DELETE /v1/files/file-output", "DELETE /v1/files/file-errors", "DELETE /v1/files/file-input"],
            test.Calls.Where(call => call.StartsWith("DELETE", StringComparison.Ordinal)));
        Assert.Equal(test.Calls.Count, test.Checks);
        Assert.Equal(test.Calls.Count, test.Correlations.Distinct().Count());
    }

    [Theory]
    [InlineData(ProviderTransportKind.ChatCompletions)]
    [InlineData(ProviderTransportKind.Responses)]
    public async Task Synchronous_limit_is_sent_once_and_the_cap_is_not_serializable(ProviderTransportKind transport) {
        await using var test = new Fixture(transport);
        var request = new LlmInvocationRequest(test.Profile, Model, [new(LlmMessageRole.User, "test")],
            settings: new LlmModelSettings { MaxOutputTokens = 128 });
        var result = await test.Chat.InvokeAsync(request);
        Assert.Equal("sync", result.ResponseText);
        Assert.Equal(128, test.Submission.GetProperty(test.LimitKey).GetInt32());
        Assert.DoesNotContain("maxOutputTokens", JsonSerializer.Serialize(request.Settings), StringComparison.OrdinalIgnoreCase);
        Assert.Single(test.Calls);
        test.SyncText = "";
        await Assert.ThrowsAsync<LlmInvocationException>(() => test.Chat.InvokeAsync(request));
        Assert.Equal(2, test.Calls.Count);
        var invalid = new LlmInvocationRequest(test.Profile, Model, [new(LlmMessageRole.User, "test")],
            settings: new LlmModelSettings { MaxOutputTokens = 0 });
        await Assert.ThrowsAsync<ArgumentException>(() => test.Chat.InvokeAsync(invalid));
        Assert.Equal(2, test.Calls.Count);
    }

    [Fact]
    public async Task Validation_and_fresh_authority_precede_the_first_remote_byte() {
        await using var test = new Fixture();
        var ctx = test.Context;
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => test.Port.UploadAsync(ctx with { AllowExternal = false }, Inputs, default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => test.Port.UploadAsync(ctx with {
            RevalidateAsync = _ => throw new UnauthorizedAccessException()
        }, Inputs, default));
        await Assert.ThrowsAsync<RemoteBatchException>(() => test.Port.UploadAsync(ctx with { MaxOutputTokens = 4097 }, Inputs, default));
        await Assert.ThrowsAsync<RemoteBatchException>(() => test.Port.UploadAsync(ctx, [Inputs[0], Inputs[0]], default));
        await Assert.ThrowsAsync<RemoteBatchException>(() => test.Port.UploadAsync(ctx, [new(First, " ")], default));
        test.Key = "";
        await Assert.ThrowsAsync<RemoteBatchException>(() => test.Port.UploadAsync(ctx, Inputs, default));
        test.Key = "replacement";
        await Assert.ThrowsAsync<RemoteBatchException>(() => test.Port.UploadAsync(ctx with {
            RevalidateAsync = _ => {
                test.Profile = test.Profile with { IsEnabled = false };
                return ValueTask.CompletedTask;
            }
        }, Inputs, default));
        Assert.Empty(test.Calls);
    }

    [Fact]
    public async Task A_receipt_cannot_cross_operation_credential_or_file_and_unsubmitted_input_can_be_discarded() {
        await using var test = new Fixture();
        var ctx = test.Context;
        var upload = await test.Port.UploadAsync(ctx, Inputs, default);
        await Assert.ThrowsAsync<RemoteBatchException>(() => test.Port.SubmitAsync(ctx with { OperationId = Guid.NewGuid() }, upload, default));
        await Assert.ThrowsAsync<RemoteBatchException>(() => test.Port.SubmitAsync(ctx with { MaxOutputTokens = 2000 }, upload, default));
        await Assert.ThrowsAsync<RemoteBatchException>(() => test.Port.DiscardAsync(ctx, upload with { InputFileId = "file-other" }, default));
        await Assert.ThrowsAsync<RemoteBatchException>(() => test.Port.DiscardAsync(ctx, upload with { InputFileId = "file-../files/path" }, default));
        var original = test.Key;
        test.Key = "rotated";
        await Assert.ThrowsAsync<RemoteBatchException>(() => test.Port.SubmitAsync(ctx, upload, default));
        Assert.Single(test.Calls);
        test.Key = original;
        await test.Port.DiscardAsync(ctx, upload, default);
        Assert.Equal("DELETE /v1/files/file-input", test.Calls.Last());
    }

    [Theory]
    [InlineData("unavailable")]
    [InlineData("disconnected")]
    [InlineData("invalid")]
    public async Task Submission_loss_is_uncertain_no_retry_no_raw_diagnostics(string mode) {
        await using var test = new Fixture { SubmissionFailure = mode };
        var upload = await test.Port.UploadAsync(test.Context, Inputs, default);
        var error = await Assert.ThrowsAsync<RemoteBatchException>(() => test.Port.SubmitAsync(test.Context, upload, default));
        Assert.Equal(RemoteBatchFailure.Uncertain, error.Kind);
        Assert.DoesNotContain("private", error.ToString(), StringComparison.Ordinal);
        Assert.Null(error.InnerException);
        Assert.Equal(["POST /v1/files", "POST /v1/batches"], test.Calls);
    }

    [Fact]
    public async Task Cancellation_does_not_delete_partial_results_or_repeat_the_cancel_when_pending() {
        await using var test = new Fixture();
        var status = await test.StartAsync();
        test.State = "in_progress";
        var pending = await test.Port.CancelAsync(test.Context, status.Job, default);
        Assert.Equal(RemoteBatchState.Cancelling, pending.State);
        await test.Port.CancelAsync(test.Context, status.Job, default);
        await Assert.ThrowsAsync<RemoteBatchException>(() => test.Port.CleanupAsync(test.Context, pending, default));
        test.State = "cancelled";
        test.Output = test.Row(First, "already complete");
        var terminal = await test.Port.PollAsync(test.Context, status.Job, default);
        var results = await test.Port.ResultsAsync(test.Context, terminal, [First, Second, Third], default);
        Assert.Equal("already complete", results[0].Text);
        Assert.Equal(RemoteBatchError.Cancelled, results[1].Error);
        Assert.Single(test.Calls, value => value.EndsWith("/cancel", StringComparison.Ordinal));
        Assert.DoesNotContain(test.Calls, value => value.StartsWith("DELETE", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Stored_file_handles_cannot_redirect_cleanup_or_retrieval_to_another_job() {
        await using var test = new Fixture();
        var job = await test.StartAsync();
        test.State = "completed";
        test.Output = test.Row(First, "answer");
        var status = await test.Port.PollAsync(test.Context, job.Job, default);
        var forged = status with { OutputFileId = "file-another" };
        await Assert.ThrowsAsync<RemoteBatchException>(() => test.Port.ResultsAsync(test.Context, forged, [First], default));
        await Assert.ThrowsAsync<RemoteBatchException>(() => test.Port.CleanupAsync(test.Context, forged, default));
        test.Metadata = Guid.NewGuid();
        await Assert.ThrowsAsync<RemoteBatchException>(() => test.Port.CancelAsync(test.Context, job.Job, default));
        Assert.DoesNotContain(test.Calls, path => path.Contains("another", StringComparison.Ordinal) ||
            path.Contains("/content", StringComparison.Ordinal) || path.StartsWith("DELETE", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("duplicate")]
    [InlineData("foreign")]
    [InlineData("invalid")]
    public async Task Corrupt_or_unmatched_result_files_are_not_silently_merged(string mode) {
        await using var test = new Fixture();
        var job = await test.StartAsync();
        test.State = "completed";
        test.Output = mode switch {
            "duplicate" => test.Row(First, "a") + "\n" + test.Row(First, "b"),
            "foreign" => test.Row(Guid.NewGuid(), "c"),
            _ => "{invalid"
        };
        var status = await test.Port.PollAsync(test.Context, job.Job, default);
        var error = await Assert.ThrowsAsync<RemoteBatchException>(() => test.Port.ResultsAsync(test.Context, status, [First], default));
        Assert.Equal(RemoteBatchFailure.InvalidResponse, error.Kind);
    }

    [Fact]
    public async Task Truncated_or_failed_outputs_keep_billable_usage_while_absent_rows_remain_unknown() {
        await using var test = new Fixture();
        var job = await test.StartAsync();
        test.State = "completed";
        test.Output = test.Row(First, "partial", "length") + "\n" + test.Row(Second, "bad", "content_filter");
        var status = await test.Port.PollAsync(test.Context, job.Job, default);
        var results = await test.Port.ResultsAsync(test.Context, status, [First, Second, Third], default);
        Assert.All(results, item => Assert.Null(item.Text));
        Assert.Equal(RemoteBatchError.Truncated, results[0].Error);
        Assert.Equal(0.0000465m, results[0].CostUsd);
        Assert.Equal(RemoteBatchError.Refused, results[1].Error);
        Assert.Equal(RemoteBatchError.Missing, results[2].Error);
        Assert.Null(results[2].CostUsd);
    }

    [Fact]
    public async Task Published_text_rates_and_direct_endpoint_are_required_for_billing() {
        await using var test = new Fixture();
        var profile = test.Profile;
        Assert.True(RemoteBatchPolicy.Supports(profile, Model));
        Assert.False(RemoteBatchPolicy.Supports(profile with { BaseUrl = "https://api.openai.com.example.invalid/v1" }, Model));
        Assert.False(RemoteBatchPolicy.Supports(profile with { BaseUrl = "http://api.openai.com/v1" }, Model));
        Assert.False(RemoteBatchPolicy.Supports(profile with { NetworkAccessPolicy = ProviderNetworkAccessPolicy.PublicOnly }, Model));
        Assert.False(RemoteBatchPolicy.Supports(profile with { Kind = ProviderKind.Ollama }, Model));
        Assert.False(RemoteBatchPolicy.Supports(profile with { ConnectorPluginKey = "unverified" }, Model));
        Assert.Null(RemoteBatchPolicy.MaximumCostUsd(profile, "custom", 100, 128));
        Assert.Equal(400000, RemoteBatchPolicy.MaximumInputTokens(Model, "small", null));
        Assert.Equal(0.150288m, RemoteBatchPolicy.MaximumCostUsd(profile, Model, 400000, 128));
        Assert.Equal(0.300576m, RemoteBatchPolicy.MaximumSynchronousCostUsd(profile, Model, 400000, 128));
        Assert.Equal(0.000093m, RemoteBatchPolicy.ActualSynchronousCostUsd(profile, Model, 100, 40, 10));
        Assert.Null(RemoteBatchPolicy.ActualCostUsd(profile, Model, 2, 3, 0));
    }

    private sealed class Fixture : HttpMessageHandler, IProviderRuntimeProfileSource, IProviderDriverCredentialResolver, IAsyncDisposable {
        private readonly HttpClient client;
        private readonly ProviderRuntimePool pool;

        public Fixture(ProviderTransportKind transport = ProviderTransportKind.ChatCompletions) {
            client = new HttpClient(this, disposeHandler: false);
            Profile = new(Guid.NewGuid(), "test", ProviderKind.OpenAi, Endpoint, "TEST_CREDENTIAL", Model,
                transport, true, false, false, false, false, "{}", "", "", null, [Model]);
            var factory = new AgentProviderDriverRegistryBuilder().AddOpenAiProviderDriver(client, this, decisionClient: client).Build();
            var store = new ProviderProfileRuntimeDescriptorStore();
            pool = new(store, new ProviderRuntimeHandleFactory(factory));
            Port = new ProviderBackedRemoteChatBatchAdapter(this, store, pool);
            Chat = new ProviderBackedLlmInvocationAdapter(store, pool);
            Context = new(Metadata, Profile.Id, Model, true, _ => {
                Checks++;
                return ValueTask.CompletedTask;
            });
        }

        public string Key { get; set; } = "not-a-real-credential";
        public ProviderProfile Profile { get; set; }
        public IRemoteChatBatchPort Port { get; }
        public ILlmInvocationPort Chat { get; }
        public RemoteBatchContext Context { get; }
        public string State { get; set; } = "validating";
        public string? Output { get; set; }
        public string? Error { get; set; }
        public string? SubmissionFailure { get; init; }
        public string SyncText { get; set; } = "sync";
        public Guid Metadata { get; set; } = Guid.NewGuid();
        public int Checks { get; private set; }
        public string Route => Profile.Transport == ProviderTransportKind.Responses ? "/v1/responses" : "/v1/chat/completions";
        public string LimitKey => Profile.Transport == ProviderTransportKind.Responses ? "max_output_tokens" : "max_completion_tokens";
        public List<string> Calls { get; } = [];
        public List<string> Correlations { get; } = [];
        public List<JsonElement> Rows { get; } = [];
        public JsonElement Submission { get; private set; }

        public async Task<RemoteBatchStatus> StartAsync() {
            var upload = await Port.UploadAsync(Context, Inputs, default);
            return await Port.SubmitAsync(Context, upload, default);
        }

        public ProviderDriverCredential Resolve(ProviderProfile provider) =>
            Key.Length == 0 ? ProviderDriverCredential.Missing(Confidential) : ProviderDriverCredential.Resolved(Key);
        public Task<ProviderProfile?> GetProviderAsync(Guid providerId, CancellationToken cancellationToken = default) =>
            Task.FromResult<ProviderProfile?>(providerId == Profile.Id ? Profile : null);
        public Task<IReadOnlyList<ProviderProfile>> ListProvidersAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ProviderProfile>>([Profile]);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) {
            Assert.Equal("api.openai.com", request.RequestUri!.Host);
            Assert.Equal("Bearer " + Key, request.Headers.Authorization!.ToString());
            var path = request.RequestUri.AbsolutePath;
            Calls.Add(request.Method + " " + path);
            if (path == Route) {
                Submission = JsonSerializer.Deserialize<JsonElement>(await request.Content!.ReadAsStringAsync(cancellationToken));
                return Reply(JsonSerializer.Serialize(Body(SyncText, "stop")));
            }
            Correlations.Add(Assert.Single(request.Headers.GetValues("X-Client-Request-Id")));
            if (request.Method == HttpMethod.Delete) {
                return Reply(JsonSerializer.Serialize(new { id = path.Split('/').Last(), deleted = true }));
            }
            if (path == "/v1/files") {
                var form = Assert.IsType<MultipartFormDataContent>(request.Content);
                var file = Assert.Single(form, part => part.Headers.ContentDisposition?.FileName is not null);
                var json = await file.ReadAsStringAsync(cancellationToken);
                Rows.AddRange(json.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => JsonSerializer.Deserialize<JsonElement>(line)));
                return Reply(JsonSerializer.Serialize(new {
                    id = "file-input", purpose = "batch", filename = file.Headers.ContentDisposition!.FileName!.Trim('"')
                }));
            }
            if (path == "/v1/batches") {
                Submission = JsonSerializer.Deserialize<JsonElement>(await request.Content!.ReadAsStringAsync(cancellationToken));
                if (SubmissionFailure == "unavailable") {
                    return Reply(Confidential, HttpStatusCode.ServiceUnavailable);
                }
                if (SubmissionFailure == "disconnected") {
                    throw new HttpRequestException(Confidential);
                }
                if (SubmissionFailure == "invalid") {
                    return Reply("invalid");
                }
            }
            if (path.EndsWith("/cancel", StringComparison.Ordinal)) {
                State = "cancelling";
            }
            return path switch {
                "/v1/files/file-output/content" => Reply(Output!),
                "/v1/files/file-errors/content" => Reply(Error!),
                _ => Reply(JsonSerializer.Serialize(new {
                    id = "batch_one", input_file_id = "file-input", endpoint = Route, status = State,
                    metadata = new { operation_id = Metadata.ToString("N") },
                    output_file_id = Output is null ? null : "file-output", error_file_id = Error is null ? null : "file-errors",
                    request_counts = new { total = 3, completed = Output is null ? 0 : 2, failed = Error is null ? 0 : 1 }
                }))
            };
        }

        public string Row(Guid id, string text, string reason = "stop") => JsonSerializer.Serialize(new {
            custom_id = id.ToString("N"), response = new { status_code = 200, request_id = $"req_{id:N}", body = Body(text, reason) }
        });

        private object Body(string text, string reason) {
            if (Profile.Transport == ProviderTransportKind.Responses) {
                return new {
                    model = Model, status = "completed",
                    output = new[] { new { type = "message", status = "completed", role = "assistant", content = new[] { new { type = "output_text", text } } } },
                    usage = new { input_tokens = 100, output_tokens = 10, input_tokens_details = new { cached_tokens = 40 } }
                };
            }
            return new {
                model = Model, choices = new[] { new { finish_reason = reason, message = new { role = "assistant", content = text } } },
                usage = new { prompt_tokens = 100, completion_tokens = 10, prompt_tokens_details = new { cached_tokens = 40 } }
            };
        }

        private static HttpResponseMessage Reply(string value, HttpStatusCode code = HttpStatusCode.OK) =>
            new(code) { Content = new StringContent(value, Encoding.UTF8, "application/json") };

        public async ValueTask DisposeAsync() {
            await pool.DisposeAsync();
            client.Dispose();
            Dispose();
        }
    }
}
