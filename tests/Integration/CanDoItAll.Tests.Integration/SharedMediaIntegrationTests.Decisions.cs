using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Llm.Abstractions;
using CanDoItAll.AgentFramework.Llm.Client;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Ports;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Providers;
using CanDoItAll.Modules.Security;
using CanDoItAll.Modules.Workspace.ApiAccess;
using CanDoItAll.SharedKernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Inventory = CanDoItAll.Modules.AgentFramework.ProviderManagement;
using Operation = CanDoItAll.Modules.AgentFramework.ProviderManagement.SharedMediaOperation;
using static CanDoItAll.Tests.Integration.Api.ApiUserSessionIntegrationTests;

namespace CanDoItAll.Tests.Integration.AgentFramework;

public sealed partial class SharedMediaIntegrationTests {
    private const string DirectDecision = "/api/decisions";
    private const string Ticket = "The package arrived on Tuesday.";
    private static readonly DecisionQuestion[] DecisionQuestions = [new("delivery", "Has the package arrived?")];

    [Fact]
    public async Task Shared_text_decisions_require_both_scopes_consent_and_a_current_machine_assignment() {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var endpoint = builder.Build();
        var probe = new DecisionProbe();
        endpoint.MapPost("/api/show", () => Results.Json(new { capabilities = new[] { "decision" } }));
        endpoint.MapPost("/v1/systemone", (HttpContext context, JsonElement body) => {
            Assert.False(context.Request.Headers.ContainsKey("Authorization"));
            Assert.Equal(Ticket, body.GetProperty("state").GetString());
            Assert.Equal("noul", body.GetProperty("questions").GetProperty("delivery").GetProperty("type").GetString());
            Interlocked.Increment(ref probe.Calls);
            return Results.Json(new {
                answers = new { delivery = new { type = "noul", noul = 0.97 } },
                usage = new { input_tokens = 18, output_tokens = 2 }
            });
        });
        await endpoint.StartAsync();
        try {
            await ExerciseDecisionAsync(endpoint.Urls.Single(), "office-decision:latest", probe);
        } finally {
            await endpoint.StopAsync();
        }
    }

    [LiveDecisionFact(DecisionTestProvider.OllamaModel)]
    [Trait("Category", "LiveProcess")]
    public Task Shared_decision_live_native_Ollama_on_two_instances() =>
        ExerciseDecisionAsync("http://127.0.0.1:11434", Environment.GetEnvironmentVariable(DecisionTestProvider.OllamaModel)!, null);

    private async Task ExerciseDecisionAsync(string endpoint, string model, DecisionProbe? probe) {
        var password = Password();
        await using var publisher = await CreateHostAsync(password, configureServices: services => {
            if (probe is not null) {
                services.RemoveAll<IPromptFirewall>();
                services.AddSingleton<IPromptFirewall>(probe);
            }
        }, useInMemoryDatabase: false);
        await using var consumer = await CreateHostAsync(password, useInMemoryDatabase: false);
        await using var producerScope = publisher.App.Services.CreateAsyncScope();
        await using var consumerScope = consumer.App.Services.CreateAsyncScope();
        var a = producerScope.ServiceProvider;
        var b = consumerScope.ServiceProvider;
        var upstream = publisher.Client;
        var client = consumer.Client;
        client.Timeout = TimeSpan.FromMinutes(4);
        var administrator = (await LoginAsync(upstream, "admin", password)).Token;
        SetToken(upstream, administrator);
        SetToken(client, (await LoginAsync(client, "admin", password)).Token);
        var issuer = a.GetRequiredService<IApiTokenService>();
        var machine = issuer.IssueToken(new() {
            Subject = "decision-consumer", Scopes = [ApiAccessScopeNames.ReadSharedProviderCatalog, ApiAccessScopeNames.InvokeSharedProviderServices]
        });
        var binding = new DecisionModelBinding(model, DecisionProtocol.Ollama, endpoint, LocalOnly: true, DecisionOnly: true);
        var profile = await a.GetRequiredService<IProviderProfileRegistry>().SaveProviderAsync(new() {
            Name = "Decision publisher", Kind = ProviderKind.Ollama, Transport = ProviderTransportKind.ChatCompletions,
            BaseUrl = endpoint, DefaultModel = model, SuggestedModels = [model], IsEnabled = true,
            SupportsStreaming = false, SupportsTools = false,
            ConfigurationJson = DecisionModelPolicy.Write(InferenceServices.Write("{}", new(InferenceServices.Version, [])), [binding])
        });
        var grantPath = $"/api/access/shared-providers/{profile:D}/media";
        var assignments = (await upstream.GetFromJsonAsync<Inventory.SharedMediaAssignments>(grantPath))!;
        Inventory.SharedMediaService published = new(Operation.Decide, [model], model, []);
        assignments = await WriteAsync(upstream, grantPath, assignments, [new(machine.Registration!.Id, [published])]);
        var secret = await b.GetRequiredService<SecretService>().SaveAsync(new SecretEditorModel {
            Name = "Shared decision credential", Kind = SecretKind.Token, SecretValue = machine.Token, Scope = "workspace"
        });
        Assert.True(secret.IsSuccess);
        var source = await b.GetRequiredService<Inventory.SharedProviderSourceService>().CreateAsync(
            new("Decision source", upstream.BaseAddress!, secret.Value, true, true));
        var connection = await b.GetRequiredService<Inventory.SharedProviderSourceSyncService>().TestAsync(source.Id);
        Assert.Equal(Inventory.SharedProviderSourceOperationOutcome.Succeeded, connection.Outcome);
        Assert.Empty(connection.Catalog!.Providers);
        var importPath = $"/api/access/shared-sources/{source.Id:D}/media";
        var preview = (await client.GetFromJsonAsync<Inventory.SharedMediaPreview>(importPath))!;
        var publication = Assert.Single(preview.Catalog.Publications);
        var service = Assert.Single(publication.Services);
        Assert.Equal(Operation.Decide, service.Operation);
        Assert.Equal(DecisionProtocol.Ollama, publication.DecisionProtocol);
        Assert.NotEqual(model, service.DefaultModel);
        var receipt = await ApproveAsync(client, importPath, new(preview.SourceRevision, null, publication.PublicationId,
            publication.Revision, service.DefaultModel, [service]));
        var imported = (await b.GetRequiredService<IProviderRuntimeProfileSource>().GetProviderAsync(receipt.ProviderId))!;
        Assert.True(imported.IsSourceManaged);
        var target = Assert.Single(DecisionModelPolicy.Targets(imported));
        Assert.Equal(new DecisionTarget(receipt.ProviderId, service.DefaultModel, DecisionProtocol.Ollama), target);
        Assert.False(DecisionModelPolicy.IsLocal(imported, target));
        Assert.False(DecisionModelPolicy.SupportsChat(imported, service.DefaultModel));
        Assert.False(DecisionModelPolicy.Supports(imported, target with { Protocol = DecisionProtocol.StructuredChat }));
        var resolver = b.GetRequiredService<ILlmChatProviderResolver>();
        Assert.True((await resolver.ResolveDecisionAsync(target)).IsSuccess);
        Assert.True((await resolver.ResolveAsync(imported.Id, target.Model, null)).IsFailure);
        Assert.False(DecisionModelPolicy.Supports(imported, target with { Model = model }));
        var request = new DecisionClientRequest(target, Ticket, DecisionQuestions, AllowExternal: true);
        var users = b.GetRequiredService<IApiTokenService>();
        foreach (var scope in new[] { ApiAccessScopeNames.ExecuteLlmChats, ApiAccessScopeNames.InvokeProviders }) {
            SetToken(client, users.IssueToken(new() { Subject = "insufficient-permission", Scopes = [scope] }).Token);
            using var denied = await client.PostAsJsonAsync(DirectDecision, request);
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        }
        SetToken(client, users.IssueToken(new() {
            Subject = "decision-operator", Scopes = [ApiAccessScopeNames.ExecuteLlmChats, ApiAccessScopeNames.InvokeProviders]
        }).Token);
        using (var localOnly = await client.PostAsJsonAsync(DirectDecision, request with { AllowExternal = false })) {
            Assert.Equal(HttpStatusCode.BadRequest, localOnly.StatusCode);
        }
        if (probe is not null) {
            await CheckPublisherAsync(upstream, issuer, publication.Revision, machine.Token, target, profile, model, probe);
        }
        using var success = await client.PostAsJsonAsync(DirectDecision, request);
        Assert.Equal(HttpStatusCode.OK, success.StatusCode);
        var result = (await success.Content.ReadFromJsonAsync<DecisionResult>())!;
        Assert.Equal(target, result.Target);
        Assert.True(result.HasValidAnswers(DecisionQuestions));
        Assert.True(result.HasValidUsage());
        Assert.True(result.Usage.InputTokens > 0);
        output.WriteLine($"Shared native decision {model}, probability {result.Answers[0].Probability}, input {result.Usage.InputTokens}, output {result.Usage.OutputTokens}.");
        SetToken(upstream, administrator);
        await WriteAsync(upstream, grantPath, assignments, []);
        SetToken(upstream, machine.Token);
        using var revoked = await SharedDecisionAsync(upstream, publication.Revision, target.Model, null);
        Assert.Equal(HttpStatusCode.Conflict, revoked.StatusCode);
        using var rejected = await client.PostAsJsonAsync(DirectDecision, request);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, rejected.StatusCode);
        if (probe is not null) {
            Assert.Equal(2, probe.Calls);
        }
    }

    private static async Task CheckPublisherAsync(HttpClient publisher, IApiTokenService issuer, string revision, string token,
        DecisionTarget target, Guid profile, string model, DecisionProbe probe) {
        SetToken(publisher, issuer.IssueToken(new() {
            Subject = "direct-publisher", Scopes = [ApiAccessScopeNames.ExecuteLlmChats]
        }).Token);
        using var direct = await publisher.PostAsJsonAsync(DirectDecision, new DecisionClientRequest(
            new(profile, model, DecisionProtocol.Ollama), Ticket, DecisionQuestions));
        Assert.Equal(HttpStatusCode.Forbidden, direct.StatusCode);
        SetToken(publisher, token);
        var request = new SharedDecisionRequest(Guid.NewGuid(), target.Model, target.Protocol, Ticket, DecisionQuestions);
        using var badModel = await SharedDecisionAsync(publisher, revision, target.Model, request with { Model = model });
        Assert.Equal(HttpStatusCode.BadRequest, badModel.StatusCode);
        using var wrongProtocol = await SharedDecisionAsync(publisher, revision, target.Model, request with { Protocol = DecisionProtocol.StructuredChat });
        Assert.Equal(HttpStatusCode.BadRequest, wrongProtocol.StatusCode);
        using var attachment = await SharedDecisionAsync(publisher, revision, target.Model, new {
            request.RequestId, request.Model, request.Protocol, request.Input, request.Questions, attachments = new[] { "not allowed" }
        });
        Assert.Equal(HttpStatusCode.BadRequest, attachment.StatusCode);
        foreach (var channel in new[] { PromptChannel.ProviderRelay, PromptChannel.Decision }) {
            probe.Deny = channel;
            using var denied = await SharedDecisionAsync(publisher, revision, target.Model, request with { RequestId = Guid.NewGuid() });
            Assert.Equal(HttpStatusCode.UnprocessableEntity, denied.StatusCode);
        }
        probe.Deny = null;
        Assert.Equal(0, probe.Calls);
        using var initial = await SharedDecisionAsync(publisher, revision, target.Model, request);
        Assert.Equal(HttpStatusCode.OK, initial.StatusCode);
        var payload = await initial.Content.ReadAsStringAsync();
        Assert.DoesNotContain(profile.ToString("D"), payload, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(model, payload, StringComparison.Ordinal);
        Assert.DoesNotContain(token, payload, StringComparison.Ordinal);
        using var replay = await SharedDecisionAsync(publisher, revision, target.Model, request);
        Assert.Equal(HttpStatusCode.Conflict, replay.StatusCode);
        Assert.Equal(1, probe.Calls);
    }

    private static async Task<HttpResponseMessage> SharedDecisionAsync(HttpClient publisher, string revision, string model, object? body) {
        using var message = new HttpRequestMessage(body is null ? HttpMethod.Head : HttpMethod.Post,
            SharedMediaRoute.Route + SharedMediaRoute.Decisions);
        message.Headers.Add(SharedMediaRoute.ModelHeader, model);
        message.Headers.Add(SharedMediaRoute.RevisionHeader, revision);
        if (body is not null) {
            message.Content = JsonContent.Create(body);
        }
        return await publisher.SendAsync(message);
    }

    private sealed class DecisionProbe : IPromptFirewall {
        public int Calls;
        public PromptChannel? Deny { get; set; }

        public ValueTask<PromptInspection> InspectAsync(PromptInput input, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(input.Channel == Deny ? new PromptInspection(false, PromptVerdict.Risk) : PromptInspection.Bypassed);
    }
}
