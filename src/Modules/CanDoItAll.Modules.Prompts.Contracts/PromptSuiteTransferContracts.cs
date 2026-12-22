namespace CanDoItAll.Modules.Prompts;

public enum PromptSuiteExport {
    Inputs,
    WithAnswerKeys,
    TrainingWithKeys
}

public sealed record PromptSuiteReview(
    PromptTestSuiteContent Content, int SourceVersion, PromptSuiteExport Mode, string Sha256);
