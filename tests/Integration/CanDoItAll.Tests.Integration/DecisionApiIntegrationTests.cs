using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using CanDoItAll.AgentFramework.Llm.Abstractions;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Modules.Workspace.ApiAccess;
using CanDoItAll.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CanDoItAll.Tests.Integration.Api;

public sealed class DecisionApiIntegrationTests {
    private const string Path = "/api/decisions";
    private const string Content = "Private meeting invitation";
    private const string Instruction = "Evaluate the request";
    private const string Question = "Is the event scheduled?";
    private static readonly DecisionTarget Target = new(Guid.NewGuid(), "decision-model", DecisionProtocol.Ollama);

    [Fact]
    public async Task Unauthenticated_host_hides_the_operation_and_authenticated_host_requires_execution_scope() {
        var probe = new Probe();
        await using (var open = await HostAsync(probe, enabled: false)) {
            using var hidden = await open.Client.PostAsJsonAsync(Path, Body());
            Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
        }
        await using var host = await HostAsync(probe);
        using var unauthenticated = await host.Client.PostAsJsonAsync(Path, Body());
        Assert.Equal(HttpStatusCode.Unauthorized, unauthenticated.StatusCode);
        Authorize(host, ApiAccessScopeNames.ReadLlmChats);
        using var forbidden = await host.Client.PostAsJsonAsync(Path, Body());
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Empty(probe.Inspections);
        Assert.Empty(probe.Requests);
    }

    [Fact]
    public async Task Successful_decision_preserves_question_ids_rechecks_caller_and_requires_explicit_external_consent() {
        var probe = new Probe();
        await using var host = await HostAsync(probe);
        Authorize(host);
        using var response = await host.Client.PostAsJsonAsync(Path, Body());
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var input = Assert.Single(probe.Inspections);
        Assert.Equal(PromptChannel.Decision, input.Channel);
        Assert.Contains(Content, input.Text, StringComparison.Ordinal);
        Assert.Contains(Instruction, input.Text, StringComparison.Ordinal);
        Assert.Contains(Question, input.Text, StringComparison.Ordinal);
        var call = Assert.Single(probe.Requests);
        Assert.True(call.RequireLocal);
        Assert.NotNull(call.Caller);
        Assert.NotNull(call.RevalidateAsync);
        Assert.Equal(Target, call.Target);
        var result = (await response.Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.Equal(call.OperationId, result["operationId"]!.GetValue<Guid>());
        Assert.Equal("schedule", result["answers"]![0]!["id"]!.GetValue<string>());
        Assert.Equal(0.95, result["answers"]![0]!["probability"]!.GetValue<double>());
        Assert.DoesNotContain(Content, result.ToJsonString(), StringComparison.Ordinal);

        using var external = await host.Client.PostAsJsonAsync(Path, Body(allowExternal: true));
        Assert.Equal(HttpStatusCode.OK, external.StatusCode);
        Assert.False(probe.Requests[1].RequireLocal);
        Assert.NotEqual(call.OperationId, probe.Requests[1].OperationId);
    }

    [Fact]
    public async Task Invalid_questions_and_blocked_input_never_reach_the_decision_provider() {
        var probe = new Probe { Outcome = new(false, PromptVerdict.Risk) };
        await using var host = await HostAsync(probe);
        Authorize(host);
        using var missingProtocol = await host.Client.PostAsJsonAsync(Path, new {
            Target = new { Target.ProviderProfileId, Target.Model }, Input = Content,
            Questions = new[] { new DecisionQuestion("schedule", Question) }
        });
        Assert.Equal(HttpStatusCode.BadRequest, missingProtocol.StatusCode);
        using var invalid = await host.Client.PostAsJsonAsync(Path, Body(duplicate: true));
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.Empty(probe.Inspections);
        using var response = await host.Client.PostAsJsonAsync(Path, Body());
        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        var text = await response.Content.ReadAsStringAsync();
        Assert.Contains(probe.Outcome.Code, text, StringComparison.Ordinal);
        Assert.DoesNotContain(Content, text, StringComparison.Ordinal);
        Assert.Single(probe.Inspections);
        Assert.Empty(probe.Requests);
    }

    [Fact]
    public async Task Busy_and_failed_decisions_return_typed_errors_without_input_or_retries() {
        var probe = new Probe { Failure = DecisionFailureKind.Busy };
        await using var host = await HostAsync(probe);
        Authorize(host);
        using var busy = await host.Client.PostAsJsonAsync(Path, Body());
        Assert.Equal(HttpStatusCode.TooManyRequests, busy.StatusCode);
        Assert.Single(probe.Requests);
        probe.Failure = DecisionFailureKind.ProviderFailure;
        using var failed = await host.Client.PostAsJsonAsync(Path, Body());
        Assert.Equal(HttpStatusCode.ServiceUnavailable, failed.StatusCode);
        Assert.DoesNotContain(Content, await failed.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(2, probe.Requests.Count);
    }

    [Fact]
    public async Task Concurrent_retries_share_one_admission_without_replaying_the_response() {
        var probe = new Probe { Gate = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        await using var host = await HostAsync(probe);
        Authorize(host);
        var key = Guid.NewGuid().ToString("D");
        host.Client.DefaultRequestHeaders.Add("Idempotency-Key", key);
        var first = host.Client.PostAsJsonAsync(Path, Body());
        try {
            await probe.Entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
            using var duplicate = await host.Client.PostAsJsonAsync(Path, Body());
            Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
            Assert.Contains("decisions.in-progress", await duplicate.Content.ReadAsStringAsync());
            using var conflict = await host.Client.PostAsJsonAsync(Path, Body(allowExternal: true));
            Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
            Assert.Contains("decisions.idempotency-conflict", await conflict.Content.ReadAsStringAsync());
        } finally {
            probe.Gate.SetResult();
        }
        using var response = await first;
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var finished = await host.Client.PostAsJsonAsync(Path, Body());
        Assert.Equal(HttpStatusCode.Conflict, finished.StatusCode);
        var error = await finished.Content.ReadAsStringAsync();
        Assert.Contains("decisions.already-completed", error);
        Assert.DoesNotContain(Content, error);
        Assert.Single(probe.Inspections);
        Assert.Single(probe.Requests);
        Authorize(host);
        using var differentAccount = await host.Client.PostAsJsonAsync(Path, Body());
        Assert.Equal(HttpStatusCode.OK, differentAccount.StatusCode);
        Assert.Equal(2, probe.Inspections.Count);
        Assert.Equal(2, probe.Requests.Count);
    }

    [Fact]
    public async Task Invalid_keys_and_unknown_delivery_do_not_repeat_the_paid_step() {
        var probe = new Probe { Failure = DecisionFailureKind.ProviderFailure };
        await using var host = await HostAsync(probe);
        Authorize(host);
        host.Client.DefaultRequestHeaders.Add("Idempotency-Key", Guid.Empty.ToString("D"));
        using var invalid = await host.Client.PostAsJsonAsync(Path, Body());
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.Empty(probe.Inspections);
        host.Client.DefaultRequestHeaders.Remove("Idempotency-Key");
        host.Client.DefaultRequestHeaders.Add("Idempotency-Key", Guid.NewGuid().ToString("D"));
        using var initial = await host.Client.PostAsJsonAsync(Path, Body());
        Assert.Equal(HttpStatusCode.ServiceUnavailable, initial.StatusCode);
        using var replay = await host.Client.PostAsJsonAsync(Path, Body());
        Assert.Equal(HttpStatusCode.Conflict, replay.StatusCode);
        Assert.Contains("decisions.reconciliation-required", await replay.Content.ReadAsStringAsync());
        Assert.Single(probe.Inspections);
        Assert.Single(probe.Requests);
    }

    private static Task<ApiTestHost> HostAsync(Probe probe, bool enabled = true) =>
        ApiTestHost.CreateAsync(jwtEnabled: enabled, useInMemoryDatabase: true, configureServices: services => {
            services.RemoveAll<IDecisionInvocationPort>();
            services.RemoveAll<IPromptFirewall>();
            services.AddSingleton<IDecisionInvocationPort>(probe);
            services.AddSingleton<IPromptFirewall>(probe);
        });

    private static void Authorize(ApiTestHost host, string scope = ApiAccessScopeNames.ExecuteLlmChats) {
        var token = host.App.Services.GetRequiredService<IApiTokenService>().IssueToken(new() {
            Subject = "decision-worker", DisplayName = "Decision test", Scopes = [scope]
        });
        host.Client.DefaultRequestHeaders.Authorization = new(token.TokenType, token.Token);
    }

    private static object Body(bool allowExternal = false, bool duplicate = false) {
        var question = new DecisionQuestion("schedule", Question);
        return new {
            Target, Input = Content, Instructions = Instruction,
            Questions = duplicate ? new[] { question, question } : [question],
            AllowExternal = allowExternal
        };
    }

    private sealed class Probe : IDecisionInvocationPort, IPromptFirewall {
        public TaskCompletionSource? Gate { get; init; }
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public List<DecisionRequest> Requests { get; } = [];
        public List<PromptInput> Inspections { get; } = [];
        public PromptInspection Outcome { get; init; } = new(true, PromptVerdict.Clear);
        public DecisionFailureKind? Failure { get; set; }

        public ValueTask<PromptInspection> InspectAsync(PromptInput input, CancellationToken cancellationToken = default) {
            Inspections.Add(input);
            return ValueTask.FromResult(Outcome);
        }

        public async Task<DecisionResult> InvokeAsync(DecisionRequest request, CancellationToken cancellationToken = default) {
            Requests.Add(request);
            Entered.TrySetResult();
            if (Gate is not null) {
                await Gate.Task.WaitAsync(cancellationToken);
            }
            if (request.RevalidateAsync is not null) {
                await request.RevalidateAsync(cancellationToken);
            }
            if (Failure is { } failure) {
                throw new DecisionInvocationException(failure);
            }
            return new(request.OperationId, request.Target, [new(request.Questions[0].Id, DecisionQuestionKind.Predicate, 0.95)],
                new(17, 0), TimeSpan.FromMilliseconds(18));
        }
    }
}
