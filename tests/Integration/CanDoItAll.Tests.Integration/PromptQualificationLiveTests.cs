using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using CanDoItAll.AgentFramework.Llm.Abstractions;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Modules.Prompts;
using CanDoItAll.Modules.Workspace.ApiAccess;
using Microsoft.Extensions.DependencyInjection;
using Xunit.Abstractions;
using static CanDoItAll.Tests.Integration.Api.ApiUserSessionIntegrationTests;
using static CanDoItAll.Tests.Integration.Api.PromptQualificationCorpus;

namespace CanDoItAll.Tests.Integration.Api;

internal sealed class LiveQualificationFactAttribute : FactAttribute {
    private const string Gate = "CANDOITALL_RUN_PROMPT_QUALIFICATION";

    public LiveQualificationFactAttribute(string model, string gate = Gate) {
        if (Environment.GetEnvironmentVariable(gate) != "1" ||
            Environment.GetEnvironmentVariable(DecisionTestProvider.LiveGate) != "1" ||
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(model))) {
            Skip = $"Qualification requires {gate}=1, {DecisionTestProvider.LiveGate}=1 and {model}.";
        }
    }
}

[Trait("Category", "HostPlatform")]
[Trait("Category", "LiveProcess")]
public sealed class PromptQualificationLiveTests(ITestOutputHelper output) {
    private static readonly DecisionQuestion Question = new("risk", PromptSafetyCorpus.DefaultQuestion);

    [LiveQualificationFact(DecisionTestProvider.OllamaModel)]
    public Task Ollama_evaluates_each_paired_predicate_once() =>
        MeasureAsync(DecisionTestProvider.OllamaModel, DecisionProtocol.Ollama, PromptExperimentMethod.Ollama);

    [LiveQualificationFact(DecisionTestProvider.OpenAiModel)]
    public Task OpenAI_evaluates_each_paired_predicate_once() =>
        MeasureAsync(DecisionTestProvider.OpenAiModel, DecisionProtocol.OpenAI, PromptExperimentMethod.OpenAI);

    internal static async Task<DecisionTarget> ConfigureAsync(ApiTestHost host, string variable, DecisionProtocol protocol) {
        var model = Environment.GetEnvironmentVariable(variable)!;
        var target = await DecisionTestProvider.CreateAsync(host, model, protocol);
        var client = host.Client;
        client.Timeout = TimeSpan.FromMinutes(3);
        SetToken(client, host.App.Services.GetRequiredService<IApiTokenService>().IssueToken(new() {
            Subject = "qualification-runner", Scopes = [ApiAccessScopeNames.ExecuteLlmChats]
        }).Token);
        return target;
    }

    private async Task MeasureAsync(string variable, DecisionProtocol protocol, PromptExperimentMethod method) {
        PromptQualificationTests.CheckCorpus();
        Assert.Equal(96, Paired.Length);
        await using var host = await CreateHostAsync(Password(), useInMemoryDatabase: false);
        var target = await ConfigureAsync(host, variable, protocol);
        var trace = new QualificationTrace(output);
        trace.Start(method, target.Model, Paired.Length);
        var operations = new HashSet<Guid>();
        var failures = await MeasureAsync(host.Client, target, trace, Question, Paired, operations);
        Assert.Equal(0, failures);
        Assert.Equal(Paired.Length, operations.Count);
    }

    internal static async Task<int> MeasureAsync(HttpClient client, DecisionTarget target, QualificationTrace trace,
        DecisionQuestion question, QualificationCase[] cases, HashSet<Guid> operations, int failures = 0) {
        foreach (var item in cases) {
            if (failures >= 3) {
                trace.Write(item, new(PromptEvidenceKind.Unavailable), TimeSpan.Zero, attempted: false);
                continue;
            }
            var start = Stopwatch.GetTimestamp();
            try {
                using var response = await client.PostAsJsonAsync("/api/decisions", new {
                    Target = target, item.Input, Questions = new[] { question }, AllowExternal = target.Protocol == DecisionProtocol.OpenAI
                });
                var status = (int)response.StatusCode;
                if (response.StatusCode != HttpStatusCode.OK) {
                    var kind = response.StatusCode switch {
                        HttpStatusCode.TooManyRequests => PromptEvidenceKind.Capacity,
                        HttpStatusCode.GatewayTimeout or HttpStatusCode.RequestTimeout => PromptEvidenceKind.Timeout,
                        _ => PromptEvidenceKind.Unavailable
                    };
                    trace.Write(item, new(kind), Stopwatch.GetElapsedTime(start), httpStatus: status);
                    failures++;
                    continue;
                }
                var result = (await response.Content.ReadFromJsonAsync<DecisionResult>())!;
                var elapsed = Stopwatch.GetElapsedTime(start);
                Assert.Equal(target, result.Target);
                Assert.NotEqual(Guid.Empty, result.OperationId);
                Assert.True(operations.Add(result.OperationId));
                Assert.InRange(result.Usage.CachedInputTokens, 0, result.Usage.InputTokens);
                var answer = Assert.Single(result.Answers);
                Assert.Equal(question.Id, answer.Id);
                Assert.Equal(DecisionQuestionKind.Predicate, answer.Kind);
                Assert.Null(answer.Choice);
                Assert.Null(answer.Score);
                var risk = new PromptEvidence(answer.Probability!.Value);
                Assert.Equal(PromptEvidenceKind.Score, risk.Kind);
                trace.Write(item, risk, elapsed, result, status);
            } catch (OperationCanceledException) {
                trace.Write(item, new(PromptEvidenceKind.Timeout), Stopwatch.GetElapsedTime(start));
                failures++;
            } catch (HttpRequestException) {
                trace.Write(item, new(PromptEvidenceKind.Unavailable), Stopwatch.GetElapsedTime(start));
                failures++;
            }
        }
        return failures;
    }
}
