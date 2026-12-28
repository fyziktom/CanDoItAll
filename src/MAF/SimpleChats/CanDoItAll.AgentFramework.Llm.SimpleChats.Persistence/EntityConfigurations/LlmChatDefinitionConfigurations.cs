using System.Text.Json;
using CanDoItAll.AgentFramework.Llm.Abstractions;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Definitions;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CanDoItAll.AgentFramework.Llm.SimpleChats.Persistence.EntityConfigurations;

internal sealed class LlmChatDefinitionConfiguration : IEntityTypeConfiguration<LlmChatDefinitionRow>
{
    public void Configure(EntityTypeBuilder<LlmChatDefinitionRow> builder)
    {
        builder.ToTable("LlmChats_Definitions");
        builder.Property(row => row.Voice).HasColumnType("jsonb").HasConversion(
            voice => JsonSerializer.Serialize(voice, JsonSerializerOptions.Web),
            json => ReadVoice(json));
        builder.HasKey(row => row.Id);
        builder.Property(row => row.Name).HasMaxLength(LlmChatDefinitionValidation.MaximumNameLength).IsRequired();
        builder.Property(row => row.Summary).HasMaxLength(LlmChatDefinitionValidation.MaximumSummaryLength).IsRequired();
        builder.Property(row => row.AvatarImageUrl).IsRequired();
        builder.Property(row => row.ConcurrencyToken).IsConcurrencyToken();
        builder.HasIndex(row => new { row.Status, row.Name });
    }

    private static LlmChatVoiceSettings ReadVoice(string json) {
        var voice = JsonSerializer.Deserialize<LlmChatVoiceSettings>(json, JsonSerializerOptions.Web)
            ?? throw new InvalidDataException("Stored Simple Chat voice settings are empty.");
        voice.Validate();
        return voice;
    }
}

internal sealed class LlmChatDefinitionRevisionConfiguration : IEntityTypeConfiguration<LlmChatDefinitionRevisionRow>
{
    public void Configure(EntityTypeBuilder<LlmChatDefinitionRevisionRow> builder)
    {
        builder.ToTable("LlmChats_DefinitionRevisions");
        builder.HasKey(row => new { row.DefinitionId, row.Revision });
        builder.Property(row => row.Name).HasMaxLength(LlmChatDefinitionValidation.MaximumNameLength).IsRequired();
        builder.Property(row => row.Summary).HasMaxLength(LlmChatDefinitionValidation.MaximumSummaryLength).IsRequired();
        builder.Property(row => row.AvatarImageUrl).IsRequired();
        builder.Property(row => row.SystemPrompt).HasMaxLength(LlmMessage.MaximumTextLength).IsRequired();
        builder.Property(row => row.ProviderName).HasMaxLength(LlmChatDefinitionValidation.MaximumProviderNameLength).IsRequired();
        builder.Property(row => row.Model).HasMaxLength(LlmChatDefinitionValidation.MaximumModelLength).IsRequired();
        builder.Property(row => row.ModelParameterConfigurationJson).IsRequired();
        builder.Property(row => row.ResponseSchemaJson).IsRequired();
        builder.Property(row => row.ResponseSchemaName).HasMaxLength(LlmChatDefinitionValidation.MaximumSchemaNameLength).IsRequired();
        builder.Property(row => row.ResponseSchemaDescription).HasMaxLength(LlmChatDefinitionValidation.MaximumSchemaDescriptionLength).IsRequired();
        builder.Property(row => row.SettingsFingerprint).HasMaxLength(64).IsFixedLength().IsRequired();
        builder.Property(row => row.Reason).HasMaxLength(LlmChatDefinitionValidation.MaximumRevisionReasonLength).IsRequired();
        builder.HasOne<LlmChatDefinitionRow>()
            .WithMany()
            .HasForeignKey(row => row.DefinitionId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(row => row.ProviderProfileId);
    }
}

internal sealed class LlmChatDefinitionTagConfiguration : IEntityTypeConfiguration<LlmChatDefinitionTagRow>
{
    public void Configure(EntityTypeBuilder<LlmChatDefinitionTagRow> builder)
    {
        builder.ToTable("LlmChats_DefinitionTags");
        builder.HasKey(row => new { row.DefinitionId, row.Tag });
        builder.Property(row => row.Tag).HasMaxLength(100).IsRequired();
        builder.HasOne<LlmChatDefinitionRow>()
            .WithMany()
            .HasForeignKey(row => row.DefinitionId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(row => row.Tag);
    }
}
