using System.IdentityModel.Tokens.Jwt;
using System.Net;
using CanDoItAll.AgentFramework.Llm.Abstractions;
using CanDoItAll.AgentFramework.Llm.Client;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Modules.Workspace.ApiAccess;
using CanDoItAll.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CanDoItAll.Tests.Integration.Api;

public sealed class DecisionHttpClientIntegrationTests {
    [Fact]
    public async Task Typed_client_joins_three_callers_and_the_api_guards_a_late_replay_even_after_client_restart() {
        var probe = new Probe();
        await using var host = await ApiTestHost.CreateAsync(jwtEnabled: true, useInMemoryDatabase: true,
            configureServices: services => {
                services.RemoveAll<IPromptFirewall>();
                services.RemoveAll<IDecisionInvocationPort>();
                services.AddSingleton<IPromptFirewall>(probe);
                services.AddSingleton<IDecisionInvocationPort>(probe);
            });
        var issued = host.App.Services.GetRequiredService<IApiTokenService>().IssueToken(new() {
            Subject = "decision-client", Scopes = [ApiAccessScopeNames.ExecuteLlmChats]
        });
        host.Client.DefaultRequestHeaders.Authorization = new(issued.TokenType, issued.Token);
        var credential = Guid.ParseExact(new JwtSecurityTokenHandler().ReadJwtToken(issued.Token)
            .Claims.Single(claim => claim.Type == ApiManagedTokenClaims.TokenId).Value, "N");
        var authority = new DecisionClientAuthority(Guid.NewGuid(), credential, Guid.NewGuid(), Guid.NewGuid(),
            Guid.NewGuid(), Guid.NewGuid(), 1, 1);
        DecisionHttpClient Connect() => new(host.Client, (_, _) => ValueTask.FromResult(authority));
        var client = Connect();
        var request = new DecisionClientRequest(new(Guid.NewGuid(), "local", DecisionProtocol.Ollama),
            "A private calendar event", [new("scheduled", "Is this scheduled?")]);
        var key = Guid.NewGuid();
        using var firstReader = new CancellationTokenSource();
        var first = client.InvokeAsync(request, true, key, firstReader.Token);
        Task<DecisionResult> second;
        Task<DecisionResult> third;
        DecisionRequest sent;
        try {
            sent = await probe.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            second = client.InvokeAsync(request with { Questions = [.. request.Questions] }, true, key);
            third = client.InvokeAsync(request, true, key);
            await firstReader.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
            Assert.True(sent.RequireLocal);
            Assert.Equal(credential, sent.Caller?.CredentialId?.Value);
            Assert.Equal(request.Input, sent.Input);
        } finally {
            probe.Release.TrySetResult();
        }
        var answers = await Task.WhenAll(second, third);
        Assert.All(answers, result => {
            Assert.Equal(sent.OperationId, result.OperationId);
            Assert.Equal(0.8, Assert.Single(result.Answers).Probability);
        });
        Assert.NotSame(answers[0].Answers, answers[1].Answers);
        var restarted = Connect();
        var replay = await Assert.ThrowsAsync<DecisionClientException>(() => restarted.InvokeAsync(request, true, key));
        Assert.Equal(HttpStatusCode.Conflict, replay.StatusCode);
        Assert.Equal(DecisionClientFailure.AlreadyCompleted, replay.Failure);
        var conflict = await Assert.ThrowsAsync<DecisionClientException>(() =>
            restarted.InvokeAsync(request with { AllowExternal = true }, true, key));
        Assert.Equal(DecisionClientFailure.IdempotencyConflict, conflict.Failure);
        Assert.Equal(1, probe.Inspections);
        Assert.Equal(1, probe.Sends);
    }

    private sealed class Probe : IDecisionInvocationPort, IPromptFirewall {
        public int Inspections;
        public int Sends;
        public TaskCompletionSource<DecisionRequest> Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public ValueTask<PromptInspection> InspectAsync(PromptInput input, CancellationToken cancellationToken = default) {
            Assert.Equal(PromptChannel.Decision, input.Channel);
            Interlocked.Increment(ref Inspections);
            return ValueTask.FromResult(new PromptInspection(true, PromptVerdict.Clear));
        }

        public async Task<DecisionResult> InvokeAsync(DecisionRequest request, CancellationToken cancellationToken = default) {
            Interlocked.Increment(ref Sends);
            Entered.TrySetResult(request);
            await Release.Task.WaitAsync(cancellationToken);
            await request.RevalidateAsync!(cancellationToken);
            return new(request.OperationId, request.Target, [new("scheduled", DecisionQuestionKind.Predicate, 0.8)],
                new(10, 1), TimeSpan.FromMilliseconds(500));
        }
    }
}
