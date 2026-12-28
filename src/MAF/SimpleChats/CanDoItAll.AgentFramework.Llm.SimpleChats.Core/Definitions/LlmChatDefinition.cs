using System.ComponentModel;
using System.Text.Json.Serialization;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Common;
using CanDoItAll.AgentFramework.Models;

namespace CanDoItAll.AgentFramework.Llm.SimpleChats.Definitions;

/// <summary>
/// Lifecycle status of an LLM Chat definition, written in HTTP responses as a camel-case JSON string: <c>draft</c>
/// (created, cannot start conversations yet), <c>active</c> (starts conversations and turns), <c>suspended</c>
/// (temporarily starts neither; can be reactivated) or <c>archived</c> (final and read-only). Draft can become active
/// or archived, active can become suspended or archived, and suspended can become active or archived.
/// </summary>
public enum LlmChatDefinitionStatus
{
    Draft,
    Active,
    Suspended,
    Archived
}

[Description("Microphone preferences for the definition, shared by new and existing conversations independently of their pinned model revision.")]
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record LlmChatVoiceSettings(
    [property: JsonRequired, Description("Enable microphone dictation for this Simple Chat. Disabled by default.")] bool IsEnabled,
    [property: Description("An enabled transcription service with an explicit model and provider profile. Omission is valid only when dictation is disabled.")] AgentVoiceRoute? Microphone = null,
    [property: Description("True sends a completed recording immediately. False keeps the text for review. Null or omission inherits the workspace preference.")] bool? AutoSendRecording = null) {
    public void Validate() {
        if (Microphone is null && !IsEnabled) {
            return;
        }
        if (Microphone is not { IsEnabled: true, Model.Length: > 0 }) {
            throw new ArgumentException("Choose a microphone provider and transcription model.");
        }
        try {
            new AgentVoiceRouting { Microphone = Microphone }.Validate();
        } catch (InvalidOperationException error) {
            throw new ArgumentException(error.Message, nameof(Microphone), error);
        }
    }
}

public sealed record LlmChatDefinition
{
    public LlmChatDefinition(
        LlmChatDefinitionId id,
        string name,
        string summary,
        string avatarImageUrl,
        LlmChatDefinitionStatus status,
        LlmChatDefinitionRevisionNumber currentRevision,
        DateTimeOffset createdAtUtc,
        DateTimeOffset updatedAtUtc,
        long concurrencyToken,
        LlmChatVoiceSettings? voice = null)
    {
        if (id.Value == Guid.Empty)
        {
            throw new ArgumentException("A definition requires an id.", nameof(id));
        }

        if (currentRevision.Value < 1)
        {
            throw new ArgumentException("A definition requires a current revision.", nameof(currentRevision));
        }

        if (!Enum.IsDefined(status))
        {
            throw new ArgumentOutOfRangeException(nameof(status), status, "Unknown definition status.");
        }

        ArgumentOutOfRangeException.ThrowIfNegative(concurrencyToken);
        if (updatedAtUtc < createdAtUtc)
        {
            throw new ArgumentException("Updated time cannot precede created time.", nameof(updatedAtUtc));
        }

        voice?.Validate();
        Voice = voice;
        Id = id;
        Name = LlmChatDefinitionValidation.NormalizeRequired(
            name,
            LlmChatDefinitionValidation.MaximumNameLength,
            nameof(name));
        Summary = LlmChatDefinitionValidation.NormalizeOptional(
            summary,
            LlmChatDefinitionValidation.MaximumSummaryLength,
            nameof(summary));
        AvatarImageUrl = LlmChatDefinitionValidation.NormalizeAvatarImageUrl(avatarImageUrl);
        Status = status;
        CurrentRevision = currentRevision;
        CreatedAtUtc = createdAtUtc;
        UpdatedAtUtc = updatedAtUtc;
        ConcurrencyToken = concurrencyToken;
    }

    public LlmChatDefinitionId Id { get; }

    public string Name { get; }

    public string Summary { get; }

    public string AvatarImageUrl { get; }

    public LlmChatDefinitionStatus Status { get; }

    public LlmChatDefinitionRevisionNumber CurrentRevision { get; }

    public DateTimeOffset CreatedAtUtc { get; }

    public DateTimeOffset UpdatedAtUtc { get; }

    public long ConcurrencyToken { get; }

    public LlmChatVoiceSettings? Voice { get; }
}
