namespace CanDoItAll.Modules.Prompts;

public enum PromptOverviewAxis {
    Source,
    Tag,
    Phase
}

public sealed record PromptOverviewRequest(
    PromptOverviewAxis Axis = PromptOverviewAxis.Source,
    string? Group = null,
    string Search = "",
    int PageIndex = 0,
    PromptArtifactStatus? Status = null) {
    public const int PageSize = 10;
    public const int MaximumSearchLength = 200;
}

public sealed record PromptOverviewGroup(string Name, int Count, int Drafts, int Parts);

public sealed record PromptOverviewMember(
    Guid Id, string Title, PromptGalleryItemKind Kind, PromptArtifactStatus Status, int Version, DateTimeOffset UpdatedAtUtc);

public sealed record PromptGalleryOverview(
    PromptOverviewRequest Request,
    DateTimeOffset AsOfUtc,
    int Archived,
    int Active,
    int Drafts,
    int Parts,
    int Matches,
    IReadOnlyList<PromptOverviewGroup> Groups,
    IReadOnlyList<PromptOverviewMember> Members);

public interface IPromptGalleryOverviewService {
    Task<PromptGalleryOverview> ReadAsync(PromptOverviewRequest request, CancellationToken cancellationToken = default);
}
