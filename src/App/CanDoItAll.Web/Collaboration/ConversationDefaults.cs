using CanDoItAll.Modules.Collaboration;

namespace CanDoItAll.Web.Collaboration;

public sealed class ConversationDefaults {
    public const string SectionName = "WebHost:Collaboration:Conversations";
    public int TaskMessages { get; set; } = 5;
    public Guid? TaskAgentId { get; set; }
    public int SummaryMessages { get; set; } = 5;
    public Guid? SummaryDefinitionId { get; set; }
    public int TagMessages { get; set; } = 1;
    public Guid? TagDefinitionId { get; set; }
    public ConversationSearchPolicy TagSearch { get; set; } = new();

    internal bool IsValid() => TaskMessages is >= 1 and <= 5 &&
        SummaryMessages is >= 1 and <= CollaborationMessageWindow.Size &&
        TagMessages is >= 1 and <= CollaborationMessageWindow.Size &&
        TaskAgentId != Guid.Empty && SummaryDefinitionId != Guid.Empty && TagDefinitionId != Guid.Empty;
}
