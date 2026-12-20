using System.Text.Json;
using System.Xml.Linq;
using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Modules.AgentFramework;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.Modules.Workbench.ProjectStructure;
using CanDoItAll.Tools.Documents;
using Microsoft.Extensions.DependencyInjection;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

namespace CanDoItAll.Tests.Integration.ProjectStructure;

public sealed partial class ProjectStructureGeneratedImageAttachmentIntegrationTests {
    [LiveProjectArtifactsFact]
    [Trait("Category", "LiveAgent")]
    public async Task Live_agent_compares_project_documents_and_publishes_the_deliverables() {
        Assert.False(string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("OPENAI_API_KEY")));
        var proof = Environment.GetEnvironmentVariable("CANDOITALL_LIVE_PROOF_DIRECTORY");
        Assert.False(string.IsNullOrWhiteSpace(proof));
        await using var application = await TestApplication.CreateAsync();
        await using var scope = application.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var workspace = services.GetRequiredService<IAgentFrameworkWorkspaceService>();
        var projectId = await CreateProjectAsync(services.GetRequiredService<ProjectsService>());
        var evidence = Directory.CreateDirectory(Path.Combine(proof, projectId.ToString("N"))).FullName;
        var providers = await workspace.ListProvidersAsync();
        var chat = providers.Single(p => p.Kind == ProviderKind.OpenAi && p.Purpose == ProviderProfilePurpose.Chat &&
            p.Transport == ProviderTransportKind.Responses);
        var image = providers.Single(p => p.Kind == ProviderKind.OpenAi && p.Purpose == ProviderProfilePurpose.ImageGeneration);
        var agentId = await workspace.SaveAgentAsync(new AgentEditorModel {
            Name = "Project delivery analyst",
            RoleTitle = "Quotation analyst",
            Summary = "Reconcile project documents and prepare deliverables.",
            Instructions = "Use the specified tools to complete each step. Use only the supplied paths. Never invent an artifact or a number. If blocked, state the failure.",
            Status = AgentLifecycleStatus.Active,
            ProviderProfileId = chat.Id,
            Model = chat.DefaultModel,
            ChatHistoryMode = AgentChatHistoryMode.FrameworkManaged,
            Permissions = AgentPermissionsPolicy.Default with { AutoApproveExternalCallsByDefault = true },
            WorkspaceToolAccess = AgentWorkspaceToolAccessProfiles.CreateSettings(AgentWorkspaceToolProfileKind.BusinessAnalysis),
            ProjectStructureAccess = new() {
                CanRead = true,
                CanWriteNonTaskStructure = true,
                AllowedProjectIds = [projectId]
            },
            ImageGenerationAccess = new() {
                CanGenerateImages = true,
                PreferredProviderProfileId = image.Id,
                DefaultModel = image.DefaultModel,
                CanStoreImagesAsProjectAssets = true
            }
        });
        var agents = await workspace.ListAgentsAsync(includeTemplates: false);
        var admission = Assert.IsType<ProjectWriteAdmission>(
            await services.GetRequiredService<ProjectWriteAdmissionService>().CaptureAsync(projectId));
        var project = ProjectStructureAgentChatContextBuilder.BuildScope(AgentChatContextScopeId.Create(), projectId,
            "Garden quotation", agents, observedProjectAdmission: admission);
        using var active = services.GetRequiredService<IAgentChatContextRegistry>().ActivateScope(new AgentChatContextScope(
            project.Id, project.Source, project.DisplayName, project.WorkspaceScope, project.AgentAccess, project.AccessMode,
            project.AccessState, surfacePosition: null, project.CompletionRefreshMode, project.ObservedProjectLifetime));
        Assert.NotNull(project.WorkspaceScope);
        Assert.Equal(WorkspaceScopeDescriptor.Project(projectId.ToString("D")), project.WorkspaceScope);
        var paths = services.GetRequiredService<IWorkspacePathResolutionService>().ForScope(project.WorkspaceScope);
        var spreadsheets = services.GetRequiredService<ISpreadsheetDocumentService>();
        string Resolve(string path) => paths.ResolveFilePath(path, allowMissing: true).FullPath;
        Directory.CreateDirectory(Path.GetDirectoryName(Resolve("data/quote.pdf"))!);
        var pdf = new PdfDocumentBuilder();
        var font = pdf.AddStandard14Font(Standard14Font.Helvetica);
        pdf.AddPage(400, 200).AddText("Garden quotation: 187 EUR", 14, new PdfPoint(20, 120), font);
        await File.WriteAllBytesAsync(Resolve("data/quote.pdf"), pdf.Build());
        await File.WriteAllTextAsync(Resolve("data/code.txt"), "Garden order GDN-729");
        await File.WriteAllTextAsync(Resolve("data/notes.md"), "# Garden\nLocation: Riga");
        var budget = Resolve("data/budget.xlsx");
        spreadsheets.Write(new(budget, budget, "Plan", [], [
            new SpreadsheetRangeWrite("A1:B2", [["Item", "EUR"], ["Garden", "134"]])
        ], CreateWorkbookIfMissing: true, Overwrite: false));
        var session = await workspace.GetOrCreateChatSessionAsync(agentId);
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(6));
        async Task RunAsync(string phase, string prompt, params string[] tools) {
            var capture = await services.GetRequiredService<IAgentTurnContextCaptureService>().CaptureAsync(new AgentTurnContextCaptureCommand(
                agentId, session.Id, prompt, AgentExecutionOperationId.New(),
                services.GetRequiredService<IAgentExecutionProfileGenerationSource>().GetGeneration(), AgentChatExecutionBehavior.Default));
            Assert.NotNull(capture.Authority);
            AgentChatRunResult result;
            try {
                result = await workspace.SendMessageAsync(agentId, session.Id, capture.Invocation.Prompt, capture.Invocation.Options, timeout.Token);
            } catch (AgentChatRunFailedException failure) {
                var failed = await workspace.GetExecutionRunDetailAsync(failure.ExecutionRunId);
                await File.WriteAllTextAsync(Path.Combine(evidence, phase + ".failed.json"), JsonSerializer.Serialize(new {
                    failure.ExecutionRunId,
                    failure.FailureCategory,
                    failure.SanitizedDisplayMessage,
                    ImageFilePresent = File.Exists(Resolve("output/garden.png")),
                    Usage = failed?.UsageObservations.Select(item => new { item.SourcePhase, item.UsageStatus, item.CalculatedCostUsd }),
                    Tools = failed?.ToolReceipts.Select(item => new { item.ToolName, item.InvocationOutcome, item.FailureCode })
                }, FunctionResultJsonOptions));
                throw;
            }
            var detail = await workspace.GetExecutionRunDetailAsync(result.ExecutionRunId);
            Assert.NotNull(detail);
            await File.WriteAllTextAsync(Path.Combine(evidence, phase + ".json"), JsonSerializer.Serialize(new {
                result.ExecutionRunId,
                detail.Run.Model,
                detail.Run.State,
                result.AssistantMessage?.Content,
                Usage = detail.UsageObservations.Select(item => new {
                    item.ProviderProfileId, item.Model, item.SourcePhase, item.UsageStatus, item.TotalTokens, item.ProviderCostUsd, item.CalculatedCostUsd
                }),
                Tools = detail.ToolReceipts.Select(receipt => new { receipt.ToolName, receipt.InvocationOutcome, receipt.FailureCode })
            }, FunctionResultJsonOptions));
            Assert.Equal(ExecutionState.Completed, detail.Run.State);
            Assert.Equal(RunOutcome.Succeeded, detail.Run.Outcome);
            Assert.Contains(detail.UsageObservations, item => item.ProviderProfileId == chat.Id && item.CalculatedCostUsd > 0);
            var generations = detail.UsageObservations.Where(item => item.SourcePhase == ProviderUsageSourcePhases.ImageGeneration);
            if (tools.Contains(ImageGenerationToolPolicy.ImageGenerationCreate)) {
                var generation = Assert.Single(generations);
                Assert.Equal(image.Id, generation.ProviderProfileId);
                Assert.Equal(image.DefaultModel, generation.Model);
                Assert.Equal(ProviderUsageObservationStatus.Observed, generation.UsageStatus);
                Assert.True(generation.CalculatedCostUsd > 0m);
            } else {
                Assert.Empty(generations);
            }
            foreach (var tool in tools) {
                Assert.Contains(detail.ToolReceipts, r => r.ToolName == tool && r.InvocationOutcome == AgentToolInvocationOutcome.Succeeded);
            }
        }

        await RunAsync("comparison", """
            Compare the project quote and budget. Use workspace_convert_document on data/quote.pdf, workspace_read_spreadsheet_range
            on data/budget.xlsx (Plan!A1:B2) and workspace_read_file on each of data/code.txt and data/notes.md.
            Use workspace_write_spreadsheet to create output/result.xlsx sheet Comparison. Write headers in row 1 and
            the order code alone in A2, location in B2, quote in C2, budget in D2 and quote minus budget in E2.
            Use literal integers without symbols. Report the result briefly.
            """, ToolContractCatalog.WorkspaceConvertDocument, ToolContractCatalog.WorkspaceReadSpreadsheetRange,
            ToolContractCatalog.WorkspaceReadFile, ToolContractCatalog.WorkspaceWriteSpreadsheet);
        var workbook = Resolve("output/result.xlsx");
        var values = spreadsheets.ReadRange(workbook, "Comparison", "A2:E2", 1, 5);
        Assert.Equal(new[] { "GDN-729", "Riga", "187", "134", "53" }, Assert.Single(values.Values));
        await RunAsync("visuals", """
            Use workspace_write_file twice. In output/plan.svg draw a static SVG bar chart using rect and text with inline attributes only.
            Use a common zero baseline, label both EUR amounts and their difference. Use large clear labels, no stylesheets.
            In output/index.html create a compact standalone HTML cost calculator for this garden. Use inline JavaScript only, no network requests.
            Use inline CSS with a centered 400px-wide responsive layout, two clear stacked form fields, a dark green heading and a prominent EUR result.
            Set numeric input id=quote and input id=budget to the two amounts, output id=delta to their raw integer difference. Update delta on every input event.
            """, ToolContractCatalog.WorkspaceWriteFile);
        var chart = XDocument.Load(Resolve("output/plan.svg"));
        Assert.Equal("svg", chart.Root?.Name.LocalName);
        Assert.Contains("53", chart.Root!.Value, StringComparison.Ordinal);
        var calculator = await File.ReadAllTextAsync(Resolve("output/index.html"));
        Assert.Contains("delta", calculator, StringComparison.Ordinal);
        foreach (var file in new[] { "data/quote.pdf", "data/budget.xlsx", "data/code.txt", "data/notes.md", "output/result.xlsx", "output/plan.svg", "output/index.html" }) {
            File.Copy(Resolve(file), Path.Combine(evidence, Path.GetFileName(file)));
        }

        await RunAsync("cover", $"""
            Use image_generation_create exactly once. Generate a low quality 1024x1024 PNG in output/garden.png.
            Show a plan view of a small garden in Riga with raised beds and a curved path, no lettering. No image input.
            Set projectAssetTarget with projectId "{projectId:D}", parentNodeKey "project:{projectId:D}", title "Garden rendering".
            Then use project_structure_asset_create with the returned draft unchanged. Do not regenerate.
            """, ImageGenerationToolPolicy.ImageGenerationCreate, ProjectStructureToolPolicy.ProjectStructureAssetCreate);
        var workbench = services.GetRequiredService<ProjectWorkbenchService>();
        var structure = await workbench.GetStructureAsync(projectId);
        var visual = Assert.Single(structure.Nodes, n => n.Title == "Garden rendering");
        var assets = services.GetRequiredService<ProjectStructureAgentService>();
        var content = await assets.GetAssetContentAsync(projectId, visual.Id);
        var png = await File.ReadAllBytesAsync(Resolve("output/garden.png"));
        Assert.True(png.AsSpan().StartsWith((ReadOnlySpan<byte>)[137, 80, 78, 71, 13, 10, 26, 10]));
        Assert.Equal(png, Convert.FromBase64String(content.Base64Data));
        await File.WriteAllBytesAsync(Path.Combine(evidence, "garden.png"), png);

        await RunAsync("deck", """
            Use workspace_write_presentation to make output/garden.pptx with two slides.
            Slide 1 includes the order code, city and imagePath output/garden.png.
            Slide 2 includes the quote, budget and difference in EUR, with imagePath output/plan.svg.
            Use workspace_inspect_presentation to verify the saved text and image counts.
            """, ToolContractCatalog.WorkspaceWritePresentation, ToolContractCatalog.WorkspaceInspectPresentation);
        var deck = await File.ReadAllBytesAsync(Resolve("output/garden.pptx"));
        var slides = PresentationDocumentService.Inspect(deck);
        Assert.Equal(2, slides.Count);
        Assert.All(slides, slide => Assert.Equal(1, slide.ImageCount));
        Assert.Contains("GDN-729", slides[0].Text, StringComparison.Ordinal);
        Assert.Contains("Riga", slides[0].Text, StringComparison.Ordinal);
        foreach (var amount in new[] { "187", "134", "53" }) {
            Assert.Contains(amount, slides[1].Text, StringComparison.Ordinal);
        }
        await File.WriteAllBytesAsync(Path.Combine(evidence, "garden.pptx"), deck);

        await RunAsync("delivery", $"""
            Call project_structure_asset_create once per existing output below under parentNodeKey "project:{projectId:D}" projectId "{projectId:D}".
            Use objectType File and sourceWorkspacePath. Set sourceFileName to each exact basename, and title to the basename.
            output/index.html, output/result.xlsx, output/garden.pptx. Do not regenerate or modify these files.
            """, ProjectStructureToolPolicy.ProjectStructureAssetCreate);
        var delivery = await workbench.GetStructureAsync(projectId);
        foreach (var name in new[] { "index.html", "result.xlsx", "garden.pptx" }) {
            var node = Assert.Single(delivery.Nodes, item => item.MediaOriginalFileName == name);
            Assert.Equal($"project:{projectId:D}", node.ParentId);
            var saved = await assets.GetAssetContentAsync(projectId, node.Id);
            Assert.Equal(await File.ReadAllBytesAsync(Path.Combine(evidence, name)), Convert.FromBase64String(saved.Base64Data));
        }
    }
}

internal sealed class LiveProjectArtifactsFactAttribute : FactAttribute {
    public LiveProjectArtifactsFactAttribute() {
        if (Environment.GetEnvironmentVariable("CANDOITALL_RUN_LIVE_PROJECT_ARTIFACTS") != "1") {
            Skip = "Only run on an isolated PostgreSQL fixture with OpenAI enabled and an owned proof directory.";
        }
    }
}
