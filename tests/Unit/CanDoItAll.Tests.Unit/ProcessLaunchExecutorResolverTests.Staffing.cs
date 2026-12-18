using System.Text.Json;
using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Infrastructure.Storage;
using CanDoItAll.Modules.Processes;
using CanDoItAll.Processes.Application;
using CanDoItAll.Processes.Runtime;
using CanDoItAll.Tests.Support;
using Microsoft.AspNetCore.DataProtection;

namespace CanDoItAll.Tests.Unit.Processes;

public sealed partial class ProcessLaunchExecutorResolverTests {
    [Fact]
    public async Task Both_selection_and_review_reject_stale_skill_catalog_identity_and_disabled_provider() {
        var providerId = Guid.NewGuid();
        var capability = CreateMcpCatalogCapability("release-review", "") with { Kind = CapabilityKind.Skill };
        var agent = CreateAgent(providerId) with { Capabilities = [CreateCapabilityAssignment(capability)] };
        var stale = agent with { Id = Guid.NewGuid(), Capabilities = [CreateCapabilityAssignment(capability) with { CapabilityId = Guid.NewGuid() }] };
        var disabled = agent with { Id = Guid.NewGuid(), ProviderProfileId = Guid.NewGuid() };
        var directory = new ResolverWorkspaceService([disabled, stale, agent], [CreateProvider(providerId)], [capability]);
        var resolver = CreateResolver(new(directory));
        var definition = CreateDefinition();
        var scope = CreateRequiredWorkspaceToolScope(capability.Key);
        scope.Directives[0].Target.Value = CapabilityKind.Skill.ToString();
        definition.Steps[0].CapabilityScope = scope;
        var request = new ProcessLaunchExecutorResolutionRequest(definition, CreatePlan(), null, new Dictionary<string, string>()) {
            IncludeStaffingCandidates = true
        };
        var result = await resolver.ResolveAsync(request);
        var binding = Assert.Single(result.Bindings);
        Assert.Equal(agent.Id.ToString("D"), binding.ExecutorId);
        var options = result.StaffingCandidatesByStep[binding.StepKey];
        Assert.Equal(agent.Id, options[0].AgentId);
        Assert.Equal(capability.Key, Assert.Single(options[0].Skills));
        Assert.Contains(options, item => item.AgentId == stale.Id && !item.IsReady && item.Findings.Any(finding => finding.Code == "process.launch.required_skill_unavailable"));
        Assert.Contains(options, item => item.AgentId == disabled.Id && !item.IsReady && item.Findings.Any(finding => finding.Code == "process.launch.override_provider_unavailable"));
        var explicitStale = await resolver.ResolveAsync(request with {
            IncludeStaffingCandidates = false,
            ExecutorOverrides = [new(binding.StepKey, binding.RoleKey, binding.ExecutorKind, stale.Id.ToString("D"), stale.Name, "Manual review")]
        });
        Assert.Empty(explicitStale.Bindings);
        Assert.Empty(explicitStale.StaffingCandidatesByStep);
        Assert.Contains(explicitStale.Findings, finding => finding.Code == "process.launch.required_skill_unavailable" && finding.MustBlockLaunch);
    }

    [Fact]
    public async Task Folder_evidence_checks_scope_actual_directory_agent_write_permission_and_host_binding_without_creating_any_files() {
        await using var environment = CanDoItAllTestEnvironment.Create("staffing-folder");
        var root = Directory.CreateDirectory(Path.Combine(environment.RootPath, "delivery"));
        var protection = new EphemeralDataProtectionProvider();
        var registry = new ExternalTargetPathRegistry(protection);
        var factories = new ExternalTargetPathRegistryFactory(protection);
        Assert.True(registry.TryCreateAlias(root.FullName, out var folder));
        var variables = new Dictionary<string, string> {
            [ProcessRuntimeLaunchVariables.ProductRootAlias] = folder,
            [ProcessRuntimeLaunchVariables.ExternalTargetRootBindings] = JsonSerializer.Serialize(registry.ExportBindings([folder]))
        };
        var step = new AgentProcessRoleReadinessRequest("deliver", "Deliver", "author", "author", "Author",
            [ProcessOperationContractNames.MutateProductTarget], ProcessOperationContractNames.ExternalProductTargetMutable);
        var noTarget = new Dictionary<string, string>();
        Assert.Equal(ProcessStaffingFolderAccess.NotRequested, ProcessStaffingFolderReadiness.Evaluate(step, noTarget, null, factories).Access);
        Assert.Equal(ProcessStaffingFolderAccess.Unavailable, ProcessStaffingFolderReadiness.Evaluate(step with {
            AllowedOperations = [ProcessOperationContractNames.WriteExternalArtifactDestination]
        }, noTarget, null, factories).Access);
        foreach (var variable in ProcessExecutionMetadataBuilder.TrustedExternalTargetVariableNames) {
            Assert.Equal(ProcessStaffingFolderAccess.Unavailable, ProcessStaffingFolderReadiness.Evaluate(step,
                new Dictionary<string, string> { [variable] = root.FullName }, null, factories).Access);
        }
        Assert.Equal(ProcessStaffingFolderAccess.Write, ProcessStaffingFolderReadiness.Evaluate(step, variables, null, factories).Access);
        var readOnly = CreateAgent(Guid.NewGuid()) with {
            ConfigurationJson = AgentWorkspaceToolAccessMetadata.Write("{}", AgentWorkspaceToolAccessProfiles.CreateSettings(AgentWorkspaceToolProfileKind.ReadOnly))
        };
        Assert.Equal(ProcessStaffingFolderAccess.Unavailable, new ProcessStaffingFolderReadiness(ProcessStaffingFolderAccess.Write).ForAgent(readOnly));
        var readCeiling = new ProcessLaunchAgentCeiling(Guid.NewGuid(), readOnly.Id, 1, ProcessLaunchSourceScopeKind.Organization,
            "org", true, true, "1", "fingerprint", [], [], [], [folder], []);
        var denied = ProcessStaffingFolderReadiness.Evaluate(step, variables, readCeiling, factories);
        Assert.Equal(ProcessStaffingFolderAccess.Unavailable, denied.Access);
        Assert.True(denied.RestrictedByLauncher);
        var read = step with { AllowedOperations = [ProcessOperationContractNames.ReadProcessContext], OperationTargetScope = ProcessOperationContractNames.ExternalProductTargetReadOnly };
        Assert.Equal(ProcessStaffingFolderAccess.Read, ProcessStaffingFolderReadiness.Evaluate(read, variables, readCeiling, factories).Access);
        Assert.True(registry.TryCreateAlias(Path.Combine(root.FullName, "new", "reports"), out var child));
        variables[ProcessRuntimeLaunchVariables.OutputRootAlias] = child;
        Assert.Equal(ProcessStaffingFolderAccess.Write, ProcessStaffingFolderReadiness.Evaluate(step, variables, null, factories).Access);
        Assert.Equal(ProcessStaffingFolderAccess.Unavailable, ProcessStaffingFolderReadiness.Evaluate(read, variables, null, factories).Access);
        variables.Remove(ProcessRuntimeLaunchVariables.OutputRootAlias);
        var unbound = ProcessStaffingFolderReadiness.Evaluate(step, variables, null, new ExternalTargetPathRegistryFactory());
        Assert.Equal(ProcessStaffingFolderAccess.Unavailable, unbound.Access);
        Assert.False(unbound.RestrictedByLauncher);
        Assert.Empty(Directory.EnumerateFileSystemEntries(root.FullName));
        root.Delete();
        Assert.Equal(ProcessStaffingFolderAccess.Unavailable, ProcessStaffingFolderReadiness.Evaluate(step, variables, null, factories).Access);
        await File.WriteAllTextAsync(root.FullName, "existing file");
        Assert.Equal(ProcessStaffingFolderAccess.Unavailable, ProcessStaffingFolderReadiness.Evaluate(step, variables, null, factories).Access);
        Assert.Equal(ProcessStaffingFolderAccess.Unavailable, ProcessStaffingFolderReadiness.Evaluate(read, variables, null, factories).Access);
        Assert.Equal("existing file", await File.ReadAllTextAsync(root.FullName));
    }

    [Theory]
    [InlineData("ready")]
    [InlineData("blocked")]
    [InlineData("unlisted")]
    [InlineData("malformed")]
    public async Task Managed_HR_invocation_returns_provenance_and_refuses_unusable_responses(string selection) {
        var providerId = Guid.NewGuid();
        var hr = CreateAgent(providerId) with { Id = HrAgentIdentity.AgentId, TemplateKey = HrAgentIdentity.TemplateKey,
            Permissions = AgentPermissionsPolicy.Default with { CanObserveOtherAgents = true } };
        var runId = Guid.NewGuid();
        var ready = Guid.NewGuid();
        var blocked = Guid.NewGuid();
        var calls = 0;
        var workspace = new ResolverWorkspaceService([hr], [CreateProvider(providerId)], execute: request => {
            calls++;
            Assert.Equal(hr.Id, request.AgentId);
            Assert.False(request.AutoApprovePendingToolCalls);
            Assert.NotNull(request.StructuredOutput);
            Assert.Contains("release-notes-skill", request.Prompt);
            Assert.Contains("Unavailable", request.Prompt);
            Assert.DoesNotContain("private-candidate-evidence", request.Prompt);
            Assert.False(JsonDocument.Parse(request.Context!.MetadataJson).RootElement.GetProperty(ExecutionInvocationMetadata.RuntimeToolProvidersEnabledMetadataKey).GetBoolean());
            var chosen = selection switch { "ready" => ready, "blocked" => blocked, _ => Guid.NewGuid() };
            var response = selection == "malformed" ? "review omitted" : JsonSerializer.Serialize(new {
                recommendations = new[] { new { stepKey = "publish", agentId = chosen, rationale = "Skill and folder checked." } }
            });
            return new ExecutionRunResult(runId, null, response, null, new(Guid.NewGuid(), hr.Id, null, Now, RunOutcome.Succeeded, "test", "test", 1, 1, 1, 0)) {
                State = ExecutionState.Completed
            };
        });
        var plan = CreatePlan();
        var review = new ProcessLaunchPlanView(plan.Header.PlanId, plan.Definition.DefinitionId, plan.Definition.VersionId, "demo", "Demo", "", null, "", [
            new(StepId, "publish", "Publish", "author", ProcessLaunchExecutorKinds.Agent, ready.ToString("D"), "Author", false, null, null) {
                RequiredRuntimeToolNames = ["/private-candidate-evidence/internal-tool"],
                StaffingCandidates = [new(ready, "Author", true, 10, "Author", []) { FolderAccess = ProcessStaffingFolderAccess.Write, Skills = ["release-notes-skill"] },
                    new(blocked, "Unavailable author", false, 15, "Author", [
                        new(ProcessLaunchReadinessSeverity.Error, "test.folder_access", "Cannot write to /private-candidate-evidence/reports.", "publish", "author")
                    ]) { FolderAccess = ProcessStaffingFolderAccess.Unavailable }]
            }], []);
        var reviewer = new AgentFrameworkProcessStaffingHrReviewer(CreateReferenceDataProvider(workspace), new ProviderProfileService(), workspace);
        if (selection == "ready") {
            var result = await reviewer.ReviewAsync(review);
            Assert.Equal(hr.Id, result.ReviewerAgentId);
            Assert.Equal(runId, result.ExecutionRunId);
            Assert.Equal(ready, Assert.Single(result.Recommendations).AgentId);
        } else {
            await Assert.ThrowsAsync<InvalidOperationException>(() => reviewer.ReviewAsync(review));
        }
        Assert.Equal(1, calls);
    }
}
