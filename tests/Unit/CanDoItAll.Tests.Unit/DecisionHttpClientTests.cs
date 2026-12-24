using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using CanDoItAll.AgentFramework.Llm.Abstractions;
using CanDoItAll.AgentFramework.Llm.Client;
using CanDoItAll.AgentFramework.Models;

namespace CanDoItAll.Tests.Unit;

public sealed class DecisionHttpClientTests {
    private static readonly DecisionClientAuthority Authority = new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
        Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 1, 2);
    private static readonly DecisionClientRequest Request = new(new(Guid.NewGuid(), "model", DecisionProtocol.Ollama),
        "input", [new("q", "question", TrueCriteria: "yes", FalseCriteria: "no")], "instruction");

    [Fact]
    public async Task Overlapping_requests_join_immediately_and_release_independent_responses_without_caching() {
        var clock = new TestClock();
        var transport = new Transport();
        using var http = transport.Connect();
        var client = new DecisionHttpClient(http, Current, clock: clock);
        var key = Guid.NewGuid();
        var calls = new List<Task<DecisionResult>>();
        foreach (var time in new[] { 0, 8, 95 }) {
            clock.Milliseconds = time;
            calls.Add(client.InvokeAsync(Request with { Questions = [.. Request.Questions] }, true, key));
            Assert.Single(transport.Calls);
        }
        Assert.Equal(key.ToString("D"), Assert.Single(transport.Calls).Key);
        clock.Milliseconds = 500;
        transport.Release.TrySetResult();
        var answers = await Task.WhenAll(calls);
        var id = Assert.Single(answers.Select(answer => answer.OperationId).Distinct());
        Assert.NotSame(answers[0].Answers, answers[1].Answers);
        Assert.Equal(answers[0].Answers.ToArray(), answers[2].Answers.ToArray());
        Assert.NotEqual(id, (await client.InvokeAsync(Request, true)).OperationId);
        Assert.Equal(2, transport.Calls.Count);
        Assert.Null(transport.Calls.Last().Key);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Cancellation_detaches_one_or_all_waiters_without_restarting_a_sent_transfer(bool all) {
        var transport = new Transport();
        using var http = transport.Connect();
        var client = new DecisionHttpClient(http, Current);
        using var first = new CancellationTokenSource();
        using var second = new CancellationTokenSource();
        var left = client.InvokeAsync(Request, true, cancellationToken: first.Token);
        var right = client.InvokeAsync(Request, true, cancellationToken: second.Token);
        await first.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => left);
        if (all) {
            await second.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => right);
        }
        var joined = client.InvokeAsync(Request, true);
        var transfer = Assert.Single(transport.Calls);
        Assert.False(transfer.Token.IsCancellationRequested);
        transport.Release.TrySetResult();
        var result = await joined;
        if (!all) {
            Assert.Equal(result.OperationId, (await right).OperationId);
        }
        Assert.Single(transport.Calls);
    }

    [Fact]
    public async Task Every_semantic_difference_and_explicit_intent_stays_separate() {
        var transport = new Transport();
        using var http = transport.Connect();
        var client = new DecisionHttpClient(http, Current);
        var question = Request.Questions[0];
        DecisionQuestion choice = new("c", "choose", DecisionQuestionKind.Choice,
            [new("a", "first"), new("b", "second")]);
        DecisionClientRequest[] variants = [
            Request, Request with { Input = Request.Input + " " }, Request with { AllowExternal = true },
            Request with { Instructions = null }, Request with { Instructions = "" },
            Request with { Input = Request.Input + "\n" + Request.Instructions, Instructions = null },
            Request with { Target = Request.Target with { Model = "other" } },
            Request with { Target = Request.Target with { ProviderProfileId = Guid.NewGuid() } },
            Request with { Target = Request.Target with { Protocol = DecisionProtocol.OpenAI } },
            Request with { Questions = [question with { Id = "other" }] },
            Request with { Questions = [question with { Text = "other" }] },
            Request with { Questions = [question with { TrueCriteria = "different" }] },
            Request with { Questions = [question with { FalseCriteria = "different" }] },
            Request with { Questions = [choice, question] }, Request with { Questions = [question, choice] },
            Request with { Questions = [choice] },
            Request with { Questions = [choice with { Kind = DecisionQuestionKind.Score }] },
            Request with { Questions = [choice with { Options = [.. choice.Options!.Reverse()] }] },
            Request with { Questions = [choice with { Options = [new("a", "changed"), new("b", "second")] }] }
        ];
        var calls = variants.Select(request => client.InvokeAsync(request, true)).ToList();
        calls.Add(client.InvokeAsync(Request));
        calls.Add(client.InvokeAsync(Request));
        calls.Add(client.InvokeAsync(Request, true, Guid.NewGuid()));
        calls.Add(client.InvokeAsync(Request, true, Guid.NewGuid()));
        Assert.Equal(calls.Count, transport.Calls.Count);
        transport.Release.TrySetResult();
        Assert.Equal(calls.Count, (await Task.WhenAll(calls)).Select(result => result.OperationId).Distinct().Count());
    }

    [Fact]
    public async Task A_mutable_body_is_frozen_before_authority_resolution_and_invalid_calls_never_enter_a_flight() {
        var allow = new TaskCompletionSource<DecisionClientAuthority>(TaskCreationOptions.RunContinuationsAsynchronously);
        var transport = new Transport();
        using var http = transport.Connect();
        var client = new DecisionHttpClient(http, (_, _) => new(allow.Task));
        var questions = Request.Questions.ToList();
        var call = client.InvokeAsync(Request with { Questions = questions }, true);
        questions.Clear();
        await Assert.ThrowsAsync<ArgumentException>(() => client.InvokeAsync(Request with { Questions = [] }, true));
        await Assert.ThrowsAsync<ArgumentException>(() => client.InvokeAsync(Request, true, Guid.Empty));
        Assert.Empty(transport.Calls);
        allow.SetResult(Authority);
        transport.Release.TrySetResult();
        Assert.Equal("q", Assert.Single((await call).Answers).Id);
        Assert.Single(transport.Calls);
    }

    [Theory]
    [InlineData(2, 0)]
    [InlineData(3, 1)]
    public async Task Changed_authority_before_dispatch_or_before_release_prevents_use(int changeAt, int sends) {
        var checks = 0;
        var transport = new Transport();
        using var http = transport.Connect();
        var client = new DecisionHttpClient(http, (_, _) =>
            ValueTask.FromResult(++checks == changeAt ? Authority with { PolicyRevision = 3 } : Authority));
        transport.Release.TrySetResult();
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => client.InvokeAsync(Request, true));
        Assert.Equal(sends, transport.Calls.Count);
    }

    [Fact]
    public async Task Authority_is_rechecked_for_each_waiter_and_isolates_payers() {
        var current = Authority;
        var transport = new Transport();
        using var http = transport.Connect();
        var client = new DecisionHttpClient(http, (_, _) => ValueTask.FromResult(current));
        var stale = client.InvokeAsync(Request, true);
        current = Authority with { PayerId = Guid.NewGuid() };
        var active = client.InvokeAsync(Request, true);
        Assert.Equal(2, transport.Calls.Count);
        transport.Release.TrySetResult();
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => stale);
        Assert.NotEqual(Guid.Empty, (await active).OperationId);
    }

    [Fact]
    public async Task Key_and_waiter_limits_never_evict_active_work() {
        var transport = new Transport();
        using var http = transport.Connect();
        var client = new DecisionHttpClient(http, Current, maximumFlights: 1, maximumWaiters: 1);
        var first = client.InvokeAsync(Request, true);
        foreach (var request in new[] { Request, Request with { Input = "different" } }) {
            var failure = await Assert.ThrowsAsync<DecisionClientException>(() => client.InvokeAsync(request, true));
            Assert.Equal(DecisionClientFailure.Capacity, failure.Failure);
        }
        Assert.Single(transport.Calls);
        transport.Release.TrySetResult();
        await first;
        await client.InvokeAsync(Request, true);
        Assert.Equal(2, transport.Calls.Count);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Lost_and_malformed_responses_are_never_retransmitted_or_disclosed(bool lost) {
        var transport = new Transport { FailAfterSend = lost };
        using var http = transport.Connect();
        var client = new DecisionHttpClient(http, Current);
        var key = Guid.NewGuid();
        var calls = new[] { client.InvokeAsync(Request, true, key), client.InvokeAsync(Request, true, key) };
        transport.Release.TrySetResult();
        foreach (var call in calls) {
            if (lost) {
                var failure = await Assert.ThrowsAsync<DecisionClientException>(() => call);
                Assert.Equal(DecisionClientFailure.ReconciliationRequired, failure.Failure);
                Assert.DoesNotContain("private", failure.Message, StringComparison.Ordinal);
            } else {
                var failure = await Assert.ThrowsAsync<DecisionInvocationException>(() => call);
                Assert.Equal(DecisionDelivery.ResponseReceived, failure.Delivery);
                Assert.Equal(DecisionFailureKind.InvalidResponse, failure.Kind);
                Assert.DoesNotContain("private", failure.Message, StringComparison.Ordinal);
            }
        }
        Assert.Equal(key.ToString("D"), Assert.Single(transport.Calls).Key);
    }

    [Theory]
    [InlineData("usage", false)]
    [InlineData("usage", true)]
    [InlineData("kind", false)]
    [InlineData("probability", true)]
    [InlineData("inputTokens", false)]
    [InlineData("duration", false)]
    public async Task Required_values_are_not_synthesized_from_null_or_missing_fields(string field, bool explicitNull) {
        var transport = new Transport {
            Change = body => {
                var parent = field switch {
                    "kind" or "probability" => body["answers"]![0]!.AsObject(),
                    "inputTokens" => body["usage"]!.AsObject(),
                    _ => body
                };
                if (explicitNull) {
                    parent[field] = null;
                } else {
                    Assert.True(parent.Remove(field));
                }
            }
        };
        using var http = transport.Connect();
        var client = new DecisionHttpClient(http, Current);
        transport.Release.TrySetResult();
        var failure = await Assert.ThrowsAsync<DecisionInvocationException>(() => client.InvokeAsync(Request, true));
        Assert.Equal(DecisionFailureKind.InvalidResponse, failure.Kind);
        Assert.Equal(DecisionDelivery.ResponseReceived, failure.Delivery);
        Assert.Single(transport.Calls);
    }

    [Fact]
    public void Structured_answers_allow_zero_scores_and_probabilities_without_a_native_distribution() {
        DecisionOption[] options = [new("a", "first"), new("b", "second")];
        DecisionQuestion[] questions = [
            new("predicate", "classify"),
            new("choice", "choose", DecisionQuestionKind.Choice, options),
            new("score", "rate", DecisionQuestionKind.Score, options)
        ];
        var result = new DecisionResult(Guid.NewGuid(), Request.Target with { Protocol = DecisionProtocol.StructuredChat },
            [new("predicate", DecisionQuestionKind.Predicate, 0), new("choice", DecisionQuestionKind.Choice, Choice: "a"),
             new("score", DecisionQuestionKind.Score, Score: 0)], LlmUsage.Zero, TimeSpan.Zero);
        Assert.True(result.HasValidUsage());
        Assert.True(result.HasValidAnswers(questions));
        Assert.False((result with { Answers = [result.Answers[0], result.Answers[1],
            result.Answers[2] with { Distribution = [1.5, -0.5] }] }).HasValidAnswers(questions));
    }

    [Theory]
    [InlineData("decisions.in-progress", DecisionClientFailure.InProgress)]
    [InlineData("decisions.idempotency-conflict", DecisionClientFailure.IdempotencyConflict)]
    [InlineData("decisions.result-withheld", DecisionClientFailure.Withheld)]
    [InlineData("decisions.already-completed", DecisionClientFailure.AlreadyCompleted)]
    [InlineData("decisions.reconciliation-required", DecisionClientFailure.ReconciliationRequired)]
    public async Task Errors_are_delivered_to_all_waiters_once_without_server_body_or_retry(string code, DecisionClientFailure expected) {
        var transport = new Transport { Error = code };
        using var http = transport.Connect();
        var client = new DecisionHttpClient(http, Current);
        var first = client.InvokeAsync(Request, true);
        var second = client.InvokeAsync(Request, true);
        transport.Release.TrySetResult();
        foreach (var call in new[] { first, second }) {
            var failure = await Assert.ThrowsAsync<DecisionClientException>(() => call);
            Assert.Equal(expected, failure.Failure);
            Assert.DoesNotContain("private", failure.Message, StringComparison.Ordinal);
        }
        Assert.Single(transport.Calls);
        transport.Error = null;
        await client.InvokeAsync(Request, true);
        Assert.Equal(2, transport.Calls.Count);
    }

    private static ValueTask<DecisionClientAuthority> Current(DecisionTarget _, CancellationToken token) {
        token.ThrowIfCancellationRequested();
        return ValueTask.FromResult(Authority);
    }

    private sealed class TestClock : TimeProvider {
        public int Milliseconds { get; set; }
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch.AddMilliseconds(Milliseconds);
        public override long TimestampFrequency => 1000;
        public override long GetTimestamp() => Milliseconds;
    }

    private sealed class Transport : HttpMessageHandler {
        public ConcurrentQueue<(string? Key, CancellationToken Token)> Calls { get; } = new();
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public string? Error { get; set; }
        public bool? FailAfterSend { get; init; }
        public Action<JsonObject>? Change { get; init; }

        public HttpClient Connect() => new(this) { BaseAddress = new Uri("https://local.invalid/") };

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("/api/decisions", request.RequestUri!.AbsolutePath);
            Calls.Enqueue((request.Headers.TryGetValues("Idempotency-Key", out var keys) ? Assert.Single(keys) : null, token));
            await Release.Task.WaitAsync(token);
            if (FailAfterSend is { } lost) {
                return lost ? throw new HttpRequestException("private transport failure") :
                    new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("private invalid body") };
            }
            if (Error is { } code) {
                return new(code == "decisions.reconciliation-required" ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.Conflict) {
                    Content = JsonContent.Create(new { errors = new[] { new { code, message = "private" } } })
                };
            }
            var body = (await request.Content!.ReadFromJsonAsync<DecisionClientRequest>(token))!;
            var answers = body.Questions.Select(question => question.Kind switch {
                DecisionQuestionKind.Predicate => new DecisionAnswer(question.Id, question.Kind, Probability: 0.75),
                DecisionQuestionKind.Choice => new DecisionAnswer(question.Id, question.Kind, Choice: question.Options![0].Id),
                _ => new DecisionAnswer(question.Id, question.Kind, Score: 0)
            }).ToArray();
            var result = new DecisionResult(Guid.NewGuid(), body.Target, answers, new(10, 1), TimeSpan.Zero);
            if (Change is null) {
                return new(HttpStatusCode.OK) { Content = JsonContent.Create(result) };
            }
            var json = JsonSerializer.SerializeToNode(result, JsonSerializerOptions.Web)!.AsObject();
            Change(json);
            return new(HttpStatusCode.OK) { Content = JsonContent.Create(json) };
        }
    }
}
