using CanDoItAll.Infrastructure.Search;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.Prompts;
using Microsoft.EntityFrameworkCore;

namespace CanDoItAll.Tests.Unit;

public sealed class PromptsDbContextTests {
    [Fact]
    public void Runtime_model_excludes_foreign_records_and_preserves_timestamp_concurrency() {
        using var context = new PromptsDbContext(new DbContextOptionsBuilder<PromptsDbContext>()
            .UseInMemoryDatabase($"prompts-model-{Guid.NewGuid():N}").Options);
        Assert.Equal(new[] {
            typeof(PromptArtifact), typeof(PromptVersion), typeof(PromptCollection), typeof(PromptTag),
            typeof(PromptArtifactTag), typeof(PromptSupportedProviderModel), typeof(PromptSupportedConsumer),
            typeof(PromptTemplateToken), typeof(PromptCompatibilityWarningPreference), typeof(PromptUsageRecord),
            typeof(PromptTestSuiteRecord), typeof(PromptTestSuiteVersionRecord), typeof(PromptChangeRecord),
            typeof(PromptExperimentRecord), typeof(PromptExperimentSlotRecord),
            typeof(PromptPolicyRecord), typeof(PromptInspectionRecord), typeof(PromptClassifierRecord),
            typeof(PromptPolicyAuthority), typeof(PromptPolicyHostRecord), typeof(PromptEffectRecord),
            typeof(InferenceAdmission)
        }.OrderBy(type => type.Name), context.Model.GetEntityTypes().Select(entity => entity.ClrType).OrderBy(type => type.Name));
        var tokens = context.Model.GetEntityTypes().SelectMany(entity => entity.GetProperties())
            .Where(property => property.IsConcurrencyToken).ToLookup(property => property.DeclaringType.ClrType);
        Assert.Equal(5, tokens.Count);
        Assert.Equal(new[] { nameof(InferenceAdmission.OperationId), nameof(InferenceAdmission.Status) },
            tokens[typeof(InferenceAdmission)].Select(property => property.Name).Order(StringComparer.Ordinal).ToArray());
        Assert.Equal(nameof(PromptExperimentRecord.RemoteJson), Assert.Single(tokens[typeof(PromptExperimentRecord)]).Name);
        Assert.Equal(nameof(PromptExperimentSlotRecord.Revision), Assert.Single(tokens[typeof(PromptExperimentSlotRecord)]).Name);
        Assert.Equal(nameof(PromptTestSuiteRecord.Revision), Assert.Single(tokens[typeof(PromptTestSuiteRecord)]).Name);
        var token = Assert.Single(tokens[typeof(PromptArtifact)]);
        Assert.Equal(nameof(PromptArtifact.UpdatedAtUtc), token.Name);
        Assert.Equal(typeof(DateTimeOffset), token.ClrType);
        Assert.Throws<InvalidOperationException>(() => context.Set<SearchDocument>().ToList());
        Assert.Throws<InvalidOperationException>(() => context.Set<Project>().ToList());
    }
}
