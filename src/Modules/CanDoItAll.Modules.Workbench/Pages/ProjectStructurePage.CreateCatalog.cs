using CanDoItAll.Components.CanvasLib;
using CanDoItAll.SharedKernel;

namespace CanDoItAll.Modules.Workbench.Pages;

public partial class ProjectStructurePage
{
    private IReadOnlyList<ProjectStructureNodeFact> SelectedNodeFacts
        => selectedNode is null
            ? []
            : ProjectStructureNodeDescriptor.BuildFacts(selectedNode);

    private string SelectedNodeLeadText
        => selectedNode is null
            ? string.Empty
            : ResolveSelectedNodeLeadText(selectedNode);

    private IReadOnlyList<ProjectStructureInspectorCreateGroup> HydrateCreateGroups(IReadOnlyList<ProjectStructureInspectorCreateGroup> groups)
        => groups.Select(HydrateCreateGroup).Where(group => group.Actions.Count > 0).ToList();

    private ProjectStructureInspectorCreateGroup HydrateCreateGroup(ProjectStructureInspectorCreateGroup group)
        => group with
        {
            Actions = group.Actions.Where(action => AllowsAction(action.ActionId, selectedNode)).Select(HydrateCreateAction).ToList()
        };

    private CanvasWorkbenchAction HydrateCreateAction(CanvasWorkbenchAction action) => HydrateCreateAction(action, selectedNode);

    private CanvasWorkbenchAction HydrateCreateAction(CanvasWorkbenchAction action, ProjectStructureNode? source) {
        var useSecretReferenceDialog = IsSecretReferenceCreateAction(action.ActionId);
        var useTaskCreateDialog = IsTaskCreateAction(action.ActionId);
        var useTextAssetDialog = IsTextAssetCreateAction(action.ActionId);
        var useDedicatedDialog = useSecretReferenceDialog || useTaskCreateDialog || useTextAssetDialog || IsGeneratedImageAssetCreateAction(action.ActionId);
        return new CanvasWorkbenchAction
        {
            ActionId = action.ActionId,
            Label = action.Label,
            Description = action.Description,
            Icon = action.Icon,
            MenuLabel = action.MenuLabel,
            ShortcutKey = action.ShortcutKey,
            MenuSize = action.MenuSize,
            SubmenuLayout = action.SubmenuLayout,
            Tone = action.Tone,
            SetupRendererKey = action.SetupRendererKey,
            RequiresInput = useDedicatedDialog ? false : action.RequiresInput,
            CreateMode = useSecretReferenceDialog
                ? "secret-reference-picker"
                : useTaskCreateDialog
                    ? ProjectStructureTaskActionIds.CreateMode
                    : action.CreateMode,
            ObjectSubtype = action.ObjectSubtype,
            TitleLabel = action.TitleLabel,
            TitlePlaceholder = action.TitlePlaceholder,
            SubtitleLabel = action.SubtitleLabel,
            SubtitlePlaceholder = action.SubtitlePlaceholder,
            NotesLabel = action.NotesLabel,
            NotesPlaceholder = action.NotesPlaceholder,
            ShowDefaultTextFields = useSecretReferenceDialog ? false : action.ShowDefaultTextFields,
            SubmitLabel = action.SubmitLabel,
            RequiresFile = useSecretReferenceDialog ? false : action.RequiresFile,
            AcceptedFileTypes = useSecretReferenceDialog ? string.Empty : action.AcceptedFileTypes,
            FilePrompt = useSecretReferenceDialog ? string.Empty : action.FilePrompt,
            SupportsDragDrop = useSecretReferenceDialog ? false : action.SupportsDragDrop,
            InputFields = useSecretReferenceDialog ? [] : action.InputFields.Select(HydrateInputField).ToList(),
            DefaultInputValues = action.DefaultInputValues
                .Select(value => new CanvasWorkbenchInputValue
                {
                    Key = value.Key,
                    Value = value.Value
                })
                .ToList(),
            Children = action.Children.Where(child => AllowsMenuItem(child, source)).Select(child => HydrateCreateAction(child, source)).ToList()
        };
    }

    private CanvasWorkbenchInputField HydrateInputField(CanvasWorkbenchInputField field)
    {
        var options = ResolveDynamicOptions(field.Key);
        return new CanvasWorkbenchInputField
        {
            Key = field.Key,
            SectionKey = field.SectionKey,
            SectionTitle = field.SectionTitle,
            SectionDescription = field.SectionDescription,
            Label = field.Label,
            Placeholder = field.Placeholder,
            InputMode = field.InputMode,
            IsRequired = field.IsRequired,
            Options = (options ?? field.Options)
                .Select(option => new CanvasWorkbenchInputOption
                {
                    Value = option.Value,
                    Label = option.Label
                })
                .ToList()
        };
    }

    private IReadOnlyList<CanvasWorkbenchInputOption>? ResolveDynamicOptions(string key)
        => key switch
        {
            "participantRef" or "assigneeRef" or "parentParticipantRef" => BuildNodeOptions(ProjectObjectType.Participant),
            "repositoryRef" => BuildNodeOptions(ProjectObjectType.Repository),
            "meetingRef" => BuildNodeOptions(ProjectObjectType.Meeting),
            "recordingRef" => BuildNodeOptions(ProjectObjectType.Recording),
            "secretRef" => BuildNodeOptions(ProjectObjectType.SecretReference),
            "storageCatalogId" => BuildStorageCatalogOptions(),
            _ => null
        };

    private static bool IsSecretReferenceCreateAction(string? actionId)
        => string.Equals(actionId, "add-secret-reference", StringComparison.Ordinal);

    private static bool IsTaskCreateAction(string? actionId)
        => string.Equals(actionId, ProjectStructureCanvasCatalog.WorkTaskActionId, StringComparison.Ordinal);

    private static bool IsTextAssetCreateAction(string? actionId)
        => !string.IsNullOrWhiteSpace(actionId) &&
            ProjectStructureCanvasCatalog.TryResolveCreateDefinition(actionId, out var definition) &&
            ProjectStructureCanvasCatalog.IsTextAssetAuthoringDefinition(definition);

    private IReadOnlyList<CanvasWorkbenchInputOption> BuildNodeOptions(params ProjectObjectType[] objectTypes)
    {
        if (surface is null || objectTypes.Length == 0)
        {
            return [];
        }

        var allowed = objectTypes.ToHashSet();
        return surface.Nodes
            .Where(node => allowed.Contains(node.ObjectType))
            .OrderBy(node => ProjectStructureCanvasCatalog.ResolveNodeLabel(node), StringComparer.OrdinalIgnoreCase)
            .ThenBy(node => node.Title, StringComparer.OrdinalIgnoreCase)
            .Select(node => new CanvasWorkbenchInputOption
            {
                Value = node.Id,
                Label = $"{node.Title} ({ProjectStructureCanvasCatalog.ResolveNodeLabel(node)})"
            })
            .DistinctBy(option => option.Value)
            .ToList();
    }

    private static string ResolveSelectedNodeLeadText(ProjectStructureNode node)
    {
        var candidates =
            new[]
            {
                node.Subtitle,
                ProjectStructureNodeDescriptor.BuildLeadText(node),
                node.Notes,
                node.Status
            };

        return candidates.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value))?.Trim() ?? string.Empty;
    }
}
