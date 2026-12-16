using static CanDoItAll.Tests.Support.ProductToolPolicyTestRegistration;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Access = CanDoItAll.AgentFramework.Capabilities.Abstractions;
using CanDoItAll.Agents.Storage;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.Modules.AgentFramework;
using CanDoItAll.Modules.Processes;
using CanDoItAll.Processes.Abstractions;
using CanDoItAll.Processes.Application;
using CanDoItAll.Processes.Contracts;
using CanDoItAll.Processes.Runtime;
using System.Reflection;
using CapabilityExposureDescriptor = CanDoItAll.AgentFramework.Capabilities.Abstractions.CapabilityExposureDescriptor;
using AccessCapabilityDiagnosticCategory = CanDoItAll.AgentFramework.Capabilities.Abstractions.CapabilityDiagnosticCategory;
using AccessCapabilityKind = CanDoItAll.AgentFramework.Capabilities.Abstractions.CapabilityKind;
using AccessCapabilityOperationClassification = CanDoItAll.AgentFramework.Capabilities.Abstractions.CapabilityOperationClassification;
using EffectiveCapabilitySet = CanDoItAll.AgentFramework.Capabilities.Abstractions.EffectiveCapabilitySet;
using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Capabilities.Access;
using CanDoItAll.AgentFramework.Maf;
using CanDoItAll.AgentFramework.Mcp;
using CanDoItAll.AgentFramework.Mcp.Abstractions;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Persistence;
using CanDoItAll.AgentFramework.Tooling;
using CanDoItAll.Infrastructure.Storage;
using CanDoItAll.Security.Abstractions;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using System.Text.Json;
using McpToolName = CanDoItAll.AgentFramework.Capabilities.Abstractions.McpToolName;

namespace CanDoItAll.Tests.Unit.AgentFramework;

public sealed class MafAgentRuntimeToolProviderCompositionTests
{
    public enum GovernedApprovalCase {
        Authorized, DefaultPolicy, Interactive, Ungoverned, NoSession, InteractiveSession,
        RequestScoped, ApprovalsRequired, MissingPreparation, MissingAuthorization
    }

    [Theory]
    [InlineData(GovernedApprovalCase.Authorized)]
    [InlineData(GovernedApprovalCase.DefaultPolicy)]
    [InlineData(GovernedApprovalCase.Interactive)]
    [InlineData(GovernedApprovalCase.Ungoverned)]
    [InlineData(GovernedApprovalCase.NoSession)]
    [InlineData(GovernedApprovalCase.InteractiveSession)]
    [InlineData(GovernedApprovalCase.RequestScoped)]
    [InlineData(GovernedApprovalCase.ApprovalsRequired)]
    [InlineData(GovernedApprovalCase.MissingPreparation)]
    [InlineData(GovernedApprovalCase.MissingAuthorization)]
    public async Task Prepared_tools_use_Process_approval_only_with_explicit_owner_policy_and_admitted_background_context(GovernedApprovalCase scenario) {
        const string key = "tests.governed-approval";
        const string name = ProjectStructureToolPolicy.ProjectStructureAssetCreate;
        var metadata = new AgentRuntimeToolMetadata(key, name, AgentRuntimeToolOperationKind.Mutation, true) {
            ApprovalPolicy = scenario == GovernedApprovalCase.DefaultPolicy
                ? AgentRuntimeToolApprovalPolicy.Default : AgentRuntimeToolApprovalPolicy.GovernedProcessAuthority,
            PrepareAdmission = scenario == GovernedApprovalCase.MissingPreparation ? null : arguments => new(name, 1,
                AgentToolProtocolEnvelope.ComputeDigest(arguments.GetRawText()), arguments.GetRawText(),
                AgentToolProposalEffect.Mutation, AgentToolProposalRecovery.OwnerReceipt),
            AuthorizeAdmissionAsync = scenario == GovernedApprovalCase.MissingAuthorization ? null
                : (_, _) => throw new InvalidOperationException("Composition must not execute the owner authorization callback.")
        };
        var provider = new TestRuntimeToolProvider(0, new(key, key, key,
            supportedPurposes: Enum.GetValues<AgentRuntimeToolProviderPurpose>()), [name], [metadata]);
        var digest = AgentToolProtocolEnvelope.ComputeDigest(key);
        var session = scenario switch {
            GovernedApprovalCase.NoSession => null,
            GovernedApprovalCase.InteractiveSession => new AgentToolSessionReference(Guid.NewGuid(), Guid.NewGuid(), new(Guid.NewGuid())),
            _ => new AgentToolSessionReference(Guid.NewGuid(), Guid.Empty, default, new("process-step", "record-result", digest, digest))
        };
        var purpose = scenario switch {
            GovernedApprovalCase.Interactive => AgentRuntimeToolProviderPurpose.InteractiveChat,
            GovernedApprovalCase.Ungoverned => AgentRuntimeToolProviderPurpose.AutoApprovedNonInteractive,
            _ => AgentRuntimeToolProviderPurpose.GovernedProcessAutomation
        };
        var context = new AgentRuntimeToolProviderContext(CreateToolEnabledAgent(), CreateProviderProfile(), [], true,
            purpose, key, AgentRuntimeContextIntent.Empty, new Dictionary<string, string>()) {
            AdmittedToolSession = session,
            ToolAdmissionSupport = scenario == GovernedApprovalCase.RequestScoped
                ? AgentToolAdmissionSupport.RequestScopedInput : AgentToolAdmissionSupport.Recoverable
        };
        var composer = new RuntimeToolProviderComposer(new RuntimeToolProviderAccessFilter(ProductToolPolicies), ProductToolPolicies);
        var access = new RuntimeCapabilityAccessPlan(new EffectiveCapabilitySet([], []), [], [], new CapabilityAccessPolicyEvaluator(),
            [], [], new Dictionary<Access.CapabilityIdentity, CapabilityCatalogItem>(),
            new Dictionary<string, CapabilityExposureDescriptor>(), key);
        var state = new RuntimeCapabilityState();
        var request = new RuntimeToolProviderAttachmentRequest(state, access, composer.ComposeRegistrations([provider]),
            context, scenario != GovernedApprovalCase.ApprovalsRequired);
        if (scenario is GovernedApprovalCase.MissingPreparation or GovernedApprovalCase.MissingAuthorization) {
            await Assert.ThrowsAsync<InvalidOperationException>(() => composer.AttachAsync(request, default));
            Assert.Empty(state.Tools);
            return;
        }
        await composer.AttachAsync(request, default);
        Assert.Equal(scenario != GovernedApprovalCase.Authorized, Assert.Single(state.Tools) is ApprovalRequiredAIFunction);
        Assert.Same(metadata.AuthorizeAdmissionAsync, Assert.Single(state.RuntimeToolMetadata).AuthorizeAdmissionAsync);
    }

    [Fact]
    public async Task MafAgentRuntimePublishedOutput_tools_use_the_current_workspace_service() {
        var directory = Directory.CreateTempSubdirectory("cdia-provider-publish-");
        try {
            using var services = MafRuntimeTestServices.CreateProviderRuntimeServiceCollection().BuildServiceProvider();
            var runtime = RuntimeCapabilityComposer.CreateDefault(directory.FullName, services);
            var agent = CreateToolEnabledAgent(CreateWorkspaceToolConfiguration(new AgentWorkspaceToolAccessSettings {
                CanRunValidationCommands = true
            }));
            var state = await InvokeCreateCapabilityStateAsync(runtime, agent, CreateProviderProfile(), []);
            var publish = Assert.IsAssignableFrom<AIFunction>(Assert.Single(ReadTools(state), tool => tool.Name == ToolContractCatalog.WorkspaceDotNetPublish));
            Assert.Contains(ReadTools(state), tool => tool.Name == ToolContractCatalog.WorkspaceStaticServe);
            var result = await publish.InvokeAsync(new AIFunctionArguments { ["targetPath"] = "missing.csproj" });
            var serialized = JsonSerializer.SerializeToElement(result);
            Assert.Contains("Denied", serialized.GetRawText(), StringComparison.Ordinal);
            Assert.Equal(ToolContractCatalog.WorkspaceDotNetPublish, serialized.GetProperty("toolName").GetString());
        } finally {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task MafAgentRuntimeToolProviderComposition_zero_registered_providers_does_not_attach_process_tools()
    {
        var services = MafRuntimeTestServices.CreateProviderRuntimeServiceCollection();
        services.RemoveAll<IAgentRuntimeToolProvider>();
        using var provider = services.BuildServiceProvider();
        var runtime = RuntimeCapabilityComposer.CreateDefault(Path.GetTempPath(), provider);
        var progressMessages = new List<string>();

        var state = await InvokeCreateCapabilityStateAsync(runtime, CreateToolEnabledAgent(), CreateProviderProfile(), progressMessages);

        var tools = ReadTools(state);
        Assert.DoesNotContain(tools, tool =>
            tool.Name.StartsWith("processes_", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(progressMessages, message =>
            message.Contains("registered runtime tool provider", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(progressMessages, message =>
            message.Contains("process-module tools", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task MafAgentRuntimeToolProviderComposition_invokes_fake_providers_in_deterministic_order()
    {
        var lateProvider = new TestRuntimeToolProvider(20, ProcessCompatibilityToolPolicy.ProcessesRunsList);
        var earlyProvider = new TestRuntimeToolProvider(10, ProcessCompatibilityToolPolicy.ProcessesDefinitionsList);
        var services = MafRuntimeTestServices.CreateProviderRuntimeServiceCollection();
        services.AddSingleton<IAgentRuntimeToolProvider>(lateProvider);
        services.AddSingleton<IAgentRuntimeToolProvider>(earlyProvider);
        var runtime = RuntimeCapabilityComposer.CreateDefault(Path.GetTempPath(), services.BuildServiceProvider());
        var agent = CreateToolEnabledAgent();
        var provider = CreateProviderProfile();
        var progressMessages = new List<string>();

        var state = await InvokeCreateCapabilityStateAsync(runtime, agent, provider, progressMessages);

        var toolNames = ReadTools(state)
            .Select(tool => tool.Name)
            .Where(name => name is ProcessCompatibilityToolPolicy.ProcessesDefinitionsList or ProcessCompatibilityToolPolicy.ProcessesRunsList)
            .ToList();
        Assert.Equal(
            [ProcessCompatibilityToolPolicy.ProcessesDefinitionsList, ProcessCompatibilityToolPolicy.ProcessesRunsList],
            toolNames);
        Assert.Single(earlyProvider.Contexts);
        Assert.Single(lateProvider.Contexts);
        Assert.Equal(agent.Id, earlyProvider.Contexts[0].Agent.Id);
        Assert.Equal(provider.Id, earlyProvider.Contexts[0].Provider.Id);
        Assert.Equal(AgentRuntimeToolProviderPurpose.InteractiveChat, earlyProvider.Contexts[0].Purpose);
        Assert.False(earlyProvider.Contexts[0].SuppressApprovalRequirements);
        var descriptors = ReadProviderDescriptors(state);
        Assert.Equal(2, descriptors.Count);
        Assert.All(descriptors, descriptor =>
            Assert.StartsWith("legacy:", descriptor.ProviderKey, StringComparison.Ordinal));
        Assert.Contains(progressMessages, message =>
            message.Contains("Attached 2 tool(s) from 2 registered runtime tool provider(s).", StringComparison.Ordinal));
    }

    [Fact]
    public async Task MafAgentRuntimeToolProviderComposition_preserves_interactive_purpose_when_approval_wrappers_are_suppressed()
    {
        var runtimeProvider = new TestRuntimeToolProvider(
            10,
            HrAgentToolPolicy.HrAgentCreate);
        var services = MafRuntimeTestServices.CreateProviderRuntimeServiceCollection();
        services.AddSingleton<IAgentRuntimeToolProvider>(runtimeProvider);
        var runtime = RuntimeCapabilityComposer.CreateDefault(
            Path.GetTempPath(),
            services.BuildServiceProvider());
        var contextIntent = AgentRuntimeContextIntent.Empty with
        {
            Purpose = AgentRuntimeContextPurpose.InteractiveChat
        };

        var state = await InvokeCreateCapabilityStateCoreAsync(
            runtime,
            CreateToolEnabledAgent(),
            CreateProviderProfile(),
            [],
            contextIntent,
            suppressApprovalRequirements: true);

        var context = Assert.Single(runtimeProvider.Contexts);
        Assert.True(context.SuppressApprovalRequirements);
        Assert.Equal(AgentRuntimeToolProviderPurpose.InteractiveChat, context.Purpose);
        var tool = Assert.Single(ReadTools(state), candidate =>
            candidate.Name == HrAgentToolPolicy.HrAgentCreate);
        Assert.IsNotType<ApprovalRequiredAIFunction>(tool);
    }

    [Fact]
    public async Task MafAgentRuntimeToolProviderComposition_keeps_unspecified_suppressed_runs_non_interactive()
    {
        var runtimeProvider = new TestRuntimeToolProvider(
            10,
            ProcessCompatibilityToolPolicy.ProcessesRunsList);
        var services = MafRuntimeTestServices.CreateProviderRuntimeServiceCollection();
        services.AddSingleton<IAgentRuntimeToolProvider>(runtimeProvider);
        var runtime = RuntimeCapabilityComposer.CreateDefault(
            Path.GetTempPath(),
            services.BuildServiceProvider());

        _ = await InvokeCreateCapabilityStateCoreAsync(
            runtime,
            CreateToolEnabledAgent(),
            CreateProviderProfile(),
            [],
            AgentRuntimeContextIntent.Empty,
            suppressApprovalRequirements: true);

        var context = Assert.Single(runtimeProvider.Contexts);
        Assert.True(context.SuppressApprovalRequirements);
        Assert.Equal(AgentRuntimeToolProviderPurpose.AutoApprovedNonInteractive, context.Purpose);
    }

    [Fact]
    public async Task MafAgentRuntimeToolProviderComposition_enforces_declared_supported_purposes_before_provider_invocation()
    {
        var descriptor = new AgentRuntimeToolProviderDescriptor(
            "tests.interactive-only-provider",
            "Interactive-only test provider",
            "Tests central runtime purpose enforcement.",
            ["tests"],
            [AgentRuntimeToolProviderPurpose.InteractiveChat]);
        var runtimeProvider = new TestRuntimeToolProvider(
            10,
            descriptor,
            HrAgentToolPolicy.HrAgentCreate);
        var services = MafRuntimeTestServices.CreateProviderRuntimeServiceCollection();
        services.AddSingleton<IAgentRuntimeToolProvider>(runtimeProvider);
        var runtime = RuntimeCapabilityComposer.CreateDefault(
            Path.GetTempPath(),
            services.BuildServiceProvider());
        var contextIntent = AgentRuntimeContextIntent.Empty with
        {
            Purpose = AgentRuntimeContextPurpose.AutoApprovedNonInteractive
        };

        var state = await InvokeCreateCapabilityStateCoreAsync(
            runtime,
            CreateToolEnabledAgent(),
            CreateProviderProfile(),
            [],
            contextIntent,
            suppressApprovalRequirements: true);

        Assert.Empty(runtimeProvider.Contexts);
        Assert.DoesNotContain(ReadTools(state), tool =>
            tool.Name == HrAgentToolPolicy.HrAgentCreate);
        Assert.Contains(ReadContextSources(state), source =>
            source.Category == AgentRuntimeContextSourceCategories.RuntimeToolProvider &&
            source.SourceId == descriptor.ProviderKey &&
            source.Decision == AgentRuntimeContextSourceDecision.Excluded &&
            source.Reason.Contains(
                AgentRuntimeToolProviderPurpose.AutoApprovedNonInteractive.ToString(),
                StringComparison.Ordinal));
    }

    [Fact]
    public async Task MafAgentRuntimeToolProviderComposition_propagates_authoritative_runtime_session_key()
    {
        var provider = new TestRuntimeToolProvider(10, ProcessCompatibilityToolPolicy.ProcessesRunsList);
        var services = MafRuntimeTestServices.CreateProviderRuntimeServiceCollection();
        services.AddSingleton<IAgentRuntimeToolProvider>(provider);
        var runtime = RuntimeCapabilityComposer.CreateDefault(Path.GetTempPath(), services.BuildServiceProvider());

        _ = await InvokeCreateCapabilityStateCoreAsync(
            runtime,
            CreateToolEnabledAgent(),
            CreateProviderProfile(),
            [],
            AgentRuntimeContextIntent.Empty,
            runtimeSessionKey: "maf-runtime-session-17");

        var context = Assert.Single(provider.Contexts);
        Assert.Equal("maf-runtime-session-17", context.RuntimeSessionKey);
    }

    [Fact]
    public async Task MafAgentRuntimeToolProviderComposition_delivers_exact_invocation_attachment()
    {
        var runtimeProvider = new TestRuntimeToolProvider(
            10,
            ProcessCompatibilityToolPolicy.ProcessesRunsList);
        var services = MafRuntimeTestServices.CreateProviderRuntimeServiceCollection();
        services.AddSingleton<IAgentRuntimeToolProvider>(runtimeProvider);
        var runtime = RuntimeCapabilityComposer.CreateDefault(
            Path.GetTempPath(),
            services.BuildServiceProvider());
        var attachment = new RuntimeToolTestAttachment("exact");
        var envelope = CreateRuntimeToolAttachmentEnvelope(attachment);

        _ = await InvokeCreateCapabilityStateCoreAsync(
            runtime,
            CreateToolEnabledAgent(),
            CreateProviderProfile(),
            [],
            AgentRuntimeContextIntent.Empty,
            contextAttachments: [envelope]);

        var context = Assert.Single(runtimeProvider.Contexts);
        var capturedEnvelope = Assert.Single(
            context.GetAttachments<RuntimeToolTestAttachment>());
        Assert.True(capturedEnvelope.TryGetAttachment<RuntimeToolTestAttachment>(
            out var capturedAttachment));
        Assert.Same(attachment, capturedAttachment);
    }

    [Fact]
    public void MafAgentRuntimeHandoff_keeps_invocation_attachments_entry_agent_only()
    {
        var entryAgentId = Guid.NewGuid();
        var attachment = new RuntimeToolTestAttachment("entry-only");
        var transientContext = new AgentRuntimeTransientContext(
            "Entry context",
            WorkspaceScopeDescriptor.Sandbox,
            [CreateRuntimeToolAttachmentEnvelope(attachment)]);
        var runtimeOptions = new AgentRuntimeExecutionOptions(
            StructuredOutput: null,
            FinalizerMode: AgentFinalizerMode.Disabled,
            RequireStructuredOutputValidation: false,
            MaxStructuredOutputRepairAttempts: 0)
        {
            TransientContext = transientContext
        };

        var entryOptions =
            MafRuntimeAgentFactory.ResolveHandoffParticipantExecutionOptions(
                runtimeOptions,
                entryAgentId,
                entryAgentId);
        var otherOptions =
            MafRuntimeAgentFactory.ResolveHandoffParticipantExecutionOptions(
                runtimeOptions,
                Guid.NewGuid(),
                entryAgentId);

        Assert.Same(transientContext, entryOptions.TransientContext);
        Assert.Single(
            entryOptions.TransientContext!
                .GetAttachments<RuntimeToolTestAttachment>());
        Assert.Null(otherOptions.TransientContext);
    }

    [Fact]
    public async Task MafAgentRuntimeToolProviderComposition_skips_registered_providers_when_context_disables_them()
    {
        var provider = new TestRuntimeToolProvider(10, "runtime_tool_should_not_attach");
        var services = MafRuntimeTestServices.CreateProviderRuntimeServiceCollection();
        services.AddSingleton<IAgentRuntimeToolProvider>(provider);
        var runtime = RuntimeCapabilityComposer.CreateDefault(Path.GetTempPath(), services.BuildServiceProvider());

        var state = await InvokeCreateCapabilityStateCoreAsync(
            runtime,
            CreateToolEnabledAgent(),
            CreateProviderProfile(),
            [],
            AgentRuntimeContextIntent.Empty with
            {
                RuntimeToolProvidersEnabled = false
            });

        Assert.Empty(provider.Contexts);
        Assert.DoesNotContain(ReadTools(state), tool => tool.Name == "runtime_tool_should_not_attach");
        Assert.Empty(ReadProviderDescriptors(state));
        Assert.Contains(ReadContextSources(state), source =>
            source.Category == AgentRuntimeContextSourceCategories.RuntimeToolProvider &&
            source.Decision == AgentRuntimeContextSourceDecision.Excluded &&
            source.Reason.Contains("disabled by execution context", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task MafAgentRuntimeToolProviderComposition_tool_free_context_skips_every_capability_attachment_path()
    {
        var provider = new TestRuntimeToolProvider(10, "runtime_tool_should_not_attach");
        var services = MafRuntimeTestServices.CreateProviderRuntimeServiceCollection();
        services.AddSingleton<IAgentRuntimeToolProvider>(provider);
        var runtime = RuntimeCapabilityComposer.CreateDefault(Path.GetTempPath(), services.BuildServiceProvider());
        var workspaceAccess = AgentWorkspaceToolAccessProfiles.CreateSettings(AgentWorkspaceToolProfileKind.SoftwareDevelopment);
        var agent = CreateToolEnabledAgent(CreateWorkspaceToolConfiguration(workspaceAccess));
        var capabilities = new[]
        {
            CreateToolCapability("provider-health", "provider_health"),
            CreateSkillCapability(
                "inline://tool-free-test",
                """
                {
                  "inlineSkill": {
                    "name": "tool-free-test",
                    "instructions": "This skill must not be attached."
                  }
                }
                """)
        };
        var progressMessages = new List<string>();

        var state = await InvokeCreateCapabilityStateCoreAsync(
            runtime,
            agent,
            CreateProviderProfile(),
            capabilities,
            AgentRuntimeContextIntent.Empty with
            {
                ToolCapabilitiesEnabled = false
            },
            progressMessages);

        Assert.Empty(provider.Contexts);
        Assert.Empty(ReadTools(state));
        Assert.Empty(ReadProviderDescriptors(state));
        Assert.Empty(ReadContextProviders(state));
        Assert.Empty(ReadFrameworkToolNames(state));
        Assert.False(ReadHasApprovalTools(state));
        Assert.All(ReadContextSources(state), source =>
            Assert.Equal(AgentRuntimeContextSourceDecision.Excluded, source.Decision));
        Assert.Contains(ReadContextSources(state), source =>
            source.Category == AgentRuntimeContextSourceCategories.Skills);
        Assert.Contains(ReadContextSources(state), source =>
            source.Category == AgentRuntimeContextSourceCategories.WorkspaceTools);
        Assert.Contains(ReadContextSources(state), source =>
            source.Category == AgentRuntimeContextSourceCategories.RuntimeToolProvider);
        Assert.Contains(ReadContextSources(state), source =>
            source.Category == AgentRuntimeContextSourceCategories.CatalogCapability);
        Assert.Contains(progressMessages, message =>
            message.Contains("explicitly tool-free", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task MafAgentRuntimeToolProviderComposition_records_provider_descriptor_metadata()
    {
        var services = MafRuntimeTestServices.CreateProviderRuntimeServiceCollection();
        services.AddSingleton<IAgentRuntimeToolProvider>(new TestRuntimeToolProvider(
            10,
            CreateDescriptor("tests.provider-a"),
            ProcessCompatibilityToolPolicy.ProcessesRunsList));
        var runtime = RuntimeCapabilityComposer.CreateDefault(Path.GetTempPath(), services.BuildServiceProvider());
        var progressMessages = new List<string>();

        var state = await InvokeCreateCapabilityStateAsync(runtime, CreateToolEnabledAgent(), CreateProviderProfile(), progressMessages);

        var descriptor = Assert.Single(ReadProviderDescriptors(state));
        Assert.Equal("tests.provider-a", descriptor.ProviderKey);
        Assert.Equal("Test provider tests.provider-a", descriptor.DisplayName);
        Assert.Contains("tests", descriptor.DomainTags);
        Assert.Contains(AgentRuntimeToolProviderPurpose.InteractiveChat, descriptor.SupportedPurposes);
        Assert.Contains(progressMessages, message =>
            message.Contains("tests.provider-a", StringComparison.Ordinal) &&
            message.Contains("Test provider tests.provider-a", StringComparison.Ordinal));
    }

    [Fact]
    public async Task MafAgentRuntimeToolProviderComposition_rejects_duplicate_provider_keys()
    {
        var services = MafRuntimeTestServices.CreateProviderRuntimeServiceCollection();
        services.AddSingleton<IAgentRuntimeToolProvider>(new TestRuntimeToolProvider(
            10,
            CreateDescriptor("tests.duplicate-provider"),
            "first_provider_tool"));
        services.AddSingleton<IAgentRuntimeToolProvider>(new TestRuntimeToolProvider(
            20,
            CreateDescriptor("tests.duplicate-provider"),
            "second_provider_tool"));

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
        {
            var runtime = RuntimeCapabilityComposer.CreateDefault(Path.GetTempPath(), services.BuildServiceProvider());
            await InvokeCreateCapabilityStateAsync(runtime, CreateToolEnabledAgent(), CreateProviderProfile(), []);
        });

        Assert.Contains("Runtime tool provider key(s) must be unique", exception.Message, StringComparison.Ordinal);
        Assert.Contains("tests.duplicate-provider", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void AgentRuntimeToolProviderDescriptor_rejects_null_or_empty_provider_key(string? providerKey)
    {
        var exception = Assert.Throws<ArgumentException>(() =>
            new AgentRuntimeToolProviderDescriptor(providerKey!, "Display", "Description"));

        Assert.Equal("providerKey", exception.ParamName);
    }

    [Fact]
    public void AgentRuntimeToolProviderDescriptor_rejects_empty_display_name()
    {
        var exception = Assert.Throws<ArgumentException>(() =>
            new AgentRuntimeToolProviderDescriptor("tests.provider", " ", "Description"));

        Assert.Equal("displayName", exception.ParamName);
    }

    [Fact]
    public async Task MafAgentRuntimeToolProviderComposition_infers_tool_operation_metadata_from_policy_catalog()
    {
        var services = MafRuntimeTestServices.CreateProviderRuntimeServiceCollection();
        services.AddSingleton<IAgentRuntimeToolProvider>(new TestRuntimeToolProvider(
            10,
            CreateDescriptor("tests.process-provider"),
            "processes_runs_list",
            "processes_run_start"));
        var runtime = RuntimeCapabilityComposer.CreateDefault(Path.GetTempPath(), services.BuildServiceProvider());

        var state = await InvokeCreateCapabilityStateAsync(runtime, CreateToolEnabledAgent(), CreateProviderProfile(), []);

        var metadata = ReadToolMetadata(state);
        var readMetadata = Assert.Single(metadata, item => item.ToolName == "processes_runs_list");
        Assert.Equal("tests.process-provider", readMetadata.ProviderKey);
        Assert.Equal(AgentRuntimeToolOperationKind.Read, readMetadata.OperationKind);
        Assert.False(readMetadata.RequiresApprovalByDefault);
        Assert.Contains("tests", readMetadata.OwnershipTags);

        var mutationMetadata = Assert.Single(metadata, item => item.ToolName == "processes_run_start");
        Assert.Equal(AgentRuntimeToolOperationKind.Mutation, mutationMetadata.OperationKind);
        Assert.True(mutationMetadata.RequiresApprovalByDefault);

    }

    [Fact]
    public async Task MafAgentRuntimeToolProviderComposition_rejects_unregistered_internal_tool_even_with_declared_read_metadata()
    {
        const string unregisteredToolName = "unclassified_provider_tool";
        var services = MafRuntimeTestServices.CreateProviderRuntimeServiceCollection();
        services.AddSingleton<IAgentRuntimeToolProvider>(new TestRuntimeToolProvider(
            10,
            CreateDescriptor("tests.unregistered-provider"),
            [unregisteredToolName],
            [
                new AgentRuntimeToolMetadata(
                    "tests.unregistered-provider",
                    unregisteredToolName,
                    AgentRuntimeToolOperationKind.Read,
                    requiresApprovalByDefault: false)
            ]));
        var runtime = RuntimeCapabilityComposer.CreateDefault(Path.GetTempPath(), services.BuildServiceProvider());

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await InvokeCreateCapabilityStateAsync(runtime, CreateToolEnabledAgent(), CreateProviderProfile(), []));

        Assert.Contains("without a registered invocation policy classification", exception.Message, StringComparison.Ordinal);
        Assert.Contains(unregisteredToolName, exception.Message, StringComparison.Ordinal);
        Assert.Contains("host invocation policy catalog", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task MafAgentRuntimeToolProviderComposition_allows_recognized_dynamic_provider_native_tool_family()
    {
        const string providerNativeToolName = "provider_native_test_search";
        var services = MafRuntimeTestServices.CreateProviderRuntimeServiceCollection();
        services.AddSingleton<IAgentRuntimeToolProvider>(new TestRuntimeToolProvider(10, providerNativeToolName));
        var runtime = RuntimeCapabilityComposer.CreateDefault(Path.GetTempPath(), services.BuildServiceProvider());

        var state = await InvokeCreateCapabilityStateAsync(runtime, CreateToolEnabledAgent(), CreateProviderProfile(), []);

        Assert.Contains(ReadTools(state), tool => tool.Name == providerNativeToolName);
        var metadata = Assert.Single(ReadToolMetadata(state), item => item.ToolName == providerNativeToolName);
        Assert.Equal(AgentRuntimeToolOperationKind.HostedProviderNative, metadata.OperationKind);
    }

    [Fact]
    public async Task MafAgentRuntimeToolProviderComposition_rejects_tool_metadata_for_unknown_tool_name()
    {
        var services = MafRuntimeTestServices.CreateProviderRuntimeServiceCollection();
        services.AddSingleton<IAgentRuntimeToolProvider>(new TestRuntimeToolProvider(
            10,
            CreateDescriptor("tests.metadata-provider"),
            [ProcessCompatibilityToolPolicy.ProcessesRunsList],
            [
                new AgentRuntimeToolMetadata(
                    "tests.metadata-provider",
                    "metadata_unknown_tool",
                    AgentRuntimeToolOperationKind.Read,
                    requiresApprovalByDefault: false)
            ]));
        var runtime = RuntimeCapabilityComposer.CreateDefault(Path.GetTempPath(), services.BuildServiceProvider());

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await InvokeCreateCapabilityStateAsync(runtime, CreateToolEnabledAgent(), CreateProviderProfile(), []));

        Assert.Contains("declared metadata for unknown tool name(s)", exception.Message, StringComparison.Ordinal);
        Assert.Contains("metadata_unknown_tool", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task MafAgentRuntimeToolProviderComposition_rejects_duplicate_provider_tool_names()
    {
        var services = MafRuntimeTestServices.CreateProviderRuntimeServiceCollection();
        services.AddSingleton<IAgentRuntimeToolProvider>(new TestRuntimeToolProvider(10, ProcessCompatibilityToolPolicy.ProcessesRunsList));
        services.AddSingleton<IAgentRuntimeToolProvider>(new TestRuntimeToolProvider(20, ProcessCompatibilityToolPolicy.ProcessesRunsList));
        var runtime = RuntimeCapabilityComposer.CreateDefault(Path.GetTempPath(), services.BuildServiceProvider());

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await InvokeCreateCapabilityStateAsync(runtime, CreateToolEnabledAgent(), CreateProviderProfile(), []));

        Assert.Contains("Runtime tool provider", exception.Message, StringComparison.Ordinal);
        Assert.Contains(ProcessCompatibilityToolPolicy.ProcessesRunsList, exception.Message, StringComparison.Ordinal);
        Assert.Contains("already registered", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task MafAgentRuntimeToolProviderComposition_wraps_policy_mutation_tools_from_providers()
    {
        var services = MafRuntimeTestServices.CreateProviderRuntimeServiceCollection();
        services.AddSingleton<IAgentRuntimeToolProvider>(new TestRuntimeToolProvider(
            10,
            "processes_runs_list",
            "processes_run_start"));
        var runtime = RuntimeCapabilityComposer.CreateDefault(Path.GetTempPath(), services.BuildServiceProvider());

        var state = await InvokeCreateCapabilityStateAsync(runtime, CreateToolEnabledAgent(), CreateProviderProfile(), []);

        var tools = ReadTools(state);
        Assert.IsNotType<ApprovalRequiredAIFunction>(Assert.Single(tools, tool => tool.Name == "processes_runs_list"));
        Assert.IsType<ApprovalRequiredAIFunction>(Assert.Single(tools, tool => tool.Name == "processes_run_start"));
    }

    [Fact]
    public async Task MafAgentRuntimeProcessContext_read_only_step_filters_registered_runtime_tool_providers()
    {
        var services = MafRuntimeTestServices.CreateProviderRuntimeServiceCollection();
        services.AddSingleton<IAgentRuntimeToolProvider>(new TestRuntimeToolProvider(
            10,
            CreateDescriptor("tests.project-structure-provider"),
            ProjectStructureToolPolicy.ProjectStructureRead,
            ProjectStructureToolPolicy.ProjectStructureNodeCreate,
            ProjectStructureToolPolicy.ProjectStructureNodeProcessStart));
        var runtime = RuntimeCapabilityComposer.CreateDefault(Path.GetTempPath(), services.BuildServiceProvider());

        var state = await InvokeCreateCapabilityStateCoreAsync(
            runtime,
            CreateToolEnabledAgent(),
            CreateProviderProfile(),
            [],
            CreateProcessContextIntent(
                ProcessOperationContractNames.ReadProcessContext,
                ProcessOperationContractNames.ReadProjectStructure,
                ProcessOperationContractNames.WriteManagedProcessArtifacts));

        var toolNames = ReadTools(state).Select(tool => tool.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.Contains(ProjectStructureToolPolicy.ProjectStructureRead, toolNames);
        Assert.DoesNotContain(ProjectStructureToolPolicy.ProjectStructureNodeCreate, toolNames);
        Assert.DoesNotContain(ProjectStructureToolPolicy.ProjectStructureNodeProcessStart, toolNames);
        Assert.Contains(ReadContextSources(state), source =>
            source.Category == AgentRuntimeContextSourceCategories.RuntimeToolProvider &&
            source.Decision == AgentRuntimeContextSourceDecision.Included &&
            source.ItemCount == 1);
    }

    [Fact]
    public async Task MafAgentRuntimeProcessContext_start_project_node_step_keeps_only_matching_runtime_mutation_tool()
    {
        var services = MafRuntimeTestServices.CreateProviderRuntimeServiceCollection();
        services.AddSingleton<IAgentRuntimeToolProvider>(new TestRuntimeToolProvider(
            10,
            CreateDescriptor("tests.project-structure-provider"),
            ProjectStructureToolPolicy.ProjectStructureRead,
            ProjectStructureToolPolicy.ProjectStructureNodeCreate,
            ProjectStructureToolPolicy.ProjectStructureNodeProcessStart));
        var runtime = RuntimeCapabilityComposer.CreateDefault(Path.GetTempPath(), services.BuildServiceProvider());

        var state = await InvokeCreateCapabilityStateCoreAsync(
            runtime,
            CreateToolEnabledAgent(),
            CreateProviderProfile(),
            [],
            CreateProcessContextIntent(ProcessOperationContractNames.StartProjectNodeProcess));

        var toolNames = ReadTools(state).Select(tool => tool.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.Contains(ProjectStructureToolPolicy.ProjectStructureRead, toolNames);
        Assert.Contains(ProjectStructureToolPolicy.ProjectStructureNodeProcessStart, toolNames);
        Assert.DoesNotContain(ProjectStructureToolPolicy.ProjectStructureNodeCreate, toolNames);
    }

    [Fact]
    public async Task MafAgentRuntimeProcessContext_external_action_project_structure_write_step_keeps_node_and_asset_create_tools()
    {
        var services = MafRuntimeTestServices.CreateProviderRuntimeServiceCollection();
        services.AddSingleton<IAgentRuntimeToolProvider>(new TestRuntimeToolProvider(
            10,
            CreateDescriptor("tests.project-structure-provider"),
            ProjectStructureToolPolicy.ProjectStructureRead,
            ProjectStructureToolPolicy.ProjectStructureNodeCreate,
            ProjectStructureToolPolicy.ProjectStructureAssetCreate,
            ProjectStructureToolPolicy.ProjectStructureNodeProcessStart));
        var runtime = RuntimeCapabilityComposer.CreateDefault(Path.GetTempPath(), services.BuildServiceProvider());

        var state = await InvokeCreateCapabilityStateCoreAsync(
            runtime,
            CreateToolEnabledAgent(),
            CreateProviderProfile(),
            [],
            CreateProcessContextIntent(
                ProcessOperationContractNames.ReadProcessContext,
                ProcessOperationContractNames.ReadProjectStructure,
                ProcessOperationContractNames.ExecuteExternalAction,
                ProcessOperationContractNames.WriteManagedProcessArtifacts));

        var toolNames = ReadTools(state).Select(tool => tool.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.Contains(ProjectStructureToolPolicy.ProjectStructureRead, toolNames);
        Assert.Contains(ProjectStructureToolPolicy.ProjectStructureNodeCreate, toolNames);
        Assert.Contains(ProjectStructureToolPolicy.ProjectStructureAssetCreate, toolNames);
        Assert.DoesNotContain(ProjectStructureToolPolicy.ProjectStructureNodeProcessStart, toolNames);
    }

    [Fact]
    public async Task INV_MAF_ACCESS_002_runtime_provider_filter_uses_shared_policy_diagnostics()
    {
        var services = MafRuntimeTestServices.CreateProviderRuntimeServiceCollection();
        services.AddSingleton<IAgentRuntimeToolProvider>(new TestRuntimeToolProvider(
            10,
            CreateDescriptor("tests.project-structure-provider"),
            ProjectStructureToolPolicy.ProjectStructureRead,
            ProjectStructureToolPolicy.ProjectStructureNodeCreate,
            ProjectStructureToolPolicy.ProjectStructureNodeProcessStart));
        var runtime = RuntimeCapabilityComposer.CreateDefault(Path.GetTempPath(), services.BuildServiceProvider());

        var state = await InvokeCreateCapabilityStateCoreAsync(
            runtime,
            CreateToolEnabledAgent(),
            CreateProviderProfile(),
            [],
            CreateProcessContextIntent(ProcessOperationContractNames.StartProjectNodeProcess));

        var effectiveCapabilities = ReadEffectiveCapabilities(state);
        Assert.Contains(effectiveCapabilities.AllowedCapabilities, capability =>
            capability.RuntimeToolName?.Value == ProjectStructureToolPolicy.ProjectStructureNodeProcessStart);
        Assert.Contains(effectiveCapabilities.Diagnostics, diagnostic =>
            diagnostic.Identity.Key.Value == ProjectStructureToolPolicy.ProjectStructureNodeCreate.Replace('_', '-') &&
            diagnostic.Category == AccessCapabilityDiagnosticCategory.AccessPolicy);
    }

    [Fact]
    public async Task INV_MAF_ACCESS_003_catalog_descriptors_use_isolated_factory_source_paths()
    {
        var workspaceRoot = Path.Combine(Path.GetTempPath(), "candoitall-regression-descriptor-test-" + Guid.NewGuid().ToString("N"));
        var skillRoot = Path.Combine(workspaceRoot, "skills", "sample");
        Directory.CreateDirectory(skillRoot);
        await File.WriteAllTextAsync(Path.Combine(skillRoot, "SKILL.md"), "# Sample skill");
        try
        {
            var runtime = RuntimeCapabilityComposer.CreateDefault(workspaceRoot, MafRuntimeTestServices.CreateProviderRuntimeServiceCollection().BuildServiceProvider());
            var state = await InvokeCreateCapabilityStateCoreAsync(
                runtime,
                CreateToolEnabledAgent(),
                CreateProviderProfile(),
                [
                    CreateSkillCapability("skills/sample"),
                    CreateToolCapability("workspace-read-file", "workspace_read_file")
                ],
                AgentRuntimeContextIntent.Empty,
                workspaceRoot: workspaceRoot);

            var effectiveCapabilities = ReadEffectiveCapabilities(state);
            Assert.Contains(effectiveCapabilities.AllowedCapabilities, capability =>
                capability.Identity.Key.Value == "sample-skill" &&
                capability.SourcePath?.Value == "Templates/Capabilities/skills/file/sample-skill.json");
            Assert.Contains(effectiveCapabilities.AllowedCapabilities, capability =>
                capability.RuntimeToolName?.Value == "workspace_read_file" &&
                capability.SourcePath?.Value == "Templates/Capabilities/tools/workspace-read-file.json");
        }
        finally
        {
            Directory.Delete(workspaceRoot, recursive: true);
        }
    }

    [Fact]
    public async Task Default_template_agent_runtime_composes_app_owned_skills_tools_process_workflow_and_mcp_descriptors()
    {
        var services = MafRuntimeTestServices.CreateProviderRuntimeServiceCollection();
        services.AddSingleton<IAgentRuntimeToolProvider>(new TestRuntimeToolProvider(
            10,
            CreateDescriptor("tests.project-process-workflow-provider"),
            ProjectStructureToolPolicy.ProjectStructureRead,
            ProjectStructureToolPolicy.ProjectStructureNodeProcessStart,
            ProjectStructureToolPolicy.ProjectStructureNodeWorkflowStart,
            ProjectStructureToolPolicy.ProjectStructureNodeWorkflowStatusGet,
            ProcessCompatibilityToolPolicy.ProcessesRunsList,
            ProcessCompatibilityToolPolicy.ProcessesRunStart));
        services.AddSingleton<IMcpClientFactory>(new FakeMcpClientFactory(new FakeMcpServerScript(Tools: [])));
        var runtime = RuntimeCapabilityComposer.CreateDefault(Path.GetTempPath(), services.BuildServiceProvider());
        var agent = CreateToolEnabledAgent(CreateWorkspaceToolConfiguration(AgentWorkspaceToolAccessProfiles.CreateSettings(AgentWorkspaceToolProfileKind.SoftwareDevelopment)));
        var provider = CreateProviderProfile();
        var capabilities = LoadDefaultTemplateCapabilities(
            "aspnet-core-skill",
            "run-tests",
            "concrete-deliverable-delivery-inline-skill",
            "playwright-local-mcp",
            "workspace-read-file",
            "workspace-dotnet-test",
            "workspace-dotnet-run",
            "workspace-dotnet-stop");
        var processIntent = CreateProcessContextIntent(
            ProcessOperationContractNames.ReadProjectStructure,
            ProcessOperationContractNames.RunValidation,
            ProcessOperationContractNames.LaunchRuntime,
            ProcessOperationContractNames.CaptureRuntimeProof,
            ProcessOperationContractNames.StartProjectNodeProcess,
            ProcessOperationContractNames.ExecuteExternalAction);

        var accessPlan = InvokeCreateRuntimeCapabilityAccessPlan(
            runtime,
            agent,
            capabilities,
            AgentWorkspaceToolAccessProfiles.CreateSettings(AgentWorkspaceToolProfileKind.SoftwareDevelopment),
            processIntent);
        var initialAllowed = ReadInitialAllowedCapabilities(accessPlan);

        Assert.Contains(initialAllowed, capability =>
            capability.Identity.Kind == AccessCapabilityKind.Skill &&
            capability.Identity.Key.Value == "aspnet-core-skill" &&
            capability.SourcePath?.Value == "Templates/Capabilities/skills/inline/aspnet-core-skill.json");
        Assert.Contains(initialAllowed, capability =>
            capability.Identity.Kind == AccessCapabilityKind.McpServer &&
            capability.Identity.Key.Value == "playwright-local-mcp" &&
            capability.McpServerKey?.Value == "playwright-local" &&
            capability.OperationClassifications.Contains(AccessCapabilityOperationClassification.BrowserAccess));
        Assert.Contains(initialAllowed, capability =>
            capability.RuntimeToolName?.Value == "workspace_dotnet_run");
        Assert.Contains(initialAllowed, capability =>
            capability.RuntimeToolName?.Value == "workspace_dotnet_stop");

        var progressMessages = new List<string>();
        var state = await InvokeCreateCapabilityStateCoreAsync(
            runtime,
            agent,
            provider,
            capabilities.Where(capability => capability.Kind != CapabilityKind.McpServer).ToList(),
            processIntent,
            progressMessages);

        var toolNames = ReadTools(state).Select(tool => tool.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.Contains("workspace_read_file", toolNames);
        Assert.Contains("workspace_dotnet_test", toolNames);
        Assert.Contains("workspace_dotnet_run", toolNames);
        Assert.Contains("workspace_dotnet_stop", toolNames);
        Assert.Contains(ProjectStructureToolPolicy.ProjectStructureRead, toolNames);
        Assert.Contains(ProjectStructureToolPolicy.ProjectStructureNodeProcessStart, toolNames);
        Assert.Contains(ProjectStructureToolPolicy.ProjectStructureNodeWorkflowStart, toolNames);
        Assert.Contains(ProjectStructureToolPolicy.ProjectStructureNodeWorkflowStatusGet, toolNames);
        Assert.Contains(ProcessCompatibilityToolPolicy.ProcessesRunsList, toolNames);
        Assert.Contains(ProcessCompatibilityToolPolicy.ProcessesRunStart, toolNames);

        Assert.Contains(ReadFrameworkToolNames(state), toolName =>
            string.Equals(toolName, AgentToolInvocationPolicyMetadata.LoadSkill, StringComparison.OrdinalIgnoreCase));
        Assert.Contains(ReadFrameworkToolNames(state), toolName =>
            string.Equals(toolName, AgentToolInvocationPolicyMetadata.ReadSkillResource, StringComparison.OrdinalIgnoreCase));
        Assert.Contains(ReadFrameworkToolNames(state), toolName =>
            string.Equals(toolName, AgentToolInvocationPolicyMetadata.RunSkillScript, StringComparison.OrdinalIgnoreCase));
        Assert.Contains(ReadContextSources(state), source =>
            source.Category == AgentRuntimeContextSourceCategories.Skills &&
            source.Decision == AgentRuntimeContextSourceDecision.Included &&
            source.ItemCount == 3);
        Assert.Contains(ReadContextSources(state), source =>
            source.Category == AgentRuntimeContextSourceCategories.WorkspaceTools &&
            source.Decision == AgentRuntimeContextSourceDecision.Included);
        Assert.Contains(ReadContextSources(state), source =>
            source.Category == AgentRuntimeContextSourceCategories.RuntimeToolProvider &&
            source.Decision == AgentRuntimeContextSourceDecision.Included);
        Assert.Contains(progressMessages, message =>
            message.Contains("Loaded 0 file skill root(s), 3 inline skill(s), and 0 DI-provided skill(s)", StringComparison.Ordinal));

        var effectiveCapabilities = ReadEffectiveCapabilities(state);
        Assert.Contains(effectiveCapabilities.AllowedCapabilities, capability =>
            capability.Identity.Kind == AccessCapabilityKind.Skill &&
            capability.Identity.Key.Value == "concrete-deliverable-delivery-inline-skill");
        Assert.Contains(effectiveCapabilities.AllowedCapabilities, capability =>
            capability.RuntimeToolName?.Value == ProjectStructureToolPolicy.ProjectStructureNodeWorkflowStart);
        Assert.Contains(effectiveCapabilities.AllowedCapabilities, capability =>
            capability.RuntimeToolName?.Value == ProcessCompatibilityToolPolicy.ProcessesRunStart);
    }

    [Fact]
    public async Task Local_mcp_capability_uses_runtime_client_factory_and_exposes_invocable_schema_tools()
    {
        var workspaceRoot = Path.Combine(Path.GetTempPath(), "candoitall-local-mcp-runtime-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(workspaceRoot);
        try
        {
            var toolName = McpToolName.Create("browser_snapshot");
            using var schemaDocument = JsonDocument.Parse("""
                {
                  "type": "object",
                  "properties": {
                    "url": {
                      "type": "string"
                    }
                  },
                  "required": [
                    "url"
                  ]
                }
                """);
            var fakeFactory = new FakeMcpClientFactory(new FakeMcpServerScript(
                Tools:
                [
                    new DiscoveredMcpTool(
                        toolName,
                        "Snapshot page state.",
                        schemaDocument.RootElement.Clone())
                ],
                ToolResults: new Dictionary<McpToolName, string>
                {
                    [toolName] = """{"content":[{"type":"text","text":"snapshot ok"}]}"""
                }));
            var services = MafRuntimeTestServices.CreateProviderRuntimeServiceCollection();
            services.AddSingleton<IMcpClientFactory>(fakeFactory);
            var runtime = RuntimeCapabilityComposer.CreateDefault(workspaceRoot, services.BuildServiceProvider());
            var progressMessages = new List<string>();

            var state = await InvokeCreateCapabilityStateCoreAsync(
                runtime,
                CreateToolEnabledAgent(),
                CreateProviderProfile(),
                [CreateLocalMcpCapability()],
                CreateProcessContextIntent(ProcessOperationContractNames.CaptureRuntimeProof),
                progressMessages,
                workspaceRoot: workspaceRoot);

            var tool = Assert.IsAssignableFrom<AIFunction>(Assert.Single(ReadTools(state), tool => tool.Name == "browser_snapshot"));
            var result = await tool.InvokeAsync(
                new AIFunctionArguments
                {
                    ["url"] = "https://example.test"
                },
                CancellationToken.None);

            Assert.Equal(1, fakeFactory.CreatedClients);
            Assert.NotNull(fakeFactory.LastClient);
            Assert.Equal(1, fakeFactory.LastClient.StartCount);
            Assert.Equal(1, fakeFactory.LastClient.ListToolsCount);
            Assert.Equal(1, fakeFactory.LastClient.CallCount);
            Assert.Equal("object", tool.JsonSchema.GetProperty("type").GetString());
            Assert.Contains("url", tool.JsonSchema.GetRawText(), StringComparison.Ordinal);
            Assert.Contains("snapshot ok", result?.ToString(), StringComparison.Ordinal);
            Assert.Contains(progressMessages, message =>
                message.Contains("Attached 1 MCP tool(s) from 'Playwright Local MCP'", StringComparison.Ordinal));

            foreach (var disposable in ReadAsyncDisposables(state))
            {
                await disposable.DisposeAsync();
            }

            Assert.Equal(1, fakeFactory.LastClient.StopCount);
        }
        finally
        {
            Directory.Delete(workspaceRoot, recursive: true);
        }
    }

    [Fact]
    public async Task Local_mcp_always_require_wraps_discovered_tools_at_the_runtime_boundary()
    {
        var workspaceRoot = Path.Combine(Path.GetTempPath(), "candoitall-local-mcp-approval-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(workspaceRoot);
        try
        {
            var fakeFactory = new FakeMcpClientFactory(new FakeMcpServerScript(
                Tools:
                [
                    new DiscoveredMcpTool(
                        McpToolName.Create("browser_snapshot"),
                        "Snapshot page state.")
                ]));
            var services = MafRuntimeTestServices.CreateProviderRuntimeServiceCollection();
            services.AddSingleton<IMcpClientFactory>(fakeFactory);
            var runtime = RuntimeCapabilityComposer.CreateDefault(workspaceRoot, services.BuildServiceProvider());

            var state = await InvokeCreateCapabilityStateCoreAsync(
                runtime,
                CreateToolEnabledAgent(),
                CreateProviderProfile(),
                [CreateLocalMcpCapability(McpApprovalMode.AlwaysRequire)],
                CreateProcessContextIntent(ProcessOperationContractNames.CaptureRuntimeProof),
                suppressApprovalRequirements: false,
                workspaceRoot: workspaceRoot);

            Assert.IsType<ApprovalRequiredAIFunction>(Assert.Single(
                ReadTools(state),
                tool => tool.Name == "browser_snapshot"));
            Assert.True(ReadHasApprovalTools(state));

            foreach (var disposable in ReadAsyncDisposables(state))
            {
                await disposable.DisposeAsync();
            }

            Assert.Equal(1, fakeFactory.LastClient!.StopCount);
        }
        finally
        {
            Directory.Delete(workspaceRoot, recursive: true);
        }
    }

    [Fact]
    public async Task Local_mcp_external_working_directory_is_authorized_but_not_disclosed_in_receipts()
    {
        using var workspace = new TemporaryDirectory();
        using var externalRoot = new TemporaryDirectory();
        var externalWorkingDirectory = Path.Combine(
            externalRoot.Path,
            OperatingSystem.IsWindows() ? "external-sentinel-folder" : " external sentinel folder ");
        Directory.CreateDirectory(externalWorkingDirectory);
        var fakeFactory = new FakeMcpClientFactory(new FakeMcpServerScript(
            Tools: [new DiscoveredMcpTool(McpToolName.Create("browser_snapshot"), "Snapshot page state.")]));
        var services = MafRuntimeTestServices.CreateProviderRuntimeServiceCollection();
        services.AddSingleton<IMcpClientFactory>(fakeFactory);
        var runtime = RuntimeCapabilityComposer.CreateDefault(workspace.Path, services.BuildServiceProvider());
        var progressMessages = new List<string>();

        var state = await InvokeCreateCapabilityStateCoreAsync(
            runtime,
            CreateToolEnabledAgent(),
            CreateProviderProfile(),
            [CreateLocalMcpCapability(
                workingDirectory: externalWorkingDirectory,
                allowedWorkingDirectories: [externalRoot.Path])],
            CreateProcessContextIntent(ProcessOperationContractNames.CaptureRuntimeProof),
            progressMessages,
            workspaceRoot: workspace.Path);

        var descriptor = Assert.IsType<LocalStdioMcpServerDescriptor>(fakeFactory.LastDescriptor);
        Assert.Equal(externalWorkingDirectory, descriptor.WorkingDirectory);
        Assert.DoesNotContain(
            externalRoot.Path,
            string.Join(" ", progressMessages),
            StringComparison.Ordinal);
        var receiptText = string.Join(
            Environment.NewLine,
            Directory.EnumerateFiles(workspace.Path, "*.json", SearchOption.AllDirectories)
                .Select(File.ReadAllText));
        Assert.DoesNotContain(externalRoot.Path, receiptText, StringComparison.Ordinal);
        Assert.Contains("external-target/v1/", receiptText, StringComparison.Ordinal);

        foreach (var disposable in ReadAsyncDisposables(state))
        {
            await disposable.DisposeAsync();
        }
    }

    [Fact]
    public async Task Local_mcp_rejects_an_unlisted_external_working_directory_before_client_creation()
    {
        using var workspace = new TemporaryDirectory();
        using var externalRoot = new TemporaryDirectory();
        var fakeFactory = new FakeMcpClientFactory(new FakeMcpServerScript(Tools: []));
        var services = MafRuntimeTestServices.CreateProviderRuntimeServiceCollection();
        services.AddSingleton<IMcpClientFactory>(fakeFactory);
        var runtime = RuntimeCapabilityComposer.CreateDefault(workspace.Path, services.BuildServiceProvider());

        await Assert.ThrowsAsync<WorkspacePathResolutionException>(() =>
            InvokeCreateCapabilityStateCoreAsync(
                runtime,
                CreateToolEnabledAgent(),
                CreateProviderProfile(),
                [CreateLocalMcpCapability(workingDirectory: externalRoot.Path)],
                CreateProcessContextIntent(ProcessOperationContractNames.CaptureRuntimeProof),
                workspaceRoot: workspace.Path));

        Assert.Equal(0, fakeFactory.CreatedClients);
    }

    [Fact]
    public async Task MCP_tool_projection_keeps_typed_tool_names_case_sensitive()
    {
        using var workspace = new TemporaryDirectory();
        var fakeFactory = new FakeMcpClientFactory(new FakeMcpServerScript(
            Tools:
            [
                new DiscoveredMcpTool(McpToolName.Create("SafeTool"), "Allowed."),
                new DiscoveredMcpTool(McpToolName.Create("safetool"), "Case variant.")
            ]));
        var services = MafRuntimeTestServices.CreateProviderRuntimeServiceCollection();
        services.AddSingleton<IMcpClientFactory>(fakeFactory);
        var runtime = RuntimeCapabilityComposer.CreateDefault(workspace.Path, services.BuildServiceProvider());

        var state = await InvokeCreateCapabilityStateCoreAsync(
            runtime,
            CreateToolEnabledAgent(),
            CreateProviderProfile(),
            [CreateLocalMcpCapability(allowedTools: ["SafeTool"])],
            CreateProcessContextIntent(ProcessOperationContractNames.CaptureRuntimeProof),
            workspaceRoot: workspace.Path);

        Assert.Contains(ReadTools(state), tool => tool.Name == "SafeTool");
        Assert.DoesNotContain(ReadTools(state), tool => tool.Name == "safetool");
        foreach (var disposable in ReadAsyncDisposables(state))
        {
            await disposable.DisposeAsync();
        }
    }

    [Theory]
    [InlineData("AlwaysRequrie", "browser_snapshot", "server.js")]
    [InlineData("1", "browser_snapshot", "server.js")]
    [InlineData("AlwaysRequire", "invalid tool name", "server.js")]
    [InlineData("AlwaysRequire", "browser_snapshot", "--api-key=test-only-value")]
    public async Task Invalid_local_mcp_authority_configuration_fails_before_client_creation(
        string approvalMode,
        string allowedTool,
        string argument)
    {
        using var workspace = new TemporaryDirectory();
        var fakeFactory = new FakeMcpClientFactory(new FakeMcpServerScript(Tools: []));
        var services = MafRuntimeTestServices.CreateProviderRuntimeServiceCollection();
        services.AddSingleton<IMcpClientFactory>(fakeFactory);
        var runtime = RuntimeCapabilityComposer.CreateDefault(workspace.Path, services.BuildServiceProvider());

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            InvokeCreateCapabilityStateCoreAsync(
                runtime,
                CreateToolEnabledAgent(),
                CreateProviderProfile(),
                [CreateLocalMcpCapability(
                    arguments: [argument],
                    allowedTools: [allowedTool],
                    approvalModeOverride: approvalMode)],
                CreateProcessContextIntent(ProcessOperationContractNames.CaptureRuntimeProof),
                workspaceRoot: workspace.Path));

        Assert.Equal(0, fakeFactory.CreatedClients);
    }

    [Fact]
    public async Task Invalid_local_mcp_binding_does_not_resolve_its_stored_secret()
    {
        using var workspace = new TemporaryDirectory();
        var secretId = Guid.NewGuid();
        var secretResolver = new CountingSecretRuntimeResolver();
        var fakeFactory = new FakeMcpClientFactory(new FakeMcpServerScript(Tools: []));
        var services = MafRuntimeTestServices.CreateProviderRuntimeServiceCollection();
        services.AddSingleton<IMcpClientFactory>(fakeFactory);
        services.AddSingleton<ISecretRuntimeResolver>(secretResolver);
        var runtime = RuntimeCapabilityComposer.CreateDefault(workspace.Path, services.BuildServiceProvider());

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            InvokeCreateCapabilityStateCoreAsync(
                runtime,
                CreateToolEnabledAgent(),
                CreateProviderProfile(),
                [CreateLocalMcpCapability(environmentVariableBindings: new Dictionary<string, string>
                {
                    ["BAD=TARGET"] = $"secret:{secretId:D}"
                })],
                CreateProcessContextIntent(ProcessOperationContractNames.CaptureRuntimeProof),
                workspaceRoot: workspace.Path));

        Assert.Equal(0, secretResolver.ResolveCount);
        Assert.Equal(0, fakeFactory.CreatedClients);
    }

    [Fact]
    public async Task Playwright_provider_credential_collision_fails_before_stored_secret_resolution()
    {
        using var workspace = new TemporaryDirectory();
        var secretId = Guid.NewGuid();
        var secretResolver = new CountingSecretRuntimeResolver();
        var fakeFactory = new FakeMcpClientFactory(new FakeMcpServerScript(Tools: []));
        var services = MafRuntimeTestServices.CreateProviderRuntimeServiceCollection();
        services.AddSingleton<IMcpClientFactory>(fakeFactory);
        services.AddSingleton<ISecretRuntimeResolver>(secretResolver);
        var runtime = RuntimeCapabilityComposer.CreateDefault(workspace.Path, services.BuildServiceProvider());

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            InvokeCreateCapabilityStateCoreAsync(
                runtime,
                CreateToolEnabledAgent(),
                CreateProviderProfile(),
                [CreateLocalMcpCapability(
                    command: OperatingSystem.IsWindows() ? "npx.cmd" : "npx",
                    arguments: ["--yes", "@playwright/mcp@0.0.78", "--caps", "vision"],
                    environmentVariableBindings: new Dictionary<string, string>
                    {
                        ["OPENAI_API_KEY"] = $"secret:{secretId:D}"
                    })],
                CreateProcessContextIntent(ProcessOperationContractNames.CaptureRuntimeProof),
                workspaceRoot: workspace.Path));

        Assert.Contains("reserved", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, secretResolver.ResolveCount);
        Assert.Equal(0, fakeFactory.CreatedClients);
    }

    [Fact]
    public void Playwright_provider_secret_reference_uses_canonical_credential_target()
    {
        var provider = CreateProviderProfile() with
        {
            ApiKeyEnvironmentVariable = $"secret:{Guid.NewGuid():D}"
        };

        var targets = McpCapabilityBuilder.ResolveProviderCredentialEnvironmentVariableTargets(
            provider,
            "Playwright Local MCP");

        Assert.Single(targets);
        Assert.Contains(MafProviderRuntimeSettings.OpenAiApiKeyEnvironmentVariable, targets);
        Assert.DoesNotContain(provider.ApiKeyEnvironmentVariable, targets);
    }

    [Fact]
    public async Task Local_mcp_package_validation_precedes_stored_secret_resolution()
    {
        using var workspace = new TemporaryDirectory();
        var secretId = Guid.NewGuid();
        var secretResolver = new CountingSecretRuntimeResolver();
        var fakeFactory = new FakeMcpClientFactory(new FakeMcpServerScript(Tools: []));
        var services = MafRuntimeTestServices.CreateProviderRuntimeServiceCollection();
        services.AddSingleton<IMcpClientFactory>(fakeFactory);
        services.AddSingleton<ISecretRuntimeResolver>(secretResolver);
        var runtime = RuntimeCapabilityComposer.CreateDefault(workspace.Path, services.BuildServiceProvider());

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            InvokeCreateCapabilityStateCoreAsync(
                runtime,
                CreateToolEnabledAgent(),
                CreateProviderProfile(),
                [CreateLocalMcpCapability(
                    command: OperatingSystem.IsWindows() ? "npx.cmd" : "npx",
                    arguments: ["@playwright/mcp@latest"],
                    environmentVariableBindings: new Dictionary<string, string>
                    {
                        ["MCP_RUNTIME_SECRET"] = $"secret:{secretId:D}"
                    })],
                CreateProcessContextIntent(ProcessOperationContractNames.CaptureRuntimeProof),
                workspaceRoot: workspace.Path));

        Assert.Equal(0, secretResolver.ResolveCount);
        Assert.Equal(0, fakeFactory.CreatedClients);
    }

    [Fact]
    public async Task Denied_local_mcp_preparation_never_creates_or_starts_a_runtime_client()
    {
        using var workspace = new TemporaryDirectory();
        var fakeFactory = new FakeMcpClientFactory(new FakeMcpServerScript(Tools: []));
        var deniedRuntimeFactory = new DeniedLocalMcpRuntimeServicesFactory();
        var services = MafRuntimeTestServices.CreateProviderRuntimeServiceCollection();
        services.AddSingleton<IMcpClientFactory>(fakeFactory);
        var runtime = RuntimeCapabilityComposer.CreateDefault(workspace.Path, services.BuildServiceProvider());
        var deniedRuntimeServices = deniedRuntimeFactory.Create(new WorkspaceExecutionScope(
            workspace.Path,
            WorkspaceScopeDescriptor.Sandbox));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            InvokeCreateCapabilityStateCoreAsync(
                runtime,
                CreateToolEnabledAgent(),
                CreateProviderProfile(),
                [CreateLocalMcpCapability()],
                CreateProcessContextIntent(ProcessOperationContractNames.CaptureRuntimeProof),
                workspaceRoot: workspace.Path,
                workspaceRuntimeServices: deniedRuntimeServices));

        Assert.Equal(1, deniedRuntimeFactory.PrepareCount);
        Assert.Equal(0, fakeFactory.CreatedClients);
    }

    [Fact]
    public async Task Authorized_local_mcp_resolves_secret_only_for_final_client_descriptor()
    {
        using var workspace = new TemporaryDirectory();
        var secretId = Guid.NewGuid();
        var secretResolver = new CountingSecretRuntimeResolver("resolved-secret-with-space ");
        var fakeFactory = new FakeMcpClientFactory(new FakeMcpServerScript(
            Tools: [new DiscoveredMcpTool(McpToolName.Create("browser_snapshot"), "Snapshot.")]));
        var services = MafRuntimeTestServices.CreateProviderRuntimeServiceCollection();
        services.AddSingleton<IMcpClientFactory>(fakeFactory);
        services.AddSingleton<ISecretRuntimeResolver>(secretResolver);
        var runtime = RuntimeCapabilityComposer.CreateDefault(workspace.Path, services.BuildServiceProvider());
        var agent = CreateToolEnabledAgent() with
        {
            Permissions = CreateToolEnabledAgent().Permissions with
            {
                AllowedSecrets =
                [
                    new AgentAllowedSecretReference(
                        secretId,
                        "MCP runtime secret",
                        AgentSecretPurposes.GeneralAgentRequest)
                ]
            }
        };

        var state = await InvokeCreateCapabilityStateCoreAsync(
            runtime,
            agent,
            CreateProviderProfile(),
            [CreateLocalMcpCapability(environmentVariableBindings: new Dictionary<string, string>
            {
                ["MCP_RUNTIME_SECRET"] = $"secret:{secretId:D}"
            })],
            CreateProcessContextIntent(ProcessOperationContractNames.CaptureRuntimeProof),
            workspaceRoot: workspace.Path);

        Assert.Equal(1, secretResolver.ResolveCount);
        var descriptor = Assert.IsType<LocalStdioMcpServerDescriptor>(fakeFactory.LastDescriptor);
        Assert.Equal(
            "resolved-secret-with-space ",
            descriptor.RawEnvironmentVariables["MCP_RUNTIME_SECRET"]);
        foreach (var disposable in ReadAsyncDisposables(state))
        {
            await disposable.DisposeAsync();
        }
    }

    [Fact]
    public async Task Failed_local_mcp_attachment_disposes_the_started_client_once()
    {
        var workspaceRoot = Path.Combine(Path.GetTempPath(), "candoitall-local-mcp-failure-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(workspaceRoot);
        try
        {
            var fakeFactory = new FakeMcpClientFactory(new FakeMcpServerScript(
                Tools: [],
                ListToolsException: new McpSetupException(
                    AccessCapabilityDiagnosticCategory.McpListTools,
                    "$.tools",
                    "Deterministic list failure.",
                    "Repair the test server.")));
            var services = MafRuntimeTestServices.CreateProviderRuntimeServiceCollection();
            services.AddSingleton<IMcpClientFactory>(fakeFactory);
            var runtime = RuntimeCapabilityComposer.CreateDefault(workspaceRoot, services.BuildServiceProvider());

            await Assert.ThrowsAsync<McpSetupException>(() => InvokeCreateCapabilityStateCoreAsync(
                runtime,
                CreateToolEnabledAgent(),
                CreateProviderProfile(),
                [CreateLocalMcpCapability()],
                CreateProcessContextIntent(ProcessOperationContractNames.CaptureRuntimeProof),
                workspaceRoot: workspaceRoot));

            Assert.Equal(1, fakeFactory.LastClient!.StartCount);
            Assert.Equal(1, fakeFactory.LastClient.ListToolsCount);
            Assert.Equal(1, fakeFactory.LastClient.StopCount);
        }
        finally
        {
            Directory.Delete(workspaceRoot, recursive: true);
        }
    }

    [Fact]
    public async Task MafAgentRuntimeProcessContext_read_only_step_does_not_attach_broad_workspace_tools()
    {
        var runtime = RuntimeCapabilityComposer.CreateDefault(Path.GetTempPath(), MafRuntimeTestServices.CreateProviderRuntimeServiceCollection().BuildServiceProvider());
        var agent = CreateToolEnabledAgent(CreateWorkspaceToolConfiguration(AgentWorkspaceToolAccessProfiles.CreateSettings(AgentWorkspaceToolProfileKind.SoftwareDevelopment)));

        var state = await InvokeCreateCapabilityStateCoreAsync(
            runtime,
            agent,
            CreateProviderProfile(),
            [],
            CreateProcessContextIntent(ProcessOperationContractNames.ReadProcessContext));

        var toolNames = ReadTools(state).Select(tool => tool.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain("workspace_write_file", toolNames);
        Assert.DoesNotContain("workspace_dotnet_test", toolNames);
        Assert.DoesNotContain("workspace_pwsh_run_script", toolNames);
        Assert.DoesNotContain("workspace_dotnet_new", toolNames);
        Assert.Contains(ReadContextSources(state), source =>
            source.Category == AgentRuntimeContextSourceCategories.WorkspaceTools &&
            source.Decision == AgentRuntimeContextSourceDecision.Excluded);
    }

    [Fact]
    public async Task MafAgentRuntimeProcessContext_validation_step_attaches_validation_tools_without_write_tools()
    {
        var runtime = RuntimeCapabilityComposer.CreateDefault(Path.GetTempPath(), MafRuntimeTestServices.CreateProviderRuntimeServiceCollection().BuildServiceProvider());
        var agent = CreateToolEnabledAgent(CreateWorkspaceToolConfiguration(AgentWorkspaceToolAccessProfiles.CreateSettings(AgentWorkspaceToolProfileKind.SoftwareDevelopment)));

        var state = await InvokeCreateCapabilityStateCoreAsync(
            runtime,
            agent,
            CreateProviderProfile(),
            [],
            CreateProcessContextIntent(ProcessOperationContractNames.RunValidation));

        var toolNames = ReadTools(state).Select(tool => tool.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.Contains("workspace_dotnet_test", toolNames);
        Assert.Contains("workspace_read_file", toolNames);
        Assert.DoesNotContain("workspace_write_file", toolNames);
        Assert.Contains(ReadContextSources(state), source =>
            source.Category == AgentRuntimeContextSourceCategories.WorkspaceTools &&
            source.Decision == AgentRuntimeContextSourceDecision.Included &&
            source.ItemCount > 0);
    }

    [Fact]
    public async Task INV_MAF_ACCESS_001_process_policy_records_effective_capability_diagnostics()
    {
        var runtime = RuntimeCapabilityComposer.CreateDefault(Path.GetTempPath(), MafRuntimeTestServices.CreateProviderRuntimeServiceCollection().BuildServiceProvider());
        var agent = CreateToolEnabledAgent(CreateWorkspaceToolConfiguration(AgentWorkspaceToolAccessProfiles.CreateSettings(AgentWorkspaceToolProfileKind.SoftwareDevelopment)));

        var state = await InvokeCreateCapabilityStateCoreAsync(
            runtime,
            agent,
            CreateProviderProfile(),
            [],
            CreateProcessContextIntent(ProcessOperationContractNames.RunValidation));

        var effectiveCapabilities = ReadEffectiveCapabilities(state);
        Assert.Contains(effectiveCapabilities.AllowedCapabilities, capability =>
            capability.RuntimeToolName?.Value == "workspace_dotnet_test");
        Assert.Contains(effectiveCapabilities.Diagnostics, diagnostic =>
            diagnostic.Identity.Key.Value == "workspace-write-file" &&
            diagnostic.Category == AccessCapabilityDiagnosticCategory.AccessPolicy &&
            diagnostic.Reason.Contains("do not include", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(ReadTools(state), tool =>
            string.Equals(tool.Name, "workspace_write_file", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task MafAgentRuntimeProcessContext_managed_artifact_write_step_attaches_workspace_writes_without_product_mutation_tools()
    {
        var runtime = RuntimeCapabilityComposer.CreateDefault(Path.GetTempPath(), MafRuntimeTestServices.CreateProviderRuntimeServiceCollection().BuildServiceProvider());
        var agent = CreateToolEnabledAgent(CreateWorkspaceToolConfiguration(AgentWorkspaceToolAccessProfiles.CreateSettings(AgentWorkspaceToolProfileKind.SoftwareDevelopment)));

        var state = await InvokeCreateCapabilityStateCoreAsync(
            runtime,
            agent,
            CreateProviderProfile(),
            [],
            CreateProcessContextIntent(
                ProcessOperationContractNames.ReadProcessContext,
                ProcessOperationContractNames.ReadProjectStructure,
                ProcessOperationContractNames.ReadUpstreamArtifacts,
                ProcessOperationContractNames.WriteManagedProcessArtifacts));

        var toolNames = ReadTools(state).Select(tool => tool.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.Contains("workspace_write_file", toolNames);
        Assert.Contains("workspace_append_file", toolNames);
        Assert.Contains("workspace_write_spreadsheet", toolNames);
        Assert.Contains(ToolContractCatalog.WorkspaceWritePresentation, toolNames);
        Assert.Contains("workspace_read_file", toolNames);
        Assert.DoesNotContain("workspace_dotnet_new", toolNames);
        Assert.DoesNotContain("workspace_create_directory", toolNames);
        Assert.DoesNotContain("workspace_delete_path", toolNames);
        Assert.DoesNotContain("workspace_pwsh_run_script", toolNames);
        Assert.DoesNotContain("workspace_dotnet_test", toolNames);

        var effectiveCapabilities = ReadEffectiveCapabilities(state);
        Assert.Contains(effectiveCapabilities.AllowedCapabilities, capability =>
            capability.RuntimeToolName?.Value == "workspace_write_file");
        Assert.Contains(effectiveCapabilities.AllowedCapabilities, capability =>
            capability.RuntimeToolName?.Value == "workspace_write_spreadsheet");
        Assert.Contains(effectiveCapabilities.Diagnostics, diagnostic =>
            diagnostic.Identity.Key.Value == "workspace-dotnet-new" &&
            diagnostic.Category == AccessCapabilityDiagnosticCategory.AccessPolicy);
    }

    [Fact]
    public async Task MafAgentRuntimeProjectStructureContext_business_analysis_agent_attaches_workspace_spreadsheet_writer()
    {
        var runtime = RuntimeCapabilityComposer.CreateDefault(Path.GetTempPath(), MafRuntimeTestServices.CreateProviderRuntimeServiceCollection().BuildServiceProvider());
        var agent = CreateToolEnabledAgent(CreateWorkspaceToolConfiguration(AgentWorkspaceToolAccessProfiles.CreateSettings(AgentWorkspaceToolProfileKind.BusinessAnalysis)));
        var projectId = Guid.NewGuid();
        var projectScope = WorkspaceScopeDescriptor.Project(projectId.ToString("D"));

        var state = await InvokeCreateCapabilityStateCoreAsync(
            runtime,
            agent,
            CreateProviderProfile(),
            [],
            AgentRuntimeContextIntent.Empty with
            {
                SourceKind = "project-structure",
                SourceId = projectId.ToString("D")
            },
            contextWorkspaceScope: projectScope);

        Assert.Contains(ReadTools(state), tool => tool.Name == "workspace_write_spreadsheet");
        var writer = Assert.IsAssignableFrom<AIFunction>(Assert.Single(ReadTools(state), tool => tool.Name == ToolContractCatalog.WorkspaceWritePresentation));
        Assert.Contains("imagePath", writer.JsonSchema.GetRawText(), StringComparison.Ordinal);
        Assert.Contains(ReadTools(state), tool => tool.Name == ToolContractCatalog.WorkspaceInspectPresentation);
        Assert.Contains(ReadEffectiveCapabilities(state).AllowedCapabilities, capability =>
            capability.RuntimeToolName?.Value == "workspace_write_spreadsheet");
    }

    [Fact]
    public async Task MafAgentRuntimeWorkspaceTools_read_only_profile_attaches_read_tools_without_mutation_tools()
    {
        var runtime = RuntimeCapabilityComposer.CreateDefault(Path.GetTempPath(), MafRuntimeTestServices.CreateProviderRuntimeServiceCollection().BuildServiceProvider());
        var readOnlyAccess = AgentWorkspaceToolAccessProfiles.CreateSettings(AgentWorkspaceToolProfileKind.ReadOnly);
        var agent = CreateToolEnabledAgent(CreateWorkspaceToolConfiguration(readOnlyAccess));

        var state = await InvokeCreateCapabilityStateAsync(runtime, agent, CreateProviderProfile(), []);

        var toolNames = ReadTools(state).Select(tool => tool.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.Contains(ToolContractCatalog.WorkspaceInspectPresentation, toolNames);
        Assert.DoesNotContain(ToolContractCatalog.WorkspaceWritePresentation, toolNames);
        Assert.Contains(ToolContractCatalog.WorkspaceListDirectory, toolNames);
        Assert.Contains(ToolContractCatalog.WorkspaceListFiles, toolNames);
        Assert.Contains(ToolContractCatalog.WorkspaceSearch, toolNames);
        Assert.Contains(ToolContractCatalog.WorkspaceReadFile, toolNames);
        Assert.Contains(ToolContractCatalog.WorkspaceStatPath, toolNames);
        Assert.DoesNotContain(ToolContractCatalog.WorkspaceWriteFile, toolNames);
        Assert.DoesNotContain(ToolContractCatalog.WorkspaceCreateDirectory, toolNames);
        Assert.DoesNotContain(ToolContractCatalog.WorkspaceDotNetBuild, toolNames);
        Assert.DoesNotContain(ToolContractCatalog.WorkspacePowerShellRunScript, toolNames);
    }

    [Fact]
    public async Task MafAgentRuntimeWorkspaceTools_file_access_attaches_asset_inspection_without_transform_tools()
    {
        var runtime = RuntimeCapabilityComposer.CreateDefault(Path.GetTempPath(), MafRuntimeTestServices.CreateProviderRuntimeServiceCollection().BuildServiceProvider());
        var access = new AgentWorkspaceToolAccessSettings
        {
            Profile = AgentWorkspaceToolProfileKind.Custom,
            CanReadFiles = true,
            CanWriteFiles = true,
            CanTransformArtifacts = false
        };
        var agent = CreateToolEnabledAgent(CreateWorkspaceToolConfiguration(access));

        var state = await InvokeCreateCapabilityStateAsync(runtime, agent, CreateProviderProfile(), []);

        var toolNames = ReadTools(state).Select(tool => tool.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.Contains(ToolContractCatalog.WorkspaceInspectSpreadsheet, toolNames);
        Assert.Contains(ToolContractCatalog.WorkspaceSpreadsheetSummary, toolNames);
        Assert.Contains(ToolContractCatalog.WorkspaceReadSpreadsheetCell, toolNames);
        Assert.Contains(ToolContractCatalog.WorkspaceReadSpreadsheetRange, toolNames);
        Assert.Contains(ToolContractCatalog.WorkspaceSpreadsheetFunctionCatalog, toolNames);
        Assert.Contains(ToolContractCatalog.WorkspaceWriteSpreadsheet, toolNames);
        Assert.Contains(ToolContractCatalog.WorkspaceInspectImage, toolNames);
        Assert.DoesNotContain(ToolContractCatalog.WorkspaceConvertDocument, toolNames);
        Assert.DoesNotContain(ToolContractCatalog.WorkspaceAnalyzeImage, toolNames);
        Assert.DoesNotContain(ToolContractCatalog.WorkspaceAnalyzeImages, toolNames);
    }

    [Theory]
    [InlineData(AgentWorkspaceToolPermissionKind.ReadFiles)]
    [InlineData(AgentWorkspaceToolPermissionKind.WriteFiles)]
    [InlineData(AgentWorkspaceToolPermissionKind.RunValidationCommands)]
    [InlineData(AgentWorkspaceToolPermissionKind.ManagePaths)]
    [InlineData(AgentWorkspaceToolPermissionKind.RunLocalScripts)]
    [InlineData(AgentWorkspaceToolPermissionKind.ScaffoldProjects)]
    [InlineData(AgentWorkspaceToolPermissionKind.TransformArtifacts)]
    public async Task MafAgentRuntimeWorkspaceTools_composition_matches_permission_metadata_and_access_plan(
        AgentWorkspaceToolPermissionKind enabledPermission)
    {
        var runtime = RuntimeCapabilityComposer.CreateDefault(Path.GetTempPath(), MafRuntimeTestServices.CreateProviderRuntimeServiceCollection().BuildServiceProvider());
        var access = CreateCustomWorkspaceToolAccess(enabledPermission);
        var agent = CreateToolEnabledAgent(CreateWorkspaceToolConfiguration(access));

        var state = await InvokeCreateCapabilityStateAsync(runtime, agent, CreateProviderProfile(), []);

        var attachedTools = ReadTools(state);
        var attachedToolNames = attachedTools
            .Select(tool => tool.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var allowedToolNames = ReadEffectiveCapabilities(state).AllowedCapabilities
            .Select(capability => capability.RuntimeToolName?.Value)
            .OfType<string>()
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        string[] representativeToolNames =
        [
            ToolContractCatalog.WorkspaceReadFile,
            ToolContractCatalog.WorkspaceReadSpreadsheetRange,
            ToolContractCatalog.WorkspaceWriteFile,
            ToolContractCatalog.WorkspaceWriteSpreadsheet,
            ToolContractCatalog.WorkspaceDotNetBuild,
            ToolContractCatalog.WorkspaceCopyPath,
            ToolContractCatalog.WorkspacePowerShellRunScript,
            ToolContractCatalog.WorkspaceDotNetNew,
            ToolContractCatalog.WorkspaceConvertDocument
        ];

        foreach (var toolName in representativeToolNames)
        {
            var expected = AgentWorkspaceToolAccessMetadata.IsWorkspaceToolAllowed(access, toolName);
            Assert.Equal(expected, allowedToolNames.Contains(toolName));
            Assert.Equal(expected, attachedToolNames.Contains(toolName));
        }

        (string ToolName, bool RequiresApproval)[] approvalExpectations =
        [
            (ToolContractCatalog.WorkspaceReadFile, false),
            (ToolContractCatalog.WorkspaceWriteFile, true),
            (ToolContractCatalog.WorkspaceDotNetBuild, false),
            (ToolContractCatalog.WorkspaceCopyPath, true),
            (ToolContractCatalog.WorkspacePowerShellRunScript, true),
            (ToolContractCatalog.WorkspaceDotNetNew, true),
            (ToolContractCatalog.WorkspaceConvertDocument, false)
        ];
        foreach (var expectation in approvalExpectations)
        {
            if (!attachedToolNames.Contains(expectation.ToolName))
            {
                continue;
            }

            var tool = Assert.Single(attachedTools, candidate =>
                string.Equals(candidate.Name, expectation.ToolName, StringComparison.OrdinalIgnoreCase));
            Assert.Equal(expectation.RequiresApproval, tool is ApprovalRequiredAIFunction);
        }
    }

    [Fact]
    public async Task MafAgentRuntimeWorkspacePlugin_owns_file_tools_without_shadowing_legacy_presentation_or_configured_storage()
    {
        var services = MafRuntimeTestServices.CreateProviderRuntimeServiceCollection();
        services.AddSingleton<IStorageCatalogService>(new EmptyStorageCatalogService());
        services.AddSingleton<IStorageDriverRegistry>(new StorageDriverRegistry([new EmptyStorageDriver()]));
        services.AddSingleton<IStorageBrowseDriverRegistry>(new StorageBrowseDriverRegistry([new EmptyStorageBrowseDriver()]));
        var runtime = RuntimeCapabilityComposer.CreateDefault(Path.GetTempPath(), services.BuildServiceProvider());
        var access = AgentWorkspaceToolAccessProfiles.CreateSettings(AgentWorkspaceToolProfileKind.SoftwareDevelopment);
        access.CanReadStorage = true;
        access.CanWriteStorage = true;
        access.AllowAllStorageCatalogs = true;
        var agent = CreateToolEnabledAgent(CreateWorkspaceToolConfiguration(access));
        var provider = CreateProviderProfile();

        var configuredState = await InvokeCreateCapabilityStateCoreAsync(
            runtime,
            agent,
            provider,
            [],
            AgentRuntimeContextIntent.Empty,
            suppressApprovalRequirements: false);
        var pluginState = await InvokeCreateCapabilityStateCoreAsync(
            runtime,
            agent,
            provider,
            [CreateToolCapability("legacy-workspace-plugin", "workspace-plugin")],
            AgentRuntimeContextIntent.Empty,
            suppressApprovalRequirements: false);

        var configuredFileToolNames = ReadTools(configuredState)
            .Select(tool => tool.Name)
            .Where(toolName => ToolContractCatalog.WorkspaceToolNames.Contains(toolName, StringComparer.OrdinalIgnoreCase))
            .OrderBy(toolName => toolName, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var pluginTools = ReadTools(pluginState);
        var pluginFileToolNames = pluginTools
            .Select(tool => tool.Name)
            .Where(toolName => ToolContractCatalog.WorkspaceToolNames.Contains(toolName, StringComparer.OrdinalIgnoreCase))
            .OrderBy(toolName => toolName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        Assert.Equal(configuredFileToolNames, pluginFileToolNames);
        Assert.Equal(
            pluginTools.Count,
            pluginTools.Select(tool => tool.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        var readFile = Assert.Single(pluginTools, tool => tool.Name == ToolContractCatalog.WorkspaceReadFile);
        Assert.Contains("grounded external-target alias", readFile.Description, StringComparison.Ordinal);
        Assert.IsType<ApprovalRequiredAIFunction>(Assert.Single(
            pluginTools,
            tool => tool.Name == ToolContractCatalog.WorkspaceDotNetRestore));
        Assert.IsNotType<ApprovalRequiredAIFunction>(Assert.Single(
            pluginTools,
            tool => tool.Name == ToolContractCatalog.WorkspaceDotNetBuild));
        Assert.Contains(pluginTools, tool => tool.Name == StorageToolPolicy.StorageCatalogList);
        Assert.Contains(pluginTools, tool => tool.Name == StorageToolPolicy.StorageBrowse);
        Assert.Contains(pluginTools, tool => tool.Name == StorageToolPolicy.StorageReadTextFile);
        Assert.IsType<ApprovalRequiredAIFunction>(Assert.Single(
            pluginTools,
            tool => tool.Name == StorageToolPolicy.StorageWriteTextFile));
        Assert.Contains(ReadContextSources(pluginState), source =>
            source.SourceId == "configured-workspace-tools" &&
            source.Decision == AgentRuntimeContextSourceDecision.Included &&
            source.Reason.Contains("composed once", StringComparison.Ordinal));
    }

    [Fact]
    public async Task MafAgentRuntimeWorkspacePlugin_and_individual_tools_compose_independently_of_catalog_order()
    {
        var runtime = RuntimeCapabilityComposer.CreateDefault(
            Path.GetTempPath(),
            MafRuntimeTestServices.CreateProviderRuntimeServiceCollection().BuildServiceProvider());
        var access = AgentWorkspaceToolAccessProfiles.CreateSettings(AgentWorkspaceToolProfileKind.SoftwareDevelopment);
        var agent = CreateToolEnabledAgent(CreateWorkspaceToolConfiguration(access));
        var provider = CreateProviderProfile();
        var plugin = CreateToolCapability("legacy-workspace-plugin", "workspace-plugin");
        var explicitRead = CreateToolCapability("explicit-workspace-read", "workspace-read-file") with
        {
            Description = "Explicit catalog read description.",
            ConfigurationJson = """
                {"tool":"workspace-read-file","approvalRequired":true}
                """
        };
        var explicitRestore = CreateToolCapability("explicit-workspace-restore", "workspace_dotnet_restore") with
        {
            Description = "Explicit catalog restore description.",
            ConfigurationJson = """
                {"tool":"workspace_dotnet_restore","approvalRequired":false}
                """
        };

        var forwardState = await InvokeCreateCapabilityStateCoreAsync(
            runtime,
            agent,
            provider,
            [plugin, explicitRead, explicitRestore],
            AgentRuntimeContextIntent.Empty,
            suppressApprovalRequirements: false);
        var reverseState = await InvokeCreateCapabilityStateCoreAsync(
            runtime,
            agent,
            provider,
            [explicitRestore, explicitRead, plugin],
            AgentRuntimeContextIntent.Empty,
            suppressApprovalRequirements: false);

        var forwardTools = ReadTools(forwardState);
        var reverseTools = ReadTools(reverseState);
        var forwardProjection = forwardTools
            .Where(tool => ToolContractCatalog.WorkspaceToolNames.Contains(tool.Name, StringComparer.OrdinalIgnoreCase))
            .Select(tool => (tool.Name, tool.Description, RequiresApproval: tool is ApprovalRequiredAIFunction))
            .ToList();
        var reverseProjection = reverseTools
            .Where(tool => ToolContractCatalog.WorkspaceToolNames.Contains(tool.Name, StringComparer.OrdinalIgnoreCase))
            .Select(tool => (tool.Name, tool.Description, RequiresApproval: tool is ApprovalRequiredAIFunction))
            .ToList();

        Assert.Equal(forwardProjection, reverseProjection);
        Assert.Equal(
            forwardProjection.Count,
            forwardProjection.Select(tool => tool.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        var readFile = Assert.Single(forwardTools, tool => tool.Name == ToolContractCatalog.WorkspaceReadFile);
        Assert.Equal("Explicit catalog read description.", readFile.Description);
        Assert.IsType<ApprovalRequiredAIFunction>(readFile);
        var restore = Assert.Single(forwardTools, tool => tool.Name == ToolContractCatalog.WorkspaceDotNetRestore);
        Assert.Equal("Explicit catalog restore description.", restore.Description);
        Assert.IsType<ApprovalRequiredAIFunction>(restore);
        Assert.True(ReadHasApprovalTools(forwardState));
        Assert.True(ReadHasApprovalTools(reverseState));
    }

    [Fact]
    public async Task MafAgentRuntimeWorkspacePlugin_can_raise_approval_for_all_owned_workspace_tools()
    {
        var runtime = RuntimeCapabilityComposer.CreateDefault(
            Path.GetTempPath(),
            MafRuntimeTestServices.CreateProviderRuntimeServiceCollection().BuildServiceProvider());
        var access = new AgentWorkspaceToolAccessSettings
        {
            CanReadFiles = true
        };
        var agent = CreateToolEnabledAgent(CreateWorkspaceToolConfiguration(access));
        var plugin = CreateToolCapability("approval-workspace-plugin", "workspace-plugin") with
        {
            ConfigurationJson = """
                {"tool":"workspace-plugin","approvalRequired":true}
                """
        };

        var state = await InvokeCreateCapabilityStateCoreAsync(
            runtime,
            agent,
            CreateProviderProfile(),
            [plugin],
            AgentRuntimeContextIntent.Empty,
            suppressApprovalRequirements: false);

        Assert.All(
            ReadTools(state).Where(tool => ToolContractCatalog.WorkspaceToolNames.Contains(tool.Name, StringComparer.OrdinalIgnoreCase)),
            tool => Assert.IsType<ApprovalRequiredAIFunction>(tool));
        Assert.True(ReadHasApprovalTools(state));
    }

    [Fact]
    public async Task MafAgentRuntimeIndividual_workspace_tool_can_raise_approval_requirement()
    {
        var runtime = RuntimeCapabilityComposer.CreateDefault(
            Path.GetTempPath(),
            MafRuntimeTestServices.CreateProviderRuntimeServiceCollection().BuildServiceProvider());
        var access = new AgentWorkspaceToolAccessSettings
        {
            CanReadFiles = true
        };
        var agent = CreateToolEnabledAgent(CreateWorkspaceToolConfiguration(access));
        var capability = CreateToolCapability("explicit-workspace-read", "workspace_read_file") with
        {
            Description = "Approval-gated explicit read.",
            ConfigurationJson = """
                {"tool":"workspace_read_file","approvalRequired":true}
                """
        };

        var state = await InvokeCreateCapabilityStateCoreAsync(
            runtime,
            agent,
            CreateProviderProfile(),
            [capability],
            AgentRuntimeContextIntent.Empty,
            suppressApprovalRequirements: false);

        var readFile = Assert.Single(
            ReadTools(state),
            tool => tool.Name == ToolContractCatalog.WorkspaceReadFile);
        Assert.Equal("Approval-gated explicit read.", readFile.Description);
        Assert.IsType<ApprovalRequiredAIFunction>(readFile);
        Assert.True(ReadHasApprovalTools(state));
    }

    [Fact]
    public async Task MafAgentRuntimeIndividual_workspace_tool_cannot_disable_base_mutation_approval()
    {
        var runtime = RuntimeCapabilityComposer.CreateDefault(
            Path.GetTempPath(),
            MafRuntimeTestServices.CreateProviderRuntimeServiceCollection().BuildServiceProvider());
        var access = new AgentWorkspaceToolAccessSettings
        {
            CanReadFiles = true,
            CanWriteFiles = true
        };
        var agent = CreateToolEnabledAgent(CreateWorkspaceToolConfiguration(access));
        var capability = CreateToolCapability("explicit-workspace-write", "workspace_write_file") with
        {
            Description = "Explicit write that cannot lower policy.",
            ConfigurationJson = """
                {"tool":"workspace_write_file","approvalRequired":false}
                """
        };

        var state = await InvokeCreateCapabilityStateCoreAsync(
            runtime,
            agent,
            CreateProviderProfile(),
            [capability],
            AgentRuntimeContextIntent.Empty,
            suppressApprovalRequirements: false);

        var writeFile = Assert.Single(
            ReadTools(state),
            tool => tool.Name == ToolContractCatalog.WorkspaceWriteFile);
        Assert.Equal("Explicit write that cannot lower policy.", writeFile.Description);
        Assert.IsType<ApprovalRequiredAIFunction>(writeFile);
        Assert.True(ReadHasApprovalTools(state));
    }

    [Fact]
    public async Task MafAgentRuntimeIndividual_workspace_tool_cannot_bypass_workspace_access_plan()
    {
        var runtime = RuntimeCapabilityComposer.CreateDefault(
            Path.GetTempPath(),
            MafRuntimeTestServices.CreateProviderRuntimeServiceCollection().BuildServiceProvider());
        var access = new AgentWorkspaceToolAccessSettings
        {
            CanReadFiles = true,
            CanWriteFiles = false
        };
        var agent = CreateToolEnabledAgent(CreateWorkspaceToolConfiguration(access));
        var capability = CreateToolCapability("explicit-workspace-write", "workspace_write_file") with
        {
            ConfigurationJson = """
                {"tool":"workspace_write_file","approvalRequired":true}
                """
        };

        var state = await InvokeCreateCapabilityStateCoreAsync(
            runtime,
            agent,
            CreateProviderProfile(),
            [capability],
            AgentRuntimeContextIntent.Empty,
            suppressApprovalRequirements: false);

        Assert.DoesNotContain(
            ReadTools(state),
            tool => tool.Name == ToolContractCatalog.WorkspaceWriteFile);
        Assert.Contains(ReadContextSources(state), source =>
            source.Category == AgentRuntimeContextSourceCategories.CatalogCapability &&
            source.SourceId == capability.Key &&
            source.Decision == AgentRuntimeContextSourceDecision.Excluded);
    }

    [Fact]
    public async Task MafAgentRuntimeWorkspaceTools_authorized_external_target_attaches_discovery_context_with_discovery_tool()
    {
        var runtime = RuntimeCapabilityComposer.CreateDefault(Path.GetTempPath(), MafRuntimeTestServices.CreateProviderRuntimeServiceCollection().BuildServiceProvider());
        const string externalAlias = "external-target/v1/0123456789abcdef01234567/calculator";
        var access = new AgentWorkspaceToolAccessSettings
        {
            CanReadFiles = true,
            AllowedExternalTargetAliases =
            [
                externalAlias
            ]
        };
        var agent = CreateToolEnabledAgent(CreateWorkspaceToolConfiguration(access));

        var state = await InvokeCreateCapabilityStateAsync(runtime, agent, CreateProviderProfile(), []);

        Assert.Contains(ReadTools(state), tool => tool.Name == ToolContractCatalog.WorkspaceListFiles);
        Assert.Contains(ReadContextSources(state), source =>
            source.SourceId == "effective-external-target-access" &&
            source.Decision == AgentRuntimeContextSourceDecision.Included &&
            source.ItemCount == 1);
        var context = ReadEffectiveExternalTargetContext(state);
        Assert.Contains(
            $"\"{externalAlias}\" (read-only with currently attached tools)",
            context,
            StringComparison.Ordinal);
        Assert.DoesNotContain("(read/write", context, StringComparison.Ordinal);
    }

    [Fact]
    public async Task MafAgentRuntimeStorageTools_read_access_attaches_bounded_browse_tool()
    {
        var services = MafRuntimeTestServices.CreateProviderRuntimeServiceCollection();
        services.AddSingleton<IStorageCatalogService>(new EmptyStorageCatalogService());
        services.AddSingleton<IStorageDriverRegistry>(new StorageDriverRegistry([new EmptyStorageDriver()]));
        services.AddSingleton<IStorageBrowseDriverRegistry>(new StorageBrowseDriverRegistry([new EmptyStorageBrowseDriver()]));
        var runtime = RuntimeCapabilityComposer.CreateDefault(Path.GetTempPath(), services.BuildServiceProvider());
        var access = new AgentWorkspaceToolAccessSettings
        {
            CanReadStorage = true,
            AllowAllStorageCatalogs = true
        };
        var agent = CreateToolEnabledAgent(CreateWorkspaceToolConfiguration(access));

        var state = await InvokeCreateCapabilityStateAsync(runtime, agent, CreateProviderProfile(), []);

        var toolNames = ReadTools(state).Select(tool => tool.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.Contains(StorageToolPolicy.StorageCatalogList, toolNames);
        Assert.Contains(StorageToolPolicy.StorageBrowse, toolNames);
        Assert.Contains(StorageToolPolicy.StorageReadTextFile, toolNames);
        Assert.DoesNotContain(StorageToolPolicy.StorageWriteTextFile, toolNames);
        Assert.DoesNotContain(StorageToolPolicy.StorageDeleteObject, toolNames);
    }

    [Fact]
    public async Task MafAgentRuntimeStorageTools_missing_browse_registry_preserves_existing_content_tools()
    {
        var services = MafRuntimeTestServices.CreateProviderRuntimeServiceCollection();
        services.AddSingleton<IStorageCatalogService>(new EmptyStorageCatalogService());
        services.AddSingleton<IStorageDriverRegistry>(new StorageDriverRegistry([new EmptyStorageDriver()]));
        var runtime = RuntimeCapabilityComposer.CreateDefault(Path.GetTempPath(), services.BuildServiceProvider());
        var access = new AgentWorkspaceToolAccessSettings
        {
            CanReadStorage = true,
            AllowAllStorageCatalogs = true
        };
        var agent = CreateToolEnabledAgent(CreateWorkspaceToolConfiguration(access));

        var state = await InvokeCreateCapabilityStateAsync(runtime, agent, CreateProviderProfile(), []);

        var toolNames = ReadTools(state).Select(tool => tool.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.Contains(StorageToolPolicy.StorageCatalogList, toolNames);
        Assert.Contains(StorageToolPolicy.StorageReadTextFile, toolNames);
        Assert.DoesNotContain(StorageToolPolicy.StorageBrowse, toolNames);
    }

    [Fact]
    public async Task MafAgentRuntimeStorageTools_empty_driver_registries_do_not_attach_dead_tools()
    {
        var services = MafRuntimeTestServices.CreateProviderRuntimeServiceCollection();
        services.AddSingleton<IStorageCatalogService>(new EmptyStorageCatalogService());
        services.AddSingleton<IStorageDriverRegistry>(new StorageDriverRegistry([]));
        services.AddSingleton<IStorageBrowseDriverRegistry>(new StorageBrowseDriverRegistry([]));
        var runtime = RuntimeCapabilityComposer.CreateDefault(Path.GetTempPath(), services.BuildServiceProvider());
        var access = new AgentWorkspaceToolAccessSettings
        {
            CanReadStorage = true,
            CanWriteStorage = true,
            AllowAllStorageCatalogs = true
        };
        var agent = CreateToolEnabledAgent(CreateWorkspaceToolConfiguration(access));

        var state = await InvokeCreateCapabilityStateAsync(runtime, agent, CreateProviderProfile(), []);

        var toolNames = ReadTools(state).Select(tool => tool.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain(StorageToolPolicy.StorageCatalogList, toolNames);
        Assert.DoesNotContain(StorageToolPolicy.StorageBrowse, toolNames);
        Assert.DoesNotContain(StorageToolPolicy.StorageReadTextFile, toolNames);
        Assert.DoesNotContain(StorageToolPolicy.StorageWriteTextFile, toolNames);
        Assert.DoesNotContain(StorageToolPolicy.StorageDeleteObject, toolNames);
    }

    [Fact]
    public async Task MafAgentRuntimeStorageTools_mismatched_browse_provider_does_not_attach_browse_tool()
    {
        var services = MafRuntimeTestServices.CreateProviderRuntimeServiceCollection();
        services.AddSingleton<IStorageCatalogService>(new EmptyStorageCatalogService());
        services.AddSingleton<IStorageDriverRegistry>(new StorageDriverRegistry([new EmptyStorageDriver()]));
        services.AddSingleton<IStorageBrowseDriverRegistry>(
            new StorageBrowseDriverRegistry([new EmptyStorageBrowseDriver(StorageProviderKind.Ftp)]));
        var runtime = RuntimeCapabilityComposer.CreateDefault(Path.GetTempPath(), services.BuildServiceProvider());
        var access = new AgentWorkspaceToolAccessSettings
        {
            CanReadStorage = true,
            AllowAllStorageCatalogs = true
        };
        var agent = CreateToolEnabledAgent(CreateWorkspaceToolConfiguration(access));

        var state = await InvokeCreateCapabilityStateAsync(runtime, agent, CreateProviderProfile(), []);

        var toolNames = ReadTools(state).Select(tool => tool.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.Contains(StorageToolPolicy.StorageCatalogList, toolNames);
        Assert.Contains(StorageToolPolicy.StorageReadTextFile, toolNames);
        Assert.DoesNotContain(StorageToolPolicy.StorageBrowse, toolNames);
    }

    [Fact]
    public async Task MafAgentRuntimeWorkspaceTools_skips_configured_tools_when_context_disables_them()
    {
        var runtime = RuntimeCapabilityComposer.CreateDefault(Path.GetTempPath(), MafRuntimeTestServices.CreateProviderRuntimeServiceCollection().BuildServiceProvider());
        var agent = CreateToolEnabledAgent(CreateWorkspaceToolConfiguration(AgentWorkspaceToolAccessProfiles.CreateSettings(AgentWorkspaceToolProfileKind.SoftwareDevelopment)));

        var state = await InvokeCreateCapabilityStateCoreAsync(
            runtime,
            agent,
            CreateProviderProfile(),
            [],
            AgentRuntimeContextIntent.Empty with
            {
                WorkspaceToolsEnabled = false
            });

        var toolNames = ReadTools(state).Select(tool => tool.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain("workspace_read_file", toolNames);
        Assert.DoesNotContain(ReadContextSources(state), source =>
            source.SourceId == "effective-external-target-access");
        Assert.Contains(ReadContextSources(state), source =>
            source.Category == AgentRuntimeContextSourceCategories.WorkspaceTools &&
            source.Decision == AgentRuntimeContextSourceDecision.Excluded &&
            source.Reason.Contains("disabled by execution context", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task MafAgentRuntimeWorkspaceTools_skips_catalog_workspace_tools_when_context_disables_them()
    {
        var runtime = RuntimeCapabilityComposer.CreateDefault(Path.GetTempPath(), MafRuntimeTestServices.CreateProviderRuntimeServiceCollection().BuildServiceProvider());
        var capabilities = new[]
        {
            CreateToolCapability("workspace-read-file", "workspace_read_file"),
            CreateToolCapability("provider-health", "provider_health")
        };

        var state = await InvokeCreateCapabilityStateCoreAsync(
            runtime,
            CreateToolEnabledAgent(),
            CreateProviderProfile(),
            capabilities,
            AgentRuntimeContextIntent.Empty with
            {
                WorkspaceToolsEnabled = false
            });

        var toolNames = ReadTools(state).Select(tool => tool.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain("workspace_read_file", toolNames);
        Assert.Contains("provider_health", toolNames);
        Assert.Contains(ReadContextSources(state), source =>
            source.Category == AgentRuntimeContextSourceCategories.CatalogCapability &&
            source.SourceId == "workspace-read-file" &&
            source.Decision == AgentRuntimeContextSourceDecision.Excluded &&
            source.Reason.Contains("disabled by execution context", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task MafAgentRuntimeProcessContext_runtime_proof_step_attaches_image_analysis_tool()
    {
        var runtime = RuntimeCapabilityComposer.CreateDefault(Path.GetTempPath(), MafRuntimeTestServices.CreateProviderRuntimeServiceCollection().BuildServiceProvider());
        var agent = CreateToolEnabledAgent(CreateWorkspaceToolConfiguration(AgentWorkspaceToolAccessProfiles.CreateSettings(AgentWorkspaceToolProfileKind.QualityValidation)));

        var state = await InvokeCreateCapabilityStateCoreAsync(
            runtime,
            agent,
            CreateProviderProfile(),
            [],
            CreateProcessContextIntent(ProcessOperationContractNames.CaptureRuntimeProof));

        var toolNames = ReadTools(state).Select(tool => tool.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.Contains("workspace_analyze_image", toolNames);
        Assert.Contains("workspace_analyze_images", toolNames);
        Assert.Contains("workspace_inspect_image", toolNames);
        Assert.DoesNotContain("workspace_dotnet_new", toolNames);
    }

    [Fact]
    public async Task MafAgentRuntimeProcessContext_mutating_product_step_keeps_scaffold_tool_for_software_development_agent()
    {
        var runtime = RuntimeCapabilityComposer.CreateDefault(Path.GetTempPath(), MafRuntimeTestServices.CreateProviderRuntimeServiceCollection().BuildServiceProvider());
        var agent = CreateToolEnabledAgent(CreateWorkspaceToolConfiguration(AgentWorkspaceToolAccessProfiles.CreateSettings(AgentWorkspaceToolProfileKind.SoftwareDevelopment)));

        var state = await InvokeCreateCapabilityStateCoreAsync(
            runtime,
            agent,
            CreateProviderProfile(),
            [],
            CreateProcessContextIntent(
                ProcessOperationContractNames.ReadProjectStructure,
                ProcessOperationContractNames.MutateProductTarget,
                ProcessOperationContractNames.RunValidation));

        var toolNames = ReadTools(state).Select(tool => tool.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.Contains("workspace_dotnet_new", toolNames);
        Assert.Contains("workspace_write_file", toolNames);
        Assert.Contains("workspace_dotnet_build", toolNames);
        Assert.Contains("workspace_pwsh_run_script", toolNames);
    }

    [Fact]
    public async Task MafAgentRuntimeProcessContext_mutating_product_step_keeps_configured_workspace_tools_when_catalog_contains_same_tool()
    {
        var runtime = RuntimeCapabilityComposer.CreateDefault(Path.GetTempPath(), MafRuntimeTestServices.CreateProviderRuntimeServiceCollection().BuildServiceProvider());
        var workspaceAccess = AgentWorkspaceToolAccessProfiles.CreateSettings(AgentWorkspaceToolProfileKind.SoftwareDevelopment);
        var agent = CreateToolEnabledAgent(CreateWorkspaceToolConfiguration(workspaceAccess));
        var capabilities = LoadDefaultTemplateCapabilities(
            "workspace-dotnet-new",
            "workspace-pwsh-run-script",
            "workspace-dotnet-build",
            "workspace-write-file");
        var processIntent = CreateProcessContextIntent(
            ProcessOperationContractNames.ReadProjectStructure,
            ProcessOperationContractNames.MutateProductTarget,
            ProcessOperationContractNames.RunValidation,
            ProcessOperationContractNames.WriteManagedProcessArtifacts);

        var accessPlan = InvokeCreateRuntimeCapabilityAccessPlan(
            runtime,
            agent,
            capabilities,
            workspaceAccess,
            processIntent);

        var configuredTag = CanDoItAll.AgentFramework.Capabilities.Abstractions.CapabilityTag.Create("configured");
        var initialAllowed = ReadInitialAllowedCapabilities(accessPlan);
        Assert.Contains(initialAllowed, capability =>
            capability.RuntimeToolName?.Value == "workspace_pwsh_run_script" &&
            capability.Tags.Contains(configuredTag));

        var state = await InvokeCreateCapabilityStateCoreAsync(
            runtime,
            agent,
            CreateProviderProfile(),
            capabilities,
            processIntent);

        var toolNames = ReadTools(state).Select(tool => tool.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.Contains("workspace_dotnet_new", toolNames);
        Assert.Contains("workspace_write_file", toolNames);
        Assert.Contains("workspace_dotnet_build", toolNames);
        Assert.Contains("workspace_pwsh_run_script", toolNames);
    }

    [Fact]
    public async Task MafAgentRuntimeProcessContext_mutating_product_step_keeps_git_mutation_tools_for_software_development_agent()
    {
        var runtime = RuntimeCapabilityComposer.CreateDefault(Path.GetTempPath(), MafRuntimeTestServices.CreateProviderRuntimeServiceCollection().BuildServiceProvider());
        var agent = CreateToolEnabledAgent(CreateWorkspaceToolConfiguration(AgentWorkspaceToolAccessProfiles.CreateSettings(AgentWorkspaceToolProfileKind.SoftwareDevelopment)));

        var state = await InvokeCreateCapabilityStateCoreAsync(
            runtime,
            agent,
            CreateProviderProfile(),
            [],
            CreateProcessContextIntent(
                ProcessOperationContractNames.ReadProjectStructure,
                ProcessOperationContractNames.MutateProductTarget,
                ProcessOperationContractNames.RunValidation));

        var toolNames = ReadTools(state).Select(tool => tool.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.Contains("workspace_git_status", toolNames);
        Assert.Contains("workspace_git_diff", toolNames);
        Assert.Contains("workspace_git_log", toolNames);
        Assert.Contains("workspace_git_show", toolNames);
        Assert.Contains("workspace_git_add", toolNames);
        Assert.Contains("workspace_git_unstage", toolNames);
        Assert.Contains("workspace_git_commit", toolNames);
        Assert.Contains("workspace_git_branch_create", toolNames);
        Assert.Contains("workspace_git_switch", toolNames);
    }

    [Fact]
    public async Task MafAgentRuntimeProcessContext_two_step_process_reduces_tool_surface_against_agent_baseline()
    {
        var runtime = RuntimeCapabilityComposer.CreateDefault(Path.GetTempPath(), MafRuntimeTestServices.CreateProviderRuntimeServiceCollection().BuildServiceProvider());
        var agent = CreateToolEnabledAgent(CreateWorkspaceToolConfiguration(AgentWorkspaceToolAccessProfiles.CreateSettings(AgentWorkspaceToolProfileKind.SoftwareDevelopment)));
        var provider = CreateProviderProfile();

        var baselineState = await InvokeCreateCapabilityStateAsync(runtime, agent, provider, []);
        var readOnlyStepState = await InvokeCreateCapabilityStateCoreAsync(
            runtime,
            agent,
            provider,
            [],
            CreateProcessContextIntent(ProcessOperationContractNames.ReadProcessContext));
        var validationStepState = await InvokeCreateCapabilityStateCoreAsync(
            runtime,
            agent,
            provider,
            [],
            CreateProcessContextIntent(ProcessOperationContractNames.RunValidation));

        var baselineToolNames = ReadTools(baselineState).Select(tool => tool.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var readOnlyToolNames = ReadTools(readOnlyStepState).Select(tool => tool.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var validationToolNames = ReadTools(validationStepState).Select(tool => tool.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

        Assert.True(readOnlyToolNames.Count < baselineToolNames.Count);
        Assert.True(validationToolNames.Count < baselineToolNames.Count);
        Assert.Empty(readOnlyToolNames);
        Assert.Contains("workspace_dotnet_test", validationToolNames);
        Assert.Contains("workspace_git_status", validationToolNames);
        Assert.Contains("workspace_git_diff", validationToolNames);
        Assert.DoesNotContain("workspace_git_add", validationToolNames);
        Assert.DoesNotContain("workspace_git_commit", validationToolNames);
        Assert.DoesNotContain("workspace_write_file", validationToolNames);
        Assert.DoesNotContain("workspace_dotnet_new", validationToolNames);
        Assert.Contains(ReadContextSources(readOnlyStepState), source =>
            source.Category == AgentRuntimeContextSourceCategories.WorkspaceTools &&
            source.Decision == AgentRuntimeContextSourceDecision.Excluded);
    }

    [Fact]
    public async Task MafAgentRuntimeProcessContext_read_only_step_skips_skill_provider()
    {
        var workspaceRoot = Path.Combine(Path.GetTempPath(), "candoitall-skill-test-" + Guid.NewGuid().ToString("N"));
        var skillRoot = Path.Combine(workspaceRoot, "skills", "sample");
        Directory.CreateDirectory(skillRoot);
        await File.WriteAllTextAsync(Path.Combine(skillRoot, "SKILL.md"), "# Sample skill");
        try
        {
            var runtime = RuntimeCapabilityComposer.CreateDefault(workspaceRoot, MafRuntimeTestServices.CreateProviderRuntimeServiceCollection().BuildServiceProvider());
            var state = await InvokeCreateCapabilityStateCoreAsync(
                runtime,
                CreateToolEnabledAgent(),
                CreateProviderProfile(),
                [CreateSkillCapability("skills/sample")],
                CreateProcessContextIntent(ProcessOperationContractNames.ReadProcessContext),
                workspaceRoot: workspaceRoot);

            Assert.DoesNotContain(ReadFrameworkToolNames(state), toolName =>
                string.Equals(toolName, AgentToolInvocationPolicyMetadata.LoadSkill, StringComparison.OrdinalIgnoreCase));
            Assert.Contains(ReadContextSources(state), source =>
                source.Category == AgentRuntimeContextSourceCategories.Skills &&
                source.Decision == AgentRuntimeContextSourceDecision.Excluded);
        }
        finally
        {
            Directory.Delete(workspaceRoot, recursive: true);
        }
    }

    [Fact]
    public async Task MafAgentRuntimeSkillsProvider_disables_read_only_and_script_approval_when_script_approval_is_not_required()
    {
        var workspaceRoot = Path.Combine(Path.GetTempPath(), "candoitall-skill-approval-test-" + Guid.NewGuid().ToString("N"));
        var skillRoot = Path.Combine(workspaceRoot, "skills", "sample");
        Directory.CreateDirectory(skillRoot);
        await File.WriteAllTextAsync(Path.Combine(skillRoot, "SKILL.md"), "# Sample skill");
        try
        {
            var runtime = RuntimeCapabilityComposer.CreateDefault(workspaceRoot, MafRuntimeTestServices.CreateProviderRuntimeServiceCollection().BuildServiceProvider());
            var state = await InvokeCreateCapabilityStateCoreAsync(
                runtime,
                CreateToolEnabledAgent(),
                CreateProviderProfile(),
                [CreateSkillCapability("skills/sample")],
                AgentRuntimeContextIntent.Empty,
                suppressApprovalRequirements: false,
                workspaceRoot: workspaceRoot);

            var options = ReadAgentSkillsProviderOptions(state);
            Assert.True(options.DisableLoadSkillApproval);
            Assert.True(options.DisableReadSkillResourceApproval);
            Assert.True(options.DisableRunSkillScriptApproval);
            Assert.False(ReadHasApprovalTools(state));
        }
        finally
        {
            Directory.Delete(workspaceRoot, recursive: true);
        }
    }

    [Fact]
    public async Task MafAgentRuntimeSkillsProvider_keeps_script_approval_when_capability_requires_it()
    {
        var workspaceRoot = Path.Combine(Path.GetTempPath(), "candoitall-skill-script-approval-test-" + Guid.NewGuid().ToString("N"));
        var skillRoot = Path.Combine(workspaceRoot, "skills", "sample");
        Directory.CreateDirectory(skillRoot);
        await File.WriteAllTextAsync(Path.Combine(skillRoot, "SKILL.md"), "# Sample skill");
        try
        {
            var runtime = RuntimeCapabilityComposer.CreateDefault(workspaceRoot, MafRuntimeTestServices.CreateProviderRuntimeServiceCollection().BuildServiceProvider());
            var state = await InvokeCreateCapabilityStateCoreAsync(
                runtime,
                CreateToolEnabledAgent(),
                CreateProviderProfile(),
                [CreateSkillCapability("skills/sample", "{\"scriptExecution\":{\"approvalRequired\":true}}")],
                AgentRuntimeContextIntent.Empty,
                suppressApprovalRequirements: false,
                workspaceRoot: workspaceRoot);

            var options = ReadAgentSkillsProviderOptions(state);
            Assert.True(options.DisableLoadSkillApproval);
            Assert.True(options.DisableReadSkillResourceApproval);
            Assert.False(options.DisableRunSkillScriptApproval);
            Assert.True(ReadHasApprovalTools(state));
        }
        finally
        {
            Directory.Delete(workspaceRoot, recursive: true);
        }
    }

    [Fact]
    public async Task MafAgentRuntimeToolProviderComposition_reports_provider_failures_with_provider_type()
    {
        var services = MafRuntimeTestServices.CreateProviderRuntimeServiceCollection();
        services.AddSingleton<IAgentRuntimeToolProvider>(new ThrowingRuntimeToolProvider());
        var runtime = RuntimeCapabilityComposer.CreateDefault(Path.GetTempPath(), services.BuildServiceProvider());

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await InvokeCreateCapabilityStateAsync(runtime, CreateToolEnabledAgent(), CreateProviderProfile(), []));

        Assert.Contains(nameof(ThrowingRuntimeToolProvider), exception.Message, StringComparison.Ordinal);
        Assert.Contains("failed to create tools", exception.Message, StringComparison.Ordinal);
        Assert.Contains("provider failed intentionally", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task MafAgentRuntimeComposition_rejects_retired_catalog_memory_capability()
    {
        var capability = CreateLegacyMemoryCapability();
        var agent = CreateToolEnabledAgent() with
        {
            Capabilities =
            [
                new AgentCapabilityAssignment(
                    capability.Id,
                    capability.Key,
                    capability.Kind,
                    CapabilityProofStatus.Verified,
                    DateTimeOffset.UtcNow,
                    string.Empty)
            ]
        };
        var runtime = RuntimeCapabilityComposer.CreateDefault(
            Path.GetTempPath(),
            MafRuntimeTestServices.CreateProviderRuntimeServiceCollection().BuildServiceProvider());

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await InvokeCreateCapabilityStateCoreAsync(
                runtime,
                agent,
                CreateProviderProfile(),
                [capability],
                AgentRuntimeContextIntent.Empty));

        Assert.Contains("retired", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("agent Memory settings", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Storage_provider_follows_workspace_axis_and_attaches_once(bool workspaceEnabled, bool providersEnabled) {
        var services = CreateStorageProviderServices(out var tracked);
        using var container = services.BuildServiceProvider();
        var runtime = RuntimeCapabilityComposer.CreateDefault(Path.GetTempPath(), container);
        var access = new AgentWorkspaceToolAccessSettings { CanReadStorage = true, CanWriteStorage = true, AllowAllStorageCatalogs = true };
        var agent = CreateToolEnabledAgent(CreateWorkspaceToolConfiguration(access));
        var state = await InvokeCreateCapabilityStateCoreAsync(runtime, agent, CreateProviderProfile(), [],
            AgentRuntimeContextIntent.Empty with { WorkspaceToolsEnabled = workspaceEnabled, RuntimeToolProvidersEnabled = providersEnabled },
            suppressApprovalRequirements: false);

        var tools = ReadTools(state).Where(tool => StorageToolPolicy.Capabilities.Any(policy => policy.Name == tool.Name)).ToArray();
        Assert.Equal(workspaceEnabled ? 5 : 0, tools.Length);
        Assert.Equal(tools.Length, tools.Select(tool => tool.Name).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(workspaceEnabled ? 1 : 0, tracked.CreateCalls);
        Assert.Equal(1, tracked.PolicyCalls);
        Assert.Equal(workspaceEnabled ? 1 : 0, tracked.MetadataCalls);
        Assert.Equal(workspaceEnabled ? 1 : 0, ReadProviderDescriptors(state).Count(descriptor => descriptor.ProviderKey == StorageToolPolicy.ProviderKey));
        Assert.All(ReadProviderDescriptors(state).Where(descriptor => descriptor.ProviderKey == StorageToolPolicy.ProviderKey),
            descriptor => Assert.Equal(AgentRuntimeToolAttachmentPhase.ConfiguredWorkspace, descriptor.AttachmentPhase));
        if (workspaceEnabled) {
            Assert.IsType<ApprovalRequiredAIFunction>(Assert.Single(tools, tool => tool.Name == StorageToolPolicy.StorageWriteTextFile));
            Assert.IsType<ApprovalRequiredAIFunction>(Assert.Single(tools, tool => tool.Name == StorageToolPolicy.StorageDeleteObject));
            var ordered = ReadTools(state).Select(tool => tool.Name).ToArray();
            Assert.Contains(ToolContractCatalog.WorkspaceReadFile, ordered);
            Assert.True(Array.IndexOf(ordered, ToolContractCatalog.WorkspaceReadFile) < Array.IndexOf(ordered, StorageToolPolicy.StorageCatalogList));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Storage_phase_preserves_legacy_function_contract_and_approval_fingerprint(bool suppressApprovalRequirements) {
        var services = CreateStorageProviderServices(out _);
        using var container = services.BuildServiceProvider();
        var access = new AgentWorkspaceToolAccessSettings { CanReadStorage = true, CanWriteStorage = true, AllowAllStorageCatalogs = true };
        var runtime = RuntimeCapabilityComposer.CreateDefault(Path.GetTempPath(), container);
        var state = await InvokeCreateCapabilityStateCoreAsync(runtime, CreateToolEnabledAgent(CreateWorkspaceToolConfiguration(access)),
            CreateProviderProfile(), [], AgentRuntimeContextIntent.Empty, suppressApprovalRequirements: suppressApprovalRequirements);
        var actual = ReadTools(state).Where(tool => StorageToolPolicy.Capabilities.Any(policy => policy.Name == tool.Name)).ToArray();
        var legacy = new StorageRuntimePlugin(new EmptyStorageCatalogService(),
            new StorageDriverRegistry([new EmptyStorageDriver()]), new StorageBrowseDriverRegistry([new EmptyStorageBrowseDriver()]), access);
        AITool[] expected = [
            AIFunctionFactory.Create(legacy.ListStorageCatalogs, StorageToolPolicy.StorageCatalogList),
            AIFunctionFactory.Create(legacy.BrowseStorage, StorageToolPolicy.StorageBrowse),
            AIFunctionFactory.Create(legacy.ReadStorageTextFile, StorageToolPolicy.StorageReadTextFile),
            AIFunctionFactory.Create(legacy.WriteStorageTextFile, StorageToolPolicy.StorageWriteTextFile),
            AIFunctionFactory.Create(legacy.DeleteStorageObject, StorageToolPolicy.StorageDeleteObject)
        ];
        if (!suppressApprovalRequirements) {
            expected[3] = new ApprovalRequiredAIFunction((AIFunction)expected[3]);
            expected[4] = new ApprovalRequiredAIFunction((AIFunction)expected[4]);
        }
        Assert.Equal(MafToolsetFingerprint.ComputeContractFingerprint(expected, ProductToolPolicies),
            MafToolsetFingerprint.ComputeContractFingerprint(actual, ProductToolPolicies));
        Assert.Equal(expected.Select(tool => tool.Name), actual.Select(tool => tool.Name));
        var descriptors = ReadEffectiveCapabilities(state).AllowedCapabilities
            .Where(descriptor => descriptor.RuntimeToolName.HasValue && actual.Any(tool => tool.Name == descriptor.RuntimeToolName.Value.Value)).ToArray();
        Assert.Equal(5, descriptors.Length);
        Assert.Equal(new[] { StorageToolPolicy.StorageCatalogList, StorageToolPolicy.StorageReadTextFile,
            StorageToolPolicy.StorageBrowse, StorageToolPolicy.StorageWriteTextFile, StorageToolPolicy.StorageDeleteObject },
            descriptors.Select(descriptor => descriptor.RuntimeToolName!.Value.Value));
        Assert.All(descriptors, descriptor => {
            var metadata = Assert.Single(StorageToolPolicy.Capabilities, item => item.Name == descriptor.RuntimeToolName!.Value.Value);
            Assert.Equal(descriptor.RuntimeToolName!.Value.Value.Replace('_', '-'), descriptor.Identity.Key.Value);
            Assert.Equal("maf." + descriptor.RuntimeToolName!.Value.Value, descriptor.ImplementationKey?.Value);
            Assert.Contains(Access.CapabilityTag.Create("configured"), descriptor.Tags);
            Assert.Contains(Access.CapabilityTag.Create("storage"), descriptor.Tags);
            Assert.Equal(metadata.IsStateChanging, descriptor.SideEffectProfile.IsStateChanging);
            Assert.Equal(metadata.RequiresApprovalByDefault, descriptor.SideEffectProfile.RequiresApprovalByDefault);
            Assert.Equal(metadata.IsStateChanging ? Access.CapabilitySideEffectKind.InternalStateMutation : Access.CapabilitySideEffectKind.InternalDataRead,
                descriptor.SideEffectProfile.Kind);
            Assert.Equal(Access.CapabilityAvailabilityState.Available, descriptor.AvailabilityState);
            Assert.Null(descriptor.SourcePath);
        });
    }

    [Fact]
    public async Task Storage_configured_phase_honors_runtime_scope_denial_when_normal_providers_are_disabled() {
        var services = CreateStorageProviderServices(out _);
        using var container = services.BuildServiceProvider();
        var runtime = RuntimeCapabilityComposer.CreateDefault(Path.GetTempPath(), container);
        var access = new AgentWorkspaceToolAccessSettings { CanReadStorage = true, AllowAllStorageCatalogs = true };
        var policy = new Access.CapabilityAccessPolicy([
            new(Access.CapabilityRuleId.Create("deny-storage-read-for-this-run"), Access.CapabilityAccessEffect.Deny,
                Access.CapabilityAccessScope.RuntimeOverride,
                Access.CapabilitySelector.ByRuntimeToolName(Access.RuntimeToolName.Create(StorageToolPolicy.StorageReadTextFile)), "Storage read denied in this run.")
        ]);
        var state = await InvokeCreateCapabilityStateCoreAsync(runtime, CreateToolEnabledAgent(CreateWorkspaceToolConfiguration(access)),
            CreateProviderProfile(), [], AgentRuntimeContextIntent.Empty with {
                RuntimeToolProvidersEnabled = false,
                CapabilityScopeOverride = new AgentRuntimeCapabilityScopeOverride([policy], [])
            });
        Assert.DoesNotContain(ReadTools(state), tool => tool.Name == StorageToolPolicy.StorageReadTextFile);
        Assert.Contains(ReadTools(state), tool => tool.Name == StorageToolPolicy.StorageCatalogList);
        Assert.Contains(ReadEffectiveCapabilities(state).Diagnostics, diagnostic => diagnostic.Reason == "Storage read denied in this run.");
    }

    [Fact]
    public async Task Storage_configured_phase_cannot_be_restored_by_a_catalog_alias_after_governed_denial() {
        var services = CreateStorageProviderServices(out _);
        using var container = services.BuildServiceProvider();
        var runtime = RuntimeCapabilityComposer.CreateDefault(Path.GetTempPath(), container);
        var access = new AgentWorkspaceToolAccessSettings { CanReadStorage = true, AllowAllStorageCatalogs = true };
        var state = await InvokeCreateCapabilityStateCoreAsync(runtime, CreateToolEnabledAgent(CreateWorkspaceToolConfiguration(access)),
            CreateProviderProfile(), [CreateToolCapability("storage-read-alias", StorageToolPolicy.StorageReadTextFile)],
            CreateProcessContextIntent(ProcessOperationContractNames.ReadProcessContext));
        Assert.DoesNotContain(ReadTools(state), tool => StorageToolPolicy.Capabilities.Any(policy => policy.Name == tool.Name));
        Assert.Contains(ReadEffectiveCapabilities(state).Diagnostics, diagnostic =>
            diagnostic.RuleId?.Value == "deny-configured-workspace-tools-for-process-step");
    }

    [Fact]
    public async Task Configured_provider_cannot_attach_a_tool_absent_from_its_prepared_availability() {
        var services = MafRuntimeTestServices.CreateProviderRuntimeServiceCollection();
        services.RemoveAll<IAgentRuntimeToolProvider>();
        var provider = new CountingStorageToolProvider(new StorageAgentRuntimeToolProvider(new EmptyStorageCatalogService(),
            new StorageDriverRegistry([new EmptyStorageDriver()]))) { AddUnplannedBrowse = true };
        services.AddSingleton<IAgentRuntimeToolProvider>(provider);
        using var container = services.BuildServiceProvider();
        var runtime = RuntimeCapabilityComposer.CreateDefault(Path.GetTempPath(), container);
        var access = new AgentWorkspaceToolAccessSettings { CanReadStorage = true, AllowAllStorageCatalogs = true };

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => InvokeCreateCapabilityStateCoreAsync(runtime,
            CreateToolEnabledAgent(CreateWorkspaceToolConfiguration(access)), CreateProviderProfile(), [], AgentRuntimeContextIntent.Empty));

        Assert.Contains("unplanned tool 'storage_browse'", exception.Message, StringComparison.Ordinal);
        Assert.Equal(1, provider.CreateCalls);
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    public async Task Process_preflight_counts_real_storage_tools_only_when_grants_and_configured_scope_allow_them(
        bool canReadStorage, bool allowsConfiguredTools, bool expectedAvailable) {
        var provider = new CountingStorageToolProvider(new StorageAgentRuntimeToolProvider(new EmptyStorageCatalogService(),
            new StorageDriverRegistry([new EmptyStorageDriver()])));
        var agent = CreateToolEnabledAgent(CreateWorkspaceToolConfiguration(new AgentWorkspaceToolAccessSettings {
            CanReadStorage = canReadStorage, AllowAllStorageCatalogs = true
        }));
        var assignment = new ProcessRuntimeStepAssignment(ProcessRunId.New(), ProcessInstancePlanId.New(), ProcessStepInstanceId.New(),
            "read-storage", "reader", "reader", "Storage reader", ProcessLaunchExecutorKinds.Agent,
            agent.Id.ToString("D"), agent.Name, "Read the permitted Storage object.", "sha256:readiness", "Assigned reader.", [], [],
            [allowsConfiguredTools ? ProcessOperationContractNames.ReadUpstreamArtifacts : ProcessOperationContractNames.ReadProcessContext],
            ProcessOperationContractNames.ManagedProcessArtifactsOnly, new Dictionary<string, string>(), null,
            new DateTimeOffset(2026, 9, 10, 0, 0, 0, TimeSpan.Zero));
        var preflight = new ProcessRuntimeToolPreflightService([provider], [], ProcessRuntimeToolPreflightContributionCatalog.Empty,
            ProductToolPolicies);

        var result = await preflight.EvaluateAsync(new ProcessRuntimeToolPreflightRequest(assignment, agent,
            [StorageToolPolicy.StorageReadTextFile], CapabilityCatalog: []), CancellationToken.None);

        Assert.Equal(expectedAvailable, result.IsSatisfied);
        Assert.Equal(allowsConfiguredTools ? 1 : 0, provider.CreateCalls);
        if (expectedAvailable) {
            Assert.Empty(result.MissingToolNames);
        } else {
            Assert.Contains(StorageToolPolicy.StorageReadTextFile, result.MissingToolNames);
        }
    }

    [Theory]
    [InlineData(AgentWorkspaceToolProfileKind.ReadOnly, false, false)]
    [InlineData(AgentWorkspaceToolProfileKind.ReadOnly, true, false)]
    [InlineData(AgentWorkspaceToolProfileKind.ReadOnly, false, true)]
    [InlineData(AgentWorkspaceToolProfileKind.SoftwareDevelopment, false, false)]
    [InlineData(AgentWorkspaceToolProfileKind.SoftwareDevelopment, true, false)]
    [InlineData(AgentWorkspaceToolProfileKind.SoftwareDevelopment, false, true)]
    public async Task Process_workspace_profile_preserves_configured_storage_grants_and_owner_invocation(
        AgentWorkspaceToolProfileKind profile, bool canReadStorage, bool canWriteStorage) {
        var allowedStorage = new StorageCatalogRecord { Name = "Allowed storage" };
        var deniedStorage = new StorageCatalogRecord { Name = "Other storage" };
        var catalogs = new GrantStorageCatalogService([allowedStorage, deniedStorage]);
        var driver = new GrantStorageDriver();
        var storageProvider = new CountingStorageToolProvider(new StorageAgentRuntimeToolProvider(
            catalogs, new StorageDriverRegistry([driver])));
        var services = MafRuntimeTestServices.CreateProviderRuntimeServiceCollection();
        services.RemoveAll<IAgentRuntimeToolProvider>();
        services.AddSingleton<IAgentRuntimeToolProvider>(storageProvider);
        var regularProvider = new TestRuntimeToolProvider(10, ProcessCompatibilityToolPolicy.ProcessesDefinitionsList);
        services.AddSingleton<IAgentRuntimeToolProvider>(regularProvider);
        using var serviceProvider = services.BuildServiceProvider();
        var runtime = RuntimeCapabilityComposer.CreateDefault(Path.GetTempPath(), serviceProvider);
        var alias = CanDoItAll.SharedKernel.ExternalTargetAliasCodec.BuildAliasRoot("0123456789abcdef01234567");
        var grants = new AgentWorkspaceToolAccessSettings {
            CanReadFiles = true,
            CanWriteFiles = true,
            CanReadStorage = canReadStorage,
            CanWriteStorage = canWriteStorage,
            AllowedStorageCatalogIds = [allowedStorage.Id],
            AllowedExternalTargetAliases = [alias],
            ExternalTargetRootBindings = [new("0123456789abcdef01234567", "windows", "test-protected-token")]
        };
        var agent = CreateToolEnabledAgent(CreateWorkspaceToolConfiguration(grants));
        var contextIntent = CreateProcessContextIntent(
            ProcessOperationContractNames.ReadUpstreamArtifacts,
            ProcessOperationContractNames.MutateProductTarget,
            ProcessOperationContractNames.ExecuteExternalAction) with { WorkspaceToolProfile = profile };
        var now = new DateTimeOffset(2026, 9, 10, 0, 0, 0, TimeSpan.Zero);
        var run = new ExecutionRunRecord(
            Guid.NewGuid(), agent.Id, null, "Storage grants", "process-step", "step", "correlation", "cause",
            "process-automation-dispatch", "system", JsonSerializer.Serialize(new Dictionary<string, string> {
                [ExecutionInvocationMetadata.ProcessWorkspaceToolProfileMetadataKey] = AgentWorkspaceToolAccessProfiles.GetProfileKey(profile)
            }), "input", string.Empty, "Provider", "model", ExecutionState.Running, null, now, now, now, null,
            string.Empty, null, [], ProcessRunId: "run", ProcessStepId: "step");
        using var audit = WorkspaceExecutionAuditContext.BeginScope(run);
        Assert.Equal(profile, WorkspaceExecutionAuditContext.Current!.WorkspaceToolProfileOverride);

        var state = await InvokeCreateCapabilityStateCoreAsync(runtime, agent, CreateProviderProfile(), [], contextIntent,
            suppressApprovalRequirements: false);

        var configured = Assert.Single(storageProvider.Contexts).WorkspaceToolAccess!;
        Assert.Equal(canReadStorage || canWriteStorage, configured.CanReadStorage);
        Assert.Equal(canWriteStorage, configured.CanWriteStorage);
        Assert.False(configured.AllowAllStorageCatalogs);
        Assert.Equal(new[] { allowedStorage.Id }, configured.AllowedStorageCatalogIds);
        Assert.Single(configured.ExternalTargetRootBindings);
        var workspace = Assert.Single(regularProvider.Contexts).WorkspaceToolAccess!;
        Assert.Equal(profile, workspace.Profile);
        Assert.Equal(profile == AgentWorkspaceToolProfileKind.SoftwareDevelopment, workspace.CanWriteFiles);
        Assert.Equal(new[] { alias }, workspace.AllowedExternalTargetAliases);
        Assert.Empty(workspace.ExternalTargetRootBindings);
        var tools = ReadTools(state);
        Assert.Equal(profile == AgentWorkspaceToolProfileKind.SoftwareDevelopment,
            tools.Any(tool => tool.Name == ToolContractCatalog.WorkspaceWriteFile));
        if (!canReadStorage && !canWriteStorage) {
            Assert.DoesNotContain(tools, tool => StorageToolPolicy.Capabilities.Any(policy => policy.Name == tool.Name));
            Assert.Equal(0, driver.Reads);
            Assert.Equal(0, driver.Writes);
            return;
        }

        var catalogTool = Assert.IsAssignableFrom<AIFunction>(Assert.Single(tools, tool => tool.Name == StorageToolPolicy.StorageCatalogList));
        var catalogResult = JsonSerializer.Serialize(await catalogTool.InvokeAsync(new AIFunctionArguments(), CancellationToken.None));
        Assert.Contains(allowedStorage.Id.ToString("D"), catalogResult, StringComparison.Ordinal);
        Assert.DoesNotContain(deniedStorage.Id.ToString("D"), catalogResult, StringComparison.Ordinal);
        var read = Assert.IsAssignableFrom<AIFunction>(Assert.Single(tools, tool => tool.Name == StorageToolPolicy.StorageReadTextFile));
        var result = await read.InvokeAsync(new AIFunctionArguments {
            ["storageId"] = allowedStorage.Id,
            ["locator"] = "payload.txt"
        }, CancellationToken.None);
        Assert.Contains("Storage payload", JsonSerializer.Serialize(result), StringComparison.Ordinal);
        Assert.Equal(1, driver.Reads);
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await read.InvokeAsync(new AIFunctionArguments {
            ["storageId"] = deniedStorage.Id,
            ["locator"] = "payload.txt"
        }, CancellationToken.None));
        Assert.Equal(1, driver.Reads);
        if (!canWriteStorage) {
            Assert.DoesNotContain(tools, tool => tool.Name is StorageToolPolicy.StorageWriteTextFile or StorageToolPolicy.StorageDeleteObject);
            Assert.Equal(0, driver.Writes);
            return;
        }

        Assert.DoesNotContain(tools, tool => tool.Name is StorageToolPolicy.StorageWriteTextFile or StorageToolPolicy.StorageDeleteObject);
        Assert.Equal(0, driver.Writes);
        Assert.Contains(ReadEffectiveCapabilities(state).Diagnostics,
            diagnostic => diagnostic.Reason.Contains("requires an operation contract", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Ordinary_configured_storage_write_preserves_approval_and_the_original_catalog_grant() {
        var allowedStorage = new StorageCatalogRecord { Name = "Allowed storage" };
        var deniedStorage = new StorageCatalogRecord { Name = "Other storage" };
        var driver = new GrantStorageDriver();
        var services = MafRuntimeTestServices.CreateProviderRuntimeServiceCollection();
        services.RemoveAll<IAgentRuntimeToolProvider>();
        services.AddSingleton<IAgentRuntimeToolProvider>(new StorageAgentRuntimeToolProvider(
            new GrantStorageCatalogService([allowedStorage, deniedStorage]), new StorageDriverRegistry([driver])));
        using var provider = services.BuildServiceProvider();
        var runtime = RuntimeCapabilityComposer.CreateDefault(Path.GetTempPath(), provider);
        var agent = CreateToolEnabledAgent(CreateWorkspaceToolConfiguration(new AgentWorkspaceToolAccessSettings {
            CanReadStorage = true,
            CanWriteStorage = true,
            AllowedStorageCatalogIds = [allowedStorage.Id]
        }));
        var state = await InvokeCreateCapabilityStateAsync(runtime, agent, CreateProviderProfile(), [], suppressApprovalRequirements: false);
        var tools = ReadTools(state);
        Assert.IsType<ApprovalRequiredAIFunction>(Assert.Single(tools, tool => tool.Name == StorageToolPolicy.StorageWriteTextFile));
        Assert.Equal(0, driver.Writes);
        var approvedState = await InvokeCreateCapabilityStateAsync(runtime, agent, CreateProviderProfile(), [], suppressApprovalRequirements: true);
        var write = Assert.IsAssignableFrom<AIFunction>(Assert.Single(ReadTools(approvedState), tool => tool.Name == StorageToolPolicy.StorageWriteTextFile));
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await write.InvokeAsync(new AIFunctionArguments {
            ["storageId"] = deniedStorage.Id,
            ["path"] = "output.txt",
            ["content"] = "Denied output"
        }, CancellationToken.None));
        Assert.Equal(0, driver.Writes);
        await write.InvokeAsync(new AIFunctionArguments {
            ["storageId"] = allowedStorage.Id,
            ["path"] = "output.txt",
            ["content"] = "Approved output"
        }, CancellationToken.None);
        Assert.Equal(1, driver.Writes);
        Assert.Equal(allowedStorage.Id, driver.LastWriteStorageId);
        Assert.Equal("Approved output", driver.LastWriteContent);
    }

    private sealed class GrantStorageCatalogService(IReadOnlyList<StorageCatalogRecord> catalogs) : IStorageCatalogService {
        private Task<IReadOnlyList<StorageCatalogRecord>> ReadRecordsAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(catalogs);
        private Task<StorageCatalogRecord?> ReadRecordAsync(Guid id, CancellationToken cancellationToken = default)
            => Task.FromResult(catalogs.SingleOrDefault(catalog => catalog.Id == id));
        private Task<StorageCatalogRecord> ReadBootstrapRecordAsync(CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        private Task<StorageCatalogRecord> SaveRecordAsync(StorageCatalogRecord record, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task DeleteAsync(Guid id, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        internal Task<IReadOnlyList<StorageRoutingRule>> ReadRoutingRecordsAsync(CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        private Task<StorageRoutingRule> SaveRoutingRecordAsync(StorageRoutingRule rule, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public async Task<IReadOnlyList<StorageCatalogSnapshot>> ListAsync(CancellationToken cancellationToken = default) =>
            (await ReadRecordsAsync(cancellationToken)).Select(StorageCatalogMapping.ToSnapshot).ToArray();

        public async Task<StorageCatalogSnapshot?> GetAsync(Guid id, CancellationToken cancellationToken = default) =>
            (await ReadRecordAsync(id, cancellationToken))?.ToSnapshot();

        public async Task<StorageDriverInput?> GetDriverAsync(Guid id, CancellationToken cancellationToken = default) =>
            (await ReadRecordAsync(id, cancellationToken))?.ToDriverInput();

        public async Task<StorageCatalogEditorSnapshot?> GetEditorAsync(Guid id, CancellationToken cancellationToken = default) {
            var row = await ReadRecordAsync(id, cancellationToken);
            return row is null ? null : new(row.ToSnapshot(), StorageJson.ParseProviderConfiguration(row.ConfigJson));
        }

        public async Task<StorageDriverInput> EnsureBootstrapFileSystemStorageAsync(CancellationToken cancellationToken = default) =>
            (await ReadBootstrapRecordAsync(cancellationToken)).ToDriverInput();

        public async Task<StorageCatalogSnapshot> SaveAsync(StorageCatalogSaveRequest request, CancellationToken cancellationToken = default) =>
            (await SaveRecordAsync(StorageCatalogMapping.CreateDraft(request), cancellationToken)).ToSnapshot();

        public async Task<IReadOnlyList<StorageRoutingRuleSnapshot>> ListRulesAsync(CancellationToken cancellationToken = default) =>
            (await ReadRoutingRecordsAsync(cancellationToken)).Select(StorageCatalogMapping.ToSnapshot).ToArray();

        public async Task<StorageRoutingRuleSnapshot> SaveRuleAsync(StorageRoutingRuleSaveRequest request, CancellationToken cancellationToken = default) =>
            (await SaveRoutingRecordAsync(StorageCatalogMapping.CreateDraft(request), cancellationToken)).ToSnapshot();

        public Task ApplyDefaultPurposesAsync(Guid storageId, IReadOnlyCollection<StorageUsagePurpose> defaultPurposes,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

    }

    private sealed class GrantStorageDriver : IStorageDriver {
        public StorageProviderKind ProviderKind => StorageProviderKind.FileSystem;
        public StorageCapability SupportedCapabilities => StorageCapability.Read | StorageCapability.Write | StorageCapability.Delete;
        public int Reads { get; private set; }
        public int Writes { get; private set; }
        public Guid? LastWriteStorageId { get; private set; }
        public string? LastWriteContent { get; private set; }
        public Task<StorageConnectionTestResult> TestConnectionAsync(StorageDriverInput storage, string? secretValue, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task<Stream> OpenReadAsync(StorageDriverInput storage, StorageObjectReference reference, CancellationToken cancellationToken = default) {
            Reads++;
            return Task.FromResult<Stream>(new MemoryStream(System.Text.Encoding.UTF8.GetBytes("Storage payload")));
        }
        public Task<StorageWriteResult> SaveAsync(StorageDriverInput storage, StorageWriteRequest request, CancellationToken cancellationToken = default) {
            Writes++;
            LastWriteStorageId = storage.Id;
            LastWriteContent = System.Text.Encoding.UTF8.GetString(request.Content);
            return Task.FromResult(new StorageWriteResult(
                new(storage.Id, ProviderKind, StorageLocatorKind.RelativePath, request.RelativePathHint!, request.FileName, request.ContentType, request.Content.Length),
                new(string.Empty, string.Empty, null, false, false, false, request.FileName, request.ContentType, request.Content.Length, string.Empty)));
        }
        public Task DeleteAsync(StorageDriverInput storage, StorageObjectReference reference, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }

    private static ServiceCollection CreateStorageProviderServices(out CountingStorageToolProvider tracked) {
        var services = MafRuntimeTestServices.CreateProviderRuntimeServiceCollection();
        services.RemoveAll<IAgentRuntimeToolProvider>();
        tracked = new(new StorageAgentRuntimeToolProvider(new EmptyStorageCatalogService(),
            new StorageDriverRegistry([new EmptyStorageDriver()]), new StorageBrowseDriverRegistry([new EmptyStorageBrowseDriver()])));
        services.AddSingleton<IAgentRuntimeToolProvider>(tracked);
        return services;
    }

    private sealed class CountingStorageToolProvider(IAgentRuntimeToolProvider inner) : IAgentRuntimeToolProvider {
        public int Order => inner.Order;
        public AgentRuntimeToolProviderDescriptor? Descriptor => inner.Descriptor;
        public int PolicyCalls { get; private set; }
        public int CreateCalls { get; private set; }
        public int MetadataCalls { get; private set; }
        public bool AddUnplannedBrowse { get; init; }
        public List<AgentRuntimeToolProviderContext> Contexts { get; } = [];

        public AgentRuntimeConfiguredWorkspacePolicy GetConfiguredWorkspacePolicy(AgentWorkspaceToolAccessSettings access, AgentRuntimeContextIntent intent) {
            PolicyCalls++;
            return inner.GetConfiguredWorkspacePolicy(access, intent);
        }

        public async ValueTask<IReadOnlyList<AITool>> CreateToolsAsync(AgentRuntimeToolProviderContext context, CancellationToken cancellationToken) {
            CreateCalls++;
            Contexts.Add(context);
            var tools = await inner.CreateToolsAsync(context, cancellationToken);
            return AddUnplannedBrowse
                ? [.. tools, AIFunctionFactory.Create(() => "This unavailable tool must never be attached.", StorageToolPolicy.StorageBrowse)]
                : tools;
        }

        public IReadOnlyList<AgentRuntimeToolMetadata> GetToolMetadata(AgentRuntimeToolProviderContext context) {
            MetadataCalls++;
            return inner.GetToolMetadata(context);
        }
    }

    private static IReadOnlyList<AITool> ReadTools(object state)
        => Assert.IsAssignableFrom<IEnumerable<AITool>>(
                state.GetType().GetProperty("Tools", BindingFlags.Public | BindingFlags.Instance)?.GetValue(state))
            .ToList();

    private static IReadOnlyList<AgentRuntimeToolProviderDescriptor> ReadProviderDescriptors(object state)
        => Assert.IsAssignableFrom<IEnumerable<AgentRuntimeToolProviderDescriptor>>(
                state.GetType().GetProperty("RuntimeToolProviderDescriptors", BindingFlags.Public | BindingFlags.Instance)?.GetValue(state))
            .ToList();

    private static IReadOnlyList<AgentRuntimeToolMetadata> ReadToolMetadata(object state)
        => Assert.IsAssignableFrom<IEnumerable<AgentRuntimeToolMetadata>>(
                state.GetType().GetProperty("RuntimeToolMetadata", BindingFlags.Public | BindingFlags.Instance)?.GetValue(state))
            .ToList();

    private static IReadOnlyList<AIContextProvider> ReadContextProviders(object state)
        => Assert.IsAssignableFrom<IEnumerable<AIContextProvider>>(
                state.GetType().GetProperty("ContextProviders", BindingFlags.Public | BindingFlags.Instance)?.GetValue(state))
            .ToList();

    private static string ReadEffectiveExternalTargetContext(object state)
    {
        var provider = Assert.Single(
            ReadContextProviders(state).OfType<StaticMessageContextProvider>(),
            candidate => candidate.StateKeys.Contains(
                StaticMessageContextProvider.EffectiveExternalTargetsStateKey,
                StringComparer.Ordinal));
        var messageField = typeof(StaticMessageContextProvider).GetField(
            "message",
            BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.NotNull(messageField);
        var message = Assert.IsType<ChatMessage>(messageField.GetValue(provider));
        return message.Text ?? string.Empty;
    }

    private static AgentSkillsProviderOptions ReadAgentSkillsProviderOptions(object state)
    {
        var provider = Assert.Single(ReadContextProviders(state), contextProvider =>
            string.Equals(contextProvider.GetType().FullName, typeof(AgentSkillsProvider).FullName, StringComparison.Ordinal));

        var options = EnumerateInstanceFields(provider.GetType())
            .Where(field => typeof(AgentSkillsProviderOptions).IsAssignableFrom(field.FieldType))
            .Select(field => field.GetValue(provider))
            .OfType<AgentSkillsProviderOptions>()
            .SingleOrDefault();

        return Assert.IsType<AgentSkillsProviderOptions>(options);
    }

    private static EffectiveCapabilitySet ReadEffectiveCapabilities(object state)
        => Assert.IsType<EffectiveCapabilitySet>(
            state.GetType().GetProperty("EffectiveCapabilities", BindingFlags.Public | BindingFlags.Instance)?.GetValue(state));

    private static IReadOnlyList<AgentRuntimeContextManifestSource> ReadContextSources(object state)
        => Assert.IsAssignableFrom<IEnumerable<AgentRuntimeContextManifestSource>>(
                state.GetType().GetProperty("ContextSources", BindingFlags.Public | BindingFlags.Instance)?.GetValue(state))
            .ToList();

    private static IReadOnlyList<string> ReadFrameworkToolNames(object state)
        => Assert.IsAssignableFrom<IEnumerable<string>>(
                state.GetType().GetProperty("FrameworkToolNames", BindingFlags.Public | BindingFlags.Instance)?.GetValue(state))
            .ToList();

    private static IReadOnlyList<IAsyncDisposable> ReadAsyncDisposables(object state)
        => Assert.IsAssignableFrom<IEnumerable<IAsyncDisposable>>(
                state.GetType().GetProperty("AsyncDisposables", BindingFlags.Public | BindingFlags.Instance)?.GetValue(state))
            .ToList();

    private static bool ReadHasApprovalTools(object state)
        => Assert.IsType<bool>(
            state.GetType().GetProperty("HasApprovalTools", BindingFlags.Public | BindingFlags.Instance)?.GetValue(state));

    private static IEnumerable<FieldInfo> EnumerateInstanceFields(Type type)
    {
        for (var currentType = type; currentType is not null; currentType = currentType.BaseType)
        {
            foreach (var field in currentType.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
            {
                yield return field;
            }
        }
    }

    private static AgentRuntimeToolProviderDescriptor CreateDescriptor(string providerKey)
        => new(
            providerKey,
            $"Test provider {providerKey}",
            "Test runtime provider.",
            ["tests"],
            Enum.GetValues<AgentRuntimeToolProviderPurpose>());

    private static async Task<object> InvokeCreateCapabilityStateAsync(
        RuntimeCapabilityComposer composer,
        AgentDefinition agent,
        ProviderProfile provider,
        List<string> progressMessages,
        bool suppressApprovalRequirements = false)
    {
        return await composer.CreateCapabilityStateAsync(
            agent,
            provider,
            Array.Empty<CapabilityCatalogItem>(),
            Array.Empty<AgentMemoryRecord>(),
            WorkspaceRuntimeServicesTestFactory.Create(Path.GetTempPath()),
            (_, _, message) =>
            {
                progressMessages.Add(message);
                return Task.CompletedTask;
            },
            CancellationToken.None,
            suppressApprovalRequirements);
    }

    private static async Task<object> InvokeCreateCapabilityStateCoreAsync(
        RuntimeCapabilityComposer composer,
        AgentDefinition agent,
        ProviderProfile provider,
        IReadOnlyList<CapabilityCatalogItem> capabilities,
        AgentRuntimeContextIntent contextIntent,
        List<string>? progressMessages = null,
        bool suppressApprovalRequirements = true,
        string runtimeSessionKey = "",
        IReadOnlyList<AgentChatContextAttachmentEnvelope>? contextAttachments = null,
        WorkspaceScopeDescriptor? contextWorkspaceScope = null,
        string? workspaceRoot = null,
        WorkspaceRuntimeServices? workspaceRuntimeServices = null)
    {
        return await composer.CreateCapabilityStateCoreAsync(
            agent,
            provider,
            string.IsNullOrWhiteSpace(agent.Model) ? provider.DefaultModel : agent.Model,
            capabilities,
            Array.Empty<AgentMemoryRecord>(),
            (_, _, message) =>
            {
                progressMessages?.Add(message);
                return Task.CompletedTask;
            },
            CancellationToken.None,
            suppressApprovalRequirements,
            contextWorkspaceScope ?? WorkspaceScopeDescriptor.Sandbox,
            contextIntent,
            workspaceRuntimeServices ?? WorkspaceRuntimeServicesTestFactory.Create(
                workspaceRoot ?? Path.GetTempPath(),
                contextWorkspaceScope ?? WorkspaceScopeDescriptor.Sandbox),
            runtimeSessionKey,
            contextAttachments);
    }

    private static AgentChatContextAttachmentEnvelope
        CreateRuntimeToolAttachmentEnvelope(
            IAgentChatContextAttachment attachment)
    {
        return new AgentChatContextAttachmentDraft(
            new AgentChatContextAttachmentKind("tests.runtime-tool"),
            new SnapshotContentFingerprint("content-1"),
            new SnapshotCoverageFingerprint("coverage-1"),
            new DatabaseProfileGeneration(1),
            new SnapshotFreshnessFingerprint("freshness-1"),
            new DateTimeOffset(2026, 7, 27, 12, 0, 0, TimeSpan.Zero),
            freshUntilUtc: null,
            attachment: attachment)
            .CreateEnvelope(
                AgentChatContextScopeId.Create(),
                new AgentChatContextSource(
                    new AgentChatContextSourceKind("tests"),
                    new AgentChatContextSourceId("runtime-tool")),
                WorkspaceScopeDescriptor.Sandbox,
                new AgentChatContextContributorId("runtime-tool"),
                new ModulePublicationRevision(1));
    }

    private static object InvokeCreateRuntimeCapabilityAccessPlan(
        RuntimeCapabilityComposer composer,
        AgentDefinition agent,
        IReadOnlyList<CapabilityCatalogItem> capabilities,
        AgentWorkspaceToolAccessSettings workspaceToolAccess,
        AgentRuntimeContextIntent contextIntent)
    {
        return composer.CreateRuntimeCapabilityAccessPlan(
            agent,
            capabilities,
            workspaceToolAccess,
            contextIntent,
            []);
    }

    private static IReadOnlyList<CapabilityExposureDescriptor> ReadInitialAllowedCapabilities(object accessPlan)
        => Assert.IsAssignableFrom<IEnumerable<CapabilityExposureDescriptor>>(
                accessPlan.GetType().GetProperty("InitialAllowedCapabilities", BindingFlags.Public | BindingFlags.Instance)?.GetValue(accessPlan))
            .ToList();

    private static IReadOnlyList<CapabilityCatalogItem> LoadDefaultTemplateCapabilities(params string[] keys)
    {
        var capabilities = CapabilityTemplateSeedMaterializer.MaterializeDefaultCapabilities(new CapabilityTemplatePackLoader().Load())
            .ToDictionary(capability => capability.Key, StringComparer.OrdinalIgnoreCase);

        return keys.Select(key => capabilities[key]).ToList();
    }

    private static AgentDefinition CreateToolEnabledAgent(string configurationJson = "{}")
        => new(
            Id: Guid.NewGuid(),
            Name: "Tool Provider Agent",
            RoleTitle: "Tester",
            Summary: "Tests runtime tool providers.",
            Instructions: "Use supplied tools.",
            Status: AgentLifecycleStatus.Active,
            ProviderProfileId: Guid.NewGuid(),
            Model: string.Empty,
            Workload: AgentWorkloadKind.Programming,
            ChatHistoryMode: AgentChatHistoryMode.FrameworkManaged,
            Temperature: 0,
            RequirePerServiceCallChatHistoryPersistence: false,
            EnableBackgroundResponses: false,
            ConfigurationJson: configurationJson,
            IsTemplate: false,
            TemplateKey: string.Empty,
            Permissions: AgentPermissionsPolicy.Default with
            {
                CanUseTools = true,
                CanAskOtherAgents = false,
                RequiresApprovalForExternalCalls = false
            },
            Capabilities: [],
            Tags: [],
            CreatedAtUtc: DateTimeOffset.UtcNow,
            UpdatedAtUtc: DateTimeOffset.UtcNow);

    private static string CreateWorkspaceToolConfiguration(AgentWorkspaceToolAccessSettings accessSettings)
        => AgentWorkspaceToolAccessMetadata.Write("{}", accessSettings);

    private static AgentWorkspaceToolAccessSettings CreateCustomWorkspaceToolAccess(
        AgentWorkspaceToolPermissionKind enabledPermission)
        => new()
        {
            Profile = AgentWorkspaceToolProfileKind.Custom,
            CanReadFiles = enabledPermission == AgentWorkspaceToolPermissionKind.ReadFiles,
            CanWriteFiles = enabledPermission == AgentWorkspaceToolPermissionKind.WriteFiles,
            CanRunValidationCommands = enabledPermission == AgentWorkspaceToolPermissionKind.RunValidationCommands,
            CanRunLocalScripts = enabledPermission == AgentWorkspaceToolPermissionKind.RunLocalScripts,
            CanScaffoldProjects = enabledPermission == AgentWorkspaceToolPermissionKind.ScaffoldProjects,
            CanManageWorkspacePaths = enabledPermission == AgentWorkspaceToolPermissionKind.ManagePaths,
            CanTransformArtifacts = enabledPermission == AgentWorkspaceToolPermissionKind.TransformArtifacts
        };

    private static AgentRuntimeContextIntent CreateProcessContextIntent(params string[] allowedOperations)
        => new(
            SourceKind: "process-step",
            SourceId: "unit-test",
            ProcessRunId: Guid.NewGuid().ToString("D"),
            ProcessStepId: Guid.NewGuid().ToString("D"),
            TargetScope: ProcessOperationContractNames.ManagedOutputProduct,
            IsGovernedProcessStep: true,
            BrowserToolsAllowed: allowedOperations.Contains(ProcessOperationContractNames.CaptureRuntimeProof, StringComparer.OrdinalIgnoreCase),
            AllowsProductMutation: allowedOperations.Contains(ProcessOperationContractNames.MutateProductTarget, StringComparer.OrdinalIgnoreCase),
            WorkspaceToolProfile: null,
            WorkspaceScope: WorkspaceScopeDescriptor.Sandbox,
            AllowedOperations: allowedOperations);

    private static CapabilityCatalogItem CreateSkillCapability(
        string endpointOrPath,
        string configurationJson = "{}")
        => new(
            Id: Guid.NewGuid(),
            Kind: CapabilityKind.Skill,
            Key: "sample-skill",
            Name: "Sample skill",
            Description: "Sample skill.",
            EndpointOrPath: endpointOrPath,
            ConfigurationJson: configurationJson,
            ProofStatus: CapabilityProofStatus.Verified,
            ProofNotes: string.Empty,
            LastVerifiedAtUtc: DateTimeOffset.UtcNow,
            IsBuiltIn: false);

    private static CapabilityCatalogItem CreateToolCapability(string key, string toolName)
        => new(
            Id: Guid.NewGuid(),
            Kind: CapabilityKind.Tool,
            Key: key,
            Name: key,
            Description: key + " test capability.",
            EndpointOrPath: string.Empty,
            ConfigurationJson: "{\"tool\":\"" + toolName + "\"}",
            ProofStatus: CapabilityProofStatus.Verified,
            ProofNotes: string.Empty,
            LastVerifiedAtUtc: DateTimeOffset.UtcNow,
            IsBuiltIn: false);

    private static CapabilityCatalogItem CreateLegacyMemoryCapability()
        => new(
            Id: Guid.NewGuid(),
            Kind: CapabilityKind.Memory,
            Key: "legacy-mem0-memory",
            Name: "Legacy Mem0 memory",
            Description: "Legacy catalog memory capability.",
            EndpointOrPath: "https://api.mem0.ai",
            ConfigurationJson: "{\"provider\":\"mem0\",\"endpoint\":\"https://api.mem0.ai\",\"apiKeyEnvironmentVariable\":\"CANDOITALL_TEST_RETIRED_MEM0_KEY\"}",
            ProofStatus: CapabilityProofStatus.Verified,
            ProofNotes: string.Empty,
            LastVerifiedAtUtc: DateTimeOffset.UtcNow,
            IsBuiltIn: false);

    private static CapabilityCatalogItem CreateLocalMcpCapability(
        McpApprovalMode approvalMode = McpApprovalMode.NeverRequire,
        string command = "node",
        IReadOnlyList<string>? arguments = null,
        string workingDirectory = ".",
        IReadOnlyList<string>? allowedWorkingDirectories = null,
        IReadOnlyList<string>? allowedTools = null,
        IReadOnlyDictionary<string, string>? environmentVariableBindings = null,
        string? approvalModeOverride = null)
        => new(
            Id: Guid.NewGuid(),
            Kind: CapabilityKind.McpServer,
            Key: "playwright-local-mcp",
            Name: "Playwright Local MCP",
            Description: "Local browser automation MCP.",
            EndpointOrPath: string.Empty,
            ConfigurationJson: JsonSerializer.Serialize(new
            {
                serverName = "playwright-local",
                command,
                arguments = arguments ?? ["server.js"],
                workingDirectory,
                messageFraming = "newlineDelimitedJson",
                allowedWorkingDirectories,
                allowedTools = allowedTools ?? ["browser_snapshot"],
                environmentVariableBindings,
                approvalMode = approvalModeOverride ?? approvalMode.ToString(),
                timeoutSeconds = 5
            }),
            ProofStatus: CapabilityProofStatus.Verified,
            ProofNotes: string.Empty,
            LastVerifiedAtUtc: DateTimeOffset.UtcNow,
            IsBuiltIn: false);

    private static ProviderProfile CreateProviderProfile()
        => new(
            Guid.NewGuid(),
            "Unit Provider",
            ProviderKind.OpenAi,
            "https://api.openai.com/v1",
            "OPENAI_API_KEY",
            "gpt-4.1",
            ProviderTransportKind.ChatCompletions,
            true,
            true,
            true,
            false,
            true,
            "{}",
            string.Empty,
            "Not checked",
            null,
            []);

    private sealed class TestRuntimeToolProvider : IAgentRuntimeToolProvider
    {
        private readonly IReadOnlyList<string> toolNames;
        private readonly IReadOnlyList<AgentRuntimeToolMetadata> metadata;

        public TestRuntimeToolProvider(int order, params string[] toolNames)
            : this(order, null, toolNames)
        {
        }

        public TestRuntimeToolProvider(
            int order,
            AgentRuntimeToolProviderDescriptor? descriptor,
            params string[] toolNames)
            : this(order, descriptor, toolNames, [])
        {
        }

        public TestRuntimeToolProvider(
            int order,
            AgentRuntimeToolProviderDescriptor? descriptor,
            IReadOnlyList<string> toolNames,
            IReadOnlyList<AgentRuntimeToolMetadata> metadata)
        {
            Order = order;
            Descriptor = descriptor;
            this.toolNames = toolNames;
            this.metadata = metadata;
        }

        public int Order { get; }

        public AgentRuntimeToolProviderDescriptor? Descriptor { get; }

        public List<AgentRuntimeToolProviderContext> Contexts { get; } = [];

        public ValueTask<IReadOnlyList<AITool>> CreateToolsAsync(
            AgentRuntimeToolProviderContext context,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Contexts.Add(context);
            return ValueTask.FromResult<IReadOnlyList<AITool>>(toolNames
                .Select(toolName => AIFunctionFactory.Create(() => "ok", toolName, "Test runtime provider tool."))
                .ToList());
        }

        public IReadOnlyList<AgentRuntimeToolMetadata> GetToolMetadata(
            AgentRuntimeToolProviderContext context)
            => metadata;
    }

    private sealed record RuntimeToolTestAttachment(string Value) :
        IAgentChatContextAttachment;

    private sealed class EmptyStorageCatalogService : IStorageCatalogService
    {
        private Task<IReadOnlyList<StorageCatalogRecord>> ReadRecordsAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<StorageCatalogRecord>>([]);

        private Task<StorageCatalogRecord?> ReadRecordAsync(Guid id, CancellationToken cancellationToken = default)
            => Task.FromResult<StorageCatalogRecord?>(null);

        private Task<StorageCatalogRecord> ReadBootstrapRecordAsync(CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        private Task<StorageCatalogRecord> SaveRecordAsync(StorageCatalogRecord record, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task DeleteAsync(Guid id, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        internal Task<IReadOnlyList<StorageRoutingRule>> ReadRoutingRecordsAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<StorageRoutingRule>>([]);

        private Task<StorageRoutingRule> SaveRoutingRecordAsync(StorageRoutingRule rule, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public async Task<IReadOnlyList<StorageCatalogSnapshot>> ListAsync(CancellationToken cancellationToken = default) =>
            (await ReadRecordsAsync(cancellationToken)).Select(StorageCatalogMapping.ToSnapshot).ToArray();

        public async Task<StorageCatalogSnapshot?> GetAsync(Guid id, CancellationToken cancellationToken = default) =>
            (await ReadRecordAsync(id, cancellationToken))?.ToSnapshot();

        public async Task<StorageDriverInput?> GetDriverAsync(Guid id, CancellationToken cancellationToken = default) =>
            (await ReadRecordAsync(id, cancellationToken))?.ToDriverInput();

        public async Task<StorageCatalogEditorSnapshot?> GetEditorAsync(Guid id, CancellationToken cancellationToken = default) {
            var row = await ReadRecordAsync(id, cancellationToken);
            return row is null ? null : new(row.ToSnapshot(), StorageJson.ParseProviderConfiguration(row.ConfigJson));
        }

        public async Task<StorageDriverInput> EnsureBootstrapFileSystemStorageAsync(CancellationToken cancellationToken = default) =>
            (await ReadBootstrapRecordAsync(cancellationToken)).ToDriverInput();

        public async Task<StorageCatalogSnapshot> SaveAsync(StorageCatalogSaveRequest request, CancellationToken cancellationToken = default) =>
            (await SaveRecordAsync(StorageCatalogMapping.CreateDraft(request), cancellationToken)).ToSnapshot();

        public async Task<IReadOnlyList<StorageRoutingRuleSnapshot>> ListRulesAsync(CancellationToken cancellationToken = default) =>
            (await ReadRoutingRecordsAsync(cancellationToken)).Select(StorageCatalogMapping.ToSnapshot).ToArray();

        public async Task<StorageRoutingRuleSnapshot> SaveRuleAsync(StorageRoutingRuleSaveRequest request, CancellationToken cancellationToken = default) =>
            (await SaveRoutingRecordAsync(StorageCatalogMapping.CreateDraft(request), cancellationToken)).ToSnapshot();

        public Task ApplyDefaultPurposesAsync(Guid storageId, IReadOnlyCollection<StorageUsagePurpose> defaultPurposes,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

    }

    private sealed class EmptyStorageBrowseDriver(
        StorageProviderKind providerKind = StorageProviderKind.FileSystem) : IStorageBrowseDriver
    {
        public StorageProviderKind ProviderKind => providerKind;

        public StorageBrowseCapability Capabilities =>
            StorageBrowseCapability.Browse |
            StorageBrowseCapability.ProviderNativeOrdering;

        public StorageBrowseWorkBudget MaximumBudget => StorageBrowseWorkBudget.Default;

        public Task<StorageBrowsePage> BrowseAsync(
            StorageDriverInput storage,
            StorageBrowseRequest request,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }

    private sealed class EmptyStorageDriver : IStorageDriver
    {
        public StorageProviderKind ProviderKind => StorageProviderKind.FileSystem;

        public StorageCapability SupportedCapabilities =>
            StorageCapability.Read |
            StorageCapability.Write |
            StorageCapability.Delete;

        public Task<StorageConnectionTestResult> TestConnectionAsync(
            StorageDriverInput storage,
            string? secretValue,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<StorageWriteResult> SaveAsync(
            StorageDriverInput storage,
            StorageWriteRequest request,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<Stream> OpenReadAsync(
            StorageDriverInput storage,
            StorageObjectReference reference,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task DeleteAsync(
            StorageDriverInput storage,
            StorageObjectReference reference,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }

    private sealed class ThrowingRuntimeToolProvider : IAgentRuntimeToolProvider
    {
        public int Order => 0;

        public ValueTask<IReadOnlyList<AITool>> CreateToolsAsync(
            AgentRuntimeToolProviderContext context,
            CancellationToken cancellationToken)
            => throw new InvalidOperationException("provider failed intentionally");
    }

    private sealed class CountingSecretRuntimeResolver(string value = "secret-value") : ISecretRuntimeResolver
    {
        public int ResolveCount { get; private set; }

        public Task<string?> ResolveValueAsync(
            SecretRuntimeRequest request,
            CancellationToken cancellationToken = default)
        {
            ResolveCount++;
            return Task.FromResult<string?>(value);
        }
    }

    private sealed class DeniedLocalMcpRuntimeServicesFactory : IWorkspaceRuntimeServicesFactory
    {
        public int PrepareCount { get; private set; }

        public WorkspaceRuntimeServices Create(WorkspaceExecutionScope scope)
        {
            var inner = WorkspaceRuntimeServicesTestFactory.Create(scope.WorkspaceRoot, scope.Scope);
            return new WorkspaceRuntimeServices(
                scope,
                inner.FileService,
                new DeniedLocalMcpCommandExecutionService(
                    inner.CommandExecutionService,
                    () => PrepareCount++),
                inner.ArtifactToolService,
                inner.ImageOperationService,
                inner.ProcessHost,
                inner.ExternalTargetPathRegistry,
                [inner]);
        }
    }

    private sealed class DeniedLocalMcpCommandExecutionService(
        IWorkspaceCommandExecutionService inner,
        Action onPrepare) : IWorkspaceCommandExecutionService
    {
        public ExecutionBoundaryDescriptor DescribeBoundary() => inner.DescribeBoundary();

        public WorkspaceCommandExecutionResult GetExecutionBoundary() => inner.GetExecutionBoundary();

        public Task<WorkspaceCommandExecutionResult> GitStatus(bool includeBranch = true, string? workingDirectory = null, int timeoutSeconds = 30) => inner.GitStatus(includeBranch, workingDirectory, timeoutSeconds);

        public Task<WorkspaceCommandExecutionResult> GitDiff(string? path = null, bool nameOnly = false, string? workingDirectory = null, int timeoutSeconds = 30) => inner.GitDiff(path, nameOnly, workingDirectory, timeoutSeconds);

        public Task<WorkspaceCommandExecutionResult> GitLog(int count = 10, string? workingDirectory = null, int timeoutSeconds = 30) => inner.GitLog(count, workingDirectory, timeoutSeconds);

        public Task<WorkspaceCommandExecutionResult> GitShow(string revision, string? workingDirectory = null, int timeoutSeconds = 30) => inner.GitShow(revision, workingDirectory, timeoutSeconds);

        public Task<WorkspaceCommandExecutionResult> GitAdd(string[]? paths, string? workingDirectory = null, int timeoutSeconds = 30) => inner.GitAdd(paths, workingDirectory, timeoutSeconds);

        public Task<WorkspaceCommandExecutionResult> GitUnstage(string[]? paths, string? workingDirectory = null, int timeoutSeconds = 30) => inner.GitUnstage(paths, workingDirectory, timeoutSeconds);

        public Task<WorkspaceCommandExecutionResult> GitCommit(string message, string? workingDirectory = null, int timeoutSeconds = 30) => inner.GitCommit(message, workingDirectory, timeoutSeconds);

        public Task<WorkspaceCommandExecutionResult> GitBranchCreate(string branchName, string? workingDirectory = null, int timeoutSeconds = 30) => inner.GitBranchCreate(branchName, workingDirectory, timeoutSeconds);

        public Task<WorkspaceCommandExecutionResult> GitSwitch(string branchName, string? workingDirectory = null, int timeoutSeconds = 30) => inner.GitSwitch(branchName, workingDirectory, timeoutSeconds);

        public Task<WorkspaceCommandExecutionResult> DotnetRestore(string? targetPath = null, string? workingDirectory = null, int timeoutSeconds = 600, string? artifactsPath = null) => inner.DotnetRestore(targetPath, workingDirectory, timeoutSeconds, artifactsPath);

        public Task<WorkspaceCommandExecutionResult> DotnetBuild(string? targetPath = null, string configuration = "Debug", bool noRestore = false, string? workingDirectory = null, int timeoutSeconds = 600, string? artifactsPath = null) => inner.DotnetBuild(targetPath, configuration, noRestore, workingDirectory, timeoutSeconds, artifactsPath);

        public Task<WorkspaceCommandExecutionResult> DotnetTest(string? targetPath = null, string configuration = "Debug", string? filter = null, bool noBuild = false, bool noRestore = false, string? workingDirectory = null, int timeoutSeconds = 300, string? artifactsPath = null) => inner.DotnetTest(targetPath, configuration, filter, noBuild, noRestore, workingDirectory, timeoutSeconds, artifactsPath);

        public Task<WorkspaceCommandExecutionResult> DotnetRun(string targetPath, string? url = null, string configuration = "Debug", bool noBuild = true, bool waitForHttp = true, string? workingDirectory = null, int startupTimeoutSeconds = 45, int timeoutSeconds = 120, bool keepAlive = false, WorkspaceProcessLifetimeScope lifetimeScope = WorkspaceProcessLifetimeScope.ExecutionRun, string? artifactsPath = null) => inner.DotnetRun(targetPath, url, configuration, noBuild, waitForHttp, workingDirectory, startupTimeoutSeconds, timeoutSeconds, keepAlive, lifetimeScope, artifactsPath);

        public Task<WorkspaceCommandExecutionResult> DotnetStop(string startupReceiptPath, int timeoutSeconds = 30) => inner.DotnetStop(startupReceiptPath, timeoutSeconds);

        public Task<WorkspaceCommandExecutionResult> DotnetNew(string template, string name, string? parentDirectory = null, bool force = false, int timeoutSeconds = 300, string? targetFramework = null) => inner.DotnetNew(template, name, parentDirectory, force, timeoutSeconds, targetFramework);

        public Task<WorkspaceCommandExecutionResult> PythonRunFile(string path, string[]? arguments = null, string? workingDirectory = null, int timeoutSeconds = 300, string? sideEffectManifest = null, bool extendedEnvironmentAllowed = false) => inner.PythonRunFile(path, arguments, workingDirectory, timeoutSeconds, sideEffectManifest, extendedEnvironmentAllowed);

        public Task<WorkspaceCommandExecutionResult> PowerShellRunScript(string path, string[]? arguments = null, string[]? outputPaths = null, string? workingDirectory = null, int timeoutSeconds = 300, string? sideEffectManifest = null, bool extendedEnvironmentAllowed = false) => inner.PowerShellRunScript(path, arguments, outputPaths, workingDirectory, timeoutSeconds, sideEffectManifest, extendedEnvironmentAllowed);

        public Task<WorkspaceCommandExecutionResult> InspectSpreadsheetPreview(string path, int maxRows = 8, int maxColumns = 8, int timeoutSeconds = 300) => inner.InspectSpreadsheetPreview(path, maxRows, maxColumns, timeoutSeconds);

        public Task<WorkspaceCommandExecutionResult> RunSkillScript(string skillName, string scriptPath, string[]? arguments = null, string? workingDirectory = null, bool approvalRequired = true, string trustLevel = "FileSkill", IReadOnlyList<string>? allowedExternalRoots = null) => inner.RunSkillScript(skillName, scriptPath, arguments, workingDirectory, approvalRequired, trustLevel, allowedExternalRoots);

        public WorkspaceLocalMcpLaunchDescriptor PrepareLocalMcpServerLaunch(string capabilityName, string command, string[]? arguments = null, string? workingDirectory = null, IReadOnlyDictionary<string, string?>? environmentVariables = null, bool approvalRequired = true, string? workingDirectoryDisplayPath = null, IReadOnlyCollection<string>? environmentVariableNames = null)
        {
            onPrepare();
            return inner.PrepareLocalMcpServerLaunch(
                    capabilityName,
                    command,
                    arguments,
                    workingDirectory,
                    environmentVariables,
                    approvalRequired,
                    workingDirectoryDisplayPath,
                    environmentVariableNames) with
            {
                IsAllowed = false,
                Message = "Denied by deterministic test preparation policy."
            };
        }

        public WorkspaceCommandExecutionResult RunLegacyCommand(string executable, string arguments = "", string? workingDirectory = null, int timeoutSeconds = 120) => inner.RunLegacyCommand(executable, arguments, workingDirectory, timeoutSeconds);
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        public TemporaryDirectory()
        {
            Path = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(),
                $"CanDoItAll.MafMcp.{Guid.NewGuid():N}");
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public void Dispose()
        {
            if (Directory.Exists(Path))
            {
                Directory.Delete(Path, recursive: true);
            }
        }
    }
}
