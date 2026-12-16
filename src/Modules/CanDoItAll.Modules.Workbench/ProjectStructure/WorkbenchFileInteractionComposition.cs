using CanDoItAll.FileTools.FileInteraction;
using CanDoItAll.FileTools.FileInteraction.Components;
using CanDoItAll.Workbench.Content.UI;

namespace CanDoItAll.Modules.Workbench;

internal static class WorkbenchFileInteractionProfileIds {
    public const string Presentation = "workbench-presentation";
    public const string Mermaid = ContentFileInteractionProfileIds.Mermaid;
}

internal static class WorkbenchFileInteractionComposition {
    public static FileInteractionComponentBuilder AddPresentationPreview(this FileInteractionComponentBuilder builder) =>
        builder.AddProfile(new FileInteractionProfileDescriptor(
                WorkbenchFileInteractionProfileIds.Presentation, FileInteractionCapabilities.View,
                extensions: [".pptx"], mediaTypes: [ProjectStructureFileInteractionPolicy.PptxMediaType], priority: 200))
            .AddRenderer(new FileInteractionRendererDescriptor(
                "workbench-presentation-view", WorkbenchFileInteractionProfileIds.Presentation,
                FileInteractionMode.View, typeof(PresentationFileView), FileInteractionContentKind.Binary));

    public static FileInteractionComponentBuilder AddWorkbenchMermaid(this FileInteractionComponentBuilder builder)
        => builder.AddContentMermaid();
}
