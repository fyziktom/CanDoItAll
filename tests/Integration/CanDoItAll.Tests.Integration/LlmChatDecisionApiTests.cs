using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CanDoItAll.AgentFramework.Llm.Abstractions;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Common;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Definitions;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.ProviderHistory;
using CanDoItAll.Modules.AgentFramework;
using CanDoItAll.RemoteInstances;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CanDoItAll.Tests.Integration.LlmChats;

[Trait("Category", "HostPlatform")]
public sealed class LlmChatDecisionApiTests {
    [Fact]
    public async Task Predicate_revision_controls_the_threshold_and_sends_only_the_current_message() {
        var probe = new Probe();
        await using var host = await ApiTestHost.CreateAsync(jwtEnabled: false, configureServices: services => {
            services.RemoveAll<IDecisionInvocationPort>();
            services.AddSingleton<IDecisionInvocationPort>(probe);
        });
        var target = await DecisionTestProvider.CreateAsync(host, "local-decision", DecisionProtocol.Ollama);
        var client = host.Client;
        var options = await client.GetFromJsonAsync<JsonElement>("/api/llm-chats/provider-options");
        var provider = Assert.Single(options.EnumerateArray(), item => item.GetProperty("providerProfileId").GetGuid() == target.ProviderProfileId);
        Assert.Empty(provider.GetProperty("models").EnumerateArray());
        Assert.Equal(target, Assert.Single(provider.GetProperty("decisions").Deserialize<DecisionTarget[]>(JsonSerializerOptions.Web)!));

        var conversation = await DecisionChatFixture.CreateAsync(client, target, 0.7);
        await using var scope = host.App.Services.CreateAsyncScope();
        var publisher = scope.ServiceProvider.GetRequiredService<RemoteSimpleChatPublisher>();
        var error = await Assert.ThrowsAsync<RemoteInstanceReadException>(() =>
            publisher.SetPublicationAsync(conversation.DefinitionId, 1, true, _ => ValueTask.CompletedTask, default));
        Assert.Contains("Decision mode", error.Message);

        // A publication from an earlier standard-chat revision can still exist.
        var publications = scope.ServiceProvider.GetRequiredService<RemoteTemplatePublicationStore>();
        await publications.SetAsync(RemoteTemplateKind.SimpleChat, conversation.DefinitionId, true, default);
        Assert.True(await publications.IsPublishedAsync(RemoteTemplateKind.SimpleChat, conversation.DefinitionId, default));
        Assert.DoesNotContain(await publisher.ListAsync(default), row => row.Id == conversation.DefinitionId);
        Assert.Null(await publisher.FindAsync(conversation.DefinitionId, default));

        var first = await DecisionChatFixture.SendAsync(client, conversation, "First input");
        Assert.StartsWith("Yes", first.Answer);
        var second = await DecisionChatFixture.SendAsync(client, conversation with { Revision = first.Revision }, "Second input");
        Assert.StartsWith("No", second.Answer);
        Assert.Equal(["First input", "Second input"], probe.Requests.Select(request => request.Input));
        Assert.All(probe.Requests, request => {
            Assert.Equal(target, request.Target);
            Assert.Equal(DecisionChatFixture.Question, Assert.Single(request.Questions).Text);
            Assert.NotNull(request.ExpectedBinding);
            Assert.Equal(HistoryWorkload.SimpleChat, request.History!.Workload);
            Assert.Empty(request.Attachments ?? []);
        });
    }

    [Fact]
    public async Task Disabled_protocol_generation_parameters_and_invalid_thresholds_are_rejected() {
        await using var host = await ApiTestHost.CreateAsync(jwtEnabled: false);
        var target = await DecisionTestProvider.CreateAsync(host, "decision-test", DecisionProtocol.Ollama);
        await AssertRejectedAsync(DecisionChatFixture.Body(target with { Protocol = DecisionProtocol.OpenAI }, 0.5),
            HttpStatusCode.UnprocessableEntity, LlmChatErrorCodes.ModelNotSupported);
        await AssertRejectedAsync(DecisionChatFixture.Body(target, 1.2),
            HttpStatusCode.BadRequest, LlmChatErrorCodes.InvalidRequest);
        await AssertRejectedAsync(DecisionChatFixture.Body(target, 0.5, temperature: 0.3),
            HttpStatusCode.BadRequest, LlmChatErrorCodes.InvalidRequest);

        async Task AssertRejectedAsync(object body, HttpStatusCode status, string code) {
            using var response = await host.Client.PostAsJsonAsync("/api/llm-chats", body);
            Assert.Equal(status, response.StatusCode);
            var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(code, problem.GetProperty("code").GetString());
        }
    }

    private sealed class Probe : IDecisionInvocationPort {
        public List<DecisionRequest> Requests { get; } = [];

        public async Task<DecisionResult> InvokeAsync(DecisionRequest request, CancellationToken cancellationToken = default) {
            Assert.NotNull(request.AuthorizeProbeAsync);
            Assert.NotNull(request.RevalidateAsync);
            Assert.NotNull(request.ConfirmPolicyAsync);
            await request.AuthorizeProbeAsync(cancellationToken);
            await request.ConfirmPolicyAsync(cancellationToken);
            await request.RevalidateAsync(cancellationToken);
            await request.ConfirmPolicyAsync(cancellationToken);
            Requests.Add(request);
            return new DecisionResult(request.OperationId, request.Target,
                [new(Assert.Single(request.Questions).Id, DecisionQuestionKind.Predicate, Requests.Count == 1 ? 0.7 : 0.69)],
                new(10, 1), TimeSpan.FromMilliseconds(2));
        }
    }
}

[Trait("Category", "HostPlatform")]
[Trait("Category", "LiveProcess")]
public sealed class LlmChatDecisionLiveTests {
    private const string OllamaModel = DecisionTestProvider.OllamaModel;
    private const string OpenAiModel = DecisionTestProvider.OpenAiModel;

    [LiveDecisionFact(OllamaModel)]
    public Task Ollama_predicate_turns() => RunAsync(OllamaModel, DecisionProtocol.Ollama);

    [LiveDecisionFact(OpenAiModel)]
    public Task OpenAI_predicate_turns() => RunAsync(OpenAiModel, DecisionProtocol.OpenAI);

    private static async Task RunAsync(string variable, DecisionProtocol protocol) {
        await using var host = await ApiTestHost.CreateAsync(jwtEnabled: false);
        var target = await DecisionTestProvider.CreateAsync(host, Environment.GetEnvironmentVariable(variable)!, protocol);
        var conversation = await DecisionChatFixture.CreateAsync(host.Client, target, 0.5);
        var one = await DecisionChatFixture.SendAsync(host.Client, conversation, "I want a refund for my purchase. Please return my money.");
        Assert.StartsWith("Yes", one.Answer);
        var two = await DecisionChatFixture.SendAsync(host.Client, conversation with { Revision = one.Revision }, "What are your opening hours on Friday?");
        Assert.StartsWith("No", two.Answer);
    }
}

internal static class DecisionChatFixture {
    public const string Question = "Does the customer ask for a refund?";
    public sealed record Conversation(Guid Id, long Revision, Guid DefinitionId);

    public static object Body(DecisionTarget target, double threshold, double? temperature = null) => new {
        name = "Refund review", summary = "Decision validation", avatarImageUrl = "", systemPrompt = Question,
        target.ProviderProfileId, target.Model, decision = new LlmChatDecisionPreset(target.Protocol, threshold),
        modelSettings = new { temperature }, tags = Array.Empty<string>(), revisionReason = "Validate independent turns"
    };

    public static async Task<Conversation> CreateAsync(HttpClient client, DecisionTarget target, double threshold) {
        using var save = await client.PostAsJsonAsync("/api/llm-chats", Body(target, threshold));
        Assert.Equal(HttpStatusCode.Created, save.StatusCode);
        var definition = await save.Content.ReadFromJsonAsync<JsonElement>();
        var id = definition.GetProperty("id").GetGuid();
        var current = await client.GetFromJsonAsync<JsonElement>($"/api/llm-chats/{id:D}");
        Assert.Equal(new LlmChatDecisionPreset(target.Protocol, threshold),
            current.GetProperty("decision").Deserialize<LlmChatDecisionPreset>(JsonSerializerOptions.Web));
        using var activation = await client.PostAsJsonAsync($"/api/llm-chats/{id:D}/activate", new {
            expectedConcurrencyToken = definition.GetProperty("concurrencyToken").GetInt64()
        });
        Assert.Equal(HttpStatusCode.OK, activation.StatusCode);
        using var create = await client.PostAsJsonAsync($"/api/llm-chats/{id:D}/conversations", new { title = "Review" });
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        var conversation = await create.Content.ReadFromJsonAsync<JsonElement>();
        return new(conversation.GetProperty("id").GetGuid(), conversation.GetProperty("transcriptRevision").GetInt64(), id);
    }

    public static async Task<(long Revision, string Answer)> SendAsync(HttpClient client, Conversation conversation, string input) {
        var operationId = Guid.NewGuid();
        var url = $"/api/llm-conversations/{conversation.Id:D}";
        using var response = await client.PostAsJsonAsync(url + "/turns", new {
            operationId, expectedTranscriptRevision = conversation.Revision, message = input
        });
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.NotNull(response.Headers.Location);
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        while (true) {
            var status = await client.GetFromJsonAsync<JsonElement>(response.Headers.Location, timeout.Token);
            var state = status.GetProperty("status").GetString();
            if (state is "succeeded" or "failed" or "cancelled" or "recoveryRequired") {
                Assert.Equal("succeeded", state);
                break;
            }
            await Task.Delay(TimeSpan.FromMilliseconds(250), timeout.Token);
        }
        var transcript = await client.GetFromJsonAsync<JsonElement>(url + "?messageTake=10", timeout.Token);
        var answer = Assert.Single(transcript.GetProperty("messages").EnumerateArray(), item =>
            item.GetProperty("turnId").GetGuid() == operationId && item.GetProperty("role").GetString() == "assistant");
        var content = answer.GetProperty("content").GetString()!;
        Assert.Contains("P(yes)", content);
        return (transcript.GetProperty("transcriptRevision").GetInt64(), content);
    }
}
