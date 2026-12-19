namespace CanDoItAll.Modules.AgentFramework.ProviderManagement;

public sealed class ProviderInitializationOptions {
    public const string SectionName = "AgentFramework:Providers";

    public bool SeedDefaults { get; set; } = true;

    public int? ImportedInferenceTimeoutSeconds {
        get;
        set => field = value is null or >= 5 and <= 600
            ? value
            : throw new ArgumentOutOfRangeException(nameof(ImportedInferenceTimeoutSeconds),
                "The imported provider inference timeout must be between 5 and 600 seconds.");
    }
}
