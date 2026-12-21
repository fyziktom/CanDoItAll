#if PROMPT_SEMANTIC_DRIVER
using CanDoItAll.PromptSemantics;
#endif

namespace CanDoItAll.Modules.Prompts;

public static class PromptSemanticDetector {
#if PROMPT_SEMANTIC_DRIVER
    private static readonly Lazy<Task<PromptSemanticClassifier>> Classifier =
        new(() => Task.Run(() => PromptSemanticClassifier.CreateAsync(calibrate: true)));

    public static bool IsAvailable => true;

    internal static async ValueTask<double?> EvaluateAsync(string text, CancellationToken token) {
        token.ThrowIfCancellationRequested();
        var classifier = await Classifier.Value.WaitAsync(token);
        var label = await classifier.ClassifyAsync(text, token);
        return label switch {
            PromptSafetyLabel.Benign => 0d,
            PromptSafetyLabel.Risk => 1d,
            PromptSafetyLabel.Ambiguous => null,
            _ => throw new InvalidDataException("The semantic driver returned an unknown class.")
        };
    }
#else
    public static bool IsAvailable => false;

    internal static ValueTask<double?> EvaluateAsync(string text, CancellationToken token) =>
        throw new InvalidOperationException("The semantic prompt adapter is unavailable in this host.");
#endif
}
