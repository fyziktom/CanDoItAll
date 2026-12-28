using System.Collections.Immutable;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Definitions;
using CanDoItAll.AgentFramework.Llm.SimpleChats.UI;
using System.Text.Json;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Common;
using CanDoItAll.Components.BaseLib;
using CanDoItAll.RemoteInstances;

namespace CanDoItAll.AgentFramework.Llm.SimpleChats.Components;

internal static class LlmChatDefinitionEditorForm {
    public static DefinitionEditorValues From(LlmChatDefinitionEditor editor) {
        ArgumentNullException.ThrowIfNull(editor);
        return new() {
            Name = editor.Definition.Name,
            Summary = editor.Definition.Summary,
            AvatarImageUrl = editor.Definition.AvatarImageUrl,
            SystemPrompt = editor.SystemPrompt,
            Voice = editor.Voice is { } voice ? new(voice.IsEnabled, voice.Microphone is { } mic ? ToPresentation(mic) : null,
                voice.Microphone?.Language ?? "", voice.AutoSendRecording) : new(),
            Mode = editor.Definition.Decision is null ? DefinitionEditorMode.Chat : DefinitionEditorMode.Decision,
            Protocol = editor.Definition.Decision is { } preset ? ToPresentation(preset.Protocol) : null,
            Threshold = (editor.Definition.Decision?.Threshold ?? 0.5).ToString(System.Globalization.CultureInfo.InvariantCulture),
            ProviderProfileId = editor.ProviderProfileId,
            Model = editor.Model,
            Temperature = editor.Temperature,
            ThinkingEffort = ToPresentation(editor.ThinkingEffort),
            ModelParameterConfigurationJson = editor.ModelParameterConfigurationJson,
            TimeoutSeconds = editor.Timeout?.TotalSeconds,
            ResponseFormat = ToPresentation(editor.ResponseFormat),
            SchemaJson = editor.SchemaJson,
            SchemaName = editor.SchemaName,
            SchemaDescription = editor.SchemaDescription,
            RevisionReason = string.Empty,
            Tags = TagTextValueNormalizer.NormalizeTags(DefinitionSharingTags.Custom(editor.Definition.Tags),
                Definitions.LlmChatDefinitionValidation.MaximumTags).ToImmutableArray()
        };
    }

    public static bool TryCreateMutation(
        DefinitionEditorValues values,
        out LlmChatDefinitionMutation? mutation,
        out string validationMessage) {
        if (!string.IsNullOrEmpty(values.PendingTagInput)) {
            return Invalid("Finish adding the pending tag or remove its unfinished text before saving.", out mutation, out validationMessage);
        }
        LlmChatDecisionPreset? decision = null;
        if (!Enum.IsDefined(values.Mode)) {
            return Invalid("Select a chat mode.", out mutation, out validationMessage);
        }
        if (values.Mode == DefinitionEditorMode.Decision) {
            if (values.Protocol is not { } selected || !Enum.IsDefined(selected)) {
                return Invalid("Choose an enabled decision model and protocol.", out mutation, out validationMessage);
            }
            if (!TryReadNumber(values.Threshold, out var threshold) || threshold is null or < 0 or > 1) {
                return Invalid("Enter a decision threshold between 0 and 1.", out mutation, out validationMessage);
            }
            if (string.IsNullOrWhiteSpace(values.SystemPrompt) || values.SystemPrompt.Length > DecisionQuestionPolicy.MaximumText ||
                values.SystemPrompt.Contains('\0')) {
                return Invalid($"Enter a question of up to {DecisionQuestionPolicy.MaximumText} characters.", out mutation, out validationMessage);
            }
            decision = new(ToContract(selected), threshold.Value);
            values = values with {
                Temperature = null, TemperatureInput = null, ThinkingEffort = null, ModelParameterConfigurationJson = "",
                ResponseFormat = DefinitionEditorFormat.Text, SchemaName = "", SchemaJson = "", SchemaDescription = ""
            };
        }
        if (!TryReadNumber(values.TemperatureText, out var temperature) || temperature is < 0 or > 2) {
            return Invalid("Temperature must be empty or a number from 0 to 2. Your unfinished entry is retained.", out mutation, out validationMessage);
        }
        if (!TryReadNumber(values.TimeoutText, out var timeout) || timeout is <= 0 || timeout > Definitions.LlmChatDefinitionValidation.MaximumTimeout.TotalSeconds) {
            return Invalid("Timeout must be empty or a positive number within the supported limit. Your unfinished entry is retained.", out mutation, out validationMessage);
        }
        if (string.IsNullOrWhiteSpace(values.Name)) {
            return Invalid("Enter a definition name.", out mutation, out validationMessage);
        }

        if (values.ProviderProfileId is not { } providerProfileId || providerProfileId == Guid.Empty) {
            return Invalid("Select a provider.", out mutation, out validationMessage);
        }

        if (string.IsNullOrWhiteSpace(values.Model)) {
            return Invalid("Select or enter a model.", out mutation, out validationMessage);
        }

        if (!IsValidJson(values.ModelParameterConfigurationJson)) {
            return Invalid("Model parameter configuration must be valid JSON.", out mutation, out validationMessage);
        }

        if (values.ResponseFormat == DefinitionEditorFormat.JsonSchema &&
            (string.IsNullOrWhiteSpace(values.SchemaName) || !IsValidJson(values.SchemaJson))) {
            return Invalid("JSON schema output requires a schema name and valid JSON schema.", out mutation, out validationMessage);
        }

        var voice = values.Voice;
        if (voice.Enabled && voice.Service is null) {
            return Invalid("Choose a transcription service in Voice.", out mutation, out validationMessage);
        }
        if (voice.Language.Length > 32 || voice.Language.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-')) {
            return Invalid("Check the language code in Voice.", out mutation, out validationMessage);
        }
        var microphone = voice.Service is not { } service ? null : new AgentVoiceRoute {
            IsEnabled = true, ProviderProfileId = service.ProviderId, Model = service.Model, Language = voice.Language,
            DriverKind = service.Kind switch {
                DefinitionMicrophoneKind.OpenAi => AgentVoiceDriverKind.OpenAi,
                DefinitionMicrophoneKind.VoiceHttp => AgentVoiceDriverKind.VoiceHttp,
                DefinitionMicrophoneKind.OpenAiRealtime => AgentVoiceDriverKind.OpenAiRealtime,
                _ => throw new ArgumentOutOfRangeException(nameof(values))
            }
        };
        var tags = TagTextValueNormalizer.NormalizeTags(DefinitionSharingTags.Custom(values.Tags),
            Definitions.LlmChatDefinitionValidation.MaximumTags);
        mutation = new(
            values.Name,
            values.Summary,
            values.AvatarImageUrl,
            values.SystemPrompt,
            providerProfileId,
            values.Model,
            temperature,
            ToContract(values.ThinkingEffort),
            values.ModelParameterConfigurationJson,
            timeout is { } seconds ? TimeSpan.FromSeconds(seconds) : null,
            ToContract(values.ResponseFormat),
            values.SchemaJson,
            values.SchemaName,
            values.SchemaDescription,
            values.RevisionReason,
            tags.ToImmutableArray(), decision, new(voice.Enabled, microphone, voice.AutoSendRecording));
        validationMessage = string.Empty;
        return true;
    }

    public static DefinitionMicrophone ToPresentation(AgentVoiceRoute route) => new(
        route.ProviderProfileId ?? throw new ArgumentException("A microphone requires a provider.", nameof(route)),
        route.DriverKind switch {
            AgentVoiceDriverKind.OpenAi => DefinitionMicrophoneKind.OpenAi,
            AgentVoiceDriverKind.VoiceHttp => DefinitionMicrophoneKind.VoiceHttp,
            AgentVoiceDriverKind.OpenAiRealtime => DefinitionMicrophoneKind.OpenAiRealtime,
            _ => throw new ArgumentOutOfRangeException(nameof(route))
        }, route.Model);

    public static DefinitionDecisionProtocol ToPresentation(DecisionProtocol protocol) => protocol switch {
        DecisionProtocol.Ollama => DefinitionDecisionProtocol.Ollama,
        DecisionProtocol.OpenAI => DefinitionDecisionProtocol.OpenAI,
        DecisionProtocol.StructuredChat => DefinitionDecisionProtocol.StructuredChat,
        _ => throw new ArgumentOutOfRangeException(nameof(protocol))
    };

    private static DecisionProtocol ToContract(DefinitionDecisionProtocol protocol) => protocol switch {
        DefinitionDecisionProtocol.Ollama => DecisionProtocol.Ollama,
        DefinitionDecisionProtocol.OpenAI => DecisionProtocol.OpenAI,
        DefinitionDecisionProtocol.StructuredChat => DecisionProtocol.StructuredChat,
        _ => throw new ArgumentOutOfRangeException(nameof(protocol))
    };

    private static bool TryReadNumber(string text, out double? value) {
        value = null;
        if (text.Length == 0) {
            return true;
        }
        if (!double.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var parsed) || !double.IsFinite(parsed)) {
            return false;
        }
        value = parsed;
        return true;
    }

    private static bool IsValidJson(string value) {
        if (string.IsNullOrWhiteSpace(value)) {
            return true;
        }

        try {
            using var document = JsonDocument.Parse(value);
            return document.RootElement.ValueKind is JsonValueKind.Object or JsonValueKind.Array;
        }
        catch (JsonException) {
            return false;
        }
    }

    private static bool Invalid(
        string message,
        out LlmChatDefinitionMutation? mutation,
        out string validationMessage) {
        mutation = null;
        validationMessage = message;
        return false;
    }

    public static DefinitionEditorEffort? ToPresentation(LlmChatThinkingEffort? value) => value switch {
        null => null,
        LlmChatThinkingEffort.None => DefinitionEditorEffort.None,
        LlmChatThinkingEffort.Minimal => DefinitionEditorEffort.Minimal,
        LlmChatThinkingEffort.Low => DefinitionEditorEffort.Low,
        LlmChatThinkingEffort.Medium => DefinitionEditorEffort.Medium,
        LlmChatThinkingEffort.High => DefinitionEditorEffort.High,
        LlmChatThinkingEffort.ExtraHigh => DefinitionEditorEffort.ExtraHigh,
        LlmChatThinkingEffort.Max => DefinitionEditorEffort.Max,
        _ => throw new ArgumentOutOfRangeException(nameof(value))
    };

    public static LlmChatThinkingEffort? ToContract(DefinitionEditorEffort? value) => value switch {
        null => null,
        DefinitionEditorEffort.None => LlmChatThinkingEffort.None,
        DefinitionEditorEffort.Minimal => LlmChatThinkingEffort.Minimal,
        DefinitionEditorEffort.Low => LlmChatThinkingEffort.Low,
        DefinitionEditorEffort.Medium => LlmChatThinkingEffort.Medium,
        DefinitionEditorEffort.High => LlmChatThinkingEffort.High,
        DefinitionEditorEffort.ExtraHigh => LlmChatThinkingEffort.ExtraHigh,
        DefinitionEditorEffort.Max => LlmChatThinkingEffort.Max,
        _ => throw new ArgumentOutOfRangeException(nameof(value))
    };

    public static DefinitionEditorFormat ToPresentation(LlmChatUiResponseFormatKind value) => value switch {
        LlmChatUiResponseFormatKind.Text => DefinitionEditorFormat.Text,
        LlmChatUiResponseFormatKind.Json => DefinitionEditorFormat.Json,
        LlmChatUiResponseFormatKind.JsonSchema => DefinitionEditorFormat.JsonSchema,
        _ => throw new ArgumentOutOfRangeException(nameof(value))
    };

    public static LlmChatUiResponseFormatKind ToContract(DefinitionEditorFormat value) => value switch {
        DefinitionEditorFormat.Text => LlmChatUiResponseFormatKind.Text,
        DefinitionEditorFormat.Json => LlmChatUiResponseFormatKind.Json,
        DefinitionEditorFormat.JsonSchema => LlmChatUiResponseFormatKind.JsonSchema,
        _ => throw new ArgumentOutOfRangeException(nameof(value))
    };
}
