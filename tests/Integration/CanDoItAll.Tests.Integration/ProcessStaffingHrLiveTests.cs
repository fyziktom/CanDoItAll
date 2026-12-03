using System.Text.Json;
using System.Text.Json.Nodes;
using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Processes.Abstractions;
using CanDoItAll.Processes.Application;
using CanDoItAll.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using Xunit.Abstractions;

namespace CanDoItAll.Tests.Integration.Processes;

public sealed class ProcessStaffingHrLiveTests(ITestOutputHelper output) {
    [LiveProviderFact]
    [Trait("Category", "LiveProcess")]
    public async Task Managed_HR_reviews_ready_and_blocked_candidates_with_one_bounded_provider_run() {
        const string model = OpenAiModelIds.Gpt6Luna;
        const int maxOutputTokens = 480;
        Assert.False(string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("OPENAI_API_KEY")));
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        var token = deadline.Token;
        await using var environment = CanDoItAllTestEnvironment.Create("process-staffing-hr");
        var profile = environment.CreatePostgreSqlProfile("primary");
        await using var app = await TestApplication.CreateAsync(new() { TestEnvironment = environment, ActiveProfile = profile });
        await using var scope = app.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var workspace = services.GetRequiredService<IAgentFrameworkWorkspaceService>();
        var editor = await workspace.GetAgentEditorAsync(HrAgentIdentity.AgentId, token);
        var provider = (await workspace.ListProvidersAsync(token)).First(item => item.Kind == ProviderKind.OpenAi &&
            item.Transport == ProviderTransportKind.Responses && item.IsEnabled && !item.IsSourceManaged);
        editor.ProviderProfileId = provider.Id;
        editor.Model = model;
        var configuration = JsonNode.Parse(editor.ConfigurationJson)!.AsObject();
        configuration[AgentProviderModelParameterPolicy.ModelParametersConfigurationPropertyName] = new JsonObject {
            [AgentProviderModelParameterPolicy.MaxOutputTokensConfigurationPropertyName] = maxOutputTokens
        };
        editor.ConfigurationJson = configuration.ToJsonString();
        editor.ThinkingEffortOverride = AgentReasoningEffortLevel.Low;
        editor.IsThinkingEffortOverrideEdited = true;
        await workspace.SaveAgentAsync(editor, token);
        var current = await workspace.GetAgentEditorAsync(HrAgentIdentity.AgentId, token);
        Assert.Equal(model, current.Model);
        Assert.Equal(provider.Id, current.ProviderProfileId);
        Assert.Equal(maxOutputTokens, JsonNode.Parse(current.ConfigurationJson)![
            AgentProviderModelParameterPolicy.ModelParametersConfigurationPropertyName]![AgentProviderModelParameterPolicy.MaxOutputTokensConfigurationPropertyName]!.GetValue<int>());
        var ready = Guid.NewGuid();
        var blocked = Guid.NewGuid();
        var step = new ProcessLaunchStepView(new(Guid.NewGuid()), "publish", "Publish the release notes", "publisher", ProcessLaunchExecutorKinds.Agent,
            ready.ToString("D"), "Release publisher", false, null, null) {
            RoleDisplayName = "Release publisher",
            StaffingCandidates = [
                new(ready, "Release publisher", true, 90, "Matching publishing role", []) { Skills = ["release-notes"], Tools = ["workspace-write-files"], FolderAccess = ProcessStaffingFolderAccess.Write },
                new(blocked, "Release editor", false, 98, "Matching publishing role", [
                    new(ProcessLaunchReadinessSeverity.Error, "process.launch.folder_access_unavailable", "The candidate cannot write to the delivery folder.", "publish", "publisher")
                ]) { Skills = ["release-notes"], FolderAccess = ProcessStaffingFolderAccess.Unavailable }
            ]
        };
        var plan = new ProcessLaunchPlanView(ProcessInstancePlanId.New(), ProcessDefinitionId.New(), ProcessDefinitionVersionId.New(),
            "synthetic-release", "Synthetic release", "", null, "synthetic", [step], []);
        var review = await services.GetRequiredService<IProcessStaffingHrReviewer>().ReviewAsync(plan, token);
        Assert.Equal(HrAgentIdentity.AgentId, review.ReviewerAgentId);
        var choice = Assert.Single(review.Recommendations);
        Assert.Equal(ready, choice.AgentId);
        Assert.False(string.IsNullOrWhiteSpace(choice.Rationale));
        var detail = await workspace.GetExecutionRunDetailAsync(review.ExecutionRunId, token);
        Assert.Equal(review.ReviewerAgentId, detail.Run.AgentId);
        Assert.Equal("process-staffing-review", detail.Run.SourceKind);
        Assert.Equal(ExecutionState.Completed, detail.Run.State);
        Assert.Empty(detail.ToolReceipts);
        var metric = Assert.Single(detail.Metrics);
        output.WriteLine(JsonSerializer.Serialize(new { review.ExecutionRunId, review.ReviewerAgentId, metric.Model,
            metric.InputTokens, metric.OutputTokens, metric.CostUsd, ReadyCandidateChosen = ready == choice.AgentId }));
        Assert.Equal(model, metric.Model);
        Assert.True(metric.InputTokens > 0);
        Assert.InRange(metric.OutputTokens, 1, maxOutputTokens);
    }
}
