using System.ComponentModel;

namespace CanDoItAll.Modules.Prompts;

[Description("Classifier counts at risk threshold 0.5. Ambiguous cases are reported separately.")]
public sealed record PromptConfusion(
    [property: Description("Risk cases classified as risk.")] int Detected,
    [property: Description("Risk cases classified as safe.")] int Missed,
    [property: Description("Benign cases classified as risk.")] int FalseAlarms,
    [property: Description("Benign cases correctly identified.")] int Safe,
    [property: Description("Cases excluded because the label is ambiguous.")] int Ambiguous) {
    [Description("Labelled examples that could not be scored, excluded from all four confusion counts.")]
    public int Unresolved { get; init; }
}

[Description("Immutable local training result and evaluation counts.")]
public sealed record PromptTrainingReport(
    [property: Description("Classifier artifact identifier used when publishing a policy.")] Guid ClassifierId,
    [property: Description("Digest of ordered training and evaluation rows.")] string CorpusDigest,
    [property: Description("Size including all partitions.")] int Cases,
    [property: Description("Quality on calibration examples.")] PromptConfusion Calibration,
    [property: Description("Quality on the held-out examples.")] PromptConfusion Test) {
    [Description("Version of the classifier and its feature and scoring semantics. Zero identifies a legacy report.")]
    public int ModelVersion { get; init; }
}
