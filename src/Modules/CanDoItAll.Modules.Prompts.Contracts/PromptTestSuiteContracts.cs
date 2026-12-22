using System.ComponentModel;
using System.Text.Json.Serialization;

namespace CanDoItAll.Modules.Prompts;

public static class PromptTestSuiteLimits {
    public const int MaximumTitleLength = 200;
    public const int MaximumCases = 1000;
    public const int MaximumFileBytes = 1024 * 1024;
    public const int MaximumSuiteBytes = 3 * MaximumFileBytes;
    public const int MaximumInputLength = 32768;
    public const int MaximumContentLength = 1_048_576;
    public const int MaximumPageSize = 100;
}

[Description("One ordered text input and its private answer key. An empty key permits observation without grading.")]
public sealed record PromptTestCase(
    [property: JsonRequired, Description("Stable nonempty case ID, unique within this suite.")] Guid CaseId,
    [property: JsonRequired, Description("Complete text input of up to 32768 characters, preserving whitespace.")] string Input,
    [property: JsonRequired, Description("Up to 64 distinct alternatives. The key is separate from the input.")] IReadOnlyList<PromptExpectedAnswer> Answers,
    [property: Description("Answer comparison policy. Defaults to exact ordinal comparison.")] PromptAnswerMatch Match = PromptAnswerMatch.Exact,
    [property: Description("Optional immutable FullPrompt version whose content exactly matches the input.")] Guid? PromptVersionId = null,
    [property: Description("Optional family identifier grouping translations or variants within one partition.")] string? Family = null,
    [property: Description("Optional language tag, for example cs or en.")] string? Language = null,
    [property: Description("Partition used for training, calibration or testing. Defaults to independent test.")] PromptCasePartition Partition = PromptCasePartition.Test,
    [property: Description("Positive relative weight in experiment scores, up to 1000.")] decimal Weight = 1,
    [property: Description("Optional immutable file included in this case.")] PromptCaseAttachment? Attachment = null);

[Description("Complete ordered test suite content, limited to 1048576 characters of title, inputs and answer text combined.")]
public sealed record PromptTestSuiteContent(
    [property: JsonRequired, Description("Nonblank suite title of up to 200 characters.")] string Title,
    [property: JsonRequired, Description("One to 1000 cases in evaluation order.")] IReadOnlyList<PromptTestCase> Cases,
    [property: Description("Unverified provenance supplied by the author, excluded from model calls.")] string? Source = null,
    [property: Description("Author-declared terms of use.")] string? License = null);

[Description("Dataset partition. 0 Test, 1 Calibration, 2 Training.")]
public enum PromptCasePartition {
    Test, Calibration, Training
}

[Description("File content frozen with this publication. Only the content reaches inference. Up to 1 MiB per case and 3 MiB per suite.")]
public sealed record PromptCaseAttachment(
    [property: JsonRequired, Description("Media type. Accepts image/png, image/jpeg or text/plain in UTF-8.")] string MediaType,
    [property: JsonRequired, Description("Complete binary file encoded as Base64.")] byte[] Data,
    [property: Description("Lowercase SHA-256 content ID. Calculated on save when omitted.")] string? Sha256 = null);

[Description("The current state of one private suite, excluding its prompts and answer keys.")]
public sealed record PromptTestSuiteSummary(
    [property: Description("Stable suite ID for the current owner.")] Guid SuiteId,
    [property: Description("Current draft title.")] string Title,
    [property: Description("Optimistic concurrency token for the next save or publication.")] int Revision,
    [property: Description("Highest published version number, or zero before the first publication.")] int LatestVersion,
    [property: Description("Whether a draft has been saved since the last publication.")] bool HasUnpublishedChanges,
    [property: Description("Number of cases in the current draft.")] int CaseCount,
    [property: Description("UTC timestamp of the last save or publication.")] DateTimeOffset UpdatedAtUtc);

[Description("A page of the caller's test suites, most recently changed first.")]
public sealed record PromptTestSuitePage(
    [property: Description("Requested page without inputs or answer keys.")] IReadOnlyList<PromptTestSuiteSummary> Items,
    [property: Description("Total number of suites available to the caller.")] int TotalCount);

[Description("Current suite metadata with either the editable draft or one immutable published version.")]
public sealed record PromptTestSuiteSnapshot(
    [property: Description("Current suite state, even when inspecting an older version.")] PromptTestSuiteSummary Summary,
    [property: Description("Complete content for the requested draft or version.")] PromptTestSuiteContent Content,
    [property: Description("Published version number, or null for the current draft.")] int? Version);

[Description("Create a private suite or replace its entire draft using the last observed revision.")]
public sealed record SavePromptTestSuite(
    [property: JsonRequired, Description("New client-generated ID on creation, otherwise the existing suite ID.")] Guid SuiteId,
    [property: JsonRequired, Description("Zero to create, otherwise the exact current revision.")] int ExpectedRevision,
    [property: JsonRequired, Description("Complete replacement draft including all case IDs and alternatives.")] PromptTestSuiteContent Content);

[Description("Publish the saved draft as a new immutable version. Unsaved edits are excluded.")]
public sealed record PublishPromptTestSuite(
    [property: JsonRequired, Description("Existing suite ID matching the route.")] Guid SuiteId,
    [property: JsonRequired, Description("Positive revision of the saved draft to publish.")] int ExpectedRevision);

public enum PromptTestSuiteFailure {
    Invalid,
    NotFound,
    Conflict
}

public sealed class PromptTestSuiteException(PromptTestSuiteFailure failure, string message)
    : InvalidOperationException(message) {
    public PromptTestSuiteFailure Failure { get; } = failure;
}

public interface IPromptTestSuiteService {
    Task<PromptTestSuitePage> ListAsync(int offset, int limit, CancellationToken cancellationToken = default);

    Task<PromptTestSuiteSnapshot> GetAsync(Guid suiteId, int? version = null, CancellationToken cancellationToken = default);

    Task<PromptTestSuiteSnapshot> SaveAsync(SavePromptTestSuite request, CancellationToken cancellationToken = default);

    Task<PromptTestSuiteSnapshot> PublishAsync(PublishPromptTestSuite request, CancellationToken cancellationToken = default);
}
