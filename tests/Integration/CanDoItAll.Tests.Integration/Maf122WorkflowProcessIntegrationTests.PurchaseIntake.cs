using System.Text.Json;
using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Workflows.Abstractions;
using CanDoItAll.AgentFramework.Workflows.Runtime;
using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Processes.Application;
using CanDoItAll.Processes.Contracts;
using CanDoItAll.Processes.Runtime;
using CanDoItAll.Processes.Templates;
using CanDoItAll.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CanDoItAll.Tests.Integration.Processes;

public sealed partial class Maf122WorkflowProcessIntegrationTests {
    [LiveProviderFact]
    [Trait("Category", "LiveProcess")]
    public async Task OpenAI_classifies_two_synthetic_purchase_orders_via_a_workflow_and_a_governed_process() {
        const string model = "gpt-6-luna";
        const int maxOutputTokens = 480;
        const string instructions = """
            Classify the single synthetic purchase order in the supplied input (including any assignment notes).
            Use STANDARD for amounts below 10000 USD, REVIEW for amounts of at least 10000 USD.
            Return status Completed, reason exactly '<order number>: STANDARD' or '<order number>: REVIEW',
            and evidenceRefs containing exactly 'order:<order number>'. Preserve the supplied order number.
            """;
        const string schema = """
            {"type":"object","additionalProperties":false,"properties":{"status":{"type":"string","enum":["Completed"]},"reason":{"type":"string"},"evidenceRefs":{"type":"array","items":{"type":"string"}}},"required":["status","reason","evidenceRefs"]}
            """;
        Assert.False(string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("OPENAI_API_KEY")));
        var proof = Environment.GetEnvironmentVariable("CANDOITALL_LIVE_PROOF_DIRECTORY");
        Assert.False(string.IsNullOrWhiteSpace(proof));
        Directory.CreateDirectory(proof);
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        var token = deadline.Token;
        await using var environment = CanDoItAllTestEnvironment.Create("synthetic-purchase-intake");
        var profile = environment.CreatePostgreSqlProfile("primary");
        var pack = WritePack(environment.RootPath, "Purchase intake", "Classify synthetic purchase order PO-DEMO-102 for 18000 USD.");
        await using var app = await TestApplication.CreateAsync(new() {
            TestEnvironment = environment, ActiveProfile = profile,
            ConfigureServices = services => services.Replace(ServiceDescriptor.Singleton(new ProcessTemplatePackLoader(pack)))
        });
        await using var setup = app.Services.CreateAsyncScope();
        var services = setup.ServiceProvider;
        var library = services.GetRequiredService<IWorkflowComponentLibraryService>();
        var provider = (await library.ListProviderOptionsAsync(token)).First(item =>
            item.Kind == ProviderKind.OpenAi && item.Transport == ProviderTransportKind.Responses && item.IsEnabled && !item.IsSourceManaged);
        var shape = new WorkflowValueShape(WorkflowValueShapeKind.Json, schema, "Purchase routing result");
        var component = await library.SaveComponentAsync(new(null, "Purchase order classifier", provider.ProviderProfileId, model,
            WorkflowModality.Text, new(null, maxOutputTokens, true, schema), instructions, WorkflowValueShape.Text, shape, AgentPermissionsPolicy.Default), token);
        var classify = new WorkflowNode(new("classify"), WorkflowNodeKind.LlmCall, "Classify order", [],
            new(component.Id, null, null, null, instructions, component.InputShape, component.ResultShape));
        var end = Node("end", WorkflowNodeKind.End);
        var graph = new WorkflowGraph(new("start"), [Node("start", WorkflowNodeKind.Start), classify,
            end with { Settings = end.Settings with { InputShape = shape } }], [Edge("start", "classify"), Edge("classify", "end")]);
        var definition = await services.GetRequiredService<IWorkflowCatalogService>().SaveDefinitionAsync(new(null, null,
            "Purchase order review", "Route a synthetic order by its amount.", WorkflowLifecycleStatus.Active, graph,
            new(WorkflowRuntimeBackendKind.InProcess, true, false, false, false)), token);
        var origin = new WorkflowLaunchOrigin.Api(new(WorkflowLaunchActorKind.User, "intake-operator"), new("synthetic-purchase")) {
            AuthorizationScope = WorkspaceScopeDescriptor.Organization(services.GetRequiredService<ICanonicalRuntimeDatabase>().Profile.Profile.Id.ToString("N")),
            AuthorizationPolicyFingerprint = WorkflowExternalResponseAuthorizationPolicy.CurrentFingerprint
        };
        var direct = await services.GetRequiredService<IWorkflowLaunchService>().LaunchAsync(new(
            new WorkflowDefinitionSelection.ExactSavedVersion(definition.Id, definition.VersionId), WorkflowLaunchMode.Production, origin,
            """{"order":"PO-DEMO-101","amountUsd":2400}""", WorkflowLaunchCompletionPolicy.WaitForStopped,
            new WorkflowLaunchIdempotency.CallerSupplied(new("direct-purchase-intake"))), token);
        Assert.True(direct.Run.State == WorkflowRunState.Completed, direct.Run.Summary);
        var project = Guid.NewGuid();
        Assert.True((await services.GetRequiredService<ProjectsService>().CreateAsync(project, new() { Name = "Synthetic purchasing" })).IsSuccess);
        var authority = await services.GetRequiredService<IProcessLaunchOperatorAuthoritySource>().CaptureLocalAsync(project, ProcessLaunchOperatorSurface.UserInterface);
        var launched = await services.GetRequiredService<ProcessLaunchApplicationService>().LaunchAsync(new(DefinitionKey, null, null, project, null,
            "intake-operator", new Dictionary<string, string>(), true, false) {
            Authority = authority, ProjectAdmission = authority.ProjectAdmission, CallerIntentId = new(Guid.NewGuid()),
            ExecutorOverrides = [new(StepKey, RoleKey, ProcessLaunchExecutorKinds.Workflow, definition.Id.Value.ToString("D"),
                definition.Name, "Classify the purchase order") { WorkflowBinding = new(new(definition.Id.Value), new(definition.VersionId.Value)) }]
        }, token);
        Assert.NotNull(launched.RunId);
        await services.GetRequiredService<ProcessRuntimeDispatchApplicationService>().ExecuteReadyAsync(launched.RunId.Value, "intake-operator", token);

        await using var read = app.Services.CreateAsyncScope();
        var runtime = read.ServiceProvider.GetRequiredService<IWorkflowRuntimeManager>();
        var runs = await runtime.ListRunsAsync(definition.Id, token);
        Assert.Equal(2, runs.Count);
        var child = Assert.Single(runs, run => run.RunId != direct.Run.RunId);
        Assert.Equal(launched.RunId.Value.Value, Assert.IsType<WorkflowLaunchOrigin.ProcessDispatchAssignment>(child.Origin).Dispatch.ProcessRun.Value);
        var state = await read.ServiceProvider.GetRequiredService<IProcessRuntimeStateStore>().LoadAsync(launched.RunId.Value, token);
        Assert.NotNull(state);
        Assert.Equal(ProcessRuntimeStatus.Completed, state.Status);
        Assert.Equal("PO-DEMO-102: REVIEW", Assert.Single(state.AppliedResults).UserSafeSummary);
        var usages = await read.ServiceProvider.GetRequiredService<IWorkflowUsageObservationStore>().ListAsync(new() {
            WorkflowId = definition.Id, NodeId = classify.Id
        }, token);
        Assert.Equal(2, usages.Count);
        foreach (var run in runs) {
            Assert.True(run.State == WorkflowRunState.Completed, run.Summary);
            Assert.Equal(definition.VersionId, run.VersionId);
            var fact = Assert.Single(usages, usage => usage.RunId == run.RunId);
            Assert.Equal(model, fact.Model);
            Assert.True(fact.InputTokens > 0);
            Assert.InRange(fact.OutputTokens, 1, maxOutputTokens);
            var completed = Assert.Single(await runtime.ListEventsAsync(run.RunId, token),
                item => item.Kind == WorkflowEventKind.ExecutorCompleted && item.NodeId == classify.Id);
            var envelope = JsonSerializer.Deserialize<WorkflowEventPayloadEnvelope>(completed.PayloadJson, JsonSerializerOptions.Web)!;
            var outcome = JsonSerializer.Deserialize<ProcessStepOutcomeResult>(envelope.InlineJson, AgentOutputJson.SerializerOptions)!;
            var order = run.RunId == direct.Run.RunId ? "PO-DEMO-101" : "PO-DEMO-102";
            Assert.Equal(run.RunId == direct.Run.RunId ? "PO-DEMO-101: STANDARD" : "PO-DEMO-102: REVIEW", outcome.Reason);
            Assert.Equal("order:" + order, Assert.Single(outcome.EvidenceRefs));
            output.WriteLine($"Order {order}, input {fact.InputTokens}, output {fact.OutputTokens}, cost USD {fact.CostUsd} ({fact.PricingStatus}).");
        }
        await File.WriteAllTextAsync(Path.Combine(proof, "purchase-intake.json"), JsonSerializer.Serialize(new {
            Definition = definition.Id.Value, Version = definition.VersionId.Value, DirectRun = direct.Run.RunId.Value,
            ProcessRun = launched.RunId.Value.Value, ProcessChild = child.RunId.Value, DirectDecision = "STANDARD", ProcessDecision = "REVIEW",
            Usage = usages.Select(fact => new { Run = fact.RunId?.Value, fact.Model, fact.InputTokens, fact.OutputTokens, fact.CostUsd,
                PricingStatus = fact.PricingStatus.ToString() })
        }, JsonSerializerOptions.Web), token);
    }
}
