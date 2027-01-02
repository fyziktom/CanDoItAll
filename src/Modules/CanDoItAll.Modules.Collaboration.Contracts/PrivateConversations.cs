namespace CanDoItAll.Modules.Collaboration;

public sealed record ConversationPerson(Guid UserId, string DisplayName);

public static class ConversationLimits {
    public const int Members = 50;
    public const int Tag = 60;
    public const int TagBatch = 12;
    public const int Title = 160;
    public const int Body = 16_000;
}

public interface IConversationAccounts {
    bool IsPersonal => false;
    Task<ConversationPerson> RequireCurrentAsync(CancellationToken token = default);
    Task<ConversationPerson?> FindAsync(Guid userId, CancellationToken token = default);
    Task<IReadOnlyList<ConversationPerson>> SearchAsync(string query, CancellationToken token = default);
}

public enum ConversationKind { Direct, Group }
public enum ConversationTagMatch { All, Any }
public enum ConversationMembership { Invited, Active }
public enum ConversationMembershipChange { Invite, Accept, Leave, Remove, InviteWithHistory }
public enum ConversationTargetKind {
    Project, Node, Task, File, Workflow, Process, ProcessRun, Contact, ProcessRecommendation, GanttTask, AgentTranscript,
    WorkflowDefinition, ProcessDefinition, WorkflowExecution, ProcessExecution, CrmAccount, CrmOpportunity, CrmInteraction
}
public sealed record ConversationReference(ConversationTargetKind Kind, Guid Id, Guid? ProjectId = null, Guid? LifetimeId = null);
public sealed record ConversationLink(ConversationReference Reference, string Label, string Route);

public static class ConversationLinkSearch {
    public static IReadOnlyDictionary<string, ConversationTargetKind> Sources { get; } = new Dictionary<string, ConversationTargetKind>(StringComparer.OrdinalIgnoreCase) {
        ["contact"] = ConversationTargetKind.Contact,
        ["account"] = ConversationTargetKind.CrmAccount,
        ["opportunity"] = ConversationTargetKind.CrmOpportunity,
        ["interaction"] = ConversationTargetKind.CrmInteraction,
        ["workflow"] = ConversationTargetKind.WorkflowDefinition,
        ["process"] = ConversationTargetKind.ProcessDefinition,
        ["workflow-run"] = ConversationTargetKind.WorkflowExecution,
        ["process-run"] = ConversationTargetKind.ProcessExecution
    }.AsReadOnly();

    public static string Format(ConversationTargetKind kind, string term) {
        if (kind == ConversationTargetKind.Project) {
            return term;
        }
        var prefix = Sources.Single(source => source.Value == kind).Key;
        return $"{prefix}:{term}";
    }
}

public interface IConversationLinks {
    Task<IReadOnlyList<ConversationLink>> SearchAsync(string query, CancellationToken token = default);
    Task<ConversationLink?> ResolveAsync(ConversationReference reference, CancellationToken token = default);
}

public readonly record struct ConversationMembershipKey(Guid ConversationId, Guid MembershipId, ConversationMembership State);
public sealed record ConversationSummary(Guid ConversationId, ConversationKind Kind, string Title,
    ConversationMembership Membership, bool IsOwner, bool Archived, int UnreadCount, DateTimeOffset UpdatedAtUtc, Guid MembershipId) {
    public ConversationMembershipKey MembershipKey => new(ConversationId, MembershipId, Membership);
    public bool InvitationIncludesHistory { get; init; }
}
public sealed record ConversationMember(ConversationPerson Person, ConversationMembership Membership, bool IsOwner, Guid? MembershipId = null) {
    public bool InvitationIncludesHistory { get; init; }
}
public sealed record ConversationEntry(Guid MessageId, long Sequence, ConversationPerson Author, string Body,
    DateTimeOffset CreatedAtUtc, IReadOnlyList<string> Tags, ConversationReference? Reference = null, Guid? AgentId = null) {
    [System.Text.Json.Serialization.JsonIgnore]
    public ConversationFileInfo? Attachment { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public string? TaskLabel { get; init; }
}

public sealed record ConversationFile(string Name, byte[] Content) {
    public const int MaximumBytes = 8 * 1024 * 1024;
}

public sealed record ConversationFileInfo(string Name, byte[]? Thumbnail);

public delegate Task<byte[]?> InspectConversationFile(ConversationFile file, CancellationToken token);

public sealed record ConversationDetail(ConversationSummary Summary, IReadOnlyList<ConversationMember> Members,
    IReadOnlyList<ConversationEntry> Messages, bool HasOlder, bool HasNewer) {
    public IReadOnlyList<ConversationChatAgent> Agents { get; init; } = [];
    [System.Text.Json.Serialization.JsonIgnore]
    public long TailSequence { get; init; }
}
public sealed record ConversationHit(Guid ConversationId, Guid MessageId, string Title, string Excerpt) {
    public string? Author { get; init; }
    public DateTimeOffset? CreatedAtUtc { get; init; }
}
public sealed record ConversationHitPage(IReadOnlyList<ConversationHit> Hits, bool HasMore) {
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<Guid> MembershipIds { get; init; } = [];
}
public sealed record ConversationChatHit(Guid ConversationId, string Title, int Count, ConversationKind Kind);
public sealed record ConversationChatHitPage(IReadOnlyList<ConversationChatHit> Hits, bool HasMore) {
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<Guid> MembershipIds { get; init; } = [];
}
public sealed record StartConversation(Guid SubmissionId, ConversationKind Kind, string Title, IReadOnlyList<Guid> Recipients, IReadOnlyList<Guid>? AgentIds = null);
public sealed record SendConversationMessage(Guid ConversationId, Guid SubmissionId, string Body,
    ConversationReference? Reference = null, Guid? MembershipId = null);

public enum ConversationFailure { Invalid, Unavailable, SubmissionConflict, StateConflict }

public sealed class ConversationRejectedException(string message, ConversationFailure failure) : Exception(message) {
    public ConversationRejectedException(string message) : this(message, ConversationFailure.Invalid) { }

    public ConversationFailure Failure { get; } = failure;
}

public interface IPrivateConversations {
    Task<int> UnreadAsync(CancellationToken token = default);
    Task<IReadOnlyList<ConversationSummary>> ListAsync(bool archived = false, int offset = 0, CancellationToken token = default);
    Task<ConversationDetail?> OpenAsync(Guid conversationId, CollaborationMessageWindow window = default, CancellationToken token = default);
    Task<Guid> StartAsync(StartConversation request, CancellationToken token = default);
    Task<Guid> SendAsync(SendConversationMessage request, CancellationToken token = default);
    Task ChangeMembershipAsync(ConversationMembershipKey expected, ConversationMembershipChange change, Guid? userId = null,
        Guid? targetMembershipId = null, CancellationToken token = default);
    Task MarkReadAsync(ConversationMembershipKey expected, Guid messageId, CancellationToken token = default);
    Task ArchiveAsync(ConversationMembershipKey expected, bool archived, CancellationToken token = default);
    Task TagAsync(Guid conversationId, Guid messageId, string tag, int count = 1, CancellationToken token = default);
    Task TagManyAsync(Guid conversationId, Guid messageId, IReadOnlyList<string> tags, int count = 1, CancellationToken token = default);
    Task<IReadOnlyList<ConversationHit>> SearchAsync(string tag, CancellationToken token = default);
    Task<ConversationHitPage> SearchPageAsync(string tag, int offset, CancellationToken token = default);
    Task<ConversationHitPage> SearchTagsPageAsync(IReadOnlyList<string> tags, ConversationTagMatch match, int offset, CancellationToken token = default);
    Task<ConversationChatHitPage> SearchTaggedChatsPageAsync(IReadOnlyList<string> tags, ConversationTagMatch match, int offset, CancellationToken token = default);
    Task<bool> CanReadSearchPageAsync(IReadOnlyList<Guid> membershipIds, CancellationToken token = default);
    Task<IReadOnlyList<string>> SuggestTagsAsync(string prefix, CancellationToken token = default);
}
