using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CanDoItAll.Modules.Prompts;

public static class PromptSuitePackage {
    public const int MaximumBytes = 8 * 1024 * 1024;
    private const string Format = "candoitall.prompt-suite";
    private const int SchemaVersion = 2;
    private const int MaximumTokens = 500_000;

    private static readonly JsonSerializerOptions Json = new() {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        MaxDepth = 8
    };

    private sealed record Envelope(Payload Payload, string Sha256);
    private sealed record Payload(string Format, int SchemaVersion, int Publication, string Title, Input[] Cases, Key[]? AnswerKeys,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Source = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? License = null);
    private sealed record Input(Guid CaseId, string Text,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Details? Details = null);
    private sealed record Details(string? Family, string? Language, PromptCasePartition Partition, decimal Weight,
        PromptCaseAttachment? Attachment);
    private sealed record Key(Guid CaseId, PromptAnswerMatch Match, IReadOnlyList<PromptExpectedAnswer> Answers);

    public static byte[] Export(PromptTestSuiteSnapshot snapshot, PromptSuiteExport mode) {
        if (snapshot.Version is not > 0 || !Enum.IsDefined(mode)) {
            throw Invalid("Choose a published suite and a supported export mode.");
        }
        var content = PromptTestSuiteService.PrepareContent(snapshot.Content);
        if (mode == PromptSuiteExport.TrainingWithKeys) {
            var training = content.Cases.Where(item => item.Partition == PromptCasePartition.Training).ToArray();
            if (training.Length == 0) {
                throw Invalid("There are no training cases in this version.");
            }
            content = content with { Cases = training };
        }
        var payload = new Payload(Format, SchemaVersion, snapshot.Version.Value, content.Title,
            content.Cases.Select(item => new Input(item.CaseId, item.Input,
                new(item.Family, item.Language, item.Partition, item.Weight, item.Attachment))).ToArray(),
            mode == PromptSuiteExport.Inputs ? null :
                content.Cases.Select(item => new Key(item.CaseId, item.Match, item.Answers)).ToArray(), content.Source, content.License);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new Envelope(payload, Fingerprint(payload)), Json);
        return bytes.Length <= MaximumBytes ? bytes : throw Invalid("The JSON package exceeds 8 MiB.");
    }

    public static PromptSuiteReview Review(ReadOnlySpan<byte> package) {
        if (package.Length is 0 or > MaximumBytes) {
            throw Invalid("Select a nonempty suite JSON file of at most 8 MiB.");
        }
        Envelope document;
        try {
            var reader = new Utf8JsonReader(package, new JsonReaderOptions { MaxDepth = Json.MaxDepth });
            var tokens = 0;
            while (reader.Read()) {
                if (++tokens > MaximumTokens) {
                    throw Invalid("The JSON package has too many elements.");
                }
            }
            document = JsonSerializer.Deserialize<Envelope>(package, Json) ?? throw Invalid("The package is empty.");
        } catch (JsonException) {
            throw Invalid("Invalid suite JSON. Use an unmodified export in the supported format.");
        }

        var payload = document.Payload;
        if (payload.Format != Format || payload.SchemaVersion is not (1 or SchemaVersion) || payload.Publication <= 0 ||
            payload.SchemaVersion == 1 && (payload.Source is not null || payload.License is not null)) {
            throw Invalid("Unsupported test suite format or publication number.");
        }
        if (payload.Cases.Length is < 1 or > PromptTestSuiteLimits.MaximumCases ||
            payload.AnswerKeys is { } keys && keys.Length != payload.Cases.Length) {
            throw Invalid("The package must contain a valid case list and either no keys or one key per case.");
        }
        var cases = new PromptTestCase[payload.Cases.Length];
        for (var i = 0; i < cases.Length; i++) {
            var input = payload.Cases[i] ?? throw Invalid("Missing test case.");
            var key = payload.AnswerKeys?[i];
            if (payload.AnswerKeys is not null && key?.CaseId != input.CaseId) {
                throw Invalid("Answer keys must match the case IDs in publication order.");
            }
            var detail = input.Details;
            if ((detail is null) != (payload.SchemaVersion == 1)) {
                throw Invalid("Invalid case metadata for this package version.");
            }
            cases[i] = new(input.CaseId, input.Text, key?.Answers ?? [], key?.Match ?? PromptAnswerMatch.Exact,
                Family: detail?.Family, Language: detail?.Language, Partition: detail?.Partition ?? PromptCasePartition.Test,
                Weight: detail?.Weight ?? 1, Attachment: detail?.Attachment);
        }
        var content = PromptTestSuiteService.PrepareContent(new(payload.Title, cases, payload.Source, payload.License));
        if (!string.Equals(document.Sha256, Fingerprint(payload), StringComparison.Ordinal)) {
            throw Invalid("The package checksum does not match its contents.");
        }
        var mode = payload.AnswerKeys is null ? PromptSuiteExport.Inputs : PromptSuiteExport.WithAnswerKeys;
        return new(content, payload.Publication, mode, document.Sha256);
    }

    private static string Fingerprint(Payload payload) =>
        Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(payload, Json)));

    private static PromptTestSuiteException Invalid(string message) => new(PromptTestSuiteFailure.Invalid, message);
}
