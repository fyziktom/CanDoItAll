using System.ComponentModel;
using System.Text.Json.Serialization;
using CanDoItAll.AgentFramework.Llm.Abstractions;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Common;

namespace CanDoItAll.AgentFramework.Llm.SimpleChats.Definitions;

[Description("Independent predicate per turn. The definition systemPrompt contains the question.")]
public sealed record LlmChatDecisionPreset(
    [property: JsonRequired, Description("Protocol of the approved model and provider binding.")] DecisionProtocol Protocol,
    [property: JsonRequired, Description("A probability at or above this value from zero to one means yes.")] double Threshold) {
    public const string QuestionId = "predicate";

    public void Validate(string question, LlmModelSettings settings, LlmResponseFormat? format) {
        if (!Enum.IsDefined(Protocol) || !double.IsFinite(Threshold) || Threshold is < 0 or > 1) {
            throw new ArgumentException("Choose a decision protocol and a threshold between zero and one.");
        }
        if (format is not null || settings.Temperature.HasValue || settings.ThinkingEffort.HasValue ||
            settings.MaxOutputTokens.HasValue || !string.IsNullOrWhiteSpace(settings.ModelParameterConfigurationJson)) {
            throw new ArgumentException("Decision presets cannot use generation parameters or output schemas.");
        }
        DecisionQuestionPolicy.Validate([new(QuestionId, question)]);
    }
}

public sealed record LlmChatDefinitionRevision
{
    public LlmChatDefinitionRevision(
        LlmChatDefinitionId definitionId,
        LlmChatDefinitionRevisionNumber revision,
        string name,
        string summary,
        string avatarImageUrl,
        string systemPrompt,
        Guid providerProfileId,
        ProviderKind providerKind,
        string providerName,
        string model,
        LlmModelSettings settings,
        TimeSpan? timeout,
        LlmResponseFormat? responseFormat,
        DateTimeOffset createdAtUtc,
        string reason,
        LlmChatDecisionPreset? decision = null)
    {
        if (definitionId.Value == Guid.Empty)
        {
            throw new ArgumentException("A definition revision requires a definition id.", nameof(definitionId));
        }

        if (revision.Value < 1)
        {
            throw new ArgumentException("A definition revision requires a positive revision number.", nameof(revision));
        }

        ArgumentOutOfRangeException.ThrowIfEqual(providerProfileId, Guid.Empty);
        if (!Enum.IsDefined(providerKind))
        {
            throw new ArgumentOutOfRangeException(nameof(providerKind), providerKind, "Unknown provider kind.");
        }

        ArgumentNullException.ThrowIfNull(systemPrompt);
        LlmChatDefinitionValidation.ValidateSettings(settings, timeout);
        if (systemPrompt.Length > LlmMessage.MaximumTextLength)
        {
            throw new ArgumentException(
                $"A system prompt cannot exceed {LlmMessage.MaximumTextLength} characters.",
                nameof(systemPrompt));
        }

        decision?.Validate(systemPrompt, settings, responseFormat);
        Decision = decision;
        DefinitionId = definitionId;
        Revision = revision;
        Name = LlmChatDefinitionValidation.NormalizeRequired(
            name,
            LlmChatDefinitionValidation.MaximumNameLength,
            nameof(name));
        Summary = LlmChatDefinitionValidation.NormalizeOptional(
            summary,
            LlmChatDefinitionValidation.MaximumSummaryLength,
            nameof(summary));
        AvatarImageUrl = LlmChatDefinitionValidation.NormalizeAvatarImageUrl(avatarImageUrl);
        SystemPrompt = systemPrompt;
        ProviderProfileId = providerProfileId;
        ProviderKind = providerKind;
        ProviderName = LlmChatDefinitionValidation.NormalizeRequired(
            providerName,
            LlmChatDefinitionValidation.MaximumProviderNameLength,
            nameof(providerName));
        Model = LlmChatDefinitionValidation.NormalizeRequired(
            model,
            LlmChatDefinitionValidation.MaximumModelLength,
            nameof(model));
        Settings = settings;
        Timeout = timeout;
        ResponseFormat = responseFormat;
        CreatedAtUtc = createdAtUtc;
        Reason = LlmChatDefinitionValidation.NormalizeOptional(
            reason,
            LlmChatDefinitionValidation.MaximumRevisionReasonLength,
            nameof(reason));
        SettingsFingerprint = LlmChatFingerprints.CreateSettings(
            providerProfileId,
            providerKind,
            Model,
            settings,
            timeout,
            responseFormat,
            decision);
    }

    public LlmChatDefinitionId DefinitionId { get; }

    public LlmChatDefinitionRevisionNumber Revision { get; }

    public string Name { get; }

    public string Summary { get; }

    public string AvatarImageUrl { get; }

    public string SystemPrompt { get; }

    public Guid ProviderProfileId { get; }

    public ProviderKind ProviderKind { get; }

    public string ProviderName { get; }

    public string Model { get; }

    public LlmChatDecisionPreset? Decision { get; }

    public LlmModelSettings Settings { get; }

    public TimeSpan? Timeout { get; }

    public LlmResponseFormat? ResponseFormat { get; }

    public LlmChatSettingsFingerprint SettingsFingerprint { get; }

    public DateTimeOffset CreatedAtUtc { get; }

    public string Reason { get; }
}
