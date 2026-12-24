using System.Reflection;
using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Llm.Abstractions;
using CanDoItAll.AgentFramework.Maf;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.ProviderHistory;
using CanDoItAll.AgentFramework.Workflows.Runtime;

namespace CanDoItAll.Tests.Unit.AgentFramework;

/// <summary>
/// Proves the ordinary workflow LLM path never transits the full agent runtime: source guards over the
/// rewritten invoker and the two new lightweight LLM projects, a structural guarantee that the port request
/// contract cannot carry workspace/authority/process concepts, and functional tests that payload content
/// (including project id GUIDs) never grants authority while usage/schema-validation behavior is preserved.
/// </summary>
public sealed class WorkflowLlmLightweightPathTests
{
    private static readonly string[] ForbiddenFullAgentTokens =
    [
        "IAgentRuntime",
        "new AgentDefinition(",
        "new ChatSessionRecord(",
        "TryResolveProjectId(",
        "TryResolveProjectScope(",
        "RuntimeCapabilityComposer",
        "AgentRuntimeTransientContext"
    ];

    private static readonly string[] ForbiddenLlmAbstractionTokens =
    [
        "Microsoft.Agents.AI",
        "Microsoft.Extensions.AI",
        "OpenAI.",
        "Azure.AI.OpenAI",
        "AgentDefinition",
        "ChatSessionRecord",
        "IAgentRuntime",
        "IAgentExecutionRuntime",
        "WorkspaceScopeDescriptor",
        "AgentRuntimeTransientContext",
        "ProcessStepOutcome",
        "CanDoItAll.Modules.",
        "new HttpClient(",
        "Environment.GetEnvironmentVariable("
    ];

    [Fact]
    public void MafWorkflowLlmComponentInvokerSourceHasNoFullAgentRuntimeTokensAndUsesTheLightweightPort()
    {
        var source = File.ReadAllText(Path.Combine(
            FindRepositoryRoot(),
            "src", "MAF", "Workflows", "CanDoItAll.AgentFramework.Workflows.Runtime", "WorkflowLlmComponentInvoker.cs"));

        foreach (var token in ForbiddenFullAgentTokens)
        {
            Assert.DoesNotContain(token, source, StringComparison.Ordinal);
        }

        Assert.Contains("ILlmInvocationPort", source, StringComparison.Ordinal);
    }

    [Fact]
    public void LlmAbstractionsAndProviderRuntimeSourcesContainNoForbiddenDependencies()
    {
        var root = FindRepositoryRoot();
        var scanRoots = new[]
        {
            Path.Combine(root, "src", "MAF", "Common", "CanDoItAll.AgentFramework.Llm.Abstractions"),
            Path.Combine(root, "src", "MAF", "Common", "CanDoItAll.AgentFramework.Llm.ProviderRuntime"),
            Path.Combine(root, "src", "MAF", "Common", "CanDoItAll.AgentFramework.Llm.Conversations")
        };

        foreach (var scanRoot in scanRoots)
        {
            Assert.True(Directory.Exists(scanRoot), $"Expected project directory: {scanRoot}");
            foreach (var path in Directory.EnumerateFiles(scanRoot, "*.cs", SearchOption.AllDirectories))
            {
                var text = File.ReadAllText(path);
                foreach (var token in ForbiddenLlmAbstractionTokens)
                {
                    Assert.False(
                        text.Contains(token, StringComparison.Ordinal),
                        $"{path} leaks forbidden lightweight LLM dependency: {token}");
                }
            }
        }
    }

    [Fact]
    public void LlmInvocationRequestContractExposesNoWorkspaceAuthorityOrProcessConcept()
    {
        var propertyNames = typeof(LlmInvocationRequest).GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Select(property => property.Name)
            .ToArray();

        // Reflection member order is unspecified for records that mix explicit (validated) and
        // compiler-synthesized positional properties, so this compares the property set, not its order.
        Assert.Equal(
            new[] {
                "Provider", "Model", "Messages", "Attachments", "ResponseFormat", "Settings", "Timeout", "CorrelationId", "History",
                "MetadataOnly", "SingleAttempt", "RequireCompleteResponse", "RevalidateAsync"
            }.OrderBy(name => name, StringComparer.Ordinal),
            propertyNames.OrderBy(name => name, StringComparer.Ordinal));
        foreach (var name in new[] { "MetadataOnly", "SingleAttempt", "RequireCompleteResponse", "RevalidateAsync" }) {
            var property = typeof(LlmInvocationRequest).GetProperty(name)!;
            Assert.Equal(name == "RevalidateAsync" ? typeof(Func<CancellationToken, ValueTask>) : typeof(bool), property.PropertyType);
            Assert.NotNull(property.GetCustomAttribute<System.Text.Json.Serialization.JsonIgnoreAttribute>());
        }
        Assert.DoesNotContain(propertyNames, name =>
            name.Contains("Scope", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("Workspace", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("Authority", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("Process", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("Session", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task InvokerPreservesUsageObservationsOnSuccess()
    {
        var port = new RecordingLlmInvocationPort((request, cancellationToken) =>
            Task.FromResult(new LlmInvocationResult(request.Model, "{\"ok\":true}", new LlmUsage(40, 12, 4))));
        var provider = CreateProviderProfile();
        var invoker = new WorkflowLlmComponentInvoker(port, new SingleProviderSource(provider), new ProviderProfileService(), new AcceptingWorkflowProviderInputAdmission());
        var component = CreateComponent();
        var node = CreateNode(component.Id);
        var definition = CreateDefinition(node);

        var result = await invoker.ExecuteAsync(definition, node, component, new WorkflowNodeInput("{}"));

        var observation = Assert.Single(result.UsageObservations);
        Assert.Equal(40, observation.InputTokens);
        Assert.Equal(4, observation.CachedInputTokens);
        Assert.Equal(12, observation.OutputTokens);
        Assert.Equal(52, observation.TotalTokens);
    }

    [Fact]
    public async Task InvokerPreservesAnUnsetComponentTemperature()
    {
        var port = new RecordingLlmInvocationPort((request, cancellationToken) =>
            Task.FromResult(new LlmInvocationResult(request.Model, "{\"ok\":true}", new LlmUsage(1, 1))));
        var provider = CreateProviderProfile();
        var invoker = new WorkflowLlmComponentInvoker(port, new SingleProviderSource(provider), new ProviderProfileService(), new AcceptingWorkflowProviderInputAdmission());
        var component = CreateComponent(temperature: null);
        var node = CreateNode(component.Id);
        var definition = CreateDefinition(node);

        await invoker.ExecuteAsync(definition, node, component, new WorkflowNodeInput("{}"));

        Assert.NotNull(port.LastRequest);
        Assert.Null(port.LastRequest!.Settings?.Temperature);
    }

    [Theory]
    [InlineData(150)]
    [InlineData(null)]
    public async Task Invoker_preserves_the_components_output_token_limit_in_provider_parameters(int? maximum) {
        var port = new RecordingLlmInvocationPort((request, _) =>
            Task.FromResult(new LlmInvocationResult(request.Model, "{\"ok\":true}", new LlmUsage(1, 1))));
        var provider = CreateProviderProfile();
        var invoker = new WorkflowLlmComponentInvoker(port, new SingleProviderSource(provider), new ProviderProfileService(), new AcceptingWorkflowProviderInputAdmission());
        var component = CreateComponent();
        component = component with { ModelSettings = component.ModelSettings with { MaxOutputTokens = maximum } };
        var node = CreateNode(component.Id);

        await invoker.ExecuteAsync(CreateDefinition(node), node, component, new WorkflowNodeInput("{}"));

        Assert.NotNull(port.LastRequest);
        Assert.Equal(maximum, AgentProviderModelParameterPolicy.ResolveMaxOutputTokens(provider.Kind, provider.DefaultModel,
            provider.ConfigurationJson, port.LastRequest.Settings!.ModelParameterConfigurationJson));
    }

    [Fact]
    public async Task InvokerPreservesZeroedUsageObservationOnPortFailure()
    {
        var port = new RecordingLlmInvocationPort((request, cancellationToken) =>
            throw new InvalidOperationException("simulated port failure"));
        var provider = CreateProviderProfile();
        var invoker = new WorkflowLlmComponentInvoker(port, new SingleProviderSource(provider), new ProviderProfileService(), new AcceptingWorkflowProviderInputAdmission());
        var component = CreateComponent();
        var node = CreateNode(component.Id);
        var definition = CreateDefinition(node);

        var exception = await Assert.ThrowsAsync<WorkflowUsageObservationException>(() => invoker.ExecuteAsync(
            definition,
            node,
            component,
            new WorkflowNodeInput("{}")).AsTask());

        var observation = Assert.Single(exception.Observations);
        Assert.Equal(0, observation.InputTokens);
        Assert.Equal(0, observation.OutputTokens);
        Assert.Equal(0, observation.TotalTokens);
    }

    [Fact]
    public async Task InvokerProjectsKnownUsageFromTypedPortFailure()
    {
        var knownUsage = new LlmUsage(31, 7, 5);
        var port = new RecordingLlmInvocationPort((request, _) =>
            throw new LlmInvocationException(
                LlmInvocationFailureKind.ProviderFailure,
                request.Provider.Name,
                request.Model,
                request.CorrelationId,
                usage: knownUsage));
        var provider = CreateProviderProfile();
        var invoker = new WorkflowLlmComponentInvoker(
            port, new SingleProviderSource(provider), new ProviderProfileService(), new AcceptingWorkflowProviderInputAdmission());
        var component = CreateComponent();
        var node = CreateNode(component.Id);
        var definition = CreateDefinition(node);

        var exception = await Assert.ThrowsAsync<WorkflowUsageObservationException>(() => invoker.ExecuteAsync(
            definition,
            node,
            component,
            new WorkflowNodeInput("{}")).AsTask());

        var observation = Assert.Single(exception.Observations);
        Assert.Equal(31, observation.InputTokens);
        Assert.Equal(5, observation.CachedInputTokens);
        Assert.Equal(7, observation.OutputTokens);
        Assert.Equal(38, observation.TotalTokens);
    }

    [Fact]
    public async Task InvokerLeavesCancellationUnwrapped()
    {
        var port = new RecordingLlmInvocationPort((request, cancellationToken) =>
            Task.FromCanceled<LlmInvocationResult>(new CancellationToken(canceled: true)));
        var provider = CreateProviderProfile();
        var invoker = new WorkflowLlmComponentInvoker(port, new SingleProviderSource(provider), new ProviderProfileService(), new AcceptingWorkflowProviderInputAdmission());
        var component = CreateComponent();
        var node = CreateNode(component.Id);
        var definition = CreateDefinition(node);

        var exception = await Record.ExceptionAsync(() => invoker.ExecuteAsync(
            definition,
            node,
            component,
            new WorkflowNodeInput("{}")).AsTask());

        Assert.IsAssignableFrom<OperationCanceledException>(exception);
    }

    [Fact]
    public async Task InvokerStillEnforcesJsonSchemaValidationAgainstThePortResponse()
    {
        var port = new RecordingLlmInvocationPort((request, cancellationToken) =>
            Task.FromResult(new LlmInvocationResult(request.Model, "{\"unexpected\":true}", new LlmUsage(10, 5))));
        var provider = CreateProviderProfile();
        var invoker = new WorkflowLlmComponentInvoker(port, new SingleProviderSource(provider), new ProviderProfileService(), new AcceptingWorkflowProviderInputAdmission());
        var component = CreateComponent(
            """{"type":"object","required":["markdown"],"properties":{"markdown":{"type":"string"}}}""");
        var node = CreateNode(component.Id);
        var definition = CreateDefinition(node);

        var exception = await Assert.ThrowsAsync<WorkflowUsageObservationException>(() => invoker.ExecuteAsync(
            definition,
            node,
            component,
            new WorkflowNodeInput("{}")).AsTask());

        Assert.Contains("response JSON Schema validation", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task InvokerReportsExhaustedOutputBudgetAndRetainsUsageWithoutRetrying() {
        var requests = 0;
        var port = new RecordingLlmInvocationPort((request, cancellationToken) => {
            requests++;
            return Task.FromResult(new LlmInvocationResult(request.Model, "{\"markdown\":\"partial", new LlmUsage(40, 1400)));
        });
        var provider = CreateProviderProfile();
        var invoker = new WorkflowLlmComponentInvoker(port, new SingleProviderSource(provider), new ProviderProfileService(), new AcceptingWorkflowProviderInputAdmission());
        var component = CreateComponent();
        component = component with { ModelSettings = component.ModelSettings with { MaxOutputTokens = 1400 } };
        var node = CreateNode(component.Id);

        var failure = await Assert.ThrowsAsync<WorkflowUsageObservationException>(() =>
            invoker.ExecuteAsync(CreateDefinition(node), node, component, new WorkflowNodeInput("{}")).AsTask());

        Assert.Contains("configured output limit of 1400 tokens", failure.Message, StringComparison.Ordinal);
        Assert.Equal(1400, Assert.Single(failure.Observations).OutputTokens);
        Assert.Equal(1, requests);
    }

    [Fact]
    public async Task InvokerAcceptsValidOutputAtTheTokenLimit() {
        var port = new RecordingLlmInvocationPort((request, cancellationToken) =>
            Task.FromResult(new LlmInvocationResult(request.Model, "{\"ok\":true}", new LlmUsage(40, 1400))));
        var provider = CreateProviderProfile();
        var invoker = new WorkflowLlmComponentInvoker(port, new SingleProviderSource(provider), new ProviderProfileService(), new AcceptingWorkflowProviderInputAdmission());
        var component = CreateComponent();
        component = component with { ModelSettings = component.ModelSettings with { MaxOutputTokens = 1400 } };
        var node = CreateNode(component.Id);

        var result = await invoker.ExecuteAsync(CreateDefinition(node), node, component, new WorkflowNodeInput("{}"));

        Assert.Equal("{\"ok\":true}", result.PayloadJson);
    }

    [Fact]
    public async Task InvokerRequestNeverCarriesWorkspaceAuthorityEvenWithProjectIdPayload()
    {
        var projectId = Guid.NewGuid();
        var port = new RecordingLlmInvocationPort((request, cancellationToken) =>
            Task.FromResult(new LlmInvocationResult(request.Model, "{\"ok\":true}", new LlmUsage(1, 1))));
        var provider = CreateProviderProfile();
        var invoker = new WorkflowLlmComponentInvoker(port, new SingleProviderSource(provider), new ProviderProfileService(), new AcceptingWorkflowProviderInputAdmission());
        var component = CreateComponent();
        var node = CreateNode(component.Id);
        var definition = CreateDefinition(node);

        await invoker.ExecuteAsync(
            definition,
            node,
            component,
            new WorkflowNodeInput($$"""{"projectId":"{{projectId:D}}","path":"C:\\workspace\\secret"}"""));

        Assert.NotNull(port.LastRequest);
        Assert.Equal(provider.Id, port.LastRequest!.Provider.Id);
        Assert.Equal(provider.DefaultModel, port.LastRequest.Model);
        Assert.All(port.LastRequest.Messages, message => Assert.True(message.Role is LlmMessageRole.System or LlmMessageRole.User));
        Assert.Empty(port.LastRequest.Attachments);
    }

    [Theory]
    [InlineData(HistoryOutcome.Succeeded)]
    [InlineData(HistoryOutcome.Failed)]
    [InlineData(HistoryOutcome.Cancelled)]
    public async Task Actual_invoker_hands_off_exact_attempts_without_changing_cancellation(HistoryOutcome outcome) {
        var provider = CreateProviderProfile();
        var recorder = new RecordingProviderHistory();
        var run = WorkflowRunId.New();
        var caller = new HistoryCaller(HistoryAuthenticationKind.ManagedCredential, CredentialId: new(Guid.NewGuid()));
        var origin = new WorkflowLaunchOrigin.Api(new(WorkflowLaunchActorKind.User, "operator"), new("history-test")) {
            HistoryCaller = caller
        };
        using var scope = WorkflowExecutorExecutionAuditScope.Push(run, origin);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        var port = new RecordingLlmInvocationPort(async (request, _) => {
            Assert.Equal(run.Value.ToString("N"), request.History.Owner!.OwnerId.Value);
            Assert.Equal(caller, request.History.Caller);
            var start = await recorder.BeginAsync(new(new(new(provider.Id), provider.Name, provider.Kind.ToString(),
                new(request.Model), new(request.Model)), HistoryOperation.CompleteChat, request.History), default);
            request.History.Attempts.Complete(start, new(outcome, start.StartedAtUtc.AddSeconds(1),
                new(HistoryUsageState.Complete, 7, 3), new(HistoryPriceState.Unpriced)));
            if (outcome == HistoryOutcome.Cancelled) {
                throw new OperationCanceledException(cancelled.Token);
            }
            if (outcome == HistoryOutcome.Failed) {
                throw new InvalidOperationException("transport");
            }
            return new LlmInvocationResult(request.Model, "{\"ok\":true}", new LlmUsage(700, 300));
        });
        var invoker = new WorkflowLlmComponentInvoker(port, new SingleProviderSource(provider), new ProviderProfileService(), new AcceptingWorkflowProviderInputAdmission());
        var component = CreateComponent();
        var node = CreateNode(component.Id);
        Task<WorkflowNodeExecutionResult> Invoke() => invoker.ExecuteAsync(
            CreateDefinition(node), node, component, new WorkflowNodeInput("{}")).AsTask();
        WorkflowUsageObservation observation;
        if (outcome == HistoryOutcome.Succeeded) {
            observation = Assert.Single((await Invoke()).UsageObservations);
            Assert.Equal(700, observation.InputTokens);
        } else if (outcome == HistoryOutcome.Cancelled) {
            var exception = await Assert.ThrowsAsync<WorkflowUsageCancellationException>(Invoke);
            Assert.Equal(cancelled.Token, exception.CancellationToken);
            observation = Assert.Single(exception.Observations);
        } else {
            observation = Assert.Single((await Assert.ThrowsAsync<WorkflowUsageObservationException>(Invoke)).Observations);
        }
        var evidence = Assert.IsType<HistoryCanonicalInvocation>(observation.HistoryEvidence);
        var attempt = Assert.Single(evidence.Attempts);
        Assert.Equal(outcome, attempt.Outcome);
        Assert.Equal(7, attempt.Usage.InputTokens);
        Assert.Equal(observation.Id.Value.ToString("N"), port.LastRequest!.History.Owner!.EvidenceId.Value);
        Assert.Equal(recorder.Starts.Single().AttemptId, attempt.AttemptId);
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "CanDoItAll.slnx")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("Unable to locate repository root.");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Decision_sends_only_authorized_field_and_never_invokes_chat(bool blocked) {
        var profile = CreateProviderProfile();
        var provider = profile with {
            ConfigurationJson = DecisionModelPolicy.Write("{}", [new(profile.DefaultModel, DecisionProtocol.OpenAI, profile.BaseUrl)])
        };
        var chat = new RecordingLlmInvocationPort((_, _) => throw new InvalidOperationException("Unexpected chat call."));
        var decisions = new DecisionRecorder();
        var inspector = new Inspector(blocked);
        var invoker = new WorkflowLlmComponentInvoker(chat, new SingleProviderSource(provider), new ProviderProfileService(),
            new AcceptingWorkflowProviderInputAdmission(), decisions: decisions, firewall: inspector);
        var component = CreateComponent();
        var original = CreateNode(component.Id);
        var node = original with {
            Settings = original.Settings with {
                Decision = new(DecisionProtocol.OpenAI, "$.query"), Instructions = "Is this a support request?",
                ProviderProfileId = provider.Id, Model = provider.DefaultModel
            }
        };
        var definition = CreateDefinition(node);
        var input = new WorkflowNodeInput("""{"query":"help","private":"must stay local"}""");
        if (blocked) {
            await Assert.ThrowsAsync<InvalidOperationException>(() => invoker.ExecuteAsync(definition, node, component, input).AsTask());
            Assert.Null(decisions.Request);
        } else {
            var result = await invoker.ExecuteAsync(definition, node, component, input);
            Assert.Equal("help", decisions.Request!.Input);
            Assert.Equal(DecisionModelPolicy.Resolve(provider, decisions.Request.Target), decisions.Request.ExpectedBinding);
            Assert.Equal(node.Settings.Instructions, Assert.Single(decisions.Request.Questions).Text);
            Assert.Equal(HistoryWorkload.Workflow, decisions.Request.Workload);
            Assert.NotNull(decisions.Request.RevalidateAsync);
            Assert.Equal("""{"outcome":"uncertain","probability":0.5}""", result.PayloadJson);
            Assert.Single(result.UsageObservations);
        }
        Assert.Equal("Is this a support request?\n\nhelp", inspector.Input!.Text);
        Assert.Equal(definition.Id.Value, inspector.Input.WorkflowId);
        Assert.Null(chat.LastRequest);
    }

    [Fact]
    public async Task Standard_call_filters_input_before_the_firewall_and_preserves_both_message_roles() {
        var port = new RecordingLlmInvocationPort((request, _) =>
            Task.FromResult(new LlmInvocationResult(request.Model, "{}", new LlmUsage(8, 1))));
        var inspector = new Inspector(false);
        var invoker = new WorkflowLlmComponentInvoker(port, new SingleProviderSource(CreateProviderProfile()),
            new ProviderProfileService(), new AcceptingWorkflowProviderInputAdmission(), firewall: inspector);
        var original = CreateComponent();
        var component = original with {
            ModelSettings = original.ModelSettings with { UserPrompt = "Summarize", InputPath = "$.request.title" }
        };
        var node = CreateNode(component.Id);
        var definition = CreateDefinition(node);
        var invalid = new WorkflowNodeInput("""{"request":{"title":"one","title":"two"}}""");
        await Assert.ThrowsAsync<InvalidOperationException>(() => invoker.ExecuteAsync(definition, node, component, invalid).AsTask());
        Assert.Null(inspector.Input);
        Assert.Null(port.LastRequest);

        var input = new WorkflowNodeInput("""{"request":{"title":"Shipping","private":"Never include"}}""");
        await invoker.ExecuteAsync(definition, node, component, input);
        Assert.Equal("Pinned lightweight path instruction snapshot.\n\nSummarize\n\nShipping", inspector.Input!.Text);
        Assert.Collection(port.LastRequest!.Messages, system => {
            Assert.Equal(LlmMessageRole.System, system.Role);
            Assert.Equal(node.Settings.Instructions, system.Text);
        }, user => {
            Assert.Equal(LlmMessageRole.User, user.Role);
            Assert.Equal("Summarize\n\nShipping", user.Text);
        });
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public async Task Schema_inspection_includes_decoded_names_descriptions_and_values_only_when_enabled(bool enabled, bool enforce) {
        const string schema = """{"type":"object","properties":{"lab\u0065l":{"description":"schema-\u006darker","type":"string","enum":["\u010dtení"]}},"additionalProperties":true}""";
        var component = CreateComponent(schema);
        component = component with { ModelSettings = component.ModelSettings with { UserPrompt = "Summarize" } };
        var node = CreateNode(component.Id);
        var inspector = new SchemaInspector(enabled, enforce);
        var port = new RecordingLlmInvocationPort((request, _) =>
            Task.FromResult(new LlmInvocationResult(request.Model, "{}", new LlmUsage(8, 1))));
        var invoker = new WorkflowLlmComponentInvoker(port, new SingleProviderSource(CreateProviderProfile()),
            new ProviderProfileService(), new AcceptingWorkflowProviderInputAdmission(), firewall: inspector);

        var call = invoker.ExecuteAsync(CreateDefinition(node), node, component, new WorkflowNodeInput("{}")).AsTask();
        if (enforce) {
            var denial = await Assert.ThrowsAsync<InvalidOperationException>(() => call);
            Assert.Contains("prompts.firewall.blocked", denial.Message, StringComparison.Ordinal);
            Assert.Null(port.LastRequest);
        } else {
            await call;
            Assert.Equal(schema, port.LastRequest!.ResponseFormat!.SchemaJson);
        }
        if (enabled) {
            var text = Assert.IsType<SharedKernel.PromptInput>(inspector.Input).Text;
            Assert.Contains("schema-marker", text, StringComparison.Ordinal);
            Assert.Contains("čtení", text, StringComparison.Ordinal);
            Assert.Contains("label", text, StringComparison.Ordinal);
            Assert.Contains(component.Name, text, StringComparison.Ordinal);
            Assert.Contains("workflow_llm_component_result", text, StringComparison.Ordinal);
        } else {
            Assert.Null(inspector.Input);
        }
    }

    [Theory]
    [InlineData("[")]
    [InlineData("[]")]
    [InlineData("""{"description":"\uD800"}""")]
    public async Task Schema_inspection_rejects_malformed_contracts_before_probe_and_target(string schema) {
        var inspector = new SchemaInspector(true, false);
        var port = new RecordingLlmInvocationPort((_, _) => throw new InvalidOperationException());
        var invoker = new WorkflowLlmComponentInvoker(port, new SingleProviderSource(CreateProviderProfile()),
            new ProviderProfileService(), new AcceptingWorkflowProviderInputAdmission(), firewall: inspector);
        var component = CreateComponent(schema);
        var node = CreateNode(component.Id);

        await Assert.ThrowsAsync<AgentJsonSchemaOutputContractException>(() => invoker.ExecuteAsync(
            CreateDefinition(node), node, component, new WorkflowNodeInput("{}")).AsTask());
        Assert.Null(inspector.Input);
        Assert.Null(port.LastRequest);
    }

    [Fact]
    public async Task Schema_inspection_marks_oversized_input_incomplete_and_never_releases_a_prefix() {
        var inspector = new SchemaInspector(true, true);
        var port = new RecordingLlmInvocationPort((_, _) => throw new InvalidOperationException());
        var invoker = new WorkflowLlmComponentInvoker(port, new SingleProviderSource(CreateProviderProfile()),
            new ProviderProfileService(), new AcceptingWorkflowProviderInputAdmission(), firewall: inspector);
        var component = CreateComponent("""{"type":"object","description":"more"}""");
        var node = CreateNode(component.Id);
        var input = new WorkflowNodeInput(new string('a', SharedKernel.PromptInput.MaximumCharacters - 1));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            invoker.ExecuteAsync(CreateDefinition(node), node, component, input).AsTask());
        Assert.True(inspector.Input!.Incomplete);
        Assert.Empty(inspector.Input.Text);
        Assert.Null(port.LastRequest);
    }

    private sealed class SchemaInspector(bool enabled, bool enforce) : SharedKernel.IPromptFirewall {
        public SharedKernel.PromptInput? Input { get; private set; }

        public ValueTask<SharedKernel.PromptAuthorization> AuthorizeAsync(SharedKernel.PromptChannel channel,
            Func<SharedKernel.PromptInput> createInput, CancellationToken cancellationToken = default) {
            if (!enabled) {
                return ValueTask.FromResult(new SharedKernel.PromptAuthorization(SharedKernel.PromptInspection.Bypassed));
            }
            Input = createInput();
            var risk = Input.Incomplete || Input.Text.Contains("schema-marker", StringComparison.Ordinal);
            return ValueTask.FromResult(new SharedKernel.PromptAuthorization(
                new(!risk || !enforce, risk ? SharedKernel.PromptVerdict.Risk : SharedKernel.PromptVerdict.Clear)));
        }

        public ValueTask<SharedKernel.PromptInspection> InspectAsync(SharedKernel.PromptInput input, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }

    private sealed class Inspector(bool block) : SharedKernel.IPromptFirewall {
        public SharedKernel.PromptInput? Input { get; private set; }

        public ValueTask<SharedKernel.PromptInspection> InspectAsync(SharedKernel.PromptInput input, CancellationToken cancellationToken = default) {
            Input = input;
            return ValueTask.FromResult(new SharedKernel.PromptInspection(!block, block ? SharedKernel.PromptVerdict.Risk : SharedKernel.PromptVerdict.Clear));
        }
    }

    private sealed class DecisionRecorder : IDecisionInvocationPort {
        public DecisionRequest? Request { get; private set; }

        public async Task<DecisionResult> InvokeAsync(DecisionRequest request, CancellationToken cancellationToken = default) {
            Request = request;
            await request.RevalidateAsync!(cancellationToken);
            return new(request.OperationId, request.Target, [new(request.Questions.Single().Id, DecisionQuestionKind.Predicate, 0.5)],
                new LlmUsage(7, 1), TimeSpan.Zero);
        }
    }

    private static ProviderProfile CreateProviderProfile()
        => new(
            Guid.NewGuid(),
            "Lightweight path test provider",
            ProviderKind.OpenAi,
            "https://example.invalid/v1",
            "LIGHTWEIGHT_PATH_TEST_API_KEY",
            "gpt-lightweight-path",
            ProviderTransportKind.ChatCompletions,
            IsEnabled: true,
            SupportsStreaming: false,
            SupportsTools: false,
            PreferFrameworkManagedChatHistory: true,
            SupportsBackgroundResponses: false,
            ConfigurationJson: "{}",
            Notes: string.Empty,
            HealthStatus: "Not checked",
            LastCheckedAtUtc: null,
            SuggestedModels: ["gpt-lightweight-path"]);

    private static LlmCallComponent CreateComponent(
        string responseFormatJsonSchema = "",
        double? temperature = 0.2)
        => new(
            WorkflowComponentId.New(),
            "Lightweight path component",
            ProviderProfileId: null,
            "gpt-lightweight-path",
            WorkflowModality.Text,
            new WorkflowModelSettings(
                Temperature: temperature,
                MaxOutputTokens: 200,
                RequireJsonOutput: true,
                ResponseFormatJsonSchema: responseFormatJsonSchema),
            "Transform the workflow payload.",
            WorkflowValueShape.Text,
            new WorkflowValueShape(WorkflowValueShapeKind.Json, "{}", "JSON"),
            AgentPermissionsPolicy.Default,
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow);

    private static WorkflowNode CreateNode(WorkflowComponentId componentId)
        => new(
            new WorkflowNodeId("lightweight-path-node"),
            WorkflowNodeKind.LlmCall,
            "Lightweight path node",
            [],
            new WorkflowNodeSettings(
                componentId,
                AgentId: null,
                SubworkflowId: null,
                ExternalRequestKind: null,
                Instructions: "Pinned lightweight path instruction snapshot.",
                InputShape: WorkflowValueShape.Text,
                ResultShape: new WorkflowValueShape(WorkflowValueShapeKind.Json, "{}", "JSON")));

    private static WorkflowDefinition CreateDefinition(WorkflowNode node)
        => new(
            WorkflowId.New(),
            WorkflowVersionId.New(),
            "Lightweight path workflow",
            "Lightweight path workflow for tests.",
            WorkflowLifecycleStatus.Draft,
            new WorkflowGraph(node.Id, [node], []),
            new WorkflowRuntimePolicy(
                WorkflowRuntimeBackendKind.InProcess,
                AllowInProcessPreviewRuns: true,
                RequireDurableProductionRuns: false,
                ExposeAzureFunctionsStatusEndpoint: false,
                ExposeAzureFunctionsMcpTool: false),
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow);

    private sealed class RecordingLlmInvocationPort(
        Func<LlmInvocationRequest, CancellationToken, Task<LlmInvocationResult>> respond) : ILlmInvocationPort
    {
        public LlmInvocationRequest? LastRequest { get; private set; }

        public Task<LlmInvocationResult> InvokeAsync(
            LlmInvocationRequest request,
            CancellationToken cancellationToken = default)
        {
            LastRequest = request;
            return respond(request, cancellationToken);
        }
    }

    private sealed class SingleProviderSource(ProviderProfile provider) : IProviderRuntimeProfileSource
    {
        public Task<IReadOnlyList<ProviderProfile>> ListProvidersAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<ProviderProfile>>([provider]);

        public Task<ProviderProfile?> GetProviderAsync(Guid providerId, CancellationToken cancellationToken = default)
            => Task.FromResult<ProviderProfile?>(provider.Id == providerId ? provider : null);
    }
}
