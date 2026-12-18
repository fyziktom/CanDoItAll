using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.Workbench.AgentContext;
using CanDoItAll.Modules.Processes;
using static CanDoItAll.Tests.Support.ProductToolPolicyTestRegistration;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.Modules.AgentFramework;
using System.Globalization;
using System.Text.Json;
using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;

namespace CanDoItAll.Tests.Unit.AgentFramework;

public sealed class AgentToolInvocationPolicyTests
{
    [Theory]
    [InlineData("managed-files/project-media/files/be2ebfd7776643f99b2e8051d0b0d99d/foreign.md")]
    [InlineData("./managed-files/project-media/files/be2ebfd7776643f99b2e8051d0b0d99d/foreign.md")]
    public async Task EvaluateAsync_denies_foreign_project_media_for_interactive_project_scope(
        string path)
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateInteractiveProjectContext(
            ToolContractCatalog.WorkspaceReadFile,
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = path
            });

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains("not owned by project", decision.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("managed-files/project-media/files/3324868f66e2478abb8f14f32a5db1e9/current.md")]
    [InlineData("./managed-files/project-media/files/3324868f66e2478abb8f14f32a5db1e9/current.md")]
    [InlineData("managed-files/project-media/files/3324868f-66e2-478a-bb8f-14f32a5db1e9/current.md")]
    public async Task EvaluateAsync_allows_current_project_media_for_interactive_project_scope(
        string path)
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateInteractiveProjectContext(
            ToolContractCatalog.WorkspaceReadFile,
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = path
            });

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Allow, decision.Kind);
    }

    [Theory]
    [InlineData("project-structure-context-brief.md")]
    public async Task EvaluateAsync_denies_ambiguous_shared_project_brief_for_interactive_project_scope(
        string path)
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateInteractiveProjectContext(
            ToolContractCatalog.WorkspaceReadFile,
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = path
            });

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains("not project-owned", decision.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task EvaluateAsync_denies_ambiguous_shared_project_brief_by_native_absolute_path()
    {
        var path = OperatingSystem.IsWindows()
            ? @"C:\Users\test\AppData\Local\CanDoItAll\workspace\project-structure-context-brief.md"
            : "/var/lib/candoitall/workspace/project-structure-context-brief.md";
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateInteractiveProjectContext(
            ToolContractCatalog.WorkspaceReadFile,
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = path
            });

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains("not project-owned", decision.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task EvaluateAsync_denies_broad_workspace_discovery_for_interactive_project_scope()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateInteractiveProjectContext(
            ToolContractCatalog.WorkspaceListFiles,
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = "."
            });

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains("shared workspace root", decision.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task EvaluateAsync_denies_foreign_absolute_workspace_discovery_for_interactive_project_scope()
    {
        var foreignPath = OperatingSystem.IsWindows()
            ? "/var/lib/candoitall/workspace"
            : @"C:\Users\test\AppData\Local\CanDoItAll\workspace";
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateInteractiveProjectContext(
            ToolContractCatalog.WorkspaceListFiles,
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = foreignPath
            });

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains("foreign-host physical path syntax", decision.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task EvaluateAsync_denies_project_media_traversal_for_interactive_project_scope()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateInteractiveProjectContext(
            ToolContractCatalog.WorkspaceReadFile,
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = "managed-files/project-media/files/3324868f66e2478abb8f14f32a5db1e9/../be2ebfd7776643f99b2e8051d0b0d99d/foreign.md"
            });

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains("traversal", decision.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("x/../project-structure-context-brief.md", ToolContractCatalog.WorkspaceReadFile)]
    [InlineData("x/..", ToolContractCatalog.WorkspaceListFiles)]
    public async Task EvaluateAsync_denies_all_relative_traversal_for_project_scope(
        string path,
        string toolName)
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateInteractiveProjectContext(
            toolName,
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = path
            });

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains("traversal", decision.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task EvaluateAsync_denies_non_canonical_embedded_project_media_path()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateInteractiveProjectContext(
            ToolContractCatalog.WorkspaceReadFile,
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = "stale-copy/managed-files/project-media/files/3324868f66e2478abb8f14f32a5db1e9/brief.md"
            });

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains("non-canonical", decision.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task EvaluateAsync_denies_foreign_project_media_for_governed_project_scope_without_external_aliases()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            ToolContractCatalog.WorkspaceReadFile,
            ToolInvocationClassification.Read,
            isKnownTool: true,
            autoApprovalAllowed: false,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = "managed-files/project-media/files/be2ebfd7776643f99b2e8051d0b0d99d/foreign.md"
            },
            contextWorkspaceScopeKind: WorkspaceScopeKind.Project.ToString(),
            contextWorkspaceScopeKey: "3324868f-66e2-478a-bb8f-14f32a5db1e9");

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains("not owned by project", decision.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task EvaluateAsync_denies_foreign_project_media_for_workspace_spreadsheet_read()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateInteractiveProjectContext(
            ToolContractCatalog.WorkspaceInspectSpreadsheet,
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = "managed-files/project-media/files/be2ebfd7776643f99b2e8051d0b0d99d/foreign.xlsx"
            });

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains("not owned by project", decision.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task EvaluateAsync_allows_current_project_media_discovery_by_absolute_path()
    {
        var path = OperatingSystem.IsWindows()
            ? @"C:\Users\test\AppData\Local\CanDoItAll\workspace\managed-files\project-media\files\3324868f66e2478abb8f14f32a5db1e9"
            : "/var/lib/candoitall/workspace/managed-files/project-media/files/3324868f66e2478abb8f14f32a5db1e9";
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateInteractiveProjectContext(
            ToolContractCatalog.WorkspaceListFiles,
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = path
            });

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Allow, decision.Kind);
    }

    [Fact]
    public async Task EvaluateAsync_does_not_treat_unix_backslash_filename_as_project_media_separator()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateInteractiveProjectContext(
            ToolContractCatalog.WorkspaceListFiles,
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = "/var/lib/candoitall/workspace/managed-files\\project-media/files/3324868f66e2478abb8f14f32a5db1e9"
            });

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains("shared workspace root", decision.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task EvaluateAsync_allows_known_read_tool()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            "workspace_read_file",
            ToolInvocationClassification.Read,
            isKnownTool: true,
            autoApprovalAllowed: false,
            approvalWrapperAvailable: false);

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Allow, decision.Kind);
    }

    [Fact]
    public async Task EvaluateAsync_allows_known_framework_skill_loader_as_read_tool()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            AgentToolInvocationPolicyMetadata.LoadSkill,
            AgentToolInvocationPolicyMetadata.Classify(AgentToolInvocationPolicyMetadata.LoadSkill, ProductToolPolicies),
            isKnownTool: true,
            autoApprovalAllowed: false,
            approvalWrapperAvailable: false);

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationClassification.Read, context.Classification);
        Assert.Equal(ToolInvocationDecisionKind.Allow, decision.Kind);
        Assert.False(AgentToolInvocationPolicyMetadata.RequiresApprovalByDefault(AgentToolInvocationPolicyMetadata.LoadSkill, ProductToolPolicies));
    }

    [Fact]
    public async Task EvaluateAsync_allows_known_framework_skill_resource_reader_as_read_tool()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            AgentToolInvocationPolicyMetadata.ReadSkillResource,
            AgentToolInvocationPolicyMetadata.Classify(AgentToolInvocationPolicyMetadata.ReadSkillResource, ProductToolPolicies),
            isKnownTool: true,
            autoApprovalAllowed: false,
            approvalWrapperAvailable: false);

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationClassification.Read, context.Classification);
        Assert.Equal(ToolInvocationDecisionKind.Allow, decision.Kind);
        Assert.False(AgentToolInvocationPolicyMetadata.RequiresApprovalByDefault(AgentToolInvocationPolicyMetadata.ReadSkillResource, ProductToolPolicies));
    }

    [Fact]
    public async Task EvaluateAsync_treats_known_framework_skill_script_runner_as_mutation_tool()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            AgentToolInvocationPolicyMetadata.RunSkillScript,
            AgentToolInvocationPolicyMetadata.Classify(AgentToolInvocationPolicyMetadata.RunSkillScript, ProductToolPolicies),
            isKnownTool: true,
            autoApprovalAllowed: false,
            approvalWrapperAvailable: true,
            approvalWrapperEffectiveForProvider: true);

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationClassification.Mutation, context.Classification);
        Assert.Equal(ToolInvocationDecisionKind.RequireApproval, decision.Kind);
        Assert.True(AgentToolInvocationPolicyMetadata.RequiresApprovalByDefault(AgentToolInvocationPolicyMetadata.RunSkillScript, ProductToolPolicies));
        Assert.True(AgentToolInvocationPolicyMetadata.IsMutationTool(AgentToolInvocationPolicyMetadata.RunSkillScript, ProductToolPolicies));
    }

    [Fact]
    public async Task EvaluateAsync_requires_wrapper_approval_for_mutation_without_auto_approval()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            "workspace_write_file",
            ToolInvocationClassification.Mutation,
            isKnownTool: true,
            autoApprovalAllowed: false,
            approvalWrapperAvailable: true,
            approvalWrapperEffectiveForProvider: true);

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.RequireApproval, decision.Kind);
        Assert.True(context.HasEffectiveApprovalPath);
        Assert.Contains("approval path", decision.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task EvaluateAsync_requires_approval_but_marks_missing_effective_path()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            "workspace_write_file",
            ToolInvocationClassification.Mutation,
            isKnownTool: true,
            autoApprovalAllowed: false,
            approvalWrapperAvailable: false);

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.RequireApproval, decision.Kind);
        Assert.False(context.HasEffectiveApprovalPath);
        Assert.Contains("no effective approval path", decision.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task EvaluateAsync_denies_unknown_tool_even_when_read_like()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            "unknown_tool",
            ToolInvocationClassification.Read,
            isKnownTool: false,
            autoApprovalAllowed: false,
            approvalWrapperAvailable: false);

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains("not part of the composed capability set", decision.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EvaluateAsync_denies_known_tool_when_policy_classification_is_missing()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            "processes_unregistered_mutation",
            ToolInvocationClassification.Unknown,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false);

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains("no registered invocation policy classification", decision.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EvaluateAsync_denies_ungrounded_external_target_path_for_governed_process_run()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            "workspace_read_file",
            ToolInvocationClassification.Read,
            isKnownTool: true,
            autoApprovalAllowed: false,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = "external-target/C/programovani/csharp/LegacyWeatherLog/scope_boundary_packet.md"
            },
            allowedExternalTargetAliases: ["external-target/C/programovani/dotnet/PocketMeetingCostPlanner"]);

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains("current run", decision.Reason, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Current-run writable product root is 'external-target/C/programovani/dotnet/PocketMeetingCostPlanner'", decision.Reason, StringComparison.Ordinal);
        Assert.Contains("Abandon the denied external-target path", decision.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EvaluateAsync_denies_ungrounded_external_target_in_script_arguments()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        KeyValuePair<string, object?>[] rawArguments =
        [
            new("path", "artifacts/process-runs/process-run-001/helpers/read.ps1"),
            new("arguments", new[]
            {
                "--input=external-target/C/programovani/csharp/LegacyWeatherLog/secrets.json",
                "--mode=validate"
            })
        ];
        var pathArguments = ToolInvocationPathArgumentResolver.Resolve(
            AgentToolInvocationPolicyMetadata.WorkspacePowerShellRunScript,
            rawArguments);
        var context = CreateContext(
            AgentToolInvocationPolicyMetadata.WorkspacePowerShellRunScript,
            ToolInvocationClassification.Mutation,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = "artifacts/process-runs/process-run-001/helpers/read.ps1"
            },
            pathArguments: pathArguments,
            allowedExternalTargetAliases: ["external-target/C/programovani/dotnet/PocketMeetingCostPlanner"],
            processAllowsProductMutation: false,
            scriptSideEffectManifestJson: CreateSideEffectManifest(GovernedScriptSideEffectMode.NoMutation),
            inspectedScriptContent: "Get-Content -LiteralPath $args[0]");

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains("outside the current run boundary", decision.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Ambiguous_external_root_denial_does_not_redirect_the_agent_to_the_first_folder() {
        var context = CreateContext(
            "workspace_read_file", ToolInvocationClassification.Read,
            isKnownTool: true, autoApprovalAllowed: false, approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string> { ["path"] = "external-target/C/other/File.cs" },
            allowedExternalTargetAliases: ["external-target/C/default", "external-target/C/requested"]);
        var decision = await new DefaultAgentToolInvocationPolicy().EvaluateAsync(context, CancellationToken.None);
        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains("ask for clarification", decision.Reason, StringComparison.Ordinal);
        Assert.DoesNotContain("Current-run writable product root is", decision.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EvaluateAsync_denial_guidance_prefers_writable_product_root_over_read_only_aliases()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        const string productRoot = "external-target/C/programovani/dotnet-demo/output/run/product";
        const string backupRoot = "external-target/C/programovani/dotnet-demo/output/run/project-structure-backup";
        var context = CreateContext(
            "workspace_read_file",
            ToolInvocationClassification.Read,
            isKnownTool: true,
            autoApprovalAllowed: false,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = "external-target/C/programovani/dotnet-demo/output/old-run/product/App.razor"
            },
            allowedExternalTargetAliases: [productRoot],
            readOnlyExternalTargetAliases: [backupRoot]);

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains($"Current-run writable product root is '{productRoot}'", decision.Reason, StringComparison.Ordinal);
        Assert.DoesNotContain($"Current-run writable product root is '{backupRoot}'", decision.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EvaluateAsync_allows_grounded_external_target_child_path_for_governed_process_run()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            "workspace_read_file",
            ToolInvocationClassification.Read,
            isKnownTool: true,
            autoApprovalAllowed: false,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = "external-target/C/programovani/dotnet/PocketMeetingCostPlanner/src/App.razor"
            },
            allowedExternalTargetAliases: ["external-target/C/programovani/dotnet/PocketMeetingCostPlanner"]);

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Allow, decision.Kind);
    }

    [Fact]
    public async Task EvaluateAsync_denies_unscoped_managed_project_media_file_for_governed_external_target_run()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            "workspace_read_file",
            ToolInvocationClassification.Read,
            isKnownTool: true,
            autoApprovalAllowed: false,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = "managed-files/project-media/files/3324868f66e2478abb8f14f32a5db1e9/office365-category-email-summary.md"
            },
            allowedExternalTargetAliases: ["external-target/C/programovani/dotnet/calculator-output"]);

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains("outside current-run evidence folders", decision.Reason, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("grounded external-target alias", decision.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(ToolContractCatalog.WorkspaceStatPath)]
    [InlineData(ToolContractCatalog.WorkspaceReadFile)]
    public async Task EvaluateAsync_allows_managed_project_media_file_read_with_project_structure_right_for_governed_external_target_run(
        string toolName)
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            toolName,
            AgentToolInvocationPolicyMetadata.Classify(toolName, ProductToolPolicies),
            isKnownTool: true,
            autoApprovalAllowed: false,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = "managed-files/project-media/files/3324868f66e2478abb8f14f32a5db1e9/source-brief.md"
            },
            allowedExternalTargetAliases: ["external-target/C/programovani/dotnet/calculator-output"],
            processStepAllowedOperations:
            [
                ProcessOperationContractNames.ReadProcessContext,
                ProcessOperationContractNames.ReadProjectStructure
            ],
            processStepTargetScope: ProcessOperationContractNames.ExternalProductTargetReadOnly,
            contextWorkspaceScopeKind: "Project",
            contextWorkspaceScopeKey: "3324868f-66e2-478a-bb8f-14f32a5db1e9");

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Allow, decision.Kind);
    }

    [Fact]
    public async Task EvaluateAsync_denies_managed_project_media_file_from_different_project_for_governed_external_target_run()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            ToolContractCatalog.WorkspaceReadFile,
            ToolInvocationClassification.Read,
            isKnownTool: true,
            autoApprovalAllowed: false,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = "managed-files/project-media/files/ee266fad590440ff9b30d96804aadcb2/office365-category-email-summary.md"
            },
            allowedExternalTargetAliases: ["external-target/C/programovani/dotnet/calculator-output"],
            processStepAllowedOperations:
            [
                ProcessOperationContractNames.ReadProcessContext,
                ProcessOperationContractNames.ReadProjectStructure
            ],
            processStepTargetScope: ProcessOperationContractNames.ExternalProductTargetReadOnly,
            contextWorkspaceScopeKind: "Project",
            contextWorkspaceScopeKey: "3324868f-66e2-478a-bb8f-14f32a5db1e9");

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains("not owned by project", decision.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(ToolContractCatalog.WorkspaceStatPath)]
    [InlineData(ToolContractCatalog.WorkspaceReadFile)]
    [InlineData(ToolContractCatalog.WorkspaceInspectImage)]
    [InlineData(ToolContractCatalog.WorkspaceAnalyzeImage)]
    public async Task EvaluateAsync_allows_managed_project_media_image_read_for_governed_external_target_run(
        string toolName)
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            toolName,
            AgentToolInvocationPolicyMetadata.Classify(toolName, ProductToolPolicies),
            isKnownTool: true,
            autoApprovalAllowed: false,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = "managed-files/project-media/images/3324868f66e2478abb8f14f32a5db1e9/ui-proposal.png"
            },
            allowedExternalTargetAliases: ["external-target/C/programovani/dotnet/calculator-output"],
            processStepAllowedOperations:
            [
                ProcessOperationContractNames.ReadProcessContext,
                ProcessOperationContractNames.ReadProjectStructure
            ],
            processStepTargetScope: ProcessOperationContractNames.ExternalProductTargetReadOnly,
            contextWorkspaceScopeKind: "Project",
            contextWorkspaceScopeKey: "3324868f-66e2-478a-bb8f-14f32a5db1e9");

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Allow, decision.Kind);
    }

    [Fact]
    public async Task EvaluateAsync_denies_managed_project_media_image_analysis_without_project_or_runtime_proof_right()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            ToolContractCatalog.WorkspaceAnalyzeImage,
            ToolInvocationClassification.Read,
            isKnownTool: true,
            autoApprovalAllowed: false,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = "managed-files/project-media/images/3324868f66e2478abb8f14f32a5db1e9/ui-proposal.png"
            },
            allowedExternalTargetAliases: ["external-target/C/programovani/dotnet/calculator-output"],
            processStepAllowedOperations:
            [
                ProcessOperationContractNames.ReadProcessContext
            ],
            processStepTargetScope: ProcessOperationContractNames.ExternalProductTargetReadOnly);

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains(ProcessOperationContractNames.ReadProjectStructure, decision.Reason, StringComparison.Ordinal);
        Assert.Contains(ProcessOperationContractNames.CaptureRuntimeProof, decision.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EvaluateAsync_allows_analyze_image_for_typed_scalar_path()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        const string imagePath =
            "managed-files/project-media/images/3324868f66e2478abb8f14f32a5db1e9/ui-proposal.png";
        KeyValuePair<string, object?>[] rawArguments =
        [
            new("path", imagePath)
        ];
        var redactedArguments = AgentToolInvocationPolicyMetadata.RedactArguments(
            ToolContractCatalog.WorkspaceAnalyzeImage,
            rawArguments, ProductToolPolicies);
        var pathArguments = ToolInvocationPathArgumentResolver.Resolve(rawArguments);
        var context = CreateContext(
            ToolContractCatalog.WorkspaceAnalyzeImage,
            AgentToolInvocationPolicyMetadata.Classify(ToolContractCatalog.WorkspaceAnalyzeImage, ProductToolPolicies),
            isKnownTool: true,
            autoApprovalAllowed: false,
            approvalWrapperAvailable: false,
            arguments: redactedArguments,
            pathArguments: pathArguments,
            allowedExternalTargetAliases: ["external-target/C/programovani/dotnet/calculator-output"],
            processStepAllowedOperations:
            [
                ProcessOperationContractNames.CaptureRuntimeProof,
                ProcessOperationContractNames.ReadProjectStructure
            ],
            processStepTargetScope: ProcessOperationContractNames.ExternalProductTargetReadOnly,
            contextWorkspaceScopeKind: "Project",
            contextWorkspaceScopeKey: "3324868f-66e2-478a-bb8f-14f32a5db1e9");

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        var pathArgument = Assert.Single(pathArguments.Values);
        Assert.Equal(imagePath, pathArgument.Value);
        Assert.Equal(ToolInvocationDecisionKind.Allow, decision.Kind);
    }

    [Fact]
    public async Task EvaluateAsync_does_not_treat_max_files_as_a_path_for_governed_hash()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        const string productPath = "external-target/C/programovani/dotnet/calculator-output";
        KeyValuePair<string, object?>[] rawArguments =
        [
            new("path", productPath),
            new("maxFiles", 200)
        ];
        var redactedArguments = AgentToolInvocationPolicyMetadata.RedactArguments(
            ToolContractCatalog.WorkspaceHashPath,
            rawArguments, ProductToolPolicies);
        var pathArguments = ToolInvocationPathArgumentResolver.Resolve(rawArguments);
        var context = CreateContext(
            ToolContractCatalog.WorkspaceHashPath,
            AgentToolInvocationPolicyMetadata.Classify(ToolContractCatalog.WorkspaceHashPath, ProductToolPolicies),
            isKnownTool: true,
            autoApprovalAllowed: false,
            approvalWrapperAvailable: false,
            arguments: redactedArguments,
            pathArguments: pathArguments,
            allowedExternalTargetAliases: [productPath],
            processStepAllowedOperations: [ProcessOperationContractNames.ReadProcessContext],
            processStepTargetScope: ProcessOperationContractNames.ExternalProductTargetReadOnly);

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        var pathArgument = Assert.Single(pathArguments.Values);
        Assert.Equal("path", pathArgument.Name);
        Assert.True(pathArguments.IsComplete);
        Assert.Equal(ToolInvocationDecisionKind.Allow, decision.Kind);
    }

    [Fact]
    public async Task EvaluateAsync_does_not_treat_target_framework_as_a_path_for_governed_dotnet_new()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        const string productPath = "external-target/C/workspace/AllowedProduct";
        KeyValuePair<string, object?>[] rawArguments =
        [
            new("parentDirectory", $"{productPath}/modules"),
            new("name", "CreatedProduct"),
            new("template", "console"),
            new("targetFramework", "net10.0")
        ];
        var redactedArguments = AgentToolInvocationPolicyMetadata.RedactArguments(
            ToolContractCatalog.WorkspaceDotNetNew,
            rawArguments, ProductToolPolicies);
        var pathArguments = ToolInvocationPathArgumentResolver.Resolve(rawArguments);
        var context = CreateContext(
            ToolContractCatalog.WorkspaceDotNetNew,
            AgentToolInvocationPolicyMetadata.Classify(ToolContractCatalog.WorkspaceDotNetNew, ProductToolPolicies),
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            arguments: redactedArguments,
            pathArguments: pathArguments,
            allowedExternalTargetAliases: [productPath],
            processStepAllowedOperations: [ProcessOperationContractNames.MutateProductTarget],
            processStepTargetScope: ProcessOperationContractNames.ExternalProductTargetMutable);

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        var pathArgument = Assert.Single(pathArguments.Values);
        Assert.Equal("parentDirectory", pathArgument.Name);
        Assert.True(pathArguments.IsComplete);
        Assert.Equal(ToolInvocationDecisionKind.Allow, decision.Kind);
    }

    [Fact]
    public void Path_argument_resolver_rejects_scalar_values_for_exact_plural_names()
    {
        const string path = "external-target/C/workspace/Product/file.txt";
        using var jsonString = JsonDocument.Parse($"\"{path}\"");
        object?[] scalarValues =
        [
            path,
            jsonString.RootElement.Clone()
        ];

        foreach (var scalarValue in scalarValues)
        {
            var result = ToolInvocationPathArgumentResolver.Resolve(
            [
                new("files", scalarValue)
            ]);

            Assert.False(result.IsComplete);
            Assert.Empty(result.Values);
            Assert.Equal(["files"], result.UnsupportedArgumentNames);
        }
    }

    [Fact]
    public void Path_argument_resolver_rejects_collection_values_for_singular_names()
    {
        const string path = "external-target/C/workspace/Product/file.txt";
        using var jsonArray = JsonDocument.Parse($"[\"{path}\"]");
        object?[] collectionValues =
        [
            new[] { path },
            jsonArray.RootElement.Clone()
        ];

        foreach (var collectionValue in collectionValues)
        {
            var result = ToolInvocationPathArgumentResolver.Resolve(
            [
                new("path", collectionValue)
            ]);

            Assert.False(result.IsComplete);
            Assert.Empty(result.Values);
            Assert.Equal(["path"], result.UnsupportedArgumentNames);
        }
    }

    [Fact]
    public void Path_argument_resolver_extracts_only_script_argument_path_candidates()
    {
        var result = ToolInvocationPathArgumentResolver.Resolve(
            AgentToolInvocationPolicyMetadata.WorkspacePowerShellRunScript,
            [
                new("arguments", new[]
                {
                    "-StepKey",
                    "qa-validation",
                    "--input=external-target/C/workspace/Product/request.json",
                    "https://example.test/status",
                    "./inputs/local-request.json",
                    "--mode=validate"
                })
            ]);

        Assert.True(result.IsComplete);
        Assert.Collection(
            result.Values,
            value =>
            {
                Assert.Equal("arguments", value.Name);
                Assert.Equal("external-target/C/workspace/Product/request.json", value.Value);
                Assert.Equal(2, value.ElementIndex);
            },
            value =>
            {
                Assert.Equal("arguments", value.Name);
                Assert.Equal("./inputs/local-request.json", value.Value);
                Assert.Equal(4, value.ElementIndex);
            });
    }

    [Fact]
    public void Path_argument_resolver_ignores_non_path_script_arguments_without_marking_incomplete()
    {
        using var arguments = JsonDocument.Parse(
            """["-StepKey","qa-validation","--mode=validate","https://example.test/status"]""");

        var result = ToolInvocationPathArgumentResolver.Resolve(
            AgentToolInvocationPolicyMetadata.WorkspacePowerShellRunScript,
            [
                new("arguments", arguments.RootElement.Clone())
            ]);

        Assert.True(result.IsComplete);
        Assert.Empty(result.Values);
    }

    [Fact]
    public void Path_argument_resolver_does_not_interpret_non_script_arguments_collection()
    {
        var result = ToolInvocationPathArgumentResolver.Resolve(
            ToolContractCatalog.WorkspaceReadFile,
            [
                new("arguments", new[]
                {
                    "external-target/C/workspace/Product/request.json"
                })
            ]);

        Assert.True(result.IsComplete);
        Assert.Empty(result.Values);
    }

    [Fact]
    public void Path_argument_resolver_ignores_slash_only_script_literals()
    {
        var result = ToolInvocationPathArgumentResolver.Resolve(
            AgentToolInvocationPolicyMetadata.WorkspacePythonRunFile,
            [
                new("arguments", new[]
                {
                    "--content-type=application/json",
                    "--payload={\"route\":\"api/v1/items\"}",
                    "--regex=^api/v[0-9]+$",
                    "--route=api/v1/items"
                })
            ]);

        Assert.True(result.IsComplete);
        Assert.Empty(result.Values);
    }

    [Fact]
    public void Path_argument_resolver_supports_path_named_and_attached_script_options()
    {
        var result = ToolInvocationPathArgumentResolver.Resolve(
            AgentToolInvocationPolicyMetadata.WorkspacePowerShellRunScript,
            [
                new("arguments", new[]
                {
                    "--input=inputs/request.json",
                    @"-Path:C:\outside\request.json",
                    @"-i..\secret.json",
                    "-Endpoint:https://example.test/api/v1/items"
                })
            ]);

        Assert.True(result.IsComplete);
        Assert.Collection(
            result.Values,
            value => Assert.Equal("inputs/request.json", value.Value),
            value => Assert.Equal(@"C:\outside\request.json", value.Value),
            value => Assert.Equal(@"..\secret.json", value.Value));
    }

    [Fact]
    public async Task EvaluateAsync_allows_analyze_images_for_matching_project_media_and_current_run_artifact_from_typed_paths()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var currentRunId = Guid.Parse("2a4b7a65-93fe-42b9-b613-14b87b669f76");
        string[] paths =
        [
            "managed-files/project-media/images/3324868f66e2478abb8f14f32a5db1e9/ui-proposal.png",
            $"artifacts/process-runs/{currentRunId:D}/screenshots/runtime-proof-with-a-descriptive-file-name.png"
        ];
        KeyValuePair<string, object?>[] rawArguments =
        [
            new("paths", paths)
        ];
        var redactedArguments = AgentToolInvocationPolicyMetadata.RedactArguments(
            ToolContractCatalog.WorkspaceAnalyzeImages,
            rawArguments, ProductToolPolicies);
        var pathArguments = ToolInvocationPathArgumentResolver.Resolve(rawArguments);
        var context = CreateContext(
            ToolContractCatalog.WorkspaceAnalyzeImages,
            AgentToolInvocationPolicyMetadata.Classify(ToolContractCatalog.WorkspaceAnalyzeImages, ProductToolPolicies),
            isKnownTool: true,
            autoApprovalAllowed: false,
            approvalWrapperAvailable: false,
            arguments: redactedArguments,
            pathArguments: pathArguments,
            allowedExternalTargetAliases: ["external-target/C/programovani/dotnet/calculator-output"],
            processStepAllowedOperations:
            [
                ProcessOperationContractNames.CaptureRuntimeProof,
                ProcessOperationContractNames.ReadProjectStructure
            ],
            processStepTargetScope: ProcessOperationContractNames.ExternalProductTargetReadOnly,
            processRunId: currentRunId.ToString("D"),
            contextWorkspaceScopeKind: "Project",
            contextWorkspaceScopeKey: "3324868f-66e2-478a-bb8f-14f32a5db1e9");

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.True(JsonSerializer.Serialize(paths).Length > 160);
        Assert.Contains("...#", redactedArguments["paths"], StringComparison.Ordinal);
        Assert.Equal(ToolInvocationDecisionKind.Allow, decision.Kind);
    }

    [Fact]
    public async Task EvaluateAsync_denies_analyze_images_when_typed_paths_include_different_project_media()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var currentRunId = Guid.Parse("2a4b7a65-93fe-42b9-b613-14b87b669f76");
        const string differentProjectPath =
            "managed-files/project-media/images/ee266fad590440ff9b30d96804aadcb2/unrelated-ui.png";
        KeyValuePair<string, object?>[] rawArguments =
        [
            new(
                "paths",
                new[]
                {
                    "managed-files/project-media/images/3324868f66e2478abb8f14f32a5db1e9/ui-proposal.png",
                    differentProjectPath
                })
        ];
        var redactedArguments = AgentToolInvocationPolicyMetadata.RedactArguments(
            ToolContractCatalog.WorkspaceAnalyzeImages,
            rawArguments, ProductToolPolicies);
        var pathArguments = ToolInvocationPathArgumentResolver.Resolve(rawArguments);
        var context = CreateContext(
            ToolContractCatalog.WorkspaceAnalyzeImages,
            AgentToolInvocationPolicyMetadata.Classify(ToolContractCatalog.WorkspaceAnalyzeImages, ProductToolPolicies),
            isKnownTool: true,
            autoApprovalAllowed: false,
            approvalWrapperAvailable: false,
            arguments: redactedArguments,
            pathArguments: pathArguments,
            allowedExternalTargetAliases: ["external-target/C/programovani/dotnet/calculator-output"],
            processStepAllowedOperations:
            [
                ProcessOperationContractNames.CaptureRuntimeProof,
                ProcessOperationContractNames.ReadProjectStructure
            ],
            processStepTargetScope: ProcessOperationContractNames.ExternalProductTargetReadOnly,
            processRunId: currentRunId.ToString("D"),
            contextWorkspaceScopeKind: "Project",
            contextWorkspaceScopeKey: "3324868f-66e2-478a-bb8f-14f32a5db1e9");

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains(differentProjectPath, decision.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EvaluateAsync_denies_analyze_images_when_typed_paths_include_stale_process_run_artifact()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var currentRunId = Guid.Parse("2a4b7a65-93fe-42b9-b613-14b87b669f76");
        var staleRunId = Guid.Parse("2a4b7a65-93fe-42b9-b613-14b5c1e8d6f3");
        var staleRunPath = $"artifacts/process-runs/{staleRunId:D}/screenshots/stale-runtime-proof.png";
        KeyValuePair<string, object?>[] rawArguments =
        [
            new(
                "paths",
                new[]
                {
                    "managed-files/project-media/images/3324868f66e2478abb8f14f32a5db1e9/ui-proposal.png",
                    staleRunPath
                })
        ];
        var redactedArguments = AgentToolInvocationPolicyMetadata.RedactArguments(
            ToolContractCatalog.WorkspaceAnalyzeImages,
            rawArguments, ProductToolPolicies);
        var pathArguments = ToolInvocationPathArgumentResolver.Resolve(rawArguments);
        var context = CreateContext(
            ToolContractCatalog.WorkspaceAnalyzeImages,
            AgentToolInvocationPolicyMetadata.Classify(ToolContractCatalog.WorkspaceAnalyzeImages, ProductToolPolicies),
            isKnownTool: true,
            autoApprovalAllowed: false,
            approvalWrapperAvailable: false,
            arguments: redactedArguments,
            pathArguments: pathArguments,
            allowedExternalTargetAliases: ["external-target/C/programovani/dotnet/calculator-output"],
            processStepAllowedOperations:
            [
                ProcessOperationContractNames.CaptureRuntimeProof,
                ProcessOperationContractNames.ReadProjectStructure
            ],
            processStepTargetScope: ProcessOperationContractNames.ExternalProductTargetReadOnly,
            processRunId: currentRunId.ToString("D"),
            contextWorkspaceScopeKind: "Project",
            contextWorkspaceScopeKey: "3324868f-66e2-478a-bb8f-14f32a5db1e9");

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains(staleRunId.ToString("D"), decision.Reason, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("\"managed-files/project-media/images/3324868f66e2478abb8f14f32a5db1e9/ui-proposal.png\"")]
    [InlineData("{\"path\":\"managed-files/project-media/images/3324868f66e2478abb8f14f32a5db1e9/ui-proposal.png\"}")]
    public async Task EvaluateAsync_denies_analyze_images_for_malformed_json_paths_root(string pathsJson)
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        using var document = JsonDocument.Parse(pathsJson);
        KeyValuePair<string, object?>[] rawArguments =
        [
            new("paths", document.RootElement.Clone())
        ];
        var redactedArguments = AgentToolInvocationPolicyMetadata.RedactArguments(
            ToolContractCatalog.WorkspaceAnalyzeImages,
            rawArguments, ProductToolPolicies);
        var pathArguments = ToolInvocationPathArgumentResolver.Resolve(rawArguments);
        var context = CreateContext(
            ToolContractCatalog.WorkspaceAnalyzeImages,
            AgentToolInvocationPolicyMetadata.Classify(ToolContractCatalog.WorkspaceAnalyzeImages, ProductToolPolicies),
            isKnownTool: true,
            autoApprovalAllowed: false,
            approvalWrapperAvailable: false,
            arguments: redactedArguments,
            pathArguments: pathArguments,
            allowedExternalTargetAliases: ["external-target/C/programovani/dotnet/calculator-output"],
            processStepAllowedOperations:
            [
                ProcessOperationContractNames.CaptureRuntimeProof,
                ProcessOperationContractNames.ReadProjectStructure
            ],
            processStepTargetScope: ProcessOperationContractNames.ExternalProductTargetReadOnly,
            contextWorkspaceScopeKind: "Project",
            contextWorkspaceScopeKey: "3324868f-66e2-478a-bb8f-14f32a5db1e9");

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
    }

    [Fact]
    public async Task EvaluateAsync_denies_analyze_images_for_serialized_array_in_raw_string_argument()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        KeyValuePair<string, object?>[] rawArguments =
        [
            new(
                "paths",
                "[\"managed-files/project-media/images/3324868f66e2478abb8f14f32a5db1e9/ui-proposal.png\"]")
        ];
        var redactedArguments = AgentToolInvocationPolicyMetadata.RedactArguments(
            ToolContractCatalog.WorkspaceAnalyzeImages,
            rawArguments, ProductToolPolicies);
        var pathArguments = ToolInvocationPathArgumentResolver.Resolve(rawArguments);
        var context = CreateContext(
            ToolContractCatalog.WorkspaceAnalyzeImages,
            AgentToolInvocationPolicyMetadata.Classify(ToolContractCatalog.WorkspaceAnalyzeImages, ProductToolPolicies),
            isKnownTool: true,
            autoApprovalAllowed: false,
            approvalWrapperAvailable: false,
            arguments: redactedArguments,
            pathArguments: pathArguments,
            allowedExternalTargetAliases: ["external-target/C/programovani/dotnet/calculator-output"],
            processStepAllowedOperations:
            [
                ProcessOperationContractNames.CaptureRuntimeProof,
                ProcessOperationContractNames.ReadProjectStructure
            ],
            processStepTargetScope: ProcessOperationContractNames.ExternalProductTargetReadOnly,
            contextWorkspaceScopeKind: "Project",
            contextWorkspaceScopeKey: "3324868f-66e2-478a-bb8f-14f32a5db1e9");

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
    }

    [Theory]
    [InlineData("[\"managed-files/project-media/images/3324868f66e2478abb8f14f32a5db1e9/ui-proposal.png\",42]")]
    [InlineData("[\"managed-files/project-media/images/3324868f66e2478abb8f14f32a5db1e9/ui-proposal.png\",{\"path\":\"unrelated.png\"}]")]
    public async Task EvaluateAsync_denies_analyze_images_atomically_for_non_string_json_array_member(
        string pathsJson)
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        using var document = JsonDocument.Parse(pathsJson);
        KeyValuePair<string, object?>[] rawArguments =
        [
            new("paths", document.RootElement.Clone())
        ];
        var redactedArguments = AgentToolInvocationPolicyMetadata.RedactArguments(
            ToolContractCatalog.WorkspaceAnalyzeImages,
            rawArguments, ProductToolPolicies);
        var pathArguments = ToolInvocationPathArgumentResolver.Resolve(rawArguments);
        var context = CreateContext(
            ToolContractCatalog.WorkspaceAnalyzeImages,
            AgentToolInvocationPolicyMetadata.Classify(ToolContractCatalog.WorkspaceAnalyzeImages, ProductToolPolicies),
            isKnownTool: true,
            autoApprovalAllowed: false,
            approvalWrapperAvailable: false,
            arguments: redactedArguments,
            pathArguments: pathArguments,
            allowedExternalTargetAliases: ["external-target/C/programovani/dotnet/calculator-output"],
            processStepAllowedOperations:
            [
                ProcessOperationContractNames.CaptureRuntimeProof,
                ProcessOperationContractNames.ReadProjectStructure
            ],
            processStepTargetScope: ProcessOperationContractNames.ExternalProductTargetReadOnly,
            contextWorkspaceScopeKind: "Project",
            contextWorkspaceScopeKey: "3324868f-66e2-478a-bb8f-14f32a5db1e9");

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
    }

    [Fact]
    public async Task EvaluateAsync_analyze_images_json_array_has_typed_collection_parity()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var currentRunId = Guid.Parse("2a4b7a65-93fe-42b9-b613-14b87b669f76");
        string[] paths =
        [
            "managed-files/project-media/images/3324868f66e2478abb8f14f32a5db1e9/ui-proposal.png",
            $"artifacts/process-runs/{currentRunId:D}/screenshots/runtime-proof.png"
        ];
        using var document = JsonDocument.Parse(JsonSerializer.Serialize(paths));
        KeyValuePair<string, object?>[] rawArguments =
        [
            new("paths", document.RootElement.Clone())
        ];
        var redactedArguments = AgentToolInvocationPolicyMetadata.RedactArguments(
            ToolContractCatalog.WorkspaceAnalyzeImages,
            rawArguments, ProductToolPolicies);
        var pathArguments = ToolInvocationPathArgumentResolver.Resolve(rawArguments);
        var context = CreateContext(
            ToolContractCatalog.WorkspaceAnalyzeImages,
            AgentToolInvocationPolicyMetadata.Classify(ToolContractCatalog.WorkspaceAnalyzeImages, ProductToolPolicies),
            isKnownTool: true,
            autoApprovalAllowed: false,
            approvalWrapperAvailable: false,
            arguments: redactedArguments,
            pathArguments: pathArguments,
            allowedExternalTargetAliases: ["external-target/C/programovani/dotnet/calculator-output"],
            processStepAllowedOperations:
            [
                ProcessOperationContractNames.CaptureRuntimeProof,
                ProcessOperationContractNames.ReadProjectStructure
            ],
            processStepTargetScope: ProcessOperationContractNames.ExternalProductTargetReadOnly,
            processRunId: currentRunId.ToString("D"),
            contextWorkspaceScopeKind: "Project",
            contextWorkspaceScopeKey: "3324868f-66e2-478a-bb8f-14f32a5db1e9");

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Allow, decision.Kind);
    }

    [Fact]
    public async Task EvaluateAsync_denies_shallow_shared_scope_artifact_for_governed_external_target_run()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            "workspace_write_file",
            ToolInvocationClassification.Mutation,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = "artifacts/scopes/organization/demo/project-structure-context-brief.md",
                ["content"] = "Current run context"
            },
            allowedExternalTargetAliases: ["external-target/C/programovani/dotnet/PocketMeetingCostPlanner"]);

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains("shallow shared scope artifact", decision.Reason, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("artifacts/process-runs/process-run-001", decision.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EvaluateAsync_allows_current_run_artifact_for_governed_external_target_run()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            "workspace_write_file",
            ToolInvocationClassification.Mutation,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = "artifacts/process-runs/process-run-001/01-project-structure-context-brief.md",
                ["content"] = "Current run context"
            },
            allowedExternalTargetAliases: ["external-target/C/programovani/dotnet/PocketMeetingCostPlanner"]);

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Allow, decision.Kind);
    }

    [Fact]
    public async Task EvaluateAsync_denies_reading_current_step_primary_managed_artifact_before_write()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var currentRunId = Guid.Parse("2a4b7a65-93fe-42b9-b613-14b87b669f76");
        var context = CreateContext(
            "workspace_read_file",
            ToolInvocationClassification.Read,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = $"artifacts/process-runs/{currentRunId:D}/steps/feature-intake.md"
            },
            allowedExternalTargetAliases: ["external-target/C/programovani/dotnet/output"],
            processStepAllowedOperations:
            [
                "ReadProcessContext",
                "ReadUpstreamArtifacts",
                "WriteManagedProcessArtifacts"
            ],
            processRunId: currentRunId.ToString("D"),
            sourceId: "feature-intake");

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains("cannot read", decision.Reason, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("workspace_write_file", decision.Reason, StringComparison.OrdinalIgnoreCase);
        Assert.Contains($"artifacts/process-runs/{currentRunId:D}/steps/feature-intake.md", decision.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EvaluateAsync_allows_recoverable_ellipsized_current_process_run_artifact_ref_for_guid_governed_run()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var currentRunId = Guid.Parse("2a4b7a65-93fe-42b9-b613-14b87b669f76");
        var context = CreateContext(
            "workspace_read_file",
            ToolInvocationClassification.Read,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = "artifacts/process-runs/2a.../steps/classify-dotnet-application.md"
            },
            allowedExternalTargetAliases: ["external-target/C/programovani/dotnet/output"],
            processStepAllowedOperations:
            [
                "ReadProcessContext",
                "ReadUpstreamArtifacts",
                "WriteManagedProcessArtifacts"
            ],
            processRunId: currentRunId.ToString("D"));

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Allow, decision.Kind);
    }

    [Fact]
    public async Task EvaluateAsync_denies_ellipsized_process_run_artifact_ref_for_mutation()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var currentRunId = Guid.Parse("2a4b7a65-93fe-42b9-b613-14b87b669f76");
        var context = CreateContext(
            "workspace_write_file",
            ToolInvocationClassification.Mutation,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = "artifacts/process-runs/2a.../steps/classify-dotnet-application.md",
                ["content"] = "content"
            },
            allowedExternalTargetAliases: ["external-target/C/programovani/dotnet/output"],
            processStepAllowedOperations:
            [
                "ReadProcessContext",
                "ReadUpstreamArtifacts",
                "WriteManagedProcessArtifacts"
            ],
            processRunId: currentRunId.ToString("D"));

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains("malformed managed process-run artifact ref", decision.Reason, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("do not abbreviate", decision.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task EvaluateAsync_denies_wrong_process_run_artifact_ref_without_external_action()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var currentRunId = Guid.Parse("2a4b7a65-93fe-42b9-b613-14b87b669f76");
        var guessedRunId = Guid.Parse("2a4b7a65-93fe-42b9-b613-14b5c1e8d6f3");
        var context = CreateContext(
            "workspace_read_file",
            ToolInvocationClassification.Read,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = $"artifacts/process-runs/{guessedRunId:D}/steps/classify-dotnet-application.md"
            },
            allowedExternalTargetAliases: ["external-target/C/programovani/dotnet/output"],
            processStepAllowedOperations:
            [
                "ReadProcessContext",
                "ReadUpstreamArtifacts",
                "WriteManagedProcessArtifacts"
            ],
            processRunId: currentRunId.ToString("D"));

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains("cannot read managed artifacts for process run", decision.Reason, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(currentRunId.ToString("D"), decision.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EvaluateAsync_allows_exact_runtime_authorized_parent_artifact_read()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var currentRunId = Guid.Parse("2a4b7a65-93fe-42b9-b613-14b87b669f76");
        var parentRunId = Guid.Parse("6480215a-afe9-4251-be05-d3525208b17c");
        var parentRef = $"artifacts/process-runs/{parentRunId:D}/steps/feature-intake.md";
        var context = CreateContext(
            "workspace_read_file",
            ToolInvocationClassification.Read,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = parentRef
            },
            allowedExternalTargetAliases: ["external-target/C/programovani/dotnet/output"],
            allowedManagedArtifactReadRefs: [parentRef],
            processStepAllowedOperations:
            [
                "ReadProcessContext",
                "ReadUpstreamArtifacts",
                "WriteManagedProcessArtifacts"
            ],
            processRunId: currentRunId.ToString("D"));

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Allow, decision.Kind);
    }

    [Theory]
    [InlineData("workspace_read_file", ToolInvocationClassification.Read, "peer-review.md")]
    [InlineData("workspace_write_file", ToolInvocationClassification.Mutation, "feature-intake.md")]
    public async Task EvaluateAsync_does_not_expand_parent_artifact_authorization(
        string toolName,
        ToolInvocationClassification classification,
        string requestedFile)
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var currentRunId = Guid.Parse("2a4b7a65-93fe-42b9-b613-14b87b669f76");
        var parentRunId = Guid.Parse("6480215a-afe9-4251-be05-d3525208b17c");
        var parentRef = $"artifacts/process-runs/{parentRunId:D}/steps/feature-intake.md";
        var context = CreateContext(
            toolName,
            classification,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = $"artifacts/process-runs/{parentRunId:D}/steps/{requestedFile}",
                ["content"] = "content"
            },
            allowedExternalTargetAliases: ["external-target/C/programovani/dotnet/output"],
            allowedManagedArtifactReadRefs: [parentRef],
            processStepAllowedOperations:
            [
                "ReadProcessContext",
                "ReadUpstreamArtifacts",
                "WriteManagedProcessArtifacts"
            ],
            processRunId: currentRunId.ToString("D"));

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
    }

    [Fact]
    public async Task EvaluateAsync_allows_child_process_run_artifact_ref_for_external_action_coordinator()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var currentRunId = Guid.Parse("886aba26-7806-4214-bbe5-15e4c9ff57d1");
        var childRunId = Guid.Parse("2a4b7a65-93fe-42b9-b613-14b87b669f76");
        var context = CreateContext(
            "workspace_read_file",
            ToolInvocationClassification.Read,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = $"artifacts/process-runs/{childRunId:D}/steps/architecture-handoff.md"
            },
            allowedExternalTargetAliases: ["external-target/C/programovani/dotnet/output"],
            processStepAllowedOperations:
            [
                "ReadProcessContext",
                "ReadUpstreamArtifacts",
                "ExecuteExternalAction"
            ],
            processStepTargetScope: "ExternalActionControlled",
            processRunId: currentRunId.ToString("D"));

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Allow, decision.Kind);
    }

    [Fact]
    public async Task EvaluateAsync_denies_external_product_mutation_when_process_step_disallows_product_mutation()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            "workspace_write_file",
            ToolInvocationClassification.Mutation,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = "external-target/C/programovani/todo-summary/product/src/Program.cs",
                ["content"] = "Console.WriteLine(\"changed\");"
            },
            allowedExternalTargetAliases: ["external-target/C/programovani/todo-summary/product"],
            processAllowsProductMutation: false);

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains("not authorized to mutate product targets", decision.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task EvaluateAsync_denies_managed_output_product_write_when_process_step_disallows_product_mutation()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            "workspace_write_file",
            ToolInvocationClassification.Mutation,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = "output/scopes/organization/demo/product/src/Program.cs",
                ["content"] = "Console.WriteLine(\"changed\");"
            },
            processAllowsProductMutation: false);

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains("managed output product files", decision.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task EvaluateAsync_allows_current_run_artifact_when_process_step_disallows_product_mutation()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            "workspace_write_file",
            ToolInvocationClassification.Mutation,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = "artifacts/process-runs/process-run-001/architecture-decision.md",
                ["content"] = "Decision artifact."
            },
            processAllowsProductMutation: false);

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Allow, decision.Kind);
    }

    [Fact]
    public async Task EvaluateAsync_denies_pwsh_script_product_write_when_process_step_disallows_product_mutation()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            AgentToolInvocationPolicyMetadata.WorkspacePowerShellRunScript,
            ToolInvocationClassification.Mutation,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = "artifacts/process-runs/process-run-001/helpers/apply-change.ps1"
            },
            allowedExternalTargetAliases: ["external-target/C/programovani/todo-summary/product"],
            processAllowsProductMutation: false,
            scriptSideEffectManifestJson: CreateSideEffectManifest(
                GovernedScriptSideEffectMode.ManagedProcessArtifacts,
                declaredWritePaths: ["artifacts/process-runs/process-run-001/evidence/product-write-attempt.txt"]),
            inspectedScriptContent:
                "Set-Content -Path 'external-target/C/programovani/todo-summary/product/src/Program.cs' -Value 'changed'");

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains("must not use external-target aliases as literal OS paths", decision.Reason, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("external-target/C/programovani/todo-summary/product/src/Program.cs", decision.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EvaluateAsync_does_not_collapse_case_distinct_versioned_aliases_before_authorization()
    {
        const string upperAlias = "external-target/v1/0123456789abcdef01234567/Foo";
        const string lowerAlias = "external-target/v1/0123456789abcdef01234567/foo";
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            AgentToolInvocationPolicyMetadata.WorkspacePowerShellRunScript,
            ToolInvocationClassification.Mutation,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = "artifacts/process-runs/process-run-001/helpers/read-product.ps1"
            },
            allowedExternalTargetAliases: [upperAlias],
            processAllowsProductMutation: false,
            scriptSideEffectManifestJson: CreateSideEffectManifest(
                GovernedScriptSideEffectMode.NoMutation,
                declaredReadPaths:
                [
                    upperAlias + "/input.json",
                    lowerAlias + "/secret.json"
                ]),
            inspectedScriptContent: "Write-Output 'validated'");

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains(lowerAlias, decision.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EvaluateAsync_denies_python_script_product_write_when_process_step_disallows_product_mutation()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            AgentToolInvocationPolicyMetadata.WorkspacePythonRunFile,
            ToolInvocationClassification.Mutation,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = "artifacts/process-runs/process-run-001/helpers/apply_change.py"
            },
            allowedExternalTargetAliases: ["external-target/C/programovani/todo-summary/product"],
            processAllowsProductMutation: false,
            scriptSideEffectManifestJson: CreateSideEffectManifest(
                GovernedScriptSideEffectMode.ManagedProcessArtifacts,
                declaredWritePaths: ["artifacts/process-runs/process-run-001/evidence/product-write-attempt.txt"]),
            inspectedScriptContent:
                "Path('external-target/C/programovani/todo-summary/product/src/Program.cs').write_text('changed')");

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains("must not use external-target aliases as literal OS paths", decision.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task EvaluateAsync_allows_read_only_validation_script_when_process_step_disallows_product_mutation()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            AgentToolInvocationPolicyMetadata.WorkspacePowerShellRunScript,
            ToolInvocationClassification.Mutation,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = "artifacts/process-runs/process-run-001/helpers/inspect.ps1"
            },
            readOnlyExternalTargetAliases: ["external-target/C/programovani/todo-summary/product"],
            processAllowsProductMutation: false,
            scriptSideEffectManifestJson: CreateSideEffectManifest(
                GovernedScriptSideEffectMode.NoMutation,
                declaredReadPaths: ["C:\\programovani\\todo-summary\\product\\src\\Program.cs"]),
            inspectedScriptContent:
                "Get-Content -Path 'C:\\programovani\\todo-summary\\product\\src\\Program.cs'");

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Allow, decision.Kind);
    }

    [Fact]
    public async Task EvaluateAsync_allows_read_only_script_with_product_alias_argument_on_validation_step()
    {
        const string productAlias = "external-target/C/programovani/todo-summary/product";
        var policy = new DefaultAgentToolInvocationPolicy();
        KeyValuePair<string, object?>[] rawArguments =
        [
            new("path", "artifacts/process-runs/process-run-001/helpers/inspect.ps1"),
            new("arguments", new[] { $"--input={productAlias}/src/Program.cs" })
        ];
        var context = CreateContext(
            AgentToolInvocationPolicyMetadata.WorkspacePowerShellRunScript,
            ToolInvocationClassification.Mutation,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = "artifacts/process-runs/process-run-001/helpers/inspect.ps1"
            },
            pathArguments: ToolInvocationPathArgumentResolver.Resolve(
                AgentToolInvocationPolicyMetadata.WorkspacePowerShellRunScript,
                rawArguments),
            readOnlyExternalTargetAliases: [productAlias],
            processAllowsProductMutation: false,
            processStepAllowedOperations: [ProcessOperationContractNames.RunValidation],
            scriptSideEffectManifestJson: CreateSideEffectManifest(
                GovernedScriptSideEffectMode.NoMutation,
                declaredReadPaths: ["C:\\programovani\\todo-summary\\product\\src\\Program.cs"]),
            inspectedScriptContent: "Get-Content -LiteralPath $args[0]");

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Allow, decision.Kind);
    }

    [Fact]
    public async Task EvaluateAsync_requires_product_mutation_for_write_script_using_product_alias_argument()
    {
        const string productAlias = "external-target/C/programovani/todo-summary/product";
        var policy = new DefaultAgentToolInvocationPolicy();
        KeyValuePair<string, object?>[] rawArguments =
        [
            new("path", "artifacts/process-runs/process-run-001/helpers/write.ps1"),
            new("arguments", new[] { $"--output={productAlias}/src/Program.cs" })
        ];
        var context = CreateContext(
            AgentToolInvocationPolicyMetadata.WorkspacePowerShellRunScript,
            ToolInvocationClassification.Mutation,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = "artifacts/process-runs/process-run-001/helpers/write.ps1"
            },
            pathArguments: ToolInvocationPathArgumentResolver.Resolve(
                AgentToolInvocationPolicyMetadata.WorkspacePowerShellRunScript,
                rawArguments),
            readOnlyExternalTargetAliases: [productAlias],
            processAllowsProductMutation: false,
            processStepAllowedOperations: [ProcessOperationContractNames.RunValidation],
            scriptSideEffectManifestJson: CreateSideEffectManifest(GovernedScriptSideEffectMode.NoMutation),
            inspectedScriptContent: "Set-Content -LiteralPath $args[0] -Value 'changed'");

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains(ProcessOperationContractNames.MutateProductTarget, decision.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EvaluateAsync_denies_uninspected_script_when_process_step_disallows_product_mutation()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            AgentToolInvocationPolicyMetadata.WorkspacePowerShellRunScript,
            ToolInvocationClassification.Mutation,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = "artifacts/process-runs/process-run-001/helpers/opaque.ps1"
            },
            processAllowsProductMutation: false,
            scriptInspectionFailure: "script path was not readable");

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains("could not be inspected", decision.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task EvaluateAsync_denies_governed_script_without_side_effect_manifest()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            AgentToolInvocationPolicyMetadata.WorkspacePowerShellRunScript,
            ToolInvocationClassification.Mutation,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = "artifacts/process-runs/process-run-001/helpers/inspect.ps1"
            },
            readOnlyExternalTargetAliases: ["external-target/C/programovani/todo-summary/product"],
            processAllowsProductMutation: false,
            inspectedScriptContent:
                "Get-Content -Path 'artifacts/process-runs/process-run-001/evidence/report.md'");

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains(GovernedScriptSideEffectManifest.ArgumentName, decision.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EvaluateAsync_allows_declared_no_mutation_script()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            AgentToolInvocationPolicyMetadata.WorkspacePowerShellRunScript,
            ToolInvocationClassification.Mutation,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = "artifacts/process-runs/process-run-001/helpers/inspect.ps1"
            },
            readOnlyExternalTargetAliases: ["external-target/C/programovani/todo-summary/product"],
            processAllowsProductMutation: false,
            scriptSideEffectManifestJson: CreateSideEffectManifest(
                GovernedScriptSideEffectMode.NoMutation,
                declaredReadPaths: ["C:\\programovani\\todo-summary\\product\\src\\Program.cs"]),
            inspectedScriptContent:
                "Get-Content -Path 'C:\\programovani\\todo-summary\\product\\src\\Program.cs'");

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Allow, decision.Kind);
    }

    [Fact]
    public async Task EvaluateAsync_denies_powershell_static_io_product_write()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            AgentToolInvocationPolicyMetadata.WorkspacePowerShellRunScript,
            ToolInvocationClassification.Mutation,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = "artifacts/process-runs/process-run-001/helpers/write.ps1"
            },
            processAllowsProductMutation: false,
            scriptSideEffectManifestJson: CreateSideEffectManifest(GovernedScriptSideEffectMode.NoMutation),
            inspectedScriptContent:
                "[IO.File]::WriteAllText('C:\\programovani\\todo-summary\\product\\src\\Program.cs', 'changed')");

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains("write-capable operations", decision.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task EvaluateAsync_denies_powershell_redirection_to_product_target()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            AgentToolInvocationPolicyMetadata.WorkspacePowerShellRunScript,
            ToolInvocationClassification.Mutation,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = "artifacts/process-runs/process-run-001/helpers/redirect.ps1"
            },
            allowedExternalTargetAliases: ["external-target/C/programovani/todo-summary/product"],
            processAllowsProductMutation: false,
            scriptSideEffectManifestJson: CreateSideEffectManifest(
                GovernedScriptSideEffectMode.ManagedProcessArtifacts,
                declaredWritePaths: ["artifacts/process-runs/process-run-001/evidence/redirect-attempt.txt"]),
            inspectedScriptContent:
                "'changed' > 'external-target/C/programovani/todo-summary/product/src/Program.cs'");

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains("must not use external-target aliases as literal OS paths", decision.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task EvaluateAsync_denies_undeclared_cmd_delegation()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            AgentToolInvocationPolicyMetadata.WorkspacePowerShellRunScript,
            ToolInvocationClassification.Mutation,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = "artifacts/process-runs/process-run-001/helpers/delegate.ps1"
            },
            processAllowsProductMutation: false,
            scriptSideEffectManifestJson: CreateSideEffectManifest(GovernedScriptSideEffectMode.NoMutation),
            inspectedScriptContent:
                "cmd /c \"echo changed > C:\\programovani\\todo-summary\\product\\src\\Program.cs\"");

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains("shell delegation", decision.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task EvaluateAsync_denies_encoded_powershell_command()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            AgentToolInvocationPolicyMetadata.WorkspacePowerShellRunScript,
            ToolInvocationClassification.Mutation,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = "artifacts/process-runs/process-run-001/helpers/encoded.ps1"
            },
            processAllowsProductMutation: false,
            scriptSideEffectManifestJson: CreateSideEffectManifest(
                GovernedScriptSideEffectMode.NoMutation,
                allowEncodedCommands: true),
            inspectedScriptContent:
                "pwsh -NoProfile -EncodedCommand SQBFAFgA");

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains("encoded", decision.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task EvaluateAsync_denies_python_path_open_write()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            AgentToolInvocationPolicyMetadata.WorkspacePythonRunFile,
            ToolInvocationClassification.Mutation,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = "artifacts/process-runs/process-run-001/helpers/write.py"
            },
            allowedExternalTargetAliases: ["external-target/C/programovani/todo-summary/product"],
            processAllowsProductMutation: false,
            scriptSideEffectManifestJson: CreateSideEffectManifest(
                GovernedScriptSideEffectMode.ManagedProcessArtifacts,
                declaredWritePaths: ["artifacts/process-runs/process-run-001/evidence/python-write-attempt.txt"]),
            inspectedScriptContent:
                "from pathlib import Path\nPath('external-target/C/programovani/todo-summary/product/src/Program.cs').open('w').write('changed')");

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains("must not use external-target aliases as literal OS paths", decision.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task EvaluateAsync_allows_declared_current_run_artifact_script_write()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            AgentToolInvocationPolicyMetadata.WorkspacePowerShellRunScript,
            ToolInvocationClassification.Mutation,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = "artifacts/process-runs/process-run-001/helpers/write-evidence.ps1"
            },
            processAllowsProductMutation: false,
            scriptSideEffectManifestJson: CreateSideEffectManifest(
                GovernedScriptSideEffectMode.ManagedProcessArtifacts,
                declaredWritePaths: ["artifacts/process-runs/process-run-001/evidence/report.md"]),
            inspectedScriptContent:
                "Set-Content -Path 'artifacts/process-runs/process-run-001/evidence/report.md' -Value 'ok'");

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Allow, decision.Kind);
    }

    [Fact]
    public async Task EvaluateAsync_allows_declared_external_artifact_destination_write()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            AgentToolInvocationPolicyMetadata.WorkspacePowerShellRunScript,
            ToolInvocationClassification.Mutation,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = "artifacts/process-runs/process-run-001/helpers/export.ps1"
            },
            allowedExternalTargetAliases: ["external-target/C/programovani/process-run/evidence"],
            processAllowsProductMutation: false,
            scriptSideEffectManifestJson: CreateSideEffectManifest(
                GovernedScriptSideEffectMode.ExternalArtifactDestination,
                declaredWritePaths: ["artifacts/process-runs/process-run-001/evidence/report.md"]),
            inspectedScriptContent:
                "[IO.File]::WriteAllText('artifacts/process-runs/process-run-001/evidence/report.md', 'ok')");

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Allow, decision.Kind);
    }

    [Fact]
    public async Task EvaluateAsync_allows_product_mutation_step_script_with_declared_authority()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            AgentToolInvocationPolicyMetadata.WorkspacePowerShellRunScript,
            ToolInvocationClassification.Mutation,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = "artifacts/process-runs/process-run-001/helpers/apply-change.ps1"
            },
            allowedExternalTargetAliases: ["external-target/C/programovani/todo-summary/product"],
            processAllowsProductMutation: true,
            processStepAllowedOperations: ["MutateProductTarget"],
            scriptSideEffectManifestJson: CreateSideEffectManifest(
                GovernedScriptSideEffectMode.ProductMutation,
                declaredWritePaths: ["C:\\programovani\\todo-summary\\product\\src\\Program.cs"]),
            inspectedScriptContent:
                "Set-Content -Path 'C:\\programovani\\todo-summary\\product\\src\\Program.cs' -Value 'changed'");

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Allow, decision.Kind);
    }

    [Fact]
    public void WorkspaceScriptSideEffectAnalyzer_detects_writes_and_child_scripts_without_runtime()
    {
        var analysis = WorkspaceScriptSideEffectAnalyzer.Analyze(
            AgentToolInvocationPolicyMetadata.WorkspacePowerShellRunScript,
            "& './collect-evidence.ps1'\n'value' > 'artifacts/process-runs/process-run-001/evidence/report.txt'");

        Assert.True(analysis.HasWriteSignal);
        Assert.Contains(analysis.ChildScriptSignals, signal => signal.EndsWith("collect-evidence.ps1", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ProcessToolOperationAuthorizer_denies_missing_operation_without_full_policy_runtime()
    {
        var context = CreateContext(
            "workspace_dotnet_test",
            ToolInvocationClassification.Validation,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            processStepAllowedOperations: ["CaptureRuntimeProof"],
            processStepTargetScope: "QA review");
        var signature = AgentToolInvocationPolicyMetadata.BuildSignature(
            context.ToolName,
            context.RedactedArguments);

        var decision = ProcessToolOperationAuthorizer.Evaluate(
            context,
            signature,
            [ToolCapabilityProcessOperationRequirement.Any("RunValidation")]);

        Assert.NotNull(decision);
        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains("RunValidation", decision.Reason, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("workspace_write_file", "MutateProductTarget")]
    [InlineData("workspace_dotnet_test", "RunValidation")]
    [InlineData("workspace_dotnet_run", "LaunchRuntime")]
    [InlineData("workspace_dotnet_stop", "LaunchRuntime")]
    [InlineData(ToolContractCatalog.BrowserClick, "CaptureRuntimeProof")]
    [InlineData(ToolContractCatalog.BrowserWaitFor, "CaptureRuntimeProof")]
    [InlineData(ToolContractCatalog.WorkspaceAnalyzeImage, "CaptureRuntimeProof")]
    [InlineData(ToolContractCatalog.WorkspaceAnalyzeImages, "CaptureRuntimeProof")]
    [InlineData("processes_step_transition", "ExecuteExternalAction")]
    public void ProcessToolOperationAuthorizer_denies_governed_step_with_missing_operation_contract(
        string toolName,
        string requiredOperation)
    {
        var context = CreateContext(
            toolName,
            ToolInvocationClassification.Mutation,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            processStepAllowedOperations: []);
        var signature = AgentToolInvocationPolicyMetadata.BuildSignature(
            context.ToolName,
            context.RedactedArguments);

        var decision = ProcessToolOperationAuthorizer.Evaluate(
            context,
            signature,
            [ToolCapabilityProcessOperationRequirement.Any(requiredOperation)]);

        Assert.NotNull(decision);
        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains("missing an operation contract", decision.Reason, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(requiredOperation, decision.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EvaluateAsync_denies_dotnet_new_parent_outside_grounded_external_target_even_when_name_matches()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            "workspace_dotnet_new",
            ToolInvocationClassification.Mutation,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["parentDirectory"] = "external-target/C/workspace",
                ["name"] = "AllowedProduct",
                ["template"] = "console"
            },
            allowedExternalTargetAliases: ["external-target/C/workspace/AllowedProduct"]);

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains("outside the current run boundary", decision.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EvaluateAsync_normalizes_trailing_punctuation_in_allowed_external_target_alias()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            "workspace_read_file",
            ToolInvocationClassification.Read,
            isKnownTool: true,
            autoApprovalAllowed: false,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = "external-target/C/programovani/dotnet/PocketMeetingCostPlanner/src/PocketMeetingCostPlanner.Domain/PocketMeetingCostPlanner.Domain.csproj"
            },
            allowedExternalTargetAliases: ["external-target/C/programovani/dotnet/PocketMeetingCostPlanner)"]);

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Allow, decision.Kind);
    }

    [Fact]
    public async Task EvaluateAsync_strips_escaped_line_break_annotations_in_allowed_external_target_alias()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            "workspace_stat_path",
            ToolInvocationClassification.Read,
            isKnownTool: true,
            autoApprovalAllowed: false,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = "external-target/C/programovani/candoitall-dev-output/pantry-pulse-csharp"
            },
            allowedExternalTargetAliases:
            [
                "external-target/C/programovani/candoitall-dev-output/pantry-pulse-csharp/nWorkspace alias: external-target/C/programovani/candoitall-dev-output/pantry-pulse-csharp/nAll generated app source belongs under",
                "external-target/C/programovani/candoitall-dev-output/pantry-pulse-csharp Workspace alias: external-target/C/programovani/candoitall-dev-output/pantry-pulse-csharp All generated app source belongs under"
            ]);

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Allow, decision.Kind);
    }

    [Fact]
    public async Task EvaluateAsync_allows_dotnet_new_with_parent_under_grounded_external_target()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            "workspace_dotnet_new",
            ToolInvocationClassification.Mutation,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["parentDirectory"] = "external-target/C/workspace/AllowedProduct/child",
                ["name"] = "CreatedProduct",
                ["template"] = "console"
            },
            allowedExternalTargetAliases: ["external-target/C/workspace/AllowedProduct"]);

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Allow, decision.Kind);
    }

    [Fact]
    public async Task EvaluateAsync_allows_dotnet_new_template_change_for_grounded_target()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var firstContext = CreateContext(
            "workspace_dotnet_new",
            ToolInvocationClassification.Mutation,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["parentDirectory"] = "external-target/C/workspace/AllowedProduct",
                ["name"] = "CreatedProduct",
                ["template"] = "console"
            },
            allowedExternalTargetAliases: ["external-target/C/workspace/AllowedProduct"]);
        var secondContext = CreateContext(
            "workspace_dotnet_new",
            ToolInvocationClassification.Mutation,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["parentDirectory"] = "external-target/C/workspace/AllowedProduct",
                ["name"] = "CreatedProduct",
                ["template"] = "webapi"
            },
            allowedExternalTargetAliases: ["external-target/C/workspace/AllowedProduct"]);

        var firstDecision = await policy.EvaluateAsync(firstContext, CancellationToken.None);
        var secondDecision = await policy.EvaluateAsync(secondContext, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Allow, firstDecision.Kind);
        Assert.Equal(ToolInvocationDecisionKind.Allow, secondDecision.Kind);
    }

    [Fact]
    public async Task EvaluateAsync_denies_force_dotnet_new_for_governed_process_step()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            "workspace_dotnet_new",
            ToolInvocationClassification.Mutation,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["parentDirectory"] = "external-target/C/programovani/dotnet/PocketMeetingCostPlanner",
                ["name"] = "PocketMeetingCostPlanner",
                ["template"] = "sln",
                ["force"] = "True"
            },
            allowedExternalTargetAliases: ["external-target/C/programovani/dotnet/PocketMeetingCostPlanner"]);

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);
        var recovered = AgentToolPolicyBlockGuard.TryCreateRecoverableDeniedResult(
            context.ToolName,
            decision,
            context,
            out var recoverableResult);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains("force=true", decision.Reason, StringComparison.OrdinalIgnoreCase);
        Assert.True(recovered);
        Assert.Contains("unsafe scaffold overwrite", recoverableResult, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task EvaluateAsync_denies_stale_external_target_without_echoing_requested_path()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            "workspace_read_file",
            ToolInvocationClassification.Read,
            isKnownTool: true,
            autoApprovalAllowed: false,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = "external-target/C/programovani/candoitall-processes1-blazor-counter-d/ProcessCounter.slnx"
            },
            allowedExternalTargetAliases:
            [
                "external-target/C/programovani/candoitall-processes1-blazor-counter-g"
            ]);

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains("outside the current run boundary", decision.Reason, StringComparison.Ordinal);
        Assert.DoesNotContain("blazor-counter-d", decision.Reason, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("external-target/C/programovani/candoitall-processes1-blazor-counter-g", decision.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EvaluateAsync_denies_ungrounded_external_target_for_project_structure_chat()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            "workspace_list_directory",
            ToolInvocationClassification.Read,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["relativePath"] = "external-target/C/programovani"
            },
            processRunId: string.Empty,
            sourceKind: "project-structure",
            processStepId: string.Empty);

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains("outside the current run boundary", decision.Reason, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("no external-target roots are grounded", decision.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task EvaluateAsync_allows_grounded_external_target_for_project_structure_chat()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        const string allowedRoot = "external-target/C/programovani/dotnet/output";
        var context = CreateContext(
            "workspace_list_directory",
            ToolInvocationClassification.Read,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["relativePath"] = $"{allowedRoot}/src"
            },
            allowedExternalTargetAliases: [allowedRoot],
            processRunId: string.Empty,
            sourceKind: "project-structure",
            processStepId: string.Empty);

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Allow, decision.Kind);
    }

    [Fact]
    public async Task EvaluateAsync_denies_external_drive_root_for_project_structure_chat()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            "workspace_list_directory",
            ToolInvocationClassification.Read,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["relativePath"] = "external-target/C"
            },
            processRunId: string.Empty,
            sourceKind: "project-structure",
            processStepId: string.Empty);

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains("external drive root", decision.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Project_structure_external_workspace_read_denial_is_recoverable()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            "workspace_list_directory",
            ToolInvocationClassification.Read,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["relativePath"] = "external-target/C/programovani"
            },
            processRunId: string.Empty,
            sourceKind: "project-structure",
            processStepId: string.Empty);
        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        var recovered = AgentToolPolicyBlockGuard.TryCreateRecoverableDeniedResult(
            context.ToolName,
            decision,
            context,
            out var result);

        Assert.True(recovered);
        Assert.Contains("recoverable path error", result, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("selected project-structure subtree", result, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Do not broaden", result, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EvaluateAsync_allows_read_only_external_target_reads_and_denies_mutation()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        const string readOnlyRoot = "external-target/C/programovani/todo-summary";
        var readContext = CreateContext(
            "workspace_read_file",
            ToolInvocationClassification.Read,
            isKnownTool: true,
            autoApprovalAllowed: false,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = $"{readOnlyRoot}/README.md"
            },
            readOnlyExternalTargetAliases: [readOnlyRoot]);

        var readDecision = await policy.EvaluateAsync(readContext, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Allow, readDecision.Kind);

        var writeContext = CreateContext(
            "workspace_write_file",
            ToolInvocationClassification.Mutation,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = $"{readOnlyRoot}/architecture.md",
                ["content"] = "Architecture note."
            },
            readOnlyExternalTargetAliases: [readOnlyRoot]);

        var writeDecision = await policy.EvaluateAsync(writeContext, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Deny, writeDecision.Kind);
        Assert.Contains("read-only access", writeDecision.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task EvaluateAsync_allows_markdown_artifact_content_that_mentions_external_target_display_text()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            "workspace_write_file",
            ToolInvocationClassification.Mutation,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = "artifacts/implementation-change-set/summary.md",
                ["content"] = "The requested product root is external-target/C/programovani/dotnet/Bike Commute Weather Scout."
            },
            allowedExternalTargetAliases: ["external-target/C/programovani/dotnet/BikeCommuteWeatherScout"]);

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Allow, decision.Kind);
    }

    [Fact]
    public async Task EvaluateAsync_denies_broad_managed_workspace_listing_for_external_target_process_run()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            "workspace_list_files",
            ToolInvocationClassification.Read,
            isKnownTool: true,
            autoApprovalAllowed: false,
            approvalWrapperAvailable: false,
            allowedExternalTargetAliases: ["external-target/C/programovani/dotnet/PocketMeetingCostPlanner"]);

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains("Broad managed-workspace root discovery is denied", decision.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EvaluateAsync_denies_broad_managed_workspace_search_for_read_only_external_target_process_run()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            "workspace_search",
            ToolInvocationClassification.Read,
            isKnownTool: true,
            autoApprovalAllowed: false,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["query"] = "TetrisGame.slnx",
                ["relativePath"] = "."
            },
            readOnlyExternalTargetAliases: ["external-target/C/programovani/dotnet/output"],
            processAllowsProductMutation: false,
            processStepTargetScope: "ExternalProductTargetReadOnly");

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains("Broad managed-workspace root discovery is denied", decision.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EvaluateAsync_denies_native_absolute_external_target_path_for_governed_process_run()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var policy = new DefaultAgentToolInvocationPolicy();
        const string expectedAlias = "external-target/v1/0123456789abcdef01234567";
        var context = CreateContext(
            "workspace_list_files",
            ToolInvocationClassification.Read,
            isKnownTool: true,
            autoApprovalAllowed: false,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["relativePath"] = @"C:\programovani\dotnet\output"
            },
            allowedExternalTargetAliases: [expectedAlias]);

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains("Native absolute path", decision.Reason, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("outside the workspace-tool boundary", decision.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task EvaluateAsync_denies_native_absolute_managed_workspace_search_for_external_target_process_run()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            "workspace_search",
            ToolInvocationClassification.Read,
            isKnownTool: true,
            autoApprovalAllowed: false,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["query"] = "TetrisGame",
                ["relativePath"] = @"C:\Users\lucys\AppData\Local\CanDoItAll\workspace"
            },
            readOnlyExternalTargetAliases: ["external-target/C/programovani/dotnet/output"],
            processAllowsProductMutation: false,
            processStepTargetScope: "ExternalProductTargetReadOnly");

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains("outside the workspace-tool boundary", decision.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task EvaluateAsync_denies_native_absolute_project_media_file_read_for_external_target_process_run()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            "workspace_read_file",
            ToolInvocationClassification.Read,
            isKnownTool: true,
            autoApprovalAllowed: false,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = @"C:\Users\lucys\AppData\Local\CanDoItAll\workspace\managed-files\project-media\files\3324868f66e2478abb8f14f32a5db1e9\office365-category-email-summary-c6c320f4b49d4790bdf7e71ab2a10fc3.md"
            },
            readOnlyExternalTargetAliases: ["external-target/C/programovani/dotnet/output"],
            processAllowsProductMutation: false,
            processStepTargetScope: "ExternalProductTargetReadOnly");

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains("outside the workspace-tool boundary", decision.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task EvaluateAsync_allows_native_absolute_managed_workspace_evidence_file_read_for_external_target_process_run()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            "workspace_read_file",
            ToolInvocationClassification.Read,
            isKnownTool: true,
            autoApprovalAllowed: false,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = @"C:\Users\lucys\AppData\Local\CanDoItAll\workspace\project-structure-context-brief.md"
            },
            readOnlyExternalTargetAliases: ["external-target/C/programovani/dotnet/output"],
            processAllowsProductMutation: false,
            processStepTargetScope: "ExternalProductTargetReadOnly");

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Allow, decision.Kind);
    }

    [Fact]
    public async Task EvaluateAsync_denies_native_absolute_managed_workspace_helper_file_read_for_external_target_process_run()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            "workspace_read_file",
            ToolInvocationClassification.Read,
            isKnownTool: true,
            autoApprovalAllowed: false,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = @"C:\Users\lucys\AppData\Local\CanDoItAll\workspace\tools\launch_app.ps1"
            },
            readOnlyExternalTargetAliases: ["external-target/C/programovani/dotnet/output"],
            processAllowsProductMutation: false,
            processStepTargetScope: "ExternalProductTargetReadOnly");

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
    }

    [Fact]
    public async Task EvaluateAsync_denies_broad_process_run_artifact_discovery_for_external_target_process_run()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            "workspace_search",
            ToolInvocationClassification.Read,
            isKnownTool: true,
            autoApprovalAllowed: false,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["query"] = "TetrisGame",
                ["relativePath"] = "artifacts/process-runs"
            },
            readOnlyExternalTargetAliases: ["external-target/C/programovani/dotnet/output"],
            processAllowsProductMutation: false,
            processStepTargetScope: "ExternalProductTargetReadOnly");

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains("Broad process-run artifact discovery", decision.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EvaluateAsync_allows_specific_child_process_run_artifact_search_for_external_target_process_run()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var currentRunId = Guid.Parse("886aba26-7806-4214-bbe5-15e4c9ff57d1");
        var childRunId = Guid.Parse("2a4b7a65-93fe-42b9-b613-14b87b669f76");
        var context = CreateContext(
            "workspace_search",
            ToolInvocationClassification.Read,
            isKnownTool: true,
            autoApprovalAllowed: false,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["query"] = "architecture-decision",
                ["relativePath"] = $"artifacts/scopes/organization/demo/process-runs/{childRunId:D}"
            },
            readOnlyExternalTargetAliases: ["external-target/C/programovani/dotnet/output"],
            processAllowsProductMutation: false,
            processStepAllowedOperations:
            [
                "ReadProcessContext",
                "ReadUpstreamArtifacts",
                "ExecuteExternalAction"
            ],
            processStepTargetScope: "ExternalActionControlled",
            processRunId: currentRunId.ToString("D"));

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Allow, decision.Kind);
    }

    [Fact]
    public async Task EvaluateAsync_denies_managed_helper_root_read_for_external_target_process_run()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            "workspace_read_file",
            ToolInvocationClassification.Read,
            isKnownTool: true,
            autoApprovalAllowed: false,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = "tools/launch_app.ps1"
            },
            allowedExternalTargetAliases: ["external-target/C/programovani/dotnet/PocketMeetingCostPlanner"]);

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains("stale source or helper files", decision.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task EvaluateAsync_allows_current_run_artifact_read_for_external_target_process_run()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            "workspace_read_file",
            ToolInvocationClassification.Read,
            isKnownTool: true,
            autoApprovalAllowed: false,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = "artifacts/process-run-001/scope.md"
            },
            allowedExternalTargetAliases: ["external-target/C/programovani/dotnet/PocketMeetingCostPlanner"]);

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Allow, decision.Kind);
    }

    [Fact]
    public async Task EvaluateAsync_denies_current_step_primary_output_read_before_write()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            "workspace_read_file",
            ToolInvocationClassification.Read,
            isKnownTool: true,
            autoApprovalAllowed: false,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = "artifacts/process-runs/process-run-001/steps/architecture-review.md"
            },
            processRunId: "process-run-001",
            sourceId: "architecture-review");

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains("before creating it", decision.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task EvaluateAsync_allows_current_step_primary_output_read_when_runtime_explicitly_authorizes_recovery_read()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        const string primaryRef = "artifacts/process-runs/process-run-001/steps/architecture-review.md";
        var context = CreateContext(
            "workspace_read_file",
            ToolInvocationClassification.Read,
            isKnownTool: true,
            autoApprovalAllowed: false,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = primaryRef
            },
            allowedManagedArtifactReadRefs: [primaryRef],
            processRunId: "process-run-001",
            sourceId: "architecture-review");

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Allow, decision.Kind);
    }

    [Fact]
    public async Task EvaluateAsync_allows_current_step_primary_output_read_after_successful_write_trace()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        const string primaryRef = "artifacts/process-runs/process-run-001/steps/architecture-review.md";
        var context = CreateContext(
            "workspace_read_file",
            ToolInvocationClassification.Read,
            isKnownTool: true,
            autoApprovalAllowed: false,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = primaryRef
            },
            processRunId: "process-run-001",
            sourceId: "architecture-review",
            toolInvocationTraces:
            [
                new AgentToolInvocationTrace(
                    "workspace_write_file",
                    ToolInvocationClassification.Mutation,
                    1,
                    DateTimeOffset.UtcNow.AddSeconds(-1),
                    DateTimeOffset.UtcNow,
                    Succeeded: true,
                    FailureMessage: string.Empty)
                {
                    Signature = AgentToolInvocationPolicyMetadata.BuildSignature(
                        "workspace_write_file",
                        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                        {
                            ["content"] = "# Architecture handoff",
                            ["path"] = primaryRef
                        })
                }
            ]);

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Allow, decision.Kind);
    }

    [Fact]
    public async Task EvaluateAsync_denies_ungrounded_managed_creation_for_external_target_process_run()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            "workspace_dotnet_new",
            ToolInvocationClassification.Mutation,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["parentDirectory"] = "scratch/GeneratedProduct",
                ["name"] = "GeneratedProduct",
                ["template"] = "console"
            },
            allowedExternalTargetAliases: ["external-target/C/programovani/dotnet/PocketMeetingCostPlanner"]);

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains("Managed workspace path", decision.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task EvaluateAsync_denies_ungrounded_managed_write_for_external_target_process_run()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            "workspace_write_file",
            ToolInvocationClassification.Mutation,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = "scratch/GeneratedProduct/App.cs",
                ["content"] = "namespace GeneratedProduct;"
            },
            allowedExternalTargetAliases: ["external-target/C/programovani/dotnet/PocketMeetingCostPlanner"]);

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains("Managed workspace path", decision.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task EvaluateAsync_denies_managed_output_creation_for_external_target_process_run()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            "workspace_dotnet_new",
            ToolInvocationClassification.Mutation,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["parentDirectory"] = "output/process-runs/process-run-001/TodoSummary",
                ["name"] = "TodoSummary.Console",
                ["template"] = "console"
            },
            allowedExternalTargetAliases: ["external-target/C/programovani/processes/TodoSummary"]);

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains("not a fallback product root", decision.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task EvaluateAsync_denies_managed_output_validation_for_external_target_process_run()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            "workspace_dotnet_build",
            ToolInvocationClassification.Validation,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["targetPath"] = "output/process-runs/process-run-001/TodoSummary/src/TodoSummary.Console/TodoSummary.Console.csproj"
            },
            allowedExternalTargetAliases: ["external-target/C/programovani/processes/TodoSummary"]);

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains("not a fallback product root", decision.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task EvaluateAsync_allows_creation_under_grounded_external_target_for_external_target_process_run()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            "workspace_dotnet_new",
            ToolInvocationClassification.Mutation,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["parentDirectory"] = "external-target/C/workspace/AllowedProduct/modules",
                ["name"] = "CreatedProduct",
                ["template"] = "console"
            },
            allowedExternalTargetAliases: ["external-target/C/workspace/AllowedProduct"]);

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Allow, decision.Kind);
    }

    [Fact]
    public async Task EvaluateAsync_denies_fourth_identical_mutation_invocation()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            "workspace_write_file",
            ToolInvocationClassification.Mutation,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = "artifacts/result.md"
            });

        ToolInvocationPolicyDecision? decision = null;
        for (var index = 0; index < DefaultAgentToolInvocationPolicy.MaxRepeatedMutationOrValidationInvocations + 1; index++)
        {
            decision = await policy.EvaluateAsync(context, CancellationToken.None);
        }

        Assert.NotNull(decision);
        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains("repeated the same mutation or validation signature", decision.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EvaluateAsync_allows_every_registered_browser_interaction_to_start_repeated_validation_epochs()
    {
        var interactionToolNames = ToolCapabilityRegistry.Capabilities
            .Where(capability => capability.BrowserProofRole == ToolCapabilityBrowserProofRole.Interaction)
            .Select(capability => capability.Name)
            .OrderBy(toolName => toolName, StringComparer.Ordinal)
            .ToArray();

        Assert.NotEmpty(interactionToolNames);
        Assert.Contains(ToolContractCatalog.BrowserClick, interactionToolNames);
        Assert.Contains(ToolContractCatalog.BrowserPressKey, interactionToolNames);

        foreach (var toolName in interactionToolNames)
        {
            var policy = new DefaultAgentToolInvocationPolicy();
            var context = CreateContext(
                toolName,
                AgentToolInvocationPolicyMetadata.Classify(toolName, ProductToolPolicies),
                isKnownTool: true,
                autoApprovalAllowed: true,
                approvalWrapperAvailable: false,
                processAllowsProductMutation: false,
                arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["target"] = "e29",
                    ["element"] = "runtime control"
                },
                processStepAllowedOperations:
                [
                    "ReadProcessContext",
                    "CaptureRuntimeProof"
                ],
                processStepTargetScope: "ExternalProductTargetReadOnly");

            for (var index = 0; index < DefaultAgentToolInvocationPolicy.MaxRepeatedMutationOrValidationInvocations + 2; index++)
            {
                var decision = await policy.EvaluateAsync(context, CancellationToken.None);

                Assert.Equal(ToolInvocationDecisionKind.Allow, decision.Kind);
            }
        }
    }

    [Fact]
    public async Task EvaluateAsync_scopes_repeated_browser_observations_to_validation_epoch()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var snapshotContext = CreateContext(
            ToolContractCatalog.BrowserSnapshot,
            AgentToolInvocationPolicyMetadata.Classify(ToolContractCatalog.BrowserSnapshot, ProductToolPolicies),
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            processAllowsProductMutation: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["depth"] = "4"
            },
            processStepAllowedOperations:
            [
                "ReadProcessContext",
                "CaptureRuntimeProof"
            ],
            processStepTargetScope: "ExternalProductTargetReadOnly");

        ToolInvocationPolicyDecision? repeatedObservationDecision = null;
        for (var index = 0; index < DefaultAgentToolInvocationPolicy.MaxRepeatedMutationOrValidationInvocations + 1; index++)
        {
            repeatedObservationDecision = await policy.EvaluateAsync(snapshotContext, CancellationToken.None);
        }

        Assert.NotNull(repeatedObservationDecision);
        Assert.Equal(ToolInvocationDecisionKind.Deny, repeatedObservationDecision.Kind);

        var clickContext = CreateContext(
            ToolContractCatalog.BrowserClick,
            AgentToolInvocationPolicyMetadata.Classify(ToolContractCatalog.BrowserClick, ProductToolPolicies),
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            processAllowsProductMutation: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["target"] = "e29",
                ["element"] = "runtime control"
            },
            processStepAllowedOperations:
            [
                "ReadProcessContext",
                "CaptureRuntimeProof"
            ],
            processStepTargetScope: "ExternalProductTargetReadOnly");

        var interactionDecision = await policy.EvaluateAsync(clickContext, CancellationToken.None);
        var observationAfterInteractionDecision = await policy.EvaluateAsync(snapshotContext, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Allow, interactionDecision.Kind);
        Assert.Equal(ToolInvocationDecisionKind.Allow, observationAfterInteractionDecision.Kind);
    }

    [Fact]
    public async Task EvaluateAsync_denies_fourth_identical_workspace_validation_invocation()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            ToolContractCatalog.WorkspaceDotNetTest,
            AgentToolInvocationPolicyMetadata.Classify(ToolContractCatalog.WorkspaceDotNetTest, ProductToolPolicies),
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            processAllowsProductMutation: false,
            processStepAllowedOperations:
            [
                "ReadProcessContext",
                "RunValidation"
            ],
            processStepTargetScope: "ExternalProductTargetReadOnly");

        ToolInvocationPolicyDecision? decision = null;
        for (var index = 0; index < DefaultAgentToolInvocationPolicy.MaxRepeatedMutationOrValidationInvocations + 1; index++)
        {
            decision = await policy.EvaluateAsync(context, CancellationToken.None);
        }

        Assert.NotNull(decision);
        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains("repeated the same mutation or validation signature", decision.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EvaluateAsync_allows_distinct_long_mutations_with_same_visible_prefix()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var prefix = new string('x', 220);

        for (var index = 0; index < DefaultAgentToolInvocationPolicy.MaxRepeatedMutationOrValidationInvocations + 1; index++)
        {
            var arguments = AgentToolInvocationPolicyMetadata.RedactArguments(
            [
                new KeyValuePair<string, object?>("path", "artifacts/result.md"),
                new KeyValuePair<string, object?>("content", prefix + index.ToString(CultureInfo.InvariantCulture))
            ]);
            var context = CreateContext(
                "workspace_write_file",
                ToolInvocationClassification.Mutation,
                isKnownTool: true,
                autoApprovalAllowed: true,
                approvalWrapperAvailable: false,
                arguments: arguments);

            var decision = await policy.EvaluateAsync(context, CancellationToken.None);

            Assert.NotEqual(ToolInvocationDecisionKind.Deny, decision.Kind);
        }
    }

    [Fact]
    public async Task EvaluateAsync_allows_product_file_mutation_when_external_target_is_trusted_writable_despite_readonly_overlap()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            "workspace_write_file",
            ToolInvocationClassification.Mutation,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = "external-target/C/work/apps/Inventory/Program.cs"
            },
            allowedExternalTargetAliases: ["external-target/C/work/apps/Inventory"],
            readOnlyExternalTargetAliases: ["external-target/C/work/apps/Inventory"]);

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Allow, decision.Kind);
    }

    [Fact]
    public async Task EvaluateAsync_does_not_let_readonly_parent_deny_writable_child_alias()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            "workspace_write_file",
            ToolInvocationClassification.Mutation,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = "external-target/C/work/apps/Inventory/Program.cs"
            },
            allowedExternalTargetAliases: ["external-target/C/work/apps/Inventory"],
            readOnlyExternalTargetAliases: ["external-target/C/work/apps"]);

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Allow, decision.Kind);
    }

    [Fact]
    public async Task EvaluateAsync_readonly_child_overrides_writable_parent_alias()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            "workspace_write_file",
            ToolInvocationClassification.Mutation,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = "external-target/C/work/apps/Inventory/Program.cs"
            },
            allowedExternalTargetAliases: ["external-target/C/work/apps"],
            readOnlyExternalTargetAliases: ["external-target/C/work/apps/Inventory"]);

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains("read-only access to product target", decision.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EvaluateAsync_denies_product_file_mutation_when_external_target_is_only_read_only()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            "workspace_write_file",
            ToolInvocationClassification.Mutation,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = "external-target/C/work/apps/Inventory/Program.cs"
            },
            readOnlyExternalTargetAliases: ["external-target/C/work/apps/Inventory"]);

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains("read-only access to product target", decision.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EvaluateAsync_allows_validation_when_external_target_is_read_only()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            "workspace_dotnet_run",
            ToolInvocationClassification.Validation,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["targetPath"] = "external-target/C/work/apps/Inventory"
            },
            allowedExternalTargetAliases: ["external-target/C/work/apps/Inventory"],
            readOnlyExternalTargetAliases: ["external-target/C/work/apps/Inventory"]);

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Allow, decision.Kind);
    }

    [Fact]
    public void RedactArguments_masks_sensitive_argument_names_before_signature_generation()
    {
        var redacted = AgentToolInvocationPolicyMetadata.RedactArguments(
        [
            new KeyValuePair<string, object?>("path", "artifacts/result.md"),
            new KeyValuePair<string, object?>("apiKey", "sk-secret"),
            new KeyValuePair<string, object?>("authorizationHeader", "Bearer secret")
        ]);

        var signature = AgentToolInvocationPolicyMetadata.BuildSignature("workspace_write_file", redacted);

        Assert.Equal("<redacted>", redacted["apiKey"]);
        Assert.Equal("<redacted>", redacted["authorizationHeader"]);
        Assert.DoesNotContain("sk-secret", signature, StringComparison.Ordinal);
        Assert.DoesNotContain("Bearer secret", signature, StringComparison.Ordinal);
    }

    [Fact]
    public void RedactArguments_masks_nested_sensitive_argument_names_without_removing_project_targets()
    {
        const string leaseToken = "lease-token-sentinel";
        const string nestedApiToken = "nested-api-token-sentinel";
        const string topLevelApiToken = "top-level-api-token-sentinel";
        var redacted = AgentToolInvocationPolicyMetadata.RedactArguments(
            ProjectStructureToolPolicy.ProjectStructureNodeUpdate,
        [
            new KeyValuePair<string, object?>("apiToken", topLevelApiToken),
            new KeyValuePair<string, object?>("request", new
            {
                projectId = "project-42",
                leaseToken,
                nodes = new[]
                {
                    new
                    {
                        nodeId = "node-7",
                        api_key = nestedApiToken
                    }
                }
            })
        ], ProductToolPolicies);

        var signature = AgentToolInvocationPolicyMetadata.BuildSignature(
            ProjectStructureToolPolicy.ProjectStructureNodeUpdate,
            redacted);

        Assert.DoesNotContain(leaseToken, signature, StringComparison.Ordinal);
        Assert.DoesNotContain(nestedApiToken, signature, StringComparison.Ordinal);
        Assert.DoesNotContain(topLevelApiToken, signature, StringComparison.Ordinal);
        Assert.Contains("project-42", signature, StringComparison.Ordinal);
        Assert.Contains("node-7", signature, StringComparison.Ordinal);
        Assert.Contains("<redacted>", signature, StringComparison.Ordinal);
    }

    [Fact]
    public void ProtectApprovalArgumentsForAudit_masks_nested_secrets_for_general_tools()
    {
        const string leaseToken = "approval-lease-token-sentinel";
        const string apiToken = "approval-api-token-sentinel";
        var argumentsJson = JsonSerializer.Serialize(new
        {
            request = new
            {
                projectId = "project-42",
                leaseToken,
                nodes = new[]
                {
                    new
                    {
                        nodeId = "node-7",
                        apiToken
                    }
                }
            }
        });

        var protectedArguments = AgentToolInvocationPolicyMetadata.ProtectApprovalArgumentsForAudit(
            ProjectStructureToolPolicy.ProjectStructureNodeUpdate,
            argumentsJson, ProductToolPolicies);

        Assert.DoesNotContain(leaseToken, protectedArguments, StringComparison.Ordinal);
        Assert.DoesNotContain(apiToken, protectedArguments, StringComparison.Ordinal);
        Assert.Contains("project-42", protectedArguments, StringComparison.Ordinal);
        Assert.Contains("node-7", protectedArguments, StringComparison.Ordinal);
        using var document = JsonDocument.Parse(protectedArguments);
        var request = document.RootElement.GetProperty("request");
        Assert.Equal("<redacted>", request.GetProperty("leaseToken").GetString());
        Assert.Equal(
            "<redacted>",
            request.GetProperty("nodes")[0].GetProperty("apiToken").GetString());
    }

    [Fact]
    public void ProtectApprovalArgumentsForAudit_masks_extended_nested_secret_keys()
    {
        string[] secrets =
        [
            "approval-access-key-secret",
            "approval-connection-string-secret",
            "approval-cookie-secret",
            "approval-private-key-secret",
            "approval-account-key-secret",
            "approval-aws-access-key-secret",
            "approval-pwd-secret",
            "approval-shared-access-signature-secret",
            "approval-sig-secret"
        ];
        var argumentsJson = JsonSerializer.Serialize(new
        {
            request = new
            {
                projectId = "project-42",
                accessKey = secrets[0],
                connectionString = secrets[1],
                cookie = secrets[2],
                privateKey = secrets[3],
                AccountKey = secrets[4],
                AWSAccessKeyId = secrets[5],
                Pwd = secrets[6],
                SharedAccessSignature = secrets[7],
                sig = secrets[8],
                dashed = new Dictionary<string, string>
                {
                    ["api-key"] = "approval-dashed-api-key-secret",
                    ["connection-string"] = "approval-dashed-connection-secret",
                    ["api.key"] = "approval-dot-api-key-secret",
                    ["private key"] = "approval-space-private-key-secret"
                }
            }
        });

        var protectedArguments = AgentToolInvocationPolicyMetadata.ProtectApprovalArgumentsForAudit(
            ProjectStructureToolPolicy.ProjectStructureNodeUpdate,
            argumentsJson, ProductToolPolicies);

        foreach (var secret in secrets)
        {
            Assert.DoesNotContain(secret, protectedArguments, StringComparison.Ordinal);
        }

        Assert.Contains("project-42", protectedArguments, StringComparison.Ordinal);
        using var document = JsonDocument.Parse(protectedArguments);
        var request = document.RootElement.GetProperty("request");
        Assert.Equal("<redacted>", request.GetProperty("accessKey").GetString());
        Assert.Equal("<redacted>", request.GetProperty("connectionString").GetString());
        Assert.Equal("<redacted>", request.GetProperty("cookie").GetString());
        Assert.Equal("<redacted>", request.GetProperty("privateKey").GetString());
        Assert.Equal("<redacted>", request.GetProperty("AccountKey").GetString());
        Assert.Equal("<redacted>", request.GetProperty("AWSAccessKeyId").GetString());
        Assert.Equal("<redacted>", request.GetProperty("Pwd").GetString());
        Assert.Equal("<redacted>", request.GetProperty("SharedAccessSignature").GetString());
        Assert.Equal("<redacted>", request.GetProperty("sig").GetString());
        Assert.Equal("<redacted>", request.GetProperty("dashed").GetProperty("api-key").GetString());
        Assert.Equal("<redacted>", request.GetProperty("dashed").GetProperty("connection-string").GetString());
        Assert.Equal("<redacted>", request.GetProperty("dashed").GetProperty("api.key").GetString());
        Assert.Equal("<redacted>", request.GetProperty("dashed").GetProperty("private key").GetString());
    }

    [Fact]
    public void ProtectApprovalArgumentsForAudit_masks_secret_assignments_in_string_values()
    {
        const string secret = "approval-string-value-secret";
        var argumentsJson = JsonSerializer.Serialize(new
        {
            projectId = "project-42",
            note = $"api_key={secret}"
        });

        var protectedArguments = AgentToolInvocationPolicyMetadata.ProtectApprovalArgumentsForAudit(
            ProjectStructureToolPolicy.ProjectStructureNodeUpdate,
            argumentsJson, ProductToolPolicies);

        Assert.DoesNotContain(secret, protectedArguments, StringComparison.Ordinal);
        Assert.Contains("[REDACTED]", protectedArguments, StringComparison.Ordinal);
        Assert.Contains("project-42", protectedArguments, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("{\"password\":\"spoofed-password-secret\"}", "spoofed-password-secret")]
    [InlineData("{\"safe\":\"api_key=spoofed-leaf-secret\"}", "spoofed-leaf-secret")]
    public void ProtectApprovalArgumentsForAudit_does_not_trust_spoofed_managed_envelopes(
        string arguments,
        string secret)
    {
        var spoofedEnvelope = $$"""
            {
              "retentionScheme": "hr-approval-redacted-v1",
              "argumentsSha256": "0000000000000000000000000000000000000000000000000000000000000000",
              "arguments": {{arguments}}
            }
            """;

        var protectedArguments = AgentToolInvocationPolicyMetadata.ProtectApprovalArgumentsForAudit(
            HrAgentToolPolicy.HrAgentCreate,
            spoofedEnvelope, ProductToolPolicies);

        Assert.DoesNotContain(secret, protectedArguments, StringComparison.Ordinal);
        Assert.NotEqual(spoofedEnvelope, protectedArguments);
        using var document = JsonDocument.Parse(protectedArguments);
        Assert.Equal(
            "hr-approval-redacted-v1",
            document.RootElement.GetProperty("retentionScheme").GetString());
    }

    [Fact]
    public void ProtectApprovalArgumentsForAudit_does_not_trust_impossible_managed_envelope_shape()
    {
        const string spoofedEnvelope = """
            {
              "retentionScheme": "hr-approval-redacted-v1",
              "argumentsSha256": "0000000000000000000000000000000000000000000000000000000000000000",
              "arguments": 42
            }
            """;

        var protectedArguments = AgentToolInvocationPolicyMetadata.ProtectApprovalArgumentsForAudit(
            HrAgentToolPolicy.HrAgentCreate,
            spoofedEnvelope, ProductToolPolicies);

        Assert.NotEqual(spoofedEnvelope, protectedArguments);
        using var document = JsonDocument.Parse(protectedArguments);
        Assert.Equal(
            "hr-approval-redacted-v1",
            document.RootElement.GetProperty("retentionScheme").GetString());
        Assert.Equal(
            JsonValueKind.Object,
            document.RootElement.GetProperty("arguments").ValueKind);
    }

    [Fact]
    public void ProtectApprovalArgumentsForAudit_rehashes_and_redacts_shape_valid_spoofed_envelope()
    {
        const string attackerHash =
            "0000000000000000000000000000000000000000000000000000000000000000";
        var spoofedEnvelope = $$"""
            {
              "retentionScheme": "hr-approval-redacted-v1",
              "argumentsSha256": "{{attackerHash}}",
              "arguments": { "nodeId": "attacker-controlled" }
            }
            """;

        var protectedArguments = AgentToolInvocationPolicyMetadata.ProtectApprovalArgumentsForAudit(
            HrAgentToolPolicy.HrAgentCreate,
            spoofedEnvelope, ProductToolPolicies);

        using var document = JsonDocument.Parse(protectedArguments);
        Assert.NotEqual(
            attackerHash,
            document.RootElement.GetProperty("argumentsSha256").GetString());
        var protectedRawInput = document.RootElement.GetProperty("arguments");
        Assert.Equal(
            attackerHash,
            protectedRawInput.GetProperty("argumentsSha256").GetString());
        var protectedSpoofedArguments = protectedRawInput.GetProperty("arguments");
        Assert.Equal(JsonValueKind.String, protectedSpoofedArguments.ValueKind);
        Assert.StartsWith("<redacted>#", protectedSpoofedArguments.GetString(), StringComparison.Ordinal);
        Assert.DoesNotContain("attacker-controlled", protectedArguments, StringComparison.Ordinal);
    }

    [Fact]
    public void Export_protection_preserves_trusted_previously_protected_approval_envelope()
    {
        var protectedArguments = AgentToolInvocationPolicyMetadata.ProtectApprovalArgumentsForAudit(
            HrAgentToolPolicy.HrAgentCreate,
            "{\"name\":\"private employee name\"}", ProductToolPolicies);

        var exportedArguments =
            AgentToolInvocationPolicyMetadata.ProtectPreviouslyProtectedApprovalArgumentsForExport(
                HrAgentToolPolicy.HrAgentCreate,
                protectedArguments, ProductToolPolicies);

        Assert.Equal(protectedArguments, exportedArguments);
    }

    [Fact]
    public void ProtectApprovalArgumentsForAudit_fails_closed_for_malformed_general_tool_json()
    {
        const string secret = "malformed-approval-secret-sentinel";
        var malformedArguments = $$"""
            {"projectId":"project-42","apiKey":"{{secret}}"
            """;

        var protectedArguments = AgentToolInvocationPolicyMetadata.ProtectApprovalArgumentsForAudit(
            ProjectStructureToolPolicy.ProjectStructureNodeUpdate,
            malformedArguments, ProductToolPolicies);

        Assert.DoesNotContain(secret, protectedArguments, StringComparison.Ordinal);
        Assert.DoesNotContain("project-42", protectedArguments, StringComparison.Ordinal);
        using var document = JsonDocument.Parse(protectedArguments);
        Assert.Equal(
            "approval-invalid-json-redacted-v1",
            document.RootElement.GetProperty("retentionScheme").GetString());
        Assert.Equal(
            "<redacted>",
            document.RootElement.GetProperty("arguments").GetString());
        Assert.Equal(
            64,
            document.RootElement.GetProperty("argumentsSha256").GetString()!.Length);
    }

    [Theory]
    [InlineData("\"api_key=primitive-secret\"")]
    [InlineData("[{\"apiKey\":\"array-secret\"}]")]
    public void ProtectApprovalArgumentsForAudit_fails_closed_for_non_object_json(
        string argumentsJson)
    {
        var protectedArguments = AgentToolInvocationPolicyMetadata.ProtectApprovalArgumentsForAudit(
            ProjectStructureToolPolicy.ProjectStructureNodeUpdate,
            argumentsJson, ProductToolPolicies);

        Assert.DoesNotContain("primitive-secret", protectedArguments, StringComparison.Ordinal);
        Assert.DoesNotContain("array-secret", protectedArguments, StringComparison.Ordinal);
        using var document = JsonDocument.Parse(protectedArguments);
        Assert.Equal(
            "approval-invalid-json-redacted-v1",
            document.RootElement.GetProperty("retentionScheme").GetString());
        Assert.Equal(
            "<redacted>",
            document.RootElement.GetProperty("arguments").GetString());
    }

    [Fact]
    public void RedactArguments_masks_HR_business_text_without_collapsing_distinct_targets()
    {
        var first = AgentToolInvocationPolicyMetadata.RedactArguments(
            HrAgentToolPolicy.HrAgentSettingsUpdate,
        [
            new KeyValuePair<string, object?>("request", new
            {
                agentId = Guid.Parse("11111111-1111-1111-1111-111111111111"),
                name = "Private Alpha Name",
                instructions = "Confidential alpha instructions"
            })
        ], ProductToolPolicies);
        var second = AgentToolInvocationPolicyMetadata.RedactArguments(
            HrAgentToolPolicy.HrAgentSettingsUpdate,
        [
            new KeyValuePair<string, object?>("request", new
            {
                agentId = Guid.Parse("22222222-2222-2222-2222-222222222222"),
                name = "Private Beta Name",
                instructions = "Confidential beta instructions"
            })
        ], ProductToolPolicies);
        var firstSignature = AgentToolInvocationPolicyMetadata.BuildSignature(
            HrAgentToolPolicy.HrAgentSettingsUpdate,
            first);
        var secondSignature = AgentToolInvocationPolicyMetadata.BuildSignature(
            HrAgentToolPolicy.HrAgentSettingsUpdate,
            second);

        Assert.DoesNotContain("Private Alpha Name", firstSignature, StringComparison.Ordinal);
        Assert.DoesNotContain("Confidential alpha instructions", firstSignature, StringComparison.Ordinal);
        Assert.Contains("11111111-1111-1111-1111-111111111111", firstSignature, StringComparison.Ordinal);
        Assert.NotEqual(firstSignature, secondSignature);
    }

    [Fact]
    public void AgentToolPolicyBlockedException_preserves_policy_reason_and_tool_name()
    {
        var exception = new AgentToolPolicyBlockedException(
            "workspace_write_file",
            ToolInvocationDecisionKind.RequireApproval,
            "Mutation tools require approval.");

        Assert.Equal("workspace_write_file", exception.ToolName);
        Assert.Equal(ToolInvocationDecisionKind.RequireApproval, exception.DecisionKind);
        Assert.Equal("Mutation tools require approval.", exception.Reason);
        Assert.Contains("blocked by policy", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void BlockGuard_throws_policy_exception_for_missing_approval_path()
    {
        var decision = ToolInvocationPolicyDecision.RequireApproval(
            "workspace_write_file|path=artifact.md",
            "Mutation tools require approval.");

        var exception = Assert.Throws<AgentToolPolicyBlockedException>(() =>
            AgentToolPolicyBlockGuard.ThrowIfBlocked(
                "workspace_write_file",
                decision,
                hasEffectiveApprovalPath: false));

        Assert.Equal("workspace_write_file", exception.ToolName);
        Assert.Equal(ToolInvocationDecisionKind.RequireApproval, exception.DecisionKind);
    }

    [Fact]
    public void BlockGuard_returns_recoverable_result_for_governed_read_discovery_denial()
    {
        var decision = ToolInvocationPolicyDecision.Deny(
            "workspace_search|relativePath=",
            "Broad managed-workspace root discovery is denied.");
        var context = CreateContext(
            "workspace_search",
            ToolInvocationClassification.Read,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            readOnlyExternalTargetAliases: ["external-target/C/programovani/dotnet/output"],
            processStepTargetScope: ProcessOperationContractNames.ExternalProductTargetReadOnly);

        var recoverable = AgentToolPolicyBlockGuard.TryCreateRecoverableDeniedResult(
            "workspace_search",
            decision,
            context,
            out var result);

        Assert.True(recoverable);
        Assert.Contains("PolicyDenied", result, StringComparison.Ordinal);
        Assert.Contains("grounded external-target alias", result, StringComparison.Ordinal);
        Assert.Contains("Broad managed-workspace root discovery is denied", result, StringComparison.Ordinal);
    }

    [Fact]
    public async Task BlockGuard_returns_write_first_guidance_for_current_step_own_output_read_denial()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        const string runId = "11111111-2222-3333-4444-555555555555";
        const string primaryRef = $"artifacts/process-runs/{runId}/steps/add-tests-and-proof.md";
        var context = CreateContext(
            ToolContractCatalog.WorkspaceReadFile,
            ToolInvocationClassification.Read,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = primaryRef
            },
            processRunId: runId,
            sourceId: "add-tests-and-proof");

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);
        var recoverable = AgentToolPolicyBlockGuard.TryCreateRecoverableDeniedResult(
            ToolContractCatalog.WorkspaceReadFile,
            decision,
            context,
            out var result);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains("own primary managed output", decision.Reason, StringComparison.Ordinal);
        Assert.True(recoverable);
        Assert.Contains("not a missing tool permission", result, StringComparison.Ordinal);
        Assert.Contains("not a blocker", result, StringComparison.Ordinal);
        Assert.Contains("Do not retry the read, stat, list, or search", result, StringComparison.Ordinal);
        Assert.Contains("Do not write a status-only InProgress or Blocked placeholder and stop", result, StringComparison.Ordinal);
        Assert.Contains("workspace_write_file or workspace_append_file", result, StringComparison.Ordinal);
        Assert.Contains("submit_process_step_outcome", result, StringComparison.Ordinal);
        Assert.Contains(primaryRef, result, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Policy_denies_current_step_primary_output_inprogress_placeholder_write()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        const string runId = "11111111-2222-3333-4444-555555555555";
        const string primaryRef = $"artifacts/process-runs/{runId}/steps/repair-solution-setup.md";
        var context = CreateContext(
            ToolContractCatalog.WorkspaceWriteFile,
            ToolInvocationClassification.Mutation,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = primaryRef,
                ["content"] = """
                    Status: InProgress

                    # Repair solution setup findings

                    Reviewing upstream evidence before finalizing.
                    """
            },
            processRunId: runId,
            sourceId: "repair-solution-setup");

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);
        var recoverable = AgentToolPolicyBlockGuard.TryCreateRecoverableDeniedResult(
            ToolContractCatalog.WorkspaceWriteFile,
            decision,
            context,
            out var result);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains("cannot write primary managed output", decision.Reason, StringComparison.Ordinal);
        Assert.Contains("status InProgress", decision.Reason, StringComparison.Ordinal);
        Assert.True(recoverable);
        Assert.Contains("not a missing tool permission", result, StringComparison.Ordinal);
        Assert.Contains("Do not retry the placeholder write", result, StringComparison.Ordinal);
        Assert.Contains("Continue the step's required product", result, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Policy_denies_current_step_primary_output_spaced_inprogress_placeholder_write()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        const string runId = "11111111-2222-3333-4444-555555555555";
        const string primaryRef = $"artifacts/process-runs/{runId}/steps/code-change.md";
        var context = CreateContext(
            ToolContractCatalog.WorkspaceWriteFile,
            ToolInvocationClassification.Mutation,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = primaryRef,
                ["content"] = """
                    Status: In Progress

                    # Feature implementation change set

                    Work has started.
                    """
            },
            processRunId: runId,
            sourceId: "code-change");

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);
        var recoverable = AgentToolPolicyBlockGuard.TryCreateRecoverableDeniedResult(
            ToolContractCatalog.WorkspaceWriteFile,
            decision,
            context,
            out var result);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains("status InProgress", decision.Reason, StringComparison.Ordinal);
        Assert.True(recoverable);
        Assert.Contains("Do not retry the placeholder write", result, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Policy_denies_current_step_primary_output_status_only_blocked_placeholder_write()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        const string runId = "11111111-2222-3333-4444-555555555555";
        const string primaryRef = $"artifacts/process-runs/{runId}/steps/setup-handoff.md";
        var context = CreateContext(
            ToolContractCatalog.WorkspaceWriteFile,
            ToolInvocationClassification.Mutation,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = primaryRef,
                ["content"] = """
                    Status: Blocked

                    # Setup handoff

                    Waiting for more context.
                    """
            },
            processRunId: runId,
            sourceId: "setup-handoff");

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);
        var recoverable = AgentToolPolicyBlockGuard.TryCreateRecoverableDeniedResult(
            ToolContractCatalog.WorkspaceWriteFile,
            decision,
            context,
            out var result);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains("status-only Blocked placeholder", decision.Reason, StringComparison.Ordinal);
        Assert.True(recoverable);
        Assert.Contains("Do not retry the placeholder write", result, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Policy_allows_current_step_primary_output_completed_evidence_write()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        const string runId = "11111111-2222-3333-4444-555555555555";
        const string primaryRef = $"artifacts/process-runs/{runId}/steps/setup-handoff.md";
        var context = CreateContext(
            ToolContractCatalog.WorkspaceWriteFile,
            ToolInvocationClassification.Mutation,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = primaryRef,
                ["content"] = """
                    Status: Completed

                    # Setup handoff

                    Evidence refs:
                    - artifacts/process-runs/11111111-2222-3333-4444-555555555555/steps/validate-first-build.md
                    """
            },
            processRunId: runId,
            sourceId: "setup-handoff");

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Allow, decision.Kind);
    }

    [Fact]
    public async Task Policy_denies_mutation_required_completed_handoff_before_product_mutation()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        const string runId = "11111111-2222-3333-4444-555555555555";
        const string primaryRef = $"artifacts/process-runs/{runId}/steps/code-change.md";
        var context = CreateContext(
            ToolContractCatalog.WorkspaceWriteFile,
            ToolInvocationClassification.Mutation,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = primaryRef,
                ["content"] = "Status: Completed\n\n# Change set\n\nChanged files are planned."
            },
            allowedExternalTargetAliases: ["external-target/C/work/product"],
            processRequiresProductMutationBeforeManagedOutput: true,
            processProductMutationToolNames: [ToolContractCatalog.WorkspaceWriteFile],
            processRunId: runId,
            sourceId: "code-change");

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);
        var recoverable = AgentToolPolicyBlockGuard.TryCreateRecoverableDeniedResult(
            ToolContractCatalog.WorkspaceWriteFile,
            decision,
            context,
            out var result);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains("before a successful current-execution product-target mutation", decision.Reason, StringComparison.Ordinal);
        Assert.True(recoverable);
        Assert.Contains("ordering rule", result, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Do not retry the primary managed artifact write yet", result, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Policy_denies_mutation_required_branch_before_product_mutation()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        const string runId = "11111111-2222-3333-4444-555555555555";
        var context = CreateContext(
            ToolContractCatalog.WorkspaceWriteFile,
            ToolInvocationClassification.Mutation,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = $"artifacts/process-runs/{runId}/steps/repair.md",
                ["content"] = "Status: Completed\nBranch outcome key: product-repair-applied\n\n# Repair"
            },
            allowedExternalTargetAliases: ["external-target/C/work/product"],
            processRequiresProductMutationBeforeManagedOutput: true,
            processProductMutationToolNames: [ToolContractCatalog.WorkspaceWriteFile],
            processProductMutationRequiredBranchOutcomeKeys: ["product-repair-applied"],
            processRunId: runId,
            sourceId: "repair");

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains("before a successful current-execution product-target mutation", decision.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Policy_allows_proof_only_branch_before_product_mutation()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        const string runId = "11111111-2222-3333-4444-555555555555";
        var context = CreateContext(
            ToolContractCatalog.WorkspaceWriteFile,
            ToolInvocationClassification.Mutation,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = $"artifacts/process-runs/{runId}/steps/repair.md",
                ["content"] = "Status: Completed\nBranch outcome key: proof-only-revalidation-prepared\n\n# Proof"
            },
            allowedExternalTargetAliases: ["external-target/C/work/product"],
            processRequiresProductMutationBeforeManagedOutput: true,
            processProductMutationToolNames: [ToolContractCatalog.WorkspaceWriteFile],
            processProductMutationRequiredBranchOutcomeKeys: ["product-repair-applied"],
            processRunId: runId,
            sourceId: "repair");

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Allow, decision.Kind);
    }

    [Fact]
    public async Task Policy_denies_branch_specific_mutation_output_without_canonical_branch_key()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        const string runId = "11111111-2222-3333-4444-555555555555";
        var context = CreateContext(
            ToolContractCatalog.WorkspaceWriteFile,
            ToolInvocationClassification.Mutation,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = $"artifacts/process-runs/{runId}/steps/repair.md",
                ["content"] = "Status: Completed\n\n# Repair"
            },
            allowedExternalTargetAliases: ["external-target/C/work/product"],
            processRequiresProductMutationBeforeManagedOutput: true,
            processProductMutationToolNames: [ToolContractCatalog.WorkspaceWriteFile],
            processProductMutationRequiredBranchOutcomeKeys: ["product-repair-applied"],
            processRunId: runId,
            sourceId: "repair");

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);
        var recoverable = AgentToolPolicyBlockGuard.TryCreateRecoverableDeniedResult(
            ToolContractCatalog.WorkspaceWriteFile,
            decision,
            context,
            out var result);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains("must declare exactly one valid Branch outcome key", decision.Reason, StringComparison.Ordinal);
        Assert.True(recoverable);
        Assert.Contains("branch-selection rule", result, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Policy_allows_mutation_required_completed_handoff_after_product_mutation()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        const string runId = "11111111-2222-3333-4444-555555555555";
        const string primaryRef = $"artifacts/process-runs/{runId}/steps/code-change.md";
        var now = DateTimeOffset.UtcNow;
        var context = CreateContext(
            ToolContractCatalog.WorkspaceWriteFile,
            ToolInvocationClassification.Mutation,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = primaryRef,
                ["content"] = "Status: Completed\n\n# Change set\n\nProduct mutation is complete."
            },
            allowedExternalTargetAliases: ["external-target/C/work/product"],
            processRequiresProductMutationBeforeManagedOutput: true,
            processProductMutationToolNames: [ToolContractCatalog.WorkspaceWriteFile],
            processRunId: runId,
            sourceId: "code-change",
            toolInvocationTraces:
            [
                new AgentToolInvocationTrace(
                    ToolContractCatalog.WorkspaceWriteFile,
                    ToolInvocationClassification.Mutation,
                    1,
                    now,
                    now,
                    true,
                    string.Empty)
                {
                    Signature = "workspace_write_file|path=external-target/C/work/product/src/App/Home.razor"
                }
            ]);

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Allow, decision.Kind);
    }

    [Fact]
    public async Task Policy_does_not_treat_validation_tool_as_product_mutation()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        const string runId = "11111111-2222-3333-4444-555555555555";
        var now = DateTimeOffset.UtcNow;
        var context = CreateContext(
            ToolContractCatalog.WorkspaceWriteFile,
            ToolInvocationClassification.Mutation,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = $"artifacts/process-runs/{runId}/steps/feature-repair.md",
                ["content"] = "Status: Completed\n\n# Repair\n\nValidation passed without source changes."
            },
            allowedExternalTargetAliases: ["external-target/C/work/product"],
            processRequiresProductMutationBeforeManagedOutput: true,
            processProductMutationToolNames: [ToolContractCatalog.WorkspaceWriteFile],
            processRunId: runId,
            sourceId: "feature-repair",
            toolInvocationTraces:
            [
                new AgentToolInvocationTrace(
                    "workspace_dotnet_build",
                    ToolInvocationClassification.Mutation,
                    1,
                    now,
                    now,
                    true,
                    string.Empty)
                {
                    Signature = "workspace_dotnet_build|targetPath=external-target/C/work/product/App.slnx"
                }
            ]);

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
    }

    [Fact]
    public async Task Policy_does_not_treat_product_alias_quoted_in_managed_artifact_as_mutation_target()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        const string runId = "11111111-2222-3333-4444-555555555555";
        const string primaryRef = $"artifacts/process-runs/{runId}/steps/feature-repair.md";
        var now = DateTimeOffset.UtcNow;
        var context = CreateContext(
            ToolContractCatalog.WorkspaceWriteFile,
            ToolInvocationClassification.Mutation,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = primaryRef,
                ["content"] = "Status: Completed\n\nProduct root: external-target/C/work/product"
            },
            allowedExternalTargetAliases: ["external-target/C/work/product"],
            processRequiresProductMutationBeforeManagedOutput: true,
            processProductMutationToolNames: [ToolContractCatalog.WorkspaceWriteFile],
            processRunId: runId,
            sourceId: "feature-repair",
            toolInvocationTraces:
            [
                new AgentToolInvocationTrace(
                    ToolContractCatalog.WorkspaceWriteFile,
                    ToolInvocationClassification.Mutation,
                    1,
                    now,
                    now,
                    true,
                    string.Empty)
                {
                    Signature = $"workspace_write_file|content=Status: Completed Product root: external-target/C/work/product,path={primaryRef}"
                }
            ]);

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
    }

    [Fact]
    public async Task Policy_allows_current_step_primary_output_blocked_with_concrete_evidence_write()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        const string runId = "11111111-2222-3333-4444-555555555555";
        const string primaryRef = $"artifacts/process-runs/{runId}/steps/setup-handoff.md";
        var context = CreateContext(
            ToolContractCatalog.WorkspaceWriteFile,
            ToolInvocationClassification.Mutation,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = primaryRef,
                ["content"] = """
                    Status: Blocked

                    # Setup handoff

                    The required tool workspace_dotnet_build failed with exit code 1.
                    Evidence refs:
                    - artifacts/process-runs/11111111-2222-3333-4444-555555555555/steps/validate-first-build.md
                    """
            },
            processRunId: runId,
            sourceId: "setup-handoff");

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Allow, decision.Kind);
    }

    [Fact]
    public async Task BlockGuard_returns_recoverable_result_for_governed_browser_snapshot_bounds_denial()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            ToolContractCatalog.BrowserSnapshot,
            AgentToolInvocationPolicyMetadata.Classify(ToolContractCatalog.BrowserSnapshot, ProductToolPolicies),
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["depth"] = "4",
                ["boxes"] = "True"
            },
            processStepAllowedOperations: [ProcessOperationContractNames.CaptureRuntimeProof],
            processStepTargetScope: ProcessOperationContractNames.ExternalProductTargetReadOnly);

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);
        var recoverable = AgentToolPolicyBlockGuard.TryCreateRecoverableDeniedResult(
            ToolContractCatalog.BrowserSnapshot,
            decision,
            context,
            out var result);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.True(recoverable);
        Assert.Contains("PolicyDenied", result, StringComparison.Ordinal);
        Assert.Contains("governed browser proof bounds", result, StringComparison.Ordinal);
        Assert.Contains("depth=2 or boxes=false", result, StringComparison.Ordinal);
    }

    [Fact]
    public async Task BlockGuard_does_not_return_recoverable_result_for_browser_snapshot_without_runtime_proof_authorization()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            ToolContractCatalog.BrowserSnapshot,
            AgentToolInvocationPolicyMetadata.Classify(ToolContractCatalog.BrowserSnapshot, ProductToolPolicies),
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["depth"] = "4",
                ["boxes"] = "True"
            },
            processStepAllowedOperations: [ProcessOperationContractNames.ReadProcessContext],
            processStepTargetScope: ProcessOperationContractNames.ExternalProductTargetReadOnly);

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);
        var recoverable = AgentToolPolicyBlockGuard.TryCreateRecoverableDeniedResult(
            ToolContractCatalog.BrowserSnapshot,
            decision,
            context,
            out var result);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.False(recoverable);
        Assert.Equal(string.Empty, result);
    }

    [Fact]
    public void BlockGuard_does_not_return_recoverable_result_for_mutation_denial()
    {
        var decision = ToolInvocationPolicyDecision.Deny(
            "workspace_write_file|path=external-target/C/programovani/dotnet/output/Program.cs",
            "Read-only external-target roots cannot be mutated.");
        var context = CreateContext(
            "workspace_write_file",
            ToolInvocationClassification.Mutation,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: true,
            readOnlyExternalTargetAliases: ["external-target/C/programovani/dotnet/output"],
            processStepTargetScope: ProcessOperationContractNames.ExternalProductTargetReadOnly);

        var recoverable = AgentToolPolicyBlockGuard.TryCreateRecoverableDeniedResult(
            "workspace_write_file",
            decision,
            context,
            out var result);

        Assert.False(recoverable);
        Assert.Equal(string.Empty, result);
    }

    [Fact]
    public void BlockGuard_returns_recoverable_result_for_governed_workspace_boundary_mutation_denial()
    {
        var decision = ToolInvocationPolicyDecision.Deny(
            "workspace_dotnet_new|name=Calculator,parentDirectory=external-target/C/programovani/dotnet,template=sln",
            "Governed process runs may only access external-target paths grounded by the current run. The requested external-target path is outside the current run boundary; current-run roots: external-target/C/programovani/dotnet/calculator-output.");
        var context = CreateContext(
            ToolContractCatalog.WorkspaceDotNetNew,
            ToolInvocationClassification.Mutation,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: true,
            allowedExternalTargetAliases: ["external-target/C/programovani/dotnet/calculator-output"],
            processStepTargetScope: ProcessOperationContractNames.ExternalProductTargetMutable);

        var recoverable = AgentToolPolicyBlockGuard.TryCreateRecoverableDeniedResult(
            ToolContractCatalog.WorkspaceDotNetNew,
            decision,
            context,
            out var result);

        Assert.True(recoverable);
        Assert.Contains("PolicyDenied", result, StringComparison.Ordinal);
        Assert.Contains("wrong tool argument", result, StringComparison.Ordinal);
        Assert.Contains("external-target/C/programovani/dotnet/calculator-output", result, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EvaluateAsync_denies_governed_script_with_external_target_alias_literal()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            AgentToolInvocationPolicyMetadata.WorkspacePowerShellRunScript,
            ToolInvocationClassification.Mutation,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            allowedExternalTargetAliases: ["external-target/C/programovani/dotnet/output"],
            processStepTargetScope: ProcessOperationContractNames.ExternalProductTargetMutable,
            inspectedScriptContent: "dotnet new blazorwasm -o 'external-target/C/programovani/dotnet/output/src/TetrisGame'",
            scriptSideEffectManifestJson: CreateSideEffectManifest(
                GovernedScriptSideEffectMode.ProductMutation,
                declaredWritePaths: ["external-target/C/programovani/dotnet/output/src/TetrisGame"]));

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains("must not use external-target aliases as literal OS paths", decision.Reason, StringComparison.Ordinal);
        Assert.Contains("workspace_dotnet_new", decision.Reason, StringComparison.Ordinal);
        Assert.Contains("native absolute ProductRoot", decision.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void BlockGuard_does_not_reclassify_allowed_tool_exceptions()
    {
        var decision = ToolInvocationPolicyDecision.Allow("workspace_read_file|path=artifact.md");

        AgentToolPolicyBlockGuard.ThrowIfBlocked(
            "workspace_read_file",
            decision,
            hasEffectiveApprovalPath: false);

        var exception = Assert.Throws<InvalidOperationException>(ThrowToolException);

        Assert.IsNotType<AgentToolPolicyBlockedException>(exception);
        Assert.Equal("Tool implementation failed.", exception.Message);

        static void ThrowToolException()
        {
            throw new InvalidOperationException("Tool implementation failed.");
        }
    }

    [Theory]
    [InlineData("workspace_list_directory", ToolInvocationClassification.Read)]
    [InlineData("workspace_hash_path", ToolInvocationClassification.Read)]
    [InlineData("workspace_zip_path", ToolInvocationClassification.Mutation)]
    [InlineData("workspace_unzip_archive", ToolInvocationClassification.Mutation)]
    [InlineData("workspace_write_file", ToolInvocationClassification.Mutation)]
    [InlineData("workspace_write_spreadsheet", ToolInvocationClassification.Mutation)]
    [InlineData("workspace_read_spreadsheet_range", ToolInvocationClassification.Read)]
    [InlineData("workspace_spreadsheet_function_catalog", ToolInvocationClassification.Read)]
    [InlineData("workspace_dotnet_test", ToolInvocationClassification.Validation)]
    [InlineData("provider-native-web-search", ToolInvocationClassification.HostedProviderNative)]
    [InlineData("mcp_project_query", ToolInvocationClassification.LocalMcp)]
    [InlineData("hosted_mcp_project_query", ToolInvocationClassification.HostedMcp)]
    [InlineData("workspace_read_file", ToolInvocationClassification.Read)]
    [InlineData(AgentToolInvocationPolicyMetadata.LoadSkill, ToolInvocationClassification.Read)]
    [InlineData(AgentToolInvocationPolicyMetadata.ReadSkillResource, ToolInvocationClassification.Read)]
    [InlineData(AgentToolInvocationPolicyMetadata.RunSkillScript, ToolInvocationClassification.Mutation)]
    [InlineData(ProcessCompatibilityToolPolicy.ProcessesTemplateImport, ToolInvocationClassification.Mutation)]
    [InlineData(ProcessCompatibilityToolPolicy.ProcessesTemplateBaselineScenariosList, ToolInvocationClassification.Read)]
    [InlineData(ProcessCompatibilityToolPolicy.ProcessesTemplateLiveRunProfilesList, ToolInvocationClassification.Read)]
    [InlineData(ProjectStructureToolPolicy.ProjectStructureRead, ToolInvocationClassification.Read)]
    [InlineData(ProjectStructureToolPolicy.ProjectStructureNodeCreate, ToolInvocationClassification.Mutation)]
    [InlineData("project_structure_unregistered_mutation", ToolInvocationClassification.Unknown)]
    [InlineData("processes_unregistered_mutation", ToolInvocationClassification.Unknown)]
    public void Classify_returns_expected_tool_classification(string toolName, ToolInvocationClassification expected)
    {
        var classification = AgentToolInvocationPolicyMetadata.Classify(toolName, ProductToolPolicies);

        Assert.Equal(expected, classification);
    }

    [Theory]
    [InlineData("workspace_unregistered_side_effect")]
    [InlineData("browser_unregistered_side_effect")]
    [InlineData("arbitrary_unregistered_tool")]
    public void Classify_does_not_fallback_unknown_tools_to_read(string toolName)
    {
        var classification = AgentToolInvocationPolicyMetadata.Classify(toolName, ProductToolPolicies);

        Assert.Equal(ToolInvocationClassification.Unknown, classification);
    }

    [Fact]
    public void ToolPolicyMetadata_classifies_high_risk_catalog_tools_explicitly()
    {
        Assert.Equal(ToolInvocationClassification.Mutation, AgentToolInvocationPolicyMetadata.Classify(ToolContractCatalog.WorkspaceCommandRun, ProductToolPolicies));
        Assert.True(AgentToolInvocationPolicyMetadata.RequiresApprovalByDefault(ToolContractCatalog.WorkspaceCommandRun, ProductToolPolicies));
        Assert.True(AgentToolInvocationPolicyMetadata.IsMutationTool(ToolContractCatalog.WorkspaceCommandRun, ProductToolPolicies));

        Assert.Equal(ToolInvocationClassification.Mutation, AgentToolInvocationPolicyMetadata.Classify(ToolContractCatalog.LocalMcpLaunch, ProductToolPolicies));
        Assert.True(AgentToolInvocationPolicyMetadata.RequiresApprovalByDefault(ToolContractCatalog.LocalMcpLaunch, ProductToolPolicies));
        Assert.True(AgentToolInvocationPolicyMetadata.IsMutationTool(ToolContractCatalog.LocalMcpLaunch, ProductToolPolicies));

        Assert.Equal(ToolInvocationClassification.Validation, AgentToolInvocationPolicyMetadata.Classify(ToolContractCatalog.BrowserClick, ProductToolPolicies));
        Assert.False(AgentToolInvocationPolicyMetadata.RequiresApprovalByDefault(ToolContractCatalog.BrowserClick, ProductToolPolicies));
        Assert.False(AgentToolInvocationPolicyMetadata.IsMutationTool(ToolContractCatalog.BrowserClick, ProductToolPolicies));

        Assert.Equal(ToolInvocationClassification.Validation, AgentToolInvocationPolicyMetadata.Classify(ToolContractCatalog.BrowserTakeScreenshot, ProductToolPolicies));
        Assert.Equal(ToolInvocationClassification.Validation, AgentToolInvocationPolicyMetadata.Classify(ToolContractCatalog.BrowserWaitFor, ProductToolPolicies));
        Assert.False(AgentToolInvocationPolicyMetadata.RequiresApprovalByDefault(ToolContractCatalog.BrowserWaitFor, ProductToolPolicies));
        Assert.False(AgentToolInvocationPolicyMetadata.IsMutationTool(ToolContractCatalog.BrowserWaitFor, ProductToolPolicies));
        Assert.Equal(ToolInvocationClassification.Read, AgentToolInvocationPolicyMetadata.Classify(ToolContractCatalog.WorkspaceAnalyzeImage, ProductToolPolicies));
        Assert.False(AgentToolInvocationPolicyMetadata.RequiresApprovalByDefault(ToolContractCatalog.WorkspaceAnalyzeImage, ProductToolPolicies));
        Assert.False(AgentToolInvocationPolicyMetadata.IsMutationTool(ToolContractCatalog.WorkspaceAnalyzeImage, ProductToolPolicies));
        Assert.Equal(ToolInvocationClassification.Read, AgentToolInvocationPolicyMetadata.Classify(ToolContractCatalog.WorkspaceAnalyzeImages, ProductToolPolicies));
        Assert.False(AgentToolInvocationPolicyMetadata.RequiresApprovalByDefault(ToolContractCatalog.WorkspaceAnalyzeImages, ProductToolPolicies));
        Assert.False(AgentToolInvocationPolicyMetadata.IsMutationTool(ToolContractCatalog.WorkspaceAnalyzeImages, ProductToolPolicies));
        Assert.Equal(ToolInvocationClassification.Validation, AgentToolInvocationPolicyMetadata.Classify(ToolContractCatalog.WorkspaceConvertDocument, ProductToolPolicies));
        Assert.False(AgentToolInvocationPolicyMetadata.RequiresApprovalByDefault(ToolContractCatalog.WorkspaceConvertDocument, ProductToolPolicies));
        Assert.False(AgentToolInvocationPolicyMetadata.IsMutationTool(ToolContractCatalog.WorkspaceConvertDocument, ProductToolPolicies));
        Assert.Equal(ToolInvocationClassification.Mutation, AgentToolInvocationPolicyMetadata.Classify(ToolContractCatalog.WorkspaceWriteSpreadsheet, ProductToolPolicies));
        Assert.True(AgentToolInvocationPolicyMetadata.RequiresApprovalByDefault(ToolContractCatalog.WorkspaceWriteSpreadsheet, ProductToolPolicies));
        Assert.True(AgentToolInvocationPolicyMetadata.IsMutationTool(ToolContractCatalog.WorkspaceWriteSpreadsheet, ProductToolPolicies));
        Assert.Equal(ToolInvocationClassification.Read, AgentToolInvocationPolicyMetadata.Classify(ToolContractCatalog.WorkspaceSpreadsheetFunctionCatalog, ProductToolPolicies));
        Assert.False(AgentToolInvocationPolicyMetadata.RequiresApprovalByDefault(ToolContractCatalog.WorkspaceSpreadsheetFunctionCatalog, ProductToolPolicies));
        Assert.Equal(ToolInvocationClassification.Validation, AgentToolInvocationPolicyMetadata.Classify(ToolContractCatalog.WorkspaceDotNetStop, ProductToolPolicies));
        Assert.Equal(ToolInvocationClassification.Read, AgentToolInvocationPolicyMetadata.Classify(ToolContractCatalog.WorkspaceExecutionBoundary, ProductToolPolicies));
    }

    [Fact]
    public async Task EvaluateAsync_allows_known_finalizer_tools_without_approval_or_process_operation()
    {
        var policy = new DefaultAgentToolInvocationPolicy();

        foreach (var toolName in ToolContractCatalog.FinalizerToolNames)
        {
            var context = CreateContext(
                toolName,
                AgentToolInvocationPolicyMetadata.Classify(toolName, ProductToolPolicies),
                isKnownTool: ToolContractCatalog.IsKnownToolName(toolName),
                autoApprovalAllowed: false,
                approvalWrapperAvailable: false,
                processStepAllowedOperations: [],
                processStepTargetScope: "ExternalProductTargetMutable");

            var decision = await policy.EvaluateAsync(context, CancellationToken.None);

            Assert.Equal(ToolInvocationClassification.Read, context.Classification);
            Assert.Equal(ToolInvocationDecisionKind.Allow, decision.Kind);
            Assert.False(AgentToolInvocationPolicyMetadata.RequiresApprovalByDefault(toolName, ProductToolPolicies));
        }
    }

    [Fact]
    public async Task EvaluateAsync_denies_command_run_without_execute_external_action_operation()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            ToolContractCatalog.WorkspaceCommandRun,
            AgentToolInvocationPolicyMetadata.Classify(ToolContractCatalog.WorkspaceCommandRun, ProductToolPolicies),
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            processStepAllowedOperations:
            [
                "ReadProcessContext",
                "RunValidation"
            ],
            processStepTargetScope: "ExternalProductTargetReadOnly");

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains("ExecuteExternalAction", decision.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void ToolCapabilityRegistry_registers_every_known_catalog_tool()
    {
        var registeredToolNames = ToolCapabilityRegistry.Capabilities
            .Select(capability => capability.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var missingToolNames = ToolContractCatalog.KnownToolNames
            .Select(ToolContractCatalog.NormalizeToolName)
            .Where(toolName => !registeredToolNames.Contains(toolName))
            .OrderBy(toolName => toolName, StringComparer.Ordinal)
            .ToArray();

        Assert.Empty(missingToolNames);
        Assert.Equal(registeredToolNames.Count, ToolCapabilityRegistry.Capabilities.Count);
    }

    [Fact]
    public void ToolCapabilityRegistry_declares_static_operation_requirements_for_high_risk_tools()
    {
        Assert.True(ToolCapabilityRegistry.TryResolve(ToolContractCatalog.WorkspaceCommandRun, out var commandRun));
        Assert.Equal(ToolCapabilityOperationRequirementKind.Static, commandRun.OperationRequirementKind);
        Assert.Contains(commandRun.OperationRequirements, requirement =>
            requirement.AnyOf.Contains("ExecuteExternalAction", StringComparer.Ordinal));

        Assert.True(ToolCapabilityRegistry.TryResolve(ToolContractCatalog.LocalMcpLaunch, out var localMcpLaunch));
        Assert.Equal(ToolCapabilityOperationRequirementKind.Static, localMcpLaunch.OperationRequirementKind);
        Assert.Contains(localMcpLaunch.OperationRequirements, requirement =>
            requirement.AnyOf.Contains("ExecuteExternalAction", StringComparer.Ordinal));

        Assert.True(ToolCapabilityRegistry.TryResolve(ToolContractCatalog.BrowserClick, out var browserClick));
        Assert.Equal(ToolCapabilityOperationRequirementKind.Static, browserClick.OperationRequirementKind);
        Assert.Contains(browserClick.OperationRequirements, requirement =>
            requirement.AnyOf.Contains("CaptureRuntimeProof", StringComparer.Ordinal));

        Assert.True(ToolCapabilityRegistry.TryResolve(ToolContractCatalog.BrowserWaitFor, out var browserWaitFor));
        Assert.Equal(ToolCapabilityOperationRequirementKind.Static, browserWaitFor.OperationRequirementKind);
        Assert.Contains(browserWaitFor.OperationRequirements, requirement =>
            requirement.AnyOf.Contains("CaptureRuntimeProof", StringComparer.Ordinal));

        Assert.True(ToolCapabilityRegistry.TryResolve(ToolContractCatalog.WorkspaceAnalyzeImage, out var analyzeImage));
        Assert.Equal(ToolCapabilityOperationRequirementKind.Static, analyzeImage.OperationRequirementKind);
        Assert.Contains(analyzeImage.OperationRequirements, requirement =>
            requirement.AnyOf.Contains("CaptureRuntimeProof", StringComparer.Ordinal));

        Assert.True(ToolCapabilityRegistry.TryResolve(ToolContractCatalog.WorkspaceAnalyzeImages, out var analyzeImages));
        Assert.Equal(ToolCapabilityOperationRequirementKind.Static, analyzeImages.OperationRequirementKind);
        Assert.Contains(analyzeImages.OperationRequirements, requirement =>
            requirement.AnyOf.Contains("CaptureRuntimeProof", StringComparer.Ordinal));

        Assert.True(ToolCapabilityRegistry.TryResolve(ToolContractCatalog.WorkspaceConvertDocument, out var convertDocument));
        Assert.Equal(ToolCapabilityOperationRequirementKind.Static, convertDocument.OperationRequirementKind);
        Assert.Contains(convertDocument.OperationRequirements, requirement =>
            requirement.AnyOf.Contains("ReadProjectStructure", StringComparer.Ordinal) &&
            requirement.AnyOf.Contains("WriteManagedProcessArtifacts", StringComparer.Ordinal));

        Assert.True(ToolCapabilityRegistry.TryResolve(ToolContractCatalog.WorkspaceDotNetStop, out var dotnetStop));
        Assert.Equal(ToolCapabilityOperationRequirementKind.Static, dotnetStop.OperationRequirementKind);
        Assert.Contains(dotnetStop.OperationRequirements, requirement =>
            requirement.AnyOf.Contains("LaunchRuntime", StringComparer.Ordinal) &&
            requirement.AnyOf.Contains("CaptureRuntimeProof", StringComparer.Ordinal));

        Assert.True(ToolCapabilityRegistry.TryResolve(ToolContractCatalog.WorkspaceWriteSpreadsheet, out var writeSpreadsheet));
        Assert.Equal(ToolCapabilityOperationRequirementKind.WorkspaceFileMutation, writeSpreadsheet.OperationRequirementKind);
    }

    [Fact]
    public void ToolCapabilityRegistry_declares_side_effect_target_scope_and_proof_metadata()
    {
        Assert.True(ToolCapabilityRegistry.TryResolve(ToolContractCatalog.WorkspaceCommandRun, out var commandRun));
        Assert.Equal(ToolCapabilitySideEffectKind.LocalProcessExecution, commandRun.SideEffectKind);
        Assert.True(commandRun.CanExecuteExternalAction);
        Assert.Contains(ProcessOperationContractNames.ExternalActionControlled, commandRun.TargetScopeRequirements);
        Assert.Equal(ToolCapabilityIdempotencyDescriptor.ExternalSideEffect, commandRun.IdempotencyDescriptor);

        Assert.True(ToolCapabilityRegistry.TryResolve(ToolContractCatalog.WorkspaceWriteFile, out var writeFile));
        Assert.True(writeFile.CanMutateProduct);
        Assert.True(writeFile.CanWriteManagedArtifact);
        Assert.Contains(ProcessOperationContractNames.ManagedProcessArtifactsOnly, writeFile.TargetScopeRequirements);
        Assert.Contains(ProcessOperationContractNames.ExternalProductTargetMutable, writeFile.TargetScopeRequirements);

        Assert.True(ToolCapabilityRegistry.TryResolve(ToolContractCatalog.WorkspaceWriteSpreadsheet, out var writeSpreadsheet));
        Assert.True(writeSpreadsheet.CanMutateProduct);
        Assert.True(writeSpreadsheet.CanWriteManagedArtifact);
        Assert.Contains(ProcessOperationContractNames.ManagedProcessArtifactsOnly, writeSpreadsheet.TargetScopeRequirements);

        Assert.True(ToolCapabilityRegistry.TryResolve(ToolContractCatalog.BrowserClick, out var browserClick));
        Assert.Equal(ToolCapabilityBrowserProofRole.Interaction, browserClick.BrowserProofRole);
        Assert.False(browserClick.CanMutateProduct);
        Assert.True(browserClick.CanReadExternalTarget);
        Assert.Contains(ProcessOperationContractNames.ExternalProductTargetReadOnly, browserClick.TargetScopeRequirements);

        Assert.True(ToolCapabilityRegistry.TryResolve(ToolContractCatalog.BrowserTakeScreenshot, out var screenshot));
        Assert.Equal(ToolCapabilityBrowserProofRole.EvidenceCapture, screenshot.BrowserProofRole);

        Assert.True(ToolCapabilityRegistry.TryResolve(ToolContractCatalog.BrowserWaitFor, out var browserWaitFor));
        Assert.Equal(ToolCapabilityBrowserProofRole.Observation, browserWaitFor.BrowserProofRole);
        Assert.False(browserWaitFor.CanMutateProduct);
        Assert.True(browserWaitFor.CanReadExternalTarget);
        Assert.Contains(ProcessOperationContractNames.ExternalProductTargetReadOnly, browserWaitFor.TargetScopeRequirements);

        Assert.True(ToolCapabilityRegistry.TryResolve(ToolContractCatalog.WorkspaceDotNetStop, out var dotnetStop));
        Assert.Equal(ToolCapabilitySideEffectKind.RuntimeLaunch, dotnetStop.SideEffectKind);
        Assert.False(dotnetStop.CanMutateProduct);
        Assert.Contains(ProcessOperationContractNames.ExternalProductTargetReadOnly, dotnetStop.TargetScopeRequirements);
    }

    [Fact]
    public void ProjectStructureToolInventory_classifies_all_runtime_project_structure_tools()
    {
        var expectedReadTools = new[]
        {
            ProjectStructureToolPolicy.ProjectStructureProjectsList,
            ProjectStructureToolPolicy.ProjectStructureProjectDefinitionGet,
            ProjectStructureToolPolicy.ProjectStructureHierarchyGet,
            ProjectStructureToolPolicy.ProjectStructureRead,
            ProjectStructureToolPolicy.ProjectStructureNodeCatalog,
            ProjectStructureToolPolicy.ProjectStructureChecklist,
            ProjectStructureToolPolicy.ProjectStructureDependenciesQuery,
            ProjectStructureToolPolicy.ProjectPlanSummaryGet,
            ProjectStructureToolPolicy.ProjectStructureAssetGet,
            ProjectStructureToolPolicy.ProjectStructureAssetContentGet,
            ProjectStructureToolPolicy.ProjectStructureAssetTextGet,
            ProjectStructureToolPolicy.ProjectStructureAssetImageAnalyze,
            ProjectStructureToolPolicy.ProjectStructureNodeWorkflowAddOptions,
            ProjectStructureToolPolicy.ProjectStructureNodeWorkflowStatusGet,
            ProjectStructureToolPolicy.ProjectStructureKnowledgeQuery,
            ProjectStructureToolPolicy.ProjectStructureAnalyticsQuery,
            ProjectStructureToolPolicy.ProjectStructureLeaseGet
        };
        var expectedMutationTools = new[]
        {
            ProjectStructureToolPolicy.ProjectStructureProjectCreate,
            ProjectStructureToolPolicy.ProjectStructureProjectUpdate,
            ProjectStructureToolPolicy.ProjectStructureSubprojectCreate,
            ProjectStructureToolPolicy.ProjectStructureSubprojectLink,
            ProjectStructureToolPolicy.ProjectStructureNodesToNewSubproject,
            ProjectStructureToolPolicy.ProjectTaskCreate,
            ProjectStructureToolPolicy.ProjectTaskUpdate,
            ProjectStructureToolPolicy.ProjectTaskResourceAttach,
            ProjectStructureToolPolicy.ProjectStructureDependencyLink,
            ProjectStructureToolPolicy.ProjectStructureDependencyUnlink,
            ProjectStructureToolPolicy.ProjectStructureNodeCreate,
            ProjectStructureToolPolicy.ProjectStructureNodeUpdate,
            ProjectStructureToolPolicy.ProjectStructureNodeTypeUpdate,
            ProjectStructureToolPolicy.ProjectStructureNodeMetadataUpdate,
            ProjectStructureToolPolicy.ProjectStructureNodesStatusUpdate,
            ProjectStructureToolPolicy.ProjectStructureNodeStatusUpdate,
            ProjectStructureToolPolicy.ProjectStructureNodesProgressUpdate,
            ProjectStructureToolPolicy.ProjectStructureNodeProgressUpdate,
            ProjectStructureToolPolicy.ProjectStructureNodesMarkerUpdate,
            ProjectStructureToolPolicy.ProjectStructureNodeMarkerUpdate,
            ProjectStructureToolPolicy.ProjectStructureNodesPriorityUpdate,
            ProjectStructureToolPolicy.ProjectStructureNodePriorityUpdate,
            ProjectStructureToolPolicy.ProjectStructureNodeMove,
            ProjectStructureToolPolicy.ProjectStructureNodeRecompose,
            ProjectStructureToolPolicy.ProjectStructureNodeReparent,
            ProjectStructureToolPolicy.ProjectStructureNodesCopy,
            ProjectStructureToolPolicy.ProjectStructureNodeDescendantsToProjectMove,
            ProjectStructureToolPolicy.ProjectStructureNodeCommandExecute,
            ProjectStructureToolPolicy.ProjectStructureNodeProcessDefinitionLink,
            ProjectStructureToolPolicy.ProjectStructureNodeProcessStart,
            ProjectStructureToolPolicy.ProjectStructureProcessSubprocessLaunch,
            ProjectStructureToolPolicy.ProjectStructureNodeWorkflowDefinitionCreate,
            ProjectStructureToolPolicy.ProjectStructureNodeWorkflowStart,
            ProjectStructureToolPolicy.ProjectStructureNodeDelete,
            ProjectStructureToolPolicy.ProjectStructureNodesDelete,
            ProjectStructureToolPolicy.ProjectStructureApprovalRequest,
            ProjectStructureToolPolicy.ProjectStructureAssetCreate,
            ProjectStructureToolPolicy.ProjectStructureAssetCreateRevision,
            ProjectStructureToolPolicy.ProjectStructureLinkCreate,
            ProjectStructureToolPolicy.ProjectStructureLinkUnlink,
            ProjectStructureToolPolicy.ProjectStructureImport,
            ProjectStructureToolPolicy.ProjectStructureProjectLeaseAcquire,
            ProjectStructureToolPolicy.ProjectStructureRepoBranchLeaseAcquire,
            ProjectStructureToolPolicy.ProjectStructureLeaseRenew,
            ProjectStructureToolPolicy.ProjectStructureLeaseRelease
        };

        Assert.Equal(expectedReadTools.Order(StringComparer.Ordinal), ProjectStructureToolPolicy.ReadTools.Order(StringComparer.Ordinal));
        Assert.Equal(expectedMutationTools.Order(StringComparer.Ordinal), ProjectStructureToolPolicy.MutationTools.Order(StringComparer.Ordinal));
        foreach (var toolName in expectedReadTools)
        {
            Assert.Equal(ToolInvocationClassification.Read, AgentToolInvocationPolicyMetadata.Classify(toolName, ProductToolPolicies));
            Assert.False(AgentToolInvocationPolicyMetadata.RequiresApprovalByDefault(toolName, ProductToolPolicies));
        }

        foreach (var toolName in expectedMutationTools)
        {
            Assert.Equal(ToolInvocationClassification.Mutation, AgentToolInvocationPolicyMetadata.Classify(toolName, ProductToolPolicies));
            Assert.True(AgentToolInvocationPolicyMetadata.RequiresApprovalByDefault(toolName, ProductToolPolicies));
            Assert.True(ProjectStructureToolPolicy.IsMutation(toolName));
        }
    }

    [Fact]
    public void ProcessToolInventory_registers_every_process_tool_in_catalog_and_capability_registry()
    {
        var expectedProcessTools = new[]
        {
            ProcessCompatibilityToolPolicy.ProcessesDefinitionSave,
            ProcessCompatibilityToolPolicy.ProcessesDefinitionRoleAdd,
            ProcessCompatibilityToolPolicy.ProcessesDefinitionPublish,
            ProcessCompatibilityToolPolicy.ProcessesDefinitionDelete,
            ProcessCompatibilityToolPolicy.ProcessesDefinitionImport,
            ProcessCompatibilityToolPolicy.ProcessesRunStart,
            ProcessCompatibilityToolPolicy.ProcessesStepTransition,
            ProcessCompatibilityToolPolicy.ProcessesAssignmentResolve,
            ProcessCompatibilityToolPolicy.ProcessesArtifactRecord,
            ProcessCompatibilityToolPolicy.ProcessesTemplateImport,
            ProcessCompatibilityToolPolicy.ProcessesDefinitionsList,
            ProcessCompatibilityToolPolicy.ProcessesDefinitionEditorGet,
            ProcessCompatibilityToolPolicy.ProcessesDefinitionExport,
            ProcessCompatibilityToolPolicy.ProcessesRunsList,
            ProcessCompatibilityToolPolicy.ProcessesRunDetailGet,
            ProcessCompatibilityToolPolicy.ProcessesAnalyticsGet,
            ProcessCompatibilityToolPolicy.ProcessesPartyOptionsList,
            ProcessCompatibilityToolPolicy.ProcessesExecutorOptionsList,
            ProcessCompatibilityToolPolicy.ProcessesTemplatesList,
            ProcessCompatibilityToolPolicy.ProcessesTemplateGet,
            ProcessCompatibilityToolPolicy.ProcessesTemplateMermaidGet,
            ProcessCompatibilityToolPolicy.ProcessesTemplateBaselineScenariosList,
            ProcessCompatibilityToolPolicy.ProcessesTemplateLiveRunProfilesList
        };

        Assert.Equal(23, expectedProcessTools.Length);
        Assert.Equal(
            expectedProcessTools.Length,
            expectedProcessTools.Distinct(StringComparer.OrdinalIgnoreCase).Count());

        foreach (var toolName in expectedProcessTools)
        {
            Assert.Contains(toolName, ProductToolPolicies.Capabilities.Select(policy => policy.Name));
            Assert.True(ProductToolPolicies.TryResolve(toolName, out var capability), toolName);
            Assert.Equal(AgentToolInvocationPolicyMetadata.Classify(toolName, ProductToolPolicies), capability.Classification);
            Assert.Equal(AgentToolInvocationPolicyMetadata.RequiresApprovalByDefault(toolName, ProductToolPolicies), capability.RequiresApprovalByDefault);
        }
    }

    [Theory]
    [MemberData(nameof(ProcessMutationTools))]
    public async Task EvaluateAsync_requires_approval_for_process_mutation_tools(string toolName)
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            toolName,
            AgentToolInvocationPolicyMetadata.Classify(toolName, ProductToolPolicies),
            isKnownTool: true,
            autoApprovalAllowed: false,
            approvalWrapperAvailable: true,
            approvalWrapperEffectiveForProvider: true);

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationClassification.Mutation, context.Classification);
        Assert.Equal(ToolInvocationDecisionKind.RequireApproval, decision.Kind);
        Assert.True(AgentToolInvocationPolicyMetadata.RequiresApprovalByDefault(toolName, ProductToolPolicies));
        Assert.True(AgentToolInvocationPolicyMetadata.IsMutationTool(toolName, ProductToolPolicies));
    }

    [Theory]
    [MemberData(nameof(ProcessReadTools))]
    public async Task EvaluateAsync_allows_process_read_tools_without_approval(string toolName)
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            toolName,
            AgentToolInvocationPolicyMetadata.Classify(toolName, ProductToolPolicies),
            isKnownTool: true,
            autoApprovalAllowed: false,
            approvalWrapperAvailable: false);

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationClassification.Read, context.Classification);
        Assert.Equal(ToolInvocationDecisionKind.Allow, decision.Kind);
        Assert.False(AgentToolInvocationPolicyMetadata.RequiresApprovalByDefault(toolName, ProductToolPolicies));
        Assert.False(AgentToolInvocationPolicyMetadata.IsMutationTool(toolName, ProductToolPolicies));
    }

    [Fact]
    public async Task EvaluateAsync_denies_unbounded_governed_browser_snapshot()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            "browser_snapshot",
            ToolInvocationClassification.Read,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["depth"] = "20",
                ["boxes"] = "True"
            });

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains("depth", decision.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task EvaluateAsync_allows_bounded_governed_browser_snapshot()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            "browser_snapshot",
            ToolInvocationClassification.Read,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["depth"] = "2",
                ["boxes"] = "False"
            });

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Allow, decision.Kind);
    }

    [Fact]
    public async Task EvaluateAsync_allows_bounded_boxed_governed_browser_snapshot()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            "browser_snapshot",
            ToolInvocationClassification.Read,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["depth"] = "2",
                ["boxes"] = "True"
            },
            processStepAllowedOperations:
            [
                "ReadProcessContext",
                "CaptureRuntimeProof"
            ],
            processStepTargetScope: "ExternalProductTargetReadOnly");

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Allow, decision.Kind);
    }

    [Fact]
    public async Task EvaluateAsync_denies_validation_without_run_validation_operation()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            "workspace_dotnet_test",
            ToolInvocationClassification.Validation,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            processAllowsProductMutation: false,
            processStepAllowedOperations:
            [
                "ReadProcessContext",
                "WriteManagedProcessArtifacts"
            ],
            processStepTargetScope: "ManagedProcessArtifactsOnly");

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains("RunValidation", decision.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EvaluateAsync_allows_validation_when_run_validation_operation_is_allowed()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            "workspace_dotnet_test",
            ToolInvocationClassification.Validation,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            processAllowsProductMutation: false,
            processStepAllowedOperations:
            [
                "ReadProcessContext",
                "RunValidation",
                "CaptureRuntimeProof"
            ],
            processStepTargetScope: "ExternalProductTargetReadOnly");

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Allow, decision.Kind);
    }

    [Fact]
    public async Task EvaluateAsync_allows_bounded_dotnet_run_with_run_validation_operation()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            "workspace_dotnet_run",
            ToolInvocationClassification.Validation,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            processAllowsProductMutation: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["keepAlive"] = "False",
                ["lifetimeScope"] = "ExecutionRun"
            },
            processStepAllowedOperations:
            [
                "ReadProcessContext",
                "RunValidation"
            ],
            processStepTargetScope: "ExternalProductTargetReadOnly");

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Allow, decision.Kind);
    }

    [Fact]
    public async Task EvaluateAsync_denies_kept_alive_runtime_launch_without_launch_runtime_operation()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            "workspace_dotnet_run",
            ToolInvocationClassification.Validation,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            processAllowsProductMutation: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["keepAlive"] = "True",
                ["lifetimeScope"] = "ExecutionRun"
            },
            processStepAllowedOperations:
            [
                "ReadProcessContext",
                "RunValidation"
            ],
            processStepTargetScope: "ExternalProductTargetReadOnly");

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains("LaunchRuntime", decision.Reason, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("artifacts/process-runs/dotnet-run/20260616/startup.json")]
    [InlineData("artifacts/scopes/organization/e5df9ad633dbc6974a0678a74976013c/process-runs/dotnet-run/20260616/startup.json")]
    public async Task EvaluateAsync_allows_dotnet_stop_with_runtime_proof_operation(string startupReceiptPath)
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            "workspace_dotnet_stop",
            ToolInvocationClassification.Validation,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            processAllowsProductMutation: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["startupReceiptPath"] = startupReceiptPath
            },
            processStepAllowedOperations:
            [
                "ReadProcessContext",
                "CaptureRuntimeProof"
            ],
            processStepTargetScope: "ExternalProductTargetReadOnly");

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Allow, decision.Kind);
    }

    [Theory]
    [InlineData(ToolContractCatalog.BrowserNavigate)]
    [InlineData(ToolContractCatalog.BrowserClick)]
    [InlineData(ToolContractCatalog.BrowserPressKey)]
    [InlineData(ToolContractCatalog.BrowserType)]
    [InlineData(ToolContractCatalog.BrowserWaitFor)]
    [InlineData(ToolContractCatalog.BrowserClose)]
    [InlineData(ToolContractCatalog.BrowserHover)]
    public async Task EvaluateAsync_denies_browser_tools_without_capture_runtime_proof_operation(string toolName)
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            toolName,
            AgentToolInvocationPolicyMetadata.Classify(toolName, ProductToolPolicies),
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            processAllowsProductMutation: false,
            processStepAllowedOperations:
            [
                "ReadProcessContext",
                "RunValidation"
            ],
            processStepTargetScope: "ExternalProductTargetReadOnly");

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains("CaptureRuntimeProof", decision.Reason, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(ToolContractCatalog.BrowserNavigate)]
    [InlineData(ToolContractCatalog.BrowserClick)]
    [InlineData(ToolContractCatalog.BrowserPressKey)]
    [InlineData(ToolContractCatalog.BrowserType)]
    [InlineData(ToolContractCatalog.BrowserWaitFor)]
    [InlineData(ToolContractCatalog.BrowserClose)]
    [InlineData(ToolContractCatalog.BrowserHover)]
    public async Task EvaluateAsync_allows_browser_tools_with_capture_runtime_proof_operation(string toolName)
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            toolName,
            AgentToolInvocationPolicyMetadata.Classify(toolName, ProductToolPolicies),
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            processAllowsProductMutation: false,
            processStepAllowedOperations:
            [
                "ReadProcessContext",
                "CaptureRuntimeProof"
            ],
            processStepTargetScope: "ExternalProductTargetReadOnly");

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Allow, decision.Kind);
    }

    [Fact]
    public async Task EvaluateAsync_allows_artifact_only_write_under_current_run_artifacts()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            "workspace_write_file",
            ToolInvocationClassification.Mutation,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            processAllowsProductMutation: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = "artifacts/process-runs/process-run-001/evidence/report.md"
            },
            processStepAllowedOperations:
            [
                "ReadProcessContext",
                "WriteManagedProcessArtifacts"
            ],
            processStepTargetScope: "ManagedProcessArtifactsOnly");

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Allow, decision.Kind);
    }

    [Fact]
    public async Task EvaluateAsync_allows_artifact_only_write_under_process_artifacts()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            "workspace_write_file",
            ToolInvocationClassification.Mutation,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            processAllowsProductMutation: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = "process-artifacts/process-run-001/evidence/report.md"
            },
            processStepAllowedOperations:
            [
                "ReadProcessContext",
                "WriteManagedProcessArtifacts"
            ],
            processStepTargetScope: "ManagedProcessArtifactsOnly");

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Allow, decision.Kind);
    }

    [Fact]
    public async Task EvaluateAsync_allows_product_write_when_external_product_root_is_named_output()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        const string productRoot = "external-target/C/programovani/dotnet-demo/output";
        var context = CreateContext(
            "workspace_write_file",
            ToolInvocationClassification.Mutation,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            processAllowsProductMutation: true,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = $"{productRoot}/TetrisGame.Core/TetrisGame.Core.csproj",
                ["content"] = "<Project Sdk=\"Microsoft.NET.Sdk\"></Project>"
            },
            allowedExternalTargetAliases: [productRoot],
            processStepAllowedOperations:
            [
                "ReadProcessContext",
                "MutateProductTarget",
                "WriteManagedProcessArtifacts"
            ],
            processStepTargetScope: "ExternalProductTargetMutable");

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Allow, decision.Kind);
    }

    [Fact]
    public async Task EvaluateAsync_allows_product_root_named_output_script_for_mutation_step()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        const string productRoot = "external-target/C/programovani/dotnet-demo/output";
        var context = CreateContext(
            AgentToolInvocationPolicyMetadata.WorkspacePowerShellRunScript,
            ToolInvocationClassification.Mutation,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            processAllowsProductMutation: true,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = $"{productRoot}/build.ps1",
                ["workingDirectory"] = productRoot,
                ["timeoutSeconds"] = "1200"
            },
            allowedExternalTargetAliases: [productRoot],
            processStepAllowedOperations:
            [
                "ReadProcessContext",
                "MutateProductTarget",
                "RunValidation"
            ],
            processStepTargetScope: "ExternalProductTargetMutable",
            inspectedScriptContent:
                "Set-Location -LiteralPath $PSScriptRoot\n& dotnet restore TetrisGame.csproj\n& dotnet build TetrisGame.csproj --no-restore");

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Allow, decision.Kind);
    }

    [Fact]
    public void Recoverable_denied_result_treats_missing_current_run_script_as_ordering_retry()
    {
        var context = CreateContext(
            AgentToolInvocationPolicyMetadata.WorkspacePowerShellRunScript,
            ToolInvocationClassification.Mutation,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = "artifacts/process-runs/11111111-2222-3333-4444-555555555555/steps/wire-project.ps1"
            },
            processStepAllowedOperations:
            [
                "ReadProcessContext",
                "MutateProductTarget",
                "WriteManagedProcessArtifacts"
            ],
            processStepTargetScope: "ExternalProductTargetMutable");
        var decision = ToolInvocationPolicyDecision.Deny(
            "workspace_pwsh_run_script|path=artifacts/process-runs/11111111-2222-3333-4444-555555555555/steps/wire-project.ps1",
            "This governed step is not authorized to run scripts without declared side effects. Script 'artifacts/process-runs/11111111-2222-3333-4444-555555555555/steps/wire-project.ps1' could not be inspected before execution: script path 'artifacts/process-runs/11111111-2222-3333-4444-555555555555/steps/wire-project.ps1' does not exist.");

        var recovered = AgentToolPolicyBlockGuard.TryCreateRecoverableDeniedResult(
            AgentToolInvocationPolicyMetadata.WorkspacePowerShellRunScript,
            decision,
            context,
            out var result);

        Assert.True(recovered);
        Assert.Contains("helper-script ordering", result, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("workspace_write_file", result, StringComparison.Ordinal);
        Assert.Contains("retry workspace_pwsh_run_script", result, StringComparison.Ordinal);
        Assert.Contains("Do not submit Blocked", result, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EvaluateAsync_denies_copying_previous_run_product_into_current_product_target()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        const string productRoot = "external-target/C/programovani/dotnet-demo/output";
        var context = CreateContext(
            "workspace_copy_path",
            ToolInvocationClassification.Mutation,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            processAllowsProductMutation: true,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["sourcePath"] = $"{productRoot}/oldruns/codex-before-process-rerun/product",
                ["destinationPath"] = $"{productRoot}/product",
                ["overwrite"] = "True"
            },
            allowedExternalTargetAliases: [productRoot],
            processStepAllowedOperations:
            [
                "ReadProcessContext",
                "MutateProductTarget",
                "WriteManagedProcessArtifacts"
            ],
            processStepTargetScope: "ExternalProductTargetMutable");

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains("previous-run", decision.Reason, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("project structure", decision.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task EvaluateAsync_denies_validation_against_previous_run_product_archive()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        const string productRoot = "external-target/C/programovani/dotnet-demo/output";
        var context = CreateContext(
            "workspace_dotnet_build",
            ToolInvocationClassification.Validation,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            processAllowsProductMutation: true,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["targetPath"] = $"{productRoot}/oldruns/codex-before-process-rerun/src/TetrisGame/TetrisGame.csproj",
                ["configuration"] = "Release"
            },
            allowedExternalTargetAliases: [productRoot],
            processStepAllowedOperations:
            [
                "ReadProcessContext",
                "MutateProductTarget",
                "RunValidation"
            ],
            processStepTargetScope: "ExternalProductTargetMutable");

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains("previous-run", decision.Reason, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("current product", decision.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task EvaluateAsync_denies_project_structure_mutation_without_execute_external_action()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            ProjectStructureToolPolicy.ProjectStructureNodeCreate,
            AgentToolInvocationPolicyMetadata.Classify(ProjectStructureToolPolicy.ProjectStructureNodeCreate, ProductToolPolicies),
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            processAllowsProductMutation: false,
            processStepAllowedOperations:
            [
                "ReadProcessContext",
                "ReadProjectStructure",
                "RunValidation",
                "CaptureRuntimeProof"
            ],
            processStepTargetScope: "ExternalProductTargetReadOnly");

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains("ExecuteExternalAction", decision.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EvaluateAsync_allows_project_structure_mutation_with_execute_external_action()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            ProjectStructureToolPolicy.ProjectStructureAssetCreate,
            AgentToolInvocationPolicyMetadata.Classify(ProjectStructureToolPolicy.ProjectStructureAssetCreate, ProductToolPolicies),
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            processAllowsProductMutation: false,
            processStepAllowedOperations:
            [
                "ReadProcessContext",
                "WriteManagedProcessArtifacts",
                "ExecuteExternalAction"
            ],
            processStepTargetScope: "ExternalActionControlled");

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Allow, decision.Kind);
    }

    [Fact]
    public async Task EvaluateAsync_denies_project_structure_node_process_start_with_execute_external_action_only()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            ProjectStructureToolPolicy.ProjectStructureNodeProcessStart,
            AgentToolInvocationPolicyMetadata.Classify(ProjectStructureToolPolicy.ProjectStructureNodeProcessStart, ProductToolPolicies),
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            processAllowsProductMutation: false,
            processStepAllowedOperations:
            [
                "ReadProcessContext",
                "ReadProjectStructure",
                "ExecuteExternalAction"
            ],
            processStepTargetScope: "ExternalActionControlled");

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains(ProcessOperationContractNames.StartProjectNodeProcess, decision.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EvaluateAsync_allows_project_structure_subprocess_launch_with_execute_external_action()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            ProjectStructureToolPolicy.ProjectStructureProcessSubprocessLaunch,
            AgentToolInvocationPolicyMetadata.Classify(ProjectStructureToolPolicy.ProjectStructureProcessSubprocessLaunch, ProductToolPolicies),
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            processAllowsProductMutation: false,
            processStepAllowedOperations:
            [
                "ReadProcessContext",
                "ReadProjectStructure",
                "ExecuteExternalAction"
            ],
            processStepTargetScope: "ExternalActionControlled");

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Allow, decision.Kind);
    }

    [Fact]
    public async Task EvaluateAsync_allows_project_structure_approval_request_with_escalate_or_decide()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            ProjectStructureToolPolicy.ProjectStructureApprovalRequest,
            AgentToolInvocationPolicyMetadata.Classify(ProjectStructureToolPolicy.ProjectStructureApprovalRequest, ProductToolPolicies),
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            processAllowsProductMutation: false,
            processStepAllowedOperations:
            [
                "ReadProcessContext",
                "EscalateOrDecide"
            ],
            processStepTargetScope: "ExternalProductTargetReadOnly");

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Allow, decision.Kind);
    }

    [Fact]
    public async Task EvaluateAsync_allows_project_structure_read_without_execute_external_action()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            ProjectStructureToolPolicy.ProjectStructureRead,
            AgentToolInvocationPolicyMetadata.Classify(ProjectStructureToolPolicy.ProjectStructureRead, ProductToolPolicies),
            isKnownTool: true,
            autoApprovalAllowed: false,
            approvalWrapperAvailable: false,
            processAllowsProductMutation: false,
            processStepAllowedOperations:
            [
                "ReadProcessContext",
                "ReadProjectStructure"
            ],
            processStepTargetScope: "ExternalProductTargetReadOnly");

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Allow, decision.Kind);
        Assert.Equal(ToolInvocationClassification.Read, context.Classification);
    }

    [Fact]
    public async Task EvaluateAsync_denies_full_page_governed_browser_screenshot()
    {
        var policy = new DefaultAgentToolInvocationPolicy();
        var context = CreateContext(
            "browser_take_screenshot",
            ToolInvocationClassification.Read,
            isKnownTool: true,
            autoApprovalAllowed: true,
            approvalWrapperAvailable: false,
            arguments: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["fullPage"] = "True"
            });

        var decision = await policy.EvaluateAsync(context, CancellationToken.None);

        Assert.Equal(ToolInvocationDecisionKind.Deny, decision.Kind);
        Assert.Contains("viewport", decision.Reason, StringComparison.OrdinalIgnoreCase);
    }

    public static TheoryData<string> ProcessMutationTools()
    {
        return new TheoryData<string>
        {
            ProcessCompatibilityToolPolicy.ProcessesDefinitionSave,
            ProcessCompatibilityToolPolicy.ProcessesDefinitionRoleAdd,
            ProcessCompatibilityToolPolicy.ProcessesDefinitionPublish,
            ProcessCompatibilityToolPolicy.ProcessesDefinitionDelete,
            ProcessCompatibilityToolPolicy.ProcessesDefinitionImport,
            ProcessCompatibilityToolPolicy.ProcessesRunStart,
            ProcessCompatibilityToolPolicy.ProcessesStepTransition,
            ProcessCompatibilityToolPolicy.ProcessesAssignmentResolve,
            ProcessCompatibilityToolPolicy.ProcessesArtifactRecord,
            ProcessCompatibilityToolPolicy.ProcessesTemplateImport
        };
    }

    public static TheoryData<string> ProcessReadTools()
    {
        return new TheoryData<string>
        {
            ProcessCompatibilityToolPolicy.ProcessesDefinitionsList,
            ProcessCompatibilityToolPolicy.ProcessesDefinitionEditorGet,
            ProcessCompatibilityToolPolicy.ProcessesDefinitionExport,
            ProcessCompatibilityToolPolicy.ProcessesRunsList,
            ProcessCompatibilityToolPolicy.ProcessesRunDetailGet,
            ProcessCompatibilityToolPolicy.ProcessesAnalyticsGet,
            ProcessCompatibilityToolPolicy.ProcessesPartyOptionsList,
            ProcessCompatibilityToolPolicy.ProcessesExecutorOptionsList,
            ProcessCompatibilityToolPolicy.ProcessesTemplatesList,
            ProcessCompatibilityToolPolicy.ProcessesTemplateGet,
            ProcessCompatibilityToolPolicy.ProcessesTemplateMermaidGet,
            ProcessCompatibilityToolPolicy.ProcessesTemplateBaselineScenariosList,
            ProcessCompatibilityToolPolicy.ProcessesTemplateLiveRunProfilesList
        };
    }

    private static ToolInvocationPolicyContext CreateInteractiveProjectContext(
        string toolName,
        IReadOnlyDictionary<string, string> arguments)
    {
        return CreateContext(
            toolName,
            AgentToolInvocationPolicyMetadata.Classify(toolName, ProductToolPolicies),
            isKnownTool: true,
            autoApprovalAllowed: false,
            approvalWrapperAvailable: false,
            arguments: arguments,
            processRunId: string.Empty,
            sourceId: "3324868f-66e2-478a-bb8f-14f32a5db1e9",
            contextWorkspaceScopeKind: WorkspaceScopeKind.Project.ToString(),
            contextWorkspaceScopeKey: "3324868f-66e2-478a-bb8f-14f32a5db1e9",
            sourceKind: "project-structure",
            processStepId: string.Empty);
    }

    private static ToolInvocationPolicyContext CreateContext(
        string toolName,
        ToolInvocationClassification classification,
        bool isKnownTool,
        bool autoApprovalAllowed,
        bool approvalWrapperAvailable,
        bool approvalWrapperEffectiveForProvider = false,
        bool applicationApprovalAvailable = false,
        IReadOnlyDictionary<string, string>? arguments = null,
        ToolInvocationPathArgumentSet? pathArguments = null,
        IReadOnlyList<string>? allowedExternalTargetAliases = null,
        IReadOnlyList<string>? readOnlyExternalTargetAliases = null,
        IReadOnlyList<string>? allowedManagedArtifactReadRefs = null,
        bool processAllowsProductMutation = true,
        bool processRequiresProductMutationBeforeManagedOutput = false,
        IReadOnlyList<string>? processProductMutationToolNames = null,
        IReadOnlyList<string>? processStepAllowedOperations = null,
        string processStepTargetScope = "",
        string inspectedScriptContent = "",
        string scriptInspectionFailure = "",
        string scriptSideEffectManifestJson = "",
        string processRunId = "process-run-001",
        string sourceId = "feature-intake",
        string contextWorkspaceScopeKind = "",
        string contextWorkspaceScopeKey = "",
        IReadOnlyList<AgentToolInvocationTrace>? toolInvocationTraces = null,
        IReadOnlyList<string>? processProductMutationRequiredBranchOutcomeKeys = null,
        string sourceKind = "process-step",
        string processStepId = "step-001")
    {
        var redactedArguments = arguments ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var resolvedPathArguments = pathArguments ??
                                     ToolInvocationPathArgumentResolver.Resolve(
                                         toolName,
                                         redactedArguments.Select(argument =>
                                             new KeyValuePair<string, object?>(argument.Key, argument.Value)));

        var context = new ToolInvocationPolicyContext(
            AgentId: Guid.Parse("11111111-1111-1111-1111-111111111111"),
            AgentName: "Implementation Agent",
            ToolName: toolName,
            RedactedArguments: redactedArguments,
            Classification: classification,
            IsKnownTool: isKnownTool,
            AutoApprovalAllowed: autoApprovalAllowed,
            ApprovalWrapperAvailable: approvalWrapperAvailable,
            ExecutionRunId: "run-001",
            SourceKind: sourceKind,
            ProcessRunId: processRunId,
            ProcessStepId: processStepId,
            AllowedExternalTargetAliases: allowedExternalTargetAliases,
            ReadOnlyExternalTargetAliases: readOnlyExternalTargetAliases,
            ApprovalWrapperEffectiveForProvider: approvalWrapperEffectiveForProvider,
            ApplicationApprovalAvailable: applicationApprovalAvailable,
            ProcessAllowsProductMutation: processAllowsProductMutation,
            ProcessRequiresProductMutationBeforeManagedOutput: processRequiresProductMutationBeforeManagedOutput,
            ProcessProductMutationToolNames: processProductMutationToolNames,
            ProcessStepAllowedOperations: processStepAllowedOperations ?? ProcessOperationContractNames.AllOperations,
            ProcessStepTargetScope: processStepTargetScope,
            ContextWorkspaceScopeKind: contextWorkspaceScopeKind,
            ContextWorkspaceScopeKey: contextWorkspaceScopeKey,
            InspectedScriptContent: inspectedScriptContent,
            ScriptInspectionFailure: scriptInspectionFailure,
            ScriptSideEffectManifestJson: scriptSideEffectManifestJson,
            ToolInvocationTraces: toolInvocationTraces,
            ProcessProductMutationRequiredBranchOutcomeKeys: processProductMutationRequiredBranchOutcomeKeys)
        {
            ScopePolicy = ProcessToolInvocationScopePolicy.Instance,
            SourceId = sourceId,
            AllowedManagedArtifactReadRefs = allowedManagedArtifactReadRefs ?? [],
            DeclaredCapability = ProductToolPolicies.TryResolve(toolName, out var declared) ? declared : null,
            PathArguments = resolvedPathArguments
        };
        context = new ProjectWorkspacePathContributor().Contribute(context, null);
        return new ProjectStructureRuntimeGuidanceContributor().Contribute(context, null);
    }

    private static string CreateSideEffectManifest(
        GovernedScriptSideEffectMode mode,
        string[]? declaredReadPaths = null,
        string[]? declaredWritePaths = null,
        string[]? declaredChildScripts = null,
        bool allowShellDelegation = false,
        bool allowEncodedCommands = false)
    {
        return JsonSerializer.Serialize(new GovernedScriptSideEffectManifest
        {
            Mode = mode,
            DeclaredReadPaths = declaredReadPaths ?? [],
            DeclaredWritePaths = declaredWritePaths ?? [],
            DeclaredChildScripts = declaredChildScripts ?? [],
            AllowShellDelegation = allowShellDelegation,
            AllowEncodedCommands = allowEncodedCommands
        });
    }
}
