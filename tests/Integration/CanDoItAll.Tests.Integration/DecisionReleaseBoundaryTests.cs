using System.Net;
using System.Net.Http.Json;
using CanDoItAll.AgentFramework.Llm.Abstractions;
using CanDoItAll.AgentFramework.Llm.Client;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Modules.Prompts;
using CanDoItAll.Modules.Workspace.ApiAccess;
using CanDoItAll.SharedKernel;
using CanDoItAll.Web.Api;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CanDoItAll.Tests.Integration.Api;

public sealed class DecisionReleaseBoundaryTests {
    private const string Path = "/api/decisions";
    private static readonly DecisionClientRequest Request = new(new(Guid.NewGuid(), "private-model", DecisionProtocol.Ollama),
        "content", [new("private-question", "Is the meeting scheduled?")]);

    [Fact]
    public async Task Invalid_risk_answer_retains_known_usage_without_authorizing_the_input() {
        var operationId = Guid.NewGuid();
        var port = new Port {
            Change = result => result with {
                Answers = [result.Answers[0] with { Choice = "invalid-extra-field" }],
                Cost = 0.004m, Currency = "USD"
            }
        };
        var probe = new WebPromptDecisionProbe(port);
        var rule = new PromptRule("probe", [PromptChannel.Decision], PromptProtection.Enforce, PromptDetector.Decision,
            ProviderId: Request.Target.ProviderProfileId, Model: Request.Target.Model);
        var result = await probe.InspectAsync(new(operationId, rule, "Is risky?", "sample", false,
            _ => ValueTask.CompletedTask), CancellationToken.None);
        Assert.Null(result.Probability);
        Assert.Equal(new PromptProbeEvidence(operationId, PromptProbeOutcome.InvalidResponse, 7, 0, 1, 0.004m, "USD"),
            result.Evidence);
        Assert.Equal(1, port.Calls);
    }

    [Fact]
    public async Task Revocation_after_the_key_is_finalized_prevents_an_unaudited_response_from_being_written() {
        var port = new Port();
        await using var host = await OpenAsync(port);
        var factory = host.App.Services.GetRequiredService<IDbContextFactory<PromptsDbContext>>();
        var revoked = false;
        port.Check = async token => {
            await using var db = await factory.CreateDbContextAsync(token);
            var status = await db.Set<InferenceAdmission>().Where(row => row.RequestKey == port.Key)
                .Select(row => row.Status).SingleAsync(token);
            if (status == InferenceAdmissionStatus.Completed) {
                revoked = true;
                throw new UnauthorizedAccessException();
            }
            Assert.Equal(InferenceAdmissionStatus.Inspecting, status);
        };
        using var response = await host.Client.PostAsJsonAsync(Path, Request);
        Assert.True(revoked);
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("decisions.result-withheld", body, StringComparison.Ordinal);
        Assert.DoesNotContain(Request.Target.Model, body, StringComparison.Ordinal);
        Assert.DoesNotContain(Request.Questions[0].Id, body, StringComparison.Ordinal);
        using var replay = await host.Client.PostAsJsonAsync(Path, Request);
        Assert.Equal(HttpStatusCode.Conflict, replay.StatusCode);
        Assert.Equal(1, port.Calls);
        await using var audit = await factory.CreateDbContextAsync();
        Assert.False(await audit.Set<PromptEffectRecord>().AnyAsync());
    }

    [Theory]
    [InlineData(DecisionDelivery.NotSent, DecisionFailureKind.Busy, HttpStatusCode.TooManyRequests)]
    [InlineData(DecisionDelivery.ResponseReceived, DecisionFailureKind.Refused, HttpStatusCode.UnprocessableEntity)]
    [InlineData(DecisionDelivery.DeliveryUnknown, DecisionFailureKind.ProviderFailure, HttpStatusCode.ServiceUnavailable)]
    public async Task Known_refusals_are_distinct_from_unknown_delivery_and_never_run_again(DecisionDelivery delivery,
        DecisionFailureKind failure, HttpStatusCode status) {
        var port = new Port { Change = _ => throw new DecisionInvocationException(failure, delivery) };
        await using var host = await OpenAsync(port);
        using var response = await host.Client.PostAsJsonAsync(Path, Request);
        Assert.Equal(status, response.StatusCode);
        using var replay = await host.Client.PostAsJsonAsync(Path, Request);
        Assert.Equal(HttpStatusCode.Conflict, replay.StatusCode);
        Assert.Contains(delivery == DecisionDelivery.DeliveryUnknown
                ? "decisions.reconciliation-required" : "decisions.result-withheld",
            await replay.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(1, port.Calls);
    }

    public enum Malformation { Usage, Result, Answers, Item, Value, Distribution }

    [Theory]
    [InlineData(Malformation.Usage)]
    [InlineData(Malformation.Result)]
    [InlineData(Malformation.Answers)]
    [InlineData(Malformation.Item)]
    [InlineData(Malformation.Value)]
    [InlineData(Malformation.Distribution)]
    public async Task Invalid_results_are_never_disclosed_even_with_the_firewall_off(Malformation invalid) {
        var port = new Port {
            Change = result => invalid switch {
                Malformation.Usage => result with { Usage = null! },
                Malformation.Result => null!,
                Malformation.Answers => result with { Answers = null! },
                Malformation.Item => result with { Answers = [null!] },
                Malformation.Value => result with { Answers = [result.Answers[0] with { Probability = 2 }] },
                _ => result with { Answers = [result.Answers[0] with { Distribution = [1] }] }
            }
        };
        await using var host = await OpenAsync(port);
        using var response = await host.Client.PostAsJsonAsync(Path, Request);
        Assert.Equal(invalid is Malformation.Usage or Malformation.Result
            ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.Conflict, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain(Request.Target.Model, body, StringComparison.Ordinal);
        Assert.DoesNotContain(Request.Questions[0].Id, body, StringComparison.Ordinal);
        Assert.Equal(1, port.Calls);
    }

    private static async Task<ApiTestHost> OpenAsync(Port port) {
        var host = await ApiTestHost.CreateAsync(jwtEnabled: true, useInMemoryDatabase: true, configureServices: services => {
            services.RemoveAll<IDecisionInvocationPort>();
            services.RemoveAll<IPromptFirewall>();
            services.AddSingleton<IDecisionInvocationPort>(port);
            services.AddSingleton<IPromptFirewall>(port);
        });
        var issued = host.App.Services.GetRequiredService<IApiTokenService>().IssueToken(new() {
            Subject = "decision-release", Scopes = [ApiAccessScopeNames.ExecuteLlmChats]
        });
        host.Client.DefaultRequestHeaders.Authorization = new(issued.TokenType, issued.Token);
        host.Client.DefaultRequestHeaders.Add("Idempotency-Key", port.Key.ToString("D"));
        return host;
    }

    private sealed class Port : IPromptFirewall, IDecisionInvocationPort {
        public Guid Key { get; } = Guid.NewGuid();
        public int Calls;
        public Func<CancellationToken, ValueTask>? Check { get; set; }
        public Func<DecisionResult, DecisionResult> Change { get; init; } = result => result;

        public ValueTask<PromptAuthorization> AuthorizeAsync(PromptInput input, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new PromptAuthorization(PromptInspection.Bypassed, Check));

        public ValueTask<PromptInspection> InspectAsync(PromptInput input, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("The current revision must be checked before release.");

        public async Task<DecisionResult> InvokeAsync(DecisionRequest request, CancellationToken cancellationToken = default) {
            await request.RevalidateAsync!(cancellationToken);
            Interlocked.Increment(ref Calls);
            var question = Assert.Single(request.Questions);
            return Change(new(request.OperationId, request.Target, [new(question.Id, question.Kind, 0)], new(7, 1), TimeSpan.Zero));
        }
    }
}
