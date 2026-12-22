using System.ComponentModel;

namespace CanDoItAll.Modules.Prompts;

[Description("Source of an authenticated change, or an explicit internal, open API or packaged catalog origin.")]
public enum PromptActorKind {
    InternalService, Catalog, OpenApi, LocalOperator, User, Machine, Legacy, Administrator
}

[Description("Operation recorded in the transaction that changed the prompt or private suite.")]
public enum PromptChangeKind {
    Created, DraftSaved, Published, Imported, Archived, Restored, AddedToFavorites, RemovedFromFavorites,
    SuiteCreated, SuiteSaved, SuitePublished
}

[Description("A single committed change. Digests cover the prompt text or the serialized private test suite, including its answer key.")]
public sealed record PromptChange(
    [property: Description("Unique change identifier.")] Guid Id,
    [property: Description("UTC time at which the operation was staged.")] DateTimeOffset AtUtc,
    [property: Description("Stable prompt or suite identifier.")] Guid TargetId,
    [property: Description("Current name at the time of reading, when available.")] string? Title,
    [property: Description("Operation performed.")] PromptChangeKind Kind,
    [property: Description("Most recent publication at the time of the change. Zero means unpublished.")] int Version,
    [property: Description("Private draft revision after a suite operation.")] int? Revision,
    [property: Description("Identity class resolved by the host.")] PromptActorKind ActorKind,
    [property: Description("Stable account or credential identifier. Empty for operations without an account.")] string? ActorId,
    [property: Description("Display name recorded at write time for registered identities.")] string? ActorName,
    [property: Description("SHA-256 digest of previous text or suite content. Null for creation.")] string? PreviousDigest,
    [property: Description("SHA-256 digest of resulting text or suite content.")] string Digest);

[Description("Changes in reverse chronological order. The caller can request the next page when more is true.")]
public sealed record PromptChangePage(
    [property: Description("Committed changes in the requested scope.")] IReadOnlyList<PromptChange> Items,
    [property: Description("Whether additional changes exist.")] bool More) {
    public const int PageSize = 25;
}

public interface IPromptHistory {
    Task<PromptChangePage> GalleryAsync(Guid? promptId, int offset, CancellationToken cancellationToken);
    Task<PromptChangePage> SuiteAsync(Guid suiteId, int offset, CancellationToken cancellationToken);
}
