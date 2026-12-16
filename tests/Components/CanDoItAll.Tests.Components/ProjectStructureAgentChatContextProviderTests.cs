using Bunit;
using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Infrastructure.Persistence;
using CanDoItAll.Infrastructure.Storage;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.Modules.Workbench.AgentContext;
using CanDoItAll.Modules.Workbench.Pages.Components.ProjectStructure;
using CanDoItAll.Modules.Workbench.ProjectStructure;
using CanDoItAll.SharedKernel;
using CanDoItAll.Tests.Support;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace CanDoItAll.Tests.Components.ProjectStructure;

[Trait("Category", "HostPlatform")]
public sealed partial class ProjectStructureAgentChatContextProviderTests
{
    private readonly Guid databaseProfileId = Guid.NewGuid();
    private readonly Dictionary<Guid, ProjectWriteAdmission> projectAdmissions = [];

    private static readonly DateTimeOffset InitialUtc =
        new(2026, 7, 27, 12, 0, 0, TimeSpan.Zero);

    private static BunitContext CreateContext(
        IExternalTargetPathRegistry? externalTargetRegistry = null)
    {
        var context = new BunitContext();
        context.Services.AddSingleton(
            externalTargetRegistry ?? new ExternalTargetPathRegistry());
        return context;
    }

    [Fact]
    public void Provider_recaptures_held_module_state_at_the_attachment_deadline()
    {
        using var context = CreateContext();
        var clock = new ManualTimerTimeProvider(InitialUtc);
        var registry = new AgentChatContextRegistry(clock);
        var agent = CreateAgent();
        var projectId = Guid.NewGuid();
        var surface = CreateSurface(
            projectId,
            "Delivery project",
            [CreateNode("project:root", "Root")]);
        context.Services.AddLogging();
        context.Services.AddSingleton<IAgentChatContextRegistry>(registry);
        context.Services.AddSingleton<IAgentChatExecutionNotificationHub>(
            new RecordingNotificationHub());
        context.Services.AddSingleton<IAgentReferenceDataProvider>(
            new StubAgentReferenceDataProvider(agent));
        context.Services.AddSingleton<IAgentReferenceDataCacheInvalidator>(
            new RecordingReferenceDataCacheInvalidator());
        context.Services.AddSingleton<IDatabaseRuntimeState>(
            new DatabaseRuntimeState(new DatabaseSwitchNotificationService()));
        context.Services.AddSingleton<TimeProvider>(clock);

        var cut = context.Render<
            ProjectStructureAgentChatContextProvider>(parameters => parameters
                .Add(component => component.ProjectId, projectId)
                .Add(component => component.ProjectName, "Delivery project")
                .Add(component => component.Surface, surface)
                .Add(
                    component => component.ContextAccessState,
                    AgentChatContextAccessState.Ready));
        cut.WaitForAssertion(() =>
        {
            var initial = Assert.IsType<AgentChatContextSnapshot>(
                registry.Capture());
            Assert.Equal(InitialUtc, Assert.Single(initial.Attachments).CapturedAtUtc);
            Assert.Equal(1, clock.PendingTimerCount);
        });
        var original = Assert.IsType<AgentChatContextSnapshot>(
            registry.Capture());
        var originalAttachment = Assert.Single(original.Attachments);

        clock.Advance(
            ProjectStructureInvocationSnapshotMapper.FreshnessLifetime);

        cut.WaitForAssertion(() =>
        {
            var renewed = Assert.IsType<AgentChatContextSnapshot>(
                registry.Capture());
            var renewedAttachment = Assert.Single(renewed.Attachments);
            Assert.True(renewed.Version > original.Version);
            Assert.Equal(
                InitialUtc +
                ProjectStructureInvocationSnapshotMapper.FreshnessLifetime,
                renewedAttachment.CapturedAtUtc);
            Assert.Equal(
                originalAttachment.ContentFingerprint,
                renewedAttachment.ContentFingerprint);
            Assert.Equal(
                AgentChatContextAttachmentFreshness.Current,
                renewedAttachment.ResolveFreshness(
                    new DatabaseProfileGeneration(0),
                    clock.GetUtcNow()));
            Assert.Equal(1, clock.PendingTimerCount);
        });
    }

    [Fact]
    public async Task Provider_does_not_publish_parent_ready_while_agent_access_reload_is_loading_or_failed()
    {
        using var context = CreateContext();
        var registry = new AgentChatContextRegistry(TimeProvider.System);
        var agent = CreateAgent();
        var referenceDataProvider = new ControllableAgentReferenceDataProvider(agent);
        var cacheInvalidator = new RecordingReferenceDataCacheInvalidator();
        context.Services.AddLogging();
        context.Services.AddSingleton<IAgentChatContextRegistry>(registry);
        context.Services.AddSingleton<IAgentChatExecutionNotificationHub>(new RecordingNotificationHub());
        context.Services.AddSingleton<IAgentReferenceDataProvider>(referenceDataProvider);
        context.Services.AddSingleton<IAgentReferenceDataCacheInvalidator>(cacheInvalidator);
        context.Services.AddSingleton<IDatabaseRuntimeState>(
            new DatabaseRuntimeState(new DatabaseSwitchNotificationService()));
        context.Services.AddSingleton(TimeProvider.System);
        var projectId = Guid.NewGuid();
        var surface = CreateSurface(projectId, "Delivery project");

        var cut = context.Render<ProjectStructureAgentChatContextProvider>(parameters => parameters
            .Add(component => component.ProjectId, projectId)
            .Add(component => component.ProjectName, "Delivery project")
            .Add(component => component.Surface, surface)
            .Add(component => component.ContextAccessState, AgentChatContextAccessState.Ready));

        cut.WaitForAssertion(() =>
        {
            var snapshot = Assert.IsType<AgentChatContextSnapshot>(registry.Capture());
            Assert.Equal(AgentChatContextAccessState.Ready, snapshot.Scope.AccessState);
            Assert.Single(snapshot.Attachments);
        });

        cacheInvalidator.Invalidate();

        cut.WaitForAssertion(() =>
        {
            Assert.True(referenceDataProvider.HasPendingReload);
            var snapshot = Assert.IsType<AgentChatContextSnapshot>(registry.Capture());
            Assert.Equal(AgentChatContextAccessState.Loading, snapshot.Scope.AccessState);
            Assert.Empty(snapshot.Attachments);
            Assert.Throws<AgentChatContextUnavailableException>(() =>
                AgentChatContextContributionComposer.Compose(snapshot, agent.Id));
        });

        var failedStatePublished = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        registry.Changed += HandleRegistryChanged;
        try
        {
            referenceDataProvider.FailReload(new InvalidOperationException("Reference data reload failed."));
            await failedStatePublished.Task.WaitAsync(TimeSpan.FromSeconds(5));

            var snapshot = Assert.IsType<AgentChatContextSnapshot>(registry.Capture());
            Assert.Equal(AgentChatContextAccessState.Failed, snapshot.Scope.AccessState);
            Assert.Empty(snapshot.Attachments);
            Assert.Throws<AgentChatContextUnavailableException>(() =>
                AgentChatContextContributionComposer.Compose(snapshot, agent.Id));
        }
        finally
        {
            registry.Changed -= HandleRegistryChanged;
        }

        void HandleRegistryChanged(object? sender, EventArgs eventArgs)
        {
            if (registry.Capture()?.Scope.AccessState == AgentChatContextAccessState.Failed)
            {
                failedStatePublished.TrySetResult();
            }
        }
    }

    [Fact]
    public void Provider_blocks_parent_transition_context_and_recovers_on_the_same_project_scope()
    {
        using var context = CreateContext();
        var registry = new AgentChatContextRegistry(TimeProvider.System);
        var agent = CreateAgent();
        context.Services.AddLogging();
        context.Services.AddSingleton<IAgentChatContextRegistry>(registry);
        context.Services.AddSingleton<IAgentChatExecutionNotificationHub>(new RecordingNotificationHub());
        context.Services.AddSingleton<IAgentReferenceDataProvider>(
            new StubAgentReferenceDataProvider(agent));
        context.Services.AddSingleton<IAgentReferenceDataCacheInvalidator>(
            new RecordingReferenceDataCacheInvalidator());
        context.Services.AddSingleton<IDatabaseRuntimeState>(
            new DatabaseRuntimeState(new DatabaseSwitchNotificationService()));
        context.Services.AddSingleton(TimeProvider.System);
        var projectId = Guid.NewGuid();
        var surface = CreateSurface(projectId, "Delivery project");

        var cut = context.Render<ProjectStructureAgentChatContextProvider>(parameters => parameters
            .Add(component => component.ProjectId, projectId)
            .Add(component => component.ProjectName, "Delivery project")
            .Add(component => component.Surface, surface)
            .Add(component => component.ContextAccessState, AgentChatContextAccessState.Loading));

        cut.WaitForAssertion(() =>
        {
            var snapshot = Assert.IsType<AgentChatContextSnapshot>(registry.Capture());
            Assert.Equal(AgentChatContextAccessState.Loading, snapshot.Scope.AccessState);
            Assert.Empty(snapshot.Attachments);
            Assert.Throws<AgentChatContextUnavailableException>(() =>
                AgentChatContextContributionComposer.Compose(snapshot, agent.Id));
        });
        var loadingSnapshot = Assert.IsType<AgentChatContextSnapshot>(registry.Capture());

        cut.Render(parameters => parameters
            .Add(component => component.ProjectId, projectId)
            .Add(component => component.ProjectName, "Delivery project")
            .Add(component => component.Surface, surface)
            .Add(component => component.ContextAccessState, AgentChatContextAccessState.Ready));

        cut.WaitForAssertion(() =>
        {
            var snapshot = Assert.IsType<AgentChatContextSnapshot>(registry.Capture());
            Assert.Equal(loadingSnapshot.Scope.Id, snapshot.Scope.Id);
            Assert.Equal(AgentChatContextAccessState.Ready, snapshot.Scope.AccessState);
            Assert.Single(snapshot.Attachments);
            Assert.NotNull(AgentChatContextContributionComposer.Compose(snapshot, agent.Id));
        });
    }

    [Fact]
    public void Provider_replaces_canvas_and_gantt_fragments_without_leaking_context()
    {
        using var context = CreateContext();
        var registry = new AgentChatContextRegistry(TimeProvider.System);
        var notificationHub = new RecordingNotificationHub();
        var cacheInvalidator = new RecordingReferenceDataCacheInvalidator();
        var agent = CreateAgent();
        var projectId = Guid.NewGuid();
        ProjectStructureNode[] selectedNodes =
        [
            CreateNode("node:alpha", "Alpha node"),
            CreateNode("node:beta", "Beta node")
        ];
        var surface = CreateSurface(
            projectId,
            "Delivery project",
            selectedNodes);
        context.Services.AddLogging();
        context.Services.AddSingleton<IAgentChatContextRegistry>(registry);
        context.Services.AddSingleton<IAgentChatExecutionNotificationHub>(notificationHub);
        context.Services.AddSingleton<IAgentReferenceDataProvider>(
            new StubAgentReferenceDataProvider(agent));
        context.Services.AddSingleton<IAgentReferenceDataCacheInvalidator>(cacheInvalidator);
        context.Services.AddSingleton<IDatabaseRuntimeState>(
            new DatabaseRuntimeState(new DatabaseSwitchNotificationService()));
        context.Services.AddSingleton(TimeProvider.System);

        var cut = context.Render<ProjectStructureAgentChatContextProvider>(parameters => parameters
            .Add(component => component.ProjectId, projectId)
            .Add(component => component.ProjectName, "Delivery project")
            .Add(component => component.Surface, surface)
            .Add(component => component.ActiveView, ProjectStructureAgentChatView.Canvas)
            .Add(component => component.SelectedNodes, selectedNodes));

        cut.WaitForAssertion(() =>
        {
            var snapshot = Assert.IsType<AgentChatContextSnapshot>(registry.Capture());
            AssertProjectSource(snapshot, projectId);
            AssertContributors(snapshot);
            Assert.Single(snapshot.Attachments);
            Assert.True(snapshot.CanRead(agent.Id));
            Assert.Contains(
                "Current project workspace view: structure canvas.",
                FindFragment(snapshot, ProjectStructureAgentChatContextBuilder.ViewContributorId).Content,
                StringComparison.Ordinal);
            Assert.Contains(
                "Selected project-structure node: node:alpha | Alpha node.",
                FindFragment(snapshot, ProjectStructureAgentChatContextBuilder.SelectionContributorId).Content,
                StringComparison.Ordinal);
        });

        var canvasSnapshot = Assert.IsType<AgentChatContextSnapshot>(registry.Capture());
        var scopeId = canvasSnapshot.Scope.Id;
        var source = canvasSnapshot.Scope.Source;

        cut.Render(parameters => parameters
            .Add(component => component.ProjectId, projectId)
            .Add(component => component.ProjectName, "Delivery project")
            .Add(component => component.Surface, surface)
            .Add(component => component.ActiveView, ProjectStructureAgentChatView.Gantt)
            .Add(component => component.SelectedNodes, Array.Empty<ProjectStructureNode>()));

        cut.WaitForAssertion(() =>
        {
            var snapshot = Assert.IsType<AgentChatContextSnapshot>(registry.Capture());
            Assert.Equal(scopeId, snapshot.Scope.Id);
            Assert.Equal(source, snapshot.Scope.Source);
            Assert.True(snapshot.Version > canvasSnapshot.Version);
            AssertContributors(snapshot, expectGanttObservation: true);
            var attachment = Assert.Single(snapshot.Attachments);
            Assert.True(
                attachment.TryGetAttachment<ProjectStructureInvocationSnapshot>(
                    out var invocationSnapshot));
            Assert.Equal(ProjectStructureAgentChatView.Gantt, invocationSnapshot.ActiveView);
            var viewFragment = FindFragment(
                snapshot,
                ProjectStructureAgentChatContextBuilder.ViewContributorId);
            Assert.Contains(
                "Current project workspace view: Gantt schedule.",
                viewFragment.Content,
                StringComparison.Ordinal);
            Assert.DoesNotContain("structure canvas", viewFragment.Content, StringComparison.Ordinal);
            var selectionFragment = FindFragment(
                snapshot,
                ProjectStructureAgentChatContextBuilder.SelectionContributorId);
            Assert.Contains(
                "Selected project-structure nodes: none.",
                selectionFragment.Content,
                StringComparison.Ordinal);
            Assert.DoesNotContain("node:alpha", selectionFragment.Content, StringComparison.Ordinal);
            Assert.DoesNotContain("node:beta", selectionFragment.Content, StringComparison.Ordinal);
        });

        var ganttSnapshot = Assert.IsType<AgentChatContextSnapshot>(registry.Capture());

        cut.Render(parameters => parameters
            .Add(component => component.ProjectId, projectId)
            .Add(component => component.ProjectName, "Delivery project")
            .Add(component => component.Surface, surface)
            .Add(component => component.ActiveView, ProjectStructureAgentChatView.Canvas)
            .Add(component => component.SelectedNodes, selectedNodes));

        cut.WaitForAssertion(() =>
        {
            var snapshot = Assert.IsType<AgentChatContextSnapshot>(registry.Capture());
            Assert.Equal(scopeId, snapshot.Scope.Id);
            Assert.Equal(source, snapshot.Scope.Source);
            Assert.True(snapshot.Version > ganttSnapshot.Version);
            AssertContributors(snapshot);
            var viewFragment = FindFragment(
                snapshot,
                ProjectStructureAgentChatContextBuilder.ViewContributorId);
            Assert.Contains(
                "Current project workspace view: structure canvas.",
                viewFragment.Content,
                StringComparison.Ordinal);
            Assert.DoesNotContain("Gantt schedule", viewFragment.Content, StringComparison.Ordinal);
            var selectionFragment = FindFragment(
                snapshot,
                ProjectStructureAgentChatContextBuilder.SelectionContributorId);
            Assert.Contains(
                "Selected project-structure node: node:alpha | Alpha node.",
                selectionFragment.Content,
                StringComparison.Ordinal);
            Assert.DoesNotContain(
                "Selected project-structure nodes: none.",
                selectionFragment.Content,
                StringComparison.Ordinal);
        });

        Assert.Equal(source, Assert.Single(notificationHub.ActiveSources));
        Assert.Equal(1, cacheInvalidator.SubscriptionCount);

        cut.Instance.Dispose();
        cut.Dispose();

        Assert.Null(registry.Capture());
        Assert.Empty(notificationHub.ActiveSources);
        Assert.Equal(0, cacheInvalidator.SubscriptionCount);
    }

    [Fact]
    public void Provider_publishes_bounded_typed_selection_details_and_refreshes_when_node_data_changes()
    {
        using var context = CreateContext();
        var registry = new AgentChatContextRegistry(TimeProvider.System);
        var agent = CreateAgent();
        var projectId = Guid.NewGuid();
        var selectedNode = CreateNode("custom:architecture", "Main Architecture") with
        {
            ParentId = $"project:{projectId:N}",
            ObjectType = ProjectObjectType.ProjectBlock,
            ObjectSubtype = "architecture",
            ArtifactKind = "ProjectBlock",
            Status = "Draft",
            Notes = "Initial architecture summary.",
            MetadataJson = """{"owner":"architecture"}""",
            MediaRelativePath = "external-target/C/example/architecture.md",
            MediaContentType = "text/markdown",
            MediaOriginalFileName = "architecture.md"
        };
        var projectRoot = CreateNode(
            selectedNode.ParentId!,
            "Architecture project");
        var surface = CreateSurface(
            projectId,
            "Architecture project",
            [projectRoot, selectedNode]);
        context.Services.AddLogging();
        context.Services.AddSingleton<IAgentChatContextRegistry>(registry);
        context.Services.AddSingleton<IAgentChatExecutionNotificationHub>(new RecordingNotificationHub());
        context.Services.AddSingleton<IAgentReferenceDataProvider>(
            new StubAgentReferenceDataProvider(agent));
        context.Services.AddSingleton<IAgentReferenceDataCacheInvalidator>(
            new RecordingReferenceDataCacheInvalidator());
        context.Services.AddSingleton<IDatabaseRuntimeState>(
            new DatabaseRuntimeState(new DatabaseSwitchNotificationService()));
        context.Services.AddSingleton(TimeProvider.System);

        var cut = context.Render<ProjectStructureAgentChatContextProvider>(parameters => parameters
            .Add(component => component.ProjectId, projectId)
            .Add(component => component.ProjectName, "Architecture project")
            .Add(component => component.Surface, surface)
            .Add(component => component.SelectedNodes, new[] { selectedNode }));

        cut.WaitForAssertion(() =>
        {
            var snapshot = Assert.IsType<AgentChatContextSnapshot>(registry.Capture());
            var baseContent = FindFragment(
                snapshot,
                ProjectStructureAgentChatContextBuilder.BaseContributorId).Content;
            Assert.Contains("project_structure_asset_content_get", baseContent, StringComparison.Ordinal);
            Assert.DoesNotContain("Selected-node operation contract", baseContent, StringComparison.Ordinal);

            // The operational tool contract moved to the registered runtime
            // guidance contributor; it stays complete there.
            var guidanceText = CanDoItAll.Modules.Workbench.AgentContext
                .ProjectStructureRuntimeGuidanceContributor.GuidanceText;
            Assert.Contains("request.nodeIds is exact-node-only", guidanceText, StringComparison.Ordinal);
            Assert.Contains("request.subtreeRootIds", guidanceText, StringComparison.Ordinal);
            Assert.Contains("request.includeLinks", guidanceText, StringComparison.Ordinal);
            Assert.Contains("request.includeNotes", guidanceText, StringComparison.Ordinal);
            Assert.Contains("request.includeMetadata", guidanceText, StringComparison.Ordinal);
            Assert.Contains("request.includeAssets", guidanceText, StringComparison.Ordinal);
            Assert.Contains("ContextDefault", guidanceText, StringComparison.Ordinal);
            Assert.Contains("InvocationSnapshot", guidanceText, StringComparison.Ordinal);
            Assert.Contains("CanonicalCurrent", guidanceText, StringComparison.Ordinal);
            Assert.Contains("request.sourceWorkspacePath", guidanceText, StringComparison.Ordinal);
            Assert.Contains("no external-target path is needed", guidanceText, StringComparison.Ordinal);
            Assert.Contains("project_structure_asset_get", guidanceText, StringComparison.Ordinal);
            Assert.Contains("do not grant workspace access", guidanceText, StringComparison.Ordinal);

            var selectionContent = FindFragment(
                snapshot,
                ProjectStructureAgentChatContextBuilder.SelectionContributorId).Content;
            Assert.Contains("objectType: ProjectBlock", selectionContent, StringComparison.Ordinal);
            Assert.Contains("objectSubtype: architecture", selectionContent, StringComparison.Ordinal);
            Assert.Contains("status: Draft", selectionContent, StringComparison.Ordinal);
            Assert.DoesNotContain("Initial architecture summary.", selectionContent, StringComparison.Ordinal);
            Assert.DoesNotContain("metadataJson", selectionContent, StringComparison.Ordinal);
            Assert.DoesNotContain("external-target", selectionContent, StringComparison.Ordinal);
            Assert.Contains(
                "parentNodeKey=\"custom:architecture\"",
                selectionContent,
                StringComparison.Ordinal);
            Assert.True(selectionContent.Length < AgentChatContextFragment.MaximumContentLength);

            var envelope = Assert.Single(snapshot.Attachments);
            Assert.Equal(
                ProjectStructureInvocationSnapshotMapper.AttachmentKindValue,
                envelope.Kind.Value);
            Assert.True(
                envelope.TryGetAttachment<ProjectStructureInvocationSnapshot>(
                    out var invocationSnapshot));
            var attachmentNode = Assert.Single(
                invocationSnapshot.Nodes,
                node => node.Id == selectedNode.Id);
            Assert.Equal("Draft", attachmentNode.Status);
            Assert.Equal(
                envelope.ContentFingerprint,
                ProjectStructureInvocationSnapshotMapper.ComputeContentFingerprint(
                    invocationSnapshot));
        });
        var originalSnapshot = Assert.IsType<AgentChatContextSnapshot>(registry.Capture());
        var oversizedNotes = new string('x', 600);
        var updatedNode = selectedNode with
        {
            Status = "Ready",
            Notes = oversizedNotes,
            MetadataJson = """{"owner":"delivery"}"""
        };
        var updatedSurface = CreateSurface(
            projectId,
            "Architecture project",
            [projectRoot, updatedNode]);

        cut.Render(parameters => parameters
            .Add(component => component.ProjectId, projectId)
            .Add(component => component.ProjectName, "Architecture project")
            .Add(component => component.Surface, updatedSurface)
            .Add(component => component.SelectedNodes, new[] { updatedNode }));

        cut.WaitForAssertion(() =>
        {
            var snapshot = Assert.IsType<AgentChatContextSnapshot>(registry.Capture());
            Assert.True(snapshot.Version > originalSnapshot.Version);
            var selectionContent = FindFragment(
                snapshot,
                ProjectStructureAgentChatContextBuilder.SelectionContributorId).Content;
            Assert.Contains("status: Ready", selectionContent, StringComparison.Ordinal);
            Assert.DoesNotContain("metadataJson", selectionContent, StringComparison.Ordinal);
            Assert.DoesNotContain(oversizedNotes, selectionContent, StringComparison.Ordinal);
            Assert.DoesNotContain("Initial architecture summary.", selectionContent, StringComparison.Ordinal);
            var envelope = Assert.Single(snapshot.Attachments);
            Assert.True(
                envelope.TryGetAttachment<ProjectStructureInvocationSnapshot>(
                    out var invocationSnapshot));
            Assert.Equal(
                "Ready",
                Assert.Single(
                    invocationSnapshot.Nodes,
                    node => node.Id == updatedNode.Id).Status);
            Assert.True(selectionContent.Length < AgentChatContextFragment.MaximumContentLength);
        });
    }

    [Fact]
    public async Task CTX_AUTH_001_Provider_publishes_only_the_selected_nodes_typed_owning_root()
    {
        await using var environment = CanDoItAllTestEnvironment.CreateUnder(
            AppContext.BaseDirectory,
            "project-structure-context-authority");
        IExternalTargetPathRegistry externalTargetRegistry = new ExternalTargetPathRegistry();
        using var context = CreateContext(externalTargetRegistry);
        var clock = new ManualTimerTimeProvider(InitialUtc);
        var registry = new AgentChatContextRegistry(clock);
        var agent = CreateAgent();
        var projectId = Guid.NewGuid();
        var authorityRoot = Path.Combine(environment.RootPath, "external-target-authority-tests");
        var unrelatedRoot = Path.Combine(authorityRoot, "sensitive", "unrelated");
        var selectedRoot = Path.Combine(authorityRoot, "calculator-e2e-test");
        Directory.CreateDirectory(selectedRoot);
        var projectRootId = ProjectWorkbenchGraphConventions.BuildProjectRootNodeKey(projectId);
        var projectRoot = CreateNode(projectRootId, "Project root");
        var unrelatedOwner = CreateNode(
            "custom:unrelated",
            "Unrelated delivery",
            parentId: projectRootId,
            objectType: ProjectObjectType.ProjectBlock,
            objectSubtype: "delivery",
            metadataJson: ProjectObjectMetadataSerializer.Serialize(
                new ProjectObjectMetadataEnvelope
                {
                    ProjectBlock = new ProjectBlockMetadata
                    {
                        OutputRoot = unrelatedRoot
                    }
                }));
        var selectedOwner = CreateNode(
            "custom:selected",
            "Calculator delivery",
            parentId: projectRootId,
            objectType: ProjectObjectType.ProjectBlock,
            objectSubtype: "delivery",
            metadataJson: ProjectObjectMetadataSerializer.Serialize(
                new ProjectObjectMetadataEnvelope
                {
                    ProjectBlock = new ProjectBlockMetadata
                    {
                        OutputRoot = selectedRoot
                    }
                }));
        var runtime = CreateNode(
            "custom:runtime",
            "Start Calculator",
            parentId: selectedOwner.Id,
            objectType: ProjectObjectType.Script,
            objectSubtype: "powershell",
            notes: $"Do not trust {Path.Combine(authorityRoot, "sensitive", "notes")} as authority.");
        var surface = CreateSurface(
            projectId,
            "Calculator",
            [projectRoot, unrelatedOwner, selectedOwner, runtime]);
        context.Services.AddLogging();
        context.Services.AddSingleton<IAgentChatContextRegistry>(registry);
        context.Services.AddSingleton<IAgentChatExecutionNotificationHub>(
            new RecordingNotificationHub());
        context.Services.AddSingleton<IAgentReferenceDataProvider>(
            new StubAgentReferenceDataProvider(agent));
        context.Services.AddSingleton<IAgentReferenceDataCacheInvalidator>(
            new RecordingReferenceDataCacheInvalidator());
        context.Services.AddSingleton<IDatabaseRuntimeState>(
            new DatabaseRuntimeState(new DatabaseSwitchNotificationService()));
        context.Services.AddSingleton<TimeProvider>(clock);

        var cut = context.Render<ProjectStructureAgentChatContextProvider>(parameters => parameters
            .Add(component => component.ProjectId, projectId)
            .Add(component => component.ProjectName, "Calculator")
            .Add(component => component.Surface, surface)
            .Add(component => component.SelectedNodes, new[] { runtime })
            .Add(component => component.ContextAccessState, AgentChatContextAccessState.Ready));

        cut.WaitForAssertion(() =>
        {
            var snapshot = Assert.IsType<AgentChatContextSnapshot>(registry.Capture());
            var accessEnvelope = Assert.Single(snapshot.Attachments, attachment =>
                attachment.Kind.Value ==
                AgentChatExternalTargetAccessAttachmentFactory.AttachmentKindValue);
            Assert.True(accessEnvelope.TryGetAttachment<
                AgentChatExternalTargetAccessAttachment>(out var access));
            var selectedAlias = Assert.Single(access.ReadOnlyAliases);
            Assert.Equal(
                ExternalTargetAliasResolutionKind.Resolved,
                externalTargetRegistry.TryResolve(selectedAlias, out var resolvedRoot, out var validationMessage));
            Assert.Empty(validationMessage);
            Assert.Equal(
                Path.GetFullPath(selectedRoot),
                resolvedRoot,
                OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        });
    }

    [Fact]
    public void Provider_does_not_mint_external_authority_from_user_authored_hierarchy_links()
    {
        using var context = CreateContext();
        var clock = new ManualTimerTimeProvider(InitialUtc);
        var registry = new AgentChatContextRegistry(clock);
        var agent = CreateAgent();
        var projectId = Guid.NewGuid();
        var projectRoot = CreateNode(
            ProjectWorkbenchGraphConventions.BuildProjectRootNodeKey(projectId),
            "Project root");
        var externalOwner = CreateNode(
            "custom:external-owner",
            "Unselected external owner",
            parentId: projectRoot.Id,
            objectType: ProjectObjectType.ProjectBlock,
            objectSubtype: "delivery",
            metadataJson: ProjectObjectMetadataSerializer.Serialize(
                new ProjectObjectMetadataEnvelope
                {
                    ProjectBlock = new ProjectBlockMetadata
                    {
                        OutputRoot = @"C:\operator\private\unselected-project"
                    }
                }));
        var selectedNode = CreateNode(
            "custom:selected",
            "Selected node",
            parentId: projectRoot.Id);
        var surface = CreateSurface(
            projectId,
            "Link authority",
            [projectRoot, externalOwner, selectedNode],
            [new ProjectStructureLink(
                externalOwner.Id,
                selectedNode.Id,
                ProjectObjectLinkKind.Contains,
                IsUserAuthored: true)]);
        context.Services.AddLogging();
        context.Services.AddSingleton<IAgentChatContextRegistry>(registry);
        context.Services.AddSingleton<IAgentChatExecutionNotificationHub>(
            new RecordingNotificationHub());
        context.Services.AddSingleton<IAgentReferenceDataProvider>(
            new StubAgentReferenceDataProvider(agent));
        context.Services.AddSingleton<IAgentReferenceDataCacheInvalidator>(
            new RecordingReferenceDataCacheInvalidator());
        context.Services.AddSingleton<IDatabaseRuntimeState>(
            new DatabaseRuntimeState(new DatabaseSwitchNotificationService()));
        context.Services.AddSingleton<TimeProvider>(clock);

        context.Render<ProjectStructureAgentChatContextProvider>(parameters => parameters
            .Add(component => component.ProjectId, projectId)
            .Add(component => component.ProjectName, "Link authority")
            .Add(component => component.Surface, surface)
            .Add(component => component.SelectedNodes, new[] { selectedNode })
            .Add(component => component.ContextAccessState, AgentChatContextAccessState.Ready));

        var snapshot = Assert.IsType<AgentChatContextSnapshot>(registry.Capture());
        Assert.DoesNotContain(
            snapshot.Attachments,
            attachment => attachment.Kind.Value ==
                AgentChatExternalTargetAccessAttachmentFactory.AttachmentKindValue);
    }

    [Fact]
    public async Task Provider_derives_external_authority_only_from_the_normalized_capped_selection()
    {
        await using var environment = CanDoItAllTestEnvironment.CreateUnder(
            AppContext.BaseDirectory,
            "project-structure-context-capped-authority");
        IExternalTargetPathRegistry externalTargetRegistry = new ExternalTargetPathRegistry();
        using var context = CreateContext(externalTargetRegistry);
        var clock = new ManualTimerTimeProvider(InitialUtc);
        var registry = new AgentChatContextRegistry(clock);
        var agent = CreateAgent();
        var projectId = Guid.NewGuid();
        string BuildSelectedRoot(int index) => Path.Combine(
            environment.RootPath,
            "external-target-authority-tests",
            $"selected-{index:D2}");
        var selectedNodes = Enumerable.Range(
                0,
                AgentChatPositionLimits.MaximumSelectedEntities + 1)
            .Select(index =>
            {
                var selectedRoot = BuildSelectedRoot(index);
                Directory.CreateDirectory(selectedRoot);
                return CreateNode(
                    $"selected-{index:D2}",
                    $"Selected {index:D2}",
                    objectType: ProjectObjectType.ProjectBlock,
                    objectSubtype: "delivery",
                    metadataJson: ProjectObjectMetadataSerializer.Serialize(
                        new ProjectObjectMetadataEnvelope
                        {
                            ProjectBlock = new ProjectBlockMetadata
                            {
                                OutputRoot = selectedRoot
                            }
                        }));
            })
            .ToArray();
        var surface = CreateSurface(projectId, "Capped selection", selectedNodes);
        context.Services.AddLogging();
        context.Services.AddSingleton<IAgentChatContextRegistry>(registry);
        context.Services.AddSingleton<IAgentChatExecutionNotificationHub>(
            new RecordingNotificationHub());
        context.Services.AddSingleton<IAgentReferenceDataProvider>(
            new StubAgentReferenceDataProvider(agent));
        context.Services.AddSingleton<IAgentReferenceDataCacheInvalidator>(
            new RecordingReferenceDataCacheInvalidator());
        context.Services.AddSingleton<IDatabaseRuntimeState>(
            new DatabaseRuntimeState(new DatabaseSwitchNotificationService()));
        context.Services.AddSingleton<TimeProvider>(clock);

        var cut = context.Render<ProjectStructureAgentChatContextProvider>(parameters => parameters
            .Add(component => component.ProjectId, projectId)
            .Add(component => component.ProjectName, "Capped selection")
            .Add(component => component.Surface, surface)
            .Add(component => component.SelectedNodes, selectedNodes)
            .Add(component => component.ContextAccessState, AgentChatContextAccessState.Ready));

        cut.WaitForAssertion(() =>
        {
            var snapshot = Assert.IsType<AgentChatContextSnapshot>(registry.Capture());
            var accessEnvelope = Assert.Single(snapshot.Attachments, attachment =>
                attachment.Kind.Value ==
                AgentChatExternalTargetAccessAttachmentFactory.AttachmentKindValue);
            Assert.True(accessEnvelope.TryGetAttachment<
                AgentChatExternalTargetAccessAttachment>(out var access));
            Assert.Equal(
                AgentChatPositionLimits.MaximumSelectedEntities,
                access.ReadOnlyAliases.Length);
            Assert.True(externalTargetRegistry.TryCreateAlias(
                BuildSelectedRoot(AgentChatPositionLimits.MaximumSelectedEntities - 1),
                out var lastIncludedAlias));
            Assert.Contains(
                lastIncludedAlias,
                access.ReadOnlyAliases,
                ExternalTargetAliasCodec.EqualityComparer);
            Assert.True(externalTargetRegistry.TryCreateAlias(
                BuildSelectedRoot(AgentChatPositionLimits.MaximumSelectedEntities),
                out var firstExcludedAlias));
            Assert.DoesNotContain(
                firstExcludedAlias,
                access.ReadOnlyAliases,
                ExternalTargetAliasCodec.EqualityComparer);
        });
    }

    [Fact]
    public void Provider_without_a_held_structure_surface_publishes_no_usable_snapshot()
    {
        using var context = CreateContext();
        var registry = new AgentChatContextRegistry(TimeProvider.System);
        var agent = CreateAgent();
        context.Services.AddLogging();
        context.Services.AddSingleton<IAgentChatContextRegistry>(registry);
        context.Services.AddSingleton<IAgentChatExecutionNotificationHub>(
            new RecordingNotificationHub());
        context.Services.AddSingleton<IAgentReferenceDataProvider>(
            new StubAgentReferenceDataProvider(agent));
        context.Services.AddSingleton<IAgentReferenceDataCacheInvalidator>(
            new RecordingReferenceDataCacheInvalidator());
        context.Services.AddSingleton<IDatabaseRuntimeState>(
            new DatabaseRuntimeState(new DatabaseSwitchNotificationService()));
        context.Services.AddSingleton(TimeProvider.System);

        context.Render<ProjectStructureAgentChatContextProvider>(parameters => parameters
            .Add(component => component.ProjectId, Guid.NewGuid())
            .Add(component => component.ProjectName, "Loading project")
            .Add(component => component.ContextAccessState, AgentChatContextAccessState.Ready));

        var snapshot = Assert.IsType<AgentChatContextSnapshot>(registry.Capture());
        Assert.Equal(AgentChatContextAccessState.Loading, snapshot.Scope.AccessState);
        Assert.Empty(snapshot.Attachments);
        Assert.Throws<AgentChatContextUnavailableException>(() =>
            AgentChatContextContributionComposer.Compose(snapshot, agent.Id));
    }

    [Fact]
    public void Provider_replaces_scope_fragments_and_snapshot_as_one_atomic_publication()
    {
        using var context = CreateContext();
        var registry = new AgentChatContextRegistry(TimeProvider.System);
        var agent = CreateAgent();
        var projectId = Guid.NewGuid();
        var root = CreateNode("project:root", "Root");
        var oldNode = CreateNode("node:selected", "Old selection") with
        {
            ParentId = root.Id,
            Status = "Draft"
        };
        var newNode = oldNode with
        {
            Title = "New selection",
            Status = "Ready"
        };
        context.Services.AddLogging();
        context.Services.AddSingleton<IAgentChatContextRegistry>(registry);
        context.Services.AddSingleton<IAgentChatExecutionNotificationHub>(
            new RecordingNotificationHub());
        context.Services.AddSingleton<IAgentReferenceDataProvider>(
            new StubAgentReferenceDataProvider(agent));
        context.Services.AddSingleton<IAgentReferenceDataCacheInvalidator>(
            new RecordingReferenceDataCacheInvalidator());
        context.Services.AddSingleton<IDatabaseRuntimeState>(
            new DatabaseRuntimeState(new DatabaseSwitchNotificationService()));
        context.Services.AddSingleton(TimeProvider.System);

        var cut = context.Render<ProjectStructureAgentChatContextProvider>(parameters => parameters
            .Add(component => component.ProjectId, projectId)
            .Add(component => component.ProjectName, "Old project")
            .Add(component => component.Surface, CreateSurface(
                projectId,
                "Old project",
                [root, oldNode]))
            .Add(component => component.SelectedNodes, new[] { oldNode }));
        var initialSnapshot = Assert.IsType<AgentChatContextSnapshot>(registry.Capture());
        var observations = new List<string>();
        registry.Changed += HandleChanged;
        try
        {
            cut.Render(parameters => parameters
                .Add(component => component.ProjectId, projectId)
                .Add(component => component.ProjectName, "New project")
                .Add(component => component.Surface, CreateSurface(
                    projectId,
                    "New project",
                    [root, newNode]))
                .Add(component => component.SelectedNodes, new[] { newNode }));
        }
        finally
        {
            registry.Changed -= HandleChanged;
        }

        var finalSnapshot = Assert.IsType<AgentChatContextSnapshot>(registry.Capture());
        Assert.True(finalSnapshot.Version > initialSnapshot.Version);
        Assert.NotEmpty(observations);
        Assert.Equal("New project|New selection|Ready", observations[^1]);

        void HandleChanged(object? sender, EventArgs eventArgs)
        {
            var snapshot = Assert.IsType<AgentChatContextSnapshot>(registry.Capture());
            var envelope = Assert.Single(snapshot.Attachments);
            Assert.True(
                envelope.TryGetAttachment<ProjectStructureInvocationSnapshot>(
                    out var invocationSnapshot));
            var selectedNode = Assert.Single(
                invocationSnapshot.Nodes,
                node => node.Id == "node:selected");
            var selectionFragment = FindFragment(
                snapshot,
                ProjectStructureAgentChatContextBuilder.SelectionContributorId);
            Assert.Contains(invocationSnapshot.ProjectName, snapshot.Scope.DisplayName, StringComparison.Ordinal);
            Assert.Contains(selectedNode.Title, selectionFragment.Content, StringComparison.Ordinal);
            Assert.Contains($"status: {selectedNode.Status}", selectionFragment.Content, StringComparison.Ordinal);
            observations.Add(
                $"{invocationSnapshot.ProjectName}|{selectedNode.Title}|{selectedNode.Status}");
        }
    }

    private static void AssertProjectSource(
        AgentChatContextSnapshot snapshot,
        Guid projectId)
    {
        Assert.Equal(
            ProjectStructureAgentChatContextBuilder.SourceKind,
            snapshot.Scope.Source.Kind.Value);
        Assert.Equal(projectId.ToString("D"), snapshot.Scope.Source.Id.Value);
    }

    private static void AssertContributors(
        AgentChatContextSnapshot snapshot,
        bool expectGanttObservation = false)
    {
        if (expectGanttObservation)
        {
            Assert.Collection(
                snapshot.Fragments,
                fragment => Assert.Equal(
                    ProjectStructureAgentChatContextBuilder.BaseContributorId,
                    fragment.ContributorId.Value),
                fragment => Assert.Equal(
                    ProjectStructureAgentChatContextBuilder.ViewContributorId,
                    fragment.ContributorId.Value),
                fragment => Assert.Equal(
                    CanDoItAll.Modules.Workbench.AgentContext.ProjectStructureGanttObservationContributor.ContributorId,
                    fragment.ContributorId.Value),
                fragment => Assert.Equal(
                    ProjectStructureAgentChatContextBuilder.SelectionContributorId,
                    fragment.ContributorId.Value));
            return;
        }

        Assert.Collection(
            snapshot.Fragments,
            fragment => Assert.Equal(
                ProjectStructureAgentChatContextBuilder.BaseContributorId,
                fragment.ContributorId.Value),
            fragment => Assert.Equal(
                ProjectStructureAgentChatContextBuilder.ViewContributorId,
                fragment.ContributorId.Value),
            fragment => Assert.Equal(
                ProjectStructureAgentChatContextBuilder.SelectionContributorId,
                fragment.ContributorId.Value));
    }

    private static AgentChatContextFragment FindFragment(
        AgentChatContextSnapshot snapshot,
        string contributorId)
    {
        return Assert.Single(snapshot.Fragments, fragment =>
            string.Equals(
                fragment.ContributorId.Value,
                contributorId,
                StringComparison.Ordinal));
    }

    [Fact]
    public void Gantt_view_publishes_explicit_loading_facts_when_observation_is_missing()
    {
        using var context = CreateContext();
        var registry = new AgentChatContextRegistry(TimeProvider.System);
        var agent = CreateAgent();
        var projectId = Guid.NewGuid();
        var surface = CreateSurface(projectId, "Delivery project");
        RegisterProviderServices(context, registry, agent);

        var cut = context.Render<ProjectStructureAgentChatContextProvider>(parameters => parameters
            .Add(component => component.ProjectId, projectId)
            .Add(component => component.ProjectName, "Delivery project")
            .Add(component => component.Surface, surface)
            .Add(component => component.ActiveView, ProjectStructureAgentChatView.Gantt)
            .Add(component => component.ContextAccessState, AgentChatContextAccessState.Ready));

        cut.WaitForAssertion(() =>
        {
            var snapshot = Assert.IsType<AgentChatContextSnapshot>(registry.Capture());
            var ganttFragment = Assert.Single(snapshot.Fragments, fragment =>
                fragment.ContributorId == new AgentChatContextContributorId(
                    CanDoItAll.Modules.Workbench.AgentContext.ProjectStructureGanttObservationContributor.ContributorId));
            Assert.Contains("loading/partial", ganttFragment.Content, StringComparison.Ordinal);
            Assert.Contains("do not treat earlier Canvas or Gantt facts as current", ganttFragment.Content, StringComparison.Ordinal);
            Assert.DoesNotContain(
                snapshot.Attachments,
                attachment => attachment.Kind == new AgentChatContextAttachmentKind(
                    CanDoItAll.Modules.Workbench.AgentContext.ProjectStructureGanttObservationContributor.AttachmentKind));
        });
    }

    [Fact]
    public void Gantt_view_publishes_bounded_projection_facts_and_typed_attachment()
    {
        using var context = CreateContext();
        var registry = new AgentChatContextRegistry(TimeProvider.System);
        var agent = CreateAgent();
        var projectId = Guid.NewGuid();
        var surface = CreateSurface(projectId, "Delivery project");
        RegisterProviderServices(context, registry, agent);
        var admission = Assert.IsType<ProjectWriteAdmission>(surface.ExpectedProjectAdmission);
        var observation = new CanDoItAll.Modules.Workbench.AgentContext.ProjectStructureGanttObservation(
            projectId,
            CanDoItAll.Modules.Workbench.AgentContext.ProjectStructureGanttObservationCompleteness.Ready,
            taskCount: 7,
            dependencyCount: 4,
            unscheduledTaskCount: 2,
            warningCount: 1,
            errorCount: 0,
            projectedStartUtc: new DateTimeOffset(2026, 8, 1, 0, 0, 0, TimeSpan.Zero),
            projectedEndUtc: new DateTimeOffset(2026, 9, 15, 0, 0, 0, TimeSpan.Zero),
            topIssueSummaries: ["Warning/ScheduleSynthesized: A schedule was synthesized."],
            rowOrderFingerprint: "row-order-1",
            selectedTaskNodeId: null,
            capturedAtUtc: DateTimeOffset.UtcNow,
            observedProjectLifetime: new(admission.DatabaseProfileId, admission.ProjectId, admission.LifetimeId));

        var cut = context.Render<ProjectStructureAgentChatContextProvider>(parameters => parameters
            .Add(component => component.ProjectId, projectId)
            .Add(component => component.ProjectName, "Delivery project")
            .Add(component => component.Surface, surface)
            .Add(component => component.ActiveView, ProjectStructureAgentChatView.Gantt)
            .Add(component => component.GanttObservation, observation)
            .Add(component => component.ContextAccessState, AgentChatContextAccessState.Ready));

        cut.WaitForAssertion(() =>
        {
            var snapshot = Assert.IsType<AgentChatContextSnapshot>(registry.Capture());
            var ganttFragment = Assert.Single(snapshot.Fragments, fragment =>
                fragment.ContributorId == new AgentChatContextContributorId(
                    CanDoItAll.Modules.Workbench.AgentContext.ProjectStructureGanttObservationContributor.ContributorId));
            Assert.Contains("7 tasks", ganttFragment.Content, StringComparison.Ordinal);
            Assert.Contains("4 dependencies", ganttFragment.Content, StringComparison.Ordinal);
            Assert.Contains("2 without canonical schedules", ganttFragment.Content, StringComparison.Ordinal);
            Assert.Contains("2026-08-01 .. 2026-09-15", ganttFragment.Content, StringComparison.Ordinal);
            Assert.Contains("ScheduleSynthesized", ganttFragment.Content, StringComparison.Ordinal);

            var ganttAttachment = Assert.Single(snapshot.Attachments, attachment =>
                attachment.Kind == new AgentChatContextAttachmentKind(
                    CanDoItAll.Modules.Workbench.AgentContext.ProjectStructureGanttObservationContributor.AttachmentKind));
            Assert.True(ganttAttachment.TryGetAttachment<
                CanDoItAll.Modules.Workbench.AgentContext.ProjectStructureGanttObservationAttachment>(out var payload));
            Assert.Equal(7, payload.Observation.TaskCount);
            Assert.Equal(observation.ContentFingerprint, ganttAttachment.ContentFingerprint.Value);
            var generation = ganttAttachment.DatabaseProfileGeneration;
            var now = ganttAttachment.CapturedAtUtc;
            var warning = Assert.Single(ProjectStructureGanttScheduleSummary.WithDisplayWarning(
                [], projectId, admission, [ganttAttachment], generation, now));
            Assert.Contains("2026-08-01T00:00:00Z .. 2026-09-15T00:00:00Z (1080 h)", warning, StringComparison.Ordinal);
            Assert.Contains("Displayed tasks: 7, dependencies: 4", warning, StringComparison.Ordinal);
            var replacement = new ProjectWriteAdmission(admission.DatabaseProfileId, projectId, Guid.NewGuid());
            Assert.Empty(ProjectStructureGanttScheduleSummary.WithDisplayWarning(
                [], projectId, replacement, [ganttAttachment], generation, now));
            Assert.Empty(ProjectStructureGanttScheduleSummary.WithDisplayWarning(
                [], projectId, admission, [ganttAttachment], generation, now.AddDays(1)));
        });
    }

    [Fact]
    public void Canvas_view_does_not_publish_gantt_observation_contributor()
    {
        using var context = CreateContext();
        var registry = new AgentChatContextRegistry(TimeProvider.System);
        var agent = CreateAgent();
        var projectId = Guid.NewGuid();
        var surface = CreateSurface(projectId, "Delivery project");
        RegisterProviderServices(context, registry, agent);

        var cut = context.Render<ProjectStructureAgentChatContextProvider>(parameters => parameters
            .Add(component => component.ProjectId, projectId)
            .Add(component => component.ProjectName, "Delivery project")
            .Add(component => component.Surface, surface)
            .Add(component => component.ActiveView, ProjectStructureAgentChatView.Canvas)
            .Add(component => component.ContextAccessState, AgentChatContextAccessState.Ready));

        cut.WaitForAssertion(() =>
        {
            var snapshot = Assert.IsType<AgentChatContextSnapshot>(registry.Capture());
            Assert.DoesNotContain(
                snapshot.Fragments,
                fragment => fragment.ContributorId == new AgentChatContextContributorId(
                    CanDoItAll.Modules.Workbench.AgentContext.ProjectStructureGanttObservationContributor.ContributorId));
        });
    }

    private static void RegisterProviderServices(
        BunitContext context,
        AgentChatContextRegistry registry,
        AgentDefinition agent)
    {
        context.Services.AddLogging();
        context.Services.AddSingleton<IAgentChatContextRegistry>(registry);
        context.Services.AddSingleton<IAgentChatExecutionNotificationHub>(new RecordingNotificationHub());
        context.Services.AddSingleton<IAgentReferenceDataProvider>(new StubAgentReferenceDataProvider(agent));
        context.Services.AddSingleton<IAgentReferenceDataCacheInvalidator>(new RecordingReferenceDataCacheInvalidator());
        context.Services.AddSingleton<IDatabaseRuntimeState>(
            new DatabaseRuntimeState(new DatabaseSwitchNotificationService()));
        context.Services.AddSingleton(TimeProvider.System);
    }

    [Fact]
    public void Provider_stands_down_when_a_newer_provider_supersedes_its_scope()
    {
        // The registry keeps one active scope and the last publisher wins. bUnit can leave an earlier page tree alive
        // while its replacement renders (the Stable run recorded the disposed provider's after-render throwing on an
        // inactive scope); the superseded provider must neither throw nor overwrite the newer publication.
        using var context = CreateContext();
        var registry = new AgentChatContextRegistry(TimeProvider.System);
        var agent = CreateAgent();
        var firstProjectId = Guid.NewGuid();
        var secondProjectId = Guid.NewGuid();
        RegisterProviderServices(context, registry, new RecordingNotificationHub(), agent);

        var first = context.Render<ProjectStructureAgentChatContextProvider>(parameters => parameters
            .Add(component => component.ProjectId, firstProjectId)
            .Add(component => component.ProjectName, "First project")
            .Add(component => component.Surface, CreateSurface(firstProjectId, "First project", [CreateNode("project:root", "Root")]))
            .Add(component => component.ContextAccessState, AgentChatContextAccessState.Ready));
        first.WaitForAssertion(() => Assert.Equal(
            AgentChatContextAccessState.Ready,
            Assert.IsType<AgentChatContextSnapshot>(registry.Capture()).Scope.AccessState));
        var firstScopeId = Assert.IsType<AgentChatContextSnapshot>(registry.Capture()).Scope.Id;

        var second = context.Render<ProjectStructureAgentChatContextProvider>(parameters => parameters
            .Add(component => component.ProjectId, secondProjectId)
            .Add(component => component.ProjectName, "Second project")
            .Add(component => component.Surface, CreateSurface(secondProjectId, "Second project", [CreateNode("project:root", "Root")]))
            .Add(component => component.ContextAccessState, AgentChatContextAccessState.Ready));
        second.WaitForAssertion(() => Assert.Equal(
            AgentChatContextAccessState.Ready,
            Assert.IsType<AgentChatContextSnapshot>(registry.Capture()).Scope.AccessState));
        var secondScopeId = Assert.IsType<AgentChatContextSnapshot>(registry.Capture()).Scope.Id;
        Assert.NotEqual(firstScopeId, secondScopeId);

        // A new selection re-renders the superseded provider: parameters set, publication, after-render.
        var selectedNode = CreateNode("custom:note", "Selected note", parentId: "project:root");
        first.Render(parameters => parameters
            .Add(component => component.ProjectId, firstProjectId)
            .Add(component => component.ProjectName, "First project")
            .Add(component => component.Surface, CreateSurface(firstProjectId, "First project", [CreateNode("project:root", "Root"), selectedNode]))
            .Add(component => component.SelectedNodes, [selectedNode])
            .Add(component => component.ContextAccessState, AgentChatContextAccessState.Ready));

        var snapshot = Assert.IsType<AgentChatContextSnapshot>(registry.Capture());
        Assert.Equal(secondScopeId, snapshot.Scope.Id);
        Assert.Contains("Second project", snapshot.Scope.DisplayName, StringComparison.Ordinal);

        first.Instance.Dispose();
        Assert.Equal(secondScopeId, Assert.IsType<AgentChatContextSnapshot>(registry.Capture()).Scope.Id);
    }

    [Fact]
    public async Task Provider_dispatches_an_execution_notification_only_to_the_scope_that_admitted_it()
    {
        using var context = CreateContext();
        var registry = new AgentChatContextRegistry(TimeProvider.System);
        var hub = new ControllableNotificationHub();
        var agent = CreateAgent();
        var alphaProjectId = Guid.NewGuid();
        var betaProjectId = Guid.NewGuid();
        var refreshed = new List<AgentChatExecutionCompleted>();
        var refreshRequested = EventCallback.Factory.Create<AgentChatExecutionCompleted>(
            this,
            notification => refreshed.Add(notification));
        RegisterProviderServices(context, registry, hub, agent);

        var cut = context.Render<ProjectStructureAgentChatContextProvider>(parameters => parameters
            .Add(component => component.ProjectId, alphaProjectId)
            .Add(component => component.ProjectName, "Alpha")
            .Add(component => component.Surface, CreateSurface(alphaProjectId, "Alpha"))
            .Add(component => component.ContextAccessState, AgentChatContextAccessState.Ready)
            .Add(component => component.RefreshRequested, refreshRequested));
        cut.WaitForAssertion(() => Assert.Equal(
            AgentChatContextAccessState.Ready,
            Assert.IsType<AgentChatContextSnapshot>(registry.Capture()).Scope.AccessState));
        var alphaScopeId = Assert.IsType<AgentChatContextSnapshot>(registry.Capture()).Scope.Id;
        var alphaSource = Assert.Single(hub.Sources);

        // Admitted for Alpha while the renderer is busy, then the page switches to Beta before the queued refresh runs.
        var staleForBeta = await AdmitWhileRendererIsBusyAsync(cut, hub, CreateNotification(alphaScopeId, alphaSource, agent.Id), async () =>
            await cut.Instance.SetParametersAsync(CreateParameters(betaProjectId, "Beta", refreshRequested)));
        await staleForBeta;
        Assert.Empty(refreshed);
        var betaScopeId = Assert.IsType<AgentChatContextSnapshot>(registry.Capture()).Scope.Id;
        var betaSource = Assert.Single(hub.Sources);
        Assert.NotEqual(alphaSource, betaSource);

        // Admitted for Beta, then Beta is re-activated as Alpha and back to Beta (a new scope for the same project id).
        var staleForReactivatedBeta = await AdmitWhileRendererIsBusyAsync(cut, hub, CreateNotification(betaScopeId, betaSource, agent.Id), async () =>
        {
            await cut.Instance.SetParametersAsync(CreateParameters(alphaProjectId, "Alpha", refreshRequested));
            await cut.Instance.SetParametersAsync(CreateParameters(betaProjectId, "Beta", refreshRequested));
        });
        await staleForReactivatedBeta;
        Assert.Empty(refreshed);
        var reactivatedBetaScopeId = Assert.IsType<AgentChatContextSnapshot>(registry.Capture()).Scope.Id;
        Assert.NotEqual(betaScopeId, reactivatedBetaScopeId);

        // A notification for the current scope still refreshes the same target exactly once.
        var current = CreateNotification(reactivatedBetaScopeId, Assert.Single(hub.Sources), agent.Id);
        await hub.Publish(current);
        cut.WaitForAssertion(() => Assert.Same(current, Assert.Single(refreshed)));

        // Admitted, then disposed before dispatch.
        var staleAfterDisposal = await AdmitWhileRendererIsBusyAsync(cut, hub, CreateNotification(reactivatedBetaScopeId, current.Source, agent.Id), () =>
        {
            cut.Instance.Dispose();
            return Task.CompletedTask;
        });
        await staleAfterDisposal;
        Assert.Single(refreshed);
        Assert.Empty(hub.Sources);
    }

    private static void RegisterProviderServices(
        BunitContext context,
        AgentChatContextRegistry registry,
        IAgentChatExecutionNotificationHub hub,
        AgentDefinition agent)
    {
        context.Services.AddLogging();
        context.Services.AddSingleton<IAgentChatContextRegistry>(registry);
        context.Services.AddSingleton(hub);
        context.Services.AddSingleton<IAgentReferenceDataProvider>(new StubAgentReferenceDataProvider(agent));
        context.Services.AddSingleton<IAgentReferenceDataCacheInvalidator>(new RecordingReferenceDataCacheInvalidator());
        context.Services.AddSingleton<IDatabaseRuntimeState>(new DatabaseRuntimeState(new DatabaseSwitchNotificationService()));
        context.Services.AddSingleton(TimeProvider.System);
    }

    private ParameterView CreateParameters(
        Guid projectId,
        string projectName,
        EventCallback<AgentChatExecutionCompleted> refreshRequested)
        => ParameterView.FromDictionary(new Dictionary<string, object?>
        {
            [nameof(ProjectStructureAgentChatContextProvider.ProjectId)] = projectId,
            [nameof(ProjectStructureAgentChatContextProvider.ProjectName)] = projectName,
            [nameof(ProjectStructureAgentChatContextProvider.Surface)] = CreateSurface(projectId, projectName),
            [nameof(ProjectStructureAgentChatContextProvider.ContextAccessState)] = AgentChatContextAccessState.Ready,
            [nameof(ProjectStructureAgentChatContextProvider.RefreshRequested)] = refreshRequested
        });

    private static AgentChatExecutionCompleted CreateNotification(
        AgentChatContextScopeId scopeId,
        AgentChatContextSource source,
        Guid agentId)
        => new(scopeId, source, agentId, Guid.NewGuid(), Guid.NewGuid(), DateTimeOffset.UtcNow);

    // Holds the renderer busy with one work item: the notification is admitted from another thread, so the provider
    // queues its refresh behind that work item, and the work item then changes the provider's lifetime before the
    // queued refresh can run. Returns the queued dispatch so the test can await its completion deterministically.
    private static async Task<Task> AdmitWhileRendererIsBusyAsync(
        IRenderedComponent<ProjectStructureAgentChatContextProvider> cut,
        ControllableNotificationHub hub,
        AgentChatExecutionCompleted notification,
        Func<Task> changeLifetimeOnRenderer)
    {
        Task dispatch = Task.CompletedTask;
        await cut.InvokeAsync(async () =>
        {
            var admission = Task.Factory.StartNew(
                () => hub.Publish(notification),
                CancellationToken.None,
                TaskCreationOptions.LongRunning,
                TaskScheduler.Default);
            dispatch = admission.GetAwaiter().GetResult();
            await changeLifetimeOnRenderer();
        });
        return dispatch;
    }

    private static AgentDefinition CreateAgent()
    {
        var timestamp = DateTimeOffset.UtcNow;
        var configurationJson = AgentProjectStructureAccessMetadata.Write(
            null,
            new AgentProjectStructureAccessSettings
            {
                CanRead = true,
                AllowAllProjects = true
            });
        return new AgentDefinition(
            Guid.NewGuid(),
            "Project assistant",
            "Assistant",
            "Project structure test agent",
            "Help with the selected project.",
            AgentLifecycleStatus.Active,
            ProviderProfileId: null,
            "test-model",
            AgentWorkloadKind.General,
            AgentChatHistoryMode.FrameworkManaged,
            Temperature: 0.2,
            RequirePerServiceCallChatHistoryPersistence: false,
            EnableBackgroundResponses: false,
            configurationJson,
            IsTemplate: false,
            TemplateKey: string.Empty,
            AgentPermissionsPolicy.Default,
            Capabilities: [],
            Tags: [],
            CreatedAtUtc: timestamp,
            UpdatedAtUtc: timestamp);
    }

    private ProjectStructureSurface CreateSurface(
        Guid projectId,
        string projectName,
        IReadOnlyList<ProjectStructureNode>? nodes = null,
        IReadOnlyList<ProjectStructureLink>? links = null) {
        if (!projectAdmissions.TryGetValue(projectId, out var admission)) {
            admission = new(databaseProfileId, projectId, Guid.NewGuid());
            projectAdmissions.Add(projectId, admission);
        }
        return new ProjectStructureSurface(
            projectId,
            projectName,
            nodes ?? [],
            links ?? [],
            null) { ExpectedProjectAdmission = admission };
    }

    private static ProjectStructureNode CreateNode(
        string id,
        string title,
        string? parentId = null,
        ProjectObjectType objectType = ProjectObjectType.Note,
        string objectSubtype = "note",
        string notes = "",
        string metadataJson = "{}")
    {
        return new ProjectStructureNode(
            id,
            parentId,
            objectType,
            objectSubtype,
            title,
            string.Empty,
            "Draft",
            notes,
            string.Empty,
            string.Empty,
            null,
            string.Empty,
            string.Empty,
            string.Empty,
            0,
            0,
            new ProjectObjectVisualProfile("pill", "#64748b", "NT", "Note"),
            [],
            string.Empty,
            0,
            string.Empty,
            string.Empty,
            string.Empty,
            [],
            0,
            MetadataJson: metadataJson);
    }

    private sealed class StubAgentReferenceDataProvider(
        AgentDefinition agent) : IAgentReferenceDataProvider
    {
        public Task<AgentReferenceDataSnapshot> GetAsync(
            AgentReferenceDataRequest request,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(new AgentReferenceDataSnapshot(
                AgentReferenceDataSections.Agents,
                [agent],
                [],
                new Dictionary<Guid, ProviderProfile>(),
                DateTimeOffset.UtcNow,
                TimeSpan.Zero));
        }
    }

    private sealed class ControllableAgentReferenceDataProvider(
        AgentDefinition agent) : IAgentReferenceDataProvider
    {
        private readonly AgentReferenceDataSnapshot snapshot = new(
            AgentReferenceDataSections.Agents,
            [agent],
            [],
            new Dictionary<Guid, ProviderProfile>(),
            DateTimeOffset.UtcNow,
            TimeSpan.Zero);
        private TaskCompletionSource<AgentReferenceDataSnapshot>? pendingReload;
        private int callCount;

        public bool HasPendingReload => Volatile.Read(ref pendingReload) is not null;

        public Task<AgentReferenceDataSnapshot> GetAsync(
            AgentReferenceDataRequest request,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Interlocked.Increment(ref callCount) == 1)
            {
                return Task.FromResult(snapshot);
            }

            var completion = new TaskCompletionSource<AgentReferenceDataSnapshot>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            Volatile.Write(ref pendingReload, completion);
            return completion.Task.WaitAsync(cancellationToken);
        }

        public void FailReload(Exception exception)
        {
            var completion = Interlocked.Exchange(ref pendingReload, null);
            Assert.NotNull(completion);
            completion.SetException(exception);
        }
    }

    private sealed class RecordingReferenceDataCacheInvalidator : IAgentReferenceDataCacheInvalidator
    {
        private EventHandler? invalidated;

        public event EventHandler? Invalidated
        {
            add => invalidated += value;
            remove => invalidated -= value;
        }

        public int SubscriptionCount => invalidated?.GetInvocationList().Length ?? 0;

        public void Invalidate()
            => invalidated?.Invoke(this, EventArgs.Empty);
    }

    private sealed class ControllableNotificationHub : IAgentChatExecutionNotificationHub
    {
        private readonly object gate = new();
        private readonly Dictionary<Guid, (AgentChatContextSource Source, Func<AgentChatExecutionCompleted, Task> Handler)> subscriptions = [];

        public IReadOnlyCollection<AgentChatContextSource> Sources
        {
            get
            {
                lock (gate)
                {
                    return subscriptions.Values.Select(item => item.Source).ToArray();
                }
            }
        }

        public IAgentChatExecutionNotificationSubscription Subscribe(
            AgentChatContextSource source,
            Func<AgentChatExecutionCompleted, Task> handler)
        {
            var id = Guid.NewGuid();
            lock (gate)
            {
                subscriptions.Add(id, (source, handler));
            }

            return new Subscription(this, id, source);
        }

        public Task PublishAsync(
            AgentChatExecutionCompleted notification,
            CancellationToken cancellationToken = default)
            => Publish(notification);

        // Invokes the matching handlers on the calling thread and returns their dispatch.
        public Task Publish(AgentChatExecutionCompleted notification)
        {
            Func<AgentChatExecutionCompleted, Task>[] handlers;
            lock (gate)
            {
                handlers = subscriptions.Values
                    .Where(item => item.Source == notification.Source)
                    .Select(item => item.Handler)
                    .ToArray();
            }

            return Task.WhenAll(handlers.Select(handler => handler(notification)));
        }

        private void Unsubscribe(Guid id)
        {
            lock (gate)
            {
                subscriptions.Remove(id);
            }
        }

        private sealed class Subscription(
            ControllableNotificationHub owner,
            Guid id,
            AgentChatContextSource source) : IAgentChatExecutionNotificationSubscription
        {
            private ControllableNotificationHub? owner = owner;

            public AgentChatContextSource Source { get; } = source;

            public void Dispose()
            {
                Interlocked.Exchange(ref owner, null)?.Unsubscribe(id);
            }
        }
    }

    private sealed class RecordingNotificationHub : IAgentChatExecutionNotificationHub
    {
        private readonly Dictionary<Guid, AgentChatContextSource> subscriptions = [];

        public IReadOnlyCollection<AgentChatContextSource> ActiveSources
            => subscriptions.Values.ToArray();

        public IAgentChatExecutionNotificationSubscription Subscribe(
            AgentChatContextSource source,
            Func<AgentChatExecutionCompleted, Task> handler)
        {
            var id = Guid.NewGuid();
            subscriptions.Add(id, source);
            return new Subscription(this, id, source);
        }

        public Task PublishAsync(
            AgentChatExecutionCompleted notification,
            CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        private sealed class Subscription(
            RecordingNotificationHub owner,
            Guid id,
            AgentChatContextSource source) : IAgentChatExecutionNotificationSubscription
        {
            private RecordingNotificationHub? owner = owner;

            public AgentChatContextSource Source { get; } = source;

            public void Dispose()
            {
                var currentOwner = Interlocked.Exchange(ref owner, null);
                currentOwner?.subscriptions.Remove(id);
            }
        }
    }

    private sealed class ManualTimerTimeProvider(
        DateTimeOffset initialUtc) : TimeProvider
    {
        private readonly object sync = new();
        private readonly List<ManualTimer> timers = [];
        private DateTimeOffset utcNow = initialUtc;

        public int PendingTimerCount
        {
            get
            {
                lock (sync)
                {
                    return timers.Count;
                }
            }
        }

        public override DateTimeOffset GetUtcNow()
        {
            lock (sync)
            {
                return utcNow;
            }
        }

        public override ITimer CreateTimer(
            TimerCallback callback,
            object? state,
            TimeSpan dueTime,
            TimeSpan period)
        {
            ArgumentNullException.ThrowIfNull(callback);

            var timer = new ManualTimer(this, callback, state);
            timer.Change(dueTime, period);
            return timer;
        }

        public void Advance(TimeSpan duration)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(
                duration,
                TimeSpan.Zero);

            ManualTimer[] dueTimers;
            lock (sync)
            {
                utcNow += duration;
                dueTimers = timers
                    .Where(timer => timer.IsDue(utcNow))
                    .ToArray();
                foreach (var timer in dueTimers)
                {
                    timer.MarkFired();
                    timers.Remove(timer);
                }
            }

            foreach (var timer in dueTimers)
            {
                timer.Invoke();
            }
        }

        private bool ChangeTimer(
            ManualTimer timer,
            TimeSpan dueTime,
            TimeSpan period)
        {
            if (dueTime < Timeout.InfiniteTimeSpan)
            {
                throw new ArgumentOutOfRangeException(nameof(dueTime));
            }

            if (period != Timeout.InfiniteTimeSpan)
            {
                throw new NotSupportedException(
                    "The context test time provider supports one-shot timers only.");
            }

            lock (sync)
            {
                if (timer.IsDisposed)
                {
                    return false;
                }

                timer.DueAtUtc = dueTime == Timeout.InfiniteTimeSpan
                    ? null
                    : utcNow + dueTime;
                if (!timers.Contains(timer))
                {
                    timers.Add(timer);
                }

                return true;
            }
        }

        private void DisposeTimer(ManualTimer timer)
        {
            lock (sync)
            {
                timer.MarkDisposed();
                timers.Remove(timer);
            }
        }

        private sealed class ManualTimer(
            ManualTimerTimeProvider owner,
            TimerCallback callback,
            object? state) : ITimer
        {
            private int isDisposed;

            public DateTimeOffset? DueAtUtc { get; set; }

            public bool IsDisposed
                => Volatile.Read(ref isDisposed) == 1;

            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                return owner.ChangeTimer(this, dueTime, period);
            }

            public void Dispose()
            {
                owner.DisposeTimer(this);
            }

            public ValueTask DisposeAsync()
            {
                Dispose();
                return ValueTask.CompletedTask;
            }

            public bool IsDue(DateTimeOffset nowUtc)
            {
                return !IsDisposed &&
                       DueAtUtc.HasValue &&
                       DueAtUtc.Value <= nowUtc;
            }

            public void MarkFired()
            {
                DueAtUtc = null;
            }

            public void MarkDisposed()
            {
                Interlocked.Exchange(ref isDisposed, 1);
                DueAtUtc = null;
            }

            public void Invoke()
            {
                if (!IsDisposed)
                {
                    callback(state);
                }
            }
        }
    }
}
