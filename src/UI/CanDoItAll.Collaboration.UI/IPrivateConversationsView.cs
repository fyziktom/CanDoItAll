using CanDoItAll.Modules.Collaboration;

namespace CanDoItAll.Collaboration.UI;

public enum ConversationPanel { None, New, Members, Invite, Search, Link, Tag, Agents, Ask }
public enum AgentWizardStep { None, Choose, Details }
public enum ConversationResultTab { Chats, Messages }

public sealed record ConversationPosition(Guid MembershipId, Guid MessageId, double Offset);

public sealed class ConversationComposer(Guid membershipId) {
    public Guid MembershipId { get; } = membershipId;
    public Guid SubmissionId { get; } = Guid.NewGuid();
    public string? Body { get; set; }
    public ConversationReference? Reference { get; set; }
    public bool IsDirty => Reference is not null || !string.IsNullOrWhiteSpace(Body);
    public bool Unconfirmed { get; set; }
}

public sealed class ConversationPicker(ConversationPanel panel, ConversationEntry? entry = null) {
    public ConversationPanel Panel { get; } = panel;
    public ConversationEntry? Entry { get; set; } = entry;
    public Guid SubmissionId { get; } = Guid.NewGuid();
    public AgentWizardStep Step { get; set; }
    public IReadOnlyList<ConversationAgentCard> Agents { get; set; } = [];
    public HashSet<Guid> SelectedAgents { get; } = [];
    public ConversationRound? Round { get; set; }
    public ConversationDetail? RoundSource { get; set; }
    public List<ConversationFileChoice> EarlierFiles { get; } = [];
    public long? FilesBefore { get; set; }
    public IReadOnlyList<ConversationEvidence> Evidence { get; set; } = [];
    public ConversationKind Kind { get; set; }
    public string? Title { get; set; }
    public string? Query { get; set; }
    public ConversationTargetKind LinkSource { get; set; } = ConversationTargetKind.Project;
    public string SearchQuery => ConversationLinkSearch.Format(LinkSource, Query?.Trim() ?? string.Empty);
    public int TagCount { get; set; } = 1;
    public List<ConversationPerson> Recipients { get; } = [];
    public IReadOnlyList<ConversationPerson> People { get; set; } = [];
    public IReadOnlyList<ConversationLink> Links { get; set; } = [];
    public ConversationHitPage Results { get; set; } = new([], false);
    public ConversationChatHitPage ChatResults { get; set; } = new([], false);
    public ConversationResultTab ResultTab { get; set; } = ConversationResultTab.Messages;
    public ConversationResultTab AppliedTab { get; set; } = ConversationResultTab.Messages;
    public Guid ResultPosition { get; set; }
    public int PositionCapacity { get; set; }
    private int messageOffset;
    private int chatOffset;
    public int HitOffset {
        get => ResultTab == ConversationResultTab.Chats ? chatOffset : messageOffset;
        set {
            if (ResultTab == ConversationResultTab.Chats) {
                chatOffset = value;
            } else {
                messageOffset = value;
            }
        }
    }
    public void ResetPages() {
        chatOffset = 0;
        messageOffset = 0;
        ChatResults = new([], false);
        Results = new([], false);
    }
    public void RestorePages(int messages, int chats) {
        messageOffset = messages;
        chatOffset = chats;
    }
    public ConversationTagDraft Tags { get; } = new();
    public ConversationTagMatch Match { get; set; }
    public IReadOnlyList<string> AppliedTags { get; set; } = [];
    public ConversationTagMatch AppliedMatch { get; set; }
    public bool HasCurrentHits => Searched && AppliedTab == ResultTab && IsSearch(AppliedMatch, AppliedTags);
    public bool IsSearch(ConversationTagMatch match, IReadOnlyList<string> tags) =>
        Match == match && string.IsNullOrWhiteSpace(Tags.Pending) && Tags.Selected.SequenceEqual(tags);
    public bool Searched { get; set; }
    public string AppliedQuery { get; set; } = string.Empty;
    public bool Unconfirmed { get; set; }
}

public interface IPrivateConversationsView {
    bool IsPersonal { get; }
    Task ConfirmAgentsAsync(ConversationPicker picker);
    Task ReviewRoundAsync(ConversationPicker picker, int quoteLimit, Guid? toggleFile = null);
    Task EarlierFilesAsync(ConversationPicker picker);
    ConversationPerson? Actor { get; }
    IReadOnlyList<ConversationSummary> Items { get; }
    ConversationSummary? Invitation { get; }
    ConversationDetail? Detail { get; }
    Guid? Anchor { get; }
    long JumpVersion { get; }
    ConversationPosition? Position { get; }
    void Remember(Guid membershipId, Guid? messageId, double offset);
    ConversationComposer? Composer { get; }
    ConversationPicker Picker { get; }
    ConversationPicker? SearchPanel => Picker.Panel == ConversationPanel.Search ? Picker : null;
    bool RestoringSearch => false;
    bool Archived { get; }
    int Offset { get; }
    bool Loading { get; }
    bool Saving { get; }
    bool Dirty { get; }
    string? Error { get; }
    Task RefreshAsync();
    Task SelectAsync(Guid? conversationId, Guid? messageId = null);
    Task ListAsync(bool archived, int offset);
    Task PageAsync(ConversationDetail detail, CollaborationMessageWindow window);
    Task ShowAsync(ConversationPanel panel, ConversationEntry? entry = null);
    Task FindAsync(ConversationPicker picker, int hitOffset = 0);
    Task<IReadOnlyList<string>> SuggestTagsAsync(string prefix, CancellationToken token);
    Task StartAsync(ConversationPicker picker);
    Task ChangeAsync(ConversationSummary summary, ConversationMembershipChange change, Guid? userId = null, Guid? targetMembershipId = null);
    Task SendAsync(ConversationComposer composer);
    Task MarkReadAsync(ConversationDetail detail);
    Task ArchiveAsync(ConversationSummary summary);
    Task OpenLinkAsync(ConversationEntry entry);
    Task TagAsync(ConversationPicker picker);
    void Discard(ConversationComposer composer);
}
