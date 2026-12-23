using Microsoft.EntityFrameworkCore;

namespace CanDoItAll.Modules.Prompts;

public sealed class PromptsDbContext(DbContextOptions<PromptsDbContext> options) : DbContext(options) {
    protected override void OnModelCreating(ModelBuilder modelBuilder) {
        modelBuilder.ApplyConfiguration(new PromptArtifactConfiguration());
        modelBuilder.ApplyConfiguration(new PromptVersionConfiguration());
        modelBuilder.ApplyConfiguration(new PromptCollectionConfiguration());
        modelBuilder.ApplyConfiguration(new PromptTagConfiguration());
        modelBuilder.ApplyConfiguration(new PromptArtifactTagConfiguration());
        modelBuilder.ApplyConfiguration(new PromptSupportedProviderModelConfiguration());
        modelBuilder.ApplyConfiguration(new PromptSupportedConsumerConfiguration());
        modelBuilder.ApplyConfiguration(new PromptTemplateTokenConfiguration());
        modelBuilder.ApplyConfiguration(new PromptCompatibilityWarningPreferenceConfiguration());
        modelBuilder.ApplyConfiguration(new PromptUsageRecordConfiguration());
        modelBuilder.ApplyConfiguration(new PromptTestSuiteConfiguration());
        modelBuilder.ApplyConfiguration(new PromptTestSuiteVersionConfiguration());
        modelBuilder.ApplyConfiguration(new PromptChangeConfiguration());
        modelBuilder.ApplyConfiguration(new PromptExperimentConfiguration());
        modelBuilder.ApplyConfiguration(new PromptExperimentSlotConfiguration());
        modelBuilder.ApplyConfiguration(new PromptPolicyConfiguration());
        modelBuilder.ApplyConfiguration(new PromptPolicyAuthorityConfiguration());
        modelBuilder.ApplyConfiguration(new PromptPolicyHostConfiguration());
        modelBuilder.ApplyConfiguration(new PromptEffectConfiguration());
        modelBuilder.ApplyConfiguration(new InferenceAdmissionConfiguration());
        modelBuilder.ApplyConfiguration(new PromptInspectionConfiguration());
        modelBuilder.ApplyConfiguration(new PromptClassifierConfiguration());
        base.OnModelCreating(modelBuilder);
    }
}
