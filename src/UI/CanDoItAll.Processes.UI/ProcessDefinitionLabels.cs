using CanDoItAll.Processes.Projections;

namespace CanDoItAll.Processes.UI;

internal static class ProcessDefinitionLabels {
    public static string BadgeTone(this ProcessDefinitionCatalogItemStatus status) => status switch {
        ProcessDefinitionCatalogItemStatus.TemplateDefault => "info",
        ProcessDefinitionCatalogItemStatus.Published => "success",
        ProcessDefinitionCatalogItemStatus.RequiresReview => "warning",
        _ => "neutral"
    };

    public static string DisplayText(this ProcessDefinitionCatalogItemStatus status) => status switch {
        ProcessDefinitionCatalogItemStatus.TemplateDefault => "Default template",
        ProcessDefinitionCatalogItemStatus.RequiresReview => "Needs review",
        _ => status.ToString()
    };

    public static string DisplayText(this ProcessDefinitionAuthoringStatus status)
        => status == ProcessDefinitionAuthoringStatus.TemplateDefault ? "Default template" : status.ToString();

    public static string OperatingMode(string value) => value switch {
        nameof(ProcessDefinitionOperatingModeKind.AssistedExecution) => "Assisted execution",
        nameof(ProcessDefinitionOperatingModeKind.GovernedLive) => "Governed live",
        _ => value
    };

    public static string Criticality(string value)
        => value == nameof(ProcessDefinitionCriticalityLevel.MissionCritical) ? "Mission critical" : value;
}
