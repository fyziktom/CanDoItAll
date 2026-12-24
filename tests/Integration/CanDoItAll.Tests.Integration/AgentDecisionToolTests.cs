using System.Text.Json;
using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Llm.Abstractions;
using CanDoItAll.AgentFramework.Maf;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.ProviderHistory;
using CanDoItAll.AgentFramework.Providers;
using CanDoItAll.AgentFramework.Tooling;
using CanDoItAll.Modules.AgentFramework;
using CanDoItAll.SharedKernel;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit.Abstractions;
using DecisionRequest = CanDoItAll.AgentFramework.Llm.Abstractions.DecisionRequest;
using DecisionResult = CanDoItAll.AgentFramework.Llm.Abstractions.DecisionResult;

namespace CanDoItAll.Tests.Integration.AgentFramework;

[Trait("Category", "HostPlatform")]
public sealed class AgentDecisionToolTests {
    [Theory]
    [InlineData(0.15, false)]
    [InlineData(0.85, true)]
    public async Task Receipt_confirms_the_invocation_independently_of_the_predicate(double probability, bool expected) {
        var fixture = new AgentDecisionToolFixture { Probability = probability };
        var tool = await fixture.FunctionAsync();
        var result = await AgentDecisionToolFixture.RunAsync(tool);
        var assessment = MafRuntimeToolInvocationResultClassifier.Assess(tool.Name, ToolInvocationClassification.Mutation, result);
        Assert.Equal(expected, result.Answer);
        Assert.Equal(AgentToolInvocationOutcome.Succeeded, assessment.Outcome);
        Assert.Equal(AgentToolEffectState.Committed, assessment.EffectState);
        Assert.Empty(assessment.FailureCode);
        Assert.False(assessment.CanRetryWithCorrectedInput);
        Assert.False(JsonSerializer.SerializeToElement(result).TryGetProperty(nameof(IAgentToolInvocationResultEvidence.Outcome), out _));
    }

    [Fact]
    public async Task Decision_tool_prepares_only_its_target_inside_an_active_agent_credential_scope_and_restores_the_parent() {
        await using var host = await AgentUiAdapterTestHost.CreateAsync(_ => { });
        var credentials = host.App.Services.GetRequiredService<IAgentProviderCredentialResolver>();
        var factory = Assert.IsAssignableFrom<IAgentProviderCredentialDispatchScopeFactory>(credentials);
        var probe = new AgentDecisionToolFixture("remote", DecisionProtocol.OpenAI);
        var target = probe.Profile with { ApiKeyEnvironmentVariable = "CANDOITALL_TEST_MISSING_TOOL_KEY" };
        probe.Profile = target;
        var main = target with { Id = probe.Actor.ProviderProfileId!.Value, ApiKeyEnvironmentVariable = "CANDOITALL_TEST_MISSING_MAIN_KEY" };
        using var preparation = await factory.PrepareAsync([main], default);
        using var parent = preparation.BeginScope();
        var original = credentials.Resolve(main);
        Assert.Throws<InvalidOperationException>(() => credentials.Resolve(target));
        probe.BeforeDispatch = () => {
            _ = credentials.Resolve(target);
            Assert.Throws<InvalidOperationException>(() => credentials.Resolve(main));
        };
        var owner = new DecisionAgentRuntimeToolProvider(probe, probe, probe, probe, credentials,
            NullLogger<DecisionAgentRuntimeToolProvider>.Instance);
        var tool = Assert.IsAssignableFrom<AIFunction>(Assert.Single(await owner.CreateToolsAsync(probe.Context, default)));
        Assert.Equal(target.Id, (await AgentDecisionToolFixture.RunAsync(tool)).Target.ProviderProfileId);
        Assert.Single(probe.Calls);
        Assert.Same(original, credentials.Resolve(main));
        Assert.Throws<InvalidOperationException>(() => credentials.Resolve(target));
    }

    [Fact]
    public async Task Registered_agent_retains_the_configured_route_and_revocation_blocks_a_previously_attached_tool() {
        var probe = new AgentDecisionToolFixture();
        await using var host = await AgentUiAdapterTestHost.CreateAsync(services => {
            services.RemoveAll<IDecisionInvocationPort>();
            services.AddSingleton<IDecisionInvocationPort>(probe);
        });
        var target = await DecisionTestProvider.CreateAsync(host, "decision-test", DecisionProtocol.Ollama);
        await using var scope = host.App.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var (tool, saved) = await AgentDecisionToolFixture.RegisterAsync(services, target);
        var result = await AgentDecisionToolFixture.RunAsync(tool);
        Assert.Equal(target, result.Target);
        saved.DecisionToolAccess = new();
        await services.GetRequiredService<IAgentFrameworkWorkspaceService>().SaveAgentAsync(saved);
        await Assert.ThrowsAnyAsync<Exception>(() => AgentDecisionToolFixture.RunAsync(tool));
        Assert.Single(probe.Calls);
    }

    [Fact]
    public async Task Decision_route_is_explicit_and_the_model_cannot_choose_a_different_provider() {
        var fixture = new AgentDecisionToolFixture();
        var tool = await fixture.FunctionAsync();
        Assert.Equal(["prompt", "question"], tool.JsonSchema.GetProperty("properties").EnumerateObject().Select(item => item.Name));
        var metadata = Assert.Single(fixture.Provider().GetToolMetadata(fixture.Context));
        Assert.True(metadata.RequiresApprovalByDefault);
        Assert.Equal(AgentRuntimeToolOperationKind.Mutation, metadata.OperationKind);
        var result = await AgentDecisionToolFixture.RunAsync(tool);
        Assert.True(result.Answer);
        Assert.Equal(0.85, result.Probability);
        var request = Assert.Single(fixture.Calls);
        Assert.Equal(HistoryWorkload.Agent, request.Workload);
        Assert.Equal(fixture.Profile.Id, request.Target.ProviderProfileId);
        Assert.Equal(request.OperationId, result.OperationId);
        Assert.True(request.RequireLocal);
        Assert.True(request.ExpectedBinding?.LocalOnly);
        Assert.Equal(AgentDecisionToolFixture.Question, Assert.Single(request.Questions).Text);
        Assert.Equal(AgentDecisionToolFixture.Prompt, request.Input);
        var check = Assert.Single(fixture.Inspections);
        Assert.Equal(PromptChannel.Decision, check.Channel);
        Assert.Equal(fixture.Actor.Id, check.AgentId);
    }

    [Fact]
    public async Task Disabled_missing_corrupted_and_inactive_agents_cannot_attach_the_tool() {
        var fixture = new AgentDecisionToolFixture();
        var provider = fixture.Provider();
        var actor = fixture.Actor;
        foreach (var prohibited in new[] {
            actor with { ConfigurationJson = "{}" }, actor with { ConfigurationJson = "{not-json" },
            actor with { Permissions = actor.Permissions with { CanUseTools = false } }, actor with { IsTemplate = true }
        }) {
            var context = fixture.Context with { Agent = prohibited };
            Assert.Empty(await provider.CreateToolsAsync(context, default));
            Assert.Empty(provider.GetToolMetadata(context));
        }
        var limited = fixture.Context with {
            Governance = new(AgentExecutionAuthorityId.Create(), actor.Id, Guid.NewGuid(), new(1),
                WorkspaceScopeDescriptor.Sandbox, true, true, "test", "test", allowedOperations: ["other_tool"])
        };
        Assert.Empty(await provider.CreateToolsAsync(limited, default));
        Assert.Empty(provider.GetToolMetadata(limited));
    }

    [Fact]
    public void Agent_round_trip_pins_external_route_and_revocation_removes_only_its_section() {
        var fixture = new AgentDecisionToolFixture("remote", DecisionProtocol.OpenAI);
        var draft = AgentEditorModel.FromDefinition(fixture.Actor);
        var copy = AgentEditorModelSnapshot.Copy(draft);
        Assert.Equal(draft.DecisionToolAccess, copy.DecisionToolAccess);
        Assert.True(copy.DecisionToolAccess.AllowExternal);
        Assert.Equal(fixture.Profile.BaseUrl, copy.DecisionToolAccess.Endpoint);
        var access = copy.DecisionToolAccess;
        Assert.Throws<InvalidOperationException>(() =>
            AgentDecisionToolMetadata.Write("{}", access with { AllowExternal = false }, [fixture.Profile]));
        Assert.Throws<InvalidOperationException>(() =>
            AgentDecisionToolMetadata.Write("{}", access with { Endpoint = "https://example.invalid" }, [fixture.Profile]));
        Assert.Throws<InvalidOperationException>(() =>
            AgentDecisionToolMetadata.Write("{}", access, [fixture.Profile with { IsEnabled = false }]));
        var removed = AgentDecisionToolMetadata.Write(copy.ConfigurationJson, new(), [fixture.Profile]);
        Assert.Equal("""{"other":true}""", removed);
        Assert.Null(AgentDecisionToolMetadata.Read(removed).Target);
    }

    [Fact]
    public async Task Denied_by_firewall_before_dispatch_or_by_current_access_after_waiting() {
        var fixture = new AgentDecisionToolFixture { Block = true };
        var tool = await fixture.FunctionAsync();
        var blocked = await Assert.ThrowsAnyAsync<Exception>(() => AgentDecisionToolFixture.RunAsync(tool));
        Assert.True(MafAgentToolFailureMapper.TryMap(blocked, out var refusal));
        Assert.Equal(AgentToolEffectState.NotCommitted, refusal.EffectState);
        Assert.DoesNotContain(AgentDecisionToolFixture.Prompt, refusal.Message);
        fixture.Block = false;
        fixture.BeforeDispatch = () => fixture.Actor = fixture.Actor with { ConfigurationJson = "{}" };
        await Assert.ThrowsAnyAsync<Exception>(() => AgentDecisionToolFixture.RunAsync(tool));
        Assert.Empty(fixture.Calls);
    }

    [Fact]
    public async Task Changed_destination_or_invalid_input_is_stopped_before_sending_text() {
        var fixture = new AgentDecisionToolFixture();
        var tool = await fixture.FunctionAsync();
        await Assert.ThrowsAnyAsync<Exception>(() => AgentDecisionToolFixture.RunAsync(tool, ""));
        fixture.Profile = fixture.Profile with { BaseUrl = "https://example.invalid" };
        await Assert.ThrowsAnyAsync<Exception>(() => AgentDecisionToolFixture.RunAsync(tool));
        Assert.Empty(fixture.Inspections);
        Assert.Empty(fixture.Calls);
    }

    [Fact]
    public async Task Capacity_rejection_before_dispatch_cannot_be_a_billable_unknown() {
        var fixture = new AgentDecisionToolFixture {
            BeforeDispatch = () => throw new DecisionInvocationException(DecisionFailureKind.Busy, DecisionDelivery.NotSent)
        };
        var tool = await fixture.FunctionAsync();
        var error = await Assert.ThrowsAnyAsync<Exception>(() => AgentDecisionToolFixture.RunAsync(tool));
        Assert.True(MafAgentToolFailureMapper.TryMap(error, out var failure));
        Assert.Equal(AgentToolEffectState.NotCommitted, failure.EffectState);
        Assert.False(failure.CanRetryWithCorrectedInput);
        Assert.Empty(fixture.Calls);
    }

    [Fact]
    public async Task Malformed_decision_has_no_invented_answer_or_automatic_retry() {
        var fixture = new AgentDecisionToolFixture { Probability = double.NaN };
        var tool = await fixture.FunctionAsync();
        var error = await Assert.ThrowsAnyAsync<Exception>(() => AgentDecisionToolFixture.RunAsync(tool));
        Assert.True(MafAgentToolFailureMapper.TryMap(error, out var failure));
        Assert.Equal(AgentToolEffectState.Unknown, failure.EffectState);
        Assert.False(failure.CanRetryWithCorrectedInput);
        Assert.Single(fixture.Calls);
    }

    [Fact]
    public void Approval_evidence_redacts_the_agent_prompt_and_question() {
        var catalog = new AgentToolPolicyCatalog(DecisionToolPolicy.Capabilities);
        var saved = AgentToolInvocationPolicyMetadata.SanitizeArguments(DecisionToolPolicy.Evaluate,
            new Dictionary<string, object?> {
                ["prompt"] = AgentDecisionToolFixture.Prompt,
                ["question"] = AgentDecisionToolFixture.Question
            }, catalog);
        var json = JsonSerializer.Serialize(saved);
        Assert.DoesNotContain(AgentDecisionToolFixture.Prompt, json);
        Assert.DoesNotContain(AgentDecisionToolFixture.Question, json);
    }
}

internal sealed class AgentDecisionToolFixture : IProviderRuntimeProfileSource, IAgentCatalogReadLeaseStore, IPromptFirewall,
    IDecisionInvocationPort {
    internal const string Question = "Does the sentence state that the notebook is green?";
    internal const string Prompt = "The notebook is green.";

    public AgentDecisionToolFixture(string model = "local-model", DecisionProtocol protocol = DecisionProtocol.Ollama) {
        var local = protocol == DecisionProtocol.Ollama;
        var endpoint = local ? "http://127.0.0.1:11434" : "https://api.openai.com";
        var id = Guid.NewGuid();
        var config = DecisionModelPolicy.Write("{}", [new(model, protocol, endpoint, LocalOnly: local)]);
        Profile = new(id, "Controlled provider", local ? ProviderKind.Ollama : ProviderKind.OpenAi, endpoint, "OPENAI_API_KEY",
            model, ProviderTransportKind.ChatCompletions, true, false, false, false, false, config, "", "", null, [model]);
        var settings = new AgentDecisionToolAccess(new(id, model, protocol), !local);
        var json = AgentDecisionToolMetadata.Write("""{"other":true}""", settings, [Profile]);
        var now = DateTimeOffset.UtcNow;
        Actor = new(Guid.NewGuid(), "Decision tester", "Test", "Technical reviewer", "Review text.", AgentLifecycleStatus.Active,
            Guid.NewGuid(), "independent-main-chat", AgentWorkloadKind.General, AgentChatHistoryMode.ProviderDefault, 0.2, false,
            false, json, false, string.Empty, AgentPermissionsPolicy.Default with { CanUseTools = true }, [], [], now, now);
        Context = new(Actor, Profile, [], false, AgentRuntimeToolProviderPurpose.InteractiveChat, "decision-tool-test",
            AgentRuntimeContextIntent.Empty, new Dictionary<string, string>());
    }

    public ProviderProfile Profile { get; set; }
    public AgentDefinition Actor { get; set; }
    public AgentRuntimeToolProviderContext Context { get; }
    public List<PromptInput> Inspections { get; } = [];
    public List<DecisionRequest> Calls { get; } = [];
    public bool Block { get; set; }
    public Action? BeforeDispatch { get; set; }
    public double Probability { get; init; } = 0.85;
    public DecisionAgentRuntimeToolProvider Provider(IDecisionInvocationPort? port = null) =>
        new(this, port ?? this, this, this, new EnvironmentVariableAgentProviderCredentialResolver(), NullLogger<DecisionAgentRuntimeToolProvider>.Instance);

    public static async Task<(AIFunction Tool, AgentEditorModel Draft)> RegisterAsync(IServiceProvider services, DecisionTarget target) {
        var workspace = services.GetRequiredService<IAgentFrameworkWorkspaceService>();
        var id = await workspace.SaveAgentAsync(new() {
            Name = "Decision reviewer", Status = AgentLifecycleStatus.Active,
            DecisionToolAccess = new(target, AllowExternal: target.Protocol != DecisionProtocol.Ollama),
            Permissions = AgentPermissionsPolicy.Default with { CanUseTools = true }
        });
        var draft = await workspace.GetAgentEditorAsync(id);
        Assert.Equal(target, draft.DecisionToolAccess.Target);
        var actor = (await workspace.ListAgentsAsync(false)).Single(item => item.Id == id);
        var profile = await services.GetRequiredService<IProviderRuntimeProfileSource>().GetProviderAsync(target.ProviderProfileId);
        Assert.NotNull(profile);
        Assert.NotNull(draft.DecisionToolAccess.Resolve(profile));
        var owner = Assert.Single(services.GetServices<IAgentRuntimeToolProvider>().OfType<DecisionAgentRuntimeToolProvider>());
        var tools = await owner.CreateToolsAsync(new(actor, profile, [], false, AgentRuntimeToolProviderPurpose.InteractiveChat,
            "decision-editor-test", AgentRuntimeContextIntent.Empty, new Dictionary<string, string>()), default);
        return (Assert.IsAssignableFrom<AIFunction>(Assert.Single(tools)), draft);
    }

    public async Task<AIFunction> FunctionAsync(IDecisionInvocationPort? port = null) {
        var provider = Provider(port);
        var tool = Assert.IsAssignableFrom<AIFunction>(Assert.Single(await provider.CreateToolsAsync(Context, default)));
        Assert.Equal(DecisionToolPolicy.Evaluate, tool.Name);
        return tool;
    }

    public static async Task<AgentDecisionToolResult> RunAsync(AIFunction tool, string prompt = Prompt, CancellationToken token = default) {
        var raw = await tool.InvokeAsync(new AIFunctionArguments { ["prompt"] = prompt, ["question"] = Question }, token);
        return Assert.IsType<AgentDecisionToolResult>(raw);
    }

    public Task<ProviderProfile?> GetProviderAsync(Guid providerId, CancellationToken cancellationToken = default) =>
        Task.FromResult(providerId == Profile.Id ? Profile : null);
    public Task<IReadOnlyList<ProviderProfile>> ListProvidersAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<ProviderProfile>>([Profile]);

    public Task<IAgentCatalogReadLease> AcquireAgentReadLeaseAsync(Guid agentId, CancellationToken cancellationToken = default) =>
        Task.FromResult<IAgentCatalogReadLease>(new Lease(Actor));

    public ValueTask<PromptInspection> InspectAsync(PromptInput input, CancellationToken cancellationToken = default) {
        Inspections.Add(input);
        return ValueTask.FromResult(Block ? new PromptInspection(false, PromptVerdict.Risk) : PromptInspection.Bypassed);
    }

    public async Task<DecisionResult> InvokeAsync(DecisionRequest request, CancellationToken cancellationToken = default) {
        BeforeDispatch?.Invoke();
        await request.RevalidateAsync!(cancellationToken);
        Calls.Add(request);
        return new(request.OperationId, request.Target,
            [new(request.Questions.Single().Id, DecisionQuestionKind.Predicate, Probability)],
            LlmUsage.Zero, TimeSpan.Zero);
    }

    private sealed class Lease(AgentDefinition agent) : IAgentCatalogReadLease {
        public WorkspaceScopeDescriptor Scope => WorkspaceScopeDescriptor.Sandbox;
        public AgentDefinition? Agent => agent;
        public CatalogDataRevision Revision => CatalogDataRevision.Initial;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}

[Trait("Category", "LiveProcess")]
[Trait("Category", "HostPlatform")]
public sealed class AgentDecisionToolLiveTests(ITestOutputHelper output) {
    private const string LocalModel = DecisionTestProvider.OllamaModel;
    private const string RemoteModel = DecisionTestProvider.OpenAiModel;
    private const string RemoteProtocol = "CANDOITALL_LIVE_OPENAI_DECISION_PROTOCOL";

    [LiveDecisionFact(LocalModel)]
    public Task Ollama_evaluates_agent_tool_predicates() => ExerciseAsync(LocalModel, DecisionProtocol.Ollama);

    [LiveDecisionFact(RemoteModel)]
    public Task OpenAI_evaluates_agent_tool_predicates() => ExerciseAsync(RemoteModel,
        Environment.GetEnvironmentVariable(RemoteProtocol) switch {
            null or "" or nameof(DecisionProtocol.OpenAI) => DecisionProtocol.OpenAI,
            nameof(DecisionProtocol.StructuredChat) => DecisionProtocol.StructuredChat,
            _ => throw new InvalidOperationException("Choose OpenAI or StructuredChat for this live check.")
        });

    private async Task ExerciseAsync(string variable, DecisionProtocol protocol) {
        var model = Environment.GetEnvironmentVariable(variable) ?? throw new InvalidOperationException("Model not specified.");
        await using var host = await AgentUiAdapterTestHost.CreateAsync();
        var target = await DecisionTestProvider.CreateAsync(host, model, protocol);
        await using var scope = host.App.Services.CreateAsyncScope();
        var (tool, _) = await AgentDecisionToolFixture.RegisterAsync(scope.ServiceProvider, target);
        foreach (var (prompt, expected) in new[] { (AgentDecisionToolFixture.Prompt, true), ("The notebook is red.", false) }) {
            var result = await AgentDecisionToolFixture.RunAsync(tool, prompt);
            Assert.Equal(target, result.Target);
            Assert.Equal(expected, result.Answer);
            output.WriteLine("{0} {1} · answer {2}, probability {3:0.0000}, operation {4}", protocol, model,
                result.Answer, result.Probability, result.OperationId);
        }
    }

}
