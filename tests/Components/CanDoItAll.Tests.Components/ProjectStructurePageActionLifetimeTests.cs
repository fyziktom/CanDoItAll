using System.Data.Common;
using System.Text.Json;
using AngleSharp.Dom;
using Bunit;
using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Providers;
using CanDoItAll.Components.CanvasLib;
using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.Projects.Pages;
using CanDoItAll.Modules.Security;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.Modules.Workbench.Pages;
using CanDoItAll.Modules.Workspace;
using CanDoItAll.SharedKernel;
using CanDoItAll.Workbench.Operators.UI.Secrets;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CanDoItAll.Tests.Components.ProjectStructure;

[Trait("Category", "HostPlatform")]
public sealed partial class ProjectStructurePageActionLifetimeTests {
    public enum SummaryAction { Status, Workbook, Gantt }

    [Theory]
    [InlineData(SummaryAction.Status)]
    [InlineData(SummaryAction.Workbook)]
    [InlineData(SummaryAction.Gantt)]
    public async Task Summary_actions_reject_the_recreated_project_and_reused_node(SummaryAction action) {
        await using var harness = await CreateHarnessAsync();
        var target = await CreateTargetAsync(harness, "Original summary");
        var cut = Render(harness, target.ProjectId);
        await ContextActionAsync(cut, target.Node.Id, "summary");
        await RecreateProjectAsync(harness, target);

        if (action == SummaryAction.Status) {
            await cut.InvokeAsync(() => cut.FindComponent<ProjectStructureSupportDialogs>().Instance
                .ChangeSummaryStatus.InvokeAsync((target.Node.Id, "Done")));
        } else {
            await Button(cut, action == SummaryAction.Workbook ? "Export XLSX" : "Export Gantt").ClickAsync(new MouseEventArgs());
        }

        var replacement = await Workbench(harness).GetStructureAsync(target.ProjectId);
        Assert.Equal("Open", Assert.Single(replacement.Nodes, node => node.Id == target.Node.Id).Status);
        Assert.DoesNotContain(replacement.Nodes, node => node.ObjectType == ProjectObjectType.File);
        cut.WaitForAssertion(() => Assert.Contains(target.Admission.LifetimeId.ToString("D"), cut.Markup, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Summary_export_keeps_its_original_parent_and_leaves_a_new_dialog_open(bool gantt) {
        var gate = new ContentWriteHold(afterCommit: true);
        await using var harness = await ComponentTestHarness.CreateAsync(services =>
            services.ConfigureDbContext<WorkbenchDbContext>(options => options.AddInterceptors(gate), ServiceLifetime.Singleton));
        var original = await CreateTargetAsync(harness, "First export");
        var next = await CreateTargetAsync(harness, "Second export");
        var cut = Render(harness, original.ProjectId);
        await ContextActionAsync(cut, original.Node.Id, "summary");
        gate.Project = original.ProjectId;
        gate.Armed = true;
        var pending = cut.InvokeAsync(() => Button(cut, gantt ? "Export Gantt" : "Export XLSX").ClickAsync(new MouseEventArgs()));
        try {
            await gate.Entered.Task.WaitAsync(TimeSpan.FromSeconds(20));
            await using (var database = await harness.Context.Services.GetRequiredService<IDbContextFactory<WorkbenchDbContext>>().CreateDbContextAsync()) {
                var committed = Assert.Single(await database.Set<ProjectObjectRecord>().AsNoTracking()
                    .Where(node => node.ProjectId == original.ProjectId && node.ObjectType == ProjectObjectType.File).ToListAsync());
                Assert.Equal(original.Node.Id, committed.ParentNodeKey);
            }
            Navigate(harness, cut, next.ProjectId);
            await ContextActionAsync(cut, next.Node.Id, "summary");
        } finally {
            gate.Release.TrySetResult();
        }
        await pending;

        var created = Assert.Single((await Workbench(harness).GetStructureAsync(original.ProjectId)).Nodes,
            node => node.ObjectType == ProjectObjectType.File);
        Assert.Equal(original.Node.Id, created.ParentId);
        Assert.Equal($"{original.Node.Title} {(gantt ? "gantt" : "progress workbook")}", created.Title);
        Assert.DoesNotContain((await Workbench(harness).GetStructureAsync(next.ProjectId)).Nodes, node => node.ObjectType == ProjectObjectType.File);
        cut.WaitForAssertion(() => Assert.Equal(next.Node.Title, cut.FindComponent<ProjectStructureSupportDialogs>().Instance.SummaryDialog!.RootTitle));
        AssertNavigation(harness, next.ProjectId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Canvas_capture_keeps_original_selection_and_denies_a_recreated_target(bool recreate) {
        await using var harness = await CreateHarnessAsync();
        var original = await CreateTargetAsync(harness, "Original image");
        var next = await CreateTargetAsync(harness, "New selection");
        harness.Context.JSInterop.Setup<bool>("CanDoItAll.canvasWorkbench.create", _ => true).SetResult(true);
        harness.Context.JSInterop.Setup<bool>("CanDoItAll.canvasWorkbench.update", _ => true).SetResult(true);
        var cut = Render(harness, original.ProjectId);
        await SelectAsync(cut, original.Node.Id);
        var captureEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var capture = harness.Context.JSInterop.Setup<string?>("CanDoItAll.canvasWorkbench.exportImageData", _ => {
            captureEntered.TrySetResult();
            return true;
        });
        var beforeCompletion = string.Empty;
        var pending = InvokeSelectionAsync(cut, new CanDoItAll.Workbench.Insights.UI.InsightsSelectionCommand.Inspector("export-image"));
        try {
            await captureEntered.Task.WaitAsync(TimeSpan.FromSeconds(20));
            await cut.InvokeAsync(() => Assert.Single(capture.Invocations));
            if (recreate) {
                await RecreateProjectAsync(harness, original);
            }
            Navigate(harness, cut, next.ProjectId);
            await SelectAsync(cut, next.Node.Id);
            beforeCompletion = await CaptureContentRowsAsync(harness, original.ProjectId);
        } finally {
            capture.SetResult("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO5+Rf0AAAAASUVORK5CYII=");
        }
        await pending;

        var images = (await Workbench(harness).GetStructureAsync(original.ProjectId)).Nodes.Where(node => node.ObjectType == ProjectObjectType.ImageAsset).ToList();
        Assert.Empty(images);
        Assert.Equal(beforeCompletion, await CaptureContentRowsAsync(harness, original.ProjectId));
        var outcome = Assert.Single(cut.Instance.AuthoringOutcomes);
        Assert.Equal(original.Admission, outcome.Project);
        Assert.Equal(original.Node.Id, outcome.SourceNodeId);
        Assert.Equal(ProjectStructureAuthoringResultKind.Rejected, outcome.Kind);
        Assert.Null(outcome.Node);
        Assert.DoesNotContain(harness.Context.Services.GetRequiredService<CanDoItAll.Components.BaseLib.NotificationService>().Messages,
            message => message.Summary.StartsWith("Structure", StringComparison.Ordinal));
        Assert.DoesNotContain((await Workbench(harness).GetStructureAsync(next.ProjectId)).Nodes, node => node.ObjectType == ProjectObjectType.ImageAsset);
        AssertNavigation(harness, next.ProjectId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Transcript_link_uses_original_admission_after_the_scaffold_commit(bool recreate) {
        var gate = new MutationGate();
        await using var harness = await CreateHarnessAsync(gate);
        var original = await CreateTargetAsync(harness, "Recording", ProjectObjectType.Recording);
        var next = await CreateTargetAsync(harness, "Next page");
        var cut = Render(harness, original.ProjectId);
        gate.Arm(original.ProjectId, ProjectObjectType.Transcript, afterCommit: true);
        Guid scaffoldRecordId = default;
        var beforeCompletion = string.Empty;
        var pending = ContextActionAsync(cut, original.Node.Id, "transcript:create");
        try {
            await gate.Entered.Task.WaitAsync(TimeSpan.FromSeconds(20));
            await using (var database = await harness.Context.Services.GetRequiredService<IDbContextFactory<WorkbenchDbContext>>().CreateDbContextAsync()) {
                var scaffold = Assert.Single(await database.Set<ProjectObjectRecord>().AsNoTracking()
                    .Where(node => node.ProjectId == original.ProjectId && node.ObjectType == ProjectObjectType.Transcript).ToListAsync());
                Assert.Equal(original.Node.Id, scaffold.ParentNodeKey);
                scaffoldRecordId = scaffold.Id;
                Assert.False(await database.Set<ProjectObjectLinkRecord>().AnyAsync(link =>
                    link.ProjectId == original.ProjectId && link.LinkKind == ProjectObjectLinkKind.DerivedFrom));
            }
            if (recreate) {
                await RecreateProjectAsync(harness, original).WaitAsync(TimeSpan.FromSeconds(20));
            }
            Navigate(harness, cut, next.ProjectId);
            beforeCompletion = await CaptureContentRowsAsync(harness, original.ProjectId);
        } finally {
            gate.Release.TrySetResult();
        }
        await pending.WaitAsync(TimeSpan.FromSeconds(20));

        var first = await Workbench(harness).GetStructureAsync(original.ProjectId);
        Assert.Equal(beforeCompletion, await CaptureContentRowsAsync(harness, original.ProjectId));
        Assert.DoesNotContain(first.Links, link => link.Kind == ProjectObjectLinkKind.DerivedFrom);
        var outcome = cut.Instance.AuthoringOutcomes.Last();
        Assert.Equal(original.Admission, outcome.Project);
        Assert.Equal(ProjectStructureAuthoringResultKind.PartialCommit, outcome.Kind);
        Assert.Equal(scaffoldRecordId, outcome.Node?.RecordId);
        Assert.Null(outcome.Link);
        Assert.All(cut.Instance.AuthoringOutcomes, receipt => {
            Assert.Equal(outcome.SubmissionId, receipt.SubmissionId);
            Assert.Equal(original.Admission, receipt.Project);
            Assert.Equal(scaffoldRecordId, receipt.Node?.RecordId);
        });
        if (recreate) {
            Assert.DoesNotContain(first.Nodes, node => node.ObjectType == ProjectObjectType.Transcript);
        } else {
            var transcript = Assert.Single(first.Nodes, node => node.ObjectType == ProjectObjectType.Transcript);
            Assert.Equal(original.Node.Id, transcript.ParentId);
        }
        Assert.DoesNotContain(harness.Context.Services.GetRequiredService<CanDoItAll.Components.BaseLib.NotificationService>().Messages,
            message => message.Summary.StartsWith("Structure", StringComparison.Ordinal));
        Assert.DoesNotContain((await Workbench(harness).GetStructureAsync(next.ProjectId)).Nodes, node => node.ObjectType == ProjectObjectType.Transcript);
        AssertNavigation(harness, next.ProjectId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Transcript_provider_result_keeps_original_action_and_lifetime(bool recreate) {
        var provider = new ProviderGate();
        await using var harness = await CreateHarnessAsync(provider: provider);
        var original = await CreateTargetAsync(harness, "Original transcript", ProjectObjectType.Transcript);
        var next = await CreateTargetAsync(harness, "Next transcript", ProjectObjectType.Transcript);
        var cut = Render(harness, original.ProjectId);
        await ContextActionAsync(cut, original.Node.Id, "transcript:summarize");
        var beforeCompletion = string.Empty;
        var pending = Button(cut, "Send request").ClickAsync(new MouseEventArgs());
        try {
            await provider.Entered.Task.WaitAsync(TimeSpan.FromSeconds(20));
            if (recreate) {
                await RecreateProjectAsync(harness, original);
            }
            Navigate(harness, cut, next.ProjectId);
            await ContextActionAsync(cut, next.Node.Id, "transcript:find-my-tasks");
            beforeCompletion = await CaptureContentRowsAsync(harness, original.ProjectId);
        } finally {
            provider.Release.TrySetResult();
        }
        await pending;

        Assert.Equal(1, provider.Calls);
        Assert.Contains(original.Node.Title, provider.Request!.Prompt, StringComparison.Ordinal);
        var stored = Assert.Single((await Workbench(harness).GetStructureAsync(original.ProjectId)).Nodes, node => node.Id == original.Node.Id);
        var metadata = ProjectObjectMetadataSerializer.Parse(stored.MetadataJson);
        Assert.Equal(beforeCompletion, await CaptureContentRowsAsync(harness, original.ProjectId));
        Assert.True(string.IsNullOrWhiteSpace(metadata.Transcript?.SummaryText));
        var outcome = Assert.Single(cut.Instance.AuthoringOutcomes);
        Assert.Equal(original.Admission, outcome.Project);
        Assert.Equal(ProjectStructureAuthoringResultKind.PartialCommit, outcome.Kind);
        Assert.Equal(ProjectStructureExternalEffectState.Completed, outcome.ExternalEffect);
        Assert.Equal("Original provider answer", outcome.TranscriptResponse?.OutputText);
        Assert.Null(outcome.Node);
        Assert.DoesNotContain(harness.Context.Services.GetRequiredService<CanDoItAll.Components.BaseLib.NotificationService>().Messages,
            message => message.Summary.StartsWith("Structure", StringComparison.Ordinal));
        var nextStored = Assert.Single((await Workbench(harness).GetStructureAsync(next.ProjectId)).Nodes, node => node.Id == next.Node.Id);
        Assert.True(string.IsNullOrWhiteSpace(ProjectObjectMetadataSerializer.Parse(nextStored.MetadataJson).Transcript?.SummaryText));
        cut.WaitForAssertion(() => Assert.Equal(ProjectLlmActionKind.FindMyTasks,
            cut.FindComponent<ProjectStructureSupportDialogs>().Instance.PendingTranscriptAction!.ActionKind));
        Assert.Empty(cut.FindComponent<ProjectStructureSupportDialogs>().Instance.PendingTranscriptAction!.Error);
        AssertNavigation(harness, next.ProjectId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Secret_creation_retains_original_vault_receipt_without_post_retirement_reference(bool recreate) {
        var secrets = new SecretSaveGate();
        await using var harness = await CreateHarnessAsync(secrets: secrets);
        var original = await CreateTargetAsync(harness, "Original secret project");
        var next = await CreateTargetAsync(harness, "Next secret project");
        var cut = Render(harness, original.ProjectId);
        await OpenSecretCreateAsync(cut, original.Node.Id);
        var opening = cut.FindComponent<SecretReferenceEditor>().Instance.State;
        await cut.InvokeAsync(() => cut.Find("[data-testid='project-structure-secret-purpose']").InputAsync(new ChangeEventArgs { Value = "Original purpose" }));
        await cut.InvokeAsync(() => cut.Find("[data-testid='project-structure-secret-external-reference']").InputAsync(new ChangeEventArgs { Value = "Original note" }));
        await cut.InvokeAsync(() => cut.Find("[data-testid='project-structure-secret-create-name']").InputAsync(new ChangeEventArgs { Value = "Original UI secret" }));
        await cut.InvokeAsync(() => cut.Find("input[data-testid='project-structure-secret-create-value']").ChangeAsync(new ChangeEventArgs { Value = "synthetic-component-secret" }));
        secrets.Armed = true;
        var pending = cut.InvokeAsync(() => cut.Find("[data-testid='project-structure-secret-create-use']").ClickAsync(new MouseEventArgs()));
        try {
            await secrets.Entered.Task.WaitAsync(TimeSpan.FromSeconds(20));
            await using (var committed = await harness.Context.Services.GetRequiredService<IDbContextFactory<SecurityDbContext>>().CreateDbContextAsync()) {
                Assert.True(await committed.Set<SecretRecord>().AnyAsync(row => row.Name == "Original UI secret"));
            }
            if (recreate) {
                await RecreateProjectAsync(harness, original).WaitAsync(TimeSpan.FromSeconds(20));
            }
            Navigate(harness, cut, next.ProjectId);
            await OpenSecretCreateAsync(cut, next.Node.Id);
            await cut.InvokeAsync(() => cut.Find("[data-testid='project-structure-secret-purpose']").InputAsync(new ChangeEventArgs { Value = "New purpose" }));
            await cut.InvokeAsync(() => cut.Find("[data-testid='project-structure-secret-create-name']").InputAsync(new ChangeEventArgs { Value = "New unfinished secret" }));
        } finally {
            secrets.Release.TrySetResult();
        }
        await pending.WaitAsync(TimeSpan.FromSeconds(20));

        await using var security = await harness.Context.Services.GetRequiredService<IDbContextFactory<SecurityDbContext>>().CreateDbContextAsync();
        var secret = Assert.Single(await security.Set<SecretRecord>().AsNoTracking().Where(row => row.Name == "Original UI secret").ToListAsync());
        Assert.NotEqual(Guid.Empty, secret.Id);
        Assert.False(await security.Set<SecretRecord>().AnyAsync(row => row.Name == "New unfinished secret"));
        var references = (await Workbench(harness).GetStructureAsync(original.ProjectId)).Nodes.Where(node => node.ObjectType == ProjectObjectType.SecretReference).ToList();
        Assert.Empty(references);
        Assert.True(opening.IsRetired);
        var receipt = Assert.IsType<SecretReferenceReceipt>(opening.Receipt);
        Assert.Equal(SecretReferencePhase.VaultCommitted, receipt.Phase);
        Assert.Equal(secret.Id, receipt.SecretId);
        Assert.Null(receipt.NodeId);
        Assert.False(opening.CanFinishReference);
        Assert.Equal("Original purpose", opening.Draft.Purpose);
        Assert.Equal("Original note", opening.Draft.Note);
        Assert.Empty(opening.Draft.Create.SecretValue);
        var successor = cut.FindComponent<SecretReferenceEditor>().Instance.State;
        Assert.NotSame(opening, successor);
        Assert.Null(successor.Receipt);
        Assert.DoesNotContain((await Workbench(harness).GetStructureAsync(next.ProjectId)).Nodes, node => node.ObjectType == ProjectObjectType.SecretReference);
        cut.WaitForAssertion(() => {
            Assert.Equal("New purpose", cut.Find("[data-testid='project-structure-secret-purpose']").GetAttribute("value"));
            Assert.Equal("New unfinished secret", cut.Find("[data-testid='project-structure-secret-create-name']").GetAttribute("value"));
            Assert.False(cut.Find("[data-testid='project-structure-secret-create-use']").HasAttribute("disabled"));
        });
        AssertNavigation(harness, next.ProjectId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Secret_reference_edit_preserves_original_node_after_retirement_or_project_recreation(bool recreate) {
        var gate = new MutationGate();
        await using var harness = await CreateHarnessAsync(gate);
        var secretResult = await harness.Context.Services.GetRequiredService<SecretService>().SaveAsync(new() {
            Name = "Selected fixture secret", SecretValue = "synthetic-selection-value"
        });
        Assert.True(secretResult.IsSuccess);
        var original = await CreateTargetAsync(harness, "Reference", ProjectObjectType.SecretReference);
        var next = await CreateTargetAsync(harness, "Other reference project");
        var cut = Render(harness, original.ProjectId);
        await SelectAsync(cut, original.Node.Id);
        await InvokeSelectionAsync(cut, new CanDoItAll.Workbench.Insights.UI.InsightsSelectionCommand.Inspector("edit"));
        cut.WaitForElement("[data-testid='project-structure-secret-dialog']");
        var opening = cut.FindComponent<SecretReferenceEditor>().Instance.State;
        await cut.InvokeAsync(() => cut.Find("[data-testid='project-structure-secret-select']").ChangeAsync(new ChangeEventArgs { Value = secretResult.Value.ToString("D") }));
        await cut.InvokeAsync(() => cut.Find("[data-testid='project-structure-secret-purpose']").InputAsync(new ChangeEventArgs { Value = "Original edit purpose" }));
        var retainedInput = opening.Draft.Capture();
        if (recreate) {
            await RecreateProjectAsync(harness, original);
        } else {
            gate.Arm(original.ProjectId, ProjectObjectType.SecretReference);
        }
        var beforeSave = Assert.Single((await Workbench(harness).GetStructureAsync(original.ProjectId)).Nodes, node => node.Id == original.Node.Id);
        var pending = cut.Find("[data-testid='project-structure-secret-use-selected']").ClickAsync(new MouseEventArgs());
        if (!recreate) {
            try {
                await gate.Entered.Task.WaitAsync(TimeSpan.FromSeconds(20));
                Navigate(harness, cut, next.ProjectId);
                await OpenSecretCreateAsync(cut, next.Node.Id);
            } finally {
                gate.Release.TrySetResult();
            }
        }
        await pending;
        var stored = Assert.Single((await Workbench(harness).GetStructureAsync(original.ProjectId)).Nodes, node => node.Id == original.Node.Id);
        Assert.Equal(beforeSave.Title, stored.Title);
        Assert.Equal(beforeSave.Notes, stored.Notes);
        Assert.Equal(beforeSave.MetadataJson, stored.MetadataJson);
        Assert.Equal(retainedInput, opening.Draft.Capture());
        Assert.Equal(SecretReferencePhase.Refused, Assert.IsType<SecretReferenceReceipt>(opening.Receipt).Phase);
        if (recreate) {
            Assert.Contains(original.Admission.LifetimeId.ToString("D"), cut.Markup, StringComparison.Ordinal);
        } else {
            Assert.True(opening.IsRetired);
            Assert.Equal(secretResult.Value, opening.Draft.SelectedId);
            Assert.Equal("Original edit purpose", opening.Draft.Purpose);
            cut.WaitForElement("[data-testid='project-structure-secret-create-use']");
            AssertNavigation(harness, next.ProjectId);
        }
    }

    [Fact]
    public async Task Late_secret_picker_read_cannot_reopen_a_closed_newer_dialog() {
        var read = new SecretReadGate();
        await using var harness = await CreateHarnessAsync(read: read);
        var original = await CreateTargetAsync(harness, "Old picker");
        var next = await CreateTargetAsync(harness, "New picker");
        var cut = Render(harness, original.ProjectId);
        read.Armed = true;
        var pending = ContextActionAsync(cut, original.Node.Id, "add-secret-reference");
        try {
            await read.Entered.Task.WaitAsync(TimeSpan.FromSeconds(20));
            Navigate(harness, cut, next.ProjectId);
            await OpenSecretCreateAsync(cut, next.Node.Id);
            var close = Assert.Single(cut.FindComponents<CanDoItAll.Components.BaseLib.Button>(),
                button => button.Instance.Text == "Close" && button.Instance.Icon == "close");
            await close.Find("button").ClickAsync(new MouseEventArgs());
            Assert.Empty(cut.FindAll("[data-testid='project-structure-secret-dialog']"));
        } finally {
            read.Release.TrySetResult();
        }
        await pending;
        Assert.Empty(cut.FindAll("[data-testid='project-structure-secret-dialog']"));
        AssertNavigation(harness, next.ProjectId);
    }

    private static Task<ComponentTestHarness> CreateHarnessAsync(MutationGate? mutation = null, TextGeneratorGate? generator = null,
        ProviderGate? provider = null, SecretSaveGate? secrets = null, SecretReadGate? read = null)
        => ComponentTestHarness.CreateAsync(services => {
            services.Replace(ServiceDescriptor.Singleton<ISecretVault, InMemorySecretVault>());
            if (secrets is not null) {
                services.AddScoped<IWorkspaceSecretsOwner>(provider => {
                    secrets.Inner = new WorkspaceSecretsOwner(provider.GetRequiredService<SecretService>(), provider.GetRequiredService<ICanonicalRuntimeDatabase>());
                    return secrets;
                });
            }
            if (mutation is not null) {
                services.AddSingleton<IDbContextFactory<WorkbenchDbContext>>(serviceProvider => new PooledDbContextFactory<WorkbenchDbContext>(
                    new DbContextOptionsBuilder<WorkbenchDbContext>(serviceProvider.GetRequiredService<DbContextOptions<WorkbenchDbContext>>())
                        .AddInterceptors(mutation).Options));
                services.Replace(ServiceDescriptor.Scoped<ProjectWorkbenchRelationService>(serviceProvider => new(
                    new GatedWorkbenchFactory(serviceProvider.GetRequiredService<IDbContextFactory<WorkbenchDbContext>>(), mutation),
                    serviceProvider.GetRequiredService<ProjectStructureMutationScopeFactory>(),
                    serviceProvider.GetRequiredService<IClock>(),
                    serviceProvider.GetRequiredService<ProjectStructureAssemblyService>())));
            }
            if (read is not null) {
                services.AddSingleton<IDbContextFactory<SecurityDbContext>>(serviceProvider => new PooledDbContextFactory<SecurityDbContext>(
                    new DbContextOptionsBuilder<SecurityDbContext>(serviceProvider.GetRequiredService<DbContextOptions<SecurityDbContext>>())
                        .AddInterceptors(read).Options));
            }
            if (generator is not null) {
                services.Replace(ServiceDescriptor.Singleton(new ProjectAssetCreationService(new ProjectAssetContentGeneratorResolver([generator]))));
            }
            if (provider is not null) {
                services.Replace(ServiceDescriptor.Singleton<IProviderRuntimeProfileSource>(provider));
                services.Replace(ServiceDescriptor.Singleton<IProviderRuntimeProfileSnapshotSource>(provider));
                services.Replace(ServiceDescriptor.Singleton<IProviderPromptExecutionService>(provider));
            }
        });

    private static ProjectWorkbenchService Workbench(ComponentTestHarness harness)
        => harness.Context.Services.GetRequiredService<ProjectWorkbenchService>();

    private sealed record Target(Guid ProjectId, ProjectWriteAdmission Admission, ProjectStructureNode Node);

    private static async Task<Target> CreateTargetAsync(ComponentTestHarness harness, string name, ProjectObjectType type = ProjectObjectType.Note) {
        var result = await harness.Context.Services.GetRequiredService<ProjectsService>().SaveAsync(new() { Name = name });
        Assert.True(result.IsSuccess);
        Guid? secretId = null;
        if (type == ProjectObjectType.SecretReference) {
            var secret = await harness.Context.Services.GetRequiredService<SecretService>().SaveAsync(new() {
                Name = $"{name} initial secret", SecretValue = "synthetic-initial-reference-value"
            });
            Assert.True(secret.IsSuccess);
            secretId = secret.Value;
        }
        var metadata = type switch {
            ProjectObjectType.Transcript => new ProjectObjectMetadataEnvelope { Transcript = new() { TranscriptText = $"Transcript for {name}" } },
            ProjectObjectType.SecretReference => new ProjectObjectMetadataEnvelope { SecretReference = new() { SecretId = secretId, SecretNameSnapshot = $"{name} initial secret", Purpose = "Initial purpose" } },
            _ => new ProjectObjectMetadataEnvelope()
        };
        var node = await Workbench(harness).CreateObjectAsync(result.Value,
            new ProjectObjectCreateRequest(type, $"{name} node", "Fixture", "Original notes", $"project:{result.Value}",
                MetadataJson: ProjectObjectMetadataSerializer.Serialize(metadata), Status: "Open"));
        var surface = await Workbench(harness).GetStructureAsync(result.Value);
        return new(result.Value, Assert.IsType<ProjectWriteAdmission>(surface.ExpectedProjectAdmission), node);
    }

    private static async Task RecreateProjectAsync(ComponentTestHarness harness, Target original) {
        var projects = harness.Context.Services.GetRequiredService<ProjectsService>();
        Assert.Equal(original.Admission, (await Workbench(harness).GetStructureAsync(original.ProjectId)).ExpectedProjectAdmission);
        var native = harness.Context.Services.GetRequiredService<ProjectNativeLifecycleOperations>();
        var context = await native.GetContextAsync();
        var deletion = native.Freeze(new ProjectLifecycleCommand.Delete((await projects.GetAsync(original.ProjectId)).ExpectedDefinition!),
            ProjectNativeLifecycleOperations.Scope(context), context, Guid.NewGuid());
        Assert.IsType<ProjectLifecycleOutcome.Accepted>(await native.DispatchAsync(deletion.Submission));
        Assert.True((await projects.CreateAsync(original.ProjectId, new() { Name = "Unrelated replacement" })).IsSuccess);
        await using var db = await harness.Context.Services.GetRequiredService<IDbContextFactory<WorkbenchDbContext>>().CreateDbContextAsync();
        db.Set<ProjectObjectRecord>().Add(new() {
            Id = Guid.Parse(original.Node.Id["custom:".Length..]),
            NodeKey = original.Node.Id,
            ProjectId = original.ProjectId,
            ObjectType = original.Node.ObjectType,
            Title = original.Node.Title,
            Notes = "Replacement notes",
            Status = "Open",
            MetadataJson = original.Node.MetadataJson,
            ParentNodeKey = $"project:{original.ProjectId}",
            CreatedAtUtc = DateTimeOffset.UtcNow,
            UpdatedAtUtc = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync();
        var replacement = await Workbench(harness).GetStructureAsync(original.ProjectId);
        Assert.Equal(original.ProjectId, replacement.ProjectId);
        Assert.NotEqual(original.Admission.LifetimeId, replacement.ExpectedProjectAdmission!.LifetimeId);
    }

    private static IRenderedComponent<ProjectStructurePage> Render(ComponentTestHarness harness, Guid projectId) {
        harness.Context.Services.GetRequiredService<NavigationManager>().NavigateTo($"/projects/{projectId:D}/structure");
        var cut = harness.Context.Render<ProjectStructurePage>(parameters => parameters.Add(page => page.ProjectId, projectId));
        cut.WaitForAssertion(() => Assert.Contains(cut.FindComponent<CanvasWorkbench>().Instance.Surface.Nodes, node => node.Id == $"project:{projectId}"));
        return cut;
    }

    private static void Navigate(ComponentTestHarness harness, IRenderedComponent<ProjectStructurePage> cut, Guid projectId) {
        harness.Context.Services.GetRequiredService<NavigationManager>().NavigateTo($"/projects/{projectId:D}/structure");
        cut.Render(parameters => parameters.Add(page => page.ProjectId, projectId));
        cut.WaitForAssertion(() => Assert.Contains(cut.FindComponent<CanvasWorkbench>().Instance.Surface.Nodes, node => node.Id == $"project:{projectId}"));
    }

    private static void AssertNavigation(ComponentTestHarness harness, Guid projectId)
        => Assert.EndsWith($"/projects/{projectId:D}/structure", harness.Context.Services.GetRequiredService<NavigationManager>().Uri, StringComparison.Ordinal);

    private static Task ContextActionAsync(IRenderedComponent<ProjectStructurePage> cut, string nodeId, string action)
        => cut.InvokeAsync(() => cut.FindComponent<CanvasWorkbench>().Instance.OnContextAction(nodeId, action, 0, 0));

    private static Task SelectAsync(IRenderedComponent<ProjectStructurePage> cut, string nodeId)
        => cut.InvokeAsync(() => cut.FindComponent<CanvasWorkbench>().Instance.OnSelectionChanged(nodeId, JsonSerializer.Serialize(new[] { nodeId })));

    private static IElement Button(IRenderedComponent<ProjectStructurePage> cut, string text)
        => cut.FindAll(".project-structure-summary-dialog button").Single(button => button.TextContent.Trim() == text);

    private static async Task OpenSecretCreateAsync(IRenderedComponent<ProjectStructurePage> cut, string parent) {
        await ContextActionAsync(cut, parent, "add-secret-reference");
        cut.WaitForElement("[data-testid='project-structure-secret-dialog']");
    }

    private sealed class MutationGate : SaveChangesInterceptor, IDbTransactionInterceptor {
        private Guid? projectId;
        private ProjectObjectType objectType;
        private bool afterCommit;
        private DbContext? matchedContext;
        private int pauseNextContext;
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Arm(Guid project, ProjectObjectType type, bool afterCommit = false) {
            projectId = project;
            objectType = type;
            this.afterCommit = afterCommit;
        }

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default) {
            if (projectId is { } project && eventData.Context?.ChangeTracker.Entries<ProjectObjectRecord>().Any(entry =>
                    entry.State is EntityState.Added or EntityState.Modified && entry.Entity.ProjectId == project && entry.Entity.ObjectType == objectType) is true) {
                projectId = null;
                matchedContext = eventData.Context;
                if (!afterCommit) {
                    Entered.TrySetResult();
                    await Release.Task.WaitAsync(cancellationToken);
                }
            }
            return result;
        }

        public Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData,
            CancellationToken cancellationToken = default) {
            if (afterCommit && ReferenceEquals(eventData.Context, matchedContext)) {
                matchedContext = null;
                Interlocked.Exchange(ref pauseNextContext, 1);
            }
            return Task.CompletedTask;
        }

        public async Task BeforeContextCreationAsync(CancellationToken cancellationToken) {
            if (Interlocked.Exchange(ref pauseNextContext, 0) == 1) {
                Entered.TrySetResult();
                await Release.Task.WaitAsync(cancellationToken);
            }
        }
    }

    private sealed class GatedWorkbenchFactory(IDbContextFactory<WorkbenchDbContext> inner, MutationGate gate)
        : IDbContextFactory<WorkbenchDbContext> {
        public WorkbenchDbContext CreateDbContext() => inner.CreateDbContext();

        public async Task<WorkbenchDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default) {
            await gate.BeforeContextCreationAsync(cancellationToken);
            return await inner.CreateDbContextAsync(cancellationToken);
        }
    }

    private sealed class TextGeneratorGate : IProjectAssetContentGenerator {
        public ProjectAssetGenerationKind GenerationKind => ProjectAssetGenerationKind.Text;
        public bool Armed { get; set; }
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async ValueTask<ProjectAssetContent> GenerateAsync(ProjectAssetContentGenerationRequest request, CancellationToken cancellationToken = default) {
            if (Armed) {
                Armed = false;
                Entered.TrySetResult();
                await Release.Task.WaitAsync(cancellationToken);
            }
            return await new ProjectTextAssetContentGenerator().GenerateAsync(request, cancellationToken);
        }
    }

    private sealed class ProviderGate : IProviderRuntimeProfileSource, IProviderRuntimeProfileSnapshotSource, IProviderPromptExecutionService {
        private readonly ProviderProfile profile = new(Guid.NewGuid(), "Fixture provider", ProviderKind.OpenAi,
            "https://provider.invalid", string.Empty, "fixture", ProviderTransportKind.Responses, true,
            false, false, false, false, "{}", string.Empty, "Ready", null, []);
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public ProviderPromptExecutionRequest? Request { get; private set; }
        public int Calls { get; private set; }
        public Task<IReadOnlyList<ProviderProfile>> ListProvidersAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<ProviderProfile>>([profile]);
        public Task<ProviderProfile?> GetProviderAsync(Guid providerId, CancellationToken cancellationToken = default)
            => Task.FromResult<ProviderProfile?>(providerId == profile.Id ? profile : null);
        public ProviderRuntimeProfileSnapshotLease? CaptureProvider(Guid providerId, SandboxWorkspaceCatalogSnapshot catalogSnapshot) {
            ArgumentNullException.ThrowIfNull(catalogSnapshot);
            return providerId == profile.Id
                ? new(profile, ProviderConfigurationFingerprintFactory.Create(profile))
                : null;
        }
        public async Task<Result<ProviderPromptExecutionResponse>> ExecuteAsync(ProviderPromptExecutionRequest request, CancellationToken cancellationToken = default) {
            if (request.RevalidateAsync is not null) {
                await request.RevalidateAsync(cancellationToken);
            }
            Calls++;
            Request = request;
            Entered.TrySetResult();
            await Release.Task.WaitAsync(cancellationToken);
            return Result<ProviderPromptExecutionResponse>.Success(new(profile.Name, "fixture", "Original provider answer", "Markdown", false));
        }
    }

    private sealed class SecretSaveGate : IWorkspaceSecretsOwner {
        public IWorkspaceSecretsOwner Inner { private get; set; } = default!;
        public bool IsCurrent => Inner.IsCurrent;
        public bool Armed { get; set; }
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task<SettingsWriteResult<Guid>> SaveAsync(SecretEditorModel command, CancellationToken cancellationToken) {
            var result = await Inner.SaveAsync(command, cancellationToken);
            if (Armed) {
                Armed = false;
                Entered.TrySetResult();
                await Release.Task.WaitAsync(cancellationToken);
            }
            return result;
        }
        public Task<IReadOnlyList<SecretListItem>> ListAsync(CancellationToken cancellationToken) => Inner.ListAsync(cancellationToken);
        public Task<SecretEditorModel?> GetAsync(Guid id, CancellationToken cancellationToken) => Inner.GetAsync(id, cancellationToken);
        public Task<SettingsWriteResult<Guid>> DeleteAsync(SecretMetadataCondition expected, CancellationToken cancellationToken) => Inner.DeleteAsync(expected, cancellationToken);
    }

    private sealed class SecretReadGate : DbCommandInterceptor {
        public bool Armed { get; set; }
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default) {
            if (Armed && eventData.Context is SecurityDbContext && command.CommandText.Contains("Security_SecretRecords", StringComparison.Ordinal)) {
                Armed = false;
                Entered.TrySetResult();
                await Release.Task.WaitAsync(cancellationToken);
            }
            return result;
        }
    }
}
